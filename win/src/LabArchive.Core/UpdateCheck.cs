using System.Text.RegularExpressions;

namespace LabArchive.Core;

/// <summary>
/// Release notes live as `# version` sections in a Markdown file inside the repository. The same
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

/// <summary>
/// Reads the public releases listing. Both platforms publish to the same page, so a build may only
/// consider tags carrying its own prefix; otherwise a macOS release would be offered to Windows
/// users with a download link that does not exist.
/// </summary>
public static class ReleaseTags
{
    private static readonly Regex TagLink = new("/releases/tag/([A-Za-z0-9._-]+)", RegexOptions.Compiled);

    public static bool HasAnyTag(string html) => TagLink.IsMatch(html);

    /// <summary>Newest tag on the page that carries <paramref name="prefix"/>, or null.</summary>
    public static string? Newest(string html, string prefix)
    {
        var pattern = new Regex("/releases/tag/(" + Regex.Escape(prefix) + "[0-9][0-9.]*)");
        string? best = null;
        foreach (Match match in pattern.Matches(html))
        {
            string tag = match.Groups[1].Value;
            if (best is null || VersionRules.IsNewer(VersionRules.Clean(tag), VersionRules.Clean(best)))
                best = tag;
        }
        return best;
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
    public const string MacTagPrefix = "v";
    public const string WindowsTagPrefix = "win-v";

    private const int PageLimit = 5;

    private readonly HttpClient _http;
    private readonly string _repository;
    private readonly string _notesPath;
    private readonly string _assetTemplate;
    private readonly string _currentVersion;
    private readonly string _tagPrefix;

    /// <param name="assetTemplate">Release asset name with a {version} placeholder.</param>
    /// <param name="tagPrefix">Tag prefix this platform publishes under, so other platforms are ignored.</param>
    public UpdateChecker(
        HttpClient http, string repository, string notesPath, string assetTemplate,
        string currentVersion, string tagPrefix)
    {
        _http = http;
        _repository = repository;
        _notesPath = notesPath;
        _assetTemplate = assetTemplate;
        _currentVersion = currentVersion;
        _tagPrefix = tagPrefix;
    }

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken ct = default)
    {
        string? tag = await LatestTagAsync(ct);
        if (tag is null) return null;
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

    /// <summary>Newest tag for this platform, or null when the project has published none.</summary>
    private async Task<string?> LatestTagAsync(CancellationToken ct)
    {
        string? best = null;
        for (int page = 1; page <= PageLimit; page++)
        {
            string url = page == 1
                ? $"https://github.com/{_repository}/releases"
                : $"https://github.com/{_repository}/releases?page={page}";
            using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
            request.Headers.UserAgent.ParseAdd("LabArchive");
            using HttpResponseMessage response = await _http.SendAsync(request, ct);
            if ((int)response.StatusCode != 200)
                throw new HttpRequestException("无法从 Releases 页面解析最新版本。");

            string html = await response.Content.ReadAsStringAsync(ct);
            string? candidate = ReleaseTags.Newest(html, _tagPrefix);
            if (candidate is not null &&
                (best is null || VersionRules.IsNewer(VersionRules.Clean(candidate), VersionRules.Clean(best))))
            {
                best = candidate;
            }
            // Releases are listed newest first, so the last page that still has tags is the end.
            if (!ReleaseTags.HasAnyTag(html)) break;
        }
        return best;
    }

    private async Task<IReadOnlyList<string>?> NotesAsync(string tag, string version, CancellationToken ct)
    {
        foreach (string url in new[]
                 {
                     $"https://raw.githubusercontent.com/{_repository}/{tag}/{_notesPath}",
                     $"https://github.com/{_repository}/raw/refs/tags/{tag}/{_notesPath}",
                 })
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(url));
                request.Headers.UserAgent.ParseAdd("LabArchive");
                using HttpResponseMessage response = await _http.SendAsync(request, ct);
                if ((int)response.StatusCode != 200) continue;
                string text = await response.Content.ReadAsStringAsync(ct);
                IReadOnlyList<string>? parsed = ReleaseNotes.Parse(text, version);
                if (parsed is not null) return parsed;
            }
            catch (HttpRequestException) { }
        }
        return null;
    }
}
