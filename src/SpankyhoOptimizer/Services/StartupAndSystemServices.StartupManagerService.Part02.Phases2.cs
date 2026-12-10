using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    private static void ReadKeyPhase(List<StartupEntry> result, RegistryHive hive,
        RegistryView view, string path, bool enabled, bool includePublisher = true)
    {
        void Add(string name, object? rawValue)
        {
            // A removed value MUST NOT become a phantom enabled Run slot.
            // Null default distinguishes disappearance from a present empty
            // string. This matters for the AI-owned startup recovery journal.
            if (!TryClassifyRegistryStartupSlot(
                    name, rawValue, out string value, out bool canToggle))
                return;
            var executable = canToggle ? ExecutableOf(value) : null;
            result.Add(new StartupEntry($"{hive}|{view}|{path}|{name}", name, value, hive, path.Replace(DisabledSuffix, ""), enabled,
                includePublisher ? PublisherOfExecutable(executable) : "Neznámý vydavatel",
                executable, "Registry", null, canToggle, view));
        }

        // The native enumeration answers name, type and data in one registry
        // call per value, where the managed read opens the key, lists names and
        // then looks every name up a second time. It is only used when each
        // value decoded into the shape the managed reader would have produced,
        // so an odd entry still runs through the reader that can represent it.
        IReadOnlyList<RustNativeCore.RegistryValueRow>? rows =
            RustNativeCore.TryReadRegistryKeyValues(hive, view, path);
        if (rows is not null)
        {
            foreach (var row in rows) Add(row.Name, row.Value);
            return;
        }

        using var root = RegistryKey.OpenBaseKey(hive, view);
        using var key = root.OpenSubKey(path);
        if (key == null) return;
        foreach (var name in key.GetValueNames())
            Add(name, key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames));
    }
}

