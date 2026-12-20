using System.Security.Cryptography;

namespace Notch.Core.Updates;

/// <summary>Finds newer releases and downloads their installers, checking each download before it is trusted.</summary>
/// <param name="redirects">A client that does not follow redirects, for finding the latest tag without an API request; null for <see cref="GitHubReleases.RedirectClient"/>.</param>
public sealed class Updater(HttpClient http, string? signingKey = UpdateSigning.PublicKey, HttpClient? redirects = null)
{
    private const int MaxSignatureLength = 1024;

    /// <summary>The latest release if it is newer than <paramref name="current"/>, otherwise null.</summary>
    /// <exception cref="HttpRequestException">GitHub could not be reached.</exception>
    public async Task<ReleaseInfo?> CheckAsync(Version current, CancellationToken cancellation = default)
    {
        // The latest tag first, which costs no API request; most checks end here, with nothing newer.
        string[] repository = ReleaseFeed.Repository.Split('/');
        string? tag = await GitHubReleases.LatestTagAsync(redirects, repository[0], repository[1], "Notch-Updater", cancellation);
        if (tag is null || !ReleaseFeed.TryParseVersion(tag, out Version latest) || latest <= ReleaseFeed.Normalize(current))
        {
            return null;
        }

        // Something newer: where its installer is, and its size and digest to check it against. Asked for this very tag:
        // the API's "latest" can still name the release before for a while after one is published.
        ReleaseInfo? release;
        try
        {
            release = ReleaseFeed.Parse(await GitHubReleases.GetApiAsync(http, ReleaseFeed.ReleaseUrl(tag), "Notch-Updater", cancellation));
        }
        catch (HttpRequestException e) when (e is GitHubLimitException || e.StatusCode is System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.TooManyRequests)
        {
            release = null;
        }

        // The API's limit used up, or no answer to use: the release's own page lists the same files, with digests.
        release ??= ReleaseFeed.FromAssets(tag, await GitHubReleases.AssetsFromPageAsync(http, repository[0], repository[1], tag, "Notch-Updater", cancellation));
        return release is not null && ReleaseFeed.IsNewer(release, current) ? release : null;
    }

    /// <summary>Downloads the installer into <paramref name="folder"/> and returns its path.</summary>
    /// <exception cref="InvalidDataException">The download does not match the size or digest GitHub lists for it.</exception>
    public async Task<string> DownloadAsync(ReleaseInfo release, string folder, CancellationToken cancellation = default)
    {
        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, $"Notch-Setup-{release.Version}.exe");
        string partial = path + ".part";

        try
        {
            using (var request = new HttpRequestMessage(HttpMethod.Get, release.InstallerUrl))
            {
                request.Headers.UserAgent.ParseAdd("Notch-Updater");
                using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
                response.EnsureSuccessStatusCode();

                await using FileStream file = File.Create(partial);
                await response.Content.CopyToAsync(file, cancellation);
            }

            await VerifyAsync(release, partial, cancellation);
            File.Move(partial, path, overwrite: true);
            return path;
        }
        catch
        {
            File.Delete(partial);
            throw;
        }
    }

    private async Task VerifyAsync(ReleaseInfo release, string path, CancellationToken cancellation)
    {
        long size = new FileInfo(path).Length;
        if (size == 0 || (release.InstallerSize > 0 && size != release.InstallerSize))
        {
            throw new InvalidDataException($"The installer is {size} bytes; the release lists {release.InstallerSize}.");
        }

        bool signed = UpdateSigning.IsConfigured(signingKey);
        if (signed)
        {
            await VerifySignatureAsync(release, path, cancellation);
        }
        else if (release.Sha256 is null)
        {
            // Nothing to check it against: an installer that cannot be verified is not run.
            throw new InvalidDataException("The release lists no digest for the installer and is not signed, so it cannot be verified.");
        }

        if (release.Sha256 is null)
        {
            return;
        }

        await using FileStream file = File.OpenRead(path);
        string actual = Convert.ToHexStringLower(await SHA256.HashDataAsync(file, cancellation));
        if (!actual.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("The installer does not match the digest the release lists for it.");
        }
    }

    /// <summary>The installer must carry a valid signature from the maintainer's key.</summary>
    private async Task VerifySignatureAsync(ReleaseInfo release, string path, CancellationToken cancellation)
    {
        if (release.SignatureUrl is null)
        {
            throw new InvalidDataException("The installer is not signed.");
        }

        using var request = new HttpRequestMessage(HttpMethod.Get, release.SignatureUrl);
        request.Headers.UserAgent.ParseAdd("Notch-Updater");
        using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellation);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength > MaxSignatureLength)
        {
            throw new InvalidDataException("The installer's signature is not a signature.");
        }

        string signature = await response.Content.ReadAsStringAsync(cancellation);
        if (signature.Length > MaxSignatureLength || !UpdateSigning.Verify(path, signature, signingKey!))
        {
            throw new InvalidDataException("The installer's signature is not valid.");
        }
    }
}
