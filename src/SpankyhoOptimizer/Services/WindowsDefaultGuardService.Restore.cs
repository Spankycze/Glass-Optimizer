using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsDefaultGuardService
{


    private static int RepairScopedOnce(HashSet<string> approved,
        RepairInvocation invocation, CancellationToken token)
    {
        var policy = InvocationPolicy(invocation);
        bool machineOnly = policy.MachineOnly;
        bool explicitUserAction = !policy.Automatic;
        if (!OperatingSystem.IsWindows() || approved.Count == 0) return 0;
        int applied = 0;
        bool hasAdministratorRights = CanRepairMachineRegistry();
        if (machineOnly && !hasAdministratorRights)
            throw new UnauthorizedAccessException("Správcovské oprávnění chybí.");
        if (!machineOnly && approved.Contains("green-ethernet"))
        {
            // Monitoring only. Mutating an active NIC can sever the user's
            // remote connection even with -NoRestart; never do it on a timer.
            try
            {
                string? state = NativeNicTuningService.ReadRealtekGreenEthernetStatus(token);
                token.ThrowIfCancellationRequested();
                if (state is "Enabled" or "Disabled")
                {
                    bool enabled = state == "Enabled";
                    bool stateChanged;
                    lock (Sync)
                    {
                        stateChanged = ShouldReportGreenChange(_lastGreenEthernetEnabled, enabled);
                        _lastGreenEthernetEnabled = enabled;
                    }
                    if (stateChanged)
                        LogService.Info("default-guard", enabled
                            ? "Green Ethernet enabled; explicit local apply needed"
                            : "Green Ethernet confirmed disabled");
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
            catch (Exception ex) { LogService.Info("default-guard", "NIC monitor skipped: " + ex.GetType().Name); }
        }
        foreach (var rule in Rules)
        {
            token.ThrowIfCancellationRequested();
            if (!approved.Contains(rule.GroupId)) continue;
            if (machineOnly && rule.Hive != RegistryHive.LocalMachine)
                continue;
            if (rule.Hive == RegistryHive.LocalMachine && !hasAdministratorRights)
                continue; // Non-elevated instance monitors only; no failed HKLM write attempts.
            string tokenKey = rule.GroupId + "/" + rule.Name;
            bool deferred, announcePause = false;
            lock (Sync)
            {
                deferred = ShouldDeferRepeat(explicitUserAction,
                    RecentRepairs.TryGetValue(tokenKey, out var recent) ? recent : null,
                    DateTime.UtcNow);
                if (deferred) announcePause = ReportedThrottles.Add(tokenKey);
                else ReportedThrottles.Remove(tokenKey);
            }
            if (deferred)
            {
                if (announcePause)
                    LogService.Info("default-guard", "Repeatedly changed registry value paused after " +
                        MaxAutoRestoresPerHour + " auto-restores/hour: " + tokenKey);
                continue;
            }

            try
            {
                (bool _, object? current, RegistryValueKind? kind) = ReadRuleValue(rule);
                if (current == null || kind is null) continue;
                if (!ShouldRestore(rule, current, kind)) continue;

                // Periodic monitoring always rechecks the user's CURRENT consent.
                // Explicit UAC worker instead uses the allowlisted approval snapshot
                // captured at the user's button click. An alternate admin account
                // may have a different LocalAppData profile or no consent file.
                lock (Sync)
                {
                    token.ThrowIfCancellationRequested();
                    // Same lease as SetApproved across ALL processes, not only
                    // this instance's Sync. No revoked consent may slip between
                    // final verification and the journaled registry write.
                    // The explicitly approved, machine-only UAC worker instead
                    // keeps its button-click snapshot (possibly another user).
                    using var consentLease = machineOnly ? null :
                        AcquireApprovalFileLock(ConsentFile + ".lock", token);
                    token.ThrowIfCancellationRequested();
                    if (!ShouldApplyWithConsent(machineOnly, rule.GroupId, approved,
                            currentApprovals: !machineOnly ? ReadApprovals() : null))
                        continue;
                    // Guard against a second automatic cycle racing while we
                    // were reading the current value outside the lock.
                    if (ShouldDeferRepeat(explicitUserAction,
                        RecentRepairs.TryGetValue(tokenKey, out var updated) ? updated : null,
                        DateTime.UtcNow))
                        continue;

                    using RegistryKey baseKey = RegistryKey.OpenBaseKey(rule.Hive, RegistryView.Registry64);
                    using RegistryKey? writable = baseKey.OpenSubKey(rule.Key, writable: true);
                    if (writable == null) throw new IOException("Registr není přístupný pro zápis.");
                    object? recheck = writable.GetValue(rule.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    if (!Equals(recheck, current) || writable.GetValueKind(rule.Name) != kind)
                        continue; // A different process already changed this value.

                    // Journal the exact original value BEFORE any write.
                    bool removeOverride = RestoresByRemovingValue(rule);
                    string action = removeOverride ? "Remove override" : rule.GroupId switch
                    {
                        "service-shutdown" => "Set " + ServiceShutdownDefaultText,
                        "gpu-priority" => "Set 8",
                        "mmcss-defaults" => "Set 20",
                        "memory-defaults" => "Set 0",
                        _ => throw new InvalidOperationException("Unknown default-guard restore operation.")
                    };
                    var backup = new BackupRecord(DateTime.UtcNow, rule.GroupId, rule.Hive.ToString(),
                        rule.Key, rule.Name, kind.ToString(),
                        Convert.ToString(current, CultureInfo.InvariantCulture) ?? "", action);
                    SaveRollback(backup, token);
                    token.ThrowIfCancellationRequested();
                    if (removeOverride)
                        writable.DeleteValue(rule.Name, throwOnMissingValue: false);
                    else if (rule.GroupId == "service-shutdown")
                        writable.SetValue(rule.Name, ServiceShutdownDefaultText, RegistryValueKind.String);
                    else if (rule.GroupId == "gpu-priority")
                        writable.SetValue(rule.Name, 8, RegistryValueKind.DWord);
                    else if (rule.GroupId == "mmcss-defaults")
                        writable.SetValue(rule.Name, 20, RegistryValueKind.DWord);
                    else if (rule.GroupId == "memory-defaults")
                        writable.SetValue(rule.Name, 0, RegistryValueKind.DWord);
                    else
                        throw new InvalidOperationException("Unknown default-guard restore operation.");

                    object? verified = writable.GetValue(rule.Name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                    bool restoreVerified = removeOverride ? verified == null :
                        rule.GroupId switch
                        {
                            "service-shutdown" => string.Equals(verified?.ToString(), ServiceShutdownDefaultText, StringComparison.Ordinal),
                            "gpu-priority" => Equals(verified, 8),
                            "mmcss-defaults" => Equals(verified, 20),
                            "memory-defaults" => Equals(verified, 0),
                            _ => false
                        };
                    if (!restoreVerified)
                        throw new IOException("Po zápisu nebyl potvrzen požadovaný stav registru.");
                    SaveCompletedReceipt(backup);
                    // Only scheduled Guard repairs consume the auto-only budget;
                    // explicit UAC and Fixer actions do not, regardless of scope.
                    RecordSuccessfulRepair(tokenKey, DateTime.UtcNow,
                        automatic: policy.Automatic);
                }
                applied++; // Count only our own successful, verified write.
                LogService.Info("default-guard", "RESTORED " + rule.GroupId + "/" + rule.Name +
                    " (original value recorded in rollback journal)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException
                or ArgumentException or InvalidOperationException)
            {
                // No privilege escalation, service stop, retry storm or unbounded wait.
                LogService.Error("default-guard", "Skipped registry repair: " + rule.Name, ex);
            }
        }
        return applied;
    }


    private static void SaveRollback(BackupRecord record, CancellationToken token = default) =>
        AppendJournalLine(JournalFile, JsonSerializer.Serialize(record), token);

}
