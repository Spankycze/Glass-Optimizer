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

    private static DriverRegistrySnapshot ReadDriverRegistrySnapshotPhase(string name)
    {
        try
        {
            // One native row replaces the key open, the Enum subkey open and
            // four value reads the managed chain pays per service. It is only
            // taken when both DWORDs answered, because a key that stores Type
            // or Start in another form still has to go through the managed
            // conversion rather than silently reading as absent.
            var native = RustNativeCore.TryReadServiceRegistry(
                name, RustNativeCore.ServiceRegistryFields.All);
            if (native is not null && native.Value.Type is not null && native.Value.Start is not null)
            {
                string nativeImage = (native.Value.ImagePath ?? string.Empty).Trim();
                bool nativeOwned = !string.IsNullOrWhiteSpace(nativeImage) &&
                    IsWindowsKernelDriverBinaryPath(Environment.ExpandEnvironmentVariables(nativeImage),
                        Environment.GetFolderPath(Environment.SpecialFolder.Windows));
                return new(true, nativeOwned, native.Value.Type!.Value,
                    AiMaintenanceServiceStartPolicy.NormalizeStartValue(native.Value.Start!.Value),
                    (native.Value.EnumCount ?? 0) > 0);
            }

            using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
                @"SYSTEM\CurrentControlSet\Services\" + name);
            if (key == null)
                return new(false, false, 0, -1, false);

            string imagePath = Convert.ToString(key.GetValue("ImagePath", string.Empty))?.Trim() ?? string.Empty;
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            // A missing driver ImagePath has a Windows fallback at load time,
            // but that alone is NOT proof of origin for automatic disabling.
            // Share the conservative binary path policy with service trials.
            bool windowsOwned = !string.IsNullOrWhiteSpace(imagePath) &&
                IsWindowsKernelDriverBinaryPath(Environment.ExpandEnvironmentVariables(imagePath), windows);

            int type = RustNativeCore.TryReadDriverRegistryType(key, out int nativeType)
                ? nativeType
                : Convert.ToInt32(key.GetValue("Type", 0));
            object? rawStart = RustNativeCore.TryReadDriverRegistryDword(key, "Start", out int nativeStart)
                ? nativeStart
                : key.GetValue("Start");
            int start = AiMaintenanceServiceStartPolicy.NormalizeStartValue(rawStart);
            using RegistryKey? enumKey = key.OpenSubKey("Enum");
            object? rawCount = enumKey != null && RustNativeCore.TryReadDriverRegistryDword(
                enumKey, "Count", out int nativeCount)
                ? nativeCount
                : enumKey?.GetValue("Count", 0);
            bool attached = Convert.ToInt32(rawCount ?? 0) > 0;
            return new(true, windowsOwned, type, start, attached);
        }
        catch
        {
            return new(false, false, 0, -1, true);
        }
    }
}

