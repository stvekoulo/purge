using System.Globalization;

namespace PurgeWin.Utilities;

/// Bilingual (FR / EN) helper for Purge for Windows.
public static class Loc
{
    private static string _lang = DetectDefault();

    public static event Action? LanguageChanged;

    public static string CurrentLanguage => _lang;
    public static bool IsEn => string.Equals(_lang, "en", StringComparison.OrdinalIgnoreCase);

    /// Dates and numbers follow the language chosen in Purge, not the Windows region.
    public static CultureInfo Culture => CultureInfo.GetCultureInfo(IsEn ? "en-US" : "fr-FR");

    public static void SetLanguage(string? code)
    {
        var normalized = string.Equals(code, "en", StringComparison.OrdinalIgnoreCase)
            ? "en"
            : string.Equals(code, "fr", StringComparison.OrdinalIgnoreCase)
                ? "fr"
                : DetectDefault();

        if (_lang == normalized) return;
        _lang = normalized;
        LanguageChanged?.Invoke();
    }

    public static string T(string fr, string en) => IsEn ? en : fr;

    /// Plural mark in the active language: "0 fichier" but "0 files".
    public static string S(long count) => count == 1 || (!IsEn && count == 0) ? "" : "s";

    // French for a French Windows; English for every other language.
    private static string DetectDefault() =>
        string.Equals(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName, "fr", StringComparison.OrdinalIgnoreCase) ? "fr" : "en";
}
