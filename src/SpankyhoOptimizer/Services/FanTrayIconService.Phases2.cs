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

    private void FanTrayIconServiceInitTailPhase()
    {
        var data = CreateData("Spankyho Fan Agent • startuje…", FanTrayState.Ok);
        _added = Shell_NotifyIconW(NimAdd, ref data);
        if (_added)
        {
            data.uTimeoutOrVersion = NotifyIconVersion4;
            _ = Shell_NotifyIconW(NimSetVersion, ref data);
        }
        else
        {
            // Explorer can be starting when the scheduled Fan Agent launches.
            // An initial failure must not permanently disable all tray retries.
            _shellRecoveryPending = true;
            _lastShellFailureUtc = DateTime.UtcNow;
        }
    }
}

