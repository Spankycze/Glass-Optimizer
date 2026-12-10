using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.ServiceProcess;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace SpankyhoOptimizer.Services;

public sealed partial class AiSystemResourceManagerService
{

    private bool IsWindowsOwnedServiceEntryPhase(string name, string cacheKey, bool owned)
    {
        try
        {
            // Read-only provenance check on the admission path, so the native
            // row is accepted only when the fields it replaces actually
            // answered; otherwise the managed reader below runs unchanged.
            var native = RustNativeCore.TryReadServiceRegistry(
                name, RustNativeCore.ServiceRegistryFields.ImagePath |
                      RustNativeCore.ServiceRegistryFields.Type);
            string imagePathFromNative = (native?.ImagePath ?? string.Empty).Trim();
            if (native is not null && native.Value.Type is not null &&
                !string.IsNullOrWhiteSpace(imagePathFromNative))
            {
                string expanded = Environment.ExpandEnvironmentVariables(imagePathFromNative);
                string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                string library = string.Empty;
                if (RequiresServiceDllReadback(expanded))
                {
                    var dll = RustNativeCore.TryReadServiceRegistry(
                        name, RustNativeCore.ServiceRegistryFields.ServiceDll);
                    library = Environment.ExpandEnvironmentVariables(
                        (dll?.ServiceDll ?? string.Empty).Trim());
                }
                owned = IsWindowsServiceAdmissionPath(
                    expanded, library, windows, native.Value.Type!.Value);
            }
            else
            {
                using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                    @"SYSTEM\CurrentControlSet\Services\" + name);
                if (key != null)
                {
                    string imagePath = RustNativeCore.TryReadServiceRegistryString(key, "ImagePath", out string nativeImagePath)
                        ? nativeImagePath.Trim()
                        : Convert.ToString(key.GetValue("ImagePath", string.Empty))?.Trim() ?? string.Empty;
                    // Owning a service is not proven by merely living somewhere
                    // under C:\Windows. At the last write boundary, require a
                    // plausible System32 binary path and reject path traversal.
                    // Blank ImagePath is not sufficient authorization to stop a
                    // service, even when its name matches a known driver.
                    if (!string.IsNullOrWhiteSpace(imagePath))
                    {
                        string expanded = Environment.ExpandEnvironmentVariables(imagePath);
                        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                        int serviceType = RustNativeCore.TryReadDriverRegistryType(key, out int nativeServiceType)
                            ? nativeServiceType
                            : Convert.ToInt32(key.GetValue("Type", 0));
                        string library = string.Empty;
                        if (RequiresServiceDllReadback(expanded))
                        {
                            using RegistryKey? parameters = key.OpenSubKey("Parameters");
                            string nativeServiceDll = string.Empty;
                            string serviceDll = parameters != null && RustNativeCore.TryReadServiceRegistryString(
                                parameters, "ServiceDll", out nativeServiceDll)
                                ? nativeServiceDll
                                : Convert.ToString(parameters?.GetValue("ServiceDll", string.Empty)) ?? string.Empty;
                            library = Environment.ExpandEnvironmentVariables(serviceDll.Trim());
                        }
                        owned = IsWindowsServiceAdmissionPath(
                            expanded, library, windows, serviceType);
                    }
                }
            }
        }
        catch
        {
            // A refused registry read is not an ownership verdict. Storing false
            // here would withhold a genuine System32 component's recovery for the
            // whole probe TTL.
            return false;
        }

        StoreBoundedProbe(_boolProbeCache, cacheKey, owned, Stopwatch.GetTimestamp());
        return owned;
    }
}
