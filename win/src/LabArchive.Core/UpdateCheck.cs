namespace LabArchive.Core;

/// <summary>
/// Update notes live as `# version` sections in a Markdown file inside the repository. The same
/// parser serves the "what changed" dialog shown after an upgrade and the online update prompt.
/// </summary>
public static class ReleaseNotes
{
    public static IReadOnlyList<string>? Parse(string text, string version)
    {
        var result = new List<string>();
        bool found = false;
        foreach (string raw in text.Split('\n'))
        {
            string line = raw.Trim();
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                if (found) break;
                found = line[2..].Trim() == version;
                continue;
            }
            if (found && line.Length != 0) result.Add(line);
        }
        return found && result.Count != 0 ? result : null;
    }
}

public static class VersionRules
{
    /// <summary>Strips the tag decoration: "win-v0.2.0" and "v0.2.0" both become "0.2.0".</summary>
    public static string Clean(string tag)
    {
        string text = tag.Trim();
        if (text.StartsWith("win-", StringComparison.OrdinalIgnoreCase)) text = text[4..];
        return text.Trim('v', 'V', ' ');
    }

    public static bool IsNewer(string remote, string local)
    {
        int[] a = Numbers(remote), b = Numbers(local);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            int x = i < a.Length ? a[i] : 0, y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    private static int[] Numbers(string text)
    {
        var parts = new List<int>();
        foreach (string part in Clean(text).Split('.'))
        {
            int value = 0;
            foreach (char ch in part)
            {
                if (!char.IsAsciiDigit(ch)) break;
                value = value * 10 + (ch - '0');
            }
            parts.Add(value);
        }
        return parts.ToArray();
    }
}

public sealed record AvailableUpdate(string Version, IReadOnlyList<string> Lines, Uri Download);

/// <summary>
/// Reads only public web pages and repository files: no GitHub API call, no silent download and no
/// self-replacement. The browser opens the release asset and the person installs it.
/// </summary>
public sealed class UpdateChecker
{
    public const string MacNotesPath = "mac/Resources/ReleaseNotes.md";
    public const string WindowsNotesPath = "win/RELEASENOTES.md";

    private readonly HttpClient _http;
    private readonly string _repository;
    private readonly string _notesPath;
    private readonly string _assetTemplate;
    private readonly string _currentVersion;

    /// <param name="assetTemplate">Release asset name with a {version} placeholder.</param>
    public UpdateChecker(
        HttpClient http, string repository, string notesPath, string assetTemplate, string currentVersion)
    {
        _http = http;
        _repository = repository;
        _notesPath = notesPath;
        _assetTemplate = assetTemplate;
        _currentVersion = currentVersion;
    }

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
    {
        string tag = await LatestTagAsync(ct);
        string version = VersionRules.Clean(tag);
        if (!VersionRules.IsNewer(version, _currentVersion)) return null;

        IReadOnlyList<string> lines;
        try
        {
            lines = await NotesAsync(tag, version, ct) ?? Array.Empty<string>();
        }
        catch (HttpRequestException)
        {
            lines = Array.Empty<string>();
        }
        if (lines.Count == 0) lines = new[] { "这个版本没有写更新说明。" };

        string asset = _assetTemplate.Replace("{version}", version, StringComparison.Ordinal);
        var download = new Uri($"https://github.com/{_repository}/releases/download/{tag}/{asset}");
        return new AvailableUpdate(version, lines, download);
    }

    private async Task<string> LatestTagAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head,
            new Uri($"https://github.com/{_repository}/releases/latest"));
        request.Headers.UserAgent.ParseAdd("LabArchive");
        using HttpResponseMessage response = await _http.SendAsync(request, ct);
        Uri? final = response.RequestMessage?.RequestUri;
        // "releases/latest" redirects to "releases/tag/<tag>".
        string[] parts = final?.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries) ?? Array.Empty<string>();
        if ((int)response.StatusCode != 200 || parts.Length < 2 || parts[^2] != "tag")
            throw new HttpRequestException("无法从 Releases 页面解析最新版本。");
        return parts[^1];
    }

    private async Task<IReadOnlyList<string>?> NotesAsync(string tag, string version, CancellationToken ct)
    {
        string url = $"https://raw.githubusercontent.com/{_repository}/{tag}/{_notesPath}";
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
        request.Headers.UserAgent.ParseAdd("LabArchive");
        using HttpResponseMessage response = await _http.SendAsync(request, ct);
        if ((int)response.StatusCode != 200) return null;
        string text = await response.Content.ReadAsStringAsync(ct);
        return ReleaseNotes.Parse(text, version);
    }
}
