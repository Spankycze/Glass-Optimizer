using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed record AiSecurityHardeningHealth(
    DateTime UpdatedUtc, bool Enabled, int Total, int Compliant, int Managed,
    int ManualOverrides, string LastAction, string LastError);

public sealed partial class AiSecurityHardeningService
{
    public static bool AutomaticMutationAllowed => false;
    private sealed record Target(string Id, RegistryHive Hive, string Path, string Name, int Value);
    private sealed record Ownership(string Id, bool OriginalExists, int OriginalValue, int AppliedValue,
        bool Managed, bool Suppressed, int ManualOverrides);

    // A security value that exists but is not stored as a number (REG_BINARY
    // written by an installer, REG_MULTI_SZ patch) is never evidence of
    // compliance. This sentinel differs from every Target.Value above, so the
    // guard re-hardens it, and from any tracked AppliedValue, so an existing
    // ownership record keeps its manual-override protection instead of being
    // restored blind. No real DWORD policy value is int.MinValue.
    private const int NonNumericValue = int.MinValue;

    private static readonly Target[] Targets =
    {
        new("sec.uac", RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableLUA", 1),
        new("sec.securedesktop", RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 1),
        new("sec.wdigest", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\SecurityProviders\WDigest", "UseLogonCredential", 0),
        new("sec.alwaysinstallelevated", RegistryHive.LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\Installer", "AlwaysInstallElevated", 0),
        new("sec.restrictsam", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "RestrictAnonymousSAM", 1),
        new("sec.restrictanon", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "RestrictAnonymous", 1),
        new("sec.nolmhash", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "NoLMHash", 1),
        new("sec.blankpassword", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "LimitBlankPasswordUse", 1),
        new("sec.everyoneanon", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Lsa", "EveryoneIncludesAnonymous", 0),
        new("sec.safedll", RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager", "SafeDllSearchMode", 1),
        new("sec.autorun", RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 255)
    };

    private static readonly string Root = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SpankyhoOptimizer");
    private static readonly string StatePath = Path.Combine(Root, "ai-security-ownership.json");
    private static readonly string HealthPath = Path.Combine(Root, "ai-security-health.json");
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly ObservedJsonSnapshotCache<AiSecurityHardeningHealth> HealthSnapshot = new(HealthPath);
    private Dictionary<string, Ownership> _owned = new(StringComparer.OrdinalIgnoreCase);
    private DateTime _nextAuditUtc;
    private string _lastAction = "Security guard observing";
    private string _lastError = "";

    public static AiSecurityHardeningHealth? ReadHealth() => HealthSnapshot.TryRead();

    public Task RestoreAllAsync(CancellationToken token = default) => TickAsync(false, token);

    public async Task TickAsync(bool enabled, CancellationToken token)
    {
        // Security is manual-only. Older configs may still request this scope;
        // in that case restore any prior AI-owned values instead of mutating security.
        enabled &= AutomaticMutationAllowed;
        if (enabled && DateTime.UtcNow < _nextAuditUtc) return;
        await Gate.WaitAsync(token).ConfigureAwait(false);
        await TickAsyncPhase(enabled, token);
    }

    private async Task RestoreOwnedAsync(Target target, Ownership own, CancellationToken token)
    {
        var current = Read(target);
        if (!current.Exists || current.Value != own.AppliedValue)
        {
            _owned[target.Id] = own with
            {
                Managed = false,
                Suppressed = true,
                ManualOverrides = own.ManualOverrides + 1
            };
            _lastAction = "Preserved manual security override: " + target.Id;
            await PersistAsync(token).ConfigureAwait(false);
            return;
        }

        using RegistryKey root = RegistryKey.OpenBaseKey(target.Hive, RegistryView.Registry64);
        using RegistryKey key = root.CreateSubKey(target.Path, writable: true)
            ?? throw new InvalidOperationException("Cannot open security target: " + target.Id);
        if (own.OriginalExists)
            key.SetValue(target.Name, own.OriginalValue, RegistryValueKind.DWord);
        else
            key.DeleteValue(target.Name, throwOnMissingValue: false);

        _owned[target.Id] = own with { Managed = false };
        await PersistAsync(token).ConfigureAwait(false);
    }

    private static (bool Exists, int Value) Read(Target target)
    {
        int targetIndex = Array.IndexOf(Targets, target);
        if (targetIndex >= 0 && RustNativeCore.TryReadAiSecurityTarget(targetIndex, out bool nativeExists, out int nativeValue))
            return (nativeExists, nativeValue);

        // One native query answers presence and value; the managed reader opens
        // the key and enumerates all of its value names to prove this one is
        // there. No answer from the native core keeps the reader in charge.
        RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
            target.Hive, RegistryView.Registry64, target.Path, target.Name);
        if (reading is { } answer)
            return answer.Present
                ? (true, RustNativeCore.TryCoerceDword(answer.Value) ?? NonNumericValue)
                : (false, 0);
        using RegistryKey root = RegistryKey.OpenBaseKey(target.Hive, RegistryView.Registry64);
        using RegistryKey? key = root.OpenSubKey(target.Path);
        if (key == null || !key.GetValueNames().Contains(target.Name, StringComparer.OrdinalIgnoreCase))
            return (false, 0);
        return (true, RustNativeCore.TryCoerceDword(key.GetValue(target.Name, 0)) ?? NonNumericValue);
    }

    private static void Write(Target target, int value)
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(target.Hive, RegistryView.Registry64);
        using RegistryKey key = root.CreateSubKey(target.Path, writable: true)
            ?? throw new InvalidOperationException("Cannot open security target: " + target.Id);
        key.SetValue(target.Name, value, RegistryValueKind.DWord);
    }

    private Task PersistAsync(CancellationToken token) =>
        AtomicFileService.WriteTextAsync(StatePath, JsonSerializer.Serialize(_owned), token);

    private async Task PublishAsync(bool enabled, CancellationToken token)
    {
        int total = Targets.Length;
        int compliant;
        if (!RustNativeCore.TryProbeAiSecurityHealth(out total, out compliant))
        {
            total = Targets.Length;
            compliant = 0;
            foreach (Target t in Targets)
            {
                try { var current = Read(t); if (current.Exists && current.Value == t.Value) compliant++; }
                catch { }
            }
        }

        var health = new AiSecurityHardeningHealth(DateTime.UtcNow, enabled, total, compliant,
            _owned.Values.Count(x => x.Managed), _owned.Values.Sum(x => x.ManualOverrides),
            _lastAction, _lastError);
        await AtomicFileService.WriteTextAsync(HealthPath, JsonSerializer.Serialize(health), token).ConfigureAwait(false);
    }

    private static bool IsElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }
}