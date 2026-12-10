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

    private static BadTweaksRegistry ReadBadTweaksRegistryManagedPhase()
    {
        using var boot = Registry.LocalMachine.OpenSubKey(BootOptimizePath);
        using var game = Registry.CurrentUser.OpenSubKey(GameConfigStorePath);
        using var dwm = Registry.LocalMachine.OpenSubKey(DwmPath);
        using var graphics = Registry.LocalMachine.OpenSubKey(GraphicsDriversPath);
        using var thumbnail = Registry.LocalMachine.OpenSubKey(ThumbnailCachePath);
        using var thumbnailWow = Registry.LocalMachine.OpenSubKey(ThumbnailCacheWowPath);
        using var memory = Registry.LocalMachine.OpenSubKey(MemoryManagementPath);
        using var multimedia = Registry.LocalMachine.OpenSubKey(MultimediaProfilePath);
        using var desktop = Registry.CurrentUser.OpenSubKey(DesktopPath);
        using var control = Registry.LocalMachine.OpenSubKey(ControlPath);
        using var reserve = Registry.LocalMachine.OpenSubKey(ReserveManagerPath);
        using var update = Registry.LocalMachine.OpenSubKey(WindowsUpdateSettingsPath);
        using var au = Registry.LocalMachine.OpenSubKey(WindowsUpdateAuPath);
        return new BadTweaksRegistry(
            boot?.GetValue("Enable"),
            game?.GetValue("GameDVR_FSEBehaviorMode"),
            dwm?.GetValue("OverlayTestMode"),
            dwm?.GetValue("EnableOverlay"),
            graphics?.GetValue("TdrDelay"),
            thumbnail?.GetValue("Autorun"),
            thumbnailWow?.GetValue("Autorun"),
            memory?.GetValue("DisablePagingExecutive"),
            multimedia?.GetValue("SystemResponsiveness"),
            desktop?.GetValue("AutoEndTasks"),
            desktop?.GetValue("HungAppTimeout"),
            desktop?.GetValue("WaitToKillAppTimeout"),
            control?.GetValue("WaitToKillServiceTimeout"),
            control?.GetValue("SvcHostSplitThresholdInKB"),
            reserve?.GetValue("ShippedWithReserves"),
            update?.GetValue("PauseUpdatesExpiryTime"),
            au?.GetValue("NoAutoUpdate"));
    }
}

