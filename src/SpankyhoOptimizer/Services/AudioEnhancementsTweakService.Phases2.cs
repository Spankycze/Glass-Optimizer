using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class AudioEnhancementsTweakService
{

    private static void DisableCorePhase(CancellationToken token, System.Collections.Generic.List<OriginalValue> originals)
    {
        if (originals.Count == 0) return;

        // Fail before journaling/mutating when Windows denies access to
        // an endpoint. This prevents a spurious rollback of untouched keys.
        var firstCapturedPaths = new HashSet<string>(
            originals.Select(e => e.Path), StringComparer.OrdinalIgnoreCase);
        PreflightWriteAccess(originals, token, firstCapturedPaths);
        // Write-ahead journal ensures recovery after an interrupted write.
        WriteJournal(originals);
        try { ApplyOwned(originals, token); }
        catch
        {
            try { RestoreCore(CancellationToken.None); }
            catch { /* Preserve the journal for a later manual retry. */ }
            throw;
        }
    }
}
