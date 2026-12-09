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

[method: System.Text.Json.Serialization.JsonConstructor]
public sealed record RepairDiagnostic(string Area, string State, bool Healthy, string Detail, string? Expected = null, string? Actual = null)
{
    public RepairDiagnostic(string area, string state, bool healthy, string detail)
        : this(area, state, healthy, detail, null, null) { }

    public void Deconstruct(out string area, out string state, out bool healthy, out string detail)
    {
        area = Area;
        state = State;
        healthy = Healthy;
        detail = Detail;
    }
}

public static partial class SystemRepairDiagnosticsService
{
    [GeneratedRegex(@"^\s*disabledynamictick\s+Yes\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BcdDisableDynamicTickRegex();

    [GeneratedRegex(@"^\s*useplatformclock\s+(?:Yes|True|No|False)\s*$", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex BcdUsePlatformClockRegex();

    [GeneratedRegex(@"(?:teredo|isatap|6to4|privacy|temporary|randomize).*?(?:disabled|zakáz|vypnut)", RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 500)]
    private static partial Regex Ipv6TransitionDisabledRegex();

    private static readonly object CacheLock = new();

    private static IReadOnlyList<RepairDiagnostic>? _scanCache;

    private static DateTime _scanCacheAt;

    private static Task<IReadOnlyList<RepairDiagnostic>>? _scanInFlight;

    private static int _scanGeneration;

    private const string BootOptimizePath = @"SOFTWARE\Microsoft\Dfrg\BootOptimizeFunction";

    private const string GameConfigStorePath = @"System\GameConfigStore";

    private const string DwmPath = @"SOFTWARE\Microsoft\Windows\Dwm";

    private const string GraphicsDriversPath = @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers";

    private const string ThumbnailCachePath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache";

    private const string ThumbnailCacheWowPath = @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Explorer\VolumeCaches\Thumbnail Cache";

    private const string MemoryManagementPath = @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management";

    private const string MultimediaProfilePath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";

    private const string DesktopPath = @"Control Panel\Desktop";

    private const string ControlPath = @"SYSTEM\CurrentControlSet\Control";

    private const string ReserveManagerPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ReserveManager";

    private const string WindowsUpdateSettingsPath = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

    private const string WindowsUpdateAuPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";

    private sealed record BadTweaksRegistry(
        object? BootOptimizeEnable,
        object? GameDvrFseBehaviorMode,
        object? OverlayTestMode,
        object? EnableOverlay,
        object? TdrDelay,
        object? ThumbnailAutorun,
        object? ThumbnailWowAutorun,
        object? DisablePagingExecutive,
        object? SystemResponsiveness,
        object? AutoEndTasks,
        object? HungAppTimeout,
        object? WaitToKillAppTimeout,
        object? WaitToKillServiceTimeout,
        object? SvcHostSplitThresholdInKB,
        object? ShippedWithReserves,
        object? PauseUpdatesExpiryTime,
        object? NoAutoUpdate);
}
