using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static class UsbPowerMutationService
{
    public static async Task<int> DisableDevicePowerSavingAsync(CancellationToken token)
    {
        if (!WorkerExecutionContext.IsWorker && !WorkerPrivilegePolicy.IsAdministrator())
        {
            return await WorkerClientService.RunAsync<int>(
                "usb-power-disable",
                timeout: TimeSpan.FromMinutes(2),
                token: token).ConfigureAwait(false);
        }

        return await Task.Run(() => DisableDevicePowerSavingLocal(token), token).ConfigureAwait(false);
    }

    private static int DisableDevicePowerSavingLocal(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (RustNativeCore.TryDisableUsbDevicePowerSaving(
            out int status,
            out int nativeChanged,
            out int nativeFailed,
            out int nativeError))
        {
            if (status == RustNativeCore.UsbPowerDisableAccessDenied)
                throw new UnauthorizedAccessException("Access to USB power registry key was denied.");

            if (status == RustNativeCore.UsbPowerDisableOk)
            {
                if (nativeFailed > 0)
                {
                    LogService.Error(
                        "usb",
                        $"USB power registry update had {nativeFailed} per-device error(s) (last Win32 error {nativeError}).");
                }
                token.ThrowIfCancellationRequested();
                return nativeChanged;
            }
        }

        int changed = 0;
        foreach (string rootPath in new[]
                 {
                     @"SYSTEM\CurrentControlSet\Enum\USB",
                     @"SYSTEM\CurrentControlSet\Enum\USBSTOR",
                     @"SYSTEM\CurrentControlSet\Enum\HID"
                 })
        {
            token.ThrowIfCancellationRequested();
            using var rootKey = Registry.LocalMachine.OpenSubKey(rootPath);
            if (rootKey == null) continue;

            foreach (var a in rootKey.GetSubKeyNames())
            {
                token.ThrowIfCancellationRequested();
                using var aKey = rootKey.OpenSubKey(a);
                if (aKey == null) continue;

                foreach (var b in aKey.GetSubKeyNames())
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        // One path segment resolved from the already-open parent instead
                        // of re-walking HKLM per device instance; the write access check
                        // is still made against the Device Parameters key itself.
                        using var dp = aKey.OpenSubKey(
                            $@"{b}\Device Parameters",
                            writable: true);
                        if (dp == null) continue;

                        dp.SetValue("EnhancedPowerManagementEnabled", 0, RegistryValueKind.DWord);
                        dp.SetValue("SelectiveSuspendEnabled", 0, RegistryValueKind.DWord);
                        dp.SetValue("DeviceSelectiveSuspended", 0, RegistryValueKind.DWord);
                        changed++;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw;
                    }
                    catch (System.Security.SecurityException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        LogService.Error("usb", $@"USB power registry update failed: {rootPath}\{a}\{b}", ex);
                    }
                }
            }
        }

        return changed;
    }
}
