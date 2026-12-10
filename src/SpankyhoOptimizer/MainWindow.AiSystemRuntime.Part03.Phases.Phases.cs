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

    private static void AiActionsSnapshotSmokePhaseEPhase(AiSystemActionHistoryEntry[] history, AiSystemRuntimeItemState[] recoveryFixture)
    {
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
}
