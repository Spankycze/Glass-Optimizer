using System;
using System.Collections.Generic;
using System.Linq;
using SpankyhoOptimizer.Services;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static void VerifyGlassSemanticSurfaceContractPhase()
    {
        if (!UseGlassChrome) return;

        static void CheckSolid(Brush brush, string name, byte maxAlpha)
        {
            if (brush is not SolidColorBrush solid)
                throw new InvalidOperationException($"Glass semantic surface {name} must be a SolidColorBrush.");
            if (solid.Color.A > maxAlpha)
                throw new InvalidOperationException($"Glass semantic surface {name} is too opaque: alpha={solid.Color.A}.");
            if (solid.Color.A > 0 && ((solid.Color.R + solid.Color.G + solid.Color.B) / 3) < 24)
                throw new InvalidOperationException($"Glass semantic surface {name} drifted to near-black.");
        }

        static void CheckGradient(Brush brush, string name, byte maxAlpha)
        {
            if (brush is not LinearGradientBrush gradient || gradient.GradientStops.Count == 0)
                throw new InvalidOperationException($"Glass semantic surface {name} must be a gradient.");
            foreach (var stop in gradient.GradientStops)
            {
                if (stop.Color.A > maxAlpha)
                    throw new InvalidOperationException($"Glass semantic surface {name} is too opaque: alpha={stop.Color.A}.");
                if (stop.Color.A > 0 && ((stop.Color.R + stop.Color.G + stop.Color.B) / 3) < 24)
                    throw new InvalidOperationException($"Glass semantic surface {name} drifted to near-black.");
            }
        }

        CheckSolid(GlassSurfaceLowBrush(), "surface-low", 64);
        CheckGradient(GlassSurfaceBrush(), "surface", 72);
        CheckGradient(GlassSurfaceElevatedBrush(), "surface-elevated", 80);
        CheckGradient(GlassHeroSurfaceBrush(), "hero", 80);
        CheckSolid(GlassDialogInnerSurfaceBrush(), "dialog-inner", 72);
        CheckSolid(GlassOverlayBrush(), "overlay", 96);
        CheckSolid(GlassTrackBrush(), "track", 72);
        CheckSolid(GlassHoverBrush(), "hover", 72);
        CheckSolid(GlassPressedBrush(), "pressed", 80);
        CheckGradient(GlassBlueBrush(), "primary-action", 96);
        CheckGradient(GlassBlueEdgeBrush(), "primary-action-edge", 140);

        if (DialogModalCardBrush() is not AcrylicBrush acrylic ||
            acrylic.TintOpacity != 0 || acrylic.TintLuminosityOpacity != 0 || acrylic.FallbackColor.A > 96)
            throw new InvalidOperationException("Dialog must preserve background colors without adding a dark tint.");

        LogService.Info("visual-qa", "GLASS_SEMANTIC_SURFACE_CONTRACT_OK");
    }
}

