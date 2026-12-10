using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using WinRT;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static async Task GlassSmokeCheck(List<object> results, List<string> failures, string name, Func<Task> action)
    {
        try { await action(); results.Add(new { name, outcome = "PASS" }); }
        catch (Exception ex) { failures.Add(name + ": " + ex.Message); results.Add(new { name, outcome = "FAIL", error = ex.ToString() }); }
    }

    private async Task CheckGlassNativeCardCases(List<object> results, List<string> failures)
    {
        await GlassSmokeCheck(results, failures, "native-glass-card-single-tint-layer", () =>
        {
            var payload = new TextBlock { Text = "smoke" };
            var card = BlackCard(payload);
            if (UseGlassChrome &&
                (card.Child is not Grid layers ||
                 layers.Children.Count != 2 ||
                 layers.Children[0] is not SystemBackdropElement ||
                 layers.Children[1] is not Border pad ||
                 !ReferenceEquals(pad.Child, payload) ||
                 pad.Background is not LinearGradientBrush ||
                 pad.Padding.Left != 18 ||
                 pad.CornerRadius != card.CornerRadius))
                throw new InvalidOperationException("Glass card layer merge changed backdrop/tint/content ordering.");
            var reference = ReferenceCard(new TextBlock { Text = "reference" });
            if (UseGlassChrome && (reference.Child is not Grid refLayers ||
                refLayers.Children.Count != 2 ||
                refLayers.Children[1] is not Border refPad ||
                refPad.Padding.Left != 0 ||
                refPad.Background is not LinearGradientBrush))
                throw new InvalidOperationException("Reference card tint or zero-padding regressed.");
            return Task.CompletedTask;
        });
    }

    private async Task CheckGlassShadowGradientCases(List<object> results, List<string> failures)
    {
        await GlassSmokeCheck(results, failures, "shared-card-shadow-resource", () =>
        {
            if (UseGlassChrome)
            {
                var first = BlackCard(new TextBlock { Text = "shadow-a" });
                var second = BlackCard(new TextBlock { Text = "shadow-b" });
                if (first.Shadow is not ThemeShadow ||
                    !ReferenceEquals(first.Shadow, second.Shadow) ||
                    !ReferenceEquals(first.Shadow, _sharedSurfaceShadow))
                    throw new InvalidOperationException("Glass cards did not share one native ThemeShadow resource.");
                if (first.Translation.Z != 8 || second.Translation.Z != 8)
                    throw new InvalidOperationException("Shared shadow altered native card elevation.");
                if (!UseCompactSectionChrome)
                {
                    var legacyA = BuildDashboardCard(new TextBlock { Text = "legacy-a" });
                    var legacyB = BuildDashboardCard(new TextBlock { Text = "legacy-b" });
                    if (!ReferenceEquals(legacyA.Shadow, first.Shadow) ||
                        !ReferenceEquals(legacyA.Shadow, legacyB.Shadow) ||
                        legacyA.Translation.Z != 7 || legacyB.Translation.Z != 7)
                        throw new InvalidOperationException("Legacy dashboard shadow sharing altered elevation.");
                }
            }
            return Task.CompletedTask;
        });
        await GlassSmokeCheck(results, failures, "native-gradient-resource-reuse", () =>
        {
            var a = Windows.UI.Color.FromArgb(25, 44, 83, 132);
            var b = Windows.UI.Color.FromArgb(36, 53, 95, 150);
            if (!ReferenceEquals(GlassGradient(a, b), GlassGradient(a, b)))
                throw new InvalidOperationException("Equal two-stop glass gradients were recreated.");
            if (ReferenceEquals(GlassGradient(a, b), GlassGradient(b, a)))
                throw new InvalidOperationException("Different gradient stops accidentally shared a brush.");
            if (!ReferenceEquals(ReferenceThinRim(), ReferenceThinRim()) ||
                !ReferenceEquals(ReferenceGlassSurface(), ReferenceGlassSurface()) ||
                !ReferenceEquals(ReferenceGlassSurface(ReferenceCpuAccent()), ReferenceGlassSurface(ReferenceCpuAccent())) ||
                !ReferenceEquals(ReferenceColor(21, 44, 67), ReferenceColor(21, 44, 67)))
                throw new InvalidOperationException("Identical native overview resources were recreated.");
            if (ReferenceEquals(ReferenceGlassSurface(ReferenceCpuAccent()), ReferenceGlassSurface(ReferenceRamAccent())))
                throw new InvalidOperationException("Distinct overview accents collided in gradient cache.");
            if (GlassGradientCache.Count > 128 || ReferenceSurfaceCache.Count > 64)
                throw new InvalidOperationException("Native gradient cache exceeded its size budget.");
            return Task.CompletedTask;
        });
    }
}

