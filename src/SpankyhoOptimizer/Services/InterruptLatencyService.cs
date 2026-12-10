using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public sealed record DeviceInterruptState(
    string Category,
    string Name,
    string InstanceId,
    bool? MsiSupported,
    int? DevicePolicy,
    string PolicyText,
    string CpuMaskText,
    bool HasExplicitCpuMask);

public sealed record NicAffinityExperimentResult(
    bool KeptTrial,
    double BaselineScore,
    double TrialScore,
    string Message);

public static partial class InterruptLatencyService
{
    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };
    private sealed record AffinityBackup(
        string InstanceId,
        bool HadDevicePolicy,
        int? DevicePolicy,
        bool HadAssignmentMask,
        byte[]? AssignmentMask,
        DateTime SavedUtc);

    private static readonly SemaphoreSlim AffinityGate = new(1, 1);
    private static readonly object BackupFileGate = new();
    private static string BackupPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "SpankyhoOptimizer", "State", "interrupt-affinity-backups.json");
    public static async Task<IReadOnlyList<DeviceInterruptState>> ReadAsync(CancellationToken token = default)
    {
        var hardware = await HardwareSnapshotService.GetAsync(false, token).ConfigureAwait(false);
        return await Task.Run(() => ReadDevices(hardware.Devices, token), token).ConfigureAwait(false);
    }

    public static bool HasAffinityBackup(string instanceId)
    {
        lock (BackupFileGate)
            return LoadBackups().Any(x => x.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase));
    }

    public static async Task<NicAffinityExperimentResult> RunNicAffinityExperimentAsync(
        DeviceInterruptState device,
        CancellationToken token = default)
    {
        if (!device.Category.Equals("NIC", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Affinity A/B experiment je povolen pouze pro NIC.");
        if (HasAffinityBackup(device.InstanceId))
            throw new InvalidOperationException("Pro toto NIC už existuje uložený rollback. Nejdřív vrať původní affinity.");

        await AffinityGate.WaitAsync(token).ConfigureAwait(false);
        bool mutated = false;
        try
        {
            NetworkDiagnosticsService.Invalidate();
            var baseline = await NetworkDiagnosticsService.MeasureAsync(samples: 10, token: token).ConfigureAwait(false);
            if (baseline.Received == 0)
                throw new InvalidOperationException("ICMP baseline nemá odpovědi; affinity test nelze vyhodnotit.");

            var backup = CaptureAffinity(device.InstanceId);
            SaveBackup(backup);

            ApplySpreadMessagesPolicy(device.InstanceId);
            mutated = true;
            await RestartDeviceAsync(device.InstanceId, token).ConfigureAwait(false);
            await Task.Delay(1200, token).ConfigureAwait(false);

            NetworkDiagnosticsService.Invalidate();
            var trial = await NetworkDiagnosticsService.MeasureAsync(samples: 10, token: token).ConfigureAwait(false);
            if (trial.Received == 0)
                throw new InvalidOperationException("Po změně affinity NIC nemá ICMP odpovědi.");

            var evaluation = NicAbEvaluationPolicy.Evaluate(baseline, trial);
            double baselineScore = evaluation.BaselineScore;
            double trialScore = evaluation.TrialScore;
            bool improved = evaluation.Improved;

            if (!improved)
            {
                RestoreAffinityValues(backup);
                await RestartDeviceAsync(device.InstanceId, CancellationToken.None).ConfigureAwait(false);
                mutated = false;
                RemoveBackup(device.InstanceId);
            }

            string message = improved
                ? $"NIC affinity test lepší — Spread messages ponecháno. Score {baselineScore:0.0} → {trialScore:0.0}. Původní stav je uložen pro rollback."
                : $"NIC affinity test nebyl lepší — původní stav automaticky obnoven. Score {baselineScore:0.0} → {trialScore:0.0}.";

            LogService.Info("interrupt",
                $"NIC_AFFINITY_AB_TEST keptTrial={improved} baselineScore={baselineScore:0.00} trialScore={trialScore:0.00} instance={device.InstanceId}");
            return new NicAffinityExperimentResult(improved, baselineScore, trialScore, message);
        }
        catch
        {
            if (mutated)
            {
                try
                {
                    var backup = LoadBackups().FirstOrDefault(x =>
                        x.InstanceId.Equals(device.InstanceId, StringComparison.OrdinalIgnoreCase));
                    if (backup != null)
                    {
                        RestoreAffinityValues(backup);
                        await RestartDeviceAsync(device.InstanceId, CancellationToken.None).ConfigureAwait(false);
                        RemoveBackup(device.InstanceId);
                    }
                }
                catch (Exception rollbackEx)
                {
                    LogService.Error("interrupt", "NIC affinity experiment rollback failed", rollbackEx);
                }
            }
            throw;
        }
        finally
        {
            AffinityGate.Release();
            NetworkDiagnosticsService.Invalidate();
        }
    }

    public static async Task RestoreNicAffinityAsync(
        string instanceId,
        CancellationToken token = default)
    {
        await AffinityGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            var backup = LoadBackups().FirstOrDefault(x =>
                x.InstanceId.Equals(instanceId, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("Pro toto NIC není uložený affinity rollback.");

            RestoreAffinityValues(backup);
            await RestartDeviceAsync(instanceId, token).ConfigureAwait(false);
            RemoveBackup(instanceId);
            LogService.Info("interrupt", "NIC_AFFINITY_RESTORE_OK instance=" + instanceId);
        }
        finally
        {
            AffinityGate.Release();
            NetworkDiagnosticsService.Invalidate();
        }
    }

    private static AffinityBackup CaptureAffinity(string instanceId)
    {
        string path = AffinityRegistryPath(instanceId);
        using var key = Registry.LocalMachine.OpenSubKey(path, false);
        object? policyRaw = key?.GetValue("DevicePolicy");
        object? maskRaw = key?.GetValue("AssignmentSetOverride");
        byte[]? mask = maskRaw as byte[];
        if (maskRaw != null && mask == null)
            throw new InvalidOperationException(
                "AssignmentSetOverride má nepodporovaný registry typ; affinity experiment nebude proveden.");

        return new AffinityBackup(
            instanceId,
            policyRaw != null,
            policyRaw == null ? null : Convert.ToInt32(policyRaw),
            mask != null,
            mask,
            DateTime.UtcNow);
    }

    private static void ApplySpreadMessagesPolicy(string instanceId)
    {
        using var key = Registry.LocalMachine.CreateSubKey(AffinityRegistryPath(instanceId), true)
            ?? throw new InvalidOperationException("Interrupt Affinity Policy registry není dostupný.");
        key.SetValue("DevicePolicy", 5, RegistryValueKind.DWord);
        key.DeleteValue("AssignmentSetOverride", throwOnMissingValue: false);
        int readBack = Convert.ToInt32(key.GetValue("DevicePolicy", -1));
        if (readBack != 5)
            throw new InvalidOperationException("Affinity DevicePolicy read-back nepotvrdil SpreadMessagesAcrossAllProcessors.");
    }

    private static void RestoreAffinityValues(AffinityBackup backup)
    {
        using var key = Registry.LocalMachine.CreateSubKey(AffinityRegistryPath(backup.InstanceId), true)
            ?? throw new InvalidOperationException("Interrupt Affinity Policy registry není dostupný.");

        if (backup.HadDevicePolicy && backup.DevicePolicy.HasValue)
            key.SetValue("DevicePolicy", backup.DevicePolicy.Value, RegistryValueKind.DWord);
        else
            key.DeleteValue("DevicePolicy", throwOnMissingValue: false);

        if (backup.HadAssignmentMask && backup.AssignmentMask != null)
            key.SetValue("AssignmentSetOverride", backup.AssignmentMask, RegistryValueKind.Binary);
        else
            key.DeleteValue("AssignmentSetOverride", throwOnMissingValue: false);
    }


    private static readonly string[] MsiValueNames = { "MSISupported" };
    private static readonly string[] AffinityValueNames = { "DevicePolicy", "AssignmentSetOverride" };


}
