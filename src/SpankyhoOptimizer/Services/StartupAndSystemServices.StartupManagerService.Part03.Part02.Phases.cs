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

    private static async Task SetStartupTaskEnabledAsync(StartupEntry item, bool enabled, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string path = item.SourceId ?? throw new InvalidOperationException("Task path chybí.");
        try
        {
            await new TaskSchedulerService().SetEnabledAsync(path, enabled, token).ConfigureAwait(false);
        }
        finally
        {
            // Readback/cancellation failures may follow a successful COM
            // mutation. Do not retain a stale Startup page snapshot.
            InvalidateCache();
        }
        LogService.Info($"Startup task changed and verified: {path}, enabled={enabled}");
    }

    private static async Task SetStartupFolderEnabledAsync(StartupEntry item, bool enabled, CancellationToken token)
    {
        Task fileMove = Task.Run(() =>
        {
            token.ThrowIfCancellationRequested();
            string source = item.SourceId ?? throw new InvalidOperationException("Startup file path chybí.");
            if (!EvaluateExpectedStartupFolderSource(source, item.RunPath, item.Enabled))
                throw new InvalidOperationException(
                    "Startup soubor neleží v očekávané složce Po spuštění, přesun zablokován.");
            string disabledDir = Path.Combine(item.RunPath, "SpankyhoDisabled");
            string target = enabled
                ? Path.Combine(item.RunPath, Path.GetFileName(source))
                : Path.Combine(disabledDir, Path.GetFileName(source));
            if (!File.Exists(source)) throw new InvalidOperationException("Startup soubor už neexistuje.");
            if (File.Exists(target)) throw new IOException("Cílový startup soubor už existuje.");
            token.ThrowIfCancellationRequested();
            // Re-enabling never needs to create the disabled folder.
            // Only a pending disable creates its destination directory.
            if (!enabled)
            {
                Directory.CreateDirectory(disabledDir);
                token.ThrowIfCancellationRequested();
                if (File.Exists(target)) throw new IOException("Cílový startup soubor už existuje.");
            }
            File.Move(source, target);
            if (!File.Exists(target) || File.Exists(source))
            {
                try { if (File.Exists(target) && !File.Exists(source)) File.Move(target, source); } catch { }
                throw new InvalidOperationException("Read-back nepotvrdil přesun startup souboru.");
            }
        }, token);
        try { await fileMove.ConfigureAwait(false); }
        finally { InvalidateCache(); }
        LogService.Info($"Startup folder item changed and verified: {item.Name}, enabled={enabled}");
    }

    private static async Task SetRegistryStartupEnabledAsync(StartupEntry item, bool enabled, CancellationToken token)
    {
        Task registryMove = Task.Run(() => SetRegistryStartupMovePhase(item, enabled, token), token);
    try { await registryMove.ConfigureAwait(false); }
    finally { InvalidateCache(); }
    LogService.Info($"Startup registry state changed and verified: {item.Name}, enabled={enabled}, view={item.View}");
    }
}

