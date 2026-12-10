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

    internal static bool IsWindowsServiceDllPathPhase(string? windowsDirectory, string path)
    {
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
}
