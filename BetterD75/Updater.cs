using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace BetterD75;

/// <summary>A newer version published on the project's GitHub Releases page.</summary>
public sealed record UpdateInfo(Version Version, string Notes, string SetupUrl, long SetupSize, string PageUrl);

/// <summary>
/// In-app updates: reads the latest release of the GitHub repository, downloads its BetterD75-Setup.exe and runs it
/// silently; the setup replaces the installed copy and starts the new version. Only https downloads from GitHub are used,
/// and the downloaded file must be a Better D75 setup of the announced version before it is run.
/// </summary>
public static class Updater
{
    public const string Repository = "Thypon22/weikav-d75-patch";
    private const string LatestApi = "https://api.github.com/repos/" + Repository + "/releases/latest";
    private const string SetupAsset = "BetterD75-Setup.exe";

    public static Version Current
    {
        get
        {
            var v = typeof(App).Assembly.GetName().Version ?? new Version(0, 0, 0);
            return new Version(v.Major, v.Minor, Math.Max(0, v.Build));
        }
    }

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("BetterD75-Updater");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>Returns the newer release, or null when this is the latest (or no release is published).</summary>
    public static async Task<UpdateInfo?> CheckAsync(CancellationToken ct = default)
    {
        using var resp = await Http.GetAsync(LatestApi, ct).ConfigureAwait(false);
        if (resp.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no release yet
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        var root = doc.RootElement;
        if (root.TryGetProperty("draft", out var d) && d.GetBoolean()) return null;
        if (root.TryGetProperty("prerelease", out var p) && p.GetBoolean()) return null;

        string tag = root.GetProperty("tag_name").GetString() ?? "";
        if (!TryParseVersion(tag, out var version) || version <= Current) return null;

        foreach (var asset in root.GetProperty("assets").EnumerateArray())
        {
            if (!string.Equals(asset.GetProperty("name").GetString(), SetupAsset, StringComparison.OrdinalIgnoreCase)) continue;
            string url = asset.GetProperty("browser_download_url").GetString() ?? "";
            if (!url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase)) return null;
            return new UpdateInfo(version,
                root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
                url, asset.GetProperty("size").GetInt64(),
                root.TryGetProperty("html_url", out var h) ? h.GetString() ?? "" : "");
        }
        return null; // release without a setup: nothing we can install
    }

    private static bool TryParseVersion(string tag, out Version version)
    {
        string s = tag.Trim().TrimStart('v', 'V');
        int dash = s.IndexOfAny(new[] { '-', '+', ' ' });
        if (dash > 0) s = s[..dash];
        if (Version.TryParse(s, out var v)) { version = new Version(v.Major, v.Minor, Math.Max(0, v.Build)); return true; }
        version = new Version(0, 0, 0);
        return false;
    }

    /// <summary>Downloads the setup to a temporary folder and checks it. <paramref name="progress"/> gets 0..1.</summary>
    public static async Task<string> DownloadAsync(UpdateInfo info, IProgress<double>? progress, CancellationToken ct = default)
    {
        string dir = Path.Combine(Path.GetTempPath(), "BetterD75-Update");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.GetFiles(dir, "*.exe")) { try { File.Delete(old); } catch { } }
        string file = Path.Combine(dir, $"BetterD75-Setup-{info.Version}.exe");

        using (var resp = await Http.GetAsync(info.SetupUrl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? info.SetupSize;
            await using var src = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            await using var dst = File.Create(file);
            var buffer = new byte[81920];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                await dst.WriteAsync(buffer.AsMemory(0, n), ct).ConfigureAwait(false);
                done += n;
                if (total > 0) progress?.Report(Math.Min(1, (double)done / total));
            }
        }

        // the file must be the setup announced by the release, not something else
        var fi = new FileInfo(file);
        if (info.SetupSize > 0 && fi.Length != info.SetupSize) throw new IOException("Download incomplete");
        var ver = FileVersionInfo.GetVersionInfo(file);
        if (ver.ProductName != "Better D75" || !TryParseVersion(ver.ProductVersion ?? "", out var fileVersion) || fileVersion != info.Version)
            throw new IOException("The downloaded file is not the expected Better D75 setup");
        return file;
    }

    /// <summary>Starts the downloaded setup in silent mode; it closes this app, installs and starts the new version.</summary>
    public static void RunSetup(string setupFile)
    {
        Process.Start(new ProcessStartInfo(setupFile, "/silent /relaunch") { UseShellExecute = true });
    }
}
