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
    private async Task<bool> RestoreAsync(Owner owner, CancellationToken token)
    {
        try
        {
            if (owner.Kind == "startup")
            {
                // The shared tick inventory can already be minutes old. Even
                // a DISABLED row may have been enabled, removed or repointed
                // while other asynchronous recovery work was running. Always
                // use fresh native HKCU Run evidence before confirming success
                // OR issuing a restorative write to this exact owned entry.
                IReadOnlyList<StartupEntry> latest = await StartupManagerService
                    .GetAiUserRunAsync(token).ConfigureAwait(false);
                if (IsStartupRestoreConfirmed(owner, latest,
                        requireNativeAdmission: true))
                    return true; // Verified existing user restoration.
                if (IsExternallyResolvedStartupWithoutDisabledSlot(owner, latest,
                        requireNativeAdmission: true))
                {
                    // The user replaced the Run command and the AI-owned
                    // disabled slot no longer exists. Nothing remains for AI
                    // to restore; relinquish ownership without ANY Windows
                    // write. A surviving disabled twin always blocks release.
                    LogService.Info("ai-system",
                        $"AI_APP_IDLE_EXTERNAL_STARTUP_RESOLVED app={owner.AppKey} " +
                        "disabledSlotAbsent=true windowsWrites=0");
                    return true;
                }
                StartupEntry? current = FindAdmissibleOwnedRestore(
                    owner, latest, requireNativeAdmission: true);
                if (current is null) return false;
                await StartupManagerService.SetEnabledAsync(current, true, token)
                    .ConfigureAwait(false);
                // Do not discard durable ownership until the actual HKCU
                // Run entry is observed enabled again. SetEnabledAsync may
                // complete despite a later native readback contradiction.
                var confirmed = await StartupManagerService
                    .GetAiUserRunAsync(token).ConfigureAwait(false);
                return IsStartupRestoreConfirmed(owner, confirmed,
                    requireNativeAdmission: true);
            }
            if (owner.Kind == "service")
            {
                using var service = new ServiceController(owner.Id);
                if (service.Status == ServiceControllerStatus.Running) return true;
                if (!AiThirdPartyIdlePolicy.MayRestoreServiceStart(
                        owner.OriginallyRunning, service.Status,
                        (int)service.StartType, owner.OriginalServiceStartMode))
                    return false;
                service.Start();
                service.WaitForStatus(ServiceControllerStatus.Running,
                    TimeSpan.FromSeconds(8));
                return service.Status == ServiceControllerStatus.Running;
            }
            // Task ownership is no longer part of the AI third-party idle
            // automation contract. Generic startup editing remains separate.
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Manual cancellation cannot be treated as an ordinary blocked
            // candidate. The owned journal remains durable and the caller
            // must report that restoration was interrupted.
            throw;
        }
        catch (Exception ex)
        {
            LogService.Error("ai-system",
                $"AI app idle restore blocked kind={owner.Kind} id={owner.Id}", ex);
        }
        return false;
    }

    // Registry value names are case-insensitive slots. A different command
    // in the SAME name/hive/view/Run key still occupies that slot. Refuse an
    // AI disable if its reversible SpankyhoDisabled destination is already
    // occupied, rather than persisting a spurious owner and failing only at
    // the native collision gate. Different registry views remain independent.
    private static bool HasRegistrySlot(
        StartupEntry entry, IReadOnlyList<StartupEntry> rows, bool enabled)
    {
        foreach (StartupEntry row in rows)
            if (row.Enabled == enabled &&
                string.Equals(row.SourceKind, "Registry", StringComparison.OrdinalIgnoreCase) &&
                row.Hive == entry.Hive && row.View == entry.View &&
                string.Equals(row.RunPath, entry.RunPath, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(row.Name, entry.Name, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    // Only one optional HKCU user Run entry can be admitted per AI cycle.
    // Select the first policy-allowed candidate whose reversible destination
    // is EMPTY; never award a disabled value already owned by another writer.
    // Actual auto-writes additionally demand canonical native admission;
    // keep legacy pure policy parity for read-only synthetic fixtures.
    private static StartupEntry? FindAdmissibleStartup(
        string app, IReadOnlyList<StartupEntry> entries,
        bool requireNativeAdmission = false)
    {
        foreach (StartupEntry entry in entries)
            if (AiThirdPartyIdlePolicy.CanManageStartup(app, entry) &&
                (!requireNativeAdmission || CanCommitOwnedStartup(entry)) &&
                !HasRegistrySlot(entry, entries, enabled: false))
                return entry;
        return null;
    }

    // The pre-WAL admission must prove the startup inventory identity is
    // bound to this EXACT native HKCU Run slot. ReadKey builds Id from
    // hive/view/path/name; a stale or malformed mismatched Id must never
    // become a durable owner even if the displayed executable looks valid.
    // Native mutation and the fresh prewrite readback retain their own gates.
    internal static bool CanCommitOwnedStartup(StartupEntry? entry)
    {
        if (entry is null) return false;
        bool identityOk = RustNativeCore.TryThirdPartyValidateStartupCommitIdentity(
            entry.Enabled,
            entry.Hive == Microsoft.Win32.RegistryHive.CurrentUser,
            (int)entry.View,
            entry.RunPath,
            entry.Name,
            entry.Id,
            out bool nativeValid)
            ? nativeValid
            : entry is { Enabled: true, Hive: Microsoft.Win32.RegistryHive.CurrentUser } &&
              string.Equals(entry.RunPath,
                  @"Software\Microsoft\Windows\CurrentVersion\Run",
                  StringComparison.OrdinalIgnoreCase) &&
              string.Equals(entry.Id,
                  $"{entry.Hive}|{entry.View}|{entry.RunPath}|{entry.Name}",
                  StringComparison.OrdinalIgnoreCase);
        return identityOk && StartupManagerService.IsAdmissibleRegistryStartupMove(entry);
    }

    // The second lookup happens against a FRESH native snapshot immediately
    // before a persisted startup mutation. Matching the journal identity is
    // mandatory; merely finding some other allowed launcher is insufficient.
    private static bool HasCurrentAdmissibleStartup(
        string app, Owner owner, IReadOnlyList<StartupEntry> entries,
        bool requireNativeAdmission = false)
    {
        foreach (StartupEntry entry in entries)
            if (IsSameStartup(entry, owner) &&
                AiThirdPartyIdlePolicy.CanManageStartup(app, entry) &&
                (!requireNativeAdmission || CanCommitOwnedStartup(entry)) &&
                !HasRegistrySlot(entry, entries, enabled: false))
                return true;
        return false;
    }

    // A postwrite disabled row is not sufficient if Run was concurrently
    // repopulated under the same name (even with a changed command).
    // Preserve the durable owner when readback is not unambiguous.
    private static bool IsStartupDisableConfirmed(
        Owner owner, StartupEntry original, IReadOnlyList<StartupEntry> rows,
        bool requireNativeAdmission = false) =>
        rows.Any(row => !row.Enabled && IsSameStartup(row, owner) &&
            (!requireNativeAdmission || CanRestoreOwnedStartup(owner, row))) &&
        !HasRegistrySlot(original, rows, enabled: true);

    // These direct loops avoid allocating a captured LINQ predicate on
    // every owned-startup recovery. Ordering is identical to FirstOrDefault
    // and the acceptance criteria are deliberately unchanged.
    private static StartupEntry? FindMatchingStartup(
        Owner owner, IReadOnlyList<StartupEntry> current)
    {
        foreach (StartupEntry row in current)
            if (IsSameStartup(row, owner)) return row;
        return null;
    }


    private const int MaxJournalBytes = 262144;

    // A FileInfo.Length check followed by File.ReadAllText has a TOCTOU
    // window if an external writer doesn't honor our cross-host lease.
    // Bound the ACTUAL bytes consumed, and reject invalid UTF-8 rather than
    // silently replacing malformed journal identity characters.
    private readonly record struct BoundedJournalPayload(
        string Text, byte[] Digest);


}
