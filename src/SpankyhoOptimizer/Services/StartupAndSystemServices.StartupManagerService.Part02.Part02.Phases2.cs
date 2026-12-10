using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public static partial class StartupManagerService
{

    internal static bool IsExpectedStartupFolderSourcePhase(string? sourceId, string? runPath, bool enabled)
    {
        try
        {
            string root = Path.TrimEndingDirectorySeparator(
                Path.GetFullPath(runPath));
            string userStartup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Environment.GetFolderPath(Environment.SpecialFolder.Startup)));
            string commonStartup = Path.TrimEndingDirectorySeparator(Path.GetFullPath(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)));
            if (!root.Equals(userStartup, StringComparison.OrdinalIgnoreCase) &&
                !root.Equals(commonStartup, StringComparison.OrdinalIgnoreCase))
                return false;

            string expectedParent = enabled
                ? root : Path.Combine(root, "SpankyhoDisabled");
            string? actualParent = Path.GetDirectoryName(Path.GetFullPath(sourceId));
            return !string.IsNullOrWhiteSpace(Path.GetFileName(sourceId)) &&
                !Path.GetFileName(sourceId).Equals("desktop.ini", StringComparison.OrdinalIgnoreCase) &&
                actualParent is not null &&
                actualParent.Equals(expectedParent, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }
}
