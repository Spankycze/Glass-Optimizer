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
    internal static IReadOnlyDictionary<string, ServiceControllerStatus>
        GetFastServiceStatusSnapshot(IReadOnlyList<string>? managedServices,
            ISet<string>? unreadableNames = null)
    {
        var requested = new List<string>(FastDemandServiceNames.Length + (managedServices?.Count ?? 0));
        requested.AddRange(FastDemandServiceNames);
        if (managedServices != null)
            requested.AddRange(managedServices);
        IReadOnlyDictionary<string, ServiceControllerStatus>? targeted =
            RustNativeCore.TryGetServiceStatuses(requested);
        if (targeted != null)
            return targeted;

        var states = new Dictionary<string, ServiceControllerStatus>(
            StringComparer.OrdinalIgnoreCase);
        var nativeSnapshot = RustNativeCore.TryGetServiceStatusSnapshot();

        void ReadStatus(
            Dictionary<string, ServiceControllerStatus> result, string name,
            ISet<string>? unreadableNames)
        {
            // Missing names still use the per-service path so absent and unreadable stay distinct.
            if (result.ContainsKey(name))
                return;
            if (nativeSnapshot != null && nativeSnapshot.TryGetValue(name, out ServiceControllerStatus snapshotStatus))
            {
                result[name] = snapshotStatus;
                return;
            }
            unreadableNames?.Add(name);
        }

        foreach (string name in FastDemandServiceNames)
            ReadStatus(states, name, unreadableNames);
        if (managedServices != null)
            foreach (string name in managedServices)
                ReadStatus(states, name, unreadableNames);
        return states;
    }

    private static IReadOnlyDictionary<string, ServiceControllerStatus> GetServiceStatusSnapshot(
        ISet<string>? unreadableNames = null)
    {
        return RustNativeCore.TryGetServiceStatusSnapshot() ??
            new Dictionary<string, ServiceControllerStatus>(StringComparer.OrdinalIgnoreCase);
    }

    private bool HasRunningDependents(ServiceController controller, string serviceName)
    {
        string cacheKey = "service-dependents|" + serviceName;
        if (_boolProbeCache.TryGetValue(cacheKey, out var cached) &&
            IsMonotonicProbeFresh(cached.CollectedStamp, Stopwatch.GetTimestamp(),
                Stopwatch.Frequency, TimeSpan.FromSeconds(30)))
            return cached.Value;

        // This cached result is observation-only. The write gate performs a
        // separate uncached query immediately before mutation.
        IReadOnlyList<ServiceControllerStatus>? statuses =
            RustNativeCore.TryGetServiceDependentsStatus(serviceName);
        // NativeCore returns SERVICE_ACTIVE dependents, including paused and
        // pending states. Any returned dependent is therefore a stop blocker.
        bool hasActiveDependents = statuses == null || statuses.Count > 0;

        StoreBoundedProbe(_boolProbeCache, cacheKey, hasActiveDependents, Stopwatch.GetTimestamp());
        return hasActiveDependents;
    }

    private static DriverRegistrySnapshot ReadDriverRegistrySnapshot(string name)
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

    // Path provenance is a conservative prerequisite, NOT proof of a
    // Microsoft signature. Final service mutation also checks SCM state,
    // live dependencies, service start, quiet workload and owned journal.
    // Never treat a Win32 .exe/.com as a kernel-driver image, or a .sys
    // image as a Win32 service binary. Both callers share path normalization,
    // but the last-write gate always requires the correct binary kind.
    internal static bool IsWindowsKernelDriverBinaryPath(
        string? commandLine, string? windowsDirectory) =>
        IsWindowsServiceBinaryPath(commandLine, windowsDirectory, kernelDriver: true);

    internal static bool IsWindowsServiceBinaryPath(
        string? commandLine, string? windowsDirectory, bool kernelDriver = false)
    {
        if (string.IsNullOrWhiteSpace(commandLine) ||
            string.IsNullOrWhiteSpace(windowsDirectory)) return false;
        string text = commandLine.Trim().Replace('/', '\\');
        string executable;
        bool hasArguments;
        if (text.StartsWith('"'))
        {
            int endQuote = text.IndexOf('"', 1);
            if (endQuote < 2) return false;
            executable = text.Substring(1, endQuote - 1);
            if (endQuote + 1 < text.Length && !char.IsWhiteSpace(text[endQuote + 1]))
                return false;
            hasArguments = endQuote + 1 < text.TrimEnd().Length;
        }
        else
        {
            int whitespace = text.IndexOfAny([' ', '\t', '\r', '\n']);
            executable = whitespace >= 0 ? text[..whitespace] : text;
            hasArguments = whitespace >= 0 && text[whitespace..].Length > 0;
        }
        if (executable.Length == 0 || executable.Contains('"') ||
            (kernelDriver && hasArguments) ||
            executable.Split('\\').Any(part => part is "." or ".."))
            return false;

        string windows = windowsDirectory.Trim().Replace('/', '\\').TrimEnd('\\');
        string prefix = windows + @"\System32\";
        string suffix;
        if (executable.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            suffix = executable[prefix.Length..];
        else if (executable.StartsWith(@"\SystemRoot\System32\", StringComparison.OrdinalIgnoreCase))
            suffix = executable[@"\SystemRoot\System32\".Length..];
        else if (executable.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase))
            suffix = executable[@"System32\".Length..];
        else return false;

        // Refuse drive streams, empty final filename and unexpected binaries.
        // A service that cannot be attributed safely is left untouched.
        if (suffix.Contains(':')) return false;
        string[] segments = suffix.Split('\\');
        if (segments.Any(static part => string.IsNullOrWhiteSpace(part)))
            return false;
        string filename = segments[^1];
        if (filename.Length < 5 || filename.EndsWith(' ')) return false;
        string extension = Path.GetExtension(filename);
        // Executables must be directly in System32; accepting arbitrary
        // System32 subfolders would classify untrusted Temp payloads as OS.
        if (segments.Length == 1)
            return !kernelDriver &&
                   (extension.Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
                    extension.Equals(".com", StringComparison.OrdinalIgnoreCase));
        // Optional kernel drivers must reside directly in System32\drivers,
        // and a Win32 service cannot pass with a driver .sys image.
        return kernelDriver && segments.Length == 2 &&
               segments[0].Equals("drivers", StringComparison.OrdinalIgnoreCase) &&
               extension.Equals(".sys", StringComparison.OrdinalIgnoreCase);
    }

    // Only own-process (0x10) and shared-process (0x20) Win32 services are
    // candidates. A kernel driver must use the separate driver-specific gate.
    internal static bool IsEligibleWin32ServiceType(int type) => type is 0x10 or 0x20;


}
