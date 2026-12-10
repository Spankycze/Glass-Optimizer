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
        return RunServiceModuleAdmissionSmokePhase(root, svchost, normal, goodDll);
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
        return IsWindowsOwnedServiceEntryPhase(name, cacheKey, owned);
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