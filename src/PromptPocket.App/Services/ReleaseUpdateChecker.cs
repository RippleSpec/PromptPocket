using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace PromptPocket.Services;

internal sealed class ReleaseUpdateChecker(HttpClient client)
{
    private const string LatestReleaseApi = "https://api.github.com/repos/RippleSpec/PromptPocket/releases/latest";
    private const string ReleasePageBase = "https://github.com/RippleSpec/PromptPocket/releases/tag/";
    private static readonly Regex StableVersion = new(@"\A[vV]?(?<number>[0-9]+\.[0-9]+(?:\.[0-9]+)?)\z");

    public static ReleaseUpdateChecker Default { get; } = new(new HttpClient
    {
        Timeout = TimeSpan.FromSeconds(8),
        MaxResponseContentBufferSize = 256 * 1024
    });

    public async Task<ReleaseUpdateResult> CheckAsync(string installedVersion, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.ParseAdd("PromptPocket-UpdateCheck");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return new(ReleaseUpdateStatus.NoStableRelease);
        }

        response.EnsureSuccessStatusCode();
        var release = await response.Content.ReadFromJsonAsync<Release>(cancellationToken: cancellationToken)
            .ConfigureAwait(false);
        if (release is { Draft: true } or { Prerelease: true })
        {
            return new(ReleaseUpdateStatus.NoStableRelease);
        }

        var installed = installedVersion.Split('+', 2)[0].Split('-', 2);
        if (release?.Tag is not { } tag || !TryReadVersion(tag, out var latest, out var releaseNumber) ||
            !TryReadVersion(installed[0], out var current, out _))
        {
            throw new InvalidDataException("无法识别发布版本号。");
        }

        if (latest < current || (latest == current && installed.Length == 1))
        {
            return new(ReleaseUpdateStatus.UpToDate, releaseNumber);
        }

        var setupName = $"PromptPocket-v{releaseNumber}-Setup.exe";
        if (release.Assets?.Any(asset => asset?.Name == setupName && asset.State == "uploaded") != true)
        {
            return new(ReleaseUpdateStatus.MissingInstaller, releaseNumber);
        }

        return new(ReleaseUpdateStatus.Available, releaseNumber, new Uri(ReleasePageBase + Uri.EscapeDataString(tag)));
    }

    private static bool TryReadVersion(string value, out Version version, out string number)
    {
        number = StableVersion.Match(value).Groups["number"].Value;
        if (Version.TryParse(number, out var parsed))
        {
            version = new Version(parsed.Major, parsed.Minor, Math.Max(parsed.Build, 0));
            return true;
        }

        version = new Version();
        return false;
    }

    private sealed record Release(
        [property: JsonPropertyName("tag_name")] string? Tag, bool Draft, bool Prerelease, Asset?[]? Assets);

    private sealed record Asset(string? Name, string? State);
}

internal enum ReleaseUpdateStatus { NoStableRelease, UpToDate, MissingInstaller, Available }

internal sealed record ReleaseUpdateResult(ReleaseUpdateStatus Status, string? Version = null, Uri? ReleasePage = null);
