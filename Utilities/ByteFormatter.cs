using System.Globalization;

namespace PurgeWin.Utilities;

/// Sizes with the same base as Explorer (1 KB = 1024 bytes), so a file never shows
/// two different sizes on the same PC. "GB" in English, "Go" in French.
public static class ByteFormatter
{
    private static readonly string[] UnitsFr = ["octets", "Ko", "Mo", "Go", "To"];
    private static readonly string[] UnitsEn = ["B", "KB", "MB", "GB", "TB"];

    public static string Format(long bytes)
    {
        bool en = Loc.IsEn;
        var units = en ? UnitsEn : UnitsFr;
        if (bytes <= 0) return en ? "0\u00A0KB" : "0\u00A0Ko";
        double value = bytes;
        var unit = 0;
        while (value >= 1023.5 && unit < units.Length - 1) // 1023.5 would be rounded up to "1024"
        {
            value /= 1024;
            unit++;
        }
        if (unit == 0) return $"{bytes}\u00A0{(en || bytes > 1 ? units[0] : "octet")}";
        var format = value >= 100 || unit == 1 ? "0" : "0.0";
        var culture = en ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo("fr-FR");
        return $"{value.ToString(format, culture)}\u00A0{units[unit]}"; // a number never wraps away from its unit
    }

    public static string Percent(long part, long total)
    {
        if (total <= 0) return Loc.IsEn ? "0%" : "0\u00A0%";
        var pct = (double)part / total * 100;
        return Loc.IsEn
            ? $"{pct.ToString("0.0", CultureInfo.InvariantCulture)}%"
            : $"{pct.ToString("0.0", CultureInfo.GetCultureInfo("fr-FR"))}\u00A0%";
    }
}
