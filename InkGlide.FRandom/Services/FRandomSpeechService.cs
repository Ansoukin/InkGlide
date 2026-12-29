using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using InkGlide.Core.Services;

namespace InkGlide.FRandom.Services;

/// <summary>
/// 双轨语音与提示音服务：
/// 联机 ClassFabric 且开启优先宿主语音时经 Fabric Bus 调用 <c>host.speech.speak</c>（零重复配置），
/// 离线或独立模式自动无缝回退 Windows 原生 SAPI 语音合成（零重型外部依赖）。
/// </summary>
public sealed class FRandomSpeechService
{
    private readonly InkGlideSettingsService _settingsService;
    private readonly InkGlideFabricBusService _fabricBus;

    public FRandomSpeechService(
        InkGlideSettingsService settingsService,
        InkGlideFabricBusService fabricBus)
    {
        _settingsService = settingsService;
        _fabricBus = fabricBus;
    }

    public async Task SpeakAsync(string text, bool clearPrevious = true, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var settings = _settingsService.Current;
        if (settings.FRandomVoicePreferHostSpeech && _fabricBus.IsConnected)
        {
            var resp = await _fabricBus.SpeakAsync(text, clearQueueFirst: clearPrevious, cancellationToken)
                .ConfigureAwait(false);
            if (resp?.Accepted == true)
            {
                return;
            }
        }

        // 离线或宿主语音未接受时回退本地 Windows SAPI 异步朗读
        if (OperatingSystem.IsWindows())
        {
            var rate = (int)Math.Clamp(Math.Round((settings.FRandomVoiceLocalVoiceRate - 1.0) * 6.0), -8, 8);
            var volume = Math.Clamp(settings.FRandomVoiceLocalVoiceVolume, 0, 100);
            _ = Task.Run(() =>
            {
                if (OperatingSystem.IsWindows())
                {
                    SpeakViaWindowsSapi(text, rate, volume);
                }
            }, cancellationToken);
        }
    }

    public void PlayGentleCueSound()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        _ = Task.Run(() =>
        {
            if (OperatingSystem.IsWindows())
            {
                PlayWindowsCueBeep();
            }
        });
    }

    [SupportedOSPlatform("windows")]
    private static void PlayWindowsCueBeep()
    {
        try
        {
            Console.Beep(880, 90);
            Console.Beep(1175, 110);
        }
        catch
        {
            // 无蜂鸣器或音频受限时静默忽略。
        }
    }

    [SupportedOSPlatform("windows")]
    private static void SpeakViaWindowsSapi(string text, int rate, int volume)
    {
        try
        {
            var sapiType = Type.GetTypeFromProgID("SAPI.SpVoice");
            if (sapiType is null)
            {
                return;
            }

            dynamic? voice = Activator.CreateInstance(sapiType);
            if (voice is null)
            {
                return;
            }

            try
            {
                voice.Rate = rate;
                voice.Volume = volume;
                // SVSFlagsAsync = 1 | SVSFPurgeBeforeSpeak = 2
                voice.Speak(text, 3);
            }
            finally
            {
                Marshal.FinalReleaseComObject(voice);
            }
        }
        catch
        {
            // 精简系统缺失 SAPI 组件时静默跳过。
        }
    }
}
