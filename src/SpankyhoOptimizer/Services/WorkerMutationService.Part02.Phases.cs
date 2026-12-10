using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Windows.Management.Deployment;

namespace SpankyhoOptimizer.Services;

internal static partial class WorkerMutationService
{

    public static async Task<WorkerAck> SetFeatureAsyncPhase(FeatureRequest request, CancellationToken token)
    {
        var verify = await ProcessRunner.RunAsync(
            "dism.exe",
            $"/Online /Get-FeatureInfo /FeatureName:{request.Name} /English",
            TimeSpan.FromSeconds(30),
            token).ConfigureAwait(false);
        if (!verify.Success)
            throw new InvalidOperationException("Windows Feature read-back selhal: " + verify.StdErr + verify.StdOut);

        string output = verify.StdOut ?? string.Empty;
        bool confirmed = request.Disable
            ? output.IndexOf("State : Disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
              output.IndexOf("State : Disable Pending", StringComparison.OrdinalIgnoreCase) >= 0
            : output.IndexOf("State : Enabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
              output.IndexOf("State : Enable Pending", StringComparison.OrdinalIgnoreCase) >= 0;

        if (!confirmed)
            throw new InvalidOperationException(
                $"Windows Feature read-back nepotvrdil požadovaný stav {request.Name}. DISM výstup: {output.Trim()}");

        WindowsFeatureStateService.Invalidate();
        return new WorkerAck();
    }
}
