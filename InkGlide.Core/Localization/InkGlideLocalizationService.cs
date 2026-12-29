using System.Globalization;

namespace InkGlide.Core.Localization;

/// <summary>
/// 通用 BCP-47 多语言目录与运行时切换辅助服务（面向 Weblate 社区协作零上限扩展）。
/// 默认基准语种为 zh-Hans，新增语种只需补充对应 .resx 资源文件。
/// </summary>
public sealed class InkGlideLocalizationService
{
    public sealed record LanguageOption(string Code, string NativeName, string EnglishName);

    public const string DefaultLanguageCode = "zh-Hans";

    public static IReadOnlyList<LanguageOption> BuiltInLanguages { get; } =
    [
        new("zh-Hans", "简体中文", "Simplified Chinese")
    ];

    public string CurrentLanguageCode { get; private set; } = DefaultLanguageCode;
    public event Action<string, CultureInfo>? LanguageChanged;

    public CultureInfo ApplyLanguage(string? bcp47Code)
    {
        var normalized = NormalizeLanguageCode(bcp47Code);
        CultureInfo culture;
        try
        {
            culture = CultureInfo.GetCultureInfo(normalized);
        }
        catch (CultureNotFoundException)
        {
            normalized = DefaultLanguageCode;
            culture = CultureInfo.GetCultureInfo(DefaultLanguageCode);
        }

        CurrentLanguageCode = normalized;
        Thread.CurrentThread.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;

        LanguageChanged?.Invoke(normalized, culture);
        return culture;
    }

    public static string NormalizeLanguageCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return DefaultLanguageCode;
        }

        var trimmed = code.Trim();
        if (trimmed.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("zh-Hans", StringComparison.OrdinalIgnoreCase))
        {
            return DefaultLanguageCode;
        }

        try
        {
            _ = CultureInfo.GetCultureInfo(trimmed);
            return trimmed;
        }
        catch (CultureNotFoundException)
        {
            return DefaultLanguageCode;
        }
    }
}
