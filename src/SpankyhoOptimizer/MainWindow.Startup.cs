using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Text;
using Microsoft.Win32;
using SpankyhoOptimizer.Services;
using SpankyhoOptimizer.ViewModels;

namespace SpankyhoOptimizer;

public sealed partial class MainWindow
{
    private Task? _startupHydrationTask;

    private ListView? _startupVirtualList;

    private ListView? _startupSystemList;

    private Expander? _startupSystemExpander;

    private static readonly SemaphoreSlim StartupDelayGate = new(1, 1);

    private static bool IsWindowsSystemStartupEntry(StartupEntry item)
    {
        string windows = Environment.GetEnvironmentVariable("WINDIR") ?? @"C:\Windows";
        return IsWindowsSystemStartupEntry(item, windows);
    }

    private static bool IsWindowsSystemStartupEntry(StartupEntry item, string windowsRoot)
    {
        if (item.SourceKind.Equals("ScheduledTask", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(item.SourceId) &&
            item.SourceId.StartsWith(@"\Microsoft\Windows\", StringComparison.OrdinalIgnoreCase))
            return true;

        static string ExpandIfNeeded(string? value)
        {
            string text = value ?? string.Empty;
            return text.IndexOf('%') >= 0 ? Environment.ExpandEnvironmentVariables(text) : text;
        }

        static bool IsSystemPath(string path, string windowsRoot)
        {
            if (string.IsNullOrWhiteSpace(path)) return false;
            string normalized = path.Trim().Trim('"').Replace('/', Path.DirectorySeparatorChar);
            string root = windowsRoot.TrimEnd(Path.DirectorySeparatorChar);
            return normalized.StartsWith(root + @"\System32\", StringComparison.OrdinalIgnoreCase) ||
                   normalized.StartsWith(root + @"\SysWOW64\", StringComparison.OrdinalIgnoreCase) ||
                   normalized.StartsWith(root + @"\SystemApps\", StringComparison.OrdinalIgnoreCase);
        }

        string filePath = ExpandIfNeeded(item.FilePath);
        string command = ExpandIfNeeded(item.Command);
        if (IsSystemPath(filePath, windowsRoot) || IsSystemPath(command, windowsRoot))
            return true;

        string name = item.Name ?? string.Empty;
        return name.Equals("SecurityHealthSystray", StringComparison.OrdinalIgnoreCase) ||
               name.Contains("Windows Security notification", StringComparison.OrdinalIgnoreCase);
    }

    private static bool AreStartupInventoriesEquivalent(
        IReadOnlyList<StartupEntry>? previous, IReadOnlyList<StartupEntry> current)
    {
        if (previous == null) return false;
        if (ReferenceEquals(previous, current)) return true;
        if (previous.Count != current.Count) return false;
        // The Startup inventory is already sorted by display name; compare
        // complete records, including Enabled, Command and CanToggle.
        for (int i = 0; i < current.Count; i++)
            if (previous[i] != current[i]) return false;
        return true;
    }

    private static bool IsStartupDelayDisabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize");
        return k?.GetValue("StartupDelayInMSec") is int v && v == 0;
    }

    private static async Task SetStartupDelayAsync(bool disable)
    {
        await StartupDelayGate.WaitAsync().ConfigureAwait(false);
        await SetStartupDelayAsyncPhase(disable);
    }

    private static bool RegistryValueEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb);
        if (left is string[] ls && right is string[] rs) return ls.SequenceEqual(rs, StringComparer.Ordinal);
        return Equals(left, right);
    }
}