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
    // Permanent removal of an app-owned startup entry. Scheduled tasks stay
    // toggle-only; registry Run values and Startup-folder shortcuts are the
    // narrow, reversible-by-reinstall scope offered by the UI.
    public static async Task DeleteAsync(StartupEntry item, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (!item.CanToggle)
            throw new InvalidOperationException("Tato startup položka je chráněná.");

        if (await DeleteRegistryStartupItemAsync(item, token)) return;
        if (await DeleteStartupFolderItemAsync(item, token)) return;
        if (await DeleteScheduledTaskItemAsync(item, token)) return;
        throw new InvalidOperationException(
            "Mazání je povoleno jen pro registry, složku Po spuštění a bezpečné plánované úlohy.");
    }
}
