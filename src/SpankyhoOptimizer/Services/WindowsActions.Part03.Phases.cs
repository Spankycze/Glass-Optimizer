using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using SpankyhoOptimizer.Models;
using Windows.ApplicationModel;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class WindowsActions
{

    public static async Task<string> GetRealtekSummaryAsyncPhase(CancellationToken token)
    {
        Task<string> probe;
        lock (RealtekSummaryLock)
        {
            if (_realtekSummaryInFlight == null)
            {
                var created = Task.Run(LoadRealtekSummaryCore);
                _realtekSummaryInFlight = created;
                probe = created;
                _ = ObserveRealtekSummaryAsync(created);
            }
            else
            {
                probe = _realtekSummaryInFlight;
            }
        }
        return await probe.WaitAsync(token).ConfigureAwait(false);
    }
}
