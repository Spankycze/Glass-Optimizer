using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void GallerySmokeCheck(bool ok, string scenario)
    {
        if (!ok) throw new InvalidOperationException("GALLERY_SMOKE_FAIL: " + scenario);
    }

    private static void CheckGalleryDefinitionCases()
    {
        // 1. Stable ID, opt-in classification, privilege and revert.
        var item = ExplorerGalleryTweak();
        GallerySmokeCheck(item.Id == GalleryId && item.Section == "ui" &&
              !item.Recommended && item.RequiresAdmin &&
              item.RestartRequired && item.RevertAsync is not null &&
              item.RevertMode == "Explicit", "catalog wiring");

        // 2. Exactly two distinct native/WOW namespaces in HKLM.
        GallerySmokeCheck(GalleryPaths.Length == 2 &&
            GalleryPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count() == 2 &&
            GalleryPaths.All(x => x.EndsWith(GalleryClsid, StringComparison.OrdinalIgnoreCase)),
            "both gallery views");

        // 3-6. Durable receipts preserve original missing/present combinations.
        var none = DecodeGalleryReceipt(EncodeGalleryReceipt(false, false));
        GallerySmokeCheck(!none.Native && !none.Wow, "original both absent");
        var both = DecodeGalleryReceipt(EncodeGalleryReceipt(true, true));
        GallerySmokeCheck(both.Native && both.Wow, "original both present");
        var native = DecodeGalleryReceipt(EncodeGalleryReceipt(true, false));
        GallerySmokeCheck(native.Native && !native.Wow, "original native only");
        var wow = DecodeGalleryReceipt(EncodeGalleryReceipt(false, true));
        GallerySmokeCheck(!wow.Native && wow.Wow, "original wow only");

        // 7-8. Invalid and unrelated ownership records fail closed.
        bool bad = false;
        try { _ = DecodeGalleryReceipt("gallery-namespace-v1|other|1|1"); }
        catch (InvalidDataException) { bad = true; }
        GallerySmokeCheck(bad, "receipt unrelated feature");
        bad = false;
        try { _ = DecodeGalleryReceipt("gallery-namespace-v1|gt.ui.gallery|0|2"); }
        catch (InvalidDataException) { bad = true; }
        GallerySmokeCheck(bad, "receipt invalid boolean");

        // 9. Only original, empty namespaces are eligible for deletion.
        GallerySmokeCheck(CanDeleteGalleryNamespace(true, true, false, false) &&
            CanDeleteGalleryNamespace(false, false, false, false) &&
            !CanDeleteGalleryNamespace(false, true, false, false) &&
            !CanDeleteGalleryNamespace(true, true, true, false) &&
            !CanDeleteGalleryNamespace(true, true, false, true),
            "preserve external registry content");

    }

    private sealed class GallerySmokeState
    {
        internal int Captured { get; set; }
        internal int Applied { get; set; }
        internal int Restored { get; set; }
        internal bool Failed { get; set; }
        internal int OldApplied { get; set; }
        internal int OldCaptured { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Apply { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static GallerySmokeState CreateGallerySmokeState()
    {
        var state = new GallerySmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            return Task.CompletedTask;
        };
        state.Apply = _ =>
        {
            state.Applied++;
            return Task.CompletedTask;
        };
        state.Restore = token =>
        {
            GallerySmokeCheck(!token.IsCancellationRequested, "cancelled recovery token");
            state.Restored++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunGalleryMutationCasesAsync(GallerySmokeState state)
    {
        // 10. ON saves original before deleting any registry key.
        await ExecuteGalleryMutationAsync(true, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        GallerySmokeCheck(state.Captured == 1 && state.Applied == 1 && state.Restored == 0, "ON");

        // 11. OFF restores only, never recaptures or recreates absent entries.
        await ExecuteGalleryMutationAsync(false, state.Capture, state.Apply, state.Restore, CancellationToken.None);
        GallerySmokeCheck(state.Captured == 1 && state.Applied == 1 && state.Restored == 1, "OFF");

        // 12. The second deletion failing rolls back earlier removals.
        state.Failed = false;
        try
        {
            await ExecuteGalleryMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated second view delete failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        GallerySmokeCheck(state.Failed && state.Restored == 2, "partial deletion recovery");

        // 13. Receipt persistence error stops before any deletion.
        state.OldApplied = state.Applied;
        state.Failed = false;
        try
        {
            await ExecuteGalleryMutationAsync(true,
                _ => throw new IOException("simulated durable receipt failure"),
                state.Apply, state.Restore, CancellationToken.None);
        }
        catch (IOException) { state.Failed = true; }
        GallerySmokeCheck(state.Failed && state.Applied == state.OldApplied && state.Restored == 2, "backup before deletion");

        // 14. OFF lacking a trustworthy receipt never recreates guessed keys.
        state.Failed = false;
        try
        {
            await ExecuteGalleryMutationAsync(false, state.Capture, state.Apply,
                _ => throw new InvalidDataException("simulated missing ownership"),
                CancellationToken.None);
        }
        catch (InvalidDataException) { state.Failed = true; }
        GallerySmokeCheck(state.Failed && state.Applied == state.OldApplied, "no legacy forced restore");
    }
}

