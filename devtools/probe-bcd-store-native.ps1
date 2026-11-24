param([switch]$Quiet)
$ErrorActionPreference = 'Stop'

# `bcdedit /enum {current}` is the last primary read that runs as a child
# process, and every caller of it wants one thing: whether a named boot setting
# still exists. The core answers from the store hive, so parity means the exact
# name-to-spelling pairing the tool prints, compared byte-for-byte, plus the
# count of rows each side produced on its own. The ratio is recorded because the
# whole point of the move is that no process starts.
$dll = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$out = Join-Path $env:LOCALAPPDATA 'Temp\bcdstore-probe.txt'
$lines = [Collections.Generic.List[string]]::new()

function Flush-Log {
    [System.IO.File]::WriteAllLines($out, $lines)
}

try {
    Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class BcdStoreProbe
{
    private const string Dll = @"$dll";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern IntPtr spanky_get_bcd_current_rows_utf8(IntPtr buffer, IntPtr capacity);

    public static string[] Rows(out long code, out double ms, out int bytes)
    {
        Stopwatch sw = Stopwatch.StartNew();
        long required = spanky_get_bcd_current_rows_utf8(IntPtr.Zero, IntPtr.Zero).ToInt64();
        if (required <= 0)
        {
            code = required;
            ms = sw.Elapsed.TotalMilliseconds;
            bytes = 0;
            return Array.Empty<string>();
        }
        IntPtr buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            long written = spanky_get_bcd_current_rows_utf8(buffer, new IntPtr(required)).ToInt64();
            code = written;
            ms = sw.Elapsed.TotalMilliseconds;
            bytes = written > 0 ? (int)written : 0;
            if (written <= 0) return Array.Empty<string>();
            byte[] payload = new byte[written];
            Marshal.Copy(buffer, payload, 0, (int)written);
            string text = Encoding.UTF8.GetString(payload, 0, payload.Length - 1);
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
"@

    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    $elevated = (New-Object Security.Principal.WindowsPrincipal($identity)).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
    $lines.Add("Elevated=$elevated")
    $lines.Add("Abi=0x$('{0:X8}' -f [BcdStoreProbe]::spanky_native_version())")

    $code = [long]0
    $ms = 0.0
    $bytes = 0
    # Repeat so the cold first walk of the hive does not stand in for the answer
    # an already running application gets.
    for ($i = 0; $i -lt 10; $i++) {
        $rows = [BcdStoreProbe]::Rows([ref]$code, [ref]$ms, [ref]$bytes)
    }
    $lines.Add("Native code=$code rows=$($rows.Count) bytes=$bytes ms=$([math]::Round($ms,3))")
    $native = @{}
    foreach ($row in $rows) {
        $parts = $row.Split("`t")
        if ($parts.Count -ne 2) { $lines.Add("BADROW [$row]"); continue }
        $native[$parts[0]] = $parts[1]
        $lines.Add("N $($parts[0])=$($parts[1])")
    }

    $sw = [Diagnostics.Stopwatch]::StartNew()
    $tool = & bcdedit.exe '/enum' '{current}' 2>&1 | Out-String
    $sw.Stop()
    $toolMs = $sw.Elapsed.TotalMilliseconds
    $lines.Add("Tool ms=$([math]::Round($toolMs,1))")
    $lines.Add("RAW[" + ((($tool -split "`r?`n") | Select-Object -First 4) -join ' // ') + "]")
    $toolNames = @{}
    # The tool prints `name` at column zero and pads the value to column 24, so
    # a name longer than the pad separates from its value by a single space. The
    # setting names are lowercase; the two header lines are not, and a
    # multi-valued setting continues on an indented line, which the port does not
    # answer for and this parser therefore ignores.
    foreach ($line in ($tool -split "`r?`n")) {
        if ($line -match '^([a-z][a-z0-9]*|custom:[0-9a-f]+)\s+(\S.*)$') {
            $toolNames[$Matches[1]] = $Matches[2].Trim()
        }
    }
    $lines.Add("Tool lines=$($toolNames.Count)")
    foreach ($key in ($toolNames.Keys | Sort-Object)) { $lines.Add("T $key=$($toolNames[$key])") }

    $compared = 0
    $diffs = 0
    foreach ($key in ($native.Keys | Sort-Object)) {
        if (-not $toolNames.ContainsKey($key)) { continue }
        $compared++
        if ($native[$key] -cne $toolNames[$key]) {
            $diffs++
            $lines.Add("DIFF $key native=[$($native[$key])] tool=[$($toolNames[$key])]")
        }
        else { $lines.Add("PAIR $key=$($native[$key])") }
    }
    $onlyTool = @(foreach ($key in $toolNames.Keys) { if (-not $native.ContainsKey($key)) { "$key=$($toolNames[$key])" } })
    $onlyNative = @(foreach ($key in $native.Keys) { if (-not $toolNames.ContainsKey($key)) { "$key=$($native[$key])" } })

    $lines.Add("RESULT pairs=$compared diffs=$diffs onlyTool=$($onlyTool.Count) onlyNative=$($onlyNative.Count)")
    $lines.Add("RATIO = $([math]::Round($toolMs / [math]::Max($ms, 0.000001), 1))x")
    foreach ($item in ($onlyTool | Sort-Object)) { $lines.Add("TOOLONLY $item") }
    foreach ($item in ($onlyNative | Sort-Object)) { $lines.Add("NATIVEONLY $item") }
}
catch {
    $lines.Add("FAIL $($_.Exception.Message)")
    $lines.Add("AT $($_.InvocationInfo.PositionMessage)")
}

foreach ($line in $lines) { Write-Output $line }
Flush-Log
if (-not $Quiet) { "DONE $out" }
