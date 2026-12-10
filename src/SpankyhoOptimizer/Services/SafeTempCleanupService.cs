using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

/// <summary>
/// Optional, user-confirmed cleanup of old files in the current user's TEMP folder.
/// Never follows reparse-point directories, deletes directory trees, or touches files
/// written within the last 24 hours. Does not alter Windows settings.
/// </summary>
public static partial class SafeTempCleanupService
{
    private const int MaximumFiles = 30000;
    private const int MaximumDirectories = 5000;
    private static readonly TimeSpan MinimumAge = TimeSpan.FromHours(24);

    public sealed record Report(
        int VisitedFiles, int EligibleFiles, int RemovedFiles, int SkippedFiles,
        int FailedFiles, long EligibleBytes, long RemovedBytes, bool Truncated);

    public static Task<Report> InspectUserTempAsync(CancellationToken token = default) =>
        Task.Run(() => Scan(ResolveUserTempRoot(), false, MinimumAge, token), token);

    public static Task<Report> CleanUserTempAsync(CancellationToken token = default) =>
        Task.Run(() => Scan(ResolveUserTempRoot(), true, MinimumAge, token), token);

    private static string ResolveUserTempRoot() =>
        ValidateUserTempScope(Path.GetTempPath(),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));

    internal static string ValidateUserTempScope(string candidateTemp, string localAppData)
    {
        if (string.IsNullOrWhiteSpace(localAppData) || string.IsNullOrWhiteSpace(candidateTemp))
            throw new InvalidOperationException("User TEMP scope cannot be determined.");
        string local = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localAppData));
        string temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidateTemp));
        // Fail closed for administrator/system-wide or redirected TEMP locations.
        // Never clean Windows\\Temp or a drive root through this UI.
        if (!temp.StartsWith(local + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("TEMP není v uživatelském LocalAppData. Automatický úklid byl odmítnut.");
        return temp;
    }

    // Internal to allow an isolated disposable-fixture regression test without
    // ever cleaning the real user's TEMP directory during tests.
    internal static Report Scan(string root, bool delete, TimeSpan minimumAge, CancellationToken token)
    {
        var (gateHandled, gateResult, normalized) = ScanTempGatePhase(root, delete, minimumAge, token);
        if (gateHandled) return gateResult;
        return ScanTempManagedPhase(normalized, delete, minimumAge, token);
    }

    // Exact directory names only: do not broadly skip ordinary folders named "cache".
    // Preserve cached shader bytecode, DirectX driver caches and browser GPU caches
    // in both the preview and the actual deletion traversal.
    private static bool IsProtectedCacheDirectoryName(string path)
    {
        // The core owns the table; extracting the name from the path stays here
        // because that is path grammar, not the rule being guarded.
        string name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        if (RustNativeCore.TryReadTempCacheDirectoryIsProtected(name, out bool protectedName))
            return protectedName;
        return name.Equals("ShaderCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GPUCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("D3DSCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("DXCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GLCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("NV_Cache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("DawnCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("GrShaderCache", StringComparison.OrdinalIgnoreCase) ||
               name.Equals("Code Cache", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasUnsafeAttributes(FileAttributes attributes) =>
        (attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0;

    private static bool IsInsideScope(string path, string root, string scope)
    {
        string normalized = Path.GetFullPath(path);
        return normalized.Equals(root, StringComparison.OrdinalIgnoreCase) ||
               normalized.StartsWith(scope, StringComparison.OrdinalIgnoreCase);
    }

    private static long AddSaturated(long x, long y) => y > 0 && x > long.MaxValue - y ? long.MaxValue : x + y;
}
