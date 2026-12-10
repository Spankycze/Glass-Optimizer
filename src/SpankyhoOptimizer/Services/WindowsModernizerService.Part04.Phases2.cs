using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsModernizerService
{

    private static (string Name, string Command, bool UserScope)[] EnumerateStartupRunEntriesPhase()
    {
        var list = new List<(string Name,string Command,bool UserScope)>();
        foreach (var tuple in new[] {
            (RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Run", true),
            (RegistryHive.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Run", false)
        })
        {
            try
            {
                // One native enumeration hands back name, type and data for the
                // whole key, where the managed reader lists the names and then
                // looks each one up again. The unnamed default value has no
                // managed name to enumerate, so it stays out of the list.
                IReadOnlyList<RustNativeCore.RegistryValueRow>? rows =
                    RustNativeCore.TryReadRegistryKeyValues(tuple.Item1, RegistryView.Registry64, tuple.Item2);
                if (rows is not null)
                {
                    foreach (var row in rows)
                    {
                        if (row.Name.Length == 0) continue;
                        string nativeCmd = row.Value?.ToString() ?? "";
                        if (!string.IsNullOrWhiteSpace(nativeCmd)) list.Add((row.Name, nativeCmd, tuple.Item3));
                    }
                    continue;
                }

                using var b = RegistryKey.OpenBaseKey(tuple.Item1, RegistryView.Registry64);
                using var k = b.OpenSubKey(tuple.Item2);
                if (k == null) continue;
                foreach (string name in k.GetValueNames())
                {
                    string cmd = k.GetValue(name, "", RegistryValueOptions.DoNotExpandEnvironmentNames)?.ToString() ?? "";
                    if (!string.IsNullOrWhiteSpace(cmd)) list.Add((name, cmd, tuple.Item3));
                }
            }
            catch { }
        }
        return list.ToArray();
    }
}

