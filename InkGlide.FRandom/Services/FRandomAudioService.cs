using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using InkGlide.Core.Paths;
using InkGlide.Core.Services;

namespace InkGlide.FRandom.Services;

/// <summary>
/// 零外部依赖的 FRandom 课堂音频引擎（Windows MCI 双通道：过程 BGM 循环 + 揭晓/专属音效）：
/// 支持 .mp3 / .wav / .wma 本地音频及独立音量控制，未配置外部音效时自动合成轻柔的双音铃声 WAV 替代蜂鸣。
/// </summary>
public sealed class FRandomAudioService : IDisposable
{
    private const string BgmAlias = "inkglide_frandom_bgm";
    private const string SfxAlias = "inkglide_frandom_sfx";
    private const string PreviewAlias = "inkglide_frandom_preview";

    private readonly InkGlidePathResolver _paths;
    private readonly InkGlideSettingsService _settingsService;
    private readonly object _gate = new();
    private string? _cachedChimeWavPath;
    private bool _bgmPlaying;
    private bool _previewPlaying;
    private bool _disposed;

    public bool IsPreviewPlaying => _previewPlaying;

    public FRandomAudioService(InkGlidePathResolver paths, InkGlideSettingsService settingsService)
    {
        _paths = paths;
        _settingsService = settingsService;
    }

    public void StartRollingBgm()
    {
        if (!OperatingSystem.IsWindows()) return;
        var s = _settingsService.Current;
        if (!s.FRandomAudioBgmEnabled || string.IsNullOrWhiteSpace(s.FRandomAudioBgmPath) || !File.Exists(s.FRandomAudioBgmPath))
        {
            return;
        }

        var path = s.FRandomAudioBgmPath;
        var vol = Math.Clamp(s.FRandomAudioBgmVolume, 0, 100);
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                if (_disposed) return;
                CloseAliasLocked(BgmAlias);
                if (OpenAndPlayLocked(BgmAlias, path, vol, loop: true))
                {
                    _bgmPlaying = true;
                }
            }
        });
    }

    public void StopRollingBgm()
    {
        if (!OperatingSystem.IsWindows() || !_bgmPlaying) return;
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                CloseAliasLocked(BgmAlias);
                _bgmPlaying = false;
            }
        });
    }

    /// <summary>
    /// 播放揭晓提示音：优先播放抽中学生的专属音频，其次播放全局自定义揭晓音效，最后回退内置柔和铃声。
    /// </summary>
    public void PlayRevealSfx(string? customAudioPath = null)
    {
        if (!OperatingSystem.IsWindows()) return;
        var s = _settingsService.Current;
        if (!s.FRandomAudioRevealSfxEnabled && string.IsNullOrWhiteSpace(customAudioPath))
        {
            return;
        }

        var targetPath = !string.IsNullOrWhiteSpace(customAudioPath) && File.Exists(customAudioPath)
            ? customAudioPath
            : (!string.IsNullOrWhiteSpace(s.FRandomAudioRevealSfxPath) && File.Exists(s.FRandomAudioRevealSfxPath)
                ? s.FRandomAudioRevealSfxPath
                : EnsureBuiltInChimeWav());

        if (string.IsNullOrWhiteSpace(targetPath) || !File.Exists(targetPath))
        {
            return;
        }

        var vol = Math.Clamp(s.FRandomAudioRevealSfxVolume, 0, 100);
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                if (_disposed) return;
                CloseAliasLocked(SfxAlias);
                OpenAndPlayLocked(SfxAlias, targetPath, vol, loop: false);
            }
        });
    }

    public void PlayTimerFinishedChime()
    {
        if (!OperatingSystem.IsWindows()) return;
        var chime = EnsureBuiltInChimeWav();
        if (string.IsNullOrWhiteSpace(chime)) return;

        var vol = Math.Clamp(_settingsService.Current.FRandomAudioRevealSfxVolume, 0, 100);
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                if (_disposed) return;
                CloseAliasLocked(SfxAlias);
                OpenAndPlayLocked(SfxAlias, chime, vol, loop: false);
            }
        });
    }

    public void PlayPreview(string? audioPath, int volumePercent, bool loop = false)
    {
        if (!OperatingSystem.IsWindows()) return;
        var target = !string.IsNullOrWhiteSpace(audioPath) && File.Exists(audioPath)
            ? audioPath
            : EnsureBuiltInChimeWav();
        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target)) return;

        var vol = Math.Clamp(volumePercent, 0, 100);
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                if (_disposed) return;
                CloseAliasLocked(PreviewAlias);
                _previewPlaying = OpenAndPlayLocked(PreviewAlias, target, vol, loop);
            }
        });
    }

    public void StopPreview()
    {
        if (!OperatingSystem.IsWindows()) return;
        _ = Task.Run(() =>
        {
            if (!OperatingSystem.IsWindows()) return;
            lock (_gate)
            {
                CloseAliasLocked(PreviewAlias);
                _previewPlaying = false;
            }
        });
    }

    public void Dispose()
    {
        if (!OperatingSystem.IsWindows()) return;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            CloseAliasLocked(BgmAlias);
            CloseAliasLocked(SfxAlias);
            CloseAliasLocked(PreviewAlias);
            _bgmPlaying = false;
            _previewPlaying = false;
        }
    }

    private string? EnsureBuiltInChimeWav()
    {
        try
        {
            if (!string.IsNullOrEmpty(_cachedChimeWavPath) && File.Exists(_cachedChimeWavPath))
            {
                return _cachedChimeWavPath;
            }

            Directory.CreateDirectory(_paths.CacheDirectory);
            var target = Path.Combine(_paths.CacheDirectory, "frandom_reveal_chime_v1.wav");
            if (!File.Exists(target))
            {
                WriteSoftChimeWav(target);
            }

            _cachedChimeWavPath = target;
            return target;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 合成一段 0.58 秒的柔和双音谐波铃声 WAV（C5 → G5，指数衰减包络，不刺耳）。
    /// </summary>
    private static void WriteSoftChimeWav(string path)
    {
        const int sampleRate = 44100;
        const short channels = 1;
        const short bitsPerSample = 16;
        const double durationSec = 0.58;
        var totalSamples = (int)(sampleRate * durationSec);
        var dataSize = totalSamples * channels * (bitsPerSample / 8);

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);

        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write((short)1); // PCM
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(sampleRate * channels * (bitsPerSample / 8));
        bw.Write((short)(channels * (bitsPerSample / 8)));
        bw.Write(bitsPerSample);
        bw.Write("data"u8);
        bw.Write(dataSize);

        for (var i = 0; i < totalSamples; i++)
        {
            var t = (double)i / sampleRate;
            double sample = 0;

            // 第一音：523.25 Hz (C5) + 柔和泛音
            if (t < 0.36)
            {
                var attack = Math.Min(1.0, t / 0.012);
                var decay = Math.Exp(-t * 9.5);
                sample += attack * decay * 0.42 * (
                    Math.Sin(2.0 * Math.PI * 523.25 * t) +
                    0.22 * Math.Sin(2.0 * Math.PI * 1046.5 * t));
            }

            // 第二音：783.99 Hz (G5) 在 0.11 秒切入
            var t2 = t - 0.11;
            if (t2 >= 0)
            {
                var attack2 = Math.Min(1.0, t2 / 0.012);
                var decay2 = Math.Exp(-t2 * 7.8);
                sample += attack2 * decay2 * 0.48 * (
                    Math.Sin(2.0 * Math.PI * 783.99 * t2) +
                    0.20 * Math.Sin(2.0 * Math.PI * 1567.98 * t2));
            }

            var clamped = Math.Clamp(sample, -0.95, 0.95);
            bw.Write((short)(clamped * short.MaxValue));
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool OpenAndPlayLocked(string alias, string filePath, int volumePercent, bool loop)
    {
        var ext = Path.GetExtension(filePath);
        var deviceType = string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase)
            ? "waveaudio"
            : "mpegvideo";

        // mpegvideo 统一支持 .mp3 / .wav / .wma 与 repeat + volume 指令；若失败再回退自动识别
        var escaped = filePath.Replace("\"", string.Empty, StringComparison.Ordinal);
        var openErr = SendMci($"open \"{escaped}\" type mpegvideo alias {alias}");
        if (openErr != 0)
        {
            openErr = SendMci($"open \"{escaped}\" type {deviceType} alias {alias}");
            if (openErr != 0)
            {
                openErr = SendMci($"open \"{escaped}\" alias {alias}");
                if (openErr != 0) return false;
            }
        }

        var mciVol = Math.Clamp(volumePercent * 10, 0, 1000);
        SendMci($"setaudio {alias} volume to {mciVol}");

        var playCmd = loop ? $"play {alias} repeat" : $"play {alias} from 0";
        var playErr = SendMci(playCmd);
        if (playErr != 0 && loop)
        {
            // waveaudio 不支持 repeat 时回退单次播放
            playErr = SendMci($"play {alias} from 0");
        }

        return playErr == 0;
    }

    [SupportedOSPlatform("windows")]
    private static void CloseAliasLocked(string alias)
    {
        SendMci($"stop {alias}");
        SendMci($"close {alias}");
    }

    [SupportedOSPlatform("windows")]
    private static int SendMci(string command) =>
        mciSendStringW(command, null, 0, nint.Zero);

    [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
    private static extern int mciSendStringW(
        string lpszCommand,
        StringBuilder? lpszReturnString,
        int cchReturn,
        nint hwndCallback);
}
