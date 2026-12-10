using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpankyhoOptimizer.Models;

namespace SpankyhoOptimizer.Services;

internal static partial class GTweakTaskCatalog
{

    public static IEnumerable<TweakDefinition> TaskTweaksPhase()
    {
        yield return Group("gt.task.winsat", "WinSAT maintenance", "Telemetry / diagnostika",
            x => Eq(x, @"\Microsoft\Windows\Maintenance\WinSAT"), TweakRisk.Optional,
            "Vypne automatický WinSAT maintenance task; ruční WinSAT zůstává dostupný.");

        yield return Group("gt.task.office", "Office telemetry tasks", "Office",
            x => OfficeTelemetryPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Optional,
            "Vypne pouze známé Office telemetry/monitor tasky z Advancedu, ne aktualizace Office.");

        yield return Group("gt.task.nvidia", "NVIDIA telemetry tasks", "Vendor telemetry",
            x => NvidiaPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Optional,
            "Platí jen pro nainstalované NVIDIA telemetry scheduled tasks.");
        yield return Group("gt.task.intel", "Intel telemetry task", "Vendor telemetry",
            x => Eq(x, @"\Intel\Intel Telemetry 2 (x86)"), TweakRisk.Optional,
            "Platí jen pokud Intel telemetry task existuje.");

        yield return Group("gt.task.speech", "Speech background tasks", "Speech",
            x => x.Path.StartsWith(@"\Microsoft\Windows\Speech\", StringComparison.OrdinalIgnoreCase),
            TweakRisk.Optional, "Může omezit background úlohy Windows Speech.");

        yield return Group("gt.task.xbox", "Xbox scheduled tasks", "Xbox",
            x => XboxPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Advanced,
            "Může ovlivnit Xbox/Game Pass cloud save, služby a údržbu.");

        yield return Group("gt.task.print", "Printing maintenance tasks", "Tisk",
            x => PrintPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Advanced,
            "Používej jen pokud netiskneš; může omezit údržbu tiskových úloh.");

        yield return Group("gt.task.bluetooth", "Bluetooth uninstall task", "Bluetooth",
            x => Eq(x, @"\Microsoft\Windows\Bluetooth\UninstallDeviceTask"), TweakRisk.Advanced,
            "Používej jen bez Bluetooth zařízení.");
        yield return Group("gt.task.onedrive", "OneDrive scheduled tasks", "OneDrive",
            x => x.Path.StartsWith(@"\Microsoft\Windows\OneDrive\", StringComparison.OrdinalIgnoreCase) ||
                 x.Name.StartsWith("OneDrive Reporting", StringComparison.OrdinalIgnoreCase) ||
                 x.Name.StartsWith("OneDrive Standalone Update", StringComparison.OrdinalIgnoreCase) ||
                 x.Name.StartsWith("OneDrive Startup", StringComparison.OrdinalIgnoreCase),
            TweakRisk.Advanced, "Může vypnout OneDrive startup/reporting/update tasky; nepoužívej při aktivním OneDrive syncu.");

        yield return Group("gt.task.retail", "Retail Demo tasks", "Retail Demo",
            x => x.Path.StartsWith(@"\Microsoft\Windows\RetailDemo\", StringComparison.OrdinalIgnoreCase) ||
                 x.Path.StartsWith(@"\Microsoft\Windows\Retail Demo\", StringComparison.OrdinalIgnoreCase),
            TweakRisk.Optional, "Vypne pouze Retail Demo scheduled tasks, pokud jsou přítomné.");

        yield return Group("gt.task.memorydiag", "Memory Diagnostic tasks", "Diagnostika",
            x => MemoryDiagnosticPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Advanced,
            "Vypne automatické Memory Diagnostic tasky; ruční mdsched.exe zůstává dostupný.");
        yield return Group("gt.task.insider", "Windows Insider / Flighting tasks", "Windows Insider",
            x => x.Path.StartsWith(@"\Microsoft\Windows\Flighting\FeatureConfig\", StringComparison.OrdinalIgnoreCase) ||
                 x.Path.StartsWith(@"\Microsoft\Windows\Flighting\OneSettings\", StringComparison.OrdinalIgnoreCase),
            TweakRisk.Advanced, "Používej jen mimo Insider program; může rozbít flighting konfiguraci.");

        yield return Group("gt.task.defender", "Defender scheduled tasks", "Defender",
            x => DefenderPaths.Contains(x.Path, StringComparer.OrdinalIgnoreCase), TweakRisk.Advanced,
            "Může omezit plánované skeny, cleanup a verification Microsoft Defenderu.");

        yield return Group("gt.task.restore", "System Restore SR task", "Recovery",
            x => Eq(x, @"\Microsoft\Windows\SystemRestore\SR"), TweakRisk.Advanced,
            "Může omezit automatickou tvorbu bodů obnovení.");
    }
}

