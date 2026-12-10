using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Storage.Pickers;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    internal async Task RunGpuDeferredRenderSmokeAsync()
    {
        var (renderMs, initialStatsHost, initialDriverStatusHost) = await GpuDeferredRenderPhaseAAsync();
        await GpuDeferredRenderPhaseBAsync(renderMs, initialDriverStatusHost);
        await GpuDeferredRenderPhaseCAsync(initialStatsHost, initialDriverStatusHost);
        await GpuDeferredRenderPhaseDAsync();
    }


}
