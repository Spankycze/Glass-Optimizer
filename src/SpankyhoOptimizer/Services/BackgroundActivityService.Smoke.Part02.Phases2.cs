using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    internal static bool RunAiPreferenceSnapshotSmokePhase()
    {
        var now = new DateTime(2026, 10, 22, 18, 0, 0, DateTimeKind.Utc);
        var protectedApp = new UserFeatureProfile(
            new[] { "bg:spotify:keep" }, now);
        var unusedApp = new UserFeatureProfile(
            new[] { "bg:spotify:unused" }, now);
        var conflictingApp = new UserFeatureProfile(
            new[] { "BG:SPOTIFY:UNUSED", "bg:spotify:keep" }, now);
        var damagedApp = protectedApp with { IsUntrusted = true };
        return !NeedsStartupScoring(includeDormant: true) &&
            NeedsStartupScoring(includeDormant: false) &&
            HasExactAiInventoryScope() &&
            RunAiObservedIndexSmoke() &&
            RunUiProjectionParitySmoke() &&
            RunUiPreAllocationFilterParitySmoke() &&
            RunStartupSearchSpanParitySmoke() &&
            RunUiStartupSinglePassParitySmoke() &&
            RunFreshStartupBatchAdmissionSmoke() &&
            RunManualBackgroundActionsParitySmoke() &&
            RunPreferenceBitmaskParitySmoke() &&
            RunCanonicalPreferenceWriteSkipSmoke() &&
            RunPreferenceProjectionIdentitySmoke() &&
            AiRecoveryProcesses.TryGetValue("DISCORD", out var discordProcesses) &&
            discordProcesses.Contains("Discord", StringComparer.OrdinalIgnoreCase) &&
            !AiRecoveryProcesses.ContainsKey("widgets") &&
            !AiRecoveryProcesses.ContainsKey("onedrive") &&
            ReferenceEquals(ResolveProfile(protectedApp), protectedApp) &&
            GetPreference(ResolveProfile(protectedApp), "spotify") ==
                BackgroundAppPreference.Keep &&
            GetPreference(ResolveProfile(unusedApp), "spotify") ==
                BackgroundAppPreference.Unused &&
            GetPreference(ResolveProfile(unusedApp), "discord") ==
                BackgroundAppPreference.Unknown &&
            GetPreference(conflictingApp, "SPOTIFY") ==
                BackgroundAppPreference.Keep &&
            GetPreference(damagedApp, "spotify") ==
                BackgroundAppPreference.Unknown &&
            GetPreference(protectedApp, "nonexistent-key") ==
                BackgroundAppPreference.Unknown &&
            DefinitionsByKey.TryGetValue("SPOTIFY", out Def? spotify) &&
            spotify.KeepPreferenceKey == "bg:spotify:keep" &&
            spotify.UnusedPreferenceKey == "bg:spotify:unused" &&
            GetPreference(protectedApp, spotify) ==
                BackgroundAppPreference.Keep;
    }
}

