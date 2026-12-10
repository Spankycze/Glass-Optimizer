using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class NativeSystemProbeService
{
    private static Dictionary<string, (string Provider, string Version)> ReadDiskDrivers()
    {
        lock (ProbeCacheLock)
            if (_diskDriverCache != null && DateTime.UtcNow - _diskDriverCacheAt < TimeSpan.FromMinutes(10))
                return _diskDriverCache;

        if (PersistentHardwareCacheService.TryReadMachineStable<DiskDriverMetadata[]>(
                PersistentDiskDriverKey, PersistentDiskDriverTtl, out var persisted) &&
            persisted is { Length: > 0 })
        {
            var persistedMap = persisted
                .Where(x => !string.IsNullOrWhiteSpace(x.DeviceId))
                .GroupBy(x => x.DeviceId, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(
                    g => g.Key,
                    g => (g.First().Provider ?? string.Empty, g.First().Version ?? string.Empty),
                    StringComparer.OrdinalIgnoreCase);

            if (persistedMap.Count > 0)
            {
                lock (ProbeCacheLock)
                {
                    _diskDriverCache = persistedMap;
                    _diskDriverCacheAt = DateTime.UtcNow;
                }
                LogService.Info("performance", $"STORAGE_DRIVER_PERSISTENT_HIT count={persistedMap.Count}");
                return persistedMap;
            }
        }

        var map = new Dictionary<string, (string Provider, string Version)>(StringComparer.OrdinalIgnoreCase);
        var nativeDrivers = RustNativeCore.TryGetDeviceInventory("DiskDrive")
            ?? RustNativeCore.TryGetDriverInventory();
        if (nativeDrivers is null)
            LogService.Error("storage", "Disk driver metadata unavailable: NativeCore inventory failed closed.");
        else
            foreach (var driver in nativeDrivers)
                if (string.Equals(driver.DeviceClass, "DiskDrive", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(driver.DeviceId))
                    map[driver.DeviceId] = (driver.Provider, driver.Version);

        if (map.Count > 0)
        {
            PersistentHardwareCacheService.WriteMachineStable(
                PersistentDiskDriverKey,
                map.Select(x => new DiskDriverMetadata(x.Key, x.Value.Provider, x.Value.Version)).ToArray());
        }

        lock (ProbeCacheLock)
        {
            _diskDriverCache = map;
            _diskDriverCacheAt = DateTime.UtcNow;
        }
        return map;
    }

    internal static bool ReadTrimStateCached() =>
        ReadTrimState() ?? throw new InvalidOperationException("Stav TRIM není dostupný z NativeCore.");

    private static bool? ReadTrimState()
    {
        if (RustNativeCore.TryReadNtfsTrimState(out bool enabled))
        {
            PersistentHardwareCacheService.WriteMachineStable(PersistentTrimKey, new TrimPersistentState(enabled));
            return enabled;
        }

        // HKLM\...\FileSystem is administrator-readable only, so an unelevated probe keeps the
        // last machine-stable value written by an elevated read instead of inventing a state.
        if (PersistentHardwareCacheService.TryReadMachineStable<TrimPersistentState>(
                PersistentTrimKey, PersistentTrimTtl, out TrimPersistentState? persisted) && persisted is not null)
            return persisted.Enabled;

        return null;
    }

    public static (string Status, string Signer) ReadSignature(string path)
    {
        if (!File.Exists(path)) return ("NotFound", string.Empty);
        try
        {
            bool valid = VerifyAuthenticode(path);
#pragma warning disable SYSLIB0057
            // Release the intermediate native certificate handle as well.
            using var signedFileCertificate = X509Certificate.CreateFromSignedFile(path);
            using var cert = new X509Certificate2(signedFileCertificate);
#pragma warning restore SYSLIB0057
            return (valid ? "Valid" : "Invalid", cert.Subject ?? string.Empty);
        }
        catch { return ("NotSigned", string.Empty); }
    }

    public static WindowsUpdateCenterStatus ReadWindowsUpdateStatus()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        DateTime? pauseUntil = ReadPauseUntil();
        bool paused = pauseUntil.HasValue && pauseUntil.Value > DateTime.Now;
        long pauseMs = sw.ElapsedMilliseconds;

        bool reboot;
        using (var cbs = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending"))
        using (var wu = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired"))
            reboot = cbs != null || wu != null;
        long rebootMs = sw.ElapsedMilliseconds - pauseMs;

        IReadOnlyDictionary<string, string> serviceStates = ReadWindowsUpdateServiceStates();
        string services = string.Join("; ", WindowsUpdateServiceNames
            .Select(name => ServiceState(name, serviceStates)));
        long servicesMs = sw.ElapsedMilliseconds - pauseMs - rebootMs;

        var errors = ReadWindowsUpdateErrors();
        long errorsMs = sw.ElapsedMilliseconds - pauseMs - rebootMs - servicesMs;

        LogService.Info("performance",
            $"WINDOWS_UPDATE_STATUS_PHASE pauseMs={pauseMs} rebootMs={rebootMs} servicesMs={servicesMs} errorsMs={errorsMs} totalMs={sw.ElapsedMilliseconds}");
        return new WindowsUpdateCenterStatus(reboot, paused, pauseUntil, services, errors.Count, errors.LastError);
    }

    private static DateTime? ReadPauseUntil()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings");
            string? raw = key?.GetValue("PauseUpdatesExpiryTime")?.ToString();
            return DateTimeOffset.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
                ? dto.LocalDateTime
                : null;
        }
        catch { return null; }
    }

    private static string ServiceState(string name, IReadOnlyDictionary<string, string> states)
    {
        return name + "=" + states.GetValueOrDefault(name, "Unknown");
    }

    private static IReadOnlyDictionary<string, string> ReadWindowsUpdateServiceStates()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyDictionary<string, ServiceControllerStatus>? snapshot =
            RustNativeCore.TryGetServiceStatuses(WindowsUpdateServiceNames) ??
            RustNativeCore.TryGetServiceStatusSnapshot();
        if (snapshot is null)
            return result;

        foreach (string name in new[] { "wuauserv", "bits", "cryptsvc", "usosvc" })
            if (snapshot.TryGetValue(name, out ServiceControllerStatus state))
                result[name] = state.ToString();
        return result;
    }

    private static (int Count, string LastError) ReadWindowsUpdateErrors()
    {
        var native = RustNativeCore.TryGetWindowsUpdateErrors();
        if (native.HasValue)
            return (native.Value.Count, native.Value.LastError);
        return ReadWindowsUpdateErrorsManaged();
    }

    private static (int Count, string LastError) ReadWindowsUpdateErrorsManaged()
    {
        int count = 0; string last = string.Empty;
        try
        {
            var query = new EventLogQuery("Microsoft-Windows-WindowsUpdateClient/Operational", PathType.LogName,
                "*[System[(Level=2)]]")
            { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            for (int i = 0; i < UpdateErrorProbeLimit; i++)
            {
                using var ev = reader.ReadEvent(); if (ev == null) break;
                count++; if (last.Length == 0) last = ev.FormatDescription() ?? string.Empty;
            }
        }
        catch { return (UpdateErrorCountUnknown, string.Empty); }
        return (count, last);
    }

    public static IReadOnlyList<AvailableDriverUpdate> ReadAvailableDriverUpdates()
    {
        var list = new List<AvailableDriverUpdate>();
        Type? t = Type.GetTypeFromProgID("Microsoft.Update.Session");
        if (t == null) return list;
        dynamic? session = null;
        try
        {
            session = Activator.CreateInstance(t);
            dynamic searcher = session.CreateUpdateSearcher();
            dynamic result = searcher.Search("IsInstalled=0 and Type='Driver'");
            for (int i = 0; i < result.Updates.Count; i++)
            {
                dynamic u = result.Updates.Item(i);
                list.Add(new AvailableDriverUpdate((string)u.Title, SafeDynamic(u, "DriverClass"), SafeDynamic(u, "DriverManufacturer"), SafeDynamic(u, "DriverVerDate")));
            }
        }
        catch (Exception ex) { LogService.Error("Native driver update query failed", ex); }
        finally { if (session != null && System.Runtime.InteropServices.Marshal.IsComObject(session)) System.Runtime.InteropServices.Marshal.FinalReleaseComObject(session); }
        return list;
    }

    private static string SafeDynamic(dynamic value, string member)
    {
        try
        {
            return member switch
            {
                "DriverClass" => Convert.ToString(value.DriverClass) ?? string.Empty,
                "DriverManufacturer" => Convert.ToString(value.DriverManufacturer) ?? string.Empty,
                "DriverVerDate" => Convert.ToString(value.DriverVerDate) ?? string.Empty,
                _ => string.Empty
            };
        }
        catch { return string.Empty; }
    }

    private static bool VerifyAuthenticode(string path)
    {
        // Native first; -1 and -2 mean wintrust gave no verdict, so the managed
        // P/Invoke below still decides and a file is never called unsigned
        // because the native layer was missing.
        int verdict = RustNativeCore.TryProbeFileSigned(path);
        if (verdict == 1) return true;
        if (verdict == 0) return false;

        IntPtr filePtr = IntPtr.Zero;
        try
        {
            var file = new WinTrustFileInfo
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustFileInfo>(),
                pcwszFilePath = path,
                hFile = IntPtr.Zero,
                pgKnownSubject = IntPtr.Zero
            };
            filePtr = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFileInfo>());
            Marshal.StructureToPtr(file, filePtr, false);
            var data = new WinTrustData
            {
                cbStruct = (uint)Marshal.SizeOf<WinTrustData>(),
                dwUIChoice = 2,
                fdwRevocationChecks = 0,
                dwUnionChoice = 1,
                pFile = filePtr,
                dwStateAction = 0,
                dwProvFlags = 0x00000020,
                dwUIContext = 0
            };
            Guid action = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            return WinVerifyTrust(IntPtr.Zero, ref action, ref data) == 0;
        }
        finally
        {
            if (filePtr != IntPtr.Zero) Marshal.FreeHGlobal(filePtr);
        }
    }

    [System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
    [DllImport("wintrust.dll", ExactSpelling = true, SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern uint WinVerifyTrust(IntPtr hwnd, ref Guid pgActionID, ref WinTrustData pWVTData);
}
