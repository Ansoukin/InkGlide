using System.Diagnostics;
using System.Globalization;
using Avalonia.Threading;
using InkGlide.FRandom.Services;
using Microsoft.Extensions.Logging;

namespace InkGlide.Desktop.Services;

public enum ClassroomTimerMode
{
    Countdown = 0,
    Stopwatch = 1,
    Clock = 2
}

public sealed record TimerLapEntry(int Index, TimeSpan LapDuration, TimeSpan TotalDuration)
{
    public string LapText => ClassroomTimerService.FormatStopwatch(LapDuration, includeMs: true);
    public string TotalText => ClassroomTimerService.FormatStopwatch(TotalDuration, includeMs: true);
}

public sealed record TimerRecentPreset(int Seconds, string Label);

/// <summary>
/// 课堂三合一计时器共享状态引擎：统一驱动桌面主窗口、桌面悬浮小窗与白板原生内嵌浮卡，
/// 使用单调时钟保证跨场景接力零漂移，并在无可见视图且未运行时停止定时器空转。
/// </summary>
public sealed class ClassroomTimerService : IDisposable
{
    private readonly DispatcherTimer _tickTimer = new() { Interval = TimeSpan.FromMilliseconds(33) };
    private readonly Stopwatch _monoClock = Stopwatch.StartNew();
    private readonly List<TimerLapEntry> _laps = [];
    private readonly List<TimerRecentPreset> _recentPresets = [];

    private ClassroomTimerMode _mode = ClassroomTimerMode.Countdown;
    private bool _isRunning;
    private bool _isFinished;
    private TimeSpan _countdownTotal = TimeSpan.FromMinutes(5);
    private TimeSpan _countdownRemaining = TimeSpan.FromMinutes(5);
    private long _countdownDeadlineMs;
    private TimeSpan _stopwatchElapsed = TimeSpan.Zero;
    private long _stopwatchAnchorMs;
    private TimeSpan _lastLapTotal = TimeSpan.Zero;
    private int _attachedConsumers;
    private bool _timerActive;
    private bool _disposed;

    public event Action? StateChanged;
    public event Action? CountdownFinished;

    public ClassroomTimerService()
    {
        _tickTimer.Tick += OnTick;
        LoadInitialRecentPresets();
    }

    public ClassroomTimerMode Mode => _mode;
    public bool IsRunning => _isRunning;
    public bool IsFinished => _isFinished;
    public TimeSpan CountdownTotal => _countdownTotal;
    public TimeSpan CountdownRemaining => _countdownRemaining;
    public TimeSpan StopwatchElapsed => _stopwatchElapsed;
    public IReadOnlyList<TimerLapEntry> Laps => _laps;
    public IReadOnlyList<TimerRecentPreset> RecentPresets => _recentPresets;

    public bool ShowStopwatchMilliseconds
    {
        get => App.CurrentApp.SettingsService.Current.FRandomTimerStopwatchShowMs;
        set
        {
            var settings = App.CurrentApp.SettingsService.Current;
            if (settings.FRandomTimerStopwatchShowMs == value) return;
            settings.FRandomTimerStopwatchShowMs = value;
            _ = App.CurrentApp.SettingsService.SaveAsync(settings, ["frandom.timer.stopwatchShowMs"]);
            NotifyStateChanged();
        }
    }

    public DateTime CurrentClockTime =>
        App.CurrentApp.FRandomCoordinator.GetSynchronizedLocalNow().LocalDateTime;

    public bool IsHostClockSynced =>
        App.CurrentApp.SettingsService.Current.FRandomTimerSyncHostTime &&
        App.CurrentApp.FRandomCoordinator.IsHostClockSynced;

    public string ClockSyncSummary => App.CurrentApp.FRandomCoordinator.ClockSyncSummary;

    public double CountdownProgress =>
        _mode == ClassroomTimerMode.Countdown && _countdownTotal.TotalMilliseconds > 0
            ? Math.Clamp(_countdownRemaining.TotalMilliseconds / _countdownTotal.TotalMilliseconds, 0.0, 1.0)
            : 0.0;

    public string ModeDisplayName => _mode switch
    {
        ClassroomTimerMode.Stopwatch => "秒表",
        ClassroomTimerMode.Clock => "校时时钟",
        _ => "倒计时"
    };

    public string DisplayTimeText => _mode switch
    {
        ClassroomTimerMode.Stopwatch => FormatStopwatch(_stopwatchElapsed, ShowStopwatchMilliseconds),
        ClassroomTimerMode.Clock => CurrentClockTime.ToString("HH:mm:ss"),
        _ => FormatCountdown(_countdownRemaining)
    };

    public string SecondaryStatusText => _mode switch
    {
        ClassroomTimerMode.Countdown => _isFinished
            ? "时间到"
            : $"{Math.Round(CountdownProgress * 100):0}% · 总计 {FormatCountdown(_countdownTotal)}",
        ClassroomTimerMode.Stopwatch => _laps.Count > 0 ? $"已计次 {_laps.Count} 圈" : string.Empty,
        _ => FormatSolarDateLine(CurrentClockTime)
    };

    public string LunarDateText => FormatChineseLunarDate(CurrentClockTime, includeStemYear: true);

    public string CompactLunarDateText => FormatChineseLunarDate(CurrentClockTime, includeStemYear: false);

    public DateTime StopwatchFaceTime => DateTime.Today.Add(_stopwatchElapsed);

    public bool ShouldCarryOverAcrossScenes =>
        (_mode == ClassroomTimerMode.Countdown && (_isRunning || (_countdownRemaining > TimeSpan.Zero && _countdownRemaining < _countdownTotal))) ||
        (_mode == ClassroomTimerMode.Stopwatch && (_isRunning || _stopwatchElapsed > TimeSpan.Zero));

    public void AttachConsumer()
    {
        _attachedConsumers++;
        UpdateTickSchedule();
        NotifyStateChanged();
    }

    public void DetachConsumer()
    {
        if (_attachedConsumers > 0)
        {
            _attachedConsumers--;
        }
        UpdateTickSchedule();
    }

    public void SetMode(ClassroomTimerMode mode)
    {
        if (_mode == mode) return;

        var justFinished = UpdateLiveClocks();
        _isRunning = false;
        _isFinished = false;
        _mode = mode;

        if (_mode == ClassroomTimerMode.Clock)
        {
            _ = App.CurrentApp.FRandomCoordinator.RefreshHostClockOffsetAsync();
        }

        DebugConsoleService.WriteLog(LogLevel.Information, "Timer", $"切换课堂计时器模式：{ModeDisplayName}");
        UpdateTickSchedule();
        NotifyStateChanged();
        if (justFinished)
        {
            EmitCountdownFinished();
        }
    }

    public void SetCountdownDuration(TimeSpan duration, bool rememberPreset = true)
    {
        var clamped = duration < TimeSpan.Zero ? TimeSpan.Zero : duration;
        if (clamped > TimeSpan.FromHours(23) + TimeSpan.FromMinutes(59) + TimeSpan.FromSeconds(59))
        {
            clamped = new TimeSpan(23, 59, 59);
        }

        _mode = ClassroomTimerMode.Countdown;
        _isRunning = false;
        _isFinished = false;
        _countdownRemaining = clamped;
        _countdownTotal = clamped > TimeSpan.Zero ? clamped : TimeSpan.FromSeconds(1);

        if (rememberPreset && clamped.TotalSeconds >= 1)
        {
            RememberRecentPreset((int)Math.Round(clamped.TotalSeconds));
        }

        UpdateTickSchedule();
        NotifyStateChanged();
    }

    public void AdjustCountdownSeconds(int deltaSeconds)
    {
        if (_mode != ClassroomTimerMode.Countdown)
        {
            _mode = ClassroomTimerMode.Countdown;
        }

        var justFinishedBeforeAdjust = UpdateLiveClocks();
        var next = _countdownRemaining + TimeSpan.FromSeconds(deltaSeconds);
        if (next < TimeSpan.Zero) next = TimeSpan.Zero;
        if (next > new TimeSpan(23, 59, 59)) next = new TimeSpan(23, 59, 59);

        _countdownRemaining = next;
        if (next > _countdownTotal)
        {
            _countdownTotal = next;
        }

        if (_isRunning)
        {
            if (_countdownRemaining <= TimeSpan.Zero)
            {
                // 手动调减至零时直接停止计时，避免下一帧误触发到时提醒。
                _isRunning = false;
            }
            else
            {
                _countdownDeadlineMs = _monoClock.ElapsedMilliseconds + (long)_countdownRemaining.TotalMilliseconds;
            }
        }

        _isFinished = false;
        UpdateTickSchedule();
        NotifyStateChanged();
        if (justFinishedBeforeAdjust && next <= TimeSpan.Zero)
        {
            EmitCountdownFinished();
        }
    }

    public void StartExternalCountdown(int seconds, bool autoStart = true)
    {
        var clampedSec = Math.Clamp(seconds, 5, 36000);
        SetCountdownDuration(TimeSpan.FromSeconds(clampedSec), rememberPreset: true);
        if (autoStart)
        {
            Start();
        }
    }

    public void ToggleStartPause()
    {
        if (_mode == ClassroomTimerMode.Clock) return;
        if (_isRunning) Pause();
        else Start();
    }

    public void Start()
    {
        if (_mode == ClassroomTimerMode.Clock) return;

        if (_mode == ClassroomTimerMode.Countdown)
        {
            if (_countdownRemaining <= TimeSpan.Zero)
            {
                _countdownRemaining = _countdownTotal;
            }
            if (_countdownRemaining <= TimeSpan.Zero) return;
            _countdownDeadlineMs = _monoClock.ElapsedMilliseconds + (long)_countdownRemaining.TotalMilliseconds;
        }
        else
        {
            _stopwatchAnchorMs = _monoClock.ElapsedMilliseconds;
        }

        _isFinished = false;
        _isRunning = true;
        DebugConsoleService.WriteLog(LogLevel.Information, "Timer", $"开始计时：{ModeDisplayName}（{DisplayTimeText}）");
        UpdateTickSchedule();
        NotifyStateChanged();
    }

    public void Pause()
    {
        if (!_isRunning) return;
        var justFinished = UpdateLiveClocks();
        _isRunning = false;
        DebugConsoleService.WriteLog(LogLevel.Information, "Timer", $"暂停计时：{ModeDisplayName}（{DisplayTimeText}）");
        UpdateTickSchedule();
        NotifyStateChanged();
        if (justFinished)
        {
            EmitCountdownFinished();
        }
    }

    public void Reset()
    {
        _isRunning = false;
        _isFinished = false;
        if (_mode == ClassroomTimerMode.Countdown)
        {
            _countdownRemaining = _countdownTotal;
        }
        else if (_mode == ClassroomTimerMode.Stopwatch)
        {
            _stopwatchElapsed = TimeSpan.Zero;
            _lastLapTotal = TimeSpan.Zero;
            _laps.Clear();
        }

        DebugConsoleService.WriteLog(LogLevel.Information, "Timer", $"重置计时器：{ModeDisplayName}");
        UpdateTickSchedule();
        NotifyStateChanged();
    }

    public void AddLap()
    {
        if (_mode != ClassroomTimerMode.Stopwatch) return;
        UpdateLiveClocks();
        var lapDuration = _stopwatchElapsed - _lastLapTotal;
        _lastLapTotal = _stopwatchElapsed;
        _laps.Insert(0, new TimerLapEntry(_laps.Count + 1, lapDuration, _stopwatchElapsed));
        NotifyStateChanged();
    }

    public void ClearLaps()
    {
        _laps.Clear();
        _lastLapTotal = TimeSpan.Zero;
        NotifyStateChanged();
    }

    public async Task RefreshHostClockAsync()
    {
        await App.CurrentApp.FRandomCoordinator.RefreshHostClockOffsetAsync();
        NotifyStateChanged();
    }

    private void OnTick(object? sender, EventArgs e)
    {
        if (_disposed) return;

        var justFinished = UpdateLiveClocks();
        NotifyStateChanged();

        if (justFinished)
        {
            EmitCountdownFinished();
            UpdateTickSchedule();
        }
    }

    private void EmitCountdownFinished()
    {
        DebugConsoleService.WriteLog(LogLevel.Information, "Timer", "课堂倒计时结束，触发提醒。");
        CountdownFinished?.Invoke();
        _ = App.CurrentApp.FRandomCoordinator.NotifyTimerFinishedAsync("课堂倒计时");
    }

    private bool UpdateLiveClocks()
    {
        if (!_isRunning) return false;

        if (_mode == ClassroomTimerMode.Countdown)
        {
            var remainMs = _countdownDeadlineMs - _monoClock.ElapsedMilliseconds;
            if (remainMs <= 0)
            {
                _countdownRemaining = TimeSpan.Zero;
                _isRunning = false;
                _isFinished = true;
                return true;
            }

            _countdownRemaining = TimeSpan.FromMilliseconds(remainMs);
            return false;
        }

        if (_mode == ClassroomTimerMode.Stopwatch)
        {
            var nowMs = _monoClock.ElapsedMilliseconds;
            _stopwatchElapsed += TimeSpan.FromMilliseconds(Math.Max(0, nowMs - _stopwatchAnchorMs));
            _stopwatchAnchorMs = nowMs;
        }

        return false;
    }

    private void UpdateTickSchedule()
    {
        if (_disposed) return;

        var needHighFreq = _isRunning;
        var needClockPulse = _attachedConsumers > 0 && _mode == ClassroomTimerMode.Clock;
        var shouldRun = needHighFreq || needClockPulse;

        if (shouldRun)
        {
            var interval = needHighFreq ? TimeSpan.FromMilliseconds(33) : TimeSpan.FromMilliseconds(250);
            if (_tickTimer.Interval != interval)
            {
                _tickTimer.Interval = interval;
            }
        }

        if (shouldRun == _timerActive) return;
        _timerActive = shouldRun;

        if (shouldRun)
        {
            _tickTimer.Start();
        }
        else
        {
            _tickTimer.Stop();
        }
    }

    private void LoadInitialRecentPresets()
    {
        var saved = App.CurrentApp.SettingsService.Current.FRandomTimerQuickPresetsSec;
        if (saved is null || saved.Count == 0) return;

        foreach (var sec in saved.Where(s => s > 0).Distinct().Take(6))
        {
            _recentPresets.Add(new TimerRecentPreset(sec, FormatDurationLabel(sec)));
        }
    }

    private void RememberRecentPreset(int seconds)
    {
        if (seconds <= 0) return;
        _recentPresets.RemoveAll(p => p.Seconds == seconds);
        _recentPresets.Insert(0, new TimerRecentPreset(seconds, FormatDurationLabel(seconds)));
        if (_recentPresets.Count > 6)
        {
            _recentPresets.RemoveRange(6, _recentPresets.Count - 6);
        }

        try
        {
            var settings = App.CurrentApp.SettingsService.Current;
            settings.FRandomTimerQuickPresetsSec = _recentPresets.Select(p => p.Seconds).ToList();
            _ = App.CurrentApp.SettingsService.SaveAsync(settings, ["frandom.timer.quickPresetsSec"]);
        }
        catch
        {
            // 忽略预设持久化异常，避免中断计时交互。
        }
    }

    private void NotifyStateChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            StateChanged?.Invoke();
        }
        else
        {
            Dispatcher.UIThread.Post(() => StateChanged?.Invoke());
        }
    }

    public static string FormatCountdown(TimeSpan value)
    {
        if (value <= TimeSpan.Zero) return "00:00";
        // 向上取整至整秒避免最后 0.9 秒提前显示 00:00
        var display = TimeSpan.FromSeconds(Math.Ceiling(value.TotalSeconds));
        return display.TotalHours >= 1
            ? $"{(int)display.TotalHours:D2}:{display.Minutes:D2}:{display.Seconds:D2}"
            : $"{display.Minutes:D2}:{display.Seconds:D2}";
    }

    public static string FormatStopwatch(TimeSpan value, bool includeMs)
    {
        var core = value.TotalHours >= 1
            ? $"{(int)value.TotalHours:D2}:{value.Minutes:D2}:{value.Seconds:D2}"
            : $"{value.Minutes:D2}:{value.Seconds:D2}";
        return includeMs ? $"{core}.{value.Milliseconds / 10:D2}" : core;
    }

    public static string FormatDurationLabel(int seconds)
    {
        var span = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return span.TotalHours >= 1
            ? $"{(int)span.TotalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}"
            : $"{span.Minutes:D2}:{span.Seconds:D2}";
    }

    public static string FormatSolarDateLine(DateTime dt) =>
        dt.ToString("yyyy年M月d日 dddd", CultureInfo.GetCultureInfo("zh-CN"));

    private static readonly ChineseLunisolarCalendar LunarCalendar = new();
    private static readonly string[] HeavenlyStems = ["甲", "乙", "丙", "丁", "戊", "己", "庚", "辛", "壬", "癸"];
    private static readonly string[] EarthlyBranches = ["子", "丑", "寅", "卯", "辰", "巳", "午", "未", "申", "酉", "戌", "亥"];
    private static readonly string[] ZodiacAnimals = ["鼠", "牛", "虎", "兔", "龙", "蛇", "马", "羊", "猴", "鸡", "狗", "猪"];
    private static readonly string[] LunarMonthNames = ["正", "二", "三", "四", "五", "六", "七", "八", "九", "十", "冬", "腊"];
    private static readonly string[] LunarDayNames =
    [
        "初一", "初二", "初三", "初四", "初五", "初六", "初七", "初八", "初九", "初十",
        "十一", "十二", "十三", "十四", "十五", "十六", "十七", "十八", "十九", "二十",
        "廿一", "廿二", "廿三", "廿四", "廿五", "廿六", "廿七", "廿八", "廿九", "三十"
    ];

    public static string FormatChineseLunarDate(DateTime dt, bool includeStemYear)
    {
        try
        {
            var minSupported = LunarCalendar.MinSupportedDateTime;
            var maxSupported = LunarCalendar.MaxSupportedDateTime;
            if (dt < minSupported || dt > maxSupported) return string.Empty;

            var lunarYear = LunarCalendar.GetYear(dt);
            var rawMonth = LunarCalendar.GetMonth(dt);
            var lunarDay = LunarCalendar.GetDayOfMonth(dt);
            var leapMonth = LunarCalendar.GetLeapMonth(lunarYear);

            var isLeap = false;
            var monthIndex = rawMonth;
            if (leapMonth > 0)
            {
                if (rawMonth == leapMonth)
                {
                    isLeap = true;
                    monthIndex = rawMonth - 1;
                }
                else if (rawMonth > leapMonth)
                {
                    monthIndex = rawMonth - 1;
                }
            }

            var monthStr = $"{(isLeap ? "闰" : string.Empty)}{LunarMonthNames[Math.Clamp(monthIndex - 1, 0, 11)]}月";
            var dayStr = LunarDayNames[Math.Clamp(lunarDay - 1, 0, 29)];

            if (!includeStemYear)
            {
                return $"农历{monthStr}{dayStr}";
            }

            var sexagenary = LunarCalendar.GetSexagenaryYear(dt);
            var stem = HeavenlyStems[(sexagenary - 1) % 10];
            var branch = EarthlyBranches[(sexagenary - 1) % 12];
            var zodiac = ZodiacAnimals[(sexagenary - 1) % 12];
            return $"农历 {stem}{branch}{zodiac}年 {monthStr}{dayStr}";
        }
        catch
        {
            return string.Empty;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _tickTimer.Stop();
        _tickTimer.Tick -= OnTick;
    }
}
