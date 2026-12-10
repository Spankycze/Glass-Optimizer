using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using SpankyhoOptimizer.Services;
using WinRT.Interop;
using Windows.Graphics;
using Windows.Graphics.Imaging;
using Windows.Storage;
using Windows.Storage.Streams;
using System.Runtime.InteropServices.WindowsRuntime;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    internal async Task RunNavigationRaceSmokeAsyncPhase(string originalSection, string? originalSub)
    {
        try
        {
            async Task AssertFinalAsync(string expected, int settleMs = 220)
            {
                await Task.Delay(settleMs);
                for (int i = 0; i < 20 && !_heroDeferredCompleted; i++)
                    await Task.Delay(25);
                if (!_heroDeferredCompleted)
                    throw new InvalidOperationException("Navigation race smoke timed out waiting for deferred hero.");
                if (!string.Equals(_section, expected, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Navigation race final section={_section}, expected={expected}.");

                string expectedTitle = expected == "overview"
                    ? "P\u0159ehled"
                    : CatalogService.GetSection(expected).Title;
                if (!string.Equals(PageTitle.Text, expectedTitle, StringComparison.Ordinal))
                    throw new InvalidOperationException($"Navigation race title='{PageTitle.Text}', expected='{expectedTitle}'.");

                if (!string.IsNullOrWhiteSpace(_lastNavigationErrorId))
                    throw new InvalidOperationException($"Navigation race left error id={_lastNavigationErrorId}.");

                if (_loadCts?.IsCancellationRequested == true)
                    throw new InvalidOperationException("Final navigation CTS is unexpectedly cancelled.");
            }

            await ShowSectionAsync("settings");
            await AssertFinalAsync("settings", 120);
            int staleGeneration = Math.Max(0, _navigationGeneration - 1);
            int beforeErrorChildren = ContentStack.Children.Count;
            string beforeErrorTitle = PageTitle.Text;
            string? beforeErrorId = _lastNavigationErrorId;
            RenderSectionError(
                "settings",
                "STALE-QA",
                new InvalidOperationException("stale navigation error surface smoke"),
                staleGeneration);
            await Task.Delay(40);
            if (ContentStack.Children.Count != beforeErrorChildren ||
                !string.Equals(PageTitle.Text, beforeErrorTitle, StringComparison.Ordinal) ||
                !string.Equals(_lastNavigationErrorId, beforeErrorId, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("Stale navigation error surface mutated the active page.");
            }

            for (int i = 0; i < 6; i++)
            {
                Task a = ShowSectionAsync("network");
                await Task.Delay(5);
                Task b = ShowSectionAsync("settings");
                await Task.WhenAll(a, b);
                await AssertFinalAsync("settings", 180);

                string text = CollectVisualText(ContentStack);
                if (text.Contains("DNS Benchmark", StringComparison.OrdinalIgnoreCase) ||
                    text.Contains("MTU", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"Stale Network UI leaked into Settings at iteration {i}.");
                }
            }

            Task runtimeA = ShowSectionAsync("ai-runtime");
            await Task.Delay(5);
            Task settings = ShowSectionAsync("settings");
            await Task.Delay(5);
            Task runtimeB = ShowSectionAsync("ai-runtime");
            await Task.WhenAll(runtimeA, settings, runtimeB);
            await AssertFinalAsync("ai-runtime", 280);

            Task networkA = ShowSectionAsync("network");
            await Task.Delay(5);
            Task settingsB = ShowSectionAsync("settings");
            await Task.Delay(5);
            Task networkB = ShowSectionAsync("network");
            await Task.WhenAll(networkA, settingsB, networkB);
            await AssertFinalAsync("network", 320);

            LogService.Info("visual-qa",
                $"NAVIGATION_RACE_SMOKE_OK iterations=6 generation={_navigationGeneration}");
        }
        finally
        {
            _sub = originalSub;
            await ShowSectionAsync(originalSection);
        }
    }
}
