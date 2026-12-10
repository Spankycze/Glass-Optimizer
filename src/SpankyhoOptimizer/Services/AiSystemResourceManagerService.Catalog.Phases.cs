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

    internal static bool IsWindowsServiceBinaryPathPhase(string? windowsDirectory, bool kernelDriver, string executable)
    {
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
}
