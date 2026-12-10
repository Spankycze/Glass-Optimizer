using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class ShellHealthService
{

    private static async Task CachePowerShellProfileResultAsyncPhase(Task<string?> analysis,
        string profile, long length, DateTime modified, string? hash, string? parserIdentity)
    {
        try
        {
            string? error = await analysis.ConfigureAwait(false);
            bool persist = false;
            lock (ProfileAnalysisLock)
            {
                if (ReferenceEquals(_profileAnalysisInFlight, analysis) &&
                    _profileAnalysisFile == profile && _profileAnalysisLength == length &&
                    _profileAnalysisModified == modified && _profileAnalysisHash == hash &&
                    (parserIdentity == null || _profileAnalysisParserIdentity == parserIdentity))
                {
                    _profileAnalysisError = error;
                    _profileAnalysisCachedAt = DateTime.UtcNow;
                    _profileAnalysisCached = true;
                    _profileAnalysisInFlight = null;
                    persist = parserIdentity != null && hash != null;
                }
            }
            // Never persist the result of a file edited while parsing. A
            // SHA-256 match and parser stamp are required at every cold read.
            if (persist && File.Exists(profile))
            {
                var current = new FileInfo(profile);
                if (current.Length == length && current.LastWriteTimeUtc == modified &&
                    current.Length <= 1024 * 1024 &&
                    Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                        await File.ReadAllBytesAsync(profile).ConfigureAwait(false))) == hash &&
                    GetProfileParserIdentity() == parserIdentity)
                    UserScopedCacheService.Write(ProfileSyntaxPersistentKey,
                        new ProfileSyntaxDiskSnapshot(profile, hash!, parserIdentity!, error));
            }
        }
        catch (Exception ex)
        {
            LogService.Info("powershell", "Profile syntax cache persistence skipped: " + ex.GetType().Name);
            lock (ProfileAnalysisLock)
                if (ReferenceEquals(_profileAnalysisInFlight, analysis))
                    _profileAnalysisInFlight = null;
        }
    }
}

