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

    private static async Task AnalyzePowerShellProfileAsyncPhase(List<ShellHealthFinding> list, CancellationToken token, string profile, System.IO.FileInfo info, string? hash, bool persistentEligible, string parserIdentity, ProfileSyntaxDiskSnapshot? diskSnapshot, Task<string?> analysis)
    {
        lock (ProfileAnalysisLock)
        {
            bool sameFile = string.Equals(_profileAnalysisFile, profile, StringComparison.OrdinalIgnoreCase) &&
                _profileAnalysisLength == info.Length && _profileAnalysisModified == info.LastWriteTimeUtc &&
                hash != null && hash == _profileAnalysisHash &&
                (!persistentEligible || _profileAnalysisParserIdentity == parserIdentity);
            if (sameFile && _profileAnalysisCached && DateTime.UtcNow - _profileAnalysisCachedAt < TimeSpan.FromMinutes(2))
            {
                analysis = Task.FromResult(_profileAnalysisError);
            }
            else if (sameFile && _profileAnalysisInFlight is { IsCompleted: false })
            {
                analysis = _profileAnalysisInFlight;
            }
            else if (hash != null &&
                ReusableProfileSnapshot(diskSnapshot, profile, hash, parserIdentity))
            {
                _profileAnalysisFile = profile;
                _profileAnalysisLength = info.Length;
                _profileAnalysisModified = info.LastWriteTimeUtc;
                _profileAnalysisHash = hash;
                _profileAnalysisParserIdentity = parserIdentity;
                _profileAnalysisError = diskSnapshot!.Error;
                _profileAnalysisCachedAt = DateTime.UtcNow;
                _profileAnalysisCached = true;
                _profileAnalysisInFlight = null;
                analysis = Task.FromResult(diskSnapshot.Error);
                LogService.Info("performance", "PS_PROFILE_DISK_CACHE_HIT parserStarts=0");
            }
            else
            {
                _profileAnalysisFile = profile;
                _profileAnalysisLength = info.Length;
                _profileAnalysisModified = info.LastWriteTimeUtc;
                _profileAnalysisHash = hash;
                _profileAnalysisParserIdentity = parserIdentity;
                _profileAnalysisCached = false;
                analysis = ParsePowerShellProfileAsync(profile);
                _profileAnalysisInFlight = analysis;
                _ = CachePowerShellProfileResultAsync(analysis, profile, info.Length,
                    info.LastWriteTimeUtc, hash, persistentEligible ? parserIdentity : null);
            }
        }
        string? error = await analysis.WaitAsync(token).ConfigureAwait(false);
        if (error != null)
            list.Add(new ShellHealthFinding("PowerShell profile", "Error", error, false));
    }
}
