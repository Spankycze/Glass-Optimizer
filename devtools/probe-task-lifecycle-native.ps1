# Differential probe for the scheduled-task registration read.
#
# The hardware telemetry bridge verifies a privileged SYSTEM task by launching
# `schtasks.exe /Query /TN <name> /FO LIST` and treating exit code 0 as
# "registration is verifiable". NativeCore already answers the same question
# with `ITaskFolder::GetTask` through `spanky_get_task_state`, which three other
# services use. This probe compares the two over real task names, read-only:
# nothing here registers, enables, ends, runs or deletes a task.
#
# Verdict shape of the export: bit0 registered, bit1 enabled, -1 means the core
# had no answer at all (no scheduler connection, refused folder, oversized or
# empty name). The caller must keep its tool path on -1.
#
# The comparison has to run with the same rights the production call site has:
# `EnsureRegisteredCore` only runs when `IsCurrentProcessElevated()` is true, so
# an unelevated probe would measure a refused read where the app sees a task.
# Run it elevated; the script refuses to report parity otherwise.

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$dll = Join-Path $repo 'src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
if (-not (Test-Path $dll)) { throw "Spanky.NativeCore.dll not found at $dll" }
$dllLiteral = '"' + ($dll -replace '\\', '\\') + '"'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$token = [Security.Principal.WindowsPrincipal]::new($identity)
$elevated = $token.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)

# Names the production call site addresses, a spread of ordinary registrations,
# and argument shapes the export bounds reject. A rejected argument must arrive
# as -1 (no verdict), never as "absent", or a wired caller would close its gate
# on a name the scheduler was never asked about.
$names = [System.Collections.Generic.List[string]]::new()
# Real task names with a name the scheduler never saw, used only to sample the
# absent verdict; nothing here is written.
$perturbed = [System.Collections.Generic.List[string]]::new()
$names.Add('SpankyhoOptimizer-Probe-Absent-0')
$names.Add('\SpankyhoOptimizer-Probe-Absent-1')
$names.Add('\Microsoft\Windows\Shell\SpankyhoOptimizer-Probe-Absent-2')
$names.Add('')
$names.Add('   ')
$names.Add(('#' * 300))
$names.Add('\Microsoft\Windows')
$names.Add('Microsoft\Windows\Shell')

foreach ($special in @('\SpankyhoOptimizer-HardwareTelemetryBridge',
                       '\SpankyhoOptimizer-PowerPlanGuard',
                       '\SpankyhoOptimizer-FanAgent',
                       '\Microsoft\Windows\Shell\Discovery')) {
    $names.Add($special)
}

$source = @'
using System;
using System.Runtime.InteropServices;

public static class TaskLifecycleProbeCore
{
    private const string DllName = __DLL__;

    // CharSet has to match the production declaration in RustNativeCore: the
    // core reads UTF-16, so the default ANSI marshalling would hand it a
    // garbage name and every verdict would arrive as -1.
    [DllImport(DllName, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    private static extern int spanky_get_task_state(string name);

    public static int State(string name) { return spanky_get_task_state(name); }
}
'@
Add-Type -TypeDefinition $source.Replace('__DLL__', $dllLiteral) -Language CSharp -WarningAction SilentlyContinue -ErrorAction Stop | Out-Null

if ($elevated) {
    foreach ($task in Get-ScheduledTask -ErrorAction SilentlyContinue) {
        if ($names.Count -ge 40) { break }
        $folder = $task.TaskPath.TrimEnd('\')
        $full = $folder + '\' + $task.TaskName
        $names.Add($full)
        # The scheduler has certainly never registered this one, but its folder
        # exists, so the read reaches the task lookup instead of the folder
        # open. This is the absent sample the synthetic root-level names do not
        # provide, and absence is the verdict the wiring gate depends on.
        if ($perturbed.Count -lt 8) {
            $spoof = $folder + '\SpankyhoProbe-Absent-' + $task.TaskName
            $perturbed.Add($spoof)
            $names.Add($spoof)
        }
    }
}

$toolExit = @{}
foreach ($name in $names) {
    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = 'schtasks.exe'
    $psi.Arguments = "/Query /TN `"$name`" /FO LIST"
    $psi.UseShellExecute = $false
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $exit = 1
    try {
        $p = [System.Diagnostics.Process]::Start($psi)
        if (-not $p.WaitForExit(20000)) { $p.Kill(); $p.WaitForExit(2000) }
        $exit = $p.ExitCode
    } catch { $exit = 1 }
    $toolExit[$name] = $exit
}

$reported = [System.Collections.Generic.List[string]]::new()
$compared = 0
$differences = 0
$refused = 0
$absentAgreed = 0
$registeredAgreed = 0
foreach ($name in $names) {
    $flags = [TaskLifecycleProbeCore]::State($name)
    $toolSaysRegistered = ($toolExit[$name] -eq 0)
    if ($flags -lt 0) {
        $refused++
        continue
    }
    $nativeSaysRegistered = (($flags -band 1) -ne 0)
    $compared++
    if ($nativeSaysRegistered -eq $toolSaysRegistered) {
        if ($nativeSaysRegistered) { $registeredAgreed++ } else { $absentAgreed++ }
    } else {
        $differences++
        if ($reported.Count -lt 12) {
            $shown = if ($name.Length -gt 120) { $name.Substring(0, 120) + '...' } else { $name }
            $reported.Add("name='$shown' toolExit=$($toolExit[$name]) nativeFlags=$flags")
        }
    }
}

foreach ($line in $reported) { Write-Output "DIFFERENCE: $line" }

# The verdict that the wiring depends on is "this name is absent", so it is
# counted on its own instead of hiding inside the agreement totals.
$absentSamples = 0
$absentAgreed = 0
$absentNoVerdict = 0
foreach ($name in $perturbed) {
    $absentSamples++
    $flags = [TaskLifecycleProbeCore]::State($name)
    if ($flags -lt 0) { $absentNoVerdict++; continue }
    if ((($flags -band 1) -eq 0) -and ($toolExit[$name] -ne 0)) { $absentAgreed++ }
}

$refusedShown = 0
foreach ($name in $names) {
    if ($refusedShown -ge 6) { break }
    if ([TaskLifecycleProbeCore]::State($name) -ge 0) { continue }
    $shown = if ($name.Length -gt 70) { $name.Substring(0, 70) + '...' } else { $name }
    Write-Output ("NOVERDICT name='$shown' toolExit={0}" -f $toolExit[$name])
    $refusedShown++
}

Write-Output ("ABSENT samples={0} agreed={1} noVerdict={2}" -f $absentSamples, $absentAgreed, $absentNoVerdict)
Write-Output ("TASK_READ elevated={0} names={1} compared={2} registeredAgreed={3} absentAgreed={4} differences={5} noVerdict={6}" -f `
    $elevated, $names.Count, $compared, $registeredAgreed, $absentAgreed, $differences, $refused)

$bridge = '\SpankyhoOptimizer-HardwareTelemetryBridge'
Write-Output ("BRIDGE_READ toolExit={0} nativeFlags={1}" -f $toolExit[$bridge], [TaskLifecycleProbeCore]::State($bridge))

if (-not $elevated) { throw 'run elevated: the production gate only closes with the same rights' }
if ($differences -ne 0) { throw 'task registration read differs from the tool' }
if ($absentAgreed -lt 4) { throw "absent verdict not proven against the tool: $absentAgreed/$absentSamples" }
if ($compared -lt 12) { throw "probe compared too few names to prove parity: $compared" }
Write-Output 'PROBE_TASK_LIFECYCLE_OK'
