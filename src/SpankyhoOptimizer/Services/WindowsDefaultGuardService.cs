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

/// <summary>
/// User-approved, conservative repair of documented problematic registry overrides.
/// Never changes BCD, services, drivers, Defender, NIC, DNS, TCP or Optimizer-managed game/privacy switches.
/// Missing values are healthy: Windows supplies its own version-specific defaults.
/// </summary>

public static partial class WindowsDefaultGuardService
{
    public sealed record Group(string Id, string Title, string Details);
    public sealed record Finding(string GroupId, string Name, string Current, bool Approved, bool NeedsRepair);
    private sealed record Rule(string GroupId, RegistryHive Hive, string Key, string Name, string? BadValue, int? BadAtMost, bool AnyOverride);
    // Scope and anti-flap semantics must not be independently selected by callers.
    private enum RepairInvocation { PeriodicGuard, ExplicitFixer, ExplicitUacWorker }
    private sealed record BackupRecord(DateTime AtUtc, string GroupId, string Hive, string Key, string Name,
        string OldKind, string OldValue, string Action)
    {
        // A preparation entry is not proof that a registry write happened.
        // An Applied receipt with the same ID follows only after readback.
        public string OperationId { get; init; } = Guid.NewGuid().ToString("N");
        public string Phase { get; init; } = "Prepared";
    }

    private static readonly Group[] AvailableGroups =
    [
        new("app-shutdown", "Ukončování aplikací", "AutoEndTasks a příliš krátké HungApp/WaitToKillApp timeouty"),
        new("service-shutdown", "Ukončování služeb", "Hlídá WaitToKillServiceTimeout=5000 ms"),
        new("gpu-tdr", "GPU timeout", "Odstraní ruční TdrDelay, aby platil výchozí timeout ovladače"),
        new("fullscreen", "Fullscreen kompatibilita", "Odstraní jen GameDVR_FSEBehaviorMode=2"),
        new("gpu-priority", "GPU Priority – výchozí", "Sleduje MMCSS Games GPU Priority; požadovaná hodnota 8"),
        new("memory-defaults", "Paměť a izolace služeb", "Hlídá DisablePagingExecutive=0, LargeSystemCache=0 a extrémní SvcHostSplitThreshold=0xFFFFFFFF"),
        new("mmcss-defaults", "Výchozí MMCSS", "Hlídá SystemResponsiveness=20"),
        new("green-ethernet", "Green Ethernet vypnutý", "Kontrola Realtek 2.5GbE. Změna vyžaduje výslovné kliknutí a oprávnění správce; bez restartu adaptéru.")
    ];

    private static readonly Rule[] Rules =
    [
        new("app-shutdown", RegistryHive.CurrentUser, @"Control Panel\Desktop", "AutoEndTasks", "1", null, false),
        new("app-shutdown", RegistryHive.CurrentUser, @"Control Panel\Desktop", "HungAppTimeout", null, 2000, false),
        new("app-shutdown", RegistryHive.CurrentUser, @"Control Panel\Desktop", "WaitToKillAppTimeout", null, 2000, false),
        new("service-shutdown", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", null, 4999, false),
        new("gpu-tdr", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDelay", null, null, true),
        new("fullscreen", RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_FSEBehaviorMode", "2", null, false),
        new("gpu-priority", RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games",
            "GPU Priority", null, null, false),
        new("memory-defaults", RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
            "DisablePagingExecutive", null, null, false),
        new("memory-defaults", RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management",
            "LargeSystemCache", null, null, false),
        new("memory-defaults", RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control",
            "SvcHostSplitThresholdInKB", null, null, true),
        new("mmcss-defaults", RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile",
            "SystemResponsiveness", null, null, false)
    ];

    private static readonly object Sync = new();
    // Allow the first few unexpected reversions to be restored at 5-minute
    // intervals, but pause continuous external write fights after three
    // successful automatic repairs in a rolling hour.
    private const int MaxAutoRestoresPerHour = 3;
    private static readonly TimeSpan AntiFlapWindow = TimeSpan.FromHours(1);
    private static readonly Dictionary<string, List<DateTime>> RecentRepairs = new(StringComparer.Ordinal);
    private static readonly HashSet<string> ReportedThrottles = new(StringComparer.Ordinal);
    private static bool? _lastGreenEthernetEnabled;
    private static string Folder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SpankyhoOptimizer");
    private static string ConsentFile => Path.Combine(Folder, "windows-default-guard.json");
    private static string JournalFile => Path.Combine(Folder, "windows-default-guard-repairs.jsonl");
    public static IReadOnlyList<Group> Groups => AvailableGroups;
    public static TimeSpan Interval => TimeSpan.FromMinutes(5);
    public const int ServiceShutdownDefaultMs = 5000;
    public const string ServiceShutdownDefaultText = "5000";

    public static bool CanRepairMachineRegistry()
    {
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            return new System.Security.Principal.WindowsPrincipal(identity)
                .IsInRole(System.Security.Principal.WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    public static bool NeedsAdministrator(string groupId)
    {
        if (RustNativeCore.TryReadDefaultGuardNeedsAdministrator(groupId, out bool native))
            return native;

        return Rules.Any(rule => rule.GroupId == groupId && rule.Hive == RegistryHive.LocalMachine);
    }

    // All approvals are false for new installations. App user must choose EACH group.
    public static bool IsApproved(string groupId)
    {
        ValidateGroup(groupId);
        lock (Sync) return ReadApprovals().Contains(groupId);
    }

    public static void SetApproved(string groupId, bool approved)
    {
        ValidateGroup(groupId);
        lock (Sync) WriteApprovalAtomically(ConsentFile, groupId, approved);
    }

    // One deliberate UI toggle for the 11 approved registry rules. The NIC
    // observation consent is excluded: it belongs to the Network page.
    // All seven approvals must change in ONE atomic file transaction.
    public static void SetRegistryGuardEnabled(bool enabled)
    {
        lock (Sync)
            WriteRegistryApprovalsAtomically(ConsentFile, enabled);
    }

    public static int CountApprovedRegistryGroups()
    {
        var current = ReadApprovals();
        return AvailableGroups.Count(group =>
            group.Id != "green-ethernet" && current.Contains(group.Id));
    }

    // Internal path override exists ONLY for isolated consent smoke tests.
    // The same interprocess lease protects each group and the bulk toggle.
    private static void WriteRegistryApprovalsAtomically(string path, bool enabled)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fileLock = AcquireApprovalFileLock(path + ".lock");
        var before = ReadApprovalsForWrite(path);
        var after = new HashSet<string>(before, StringComparer.Ordinal);
        foreach (var group in AvailableGroups)
        {
            if (group.Id == "green-ethernet") continue;
            if (enabled) after.Add(group.Id);
            else after.Remove(group.Id);
        }
        if (after.SetEquals(before)) return;
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            AtomicFileService.WriteDurableTemp(candidate,
                JsonSerializer.Serialize(after.OrderBy(x => x).ToArray()));
            File.Move(candidate, path, overwrite: true);
            if (!ReadApprovalsForWrite(path).SetEquals(after))
                throw new IOException("Společné schválení registrů se nepodařilo uložit.");
        }
        finally { try { if (File.Exists(candidate)) File.Delete(candidate); } catch { } }
    }

    // The UI and an independently started process may save different approvals
    // at the same time. Serialize the read/modify/write across processes,
    // without blocking read-only monitoring on the consent file itself.
    private static void WriteApprovalAtomically(string path, string groupId, bool approved)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fileLock = AcquireApprovalFileLock(path + ".lock");
        // Do not overwrite a corrupt, temporarily unreadable or newer-version
        // consent file with an empty default. Monitoring remains fail-closed.
        var after = ReadApprovalsForWrite(path);
        if (approved == after.Contains(groupId)) return; // No-op: avoid disk writes.
        if (approved) after.Add(groupId);
        else after.Remove(groupId);
        string candidate = path + "." + Guid.NewGuid().ToString("N") + ".new";
        try
        {
            AtomicFileService.WriteDurableTemp(candidate,
                JsonSerializer.Serialize(after.OrderBy(x => x).ToArray()));
            File.Move(candidate, path, overwrite: true);
            if (!ReadApprovalsForWrite(path).SetEquals(after))
                throw new IOException("Schválení automatických oprav se nepodařilo bezpečně uložit.");
        }
        finally { try { if (File.Exists(candidate)) File.Delete(candidate); } catch { } }
    }


    private sealed record MachineScan(int Drift, int Unverified, int Tracked);
    private enum RegistryAssessment { Healthy, Drift, Unverified }

    // Pure decision, independent of Windows: unknown key/data type must never
    // be interpreted as a successful default restoration.
    private static RegistryAssessment AssessMachineValue(Rule rule, bool keyAccessible,
        object? value, RegistryValueKind? kind)
    {
        if (!keyAccessible) return RegistryAssessment.Unverified;
        if (value == null) return RegistryAssessment.Healthy; // Absent value = Windows default.
        if (!kind.HasValue || !IsExpectedKind(rule, kind.Value))
            return RegistryAssessment.Unverified;
        return ShouldRestore(rule, value, kind)
            ? RegistryAssessment.Drift : RegistryAssessment.Healthy;
    }


}
