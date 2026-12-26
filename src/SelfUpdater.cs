using System.Diagnostics;
using System.Reflection;
using System.Text.Json;

namespace BiggerLauncher;

/// <summary>
/// Checks the latest GitHub Release on bigger_launcher for a newer BiggerLauncher.exe
/// and replaces the running executable after exit.
/// </summary>
public sealed class SelfUpdater
{
    private const string ReleasesApiUrl =
        "https://api.github.com/repos/PrestigeCodeWorldwide/bigger_launcher/releases/latest";
    private const string AssetName = "BiggerLauncher.exe";

    private readonly HttpClient _http;

    public SelfUpdater(HttpClient http) => _http = http;

    public static Version CurrentVersion
    {
        get
        {
            Version v = Assembly.GetExecutingAssembly().GetName().Version ?? new Version(1, 0, 0);
            return Normalize(v);
        }
    }

    private static Version Normalize(Version v) =>
        new(v.Major, v.Minor, Math.Max(0, v.Build), Math.Max(0, v.Revision));

    public async Task<LauncherUpdate?> CheckAsync(CancellationToken ct)
    {
        using var resp = await _http.GetAsync(ReleasesApiUrl, ct);
        resp.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;

        string tag = root.GetProperty("tag_name").GetString()?.Trim() ?? "";
        string versionText = tag.TrimStart('v', 'V');
        if (!Version.TryParse(versionText, out Version? remote)) return null;
        if (Normalize(remote) <= CurrentVersion) return null;

        if (!root.TryGetProperty("assets", out var assets)) return null;
        foreach (var asset in assets.EnumerateArray())
        {
            if (string.Equals(asset.GetProperty("name").GetString(), AssetName, StringComparison.OrdinalIgnoreCase))
            {
                string? url = asset.GetProperty("browser_download_url").GetString();
                if (!string.IsNullOrEmpty(url))
                    return new LauncherUpdate(versionText, url, tag);
            }
        }
        return null;
    }

    public async Task ApplyAsync(LauncherUpdate update, string exePath, CancellationToken ct)
    {
        using var resp = await _http.GetAsync(update.DownloadUrl, ct);
        resp.EnsureSuccessStatusCode();
        byte[] data = await resp.Content.ReadAsByteArrayAsync(ct);

        if (data.Length < 1_000_000 || data[0] != (byte)'M' || data[1] != (byte)'Z')
            throw new InvalidOperationException("Downloaded launcher update is not a valid executable.");

        string newPath = exePath + ".new";
        await File.WriteAllBytesAsync(newPath, data, ct);

        int pid = Environment.ProcessId;
        string psScript =
            $"Wait-Process -Id {pid} -ErrorAction SilentlyContinue; " +
            "Start-Sleep -Milliseconds 700; " +
            $"Move-Item -LiteralPath '{Esc(newPath)}' -Destination '{Esc(exePath)}' -Force; " +
            $"Start-Process -FilePath '{Esc(exePath)}'";

        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden,
        };
        psi.ArgumentList.Add("-NoProfile");
        psi.ArgumentList.Add("-WindowStyle");
        psi.ArgumentList.Add("Hidden");
        psi.ArgumentList.Add("-Command");
        psi.ArgumentList.Add(psScript);
        Process.Start(psi);

        Application.Exit();
    }

    private static string Esc(string s) => s.Replace("'", "''");
}
