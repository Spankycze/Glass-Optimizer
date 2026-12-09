using System;

namespace SpankyhoOptimizer.Services;

public sealed record AppUpdateManifest(string Version, string Url, string Sha256, string? Changelog, string? Signature = null, string? SignatureAlgorithm = null);
public sealed record AppUpdateCheck(bool Configured, bool Available, string CurrentVersion, AppUpdateManifest? Manifest, string Message);
internal sealed record GithubReleaseCache(DateTimeOffset FetchedUtc, AppUpdateManifest Manifest);
public sealed record AppUpdateDownloadProgress(long Received, long? Total)
{
    public int Percent => Total.GetValueOrDefault() > 0
        ? (int)Math.Clamp(Received * 100L / Total!.Value, 0, 100)
        : -1;
}
