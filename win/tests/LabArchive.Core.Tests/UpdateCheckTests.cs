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

    private static UpdateChecker Checker(HttpClient http, string current = "0.1.0") =>
        new(http, Repository, UpdateChecker.WindowsNotesPath, "LabArchive-win-{version}-x64.zip", current);

    [Fact]
    public async Task Newer_release_returns_platform_asset_and_this_versions_notes()
    {
        var requests = new List<string>();
        using var http = new HttpClient(new FakeHandler(request =>
        {
            requests.Add($"{request.Method} {request.RequestUri}");
            if (request.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = new HttpRequestMessage(
                        HttpMethod.Head, $"https://github.com/{Repository}/releases/tag/win-v0.2.0"),
                };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Notes) };
        }));

        AvailableUpdate? update = await Checker(http).CheckAsync();

        Assert.NotNull(update);
        Assert.Equal("0.2.0", update!.Version);
        Assert.Equal(new[] { "- 修复 A", "- 新增 B" }, update.Lines);
        Assert.Equal(
            $"https://github.com/{Repository}/releases/download/win-v0.2.0/LabArchive-win-0.2.0-x64.zip",
            update.Download.ToString());
        Assert.Contains($"{HttpMethod.Get} https://raw.githubusercontent.com/{Repository}/win-v0.2.0/win/RELEASENOTES.md", requests);
    }

    [Fact]
    public async Task Same_or_older_release_is_not_offered()
    {
        int noteRequests = 0;
        using var http = new HttpClient(new FakeHandler(request =>
        {
            if (request.Method == HttpMethod.Head)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = new HttpRequestMessage(
                        HttpMethod.Head, $"https://github.com/{Repository}/releases/tag/win-v0.1.0"),
                };
            noteRequests++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        Assert.Null(await Checker(http, "0.1.0").CheckAsync());
        Assert.Equal(0, noteRequests);
    }

    [Fact]
    public async Task Missing_notes_fall_back_to_a_plain_sentence()
    {
        using var http = new HttpClient(new FakeHandler(request =>
            request.Method == HttpMethod.Head
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    RequestMessage = new HttpRequestMessage(
                        HttpMethod.Head, $"https://github.com/{Repository}/releases/tag/win-v0.2.0"),
                }
                : new HttpResponseMessage(HttpStatusCode.NotFound)));

        AvailableUpdate? update = await Checker(http).CheckAsync();

        Assert.NotNull(update);
        Assert.Equal(new[] { "这个版本没有写更新说明。" }, update!.Lines);
    }

    [Fact]
    public async Task A_page_without_a_tag_is_reported_as_a_failure()
    {
        using var http = new HttpClient(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        await Assert.ThrowsAsync<HttpRequestException>(() => Checker(http).CheckAsync());
    }
}

internal sealed class FakeHandler : HttpMessageHandler
{
    private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

    public FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) => _handler = handler;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(_handler(request));
}
