using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{

    private static async Task RollbackPerformanceCoreAsync(ApplyCoreState state, CancellationToken ct)
    {
            // Once persistence has been committed, rolling back the
            // active scheme or removing its target would make the
            // configured guard inconsistent with the profile.
            if (state.GuardCommitted)
            {
                LogService.Error("power",
                    "Performance guard committed; rollback skipped after later failure.");
                return;
            }
            if (!state.CreatedNew && !string.IsNullOrWhiteSpace(state.NewGuid) && state.RollbackValues.Count > 0)
            {
                try
                {
                    await RestorePerformancePowerValuesAsync(state.NewGuid, state.RollbackValues)
                        .ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LogService.Error("power", "Rollback power values threw", ex);
                }
            }
            if (!string.IsNullOrWhiteSpace(state.OriginalGuid))
            {
                try
                {
                    bool restored = Guid.TryParse(state.OriginalGuid, out Guid previous)
                        ? RustNativeCore.TrySetActivePowerScheme(previous)
                        : false;
                    if (!restored)
                    {
                        var rollback = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/setactive {state.OriginalGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                        if (!rollback.Success) LogService.Error("power", "Rollback active scheme failed: " + rollback.StdErr + rollback.StdOut);
                    }
                    if (!Guid.TryParse(state.OriginalGuid, out Guid expected))
                        LogService.Error("power", "Rollback active scheme má neplatné GUID.");
                    else if (!RustNativeCore.TryGetActivePowerScheme(out Guid actual))
                        LogService.Error("power", "Rollback active scheme read-back není dostupný.");
                    else if (actual != expected)
                        LogService.Error("power",
                            $"Rollback active scheme neprošel read-back expected={expected:D} actual={actual:D}.");
                }
                catch (Exception ex) { LogService.Error("power", "Rollback active scheme threw", ex); }
            }
            if (state.CreatedNew && !string.IsNullOrWhiteSpace(state.NewGuid))
            {
                try
                {
                    bool removed = Guid.TryParse(state.NewGuid, out Guid created)
                        && RustNativeCore.TryDeletePowerScheme(created, out int deleteCode) && deleteCode == 0;
                    if (!removed)
                    {
                        var cleanup = await PrivilegedProcessRunner.RunAsync("powercfg.exe", $"/delete {state.NewGuid}", TimeSpan.FromSeconds(10), CancellationToken.None).ConfigureAwait(false);
                        if (!cleanup.Success) LogService.Error("power", "Rollback cleanup failed: " + cleanup.StdErr + cleanup.StdOut);
                    }
                }
                catch (Exception ex) { LogService.Error("power", "Rollback cleanup threw", ex); }
            }
    }
}

