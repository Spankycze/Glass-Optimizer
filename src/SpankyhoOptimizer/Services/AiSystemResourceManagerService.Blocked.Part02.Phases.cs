using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private (DateTime NowUtc, double RoundedLoad, AiMeasuredOptimizationPolicy.Summary Measured, int Managed, int Sleeping, int Blocked, int ManagedServices, int ManagedTasks, int ManagedDrivers) WriteHealthCountsPhase(
        AiSystemRuntimeConfig config, double loadPercent, bool gameActive, bool realIdle)
    {
        DateTime nowUtc = DateTime.UtcNow;
        double roundedLoad = Math.Round(loadPercent, 1);
        AiMeasuredOptimizationPolicy.HealthEvaluation result =
            AiMeasuredOptimizationPolicy.EvaluateHealth(
                _items.Values, nowUtc, _lastHealthFingerprint?.LatestTarget);
        AiMeasuredOptimizationPolicy.HealthCounts totals = result.Counts;
        AiMeasuredOptimizationPolicy.Summary measured = result.Measured;
        int managed;
        int sleeping;
        int blocked;
        int managedServices;
        int managedTasks;
        int managedDrivers;
        // This is an actual SCM-verified opt-out, not a measured CPU win.
        // Count the stopped, AI-owned service but never fabricate A/B/A savings.
        if (RustNativeCore.TryAiResourceAggregateHealthCounts(
            new RustNativeCore.AiResourceHealthCountNativeInput
            {
                Managed = totals.Managed,
                Sleeping = totals.Sleeping,
                Blocked = totals.Blocked,
                ServiceManaged = totals.ServiceManaged,
                TaskManaged = totals.TaskManaged,
                DriverManaged = totals.DriverManaged,
                OptionalTaskManagedCount = _optionalTasks.ManagedCount,
                SearchManaged = (byte)(_searchOptimization.IsManaged ? 1 : 0),
                BluetoothManaged = (byte)(_bluetoothOptimization.IsManaged ? 1 : 0),
                LocationManaged = (byte)(_locationOptimization.IsManaged ? 1 : 0),
                UnusedPnpManaged = (byte)(_unusedPnpDevices.IsManaged ? 1 : 0),
                SearchMaintenanceTaskManaged = (byte)(_searchMaintenanceTask.IsManaged ? 1 : 0),
            },
            out RustNativeCore.AiResourceHealthCountNativeOutput aggregated))
        {
            managed = aggregated.Managed;
            sleeping = aggregated.Sleeping;
            blocked = aggregated.Blocked;
            managedServices = aggregated.ServiceManaged;
            managedTasks = aggregated.TaskManaged;
            managedDrivers = aggregated.DriverManaged;
        }
        else
        {
            managed = totals.Managed;
            sleeping = totals.Sleeping;
            blocked = totals.Blocked;
            managedServices = totals.ServiceManaged;
            managedTasks = totals.TaskManaged;
            managedDrivers = totals.DriverManaged;
            if (_searchOptimization.IsManaged)
            {
                managed++;
                sleeping++;
                managedServices++;
            }
            if (_bluetoothOptimization.IsManaged)
            {
                managed++;
                sleeping++;
                managedServices++;
            }
            if (_locationOptimization.IsManaged)
            {
                managed++;
                sleeping++;
                managedServices++;
            }
            if (_unusedPnpDevices.IsManaged)
            {
                managed++;
                sleeping++;
                managedDrivers++;
            }
            int optionalTaskManaged = _optionalTasks.ManagedCount +
                (_searchMaintenanceTask.IsManaged ? 1 : 0);
            managed += optionalTaskManaged;
            sleeping += optionalTaskManaged;
            managedTasks += optionalTaskManaged;
        }
        return (nowUtc, roundedLoad, measured, managed, sleeping, blocked, managedServices, managedTasks, managedDrivers);
    }

    private void WriteHealthPublishPhase(
        AiSystemRuntimeConfig config, bool gameActive, bool realIdle,
        DateTime nowUtc, double roundedLoad, AiMeasuredOptimizationPolicy.Summary measured,
        int managed, int sleeping, int blocked, int managedServices, int managedTasks, int managedDrivers)
    {
        var fingerprint = new AiSystemHealthFingerprint(
            config.Enabled, config.ServicesEnabled, config.ScheduledTasksEnabled,
            config.OptionalDevicesEnabled,
            managed, sleeping, blocked, _restoredCount,
            managedServices, managedTasks, managedDrivers,
            measured.ActiveVerified, measured.ConfirmedLast7Days,
            measured.LatestBenefitPp, measured.LatestBenefitPercent,
            measured.LatestTarget, measured.LatestVerifiedUtc,
            measured.LatestObservedAvailableRamBenefitMiB,
            _lastAction, _lastError,
            roundedLoad, gameActive, realIdle);

        bool hasPreviousFingerprint = _lastHealthFingerprint is AiSystemHealthFingerprint;
        bool fingerprintEqual = _lastHealthFingerprint is AiSystemHealthFingerprint previous &&
            previous == fingerprint;
        bool skipHealthWrite = RustNativeCore.TryAiResourceShouldSkipHealthWrite(
            hasPreviousFingerprint,
            fingerprintEqual,
            _lastHealthWriteUtc,
            nowUtc,
            TimeSpan.FromMinutes(2),
            out bool nativeSkipHealthWrite)
            ? nativeSkipHealthWrite
            : fingerprintEqual &&
              _lastHealthWriteUtc != DateTime.MinValue &&
              nowUtc - _lastHealthWriteUtc < TimeSpan.FromMinutes(2);
        if (skipHealthWrite)
            return;

        var health = new AiSystemRuntimeHealth(
            nowUtc,
            config.Enabled,
            config.ServicesEnabled,
            config.ScheduledTasksEnabled,
            config.OptionalDevicesEnabled,
            managed,
            sleeping,
            blocked,
            _restoredCount,
            managedServices,
            managedTasks,
            managedDrivers,
            _lastAction,
            _lastError,
            roundedLoad,
            gameActive,
            realIdle,
            measured.ActiveVerified,
            measured.ConfirmedLast7Days,
            measured.LatestBenefitPp,
            measured.LatestBenefitPercent,
            measured.LatestTarget,
            measured.LatestVerifiedUtc,
            measured.LatestObservedAvailableRamBenefitMiB);

        Directory.CreateDirectory(StateDirectory);
        // Serialize directly to UTF-8; retain the existing atomic file
        // replacement and publish health only after durable success.
        // Unique sidecars keep two RuntimeHosts from trampling the same
        // fixed .tmp payload for this shared machine health file.
        AtomicFileService.WriteAllBytesAtomic(
            HealthPath, JsonSerializer.SerializeToUtf8Bytes(health));
        _lastHealthFingerprint = fingerprint;
        _lastHealthWriteUtc = nowUtc;
        lock (SnapshotGate)
        {
            CachedHealth = health;
            CachedHealthStamp = HealthMetadata.Read();
        }
    }
}

