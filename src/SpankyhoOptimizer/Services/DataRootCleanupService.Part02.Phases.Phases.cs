using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SpankyhoOptimizer.Services;

public static partial class DataRootCleanupService
{

    private static string DataRootCleanupStagedPhasePhase(string root, int preservedReachable, string stageRoot, string currentStage, string staleStage, string outsideStage, string linkedStage, bool stageLinkTested)
    {
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(linkedStage, "link"), outsideStage);
            stageLinkTested = true;
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
        catch (PlatformNotSupportedException) { }

        var staged = PruneRuntimeHostStages(stageRoot, "17.195.0");
        bool stageIdempotent = PruneRuntimeHostStages(stageRoot, "17.195.0") == (0, 0L, 1);
        bool stageAbsent = PruneRuntimeHostStages(Path.Combine(root, "no-such-stage"), "17.195.0") == (0, 0L, 0);
        bool stageKept = Directory.Exists(stageRoot) && Directory.Exists(currentStage) &&
            !Directory.Exists(staleStage) &&
            File.ReadAllText(Path.Combine(currentStage, "host.exe")) == "current";
        // 5 + 16 bytes of stale stage content, plus 6 bytes when the linked
        // stage was pruned. Never the 4096 bytes that live behind the link.
        bool stageBytesBounded = staged.Bytes == (stageLinkTested ? 27L : 21L);
        bool stageForeignIntact = !stageLinkTested ||
            Directory.Exists(outsideStage) &&
            File.ReadAllText(Path.Combine(outsideStage, "user-file.dll")).Length == 4096;
        if (staged.Directories != (stageLinkTested ? 2 : 1) || staged.Kept != 1 ||
            staged.Bytes <= 0 || !stageBytesBounded || !stageForeignIntact ||
            !stageIdempotent || !stageAbsent || !stageKept)
        {
            throw new InvalidOperationException(
                $"Staged runtime host pruning was not bounded dirs={staged.Directories} " +
                $"kept={staged.Kept} bytes={staged.Bytes} idempotent={stageIdempotent} " +
                $"absentRootNoOp={stageAbsent} currentStageKept={stageKept} " +
                $"linkTested={stageLinkTested} bytesBounded={stageBytesBounded} " +
                $"foreignIntact={stageForeignIntact}");
        }

        return "DATA_ROOT_CLEANUP_SAFETY_SMOKE_OK emptyLegacyRemoved=true " +
               "nonEmptyLegacyPreserved=true arbitraryPrefixPreserved=true " +
               "markerOnlyPreserved=true canonicalPreserved=true " +
               "rootRecursiveDeletes=0 realUserFilesTouched=0 unreachableDupesPruned=true " +
               $"reachableLegacyFilesPreserved={preservedReachable} " +
               "stagedRuntimeHostsPruned=true currentStagePreserved=true " +
               $"stagedLinkSkipped={stageLinkTested}";
    }
}
