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

    internal static string RunServiceModuleAdmissionSmokePhase(string root, string svchost, string normal, string goodDll)
    {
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
}
