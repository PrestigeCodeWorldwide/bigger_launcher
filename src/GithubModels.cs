using System.Text.Json.Serialization;

namespace BiggerLauncher;

public enum LogLevel { Info, Success, Warning, Error }

public sealed record UpdateOptions(bool LuaScripts, bool NavMeshes);

public sealed record UpdateProgress(string Message, int Done, int Total);

public sealed record UpdateResult(int Checked, int Downloaded, int Skipped, int Failed, long Bytes);

public sealed record LauncherUpdate(string Version, string DownloadUrl, string Tag);

internal sealed class GitTreeResponse
{
    [JsonPropertyName("tree")]
    public List<GitTreeEntry> Tree { get; set; } = new();

    [JsonPropertyName("truncated")]
    public bool Truncated { get; set; }
}

internal sealed class GitTreeEntry
{
    [JsonPropertyName("path")]
    public string Path { get; set; } = "";

    [JsonPropertyName("type")]
    public string Type { get; set; } = "";

    [JsonPropertyName("sha")]
    public string Sha { get; set; } = "";

    [JsonPropertyName("size")]
    public long Size { get; set; }
}

internal sealed class LauncherSettings
{
    public bool UpdateLua { get; set; } = true;
    public bool UpdateNavMeshes { get; set; } = true;
}
