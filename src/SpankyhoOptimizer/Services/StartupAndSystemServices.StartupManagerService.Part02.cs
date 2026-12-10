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
    internal static string RunDeltaSmoke()
    {
        StartupEntry A(string id, string command, bool enabled) =>
            new(id, id, command, RegistryHive.CurrentUser, @"Software\Smoke", enabled,
                "Smoke", null);

        StartupEntry[] previous =
        [
            A("A", "a.exe", true),
            A("B", "b.exe", true),
            A("C", "c.exe", false)
        ];
        StartupEntry[] current =
        [
            A("A", "a2.exe", true),
            A("C", "c.exe", false),
            A("D", "d.exe", true)
        ];

        var delta = ComputeDeltaFrom(previous, current);
        if (delta.Added != 1 || delta.Removed != 1 || delta.Changed != 1)
            throw new InvalidOperationException(
                $"Startup delta smoke selhal: +{delta.Added} -{delta.Removed} ~{delta.Changed}");
        var duplicates = ComputeDeltaFrom([previous[0], previous[0], previous[1]],
            [previous[1], previous[1], previous[0] with { Enabled = false }]);
        if (duplicates.Added != 0 || duplicates.Removed != 0 || duplicates.Changed != 1)
            throw new InvalidOperationException("Duplicate legacy Startup IDs corrupted delta comparison.");
        var oldPath = A("path-case", "tool.exe", true) with { FilePath = @"C:\Apps\Tool.exe" };
        if (ComputeDeltaFrom([oldPath], [oldPath with { FilePath = @"c:\apps\TOOL.EXE" }]).HasChanges)
            throw new InvalidOperationException("Startup path case-only change falsely invalidated delta.");

        // Unchanged inventories must not rewrite the atomic JSON baseline at
        // every refresh. Publisher/metadata-only changes still persist, and
        // the 12h refresh prevents a long-lived process from aging its file out.
        DateTime sampleUtc = new(2026, 10, 17, 18, 0, 0, DateTimeKind.Utc);
        if (ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(null, previous, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous, current, sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous,
                [previous[0] with { Publisher = "New Publisher" }, previous[1], previous[2]],
                sampleUtc, sampleUtc.AddMinutes(2)) ||
            !ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddHours(12)) ||
            !ShouldPersistDeltaBaseline(previous, previous, sampleUtc, sampleUtc.AddMinutes(-1)))
            throw new InvalidOperationException("Startup delta baseline write coalescing regressed.");

        // Read-only policy fixture: do not invalidate actual persisted cache or
        // touch startup registry; preserve original static state under lock.
        lock (CacheLock)
        {
            var previousDisplay = _displayCache;
            bool previousPending = _displayCacheNeedsRefresh;
            bool previousNeedsRefresh = _cacheNeedsBackgroundRefresh;
            try
            {
                _displayCache = previous;
                _displayCacheNeedsRefresh = false;
                _cacheNeedsBackgroundRefresh = false;
                MarkDisplayCacheForRefreshLocked();
                if (!_displayCacheNeedsRefresh || !_cacheNeedsBackgroundRefresh)
                    throw new InvalidOperationException("Manual refresh did not schedule rehydration.");
                _displayCache = null;
                MarkDisplayCacheForRefreshLocked();
                if (_displayCacheNeedsRefresh || _cacheNeedsBackgroundRefresh)
                    throw new InvalidOperationException("Refresh scheduled without cached display.");
            }
            finally
            {
                _displayCache = previousDisplay;
                _displayCacheNeedsRefresh = previousPending;
                _cacheNeedsBackgroundRefresh = previousNeedsRefresh;
            }
        }

        return "STARTUP_DELTA_SMOKE_OK added=1 removed=1 changed=1 " +
            "duplicates=true pathCase=true manualRefreshFlag=true persistentWrites=0";
    }

    // The AI presence/restore path has no reason to open every EXE to read
    // version metadata: executable identity comes from the registry command.
    internal static bool NeedsPublisherMetadata(bool aiInventory) => !aiInventory;

    // Registry enumeration is not a transaction. GetValueNames may include
    // a name deleted by another process before its GetValue is performed.
    // Only an actual non-null read is evidence that the slot still exists;
    // a legitimate present empty REG_SZ is preserved as a row so inventory
    // can still show it (restore policy separately rejects blank commands).
    internal static bool TryReadPresentRegistryCommand(object? rawValue, out string command)
    {
        command = rawValue?.ToString() ?? string.Empty;
        return rawValue is not null;
    }

    // An unnamed/default Run registry value is not a Windows autorun entry.
    // Other non-string or blank values remain visible for diagnosis but must
    // never offer a toggle: registry moves require real nonempty commands.
    // No registry access here; safe for synthetic inventory and policy tests.
    internal static bool TryClassifyRegistryStartupSlot(
        string? name, object? rawValue, out string command, out bool canToggle)
    {
        canToggle = false;
        if (!TryReadPresentRegistryCommand(rawValue, out command) ||
            string.IsNullOrWhiteSpace(name))
            return false;
        canToggle = rawValue is string && !string.IsNullOrWhiteSpace(command);
        return true;
    }

    private static void ReadKey(List<StartupEntry> result, RegistryHive hive,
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


    // Do not call CreateSubKey merely to discover that a destination
    // already exists and contains a colliding Run value. First open any
    // existing key, create only if absent, and validate its names. Keep
    // the opened handle owned by the caller on success; on rejection,
    // dispose it without touching its values or deleting the source.
    // The injected operations make ordering verifiable without live registry.
    internal static T OpenVacantRegistryMoveTarget<T>(
        Func<T?> openExisting, Func<T> createIfMissing,
        Func<T, IEnumerable<string>> getValueNames, string entryName)
        where T : class, IDisposable
    {
        ArgumentNullException.ThrowIfNull(openExisting);
        ArgumentNullException.ThrowIfNull(createIfMissing);
        ArgumentNullException.ThrowIfNull(getValueNames);
        if (string.IsNullOrWhiteSpace(entryName))
            throw new ArgumentException(
                "Registry startup value name must be nonempty.", nameof(entryName));

        T target = openExisting() ?? createIfMissing();
        if (target is null)
            throw new InvalidOperationException(
                "Startup registry target could not be opened or created.");
        try
        {
            RequireVacantRegistryTarget(getValueNames(target), entryName);
            return target;
        }
        catch
        {
            // A failed destination admission must not leak the opened key.
            // A broken Dispose must not mask the original collision.
            try { target.Dispose(); }
            catch { }
            throw;
        }
    }
}
