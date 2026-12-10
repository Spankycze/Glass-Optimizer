using System;
using System.Collections.Generic;
using System.Diagnostics;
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

    public static async Task ApplyUiBaselineAsyncPhase(CancellationToken token, (string id, Microsoft.Win32.RegistryHive hive, string path, string name, int value)[] regs)
    {
        foreach(var x in regs){ BackupReg(x.id,x.hive,x.path,x.name); SetDword(x.hive,x.path,x.name,x.value); }
        BackupReg("ui.accentInactive",RegistryHive.CurrentUser,@"Software\Microsoft\Windows\DWM","AccentColorInactive");
        DeleteValue(RegistryHive.CurrentUser,@"Software\Microsoft\Windows\DWM","AccentColorInactive");
        // Explorer restart can fail or be canceled after the writes landed; the
        // scan cache must not keep the pre-apply snapshot in that case.
        try
        {
            await RestartExplorerAsync(token);
        }
        finally
        {
            InvalidateAdaptiveScanCache();
        }
        if (!UiBaselineMatches())
            throw new InvalidOperationException("Windows UI baseline read-back nepotvrdil cílové nastavení.");
    }
}
