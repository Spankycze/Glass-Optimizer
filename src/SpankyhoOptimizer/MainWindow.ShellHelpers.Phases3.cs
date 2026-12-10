using System;
using System.Collections.Generic;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Text;
using SpankyhoOptimizer.Services;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{

    private static IReadOnlyDictionary<string, string> CreateHardwareIconMap()
    {
        return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["overview"] = "overview",
            ["power"] = "power",
            ["gpu"] = "gpu",
            ["memory"] = "ram",
            ["ram"] = "ram",
            ["network"] = "network",
            ["storage"] = "storage",
            ["system"] = "system",
            ["components"] = "components",
            ["usb"] = "usb",
            ["lianli"] = "lianli",
            ["startup"] = "startup",
            ["themes"] = "ui",
            ["ui"] = "ui",
            ["update"] = "update",
            ["spicetify"] = "spicetify",
            ["privacy"] = "privacy",
            ["ai"] = "ai",
            ["ai-runtime"] = "ai",
            ["defender"] = "defender",
            ["debloat"] = "debloat",
            ["fixer"] = "fixer",
            // These utility tags intentionally reuse existing packaged SVGs instead of
            // probing non-existent assets and falling back after an ImageFailed event.
            ["logs"] = "fixer",
            ["activity"] = "overview",
            ["services"] = "components",
            ["drivers"] = "components",
            ["tasks"] = "components",
            ["restore"] = "update",
            ["cursor"] = "cursor",
            ["settings"] = "settings"
        };
    }
}

