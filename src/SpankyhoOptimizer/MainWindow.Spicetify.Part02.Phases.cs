using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private async Task BuildDeferredSpicetifySecondaryAsyncPhase(
        SpicetifyStatus status,
        StackPanel? tweaksHost,
        StackPanel? extensionsHost,
        int generation,
        CancellationToken token)
    {
        if (tweaksHost == null || extensionsHost == null) return;
        if (generation != _navigationGeneration || _section != "spicetify" ||
            !ReferenceEquals(_spicetifyTweaksBody, tweaksHost) ||
            !ReferenceEquals(_spicetifyExtensionsBody, extensionsHost)) return;
        var phase = System.Diagnostics.Stopwatch.StartNew();
        Task<IReadOnlySet<string>> enabledExtensionsTask = Task.Run(
            () => SpicetifyService.GetEnabledExtensions(),
            token);

        long tweaksMs = 0;
        if (tweaksHost.Children.Count == 0)
        {
            await BuildSpicetifyTweaksAsync(tweaksHost, token);
            tweaksMs = phase.ElapsedMilliseconds;
        }

        long beforeExtensionRead = phase.ElapsedMilliseconds;
        IReadOnlySet<string> enabledExtensions = await enabledExtensionsTask;
        token.ThrowIfCancellationRequested();
        if (generation != _navigationGeneration || _section != "spicetify" ||
            !ReferenceEquals(_spicetifyTweaksBody, tweaksHost) ||
            !ReferenceEquals(_spicetifyExtensionsBody, extensionsHost))
            return;
        long extensionReadWaitMs = phase.ElapsedMilliseconds - beforeExtensionRead;

        long beforeExtensionsUi = phase.ElapsedMilliseconds;
        if (extensionsHost.Children.Count == 0)
            BuildSpicetifyExtensionManager(status, extensionsHost, token, enabledExtensions);
        long extensionsUiMs = phase.ElapsedMilliseconds - beforeExtensionsUi;

        LogService.Info("performance",
            $"SPICETIFY_SECONDARY_DEFERRED tweaksMs={tweaksMs} extensionReadWaitMs={extensionReadWaitMs} extensionsUiMs={extensionsUiMs} totalMs={phase.ElapsedMilliseconds}");
    }
}

