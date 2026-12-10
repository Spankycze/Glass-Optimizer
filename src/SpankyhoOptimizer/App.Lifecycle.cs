using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App : Application
{
    private async Task RequestPrimaryInstanceExitAsync()
    {
        if (TryAcquireSingleInstance())
        {
            ReleaseSingleInstance();
            return;
        }

        ReleaseSingleInstance();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SingleInstanceHandoffPath)!);
            await WriteSingleInstanceHandoffAsync(
                $"action=exit{Environment.NewLine}pid={Environment.ProcessId}{Environment.NewLine}version={AppVersion}{Environment.NewLine}utc={DateTime.UtcNow:O}{Environment.NewLine}");
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Single-instance exit request write failed", ex);
            return;
        }

        for (int i = 0; i < 40; i++)
        {
            await Task.Delay(100).ConfigureAwait(false);
            if (TryAcquireSingleInstance())
            {
                ReleaseSingleInstance();
                return;
            }
            ReleaseSingleInstance();
        }
    }

    private async Task WatchSingleInstanceHandoffAsync(Window window, System.Threading.CancellationToken token)
    {
        string directory = Path.GetDirectoryName(SingleInstanceHandoffPath)!;
        Directory.CreateDirectory(directory);

        try
        {
            using var signal = new System.Threading.SemaphoreSlim(0, 1);
            using var watcher = new FileSystemWatcher(directory, Path.GetFileName(SingleInstanceHandoffPath))
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.CreationTime
            };

            void Signal()
            {
                try
                {
                    if (signal.CurrentCount == 0)
                        signal.Release();
                }
                catch (System.Threading.SemaphoreFullException) { }
            }

            FileSystemEventHandler onSignal = (_, _) => Signal();
            RenamedEventHandler onRename = (_, _) => Signal();
            watcher.Created += onSignal;
            watcher.Changed += onSignal;
            watcher.Renamed += onRename;
            watcher.EnableRaisingEvents = true;

            while (!token.IsCancellationRequested)
            {
                if (!File.Exists(SingleInstanceHandoffPath))
                {
                    await signal.WaitAsync(token).ConfigureAwait(false);
                    continue;
                }

                string request;
                try
                {
                    request = await File.ReadAllTextAsync(SingleInstanceHandoffPath, token).ConfigureAwait(false);
                }
                catch (IOException)
                {
                    await Task.Delay(20, token).ConfigureAwait(false);
                    continue;
                }

                TryDeleteSingleInstanceHandoffRequest();
                bool exitRequested = request.Contains("action=exit", StringComparison.OrdinalIgnoreCase);
                LogService.Info("startup", $"SINGLE_INSTANCE_REQUEST_ACCEPTED exit={exitRequested} {request.Replace(Environment.NewLine, " ").Trim()}");

                if (exitRequested)
                {
                    window.DispatcherQueue.TryEnqueue(() =>
                    {
                        try { window.Close(); } catch { }
                    });
                    _ = Task.Run(async () =>
                    {
                        await Task.Delay(750, System.Threading.CancellationToken.None).ConfigureAwait(false);
                        Environment.Exit(0);
                    }, System.Threading.CancellationToken.None);
                    return;
                }

                string? requestedSection = request
                    .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .FirstOrDefault(x => x.StartsWith("section=", StringComparison.OrdinalIgnoreCase))
                    ?["section=".Length..]
                    .Trim();

                window.DispatcherQueue.TryEnqueue(() =>
                {
                    try
                    {
                        window.Activate();
                        BringPrimaryWindowToFront(window);
                        if (!string.IsNullOrWhiteSpace(requestedSection) && window is MainWindow mainWindow)
                            SafeTaskService.Forget(mainWindow.NavigateExternalAsync(requestedSection), "navigation", "External section handoff");
                    }
                    catch { }
                });
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            LogService.Error("startup", "Single-instance handoff watcher failed", ex);
        }
    }


    private static string RunSingleInstanceMutexSmoke()
    {
        string name = @"Local\SpankyhoOptimizer.SingleInstanceSmoke." + Environment.ProcessId;
        using var first = new System.Threading.Mutex(false, name);
        using var second = new System.Threading.Mutex(false, name);
        if (!first.WaitOne(0))
            throw new InvalidOperationException("Test mutex se nepodařilo získat první instancí.");

        bool secondAcquired = false;
        try
        {
            secondAcquired = Task.Run(() =>
            {
                try { return second.WaitOne(0); }
                catch (System.Threading.AbandonedMutexException) { return true; }
            }).GetAwaiter().GetResult();

            if (secondAcquired)
                throw new InvalidOperationException("Single-instance mutex dovolil souběžné druhé vlastnictví.");
            return "SINGLE_INSTANCE_MUTEX_SMOKE_OK blockedSecond=yes";
        }
        finally
        {
            if (secondAcquired)
            {
                try { second.ReleaseMutex(); } catch { }
            }
            try { first.ReleaseMutex(); } catch { }
        }
    }


}
