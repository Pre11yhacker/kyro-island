using System.Reflection;
using System.Text.Json;

namespace DynamicIsland.Services;

/// <summary>
/// Version information retained for local diagnostics and the built-in change notice.
/// Island builds do not check or download releases from an upstream repository.
/// </summary>
public static class Updater
{
    public static string ReleasesPage => string.Empty;

    public sealed record UpdateInfo(Version Version, string Tag, string? SetupUrl, long SetupSize, string? Sha256, string PageUrl);

    public static Version Current
    {
        get
        {
            // ATOLL_FAKE_VERSION=1.0.0 pretends to be an older build (for testing the updater)
            if (Version.TryParse(Environment.GetEnvironmentVariable("ATOLL_FAKE_VERSION"), out var fake)) return fake;
            var v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    /// <summary>True when this copy was installed with the setup (so it can update itself).</summary>
    public static bool CanSelfUpdate => Uninstaller.InstalledUninstaller != null && !Uninstaller.IsDevBuild;

    /// <summary>Automatic release checks are disabled in this locally maintained build.</summary>
    public static Task<UpdateInfo?> CheckAsync(CancellationToken ct = default) => Task.FromResult<UpdateInfo?>(null);

    /// <summary>GitHub's answer about the latest release: the update, or null when it is not newer than <paramref name="current"/>.</summary>
    internal static UpdateInfo? Parse(string json, Version current)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var latest)) return null;
        latest = new Version(latest.Major, latest.Minor, Math.Max(0, latest.Build));
        if (latest <= current) return null;

        string? url = null, sha = null;
        long size = 0;
        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            var name = asset.GetProperty("name").GetString() ?? "";
            if (!name.EndsWith("-setup.exe", StringComparison.OrdinalIgnoreCase)) continue;
            url = asset.GetProperty("browser_download_url").GetString();
            size = asset.GetProperty("size").GetInt64();
            if (asset.TryGetProperty("digest", out var d) && d.GetString() is string digest && digest.StartsWith("sha256:"))
                sha = digest["sha256:".Length..];
            break;
        }
        var page = root.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage;
        return new UpdateInfo(latest, tag, url, size, sha, page);
    }

    /// <summary>There is no release host configured for this locally maintained build.</summary>
    public static Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default) =>
        Task.FromException<string>(new NotSupportedException("Island updates are installed from a local build."));

    /// <summary>Self-updating is disabled until Island has its own release host.</summary>
    public static void Install(string setupPath) =>
        throw new NotSupportedException("Island updates are installed from a local build.");
}
