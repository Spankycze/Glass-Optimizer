using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakPortCatalog
{

    private static void ThisPcFoldersSmokeAssert(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("THIS_PC_FOLDERS_SMOKE_FAIL: " + name);
    }

    private static void CheckThisPcDefinitionCases()
    {
        string[] expected =
        [
            "gt.ui.folder3d", "gt.ui.folderdesktop", "gt.ui.folderdownloads",
            "gt.ui.folderdocuments", "gt.ui.folderpictures",
            "gt.ui.foldermusic", "gt.ui.foldervideos"
        ];
        var definitions = UiTweaks()
            .Where(t => expected.Contains(t.Id, StringComparer.Ordinal)).ToArray();
        // 1. Preserve each original public switch and explicit undo.
        ThisPcFoldersSmokeAssert(definitions.Length == 7 &&
               definitions.Select(t => t.Id).SequenceEqual(expected) &&
               definitions.All(t =>
                   t.Section == "ui" && t.Group == "Tento počítač" &&
                   !t.Recommended && t.RequiresAdmin && t.RestartRequired &&
                   t.RevertAsync is not null && t.RevertMode == "Explicit"),
               "seven existing options");

        const string id = "gt.ui.folderdownloads";
        const string clsid = "{088e3905-0323-4b02-9826-5d99428e115f}";

        // 2, 3. Receipts explicitly distinguish original presence or absence.
        ThisPcFoldersSmokeAssert(ParseThisPcReceipt(EncodeThisPcReceipt(id, clsid, true), id, clsid),
            "receipt originally present");
        ThisPcFoldersSmokeAssert(!ParseThisPcReceipt(EncodeThisPcReceipt(id, clsid, false), id, clsid),
            "receipt originally absent");

        // 4, 5. Invalid ownership and other CLSIDs are never accepted.
        bool invalid = false;
        try { _ = ParseThisPcReceipt("thispc-namespace-v1|x|y|2", id, clsid); }
        catch (InvalidDataException) { invalid = true; }
        ThisPcFoldersSmokeAssert(invalid, "invalid receipt");
        invalid = false;
        try
        {
            _ = ParseThisPcReceipt(
                EncodeThisPcReceipt(id, "{20D04FE0-3AEA-1069-A2D8-08002B30309D}", true),
                id, clsid);
        }
        catch (InvalidDataException) { invalid = true; }
        ThisPcFoldersSmokeAssert(invalid, "receipt wrong CLSID");

        // 6. Only absent or empty namespace entries can be removed.
        ThisPcFoldersSmokeAssert(CanDeleteThisPcNamespaceKey(false, false, false) &&
               CanDeleteThisPcNamespaceKey(true, false, false) &&
               !CanDeleteThisPcNamespaceKey(true, true, false) &&
               !CanDeleteThisPcNamespaceKey(true, false, true) &&
               !CanDeleteThisPcNamespaceKey(true, true, true),
               "no deletion of populated namespaces");
    }

    private sealed class ThisPcFoldersSmokeState
    {
        internal int Captured { get; set; }
        internal int Removals { get; set; }
        internal int Restores { get; set; }
        internal int RemovalsBefore { get; set; }
        internal Func<CancellationToken, Task> Capture { get; set; } = null!;
        internal Func<CancellationToken, Task> Remove { get; set; } = null!;
        internal Func<CancellationToken, Task> Restore { get; set; } = null!;
    }

    private static ThisPcFoldersSmokeState CreateThisPcFoldersSmokeState()
    {
        var state = new ThisPcFoldersSmokeState();
        state.Capture = _ =>
        {
            state.Captured++;
            return Task.CompletedTask;
        };
        state.Remove = _ =>
        {
            state.Removals++;
            return Task.CompletedTask;
        };
        state.Restore = ct =>
        {
            ThisPcFoldersSmokeAssert(!ct.IsCancellationRequested, "rollback cancellation token");
            state.Restores++;
            return Task.CompletedTask;
        };
        return state;
    }

    private static async Task RunThisPcMutationCasesAsync(ThisPcFoldersSmokeState state)
    {
        // 7. ON first captures, then attempts safe key removal.
        await ExecuteThisPcFolderMutationAsync(
            true, state.Capture, state.Remove, state.Restore, CancellationToken.None);
        ThisPcFoldersSmokeAssert(state.Captured == 1 && state.Removals == 1 && state.Restores == 0, "ON");

        // 8. OFF state.Restores only, never replaces original with a new empty key.
        await ExecuteThisPcFolderMutationAsync(
            false, state.Capture, state.Remove, state.Restore, CancellationToken.None);
        ThisPcFoldersSmokeAssert(state.Captured == 1 && state.Removals == 1 && state.Restores == 1, "OFF");

        // 9. A rejected deletion must attempt restoration and report the error.
        bool failedRemove = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(true, state.Capture,
                _ => throw new IOException("simulated deletion failure"),
                state.Restore, CancellationToken.None);
        }
        catch (IOException) { failedRemove = true; }
        ThisPcFoldersSmokeAssert(failedRemove && state.Restores == 2, "failed removal recovery");

        // 10. Receipt state.Capture failure does not delete anything.
        state.RemovalsBefore = state.Removals;
        bool failedCapture = false;
        try
        {
            await ExecuteThisPcFolderMutationAsync(true,
                _ => throw new InvalidDataException("simulated old receipt fault"),
                state.Remove, state.Restore, CancellationToken.None);
        }
        catch (InvalidDataException) { failedCapture = true; }
        ThisPcFoldersSmokeAssert(failedCapture && state.Removals == state.RemovalsBefore && state.Restores == 2,
               "bad receipt fails closed");
    }
}

