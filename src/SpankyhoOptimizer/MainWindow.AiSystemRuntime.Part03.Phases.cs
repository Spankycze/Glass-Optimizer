using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static (AiSystemRuntimeItemState[] Fixture, AiSystemActionHistoryEntry[] History) AiActionsSnapshotSmokePhaseA()
    {
        LogService.Info("release-ui-smoke", WindowsComponentCatalogPolicy.RunFunctionalSmoke());
        AiSystemRuntimeItemState[] fixture = Enumerable.Range(0, 96)
            .Select(i => new AiSystemRuntimeItemState(
                i % 3 == 0 ? "Service" : i % 3 == 1 ? "Task" : "Driver",
                $"Fixture-{i:D3}", i % 5 == 0, i % 7 == 0,
                i % 11 == 0 ? "Blocked" : "",
                null, null, null, null, false, 0, "Observed"))
            .ToArray();
        AiSystemActionHistoryEntry[] history = [];
        var actual = BuildAiActionsSnapshot(fixture, history);
        var expected = fixture.OrderByDescending(x => x.Managed || x.Sleeping)
            .ThenByDescending(AiOptionalFeatureSummaryPolicy.CountsAsBlocked)
            .ThenBy(x => x.Kind).ThenBy(x => x.Id).Take(8).ToArray();
        if (actual.ItemCount != fixture.Length ||
            actual.Managed != fixture.Count(x => x.Managed) ||
            actual.Sleeping != fixture.Count(x => x.Sleeping) ||
            actual.Blocked != fixture.Count(x => !string.IsNullOrWhiteSpace(x.BlockedReason)) ||
            actual.BlockBreakdown.Total != actual.Blocked ||
            actual.BlockBreakdown.Other != fixture.Count(x => !string.IsNullOrWhiteSpace(x.BlockedReason)) ||
            actual.BlockBreakdown.Unavailable != 0 ||
            actual.BlockBreakdown.Protected != 0 ||
            !expected.SequenceEqual(actual.VisibleItems) ||
            !fixture.Select(x => x.Id).SequenceEqual(Enumerable.Range(0, 96).Select(i => $"Fixture-{i:D3}")))
            throw new InvalidOperationException("AI Actions order/count/source immutability regression.");
        return (fixture, history);
    }

    private static void AiActionsSnapshotSmokePhaseB()
    {
        // Windows 26H2 must not treat discontinued AllJoyn as a mysteriously
        // removed user service; similarly don't pretend a legacy optional
        // feature like Fax is mandatory, nor overstate why Diagnostics Hub
        // is absent. These explanations are read-only and version-aware.
        if (!ExplainMissingWindowsComponent("service", "AJRouter", 26300).Contains("24H2") ||
            ExplainMissingWindowsComponent("service", "AJRouter", 22621).Contains("24H2") ||
            !ExplainMissingWindowsComponent("service", "Fax", 26300).Contains("volitelná") ||
            !ExplainMissingWindowsComponent("service", "SharedRealitySvc", 26300).Contains("Mixed Reality") ||
            !ExplainMissingWindowsComponent("service", "WMPNetworkSvc", 26300).Contains("Media Playeru") ||
            !ExplainMissingWindowsComponent("service", "diagnosticshub.standardcollector.service", 26300).Contains("nelze potvrdit") ||
            !ExplainMissingWindowsComponent("driver", "parvdm", 26300).Contains("není to důkaz", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("AI missing Windows components explanations are inaccurate.");
    }

    private static void AiActionsSnapshotSmokePhaseC(AiSystemActionHistoryEntry[] history)
    {
        // Preserve all absent/unknown items in the inventory, without
        // misreporting missing optional resources as failed AI changes.
        // Real owned items must lead the eight visible cards.
        AiSystemRuntimeItemState[] missingFixture = Enumerable.Range(0, 24)
            .Select(i => new AiSystemRuntimeItemState("service", $"Missing-{i:D2}",
                false, false, i % 2 == 0 ? "not installed" : "not installed/unreadable",
                null, null, null, null, false, 0, "none"))
            .Append(new AiSystemRuntimeItemState("service", "ProtectedReal",
                false, false, "critical denylist",
                null, null, null, null, false, 0, "none"))
            .Append(new AiSystemRuntimeItemState("driver", "MissingOwned",
                true, true, "not installed",
                null, null, 3, null, false, 0, "managed"))
            .ToArray();
        var absent = BuildAiActionsSnapshot(missingFixture, history);
        if (absent.Blocked != 2 || absent.BlockBreakdown.Unavailable != 12 ||
            absent.BlockBreakdown.Unreadable != 12 ||
            absent.BlockBreakdown.Protected != 2 || absent.BlockBreakdown.Other != 0 ||
            absent.ItemCount != 26 || absent.VisibleItems.Length != 8 ||
            absent.VisibleItems[0].Id != "MissingOwned" ||
            absent.VisibleItems[1].Id != "ProtectedReal" ||
            !absent.VisibleItems.Skip(2).All(x => x.Id.StartsWith("Missing-", StringComparison.Ordinal)) ||
            missingFixture.Length != 26 ||
            AiRuntimeBlockedSummaryPolicy.Classify("not installed/unreadable") !=
                AiRuntimeBlockedSummaryPolicy.Category.Unreadable ||
            AiRuntimeBlockedSummaryPolicy.Classify("task status unreadable") !=
                AiRuntimeBlockedSummaryPolicy.Category.Unreadable ||
            AiRuntimeBlockedSummaryPolicy.Classify("service status unreadable") !=
                AiRuntimeBlockedSummaryPolicy.Category.Unreadable ||
            AiOptionalFeatureSummaryPolicy.CountsAsBlocked(missingFixture[0]) ||
            AiOptionalFeatureSummaryPolicy.CountsAsBlocked(missingFixture[1]) ||
            !AiOptionalFeatureSummaryPolicy.CountsAsBlocked(missingFixture[^1]) ||
            !TaskSchedulerComService.IsMissingTaskError(unchecked((int)0x80070002)) ||
            !TaskSchedulerComService.IsMissingTaskError(unchecked((int)0x8004130F)) ||
            TaskSchedulerComService.IsMissingTaskError(unchecked((int)0x80070005)))
            throw new InvalidOperationException(
                "AI activity miscounted absent components as blockers or hid a real managed resource.");
    }

    private static void AiActionsSnapshotSmokePhaseD(AiSystemActionHistoryEntry[] history)
    {
        // Read-only optional-feature observations can greatly outnumber
        // actual vetoes. The limited panel must show real blocked candidates
        // first, and never mislabel passive inventory as attempted actions.
        var passiveInventory = Enumerable.Range(0, 32).Select(i =>
            new AiSystemRuntimeItemState("service", $"Passive-{i:D2}",
                false, false, "Sledování [Wi-Fi]: stav není ověřen",
                null, null, null, null, false, 0, "none",
                FeatureObservationSamples: 4))
            .Append(new AiSystemRuntimeItemState("service", "ProtectedImportant",
                false, false, "critical denylist",
                null, null, null, null, false, 0, "none"))
            .ToArray();
        var ranked = BuildAiActionsSnapshot(passiveInventory, history);
        if (ranked.Blocked != 1 || ranked.BlockBreakdown.Protected != 1 ||
            ranked.BlockBreakdown.Unavailable != 0 ||
            ranked.BlockBreakdown.Other != 0 ||
            ranked.VisibleItems[0].Id != "ProtectedImportant" ||
            !AiOptionalFeatureSummaryPolicy.IsPassiveObservation(ranked.VisibleItems[1]))
            throw new InvalidOperationException(
                "AI Actions passive observation counted as blocker or hid a real safety veto.");
    }

    private static void AiActionsSnapshotSmokePhaseE(AiSystemActionHistoryEntry[] history)
    {
        // Two owned, stopped Windows resources needing MANUAL restoration
        // cannot disappear behind a crowded 8-row preview, nor be presented
        // as safely stopped or restored. All fixtures remain in memory only.
        const string manualCz = "cesta spravované služby se změnila; ruční obnova nutná, AI záznam zachován";
        const string manualEn = "missing safe original start value; manual recovery required";
        AiSystemRuntimeItemState[] recoveryFixture = Enumerable.Range(0, 24)
            .Select(i => new AiSystemRuntimeItemState(
                "service", $"Owned-{i:D2}", true, i % 2 == 0,
                string.Empty, null, null, 3, null, false, 0, "managed"))
            .Append(new AiSystemRuntimeItemState(
                "service", "RestoreService", true, true, manualCz,
                null, null, 3, null, false, 0, "manual"))
            .Append(new AiSystemRuntimeItemState(
                "driver", "RestoreDriver", true, true, manualEn,
                null, null, 3, null, false, 0, "manual"))
            .ToArray();
        var recoveries = BuildAiActionsSnapshot(recoveryFixture, history);
        if (recoveries.ManualRecoveryRequired != 2 ||
            recoveries.BlockBreakdown.Protected != 2 ||
            recoveries.Blocked != 2 ||
            recoveries.VisibleItems.Length != 8 ||
            recoveries.VisibleItems[0].Id != "RestoreDriver" ||
            recoveries.VisibleItems[1].Id != "RestoreService" ||
            !AiRuntimeBlockedSummaryPolicy.RequiresManualRecovery(
                recoveries.VisibleItems[0].BlockedReason) ||
            !AiRuntimeBlockedSummaryPolicy.RequiresManualRecovery(
                recoveries.VisibleItems[1].BlockedReason) ||
            AiRuntimeBlockedSummaryPolicy.RequiresManualRecovery("not installed") ||
            recoveryFixture.Length != 26)
            throw new InvalidOperationException(
                "AI manual-recovery warning was hidden, miscounted or mistaken for a routine stop.");
    }

    private static string AiActionsSnapshotSmokePhaseF(AiSystemRuntimeItemState[] fixture, AiSystemActionHistoryEntry[] history)
    {
        static int Legacy(AiSystemRuntimeItemState[] items)
        {
            var all = items.ToArray();
            var visible = all.OrderByDescending(x => x.Managed || x.Sleeping)
                .ThenBy(x => x.Kind).ThenBy(x => x.Id).Take(24).ToArray();
            return all.Count(x => x.Managed) + all.Count(x => x.Sleeping) +
                all.Count(x => !string.IsNullOrWhiteSpace(x.BlockedReason)) +
                Math.Min(8, visible.Length);
        }
        _ = Legacy(fixture);
        _ = BuildAiActionsSnapshot(fixture, history);
        const int iterations = 1024;
        long oldBytes = GC.GetAllocatedBytesForCurrentThread();
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        int oldChecksum = 0;
        for (int i = 0; i < iterations; i++) oldChecksum += Legacy(fixture);
        double oldMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        oldBytes = GC.GetAllocatedBytesForCurrentThread() - oldBytes;

        long newBytes = GC.GetAllocatedBytesForCurrentThread();
        start = System.Diagnostics.Stopwatch.GetTimestamp();
        int newChecksum = 0;
        for (int i = 0; i < iterations; i++)
        {
            var snapshot = BuildAiActionsSnapshot(fixture, history);
            newChecksum += snapshot.Managed + snapshot.Sleeping + snapshot.Blocked + snapshot.VisibleItems.Length;
        }
        double newMs = System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        newBytes = GC.GetAllocatedBytesForCurrentThread() - newBytes;
        if (oldChecksum != newChecksum || newBytes >= oldBytes)
            throw new InvalidOperationException(
                $"AI Actions data preparation regression oldChecksum={oldChecksum} newChecksum={newChecksum} oldAllocB={oldBytes} newAllocB={newBytes}.");

        return $"AI_ACTIONS_SNAPSHOT_BENCH_OK rows={fixture.Length} iterations={iterations} " +
            $"oldMs={oldMs:F3} newMs={newMs:F3} oldAllocB={oldBytes} newAllocB={newBytes} " +
            "orderIdentical=true countsIdentical=true missingInventoryVisible=true " +
            "taskReadFailureDistinguished=true serviceReadFailureDistinguished=true " +
            "missingOwnedRetained=true sourceUnchanged=true writes=0";
    }
}

