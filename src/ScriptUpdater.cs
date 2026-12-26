using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace BiggerLauncher;

/// <summary>
/// Downloads Lua scripts and navmeshes from PrestigeCodeWorldwide/lua_scripts.
/// </summary>
public sealed class ScriptUpdater
{
    private const string Owner = "PrestigeCodeWorldwide";
    private const string Repo = "lua_scripts";
    private const string Branch = "master";
    private const string TreeUrl =
        $"https://api.github.com/repos/{Owner}/{Repo}/git/trees/{Branch}?recursive=1";
    private const string RawBaseUrl =
        $"https://raw.githubusercontent.com/{Owner}/{Repo}/{Branch}/";

    private readonly HttpClient _http;

    public ScriptUpdater(HttpClient http) => _http = http;

    public static string LuaDir(string root) => Path.Combine(root, "lua");
    public static string MeshesDir(string root) => Path.Combine(root, "resources", "MQ2Nav");

    public async Task<UpdateResult> UpdateAsync(
        string root,
        UpdateOptions options,
        IProgress<UpdateProgress>? progress,
        Action<string, LogLevel> log,
        CancellationToken ct)
    {
        string luaDir = LuaDir(root);
        string meshesDir = MeshesDir(root);

        if (options.LuaScripts && !Directory.Exists(luaDir))
            throw new DirectoryNotFoundException(
                $"Could not find the lua folder: {luaDir}\nPlace BiggerLauncher.exe in your MacroQuest root folder (next to 'lua').");

        if (options.NavMeshes && !Directory.Exists(meshesDir))
            throw new DirectoryNotFoundException(
                $"Could not find the navmesh folder: {meshesDir}\nExpected 'resources\\MQ2Nav' next to BiggerLauncher.exe.");

        log("Fetching file list from GitHub...", LogLevel.Info);
        var tree = await GetTreeAsync(ct);
        if (tree.Truncated)
            log("Warning: GitHub returned a truncated file list; some files may be missed.", LogLevel.Warning);

        var targets = new List<(string RemotePath, string Sha, string LocalPath)>();
        foreach (var entry in tree.Tree)
        {
            if (!string.Equals(entry.Type, "blob", StringComparison.OrdinalIgnoreCase))
                continue;
            if (string.IsNullOrWhiteSpace(entry.Path) || string.IsNullOrWhiteSpace(entry.Sha))
                continue;
            if (IsExcluded(entry.Path))
                continue;

            string normalized = entry.Path.Replace('\\', '/');
            bool inNavFolder =
                normalized.StartsWith("navmeshes/", StringComparison.OrdinalIgnoreCase) ||
                normalized.StartsWith("MQ2Nav/", StringComparison.OrdinalIgnoreCase);
            bool isMesh = normalized.EndsWith(".navmesh", StringComparison.OrdinalIgnoreCase);

            // The navmeshes/ folder is reserved for mesh files; ignore any other files there.
            if (inNavFolder && !isMesh) continue;

            if (isMesh)
            {
                // Any .navmesh file (in navmeshes/, root, or any subfolder) is copied flat
                // into resources\MQ2Nav, which is where MQ2Nav expects to find meshes.
                if (!options.NavMeshes) continue;
                string name = Path.GetFileName(normalized.Replace('/', Path.DirectorySeparatorChar));
                if (!IsSafeFileName(name)) continue;
                targets.Add((entry.Path, entry.Sha, Path.Combine(meshesDir, name)));
            }
            else
            {
                if (!options.LuaScripts) continue;
                string? rel = SafeRelativePath(entry.Path);
                if (rel is null) continue;
                targets.Add((entry.Path, entry.Sha, Path.Combine(luaDir, rel)));
            }
        }

        int downloaded = 0, skipped = 0, failed = 0;
        long bytes = 0;

        log($"Found {targets.Count} file(s) to check.", LogLevel.Info);

        for (int i = 0; i < targets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var (remotePath, sha, localPath) = targets[i];
            progress?.Report(new UpdateProgress(remotePath, i, targets.Count));

            try
            {
                if (File.Exists(localPath) && GitBlobSha1(File.ReadAllBytes(localPath)) == sha)
                {
                    skipped++;
                    continue;
                }

                byte[] data = await DownloadWithRetryAsync(RawBaseUrl + EncodePath(remotePath), ct);
                string? dir = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

                string temp = localPath + ".biggerlauncher.tmp";
                try
                {
                    await File.WriteAllBytesAsync(temp, data, ct);
                    File.Move(temp, localPath, overwrite: true);
                }
                finally
                {
                    if (File.Exists(temp)) File.Delete(temp);
                }

                downloaded++;
                bytes += data.Length;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                failed++;
                log($"Failed: {remotePath} - {ex.Message}", LogLevel.Error);
            }
        }

        progress?.Report(new UpdateProgress("Done", targets.Count, targets.Count));
        var result = new UpdateResult(targets.Count, downloaded, skipped, failed, bytes);
        log($"Finished: {downloaded} updated, {skipped} unchanged, {failed} failed " +
            $"({FormatBytes(bytes)} downloaded).", failed > 0 ? LogLevel.Warning : LogLevel.Success);
        return result;
    }

    private async Task<GitTreeResponse> GetTreeAsync(CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(TreeUrl, ct);
                if (resp.StatusCode == System.Net.HttpStatusCode.Forbidden &&
                    (await resp.Content.ReadAsStringAsync(ct)).Contains("rate limit", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException("GitHub API rate limit reached. Try again later.");
                }
                resp.EnsureSuccessStatusCode();
                string json = await resp.Content.ReadAsStringAsync(ct);
                return JsonSerializer.Deserialize<GitTreeResponse>(json)
                    ?? throw new InvalidOperationException("Could not parse GitHub file list.");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
                if (ex.Message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)) throw;
                await Task.Delay(500 * (attempt + 1), ct);
            }
        }
        throw new InvalidOperationException("Failed to fetch file list from GitHub: " + last?.Message, last);
    }

    private async Task<byte[]> DownloadWithRetryAsync(string url, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var resp = await _http.GetAsync(url, ct);
                resp.EnsureSuccessStatusCode();
                return await resp.Content.ReadAsByteArrayAsync(ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                last = ex;
                await Task.Delay(400 * (attempt + 1), ct);
            }
        }
        throw new InvalidOperationException("Download failed: " + last?.Message, last);
    }

    private static string GitBlobSha1(byte[] content)
    {
        byte[] prefix = Encoding.ASCII.GetBytes($"blob {content.Length}\0");
        byte[] buffer = new byte[prefix.Length + content.Length];
        Buffer.BlockCopy(prefix, 0, buffer, 0, prefix.Length);
        Buffer.BlockCopy(content, 0, buffer, prefix.Length, content.Length);
        return Convert.ToHexString(SHA1.HashData(buffer)).ToLowerInvariant();
    }

    private static bool IsExcluded(string path)
    {
        string p = path.Replace('\\', '/');
        if (p.StartsWith(".github/", StringComparison.OrdinalIgnoreCase)) return true;
        string name = Path.GetFileName(p);
        if (name.StartsWith('.')) return true;
        return name.Equals("README.md", StringComparison.OrdinalIgnoreCase)
            || name.Equals("repo.zip", StringComparison.OrdinalIgnoreCase)
            || name.Equals("LICENSE", StringComparison.OrdinalIgnoreCase)
            || name.Equals("LICENSE.md", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsSafeFileName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
        && name != "." && name != "..";

    private static string? SafeRelativePath(string relative)
    {
        string[] parts = relative.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        foreach (string part in parts)
        {
            if (part == "." || part == ".." || !IsSafeFileName(part)) return null;
        }
        return Path.Combine(parts);
    }

    private static string EncodePath(string path) =>
        string.Join("/", path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString));

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:F1} KB";
        if (bytes < 1024L * 1024 * 1024) return $"{bytes / (1024.0 * 1024):F1} MB";
        return $"{bytes / (1024.0 * 1024 * 1024):F2} GB";
    }
}
