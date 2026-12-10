using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class FanTrayIconService : IDisposable
{

    public static FanTrayIconService StartOnMessageThreadPhase()
    {
        long startupId = Interlocked.Increment(ref _startupGeneration);
        if (Interlocked.CompareExchange(ref _activeStartup, startupId, 0) != 0)
            throw new InvalidOperationException("Fan tray UI startup is already in progress.");

        var ready = new ManualResetEventSlim();
        (FanTrayIconService? Tray, Exception? Error) outcome = (null, null);
        var handshake = new object();
        bool abandoned = false;
        var worker = new Thread(() =>
        {
            FanTrayIconService? tray;
            try
            {
                tray = new FanTrayIconService();
                tray._ownerMessageThread = Thread.CurrentThread;
            }
            catch (Exception ex)
            {
                outcome = (null, ex);
                ready.Set();
                Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
                return;
            }

            lock (handshake)
            {
                if (abandoned)
                {
                    tray.DisposeCore();
                    Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
                    return;
                }
                outcome = (tray, null);
                ready.Set();
            }
            Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
            tray.RunTrayMessageLoop();
        })
        {
            IsBackground = true,
            Name = "Spankyho Fan Tray UI"
        };
        try { worker.Start(); }
        catch
        {
            Interlocked.CompareExchange(ref _activeStartup, 0, startupId);
            throw;
        }
        if (!ready.Wait(TimeSpan.FromSeconds(5)))
        {
            lock (handshake)
            {
                if (!ready.IsSet)
                {
                    abandoned = true;
                    throw new InvalidOperationException("Fan tray UI did not initialize.");
                }
            }
        }

        if (outcome.Error != null)
            throw new InvalidOperationException("Fan tray UI initialization failed.", outcome.Error);
        return outcome.Tray!;
    }
}

