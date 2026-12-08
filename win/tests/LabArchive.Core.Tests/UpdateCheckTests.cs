using System.Net;
using LabArchive.Core;

namespace LabArchive.Core.Tests;

public class ReleaseNotesTests
{
    private const string Notes = """
        # 0.2.0
        - 修复 A
        - 新增 B

        ## 细节

        # 0.1.0
        - 旧改动
        """;

    [Fact]
    public void Section_stops_at_the_next_heading_and_skips_blank_lines()
    {
        Assert.Equal(
            new[] { "- 修复 A", "- 新增 B", "## 细节" },
            ReleaseNotes.Parse(Notes, "0.2.0"));
    }

    [Fact]
    public void Unknown_version_has_no_section()
    {
        Assert.Null(ReleaseNotes.Parse(Notes, "0.3.0"));
    }

    [Theory]
    [InlineData("win-v0.2.0", "0.2.0")]
    [InlineData("v0.2.0", "0.2.0")]
    [InlineData(" 0.2.0 ", "0.2.0")]
    public void Tag_decoration_is_removed(string tag, string version)
    {
        Assert.Equal(version, VersionRules.Clean(tag));
    }

    [Theory]
    [InlineData("0.2.0", "0.1.0", true)]
    [InlineData("0.1.0", "0.1.0", false)]
    [InlineData("0.1.0", "0.2.0", false)]
    [InlineData("0.10.0", "0.9.0", true)]
    [InlineData("0.2", "0.2.0", false)]
    public void Version_comparison_is_numeric(string remote, string local, bool newer)
    {
        Assert.Equal(newer, VersionRules.IsNewer(remote, local));
    }
}

public class ReleaseTagsTests
{
    private const string Listing = """
        <a href="/fengtong2001-ui/LabArchive/releases/tag/v1.0.5">v1.0.5</a>
        <a href="/fengtong2001-ui/LabArchive/releases/tag/win-v0.2.0">win-v0.2.0</a>
        <a href="/fengtong2001-ui/LabArchive/releases/tag/win-v0.1.0">win-v0.1.0</a>
        """;

    [Fact]
    public void Newest_tag_for_the_platform_is_picked()
    {
        Assert.Equal("win-v0.2.0", ReleaseTags.Newest(Listing, "win-v"));
        Assert.Equal("v1.0.5", ReleaseTags.Newest(Listing, "v"));
    }

    [Fact]
    public void A_prefix_that_only_appears_inside_another_tag_is_not_matched()
    {
        Assert.Null(ReleaseTags.Newest(Listing, "linux-v"));
    }

    [Fact]
    public void An_empty_page_has_no_tags()
    {
        Assert.False(ReleaseTags.HasAnyTag("<html></html>"));
        Assert.True(ReleaseTags.HasAnyTag(Listing));
    }
}

public class UpdateCheckerTests
{
    private const string Repository = "fengtong2001-ui/LabArchive";
    private const string Notes = """
        # 0.2.0
        - 修复 A
        - 新增 B

        # 0.1.0
        - 旧改动
        """;

    private const string Listing = """
        <a href="/fengtong2001-ui/LabArchive/releases/tag/v1.0.5">v1.0.5</a>
        <a href="/fengtong2001-ui/LabArchive/releases/tag/win-v0.2.0">win-v0.2.0</a>
        <a href="/fengtong2001-ui/LabArchive/releases/tag/win-v0.1.0">win-v0.1.0</a>
        """;

    private static UpdateChecker Checker(HttpClient http, string current = "0.1.0") =>
        new(http, Repository, UpdateChecker.WindowsNotesPath, "LabArchive-win-{version}-x64.zip",
            current, UpdateChecker.WindowsTagPrefix);

    private static bool IsListing(HttpRequestMessage request) =>
        request.RequestUri!.Host == "github.com";

    [Fact]
    public async Task Newer_release_returns_platform_asset_and_this_versions_notes()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new FakeHandler(request =>
        {
            requests.Add($"{request.Method} {request.RequestUri}");
            if (IsListing(request))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Listing) };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Notes) };
        }));

        AvailableUpdate? update = await Checker(http).CheckAsync();

        Assert.NotNull(update);
        Assert.Equal("0.2.0", update!.Version);
        Assert.Equal(new[] { "- 修复 A", "- 新增 B" }, update.Lines);
        Assert.Equal(
            $"https://github.com/{Repository}/releases/download/win-v0.2.0/LabArchive-win-0.2.0-x64.zip",
            update.Download.ToString());
        Assert.Contains($"GET https://raw.githubusercontent.com/{Repository}/win-v0.2.0/win/RELEASENOTES.md", requests);
    }

    [Fact]
    public async Task A_newer_release_of_the_other_platform_is_ignored()
    {
        using var http = new HttpClient(new FakeHandler(request =>
            IsListing(request)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Listing) }
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Notes) }));

        AvailableUpdate? update = await Checker(http, "0.2.0").CheckAsync();

        // v1.0.5 is newer by number but belongs to macOS, so nothing is offered.
        Assert.Null(update);
    }

    [Fact]
    public async Task Same_or_older_release_is_not_offered()
    {
        int noteRequests = 0;
        using var http = new HttpClient(new FakeHandler(request =>
        {
            if (IsListing(request))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Listing) };
            noteRequests++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        Assert.Null(await Checker(http, "0.2.0").CheckAsync());
        Assert.Equal(0, noteRequests);
    }

    [Fact]
    public async Task Missing_notes_fall_back_to_a_plain_sentence()
    {
        using var http = new HttpClient(new FakeHandler(request =>
            IsListing(request)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Listing) }
                : new HttpResponseMessage(HttpStatusCode.NotFound)));

        AvailableUpdate? update = await Checker(http).CheckAsync();

        Assert.NotNull(update);
        Assert.Equal(new[] { "这个版本没有写更新说明。" }, update!.Lines);
    }

    [Fact]
    public async Task A_listing_without_this_platforms_tag_offers_nothing()
    {
        const string macOnly = """
            <a href="/fengtong2001-ui/LabArchive/releases/tag/v1.0.5">v1.0.5</a>
            """;
        using var http = new HttpClient(new FakeHandler(request =>
            IsListing(request)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(macOnly) }
                : new HttpResponseMessage(HttpStatusCode.OK)));

        Assert.Null(await Checker(http, "0.1.0").CheckAsync());
    }

    [Fact]
    public async Task An_unreachable_listing_is_reported_as_a_failure()
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound)));
        await Assert.ThrowsAsync<HttpRequestException>(() => Checker(http).CheckAsync());
    }

    [Fact]
    public async Task Later_pages_are_searched_when_the_first_one_has_no_match()
    {
        const string first = """
            <a href="/fengtong2001-ui/LabArchive/releases/tag/v1.0.5">v1.0.5</a>
            """;
        const string second = """
            <a href="/fengtong2001-ui/LabArchive/releases/tag/win-v0.3.0">win-v0.3.0</a>
            """;
        using var http = new HttpClient(new FakeHandler(request =>
        {
            if (!IsListing(request)) return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Notes) };
            string body = request.RequestUri!.Query.Contains("page=2") ? second : first;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) };
        }));

        AvailableUpdate? update = await Checker(http).CheckAsync();

        Assert.NotNull(update);
        Assert.Equal("0.3.0", update!.Version);
    }
}

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(_handler(request));
}
