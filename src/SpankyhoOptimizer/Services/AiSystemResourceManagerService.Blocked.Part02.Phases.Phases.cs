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

    private (int Managed, int Sleeping, int Blocked, int ManagedServices, int ManagedTasks, int ManagedDrivers) WriteHealthCountsAggregatePhase(AiMeasuredOptimizationPolicy.HealthCounts totals)
    {
        int managed, sleeping, blocked, managedServices, managedTasks, managedDrivers;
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
        return (managed, sleeping, blocked, managedServices, managedTasks, managedDrivers);
    }
}

