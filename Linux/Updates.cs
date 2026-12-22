using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Purge.Linux;

sealed record LinuxReleaseInfo(string Version, string ReleaseUrl, string? AssetName, string? AssetUrl, string? Sha256);

static class LinuxUpdater
{
    public static readonly string CurrentVersion = ReadAssemblyVersion();
    const string LatestApi = "https://api.github.com/repos/stvekoulo/purge/releases/latest";

    static string ReadAssemblyVersion()
    {
        var raw = typeof(LinuxUpdater).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(raw)) return "0.0.0";
        int plus = raw.IndexOf('+');
        return plus >= 0 ? raw[..plus] : raw;
    }

    static readonly HttpClient Http = CreateClient();
    static HttpClient CreateClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"Purge-Linux/{CurrentVersion}");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return client;
    }

    /// Set by the AppImage runtime: the path of the image itself, not of its temporary mount.
    public static string? AppImage => Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : null;

    public static string PreferredPackageExt(string distro) => AppImage != null ? ".AppImage" : DistroPackageExt(distro);

    public static string DistroPackageExt(string distro)
    {
        var lower = distro.ToLowerInvariant();
        if (lower.Contains("fedora") || lower.Contains("red hat") || lower.Contains("centos") || lower.Contains("suse") || lower.Contains("rocky") || lower.Contains("alma"))
            return ".rpm";
        if (lower.Contains("ubuntu") || lower.Contains("debian") || lower.Contains("zorin") || lower.Contains("mint") || lower.Contains("pop!_os") || lower.Contains("elementary"))
            return ".deb";
        // Derivatives keep the marker file of the distribution they come from.
        if (File.Exists("/etc/debian_version")) return ".deb";
        if (File.Exists("/etc/redhat-release")) return ".rpm";
        return ".tar.gz";
    }

    public static string CurrentArch() => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";

    public static LinuxReleaseInfo? ParseRelease(string json, string currentVersion, string arch, string preferredExt)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
        var htmlUrl = root.TryGetProperty("html_url", out var url) ? url.GetString() ?? "" : "";
        if (!htmlUrl.StartsWith("https://github.com/stvekoulo/purge/", StringComparison.OrdinalIgnoreCase))
            htmlUrl = "https://github.com/stvekoulo/purge/releases/latest";
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;

        string? bestName = null, bestUrl = null, bestSha = null, version = null;
        foreach (var ext in new[] { preferredExt, ".tar.gz" }.Distinct())
        {
            var suffix = $"-linux-{arch}{ext}";
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                var dl = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (!name.StartsWith("Purge-", StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal))
                    continue;
                if (!dl.StartsWith("https://github.com/stvekoulo/purge/releases/download/", StringComparison.OrdinalIgnoreCase))
                    continue;
                version = name["Purge-".Length..^suffix.Length];
                bestName = name;
                bestUrl = dl;
                if (asset.TryGetProperty("digest", out var dig) && dig.GetString() is { } s && s.StartsWith("sha256:", StringComparison.Ordinal))
                    bestSha = s[7..];
                break;
            }
            if (bestName != null) break;
        }
        if (version == null) return null;
        return CompareLinuxVersions(version, currentVersion) > 0
            ? new LinuxReleaseInfo(version, htmlUrl, bestName, bestUrl, bestSha)
            : new LinuxReleaseInfo(currentVersion, htmlUrl, null, null, null);
    }

    public static int CompareLinuxVersions(string a, string b)
    {
        var (aCore, aPre) = SplitVersion(a);
        var (bCore, bPre) = SplitVersion(b);
        int len = Math.Max(aCore.Length, bCore.Length);
        for (int i = 0; i < len; i++)
        {
            int av = i < aCore.Length ? aCore[i] : 0;
            int bv = i < bCore.Length ? bCore[i] : 0;
            if (av != bv) return av.CompareTo(bv);
        }
        if (aPre == bPre) return 0;
        if (aPre.Length == 0) return 1;
        if (bPre.Length == 0) return -1;
        return ComparePrerelease(aPre.Split('.'), bPre.Split('.'));
    }

    // SemVer 2.0 §11: numeric identifiers compare as numbers (preview.10 > preview.3),
    // numbers sort before text, and a longer list wins when all shared parts match.
    static int ComparePrerelease(string[] a, string[] b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            bool aNum = long.TryParse(a[i], out var an), bNum = long.TryParse(b[i], out var bn);
            int c = aNum && bNum ? an.CompareTo(bn) : aNum ? -1 : bNum ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    static (int[] Core, string Pre) SplitVersion(string raw)
    {
        var clean = raw.Trim().TrimStart('v', 'V');
        int dash = clean.IndexOf('-');
        var core = (dash >= 0 ? clean[..dash] : clean).Split('.').Select(p => int.TryParse(p, out var n) ? n : 0).ToArray();
        var pre = dash >= 0 ? clean[(dash + 1)..] : "";
        return (core, pre);
    }

    public static async Task<(LinuxReleaseInfo? Info, string? Error)> CheckAsync(string distro, CancellationToken token = default)
    {
        try
        {
            using var response = await Http.GetAsync(LatestApi, token);
            response.EnsureSuccessStatusCode();
            var json = await response.Content.ReadAsStringAsync(token);
            return (ParseRelease(json, CurrentVersion, CurrentArch(), PreferredPackageExt(distro)), null);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException
            or InvalidOperationException or KeyNotFoundException)
        {
            return (null, ex.Message);
        }
    }
}
