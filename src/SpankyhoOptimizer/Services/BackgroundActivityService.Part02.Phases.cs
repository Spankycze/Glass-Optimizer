using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class BackgroundActivityService
{

    private static int StopProcessesPhase(string key, CancellationToken token)
    {
            Def def = ResolveDefinition(key);
            token.ThrowIfCancellationRequested();
            int stopped = 0;
            foreach (string processName in def.Processes)
            {
                token.ThrowIfCancellationRequested();
                stopped += ProcessSnapshotCleanup.Inspect(
                    () => Process.GetProcessesByName(processName),
                    processes =>
                    {
                        int confirmed = 0;
                        foreach (Process process in processes)
                        {
                            token.ThrowIfCancellationRequested();
                            try
                            {
                                process.Kill(entireProcessTree: false);
                                bool exited = process.HasExited;
                                long deadline = Stopwatch.GetTimestamp() + (long)(Stopwatch.Frequency * 2.5);
                                while (!exited && Stopwatch.GetTimestamp() < deadline)
                                {
                                    token.ThrowIfCancellationRequested();
                                    exited = process.WaitForExit(100);
                                }
                                if (exited && process.HasExited)
                                {
                                    confirmed++;
                                }
                                else
                                {
                                    LogService.Info("startup",
                                        $"BACKGROUND_PROCESS_EXIT_UNCONFIRMED name={processName} pid={process.Id}");
                                }
                            }
                            catch (OperationCanceledException) when (token.IsCancellationRequested)
                            {
                                throw;
                            }
                            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                            {
                                LogService.Error("startup", $"Background process stop failed: {processName}", ex);
                            }
                        }
                        return confirmed;
                    });
            }
            LogService.Info("startup", $"BACKGROUND_PROCESSES_STOPPED key={key} count={stopped}");
            return stopped;
    }
}

