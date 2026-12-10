using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
namespace SpankyhoOptimizer.Services;

public static partial class UserFeatureProfileService
{
    internal static string RunFeatureProfileFailClosedSmoke()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "spanky-feature-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var (path, good, goodJson, loaded, stableStamp) = CheckFeatureProfileSetupCases(root);
            var cachedMetadata = CheckFeatureProfileAtomicReplaceCases(path, goodJson);
            CheckFeatureProfileExclusiveWriterCases(path, goodJson, cachedMetadata, loaded, stableStamp);
            int rejected = CheckFeatureProfileRejectedCases(path, stableStamp);
            rejected = CheckFeatureProfileBoundaryCases(path, goodJson, rejected);
            CheckFeatureProfileOversizedSaveCases(path, good);
            CheckFeatureProfileBoundaryWriteCases(path, good, goodJson, stableStamp);
            return "USER_FEATURE_FAIL_CLOSED_SMOKE_OK missingProfileDefaults=true " +
                   "validPreferencesKept=3 corruptRejected=" + rejected +
                   " lockedProfileRejected=true writesRejected=8 boundedUtf8=true " +
                   "oversizedSavePreservesOriginal=true " +
                   "invalidMetadataCache=true transientLockRetries=true " +
                   "atomicReplaceDuringRead=true verifiedWriteIdentity=true " +
                   "recoveredWithoutRestart=true " +
                   "recommendedCandidates=0 existingStatesPreserved=2 realUserFilesTouched=0";
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
