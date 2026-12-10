using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Models;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task ShowComponentsContextApplyPhaseAsyncPhase(string componentSub, List<TweakDefinition> contextTweaks, int navigationGeneration, CancellationToken navigationToken, UserFeatureProfile updatedProfile)
    {
        RefreshComponentAdvisorCount(componentSub, updatedProfile);
        // The user can edit toggles while the hardware recommendation is
        // computing. Never apply a delayed plan to a newer row revision.
        var recommendationRows = contextTweaks
            .Select(t => (Tweak: t, Revision: t.Revision)).ToArray();
        var plan = await RecommendedEngine.BuildAsync(contextTweaks, navigationToken);
        // Preferences are already persisted, but a late plan must not mutate
        // tweak Pending values or redraw the newly navigated page.
        if (navigationToken.IsCancellationRequested ||
            navigationGeneration != _navigationGeneration ||
            !string.Equals(_section, "components", StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(_sub ?? "Služby", componentSub, StringComparison.OrdinalIgnoreCase))
            return;
        if (plan.HardwareSummary.StartsWith("Recommended blocked", StringComparison.Ordinal))
        {
            ShowActionFeedback("Recommended", ActionFeedbackKind.Failed,
                "Bezpečný profil doporučení není dostupný; ručně vybrané tweaky zůstaly beze změny.");
            return;
        }
        var decisions = plan.Decisions.ToDictionary(x => x.TweakId, StringComparer.OrdinalIgnoreCase);
        int skippedNewer = 0;
        foreach (var row in recommendationRows)
        {
            decisions.TryGetValue(row.Tweak.Id, out RecommendationDecision? decision);
            if (!TryStageComponentRecommendation(row.Tweak, row.Revision, decision))
                skippedNewer++;
        }
        if (skippedNewer > 0)
            ShowActionFeedback("Recommended", ActionFeedbackKind.Info,
                $"Zachováno {skippedNewer} novějších nebo právě načítaných voleb; změň je případně ručně.");
        UpdateDirtyState();
        if (string.Equals(_sub, "Ovladače", StringComparison.OrdinalIgnoreCase))
        {
            await RefreshDriverTweakRowsAsync(_windowLifetimeCts.Token);
            if (_componentsPageCache.ContainsKey("Ovladače"))
                _componentsPageRevisionStamp["Ovladače"] = CurrentDriverRevisionStamp();
        }
        else
        {
            RefreshCards();
        }
    }
}
