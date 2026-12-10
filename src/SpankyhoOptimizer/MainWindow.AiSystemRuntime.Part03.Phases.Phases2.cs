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

    private static void AiActionsSnapshotSmokePhaseCPhase(AiSystemRuntimeItemState[] missingFixture, AiActionSnapshot absent)
    {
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
}
