using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace SpankyhoOptimizer.Services;

public static partial class HardwareTelemetryBridgeService
{

    internal static string RunBridgeMutexThreadAffinitySmokePhase()
    {
        string name = @"Local\SpankyBridgeMutexSmoke-" + Guid.NewGuid().ToString("N");
        using var entered = new ManualResetEventSlim(false);
        using var cancellation = new CancellationTokenSource();
        int beforeThread = 0, afterThread = 0;
        Task<bool> worker = RunOnBridgeThread(() =>
        {
            using var mutex = new Mutex(false, name);
            if (!mutex.WaitOne(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Bridge thread could not acquire isolated mutex.");
            try
            {
                beforeThread = Environment.CurrentManagedThreadId;
                entered.Set();
                if (!cancellation.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(2)))
                    throw new TimeoutException("Bridge wait did not wake after cancellation.");
                afterThread = Environment.CurrentManagedThreadId;
                return true;
            }
            finally { mutex.ReleaseMutex(); }
        });
        try
        {
            if (!entered.Wait(TimeSpan.FromSeconds(3)))
                throw new TimeoutException("Synthetic bridge worker did not enter mutex.");
            using var contender = new Mutex(false, name);
            if (contender.WaitOne(0))
            {
                contender.ReleaseMutex();
                throw new InvalidOperationException("Bridge allowed a second mutex owner.");
            }
            cancellation.Cancel();
            if (!worker.GetAwaiter().GetResult() ||
                beforeThread == 0 || beforeThread != afterThread)
                throw new InvalidOperationException("Bridge worker migrated while holding the mutex.");
            if (!contender.WaitOne(TimeSpan.FromSeconds(3)))
                throw new InvalidOperationException("Bridge mutex was not released after worker stopped.");
            contender.ReleaseMutex();
        }
        finally { cancellation.Cancel(); }
        return $"HARDWARE_BRIDGE_MUTEX_AFFINITY_OK sameThread=true " +
            $"threadId={beforeThread} competingWriterBlocked=true " +
            "cancelSignaled=true mutexReleased=true protectedWrites=0 sensors=0";
    }
}

