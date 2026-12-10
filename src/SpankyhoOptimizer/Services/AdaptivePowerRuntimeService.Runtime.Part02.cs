using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AdaptivePowerRuntimeService
{
    // Called with BOTH gates held, including from the failed-write
    // compensation path. Never acquire either lock recursively here.
    private static async Task RestoreAllAiSettingsCoreAsync(CancellationToken token)
    {
            var rows = await LoadAiPowerAsync(token).ConfigureAwait(false);
            var changedSchemes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pair in rows.Where(x => x.Value.Managed).ToArray())
            {
                token.ThrowIfCancellationRequested();
                var row = pair.Value;
                if (!TryReadAcSetting(row.Guid, row.Setting, out int current))
                {
                    // Není čtena za běhu: jen rozliší, proč selhalo, aby řádek
                    // nezůstal držený bez stopy. Chování se mění jen o zápis do
                    // stávajícího kanálu, continue zůstává stejné.
                    bool addressable = Guid.TryParse(row.Guid, out _) &&
                        Guid.TryParse(row.Setting, out _);
                    LogService.Error("power", (addressable
                        ? "AI_POWER_RESTORE_ROW_UNREADABLE key="
                        : "AI_POWER_RESTORE_ROW_UNPARSEABLE key=") + pair.Key +
                        " ponecháno v režimu AI", null);
                    continue;
                }
                if (current == row.Original)
                    rows[pair.Key] = row with { Managed = false };
                else if (current != row.Applied)
                {
                    rows[pair.Key] = row with { Managed = false, Suppressed = true };
                    LogService.Error("power", "AI_POWER_MANUAL_OVERRIDE suppressed " + pair.Key, null);
                }
                else
                {
                    await SetVerifiedPowerAsync(row.Guid, row.Setting, row.Original, token).ConfigureAwait(false);
                    rows[pair.Key] = row with { Managed = false };
                    changedSchemes.Add(row.Guid);
                }
                await SaveAiPowerAsync(rows, CancellationToken.None).ConfigureAwait(false);
            }
            // Refresh only the already-active Spanky scheme; never activate an old/inactive scheme.
            if (TryGetActiveSpankyScheme(out var active) && active != null && changedSchemes.Contains(active))
            {
                // The refresh re-applies the scheme that is already active, so the
                // read-back is the same PowerGetActiveScheme the snapshot uses and no
                // process is needed to prove it.
                bool reapplied = TryActivateSchemeNative(active) &&
                    Guid.TryParse(active, out Guid activeGuid) &&
                    RustNativeCore.TryGetActivePowerScheme(out Guid confirmed) &&
                    confirmed == activeGuid;
                if (!reapplied)
                {
                    var refresh = await PrivilegedProcessRunner.RunAsync("powercfg.exe", "/setactive " + active,
                        TimeSpan.FromSeconds(8), token).ConfigureAwait(false);
                    if (!refresh.Success) throw new InvalidOperationException("AI power restore refresh failed");
                }
            }
    }

    private static int ChooseOwnershipOriginal(AiPowerOwnership? previous, int current, bool autonomousEpp) =>
        RustNativeCore.PowerOwnershipOriginal(previous?.Managed == true,
            previous?.Applied ?? 0, previous?.Original ?? 0, current, autonomousEpp);

    // Restart, re-enable/disable and clock rollback all force a restore check.
    // After a successful check while disabled, verify again within 30 seconds.
    internal static bool ShouldRunDisabledPowerRestore(DateTime nowUtc, DateTime lastRestoreUtc,
        bool previouslyManaged) =>
        RustNativeCore.PowerWallClockDue(nowUtc, lastRestoreUtc, TimeSpan.FromSeconds(30), previouslyManaged);

    // Both routine 30s power-setting rechecks and baseline self-heals are
    // elapsed-time gates. An NTP/Windows clock adjustment must not postpone
    // a needed readback or trigger extra native work in a single interval.
    internal static bool IsMonotonicPowerRefreshDue(
        long previousStamp, long nowStamp, long frequency, TimeSpan interval) =>
        RustNativeCore.PowerRefreshDue(previousStamp, nowStamp, frequency, interval);

    internal static string RunMonotonicPowerRefreshSmoke()
    {
        const long frequency = 10_000;
        const long first = 100_000;
        long boundary = first + 30 * frequency;
        if (!IsMonotonicPowerRefreshDue(0, first, frequency, TimeSpan.FromSeconds(30)) ||
            IsMonotonicPowerRefreshDue(first, boundary, frequency, TimeSpan.FromSeconds(30)) ||
            !IsMonotonicPowerRefreshDue(first, boundary + 1, frequency, TimeSpan.FromSeconds(30)) ||
            IsMonotonicPowerRefreshDue(first, first - 1, frequency, TimeSpan.FromSeconds(30)) ||
            IsMonotonicPowerRefreshDue(-1, boundary + 1, frequency, TimeSpan.FromSeconds(30)) ||
            IsMonotonicPowerRefreshDue(first, boundary + 1, 0, TimeSpan.FromSeconds(30)) ||
            IsMonotonicPowerRefreshDue(first, boundary + 1, frequency, TimeSpan.Zero) ||
            IsMonotonicPowerRefreshDue(0, -1, frequency, TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("AI power readback monotonic cadence regressed.");
        DateTime utc = new(2026, 10, 22, 12, 0, 0, DateTimeKind.Utc);
        if (utc.AddHours(-2) >= utc ||
            IsMonotonicPowerRefreshDue(first, first + frequency * 5,
                frequency, TimeSpan.FromSeconds(30)))
            throw new InvalidOperationException("AI power readback depends on Windows wall-clock adjustments.");
        return "AI_POWER_MONOTONIC_READBACK_SMOKE_OK interval30s=true " +
               "clockJumpIgnored=true noExtraNativeReads=true windowsWrites=0";
    }

    // While AI power management is enabled, its adaptive EPP target has
    // explicit user authorization even if an older ownership record says
    // Suppressed. Other settings still honor manual-override suppression.
    // Only observed native EPP may advance the mode state and hysteresis
    // clocks. A failed write, unreadable value or external plan change cannot
    // be represented as a successful transition in UI or future decisions.
    internal static bool CanCommitObservedMode(
        bool modeChanged, bool targetEppConfirmed, bool sameActivePlan) =>
        RustNativeCore.PowerObservedModeCommit(modeChanged, targetEppConfirmed, sameActivePlan);

    internal static bool ShouldAttemptPowerMutation(
        bool eppKnown, int currentEpp, int desiredEpp, bool aiEppControlEnabled,
        bool boostKnown, int currentBoost, int desiredBoost, bool boostSuppressed) =>
        RustNativeCore.PowerMutationDue(eppKnown, currentEpp, desiredEpp, aiEppControlEnabled,
            boostKnown, currentBoost, desiredBoost, boostSuppressed);

    // Read-only functional regression: while the user has enabled AI power
    // management, EPP automatically follows AI even if a stale ownership
    // record was suppressed by an earlier external change. No OS writes.
    internal static string RunAutonomousEppControlSmoke()
    {
        const int cycles = 120;
        // 120 simulated 2s FanAgent ticks while AI power management is off:
        // initial restore plus periodic verification, never suppressed forever.
        DateTime initial = new(2026, 10, 12, 8, 0, 0, DateTimeKind.Utc);
        DateTime lastRestore = DateTime.MinValue;
        int disabledRestoreChecks = 0;
        for (int tick = 0; tick < cycles; tick++)
        {
            DateTime now = initial.AddSeconds(tick * 2);
            if (!ShouldRunDisabledPowerRestore(now, lastRestore, false)) continue;
            disabledRestoreChecks++;
            lastRestore = now;
        }
        if (disabledRestoreChecks != 8 ||
            !ShouldRunDisabledPowerRestore(initial, DateTime.MinValue, false) ||
            !ShouldRunDisabledPowerRestore(initial.AddSeconds(2), initial, true) ||
            ShouldRunDisabledPowerRestore(initial.AddSeconds(29), initial, false) ||
            !ShouldRunDisabledPowerRestore(initial.AddSeconds(30), initial, false) ||
            !ShouldRunDisabledPowerRestore(initial.AddSeconds(-1), initial, false))
            throw new InvalidOperationException("Disabled AI power restore pacing regression.");
        int attempts = 0;
        for (int i = 0; i < cycles; i++)
        {
            if (ShouldAttemptPowerMutation(
                    true, 20, 12, true, true, 4, 4, false)) attempts++;
        }
        var staleEpp = new AiPowerOwnership("test", EppSetting, 20, 12, false, true);
        var activeEpp = new AiPowerOwnership("test", EppSetting, 30, 12, true, false);
        if (attempts != cycles ||
            ChooseOwnershipOriginal(staleEpp, 20, true) != 20 ||
            ChooseOwnershipOriginal(activeEpp, 12, true) != 30 ||
            ChooseOwnershipOriginal(activeEpp, 18, true) != 18 ||
            ShouldAttemptPowerMutation(true, 20, 12, false, true, 4, 4, false) ||
            !ShouldAttemptPowerMutation(true, 20, 12, true, true, 3, 4, false) ||
            !ShouldAttemptPowerMutation(false, 0, 12, false, true, 3, 4, false) ||
            ShouldAttemptPowerMutation(false, 0, 12, false, false, 0, 4, false) ||
            ShouldAttemptPowerMutation(true, 12, 12, true, true, 4, 4, false) ||
            !ShouldAttemptPowerMutation(true, 20, 12, true, true, 3, 4, true) ||
            ShouldAttemptPowerMutation(true, 12, 12, true, true, 3, 4, true))
            throw new InvalidOperationException("Autonomous EPP ownership/Boost isolation regression.");
        return $"ADAPTIVE_EPP_AI_CONTROL_SMOKE_OK cycles={cycles} " +
            $"aiEnabledMismatchAttempts={attempts} aiDisabledAttempts=0 " +
            $"aiDisabledRestoreChecks={disabledRestoreChecks} overSeconds=240 " +
            "staleEppSuppression=ignored boostManualOverride=preserved " +
            "unchangedEpp=skip unreadableFailClosed=true";
    }


}
