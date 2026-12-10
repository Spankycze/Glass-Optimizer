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
    private static FileStream AcquireApprovalFileLock(string lockPath,
        CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        const int maxAttempts = 12;
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite,
                    FileShare.None);
            }
            catch (IOException ex) when (IsJournalSharingViolation(ex) && attempt < maxAttempts - 1)
            {
                int waitMs = 20 * (attempt + 1);
                if (token.CanBeCanceled)
                {
                    if (token.WaitHandle.WaitOne(waitMs))
                        token.ThrowIfCancellationRequested();
                }
                else Thread.Sleep(waitMs);
            }
        }
        throw new IOException("Současný zápis schválení nelze bezpečně dokončit.");
    }

    // AI Runtime shows registry evidence only; network/NIC monitoring belongs
    // to the Network page. Background Guard uses the default full scan.
    public static IReadOnlyList<Finding> ScanReadOnly(CancellationToken token = default,
        bool includeNetworkObservation = true)
    {
        token.ThrowIfCancellationRequested();
        if (!OperatingSystem.IsWindows()) return [];
        var approved = ReadApprovals();
        var findings = new List<Finding>(Rules.Length);
        foreach (var rule in Rules)
        {
            token.ThrowIfCancellationRequested();
            try
            {
                (bool keyExists, object? current, RegistryValueKind? kind) = ReadRuleValue(rule);
                bool knownType = keyExists && (kind == null || IsExpectedKind(rule, kind.Value));
                bool match = knownType && ShouldRestore(rule, current, kind);
                string currentLabel = FormatReadOnlyValue(rule, keyExists, current, kind);
                findings.Add(new(rule.GroupId, rule.Name,
                    currentLabel, approved.Contains(rule.GroupId), match));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
            {
                // Unknown is not the same as a confirmed change; never repair on failed detection.
                LogService.Info("default-guard", "Scan unavailable: " + rule.Name + " " + e.GetType().Name);
                findings.Add(new(rule.GroupId, rule.Name, "(nezjištěno)", approved.Contains(rule.GroupId), false));
            }
        }
        token.ThrowIfCancellationRequested();
        if (!includeNetworkObservation) return findings;
        try
        {
            string? property = NativeNicTuningService.ReadRealtekGreenEthernetStatus(token);
            token.ThrowIfCancellationRequested();
            string state = property ?? "(nepodporováno)";
            bool wrong = property == "Enabled";
            findings.Add(new("green-ethernet", "Green Ethernet", state,
                approved.Contains("green-ethernet"), wrong));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            LogService.Info("default-guard", "Green Ethernet read unavailable: " + ex.GetType().Name);
            findings.Add(new("green-ethernet", "Green Ethernet", "(nezjištěno)",
                approved.Contains("green-ethernet"), false));
        }
        return findings;
    }

    // The AI page summarizes ALL registry rules that Default Guard actually
    // monitors; its explicit green-NIC observation is handled separately.
    internal static string DescribeAiWindowsRegistryHealth(IReadOnlyList<Finding> findings,
        bool elevated)
    {
        string[] targets = Rules.Select(rule => rule.Name).ToArray();
        var rows = findings.Where(f => targets.Contains(f.Name, StringComparer.Ordinal))
            .ToDictionary(f => f.Name, StringComparer.Ordinal);
        var detail = new List<string>(targets.Length);
        int healthy = 0, drifted = 0, unknown = 0;
        foreach (string name in targets)
        {
            string desired = name switch
            {
                "AutoEndTasks" => "bez agresivního AutoEndTasks=1",
                "HungAppTimeout" => "bez příliš krátkého timeoutu (≤ 2000 ms)",
                "WaitToKillAppTimeout" => "bez příliš krátkého timeoutu (≤ 2000 ms)",
                "WaitToKillServiceTimeout" => "alespoň 5000 ms",
                "TdrDelay" => "Windows Default (bez ručního přepisu)",
                "GameDVR_FSEBehaviorMode" => "bez vynucené hodnoty 2",
                "GPU Priority" => "8 (MMCSS Games)",
                "DisablePagingExecutive" => "0 nebo výchozí Windows",
                "LargeSystemCache" => "0 nebo výchozí Windows",
                "SvcHostSplitThresholdInKB" => "bez extrémní hodnoty 0xFFFFFFFF",
                "SystemResponsiveness" => "20 (MMCSS)",
                _ => "bez nevhodného přepisu"
            };
            if (!rows.TryGetValue(name, out var item) ||
                item.Current is "(nezjištěno)" or "(nepodporováno)" ||
                item.Current.StartsWith("(nepodporovaný typ:", StringComparison.Ordinal))
            {
                unknown++;
                detail.Add(name + ": neověřeno");
                continue;
            }
            if (!item.NeedsRepair)
            {
                healthy++;
                detail.Add(name + ": OK (" + desired + ")");
                continue;
            }
            drifted++;
            // HKCU rules are repairable without elevation. Only HKLM
            // approval requires an already elevated process or explicit UAC.
            bool canRepair = elevated || Rules.Any(rule =>
                rule.Name == name && rule.Hive == RegistryHive.CurrentUser);
            bool paused = false;
            if (item.Approved && canRepair)
            {
                string tokenKey = item.GroupId + "/" + item.Name;
                lock (Sync)
                    paused = ShouldDeferRepeat(false,
                        RecentRepairs.TryGetValue(tokenKey, out var recent) ? recent : null,
                        DateTime.UtcNow);
            }
            string action = DescribeAutoRestoreAction(item.Approved, canRepair, paused);
            detail.Add(name + ": odchylka " + item.Current + " → " + desired + " (" + action + ")");
        }
        // Registry Rules cover narrow HKCU and HKLM overrides. HKLM repairs
        // require an already elevated process or explicit UAC; Green Ethernet
        // is monitor-only and may NEVER reconfigure the active NIC on a timer.
        string ethernet = "Green Ethernet: stav neověřen; požadováno vypnuto (ruční UAC u PC)";
        Finding? green = findings.FirstOrDefault(f => f.GroupId == "green-ethernet");
        if (green != null)
        {
            ethernet = green.Current switch
            {
                "Disabled" => "Green Ethernet: vypnuto (tvoje výjimka, OK)",
                "Enabled" => "Green Ethernet: zapnuto → vypnout ručně přes UAC přímo u PC",
                _ => "Green Ethernet: neověřeno (bez automatického síťového zásahu)"
            };
        }
        return "AI dohled nad registry (pravidlový, bez cloudového modelu): " +
            healthy + "/" + targets.Length + " v pořádku, " + drifted + " odchylek, " +
            unknown + " neověřeno.\n" +
            "Stav na AI stránce je jednorázový snímek při otevření. " +
            "Samostatný Windows Default Guard provádí kontrolu každých 5 minut " +
            "při běžícím aktuálním Optimizeru; opravy HKLM vyžadují správce nebo ruční UAC.\n" +
            string.Join("\n", detail) + "\n" + ethernet;
    }

    private static string DescribeAutoRestoreAction(bool approved, bool elevated, bool paused) =>
        !approved ? "bez povolení opravy" :
        !elevated ? "čeká na správce / ruční UAC" :
        paused ? "automatická obnova dočasně pozastavena (3 automatické opravy/hod)" :
        "automatická obnova povolena";

    public static async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Off the UI startup path; no worker/process is created when all groups are off.
            await Task.Delay(TimeSpan.FromSeconds(45), cancellationToken).ConfigureAwait(false);
            using var timer = new PeriodicTimer(Interval);
            do
            {
                if (cancellationToken.IsCancellationRequested) break;
                try
                {
                    // No Task allocation or registry/NIC work when every consent is off.
                    // Any later approval is picked up on the next five-minute tick.
                    var approved = ReadApprovals();
                    if (approved.Count > 0)
                        await Task.Run(() => RepairScopedOnce(approved,
                            RepairInvocation.PeriodicGuard, cancellationToken), cancellationToken)
                            .ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    // A transient scan/provider failure must not permanently stop
                    // monitoring. Retry at the normal 5-minute interval, not in a loop.
                    LogService.Error("default-guard", "Scan deferred until next cycle", ex);
                }
            } while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { }
        catch (Exception ex) { LogService.Error("default-guard", "Windows default monitoring stopped", ex); }
    }

    public static string[] ApprovedMachineGroups() =>
        ReadApprovals().Where(NeedsAdministrator).OrderBy(id => id, StringComparer.Ordinal).ToArray();

    /// <summary>
    /// Runs ONLY from the explicitly user-invoked, UAC-elevated worker.
    /// It never changes HKCU, NIC, BCD, services, Defender or an unapproved group.
    /// The group IDs are an allowlisted snapshot of the user's Settings consent.
    /// </summary>
    internal static DefaultGuardMachineRepairResult RepairApprovedMachineOnce(
        DefaultGuardMachineRepairRequest request, CancellationToken token)
    {
        if (!CanRepairMachineRegistry())
            throw new UnauthorizedAccessException("Systémové registry vyžadují oprávnění správce.");
        var allowed = ValidateMachineGroupRequest(request);
        if (allowed.Count == 0) return new(0, 0, 0, 0, 0);
        MachineScan before = ScanMachineStates(allowed, token);
        int applied = RepairScopedOnce(allowed, RepairInvocation.ExplicitUacWorker, token);
        MachineScan after = ScanMachineStates(allowed, token);
        return new(before.Drift, after.Drift, after.Tracked, after.Unverified, applied);
    }

    private static HashSet<string> ValidateMachineGroupRequest(
        DefaultGuardMachineRepairRequest request)
    {
        if (request.Groups == null || request.Groups.Length > AvailableGroups.Length ||
            request.Groups.Any(id => string.IsNullOrWhiteSpace(id) ||
                                     !AvailableGroups.Any(group => group.Id == id) ||
                                     !NeedsAdministrator(id)))
            throw new ArgumentException("Neplatné skupiny oprav systémového registru.");
        return new HashSet<string>(request.Groups, StringComparer.Ordinal);
    }

    private static MachineScan ScanMachineStates(HashSet<string> allowed, CancellationToken token)
    {
        int drift = 0, unverified = 0, tracked = 0;
        foreach (var rule in Rules)
        {
            if (rule.Hive != RegistryHive.LocalMachine || !allowed.Contains(rule.GroupId))
                continue;
            tracked++;
            token.ThrowIfCancellationRequested();
            RegistryAssessment status;
            try
            {
                (bool keyExists, object? value, RegistryValueKind? kind) = ReadRuleValue(rule);
                status = AssessMachineValue(rule, keyExists, value, kind);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                System.Security.SecurityException or ArgumentException)
            {
                LogService.Info("default-guard", "Unverified machine value: " +
                    rule.Name + " (" + ex.GetType().Name + ")");
                status = RegistryAssessment.Unverified;
            }
            if (status == RegistryAssessment.Drift) drift++;
            else if (status == RegistryAssessment.Unverified) unverified++;
        }
        return new(drift, unverified, tracked);
    }

    // Invoked by the explicit Fixer action, not by the periodic timer. Keep
    // current consent/revocation checks, but do not exhaust the auto-only budget.
    public static void RepairApprovedOnce(CancellationToken token = default)
    {
        _ = RepairScopedOnce(ReadApprovals(), RepairInvocation.ExplicitFixer, token);
    }

    // Fixer's older RAM-sized svchost override is intentionally outside the
    // periodic guard's single known-bad 0xFFFFFFFF rule. Preserve Fixer's
    // existing narrow heuristic, but use the SAME consent/journal/readback
    // safety contract instead of deleting the value without backup.
    internal static bool IsLegacyRamSizedSvcHostOverride(int valueKb, int installedRamKb) =>
        valueKb > 0 && installedRamKb > 0 &&
        Math.Abs((long)valueKb - installedRamKb) <= Math.Max(65536L, installedRamKb / 20L);
}
