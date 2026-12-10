using System;
using System.Globalization;
using System.Threading.Tasks;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class App
{

    private async Task LaunchReadinessPhaseCAsyncPhase(long windowActivatedMs, bool explicitReadiness, string? runtimeReadyFile, string isolatedMarker)
    {
        if (!string.IsNullOrWhiteSpace(runtimeReadyFile))
        {
            try
            {
                string markerText =
                    $"version={AppVersion}{Environment.NewLine}activatedMs={windowActivatedMs}{Environment.NewLine}pid={Environment.ProcessId}{Environment.NewLine}";
                if (explicitReadiness)
                {
                    // FileMode.CreateNew rejects an existing marker even if
                    // another process creates it after path validation.
                    await using var marker = new FileStream(isolatedMarker, FileMode.CreateNew,
                        FileAccess.Write, FileShare.None, 4096, useAsync: true);
                    await marker.WriteAsync(System.Text.Encoding.UTF8.GetBytes(markerText));
                    await marker.FlushAsync();
                }
                else
                {
                    string? readyDir = Path.GetDirectoryName(runtimeReadyFile);
                    if (!string.IsNullOrWhiteSpace(readyDir)) Directory.CreateDirectory(readyDir);
                    await File.WriteAllTextAsync(runtimeReadyFile, markerText);
                }
                LogService.Info("startup", $"RUNTIME_READY_SIGNAL_OK activatedMs={windowActivatedMs}");
                if (explicitReadiness)
                {
                    Environment.Exit(0);
                    return;
                }
            }
            catch (Exception ex)
            {
                LogService.Error("startup", "Runtime readiness signal failed", ex);
                if (explicitReadiness)
                {
                    Environment.Exit(74);
                    return;
                }
            }
        }
    }
}
