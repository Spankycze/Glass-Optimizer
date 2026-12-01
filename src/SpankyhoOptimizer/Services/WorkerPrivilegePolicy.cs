using System;
using System.Collections.Generic;
using System.Security.Principal;

namespace SpankyhoOptimizer.Services;

internal static class WorkerPrivilegePolicy
{
    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    internal static readonly HashSet<string> PrivilegedActions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "service-set",
        "service-set-batch",
        "feature-set",
        "debloat-remove",
        // The restore half of a removal has to reach the same machine-wide
        // deployment state the removal changed, so it runs in the same worker.
        "debloat-restore",
        "repair-network",
        "repair-bad-tweaks",
        "default-guard-repair",
        "green-ethernet-disable",
        "interface-mtu-set",
        "sfc",
        "dism-repair",
        "ai-option",
        "tweak-set",
        "tweak-restore",
        "process-run",
        "intel-bluetooth-device-state",
        "windows-update-pause",
        "task-set",
        "task-set-batch",
        "usb-power-disable",
        // SetupDiRemoveDevice needs an elevated token; without this entry the
        // worker would run it in the unelevated controller and only ever fail
        // with access denied.
        "disconnected-usb-hid-remove",
        "startup-set",
        "startup-delete",
        "modernizer-adaptive",
        "modernizer-startup-apply",
        "modernizer-startup-restore",
        "modernizer-maintenance-apply",
        "modernizer-maintenance-restore",
        "modernizer-vendor-apply",
        "modernizer-vendor-restore",
        "modernizer-network-optimize",
        "modernizer-network-restore",
        "modernizer-retrim"
    };

    // The list below the action name decides whether the worker is started with
    // administrator rights at all, so the core answers it where it can; the
    // managed set stays in charge for a name the core declines to read.
    public static bool RequiresElevation(string action) =>
        RustNativeCore.TryReadWorkerActionRequiresElevation(action, out bool elevated)
            ? elevated
            : !string.IsNullOrWhiteSpace(action) && PrivilegedActions.Contains(action);
}
