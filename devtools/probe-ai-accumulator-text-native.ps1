$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$root = 'V:\ChatGPT Projects\Spankyho Optimizer'
$coreDll = Join-Path $root 'src\SpankyhoOptimizer\bin\Release\net11.0-windows10.0.26100.0\win-x64\SpankyhoOptimizer.Core.dll'
if (-not (Test-Path $coreDll)) { throw "CHYBI CORE DLL: $coreDll" }

Add-Type -Language CSharp -ReferencedAssemblies @('netstandard','System.Runtime','System.Private.CoreLib','System.Collections','System.Runtime.Extensions') @"
using System;
using System.Reflection;
public static class AccCheck
{
    public static Assembly Core;
    static Type Facade;
    static object Handle;
    static MethodInfo Mi(string name)
    {
        if (Facade == null) Facade = Core.GetType("SpankyhoOptimizer.Services.RustNativeCore", true);
        return Facade.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
    }
    public static string Run(out bool ok)
    {
        ok = false;
        Handle = Mi("CreateAiCandidateAccumulator").Invoke(null, null);
        if (Handle == null) return " accumulator=null";
        MethodInfo add = Mi("TryAddAiCandidateProcess");
        // pid, name, cpu, observed
        add.Invoke(null, new object[] { Handle, 11, "Zebra", 5.0d, true });
        add.Invoke(null, new object[] { Handle, 12, "apple", 3.0d, true });
        add.Invoke(null, new object[] { Handle, 13, "ZEBRA", 2.0d, true });
        add.Invoke(null, new object[] { Handle, 14, "ghost", 9.0d, false });
        add.Invoke(null, new object[] { Handle, 15, "tiny", 0.01d, true });
        MethodInfo total = Mi("TryGetAiCandidateTotal");
        object[] tArgs = new object[] { Handle, double.NaN };
        if (!(bool)total.Invoke(null, tArgs)) return " total selhal";
        MethodInfo comp = Mi("TryGetAiCandidateComponents");
        object[] cArgs = new object[] { Handle, null };
        bool read = (bool)comp.Invoke(null, cArgs);
        ok = read;
        return "total=" + Convert.ToString(tArgs[1], System.Globalization.CultureInfo.InvariantCulture) +
            " read=" + read + " components=" + Convert.ToString(cArgs[1], System.Globalization.CultureInfo.InvariantCulture);
    }
}
"@
[AccCheck]::Core = [System.Reflection.Assembly]::LoadFrom($coreDll)
$ok = $false
$report = [AccCheck]::Run([ref]$ok)
Write-Output ("ACCUMULATOR" + $report)
$expectedTotal = '19.01'
$expectedComponents = 'Zebra|apple'
$pass = $ok -and $report.Contains('components=' + $expectedComponents) -and $report.Contains('total=' + $expectedTotal)
Write-Output ("ACCUMULATOR ocekavano total=$expectedTotal components=$expectedComponents -> " + $(if ($pass) { 'SHODA' } else { 'ODCHYLKA' }))
if (-not $pass) { exit 1 }
