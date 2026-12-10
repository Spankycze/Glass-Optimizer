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
    // svchost.exe is only a host; its Parameters\\ServiceDll is the code it
    // actually loads. Keep this conservative and limited to a direct
    // System32 DLL (no Temp, nested folders, ADS, traversal or arguments).
    internal static bool IsWindowsServiceDllPath(string? rawPath, string? windowsDirectory)
    {
        if (string.IsNullOrWhiteSpace(rawPath) ||
            string.IsNullOrWhiteSpace(windowsDirectory)) return false;
        string path = rawPath.Trim().Replace('/', '\\');
        if (path.StartsWith('"'))
        {
            if (path.Length < 3 || path[^1] != '"') return false;
            path = path[1..^1];
        }
        if (path.IndexOfAny(['"', ' ', '\t', '\r', '\n', ':']) >= 0)
        {
            // A drive colon is valid only in the canonical drive prefix.
            bool drivePrefix = path.Length > 3 && path[1] == ':' &&
                char.IsLetter(path[0]) && path[2] == '\\';
            if (!drivePrefix || path[3..].IndexOfAny(['"', ' ', '\t', '\r', '\n', ':']) >= 0)
                return false;
        }
        if (path.Split('\\').Any(part => part is "" or "." or ".."))
        {
            // NT \\SystemRoot begins with one separator, which is expected.
            if (!path.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase) ||
                path[1..].Split('\\').Any(part => part is "" or "." or ".."))
                return false;
        }
        string root = windowsDirectory.Trim().Replace('/', '\\').TrimEnd('\\');
        string prefix = root + @"\System32\";
        string dllName;
        if (path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            dllName = path[prefix.Length..];
        else if (path.StartsWith(@"\SystemRoot\System32\", StringComparison.OrdinalIgnoreCase))
            dllName = path[@"\SystemRoot\System32\".Length..];
        else if (path.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
            dllName = path[@"System32\".Length..];
        else return false;
        return dllName.Length > 4 && !dllName.Contains('\\') &&
            dllName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) &&
            !dllName.EndsWith(" .dll", StringComparison.OrdinalIgnoreCase);
    }

    // Parse ONLY the executable token, not the arguments. A service with
    // "svchost.exe" inside an unrelated flag must not be misclassified as
    // the svchost host, nor may an argument masquerade as an unsupported
    // DLL loader. The path admission guard separately validates location.
    internal static string GetServiceExecutableName(string? imagePath)
    {
        if (string.IsNullOrWhiteSpace(imagePath)) return string.Empty;
        string text = imagePath.Trim().Replace('/', '\\');
        string executable;
        if (text.StartsWith('"'))
        {
            int closing = text.IndexOf('"', 1);
            if (closing <= 1 ||
                (closing + 1 < text.Length && !char.IsWhiteSpace(text[closing + 1])))
                return string.Empty;
            executable = text[1..closing];
        }
        else
        {
            int boundary = text.IndexOfAny([' ', '\t', '\r', '\n']);
            executable = boundary < 0 ? text : text[..boundary];
        }
        return executable.Contains('"') ? string.Empty : Path.GetFileName(executable);
    }

    internal static bool RequiresServiceDllReadback(string imagePath) =>
        string.Equals(GetServiceExecutableName(imagePath), "svchost.exe",
            StringComparison.OrdinalIgnoreCase);

    internal static bool IsUnsupportedDllLauncher(string imagePath)
    {
        string fileName = GetServiceExecutableName(imagePath);
        return fileName.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase) ||
               fileName.Equals("dllhost.exe", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsWindowsServiceAdmissionPath(
        string imagePath, string? serviceDll, string windowsDirectory, int serviceType) =>
        IsEligibleWin32ServiceType(serviceType) &&
        IsWindowsServiceBinaryPath(imagePath, windowsDirectory) &&
        !IsUnsupportedDllLauncher(imagePath) &&
        (!RequiresServiceDllReadback(imagePath) ||
         IsWindowsServiceDllPath(serviceDll, windowsDirectory));

    internal static string RunServiceModuleAdmissionSmoke()
    {
        const string root = @"C:\Windows";
        const string svchost = @"C:\Windows\System32\svchost.exe -k netsvcs";
        const string normal = @"C:\Windows\System32\ExampleService.exe";
        const string goodDll = @"C:\Windows\System32\ExampleService.dll";
        // Named assertions make the first rejected/unsafe case actionable
        // without weakening the regression or touching real service state.
        var cases = new (string Label, bool Expected, bool Actual)[]
        {
            ("valid svchost", true, IsWindowsServiceAdmissionPath(svchost, goodDll, root, 0x20)),
            ("valid NT DLL", true, IsWindowsServiceAdmissionPath(svchost,
                @"\SystemRoot\System32\ExampleService.dll", root, 0x20)),
            ("own process", true, IsWindowsServiceAdmissionPath(normal, null, root, 0x10)),
            ("shared exe", true, IsWindowsServiceAdmissionPath(normal, null, root, 0x20)),
            ("quoted svchost executable", true, IsWindowsServiceAdmissionPath(
                "\"C:\\Windows\\System32\\svchost.exe\" -k netsvcs", goodDll, root, 0x20)),
            ("svchost word only in arguments", true, IsWindowsServiceAdmissionPath(
                normal + " --description=svchost.exe", null, root, 0x10)),
            ("loader word only in arguments", true, IsWindowsServiceAdmissionPath(
                normal + " --description=rundll32.exe", null, root, 0x10)),
            ("quoted regular executable", true, IsWindowsServiceAdmissionPath(
                "\"C:\\Windows\\System32\\ExampleService.exe\" --note=dllhost.exe",
                null, root, 0x10)),
            ("empty DLL", false, IsWindowsServiceAdmissionPath(svchost, string.Empty, root, 0x20)),
            ("driver as regular executable", false, IsWindowsServiceAdmissionPath(normal, null, root, 1)),
            ("missing DLL", false, IsWindowsServiceAdmissionPath(svchost, null, root, 0x20)),
            ("temp payload", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\Temp\hijack.dll", root, 0x20)),
            ("nested payload", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\System32\Temp\hijack.dll", root, 0x20)),
            ("module traversal", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\System32\..\Temp\hijack.dll", root, 0x20)),
            ("alternate stream", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\System32\hijack.dll:alternate", root, 0x20)),
            ("wrong extension", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\System32\hijack.exe", root, 0x20)),
            ("DLL arguments", false, IsWindowsServiceAdmissionPath(svchost,
                @"C:\Windows\System32\hijack.dll -x", root, 0x20)),
            ("driver type", false, IsWindowsServiceAdmissionPath(svchost, goodDll, root, 1)),
            ("rundll32", false, IsWindowsServiceAdmissionPath(
                @"C:\Windows\System32\rundll32.exe payload.dll,X", null, root, 0x10)),
            ("dllhost", false, IsWindowsServiceAdmissionPath(
                @"C:\Windows\System32\dllhost.exe /Processid:123", null, root, 0x10))
        };
        foreach (var test in cases)
            if (test.Actual != test.Expected)
                throw new InvalidOperationException(
                    $"AI service module {test.Label}: expected={test.Expected}, actual={test.Actual}");
        return "AI_SERVICE_MODULE_ADMISSION_SMOKE_OK hostDllMandatory=true " +
               "injectionBlocked=true serviceTypes=true windowsWrites=0";
    }

    private bool IsWindowsOwnedServiceEntry(string name, bool requireFresh = false)
    {
        string cacheKey = "windows-owned|" + name;
        if (MayReuseProbeCache(requireFresh) &&
            _boolProbeCache.TryGetValue(cacheKey, out var cached) &&
            IsMonotonicProbeFresh(cached.CollectedStamp, Stopwatch.GetTimestamp(),
                Stopwatch.Frequency, TimeSpan.FromMinutes(10)))
            return cached.Value;

        bool owned = false;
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

    private static int ReadServiceStartType(string name)
    {
        var startRow = RustNativeCore.TryReadServiceRegistry(
            name, RustNativeCore.ServiceRegistryFields.Start);
        if (startRow?.Start is int nativeValue)
            return AiMaintenanceServiceStartPolicy.NormalizeStartValue(nativeValue);
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Services\" + name);
        if (key is null)
            return AiMaintenanceServiceStartPolicy.NormalizeStartValue(null);
        object? rawStart = RustNativeCore.TryReadDriverRegistryDword(key, "Start", out int nativeStart)
            ? nativeStart
            : key.GetValue("Start");
        return AiMaintenanceServiceStartPolicy.NormalizeStartValue(rawStart);
    }

    private static void WriteServiceStartType(string name, int value)
    {
        using RegistryKey? key = Registry.LocalMachine.OpenSubKey(
            @"SYSTEM\CurrentControlSet\Services\" + name, writable: true)
            ?? throw new InvalidOperationException("Nelze otevřít konfiguraci služby " + name);
        key.SetValue("Start", value, RegistryValueKind.DWord);
        int readback = Convert.ToInt32(key.GetValue("Start", -1));
        if (readback != value)
            throw new InvalidOperationException($"{name} nepotvrdil Start={value}.");
    }
}
