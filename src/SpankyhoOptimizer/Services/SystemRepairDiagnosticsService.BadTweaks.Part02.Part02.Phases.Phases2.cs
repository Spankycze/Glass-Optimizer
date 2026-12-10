using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{

    private static async Task RepairBadTweaksPhaseAAsyncPhase(CancellationToken token)
    {
        await Task.Run(() => NativeNetworkBindingRepairService.EnableDisabled(token), token)
            .ConfigureAwait(false);

        foreach (string arg in new[] { "/deletevalue disabledynamictick", "/deletevalue useplatformclock" })
        {
            var bcd = await ProcessRunner.RunAsync("bcdedit.exe", arg, TimeSpan.FromSeconds(20), token).ConfigureAwait(false);
            // The read-back is a read, and the setting it looks for is one the
            // core names, so it does not need a process of its own. The tool
            // stays behind it for a core that cannot answer, and its failure
            // still aborts: an unread store is not proof that anything was
            // removed.
            string? current = RustNativeCore.TryGetBcdCurrentRows();
            if (current is null)
            {
                var again = await ProcessRunner.RunAsync("bcdedit.exe", "/enum {current}", TimeSpan.FromSeconds(20), token)
                    .ConfigureAwait(false);
                if (!again.Success) throw new InvalidOperationException(again.StdErr + again.StdOut);
                current = again.StdOut;
            }
            string name = arg["/deletevalue ".Length..];
            bool stillPresent = RustNativeCore.TryReadBcdSettingLinePresent(
                current, name, out bool nativePresent)
                    ? nativePresent
                    : System.Text.RegularExpressions.Regex.IsMatch(current,
                        @"(?im)^\s*" + System.Text.RegularExpressions.Regex.Escape(name) + @"\s+",
                        System.Text.RegularExpressions.RegexOptions.CultureInvariant,
                        TimeSpan.FromMilliseconds(500));
            // The delete before this verdict is already committed to the BCD
            // store, so the state cache must not keep vouching for the old one
            // even when this or the next iteration aborts.
            BcdEditStateService.Invalidate();
            if (stillPresent)
                throw new InvalidOperationException("BCD read-back nepotvrdil odstranění " + name + ": " + bcd.StdErr + bcd.StdOut);
        }

        using (var boot = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Dfrg\BootOptimizeFunction", true))
            boot.SetValue("Enable", "Y", RegistryValueKind.String);

        // Fullscreen compatibility override is managed by the user's
        // approved Windows Default Guard group, with rollback journaling.
        using (var dwm = Registry.LocalMachine.CreateSubKey(@"SOFTWARE\Microsoft\Windows\Dwm", true))
        {
            dwm.DeleteValue("OverlayTestMode", false);
            dwm.DeleteValue("EnableOverlay", false);
        }

        // TdrDelay is repaired by Windows Default Guard only when approved,
        // using its precise type check, write-ahead journal and readback.

        foreach (string thumbPath in new[]
        {
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache"
        })
        {
            using var thumb = Registry.LocalMachine.CreateSubKey(thumbPath, true);
            thumb.SetValue("Autorun", 0, RegistryValueKind.DWord);
        }
    }
}

