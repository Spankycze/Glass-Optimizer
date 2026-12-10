using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Net.NetworkInformation;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class PerformanceProfilesService
{
    public static Task<string> ApplyPerformancePowerProfileAsync(CancellationToken token = default)
        => ApplyPerformancePowerProfileAsync(null, token);

    public static async Task<string> ApplyPerformancePowerProfileAsync(IProgress<PowerProfileProgress>? progress, CancellationToken token = default)
    {
        return await OperationCoordinator.RunExclusiveAsync("performance-power", ct => ApplyPerformancePowerProfileCoreAsync(progress, ct), TimeSpan.FromSeconds(90), token);
    }
}

