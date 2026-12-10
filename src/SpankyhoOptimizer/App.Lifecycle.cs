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

        await WatchSingleInstanceHandoffAsyncPhase(window, token, directory);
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