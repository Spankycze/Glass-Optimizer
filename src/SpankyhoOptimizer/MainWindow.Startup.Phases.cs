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

    private static async Task SetStartupDelayAsyncPhase(bool disable)
    {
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
}
