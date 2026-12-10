using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.ServiceProcess;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

public static partial class SystemRepairDiagnosticsService
{
    internal static async Task<WorkerAck> RepairBadTweaksLocalAsync(CancellationToken token = default)
    {
        // Explicit repair only: WMI's native binding Enable method replaces
        // the external PowerShell pipeline. Verify changes and roll back any
        // partially changed binding if the provider reports an error.
        await RepairBadTweaksPhaseAAsync(token);
        await RepairBadTweaksPhaseBAsync(token);
        return await RepairBadTweaksPhaseCAsync(token);
    }
}
