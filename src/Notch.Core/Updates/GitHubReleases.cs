using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;

namespace Notch.Core.Updates;

/// <summary>
/// Talks to GitHub about releases while spending as little as possible of the 60 API requests an hour GitHub allows
/// a PC that is not signed in.
/// <list type="bullet">
/// <item>Finding the latest release's tag, which is all an update check needs, uses no API request at all: it reads
/// where <c>github.com/owner/repo/releases/latest</c> redirects to.</item>
/// <item>API requests (only made to download something) are cached and repeated with <c>If-None-Match</c>; GitHub
/// does not count a "not modified" answer against the limit.</item>
/// <item>Once GitHub says the limit is used up, no request is sent until it resets, and the error says when that is.</item>
/// </list>
/// </summary>
public static class GitHubReleases
{
    /// <summary>An API answer this fresh is used again without asking GitHub at all.</summary>
    private static readonly TimeSpan FreshFor = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The client <see cref="LatestTagAsync"/> uses unless given another: one that does not follow redirects, since
    /// following one would fetch a whole web page, and only where it points matters.
    /// </summary>
    public static HttpClient RedirectClient { get; } = new(new HttpClientHandler { AllowAutoRedirect = false })
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static readonly Lock Gate = new();

    // Per client, so each part of the app (and each test) keeps its own answers.
    private static readonly ConditionalWeakTable<HttpClient, Dictionary<string, (string? ETag, string Body, DateTimeOffset At)>> Caches = [];
    private static DateTimeOffset? _limitedUntil;

    /// <summary>For tests: the clock.</summary>
    internal static Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>When GitHub's API limit resets, while it is used up; null while requests may be sent.</summary>
    public static DateTimeOffset? LimitedUntil
    {
        get
        {
            lock (Gate)
            {
                return _limitedUntil is { } until && until > Now() ? until : null;
            }
        }
    }

    /// <summary>
    /// The tag of the repository's latest release, such as "v0.24.1", without using an API request; null when the
    /// repository has no release.
    /// </summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached, or the repository does not exist.</exception>
    /// <param name="client">Must not follow redirects; null for <see cref="RedirectClient"/>.</param>
    public static async Task<string?> LatestTagAsync(HttpClient? client, string owner, string repository, string userAgent, CancellationToken cancellation = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, $"https://github.com/{owner}/{repository}/releases/latest");
        request.Headers.UserAgent.ParseAdd(userAgent);
        using HttpResponseMessage response = await (client ?? RedirectClient).SendAsync(request, cancellation);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new HttpRequestException("Not found", null, HttpStatusCode.NotFound);
        }

        if ((int)response.StatusCode is < 300 or >= 400)
        {
            response.EnsureSuccessStatusCode();
            return null;
        }

        return TagFromLocation(response.Headers.Location);
    }

    /// <summary>The tag in a release page's address (".../releases/tag/v1.2.0"), or null when it is not one.</summary>
    public static string? TagFromLocation(Uri? location)
    {
        if (location is null)
        {
            return null;
        }

        string path = location.IsAbsoluteUri ? location.AbsolutePath : location.OriginalString.Split('?', '#')[0];
        const string marker = "/releases/tag/";
        int at = path.IndexOf(marker, StringComparison.Ordinal);
        if (at < 0)
        {
            return null;
        }

        string tag = Uri.UnescapeDataString(path[(at + marker.Length)..].TrimEnd('/'));
        return tag.Length > 0 ? tag : null;
    }

    /// <summary>
    /// Fetches an API address (such as a repository's latest release), from the cache when it is fresh or GitHub says
    /// it has not changed.
    /// </summary>
    /// <exception cref="GitHubLimitException">GitHub's limit is used up; nothing was sent.</exception>
    /// <exception cref="HttpRequestException">GitHub could not be reached or refused for another reason.</exception>
    public static async Task<string> GetApiAsync(HttpClient http, string url, string userAgent, CancellationToken cancellation = default)
    {
        (string? ETag, string Body, DateTimeOffset At) cached;
        bool haveCached;
        Dictionary<string, (string? ETag, string Body, DateTimeOffset At)> cache = Caches.GetValue(http, _ => new(StringComparer.Ordinal));
        lock (Gate)
        {
            haveCached = cache.TryGetValue(url, out cached);
            if (haveCached && Now() - cached.At < FreshFor)
            {
                return cached.Body;
            }

            if (_limitedUntil is { } until && until > Now())
            {
                // A stale answer is better than none while GitHub will not give a new one.
                if (haveCached)
                {
                    return cached.Body;
                }

                throw new GitHubLimitException(until);
            }
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.ParseAdd(userAgent);
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        if (haveCached && cached.ETag is { } etag)
        {
            request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(etag));
        }

        using HttpResponseMessage response = await http.SendAsync(request, cancellation);
        if (response.StatusCode == HttpStatusCode.NotModified && haveCached)
        {
            lock (Gate)
            {
                cache[url] = cached with { At = Now() };
            }

            return cached.Body;
        }

        if (LimitResetOf(response) is { } reset)
        {
            lock (Gate)
            {
                _limitedUntil = reset;
            }

            if (haveCached)
            {
                return cached.Body;
            }

            throw new GitHubLimitException(reset);
        }

        response.EnsureSuccessStatusCode();
        string body = await response.Content.ReadAsStringAsync(cancellation);
        lock (Gate)
        {
            cache[url] = (response.Headers.ETag?.ToString(), body, Now());
        }

        return body;
    }

    /// <summary>
    /// The files attached to a release, read from its page on github.com instead of the API, which GitHub does not
    /// limit: <c>github.com/owner/repo/releases/expanded_assets/tag</c>. For when the API's limit is used up.
    /// </summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached, or there is no such release.</exception>
    public static async Task<IReadOnlyList<ReleaseAsset>> AssetsFromPageAsync(
        HttpClient http, string owner, string repository, string tag, string userAgent, CancellationToken cancellation = default)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Get, $"https://github.com/{owner}/{repository}/releases/expanded_assets/{Uri.EscapeDataString(tag)}");
        request.Headers.UserAgent.ParseAdd(userAgent);
        using HttpResponseMessage response = await http.SendAsync(request, cancellation);
        response.EnsureSuccessStatusCode();
        return ParseAssetsPage(await response.Content.ReadAsStringAsync(cancellation), owner, repository, tag);
    }

    /// <summary>
    /// Reads the release page's list of files: each link to <c>/owner/repo/releases/download/tag/name</c>, with the
    /// first SHA-256 digest the page shows after it and before the next file. Source archives are not in it.
    /// </summary>
    public static IReadOnlyList<ReleaseAsset> ParseAssetsPage(string html, string owner, string repository, string tag)
    {
        string prefix = $"/{owner}/{repository}/releases/download/{tag}/";
        var links = System.Text.RegularExpressions.Regex.Matches(html, "href=\"(?<path>/[^\"]+/releases/download/[^\"]+)\"");
        var assets = new List<ReleaseAsset>();
        for (int i = 0; i < links.Count; i++)
        {
            string path = System.Net.WebUtility.HtmlDecode(links[i].Groups["path"].Value);
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || assets.Any(a => a.Url.EndsWith(path, StringComparison.Ordinal)))
            {
                continue;
            }

            int from = links[i].Index + links[i].Length;
            int to = i + 1 < links.Count ? links[i + 1].Index : html.Length;
            var digest = System.Text.RegularExpressions.Regex.Match(html[from..to], "sha256:[0-9a-fA-F]{64}");
            string name = Uri.UnescapeDataString(path[prefix.Length..]);
            assets.Add(new ReleaseAsset(name, "https://github.com" + path, digest.Success ? digest.Value.ToLowerInvariant() : null));
        }

        return assets;
    }

    /// <summary>When the limit resets, if this answer says it is used up; null for any other answer.</summary>
    public static DateTimeOffset? LimitResetOf(HttpResponseMessage response)
    {
        if (response.StatusCode is not (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests))
        {
            return null;
        }

        string? Header(string name) => response.Headers.TryGetValues(name, out IEnumerable<string>? values) ? values.FirstOrDefault() : null;

        if (response.Headers.RetryAfter?.Delta is { } delta)
        {
            return DateTimeOffset.UtcNow + delta;
        }

        bool exhausted = Header("x-ratelimit-remaining") == "0";
        if (exhausted && long.TryParse(Header("x-ratelimit-reset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out long seconds))
        {
            return DateTimeOffset.FromUnixTimeSeconds(seconds);
        }

        // A 429, or a secondary limit, without saying until when: a minute is GitHub's own advice.
        return response.StatusCode == HttpStatusCode.TooManyRequests || exhausted ? DateTimeOffset.UtcNow.AddMinutes(1) : null;
    }

    /// <summary>For tests: forgets the limit.</summary>
    internal static void ResetLimit()
    {
        lock (Gate)
        {
            _limitedUntil = null;
        }
    }
}

/// <summary>A file attached to a release, as its page lists it.</summary>
/// <param name="Digest">"sha256:..." when the page shows one, else null.</param>
public sealed record ReleaseAsset(string Name, string Url, string? Digest);

/// <summary>GitHub's limit for requests from a PC that is not signed in is used up until <see cref="Until"/>.</summary>
public sealed class GitHubLimitException(DateTimeOffset until)
    : HttpRequestException(Describe(until), null, HttpStatusCode.TooManyRequests)
{
    public DateTimeOffset Until { get; } = until;

    /// <summary>"GitHub's limit of checks is used up until 15:42. Try again then." in the PC's local time.</summary>
    public static string Describe(DateTimeOffset until) =>
        $"GitHub's limit for this PC is used up until {until.ToLocalTime():t}. Try again after that.";
}
