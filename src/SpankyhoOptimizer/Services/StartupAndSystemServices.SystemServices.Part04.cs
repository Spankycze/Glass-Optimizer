using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class GhostUsbService

{


    public static void InvalidateCache()

    {

        lock (CacheLock) { _cache = null; _cacheAt = default; }

        PersistentHardwareCacheService.Remove(PersistentCacheKey);

    }

    internal static async Task RunPersistentCacheSmokeAsync(CancellationToken token)

    {

        InvalidateCache();


        var freshSw = Stopwatch.StartNew();

        var fresh = await GetAsync().WaitAsync(token).ConfigureAwait(false);

        freshSw.Stop();


        lock (CacheLock)

        {

            _cache = null;

            _cacheAt = default;

            _flight = null;

        }


        var persistentSw = Stopwatch.StartNew();

        var persisted = await GetAsync().WaitAsync(token).ConfigureAwait(false);

        persistentSw.Stop();


        if (!fresh.SequenceEqual(persisted, StringComparer.OrdinalIgnoreCase))

            throw new InvalidOperationException("Ghost USB persistent cache mismatch.");

        if (persistentSw.ElapsedMilliseconds > 150)

            throw new InvalidOperationException($"Ghost USB persistent cache is too slow: {persistentSw.ElapsedMilliseconds} ms.");


        LogService.Info($"GHOST_USB_CACHE_SMOKE_OK freshMs={freshSw.ElapsedMilliseconds} persistentMs={persistentSw.ElapsedMilliseconds} count={persisted.Count}");

    }

    [GeneratedRegex(@"Instance ID:\s*(.+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]

    private static partial Regex PnpUtilInstanceIdRegex();

    private static async Task<bool> IsCurrentlyDisconnectedAsync(string instanceId)

    {

        // The removal guard must not depend on pnputil text at all when the

        // native set is readable; unfiltered matches the /disconnected query.

        IReadOnlyList<string>? native = RustNativeCore.TryGetDisconnectedDevices(null);

        if (native != null)

            return native.Any(id => string.Equals(id, instanceId, StringComparison.OrdinalIgnoreCase));

        var result = await ProcessRunner.RunAsync("pnputil.exe", "/enum-devices /disconnected", TimeSpan.FromSeconds(30));

        if (!result.Success) throw new InvalidOperationException("Fresh disconnected-device read-back selhal: " + (result.StdErr + result.StdOut).Trim());

        return PnpUtilInstanceIdRegex().Matches(result.StdOut)

            .Select(m => m.Groups[1].Value.Trim())

            .Any(id => string.Equals(id, instanceId, StringComparison.OrdinalIgnoreCase));

    }

    public static async Task RemoveAsync(string instanceId)

    {

        // The bus an id names decides what `pnputil /remove-device` may be

        // handed, so the core answers it; an id it cannot read whole is

        // measured by the managed pattern, which is the rule that stood here.

        bool namesRemovableBus = RustNativeCore.TryReadDeviceInstanceIdIsBusEnumeration(

                instanceId, out bool nativeBus)

            ? nativeBus

            : RemovableBusPrefixRegex().IsMatch(instanceId);

        if (!namesRemovableBus) throw new ArgumentException("Neplatné USB ID.");

        if (!await IsCurrentlyDisconnectedAsync(instanceId).ConfigureAwait(false))

            throw new InvalidOperationException("Zařízení už není odpojené; odebrání bylo bezpečně zrušeno.");


        var result = await PrivilegedProcessRunner.RunAsync("pnputil.exe", $"/remove-device \"{instanceId}\"", TimeSpan.FromSeconds(30));

        if (!result.Success) throw new InvalidOperationException(result.StdErr + result.StdOut);

        if (await IsCurrentlyDisconnectedAsync(instanceId).ConfigureAwait(false))

            throw new InvalidOperationException("Read-back stále vidí zařízení mezi odpojenými položkami.");

        InvalidateCache();

        LogService.Info("Removed verified disconnected USB device: " + instanceId);

    }
}
