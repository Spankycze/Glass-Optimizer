using System;
using System.IO;

namespace SpankyhoOptimizer.Services;

public static partial class AppUpdateService
{
    private const string GithubApiUrl = "https://api.github.com/repos/Spankycze/Glass-Optimizer/releases/latest";
    private const string GithubInstallerName = "Glass_Optimizer_Setup_Compact.exe";
    // GitHub counts every unauthenticated API call against a per-address budget
    // that this machine shares with its own tooling. When it is spent, the newest
    // release verified earlier must still be offered instead of losing it.
    private static string GithubReleaseCachePath => Path.Combine(LogService.Root, "github-release-cache.json");
    private static readonly TimeSpan GithubReleaseCacheMaxAge = TimeSpan.FromDays(30);
    private static string SourceFile => Path.Combine(LogService.Root, "update-source.txt");
    private static string UpdatesRoot => Path.Combine(LogService.Root, "updates");
    private static string LocalBridgeManifestPath => Path.Combine(LogService.Root, "local-update-manifest.json");
    private static string LocalBridgeRoot => Path.Combine(LogService.Root, "release-bridge");
}
