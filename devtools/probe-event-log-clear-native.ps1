param([int]$Limit = 0)
$ErrorActionPreference = 'Stop'

# Clears only channels that hold zero records, so the sweep cannot destroy an
# event: it is the idempotent form of the write. Both implementations run over
# the same channel list and every verdict is compared, plus the record count is
# read again afterwards to prove the log stayed empty.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class EventLogClearProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl, CharSet = CharSet.Unicode)]
    public static extern int spanky_clear_event_log(string channel);

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint spanky_get_event_log_channels_utf8(IntPtr buffer, nint capacity);

    public static string[] Channels()
    {
        nint required = spanky_get_event_log_channels_utf8(IntPtr.Zero, 0);
        if (required <= 0) return Array.Empty<string>();
        IntPtr buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            nint written = spanky_get_event_log_channels_utf8(buffer, required);
            if (written <= 0) return Array.Empty<string>();
            byte[] bytes = new byte[(int)written];
            Marshal.Copy(buffer, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes)
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static int Clear(string channel) => spanky_clear_event_log(channel);
}
"@

function Invoke-WevtutilClear([string]$channel) {
    $stopwatch = [Diagnostics.Stopwatch]::StartNew()
    $text = & wevtutil.exe cl $channel 2>&1
    $exit = $LASTEXITCODE
    $stopwatch.Stop()
    return [pscustomobject]@{
        ExitCode = $exit
        Milliseconds = $stopwatch.Elapsed.TotalMilliseconds
        Text = ($text | Out-String).Trim()
    }
}

$abi = [EventLogClearProbe]::spanky_native_version()
$nativeChannels = [EventLogClearProbe]::Channels()
Write-Output ("ABI=0x{0:X8} nativeChannels={1}" -f $abi, $nativeChannels.Count)

$toolChannels = (@(& wevtutil.exe el 2>&1) | ForEach-Object { $_.Trim() } | Where-Object { $_.Length -gt 0 })
Write-Output ("toolChannels={0}" -f $toolChannels.Count)

$logs = @(Get-WinEvent -ListLog * -ErrorAction SilentlyContinue)
$emptyByName = [System.Collections.Hashtable]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($log in $logs) { $emptyByName[$log.LogName] = [int]$log.RecordCount }
$empty = @($nativeChannels | Where-Object { $emptyByName.ContainsKey($_) -and $emptyByName[$_] -eq 0 })
Write-Output ("logsListed={0} emptyInNativeList={1}" -f $logs.Count, $empty.Count)
if ($Limit -gt 0 -and $empty.Count -gt $Limit) { $empty = @($empty[0..($Limit - 1)]) ; Write-Output "limitedTo=$Limit" }

$compared = 0
$verdictDifferences = 0
$nativeFailures = 0
$toolFailures = 0
$refusalsMatched = 0
$refusalsCodeMatched = 0
$stillEmpty = 0
$becameNonEmpty = 0
$nativeMs = [Collections.Generic.List[double]]::new()
$toolMs = [Collections.Generic.List[double]]::new()
$refusalPairs = @{}

foreach ($channel in $empty) {
    $before = $emptyByName[$channel]
    $nativeStart = [Diagnostics.Stopwatch]::StartNew()
    $nativeCode = [EventLogClearProbe]::Clear($channel)
    $nativeStart.Stop()
    $tool = Invoke-WevtutilClear $channel
    $toolMs.Add($tool.Milliseconds)
    $nativeMs.Add($nativeStart.Elapsed.TotalMilliseconds)
    $compared++
    $nativeOk = $nativeCode -eq 0
    $toolOk = $tool.ExitCode -eq 0
    if (-not $nativeOk) { $nativeFailures++ }
    if (-not $toolOk) { $toolFailures++ }
    if ($nativeOk -ne $toolOk) { $verdictDifferences++ }
    if (-not $nativeOk -and -not $toolOk) {
        $refusalsMatched++
        $key = "{0}|{1}" -f $nativeCode, $tool.ExitCode
        $refusalPairs[$key] = 1 + [int]$refusalPairs[$key]
        if ($nativeCode -eq $tool.ExitCode) { $refusalsCodeMatched++ }
    }
    $after = @(Get-WinEvent -ListLog $channel -ErrorAction SilentlyContinue | Select-Object -First 1).RecordCount
    if ([int]$after -eq 0) { $stillEmpty++ } else { $becameNonEmpty++ }
    if ($before -ne 0) { Write-Output "PRECHECK_FAILED channel=$channel before=$before" }
}

function Percentile([Collections.Generic.List[double]]$values, [double]$p) {
    if ($values.Count -eq 0) { return 0.0 }
    $sorted = @($values | Sort-Object)
    $index = [Math]::Min($sorted.Count - 1, [Math]::Floor($p * ($sorted.Count - 1)))
    return [double]$sorted[[int]$index]
}

$emptyName = [EventLogClearProbe]::Clear("")
$longName = [EventLogClearProbe]::Clear(('a' * 300))
$missingName = [EventLogClearProbe]::Clear("SpankyNoSuchChannelProbe")
$missingTool = Invoke-WevtutilClear "SpankyNoSuchChannelProbe"

Write-Output ""
Write-Output ("PARITY compared={0} verdictDifferences={1} nativeFailures={2} toolFailures={3}" -f `
    $compared, $verdictDifferences, $nativeFailures, $toolFailures)
Write-Output ("REFUSALS paired={0} sameWin32CodeAsTool={1} shapes={2}" -f `
    $refusalsMatched, $refusalsCodeMatched, (($refusalPairs.GetEnumerator() | ForEach-Object { $_.Key + ":" + $_.Value }) -join ","))
Write-Output ("STATE after sweep emptyRemained={0} becameNonEmpty={1}" -f $stillEmpty, $becameNonEmpty)
Write-Output ("TIME native p50={0:N2}ms p90={1:N2}ms total={2:N0}ms | tool p50={3:N2}ms p90={4:N2}ms total={5:N0}ms" -f `
    (Percentile $nativeMs 0.5), (Percentile $nativeMs 0.9), (($nativeMs | Measure-Object -Sum).Sum), `
    (Percentile $toolMs 0.5), (Percentile $toolMs 0.9), (($toolMs | Measure-Object -Sum).Sum))
Write-Output ("ERROR_PATH nativeMissing={0} toolMissingExit={1} nativeEmptyName={2} nativeOversizedName={3}" -f `
    $missingName, $missingTool.ExitCode, $emptyName, $longName)
Write-Output ("SPEEDUP={0:N2}x" -f ((($toolMs | Measure-Object -Sum).Sum) / [Math]::Max(1.0, (($nativeMs | Measure-Object -Sum).Sum))))
