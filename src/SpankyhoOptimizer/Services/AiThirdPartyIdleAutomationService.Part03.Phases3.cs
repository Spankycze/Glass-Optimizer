using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Linq;
using System.ServiceProcess;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

internal sealed partial class AiThirdPartyIdleAutomationService
{

    private async Task ThirdPartyApplyPhaseAsync(
        DateTime now, bool enabled, bool canOptimizeNow, bool gameActive, CancellationToken token,
        bool allowInactiveAppStartup, OwnedPresence ownedPresence, bool mayObserveAny,
        bool trustedPreferences, IReadOnlyList<StartupEntry> startup, BackgroundActivityService.AiObservedSnapshot observed)
    {
            // A single newly applied mutation per pass; while the service's
            // CPU/RAM response or restored A2 is being observed, changing
            // any other app would contaminate the experiment.
            if (!mayObserveAny || !trustedPreferences) return;
            foreach (string app in AiThirdPartyIdlePolicy.AppKeys)
            {
                token.ThrowIfCancellationRequested();
                if (!observed.TryGetValue(app, out var state))
                {
                    // An incomplete process inventory breaks continuous
                    // absence evidence. Never spend an earlier idle credit
                    // when this resource becomes visible again later.
                    _absentSince.Remove(app);
                    continue;
                }
                if (ownedPresence.HasApp(app)) continue;
                if (state.ProcessCount > 0)
                {
                    _absentSince.Remove(app);
                    continue;
                }
                // The user's explicit KEEP or a recent external override is
                // a break in eligible idle observation. Never accumulate the
                // hour/20-minute credit while this resource is protected:
                // removing KEEP later must start a fresh quiet period.
                if (state.Preference == BackgroundAppPreference.Keep ||
                    (_externallyOverriddenUntil.TryGetValue(app, out DateTime until) &&
                     until > now))
                {
                    _absentSince.Remove(app);
                    continue;
                }
                if (!_absentSince.TryGetValue(app, out DateTime absent))
                    _absentSince[app] = absent = now;
                if (!AiThirdPartyIdlePolicy.CanReduce(
                    now - absent, state.Preference, false, gameActive,
                    canOptimizeNow || allowInactiveAppStartup))
                    continue;

                // First do not start/stop ANY currently running app.
                // Disable one optional HKCU user-start item only, never
                // auto-disable Windows/Google/Edge security updates.
                // Select the first ACTUALLY movable startup, not merely the
                // first loosely recognized inventory row. A malformed first
                // row must not mask a later safe independent registry view.
                StartupEntry? entry = FindAdmissibleStartup(
                    app, startup, requireNativeAdmission: true);
                if (entry != null)
                {
                    Owner owner = new("startup", entry.Id, app, now, true, false,
                        entry.Name, entry.Command, entry.RunPath, (int)entry.View);
                    if (await ApplyAsync(owner, async () =>
                    {
                        // A single targeted process recheck is substantially
                        // cheaper than enumerating all app CPU/RAM metrics
                        // and startup matches a second time before each write.
                        if (AiThirdPartyIdlePolicy.HasAnyRunningProcess(state.ProcessNames))
                            throw new PrewriteAdmissionException(
                                "Application relaunched before startup change");
                        var beforeWrite = await StartupManagerService
                            .GetAiUserRunAsync(token).ConfigureAwait(false);
                        if (!HasCurrentAdmissibleStartup(app, owner, beforeWrite,
                                requireNativeAdmission: true))
                            throw new PrewriteAdmissionException(
                                "Startup changed externally before AI write");
                        if (!AiThirdPartyIdlePolicy.MayTouchApp(
                                UserFeatureProfileService.Load(), app) ||
                            AiThirdPartyIdlePolicy.HasAnyRunningProcess(state.ProcessNames))
                            throw new PrewriteAdmissionException(
                                "App became active or protected before AI startup write");
                        RequireLiveAiWriteScope("startup");
                        await StartupManagerService.SetEnabledAsync(entry, false, token)
                            .ConfigureAwait(false);
                        var fresh = await StartupManagerService
                            .GetAiUserRunAsync(token).ConfigureAwait(false);
                        if (!IsStartupDisableConfirmed(owner, entry, fresh,
                                requireNativeAdmission: true))
                            throw new InvalidOperationException(
                                "AI startup disable readback left an enabled copy or lost the disabled owner");
                    }, token).ConfigureAwait(false))
                        return;
                }
            }
    }
}

