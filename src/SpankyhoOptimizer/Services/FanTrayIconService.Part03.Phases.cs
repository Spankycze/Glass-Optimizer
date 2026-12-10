using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{

    private void TryPromoteSelfIconPhase()
    {
        try
        {
            using RegistryKey? root = Registry.CurrentUser.OpenSubKey(
                @"Control Panel\NotifyIconSettings", writable: true);
            if (root == null) return;

            string exe = Environment.ProcessPath ?? string.Empty;
            var stale = new List<string>();

            foreach (string subName in root.GetSubKeyNames())
            {
                using RegistryKey? key = root.OpenSubKey(subName, writable: true);
                if (key == null) continue;

                string path = key.GetValue("ExecutablePath")?.ToString() ?? string.Empty;
                string tooltip = key.GetValue("InitialTooltip")?.ToString() ?? string.Empty;
                bool ours = path.Contains("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase) ||
                            tooltip.Contains("Spankyho Fan", StringComparison.OrdinalIgnoreCase);

                if (!ours) continue;

                if (!string.IsNullOrWhiteSpace(exe) &&
                    path.Equals(exe, StringComparison.OrdinalIgnoreCase))
                {
                    key.SetValue("IsPromoted", 1, RegistryValueKind.DWord);
                }
                else if (!string.IsNullOrWhiteSpace(path) &&
                         path.Contains("SpankyhoOptimizer", StringComparison.OrdinalIgnoreCase))
                {
                    stale.Add(subName);
                }
            }

            foreach (string subName in stale)
            {
                try { root.DeleteSubKeyTree(subName, throwOnMissingSubKey: false); }
                catch { }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("lianli", "Tray icon promotion failed", ex);
        }
    }
}

