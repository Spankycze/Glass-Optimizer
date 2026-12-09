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
        try
        {
            await Task.Run(() =>
            {
                const string path = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize";
                const string name = "StartupDelayInMSec";

                // The capture needs existence, type and data for one name, which
                // the managed reader answers by enumerating every value name of
                // the key and then querying that name twice. One native query
                // answers all three; the write and its rollback read-back keep
                // running over their own handles.
                RustNativeCore.RegistryValueReading? reading = RustNativeCore.TryReadRegistryValue(
                    RegistryHive.CurrentUser, RegistryView.Registry64, path, name);
                bool existed;
                object? originalValue;
                RegistryValueKind? originalKind;
                if (reading is { } answer)
                {
                    existed = answer.Present;
                    originalValue = answer.Present ? answer.Value : null;
                    originalKind = answer.Present ? (RegistryValueKind)answer.Kind : null;
                }
                else
                {
                    using RegistryKey? beforeKey = Registry.CurrentUser.OpenSubKey(path, writable: false);
                    existed = beforeKey?.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase) == true;
                    originalValue = existed
                        ? beforeKey!.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames)
                        : null;
                    originalKind = existed ? beforeKey!.GetValueKind(name) : null;
                }

                try
                {
                    using RegistryKey key = Registry.CurrentUser.CreateSubKey(path, true)
                        ?? throw new InvalidOperationException("Nelze otevřít Startup registry.");
                    if (disable)
                        key.SetValue(name, 0, RegistryValueKind.DWord);
                    else
                        key.DeleteValue(name, false);

                    bool actual = IsStartupDelayDisabled();
                    if (actual != disable)
                        throw new InvalidOperationException("Startup Delay read-back nepotvrdil změnu.");
                }
                catch
                {
                    using RegistryKey rollback = Registry.CurrentUser.CreateSubKey(path, true)
                        ?? throw new InvalidOperationException("Startup Delay rollback nemůže otevřít registry.");
                    if (existed)
                        rollback.SetValue(name, originalValue!, originalKind!.Value);
                    else
                        rollback.DeleteValue(name, false);

                    bool rollbackExists = rollback.GetValueNames().Contains(name, StringComparer.OrdinalIgnoreCase);
                    if (rollbackExists != existed)
                        throw new InvalidOperationException("Startup Delay rollback read-back nepotvrdil původní existenci hodnoty.");
                    if (existed)
                    {
                        object? actualValue = rollback.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                        RegistryValueKind actualKind = rollback.GetValueKind(name);
                        if (actualKind != originalKind || !RegistryValueEquals(actualValue, originalValue))
                            throw new InvalidOperationException("Startup Delay rollback read-back nepotvrdil původní hodnotu.");
                    }
                    throw;
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            StartupDelayGate.Release();
        }
    }

    private static bool RegistryValueEquals(object? left, object? right)
    {
        if (ReferenceEquals(left, right)) return true;
        if (left is byte[] lb && right is byte[] rb) return lb.AsSpan().SequenceEqual(rb);
        if (left is string[] ls && right is string[] rs) return ls.SequenceEqual(rs, StringComparer.Ordinal);
        return Equals(left, right);
    }
}
