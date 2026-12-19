using System.Net;
using Notch.Core.Updates;

namespace Notch.Core.Tests;

public class GitHubReleasesTests
{
    [Theory]
    [InlineData("https://github.com/acme/hello/releases/tag/v1.2.0", "v1.2.0")]
    [InlineData("https://github.com/acme/hello/releases/tag/release%2F2", "release/2")]
    [InlineData("/acme/hello/releases/tag/v3", "v3")]
    [InlineData("https://github.com/acme/hello/releases", null)]
    [InlineData(null, null)]
    public void Reads_the_tag_from_where_latest_redirects(string? location, string? expected) =>
        Assert.Equal(expected, GitHubReleases.TagFromLocation(location is null ? null : new Uri(location, UriKind.RelativeOrAbsolute)));

    [Fact]
    public void The_release_page_lists_its_files_with_their_digests()
    {
        string a = new('a', 64), b = new('b', 64);
        string html = $"""
            <a href="/acme/hello/releases/download/v2/hello-2.zip">hello-2.zip</a><span>sha256:{a}</span><span>sha256:{a}</span>
            <a href="/acme/hello/releases/download/v2/notes%20v2.txt">notes</a>
            <a href="/other/repo/releases/download/v2/evil.zip">elsewhere</a><span>sha256:{b}</span>
            <a href="/acme/hello/archive/refs/tags/v2.zip">Source code</a>
            """;

        IReadOnlyList<ReleaseAsset> assets = GitHubReleases.ParseAssetsPage(html, "acme", "hello", "v2");

        Assert.Equal(2, assets.Count);
        Assert.Equal(new ReleaseAsset("hello-2.zip", "https://github.com/acme/hello/releases/download/v2/hello-2.zip", "sha256:" + a), assets[0]);
        Assert.Equal("notes v2.txt", assets[1].Name);
        Assert.Null(assets[1].Digest);
    }

    [Fact]
    public void A_used_up_limit_is_read_from_the_headers()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
        response.Headers.Add("x-ratelimit-remaining", "0");
        response.Headers.Add("x-ratelimit-reset", "1900000000");

        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1900000000), GitHubReleases.LimitResetOf(response));
    }

    [Fact]
    public void Other_refusals_are_not_the_limit()
    {
        using var forbidden = new HttpResponseMessage(HttpStatusCode.Forbidden);
        forbidden.Headers.Add("x-ratelimit-remaining", "12");
        using var ok = new HttpResponseMessage(HttpStatusCode.OK);

        Assert.Null(GitHubReleases.LimitResetOf(forbidden));
        Assert.Null(GitHubReleases.LimitResetOf(ok));
    }

    [Fact]
    public async Task A_fresh_answer_is_used_again_without_asking()
    {
        int calls = 0;
        using var http = new HttpClient(new Handler(_ =>
        {
            calls++;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"n\":1}"), Headers = { ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"a\"") } };
        }));

        Assert.Equal("{\"n\":1}", await GitHubReleases.GetApiAsync(http, "https://api.github.com/x", "test"));
        Assert.Equal("{\"n\":1}", await GitHubReleases.GetApiAsync(http, "https://api.github.com/x", "test"));
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task A_stale_answer_is_asked_for_again_with_its_etag_and_kept_when_not_modified()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Func<DateTimeOffset> clock = GitHubReleases.Now;
        GitHubReleases.Now = () => now;
        try
        {
            string? sentTag = null;
            using var http = new HttpClient(new Handler(request =>
            {
                sentTag = request.Headers.IfNoneMatch.FirstOrDefault()?.ToString();
                return sentTag is null
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("body"), Headers = { ETag = new System.Net.Http.Headers.EntityTagHeaderValue("\"v1\"") } }
                    : new HttpResponseMessage(HttpStatusCode.NotModified);
            }));

            await GitHubReleases.GetApiAsync(http, "https://api.github.com/y", "test");
            now += TimeSpan.FromHours(1);
            Assert.Equal("body", await GitHubReleases.GetApiAsync(http, "https://api.github.com/y", "test"));
            Assert.Equal("\"v1\"", sentTag);
        }
        finally
        {
            GitHubReleases.Now = clock;
        }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
