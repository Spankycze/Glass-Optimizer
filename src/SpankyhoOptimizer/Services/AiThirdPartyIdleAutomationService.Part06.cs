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
        return await RestoreAsyncPhase(owner, token);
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
