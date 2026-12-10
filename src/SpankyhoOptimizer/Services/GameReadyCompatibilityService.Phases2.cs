using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

internal static partial class GameReadyCompatibilityService
{

    internal static string RunPolicySmokePhase()
    {
        var report = new Report([
            new Finding("Microsoft Visual C++", "Prověřit při chybě hry", "x86 chybí", true),
            new Finding("Starší DirectX knihovny", "Volitelné / neúplné", "2/4", false),
            new Finding("Stránkovací soubor", "Nezjištěno", "Unknown", false),
            new Finding("MPO / Windows grafika", "Windows Default", "No registry override", false)
        ]);
        string text = Format(report);
        if (report.Findings.Count != 4 || report.Findings.Count(x => x.NeedsAttention) != 1 ||
            !text.Contains("bez měření FPS", StringComparison.Ordinal) ||
            !text.Contains("nejsou automaticky chyba", StringComparison.Ordinal) ||
            !text.Contains("Windows Default", StringComparison.Ordinal))
            throw new InvalidOperationException("GameReadyX runtime-check classification regressed.");
        var repairs = ManualRepairOptions(report);
        var healthy = new Report([
            new Finding("Microsoft Visual C++", "Nalezeno", "x86 a x64 nainstalované", false),
            new Finding("Starší DirectX knihovny", "Nalezeno", "4/4", false),
            new Finding("Stránkovací soubor", "Aktivní", "Automaticky spravován", false),
            new Finding("MPO / Windows grafika", "Windows Default", "Bez přepsání", false)
        ]);
        var unknown = new Report([
            new Finding("Microsoft Visual C++", "Nezjištěno", "Registr nelze přečíst", false),
            new Finding("Starší DirectX knihovny", "Nezjištěno", "Bez přístupu", false)
        ]);
        if (repairs.Count != 2 ||
            repairs[0].Url != MicrosoftVcGuide || repairs[1].Url != MicrosoftDirectXGuide ||
            !IsApprovedManualRepairUrl(repairs[0].Url) ||
            !IsApprovedManualRepairUrl(repairs[1].Url) ||
            IsApprovedManualRepairUrl("file:///C:/setup.exe") ||
            IsApprovedManualRepairUrl("https://example.invalid/download.exe") ||
            ManualRepairOptions(healthy).Count != 0 ||
            ManualRepairOptions(unknown).Count != 0)
            throw new InvalidOperationException("GameReadyX official manual repair routing regressed.");
        return "GAME_READY_COMPAT_POLICY_SMOKE_OK runtime=vc,legacydx,pagefile,mpo noAutoInstall=true noFpsOrGameLauncher=true noSystemWrites=true";
    }
}

