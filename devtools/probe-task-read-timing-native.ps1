# Timing half of the registration-read comparison: how long the tool path costs
# against the scheduler read that now answers the same verdict. Nothing here
# writes; both loops only query the one task the bridge addresses.
$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$dll = Join-Path $repo 'src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$dllLiteral = '"' + ($dll -replace '\\', '\\') + '"'
$name = '\SpankyhoOptimizer-HardwareTelemetryBridge'

$source = @'
using System;
using System.Runtime.InteropServices;

public static class TaskReadTimingCore
{
    private const string DllName = __DLL__;

    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_task_state(string name);

    public static int State(string name) { return spanky_get_task_state(name); }
}
'@
Add-Type -TypeDefinition $source.Replace('__DLL__', $dllLiteral) -Language CSharp -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null

function Invoke-ToolQuery([string] $taskName) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = 'schtasks.exe'
    $psi.Arguments = "/Query /TN `"$taskName`" /FO LIST"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    $stdout = $p.StandardOutput.ReadToEnd()
    $stderr = $p.StandardError.ReadToEnd()
    $p.WaitForExit()
    return $p.ExitCode
}

$null = Invoke-ToolQuery $name
$null = [TaskReadTimingCore]::State($name)

$toolTicks = [System.Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt 10; $i++) { $null = Invoke-ToolQuery $name }
$toolTicks.Stop()
$nativeTicks = [System.Diagnostics.Stopwatch]::StartNew()
for ($i = 0; $i -lt 10; $i++) { $null = [TaskReadTimingCore]::State($name) }
$nativeTicks.Stop()

$toolMs = [Math]::Round($toolTicks.Elapsed.TotalMilliseconds / 10, 2)
$nativeMs = [Math]::Round($nativeTicks.Elapsed.TotalMilliseconds / 10, 2)
Write-Output ("TASK_READ_TIMING toolMs={0} nativeMs={1} ratio={2}" -f `
    $toolMs, $nativeMs, [Math]::Round($toolMs / $nativeMs, 2))
