using System.Globalization;

namespace Purge.Linux;

/// Sizes and plurals in the chosen language, plus both versions of the texts stored
/// in scan results: changing the language does not need a new scan.
static class Texts
{
    static readonly CultureInfo Session = CultureInfo.CurrentCulture;

    static readonly (string Fr, string En)[] Pairs =
    [
        .. LinuxCatalog.Caches.SelectMany(c => new[] { (c.TitleFr, c.TitleEn), (c.ExplainFr, c.ExplainEn) }),
        .. DevAndAi.Rules.Select(r => (r.ExplainFr, r.ExplainEn)),
        DevAndAi.Locked, Leftovers.Title, Leftovers.Explain, Scanner.Sandbox,
    ];
    static readonly Dictionary<string, string> English = Pairs.DistinctBy(p => p.Fr).ToDictionary(p => p.Fr, p => p.En);
    static readonly Dictionary<string, string> French = Pairs.DistinctBy(p => p.En).ToDictionary(p => p.En, p => p.Fr);

    // GNOME and KDE count in powers of 1000, so sizes match the file manager.
    public static string Size(long n, bool french)
    {
        double value = n;
        string[] units = french ? ["o", "Ko", "Mo", "Go", "To", "Po"] : ["B", "KB", "MB", "GB", "TB", "PB"];
        int i = 0;
        while (value >= 1000 && i < units.Length - 1) { value /= 1000; i++; }
        return $"{value:0.#} {units[i]}";
    }

    public static string S(long n, bool french) => (french ? n > 1 : n != 1) ? "s" : "";

    /// Dates and numbers follow the language of the interface, not of the session.
    public static void UseCulture(bool french)
    {
        try
        {
            CultureInfo.DefaultThreadCurrentCulture = Session.TwoLetterISOLanguageName == (french ? "fr" : "en")
                ? Session : CultureInfo.GetCultureInfo(french ? "fr-FR" : "en-US");
        }
        catch (CultureNotFoundException) { } // no ICU data: keep the session format
    }

    public static void Translate(List<Item> rows, bool french)
    {
        var map = french ? French : English;
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            rows[i] = row with
            {
                Title = row.Page == Page.Cache ? map.GetValueOrDefault(row.Title, row.Title) : row.Title,
                Detail = row.Detail is { } detail ? map.GetValueOrDefault(detail, detail) : null
            };
        }
    }
}
