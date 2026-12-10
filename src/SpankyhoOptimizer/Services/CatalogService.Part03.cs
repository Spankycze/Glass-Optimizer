using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

public static partial class CatalogService
{
    private static List<TweakDefinition> SystemTweaks()
    {
        return SystemTweaksPhase2();
    }

    private static TweakDefinition FeatureOff(string id, string section, string group, string name, string feature, bool recommended, string? warning = null)
    {
        return TweakFactory.Command(id, section, group, name, "Windows Feature: " + feature + ".", async (CancellationToken ct) => await WindowsFeatureStateService.IsDisabledAsync(feature, ct).ConfigureAwait(false), async delegate (bool on, CancellationToken ct)
        {
            try
            {
                await WorkerClientService.RunAsync<WorkerAck>("feature-set", WorkerPayloads.Encode(new FeatureRequest(feature, on)), TimeSpan.FromMinutes(7), ct).ConfigureAwait(false);
            }
            finally
            {
                // A lost, timed-out or badly-acked worker answer does not prove
                // DISM never ran; stop vouching for the cached feature state.
                WindowsFeatureStateService.Invalidate();
            }
        }, recommended, TweakRisk.Advanced, restart: true, "Střední", warning, lazyDetect: true);
    }

    private static List<TweakDefinition> GpuTweaks()
    {
        var list = new List<TweakDefinition>
        {
            TweakFactory.Dword("gpu.hags", "gpu", "Scheduling", "HAGS zapnutý", "Hardware Accelerated GPU Scheduling. Recommended pro tento performance profil.", RegistryHive.LocalMachine, "SYSTEM\\CurrentControlSet\\Control\\GraphicsDrivers", "HwSchMode", 2, 1, false, true, TweakRisk.Safe, true),
            DirectXCompositeTweak("gpu.windowed", "Optimizations for windowed games", "SwapEffectUpgradeEnable", "1", true, "Zapne flip-model optimalizace pro kompatibilní DX10/DX11 hry v borderless/windowed režimu."),
            DirectXCompositeTweak("gpu.vrr", "Variable Refresh Rate optimizations", "VRROptimizeEnable", "1", false, "Globální preference VRR pro podporované scénáře."),
            DirectXCompositeTweak("gpu.autohdr", "Auto HDR", "AutoHDREnable", "1", false, "Auto HDR pro podporované HDR displeje.")
        };
        return list;
    }

    private static TweakDefinition DirectXCompositeTweak(string id, string name, string key, string value, bool recommended, string description)
    {
        return TweakFactory.Command(id, "gpu", "Display / Gaming", name, description,
            ct => DirectXGlobalSettingsService.GetAsync(key, value, ct),
            (on, ct) => DirectXGlobalSettingsService.SetAsync(key, value, on, ct),
            recommended, TweakRisk.Safe, false, "Nízký", null, 22000, "Any", false);
    }

    private static List<TweakDefinition> MemoryTweaks()
    {
        var list = new List<TweakDefinition>();
        list.Add(TweakFactory.Command("mem.compression", "memory", "Paměť", "Memory Compression zapnutá", "Ponechá moderní Windows memory compression aktivní místo zbytečného pagefile tlaku.", async ct => (await WindowsActions.GetMemoryCompressionForUiAsync(ct).ConfigureAwait(false)).Contains("True", StringComparison.OrdinalIgnoreCase), async (on, ct) => await WindowsActions.SetMemoryCompressionAsync(on, ct).ConfigureAwait(false), recommended: true, TweakRisk.Safe));
        return list;
    }

    private static List<TweakDefinition> StorageTweaks()
    {
        return new List<TweakDefinition>
        {
        TweakFactory.Dword("storage.sense", "storage", "Údržba", "Storage Sense zapnutý", "Údržba disku; není součástí Recommended performance profilu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\StorageSense\\Parameters\\StoragePolicy", "01", 1, 0, false, false),
        TweakFactory.Dword("storage.tempcleanup", "storage", "Údržba", "Automatický úklid temp souborů", "Údržba disku; není součástí Recommended performance profilu.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\StorageSense\\Parameters\\StoragePolicy", "04", 1, 0, false, false),
        TweakFactory.Dword("storage.recycle", "storage", "Údržba", "Koš po 30 dnech", "Storage Sense smaže položky v koši starší 30 dnů.", RegistryHive.CurrentUser, "Software\\Microsoft\\Windows\\CurrentVersion\\StorageSense\\Parameters\\StoragePolicy", "08", 1, 0, false, false, TweakRisk.Optional),
        TweakFactory.Command("storage.trim", "storage", "NVMe / SSD", "TRIM zapnutý", "DisableDeleteNotify = 0.", ct => Task.FromResult(NativeSystemProbeService.ReadTrimStateCached()), async delegate(bool on, CancellationToken ct)
        {
            ProcessResult processResult = await ProcessRunner.RunAsync("fsutil.exe", $"behavior set DisableDeleteNotify {((!on) ? 1 : 0)}", TimeSpan.FromSeconds(20L), ct).ConfigureAwait(false);
            if (!processResult.Success)
            {
                throw new InvalidOperationException(processResult.StdErr);
            }
            SystemInsightService.InvalidateStorage(
                preserveStableDriverMetadata: true,
                invalidateTemperatures: false,
                invalidateTrim: true);
        }, recommended: true)
        };
    }

    private static List<TweakDefinition> NetworkTweaks()
    {
        return new List<TweakDefinition>
        {
            NetshGlobal("net.autotune", "Auto-Tuning Normal", "autotuninglevel", "normal", "disabled", true),
            NetshGlobal("net.rssglobal", "RSS zapnuté", "rss", "enabled", "disabled", true)
        }.Concat(GTweakPortCatalog.NetworkTweaks()).Concat(WinhancePortCatalog.NetworkTweaks()).ToList();
    }

    private static TweakDefinition NetshGlobal(string id, string name, string key, string onValue, string offValue, bool recommended)
    {
        return TweakFactory.Command(id, "network", "TCP/IP", name, "Nativní nastavení netsh int tcp.",
            async ct => string.Equals(await TcpGlobalStateService.GetValueForUiAsync(key, ct).ConfigureAwait(false), onValue, StringComparison.OrdinalIgnoreCase),
            async (on, ct) => { try { var r = await ProcessRunner.RunAsync("netsh.exe", $"int tcp set global {key}={(on ? onValue : offValue)}", TimeSpan.FromSeconds(20), ct).ConfigureAwait(false); if (!r.Success) throw new InvalidOperationException(r.StdErr + r.StdOut); } finally { TcpGlobalStateService.Invalidate(); } }, recommended, TweakRisk.Safe, true);
    }

    private static List<TweakDefinition> ServiceTweaks()
    {
        return ServiceTweaksPhase();
    }

    private static TweakDefinition ServiceStartTweak(string service, string label, int target, bool recommended, string reason)
    {
        return TweakFactory.Command("svc." + service, "components", "Služby", label, reason, ct =>
        {
            // DetectAsync already runs on a thread-pool slot (TweakEngine);
            // the inner Task.Run hop added a second scheduler dispatch per service.
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(ServiceSafetyService.ReadStartType(service) == target);
        }, async (on, ct) =>
        {
            // Native SCM mutation stays off the UI thread; TweakEngine runs
            // SetAsync on its own Parallel.ForEachAsync worker, so the extra
            // Task.Run wrapping was pure double-scheduling overhead.
            uint desired = on ? (uint)target : 3u;
            int original = ServiceSafetyService.ReadStartType(service) ?? 3;
            if (desired == 4 && !ServiceSafetyService.CanDisable(service))
                throw new InvalidOperationException(ServiceSafetyService.ExplainBlock(service));
            if (!NativeCore.ChangeServiceStartType(service, desired, out int error))
                throw new InvalidOperationException($"SCM error {error} pro {service}.");
            int actual = ServiceSafetyService.ReadStartType(service) ?? -1;
            if (actual != desired)
            {
                NativeCore.ChangeServiceStartType(service, (uint)original, out _);
                throw new InvalidOperationException($"Read-back služby {service} nepotvrdil Start={desired}; původní hodnota byla obnovena.");
            }
        }, recommended, target == 4 ? TweakRisk.Safe : TweakRisk.Optional, restart: true);
    }

    private static List<TweakDefinition> DriverTweaks()
    {
        return new (string, string, string, TweakRisk)[]
        {
            ("Beep", "System Beep (beep.sys)", "Legacy PC speaker driver.", TweakRisk.Safe),
            ("flpydisk", "Floppy disk driver", "Legacy disketová mechanika.", TweakRisk.Safe),
            ("sfloppy", "SCSI Floppy driver", "Legacy SCSI floppy podpora.", TweakRisk.Safe),
            ("Parport", "Parallel Port driver", "Legacy LPT port.", TweakRisk.Optional),
            ("Parvdm", "Parallel VDM driver", "Legacy parallel VDM.", TweakRisk.Optional),
            ("Serial", "Serial / COM port driver", "Jen pokud COM port nepoužíváš.", TweakRisk.Advanced),
            ("Serenum", "Serial Enumerator driver", "Jen bez sériových zařízení.", TweakRisk.Advanced),
            ("BTHUSB", "Bluetooth USB kernel driver", "Jen pokud Bluetooth nepoužíváš.", TweakRisk.Advanced),
            ("BthEnum", "Bluetooth Enumerator driver", "Jen pokud Bluetooth nepoužíváš.", TweakRisk.Advanced),
            ("cdrom", "CD/DVD-ROM driver", "Může rozbít optickou mechaniku i ISO mount.", TweakRisk.Advanced),
            ("RasAcd", "Remote Access Auto Connection", "Může být potřeba pro VPN.", TweakRisk.Advanced),
            ("iScsiPrt", "Microsoft iSCSI transport", "Nevypínej při použití síťového storage.", TweakRisk.Advanced),
            ("lltdio", "Link-Layer Topology Discovery I/O", "Windows Network Map a discovery.", TweakRisk.Optional),
            ("rspndr", "Link-Layer Topology Responder", "LAN discovery.", TweakRisk.Optional),
            ("NetBT", "NetBIOS over TCP/IP", "Může ovlivnit starší SMB zařízení.", TweakRisk.Advanced),
            ("BthLEEnum", "Bluetooth LE Enumerator", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("BthHFEnum", "Bluetooth Hands-Free Enumerator", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("BthPan", "Bluetooth PAN driver", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("RFCOMM", "Bluetooth RFCOMM driver", "Jen bez Bluetooth.", TweakRisk.Advanced),
            ("HidBth", "Bluetooth HID Bus", "Ovlivní BT myši, klávesnice a gamepady.", TweakRisk.Advanced),
            ("BthA2dp", "Bluetooth A2DP", "Ovlivní Bluetooth audio.", TweakRisk.Advanced),
            ("Modem", "Modem driver", "Legacy modem/dial-up.", TweakRisk.Optional),
            ("NdisWan", "NDIS WAN driver", "Může být potřeba pro VPN/PPP.", TweakRisk.Advanced),
            ("wanarp", "Remote Access IP ARP", "Může být potřeba pro VPN.", TweakRisk.Advanced),
            ("vwififlt", "Virtual Wi-Fi Filter", "Potřebné pro hotspot a Miracast.", TweakRisk.Advanced)
        }.Where(x => WindowsComponentCatalogPolicy.DriverRegistered(x.Item1))
         .Select(((string, string, string, TweakRisk) x) => DriverStartTweak(x.Item1, x.Item2, x.Item3, x.Item1 == "Beep", x.Item4)).ToList();
    }
}
