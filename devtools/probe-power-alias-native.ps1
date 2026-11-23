param([int]$Repeat = 200)
$ErrorActionPreference = 'Stop'

# The alias map is what decides whether a power read or write can be answered by
# the native API at all, so the child process sat on the path of every plan
# apply. The rows are powercfg's own compiled table, so parity means the exact
# symbol-to-GUID pairing, compared twice: once case-insensitively as the app
# resolves it and once byte-for-byte as the managed map stores it.
$dllPath = 'V:\ChatGPT Projects\Spankyho Optimizer\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'

Add-Type -Language CSharp -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
using System.Text;

public static class PowerAliasProbe
{
    private const string Dll = @"$dllPath";

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern uint spanky_native_version();

    [DllImport(Dll, CallingConvention = CallingConvention.Cdecl)]
    public static extern nint spanky_get_power_alias_rows_utf8(IntPtr buffer, nint capacity);

    public static nint Required() => spanky_get_power_alias_rows_utf8(IntPtr.Zero, 0);

    public static nint ReadWithCapacity(nint capacity)
    {
        IntPtr buffer = Marshal.AllocHGlobal((int)capacity);
        try { return spanky_get_power_alias_rows_utf8(buffer, capacity); }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    public static string[] Rows()
    {
        nint required = Required();
        if (required <= 0) return Array.Empty<string>();
        IntPtr buffer = Marshal.AllocHGlobal((int)required);
        try
        {
            nint written = spanky_get_power_alias_rows_utf8(buffer, required);
            if (written <= 0) return Array.Empty<string>();
            byte[] bytes = new byte[(int)written];
            Marshal.Copy(buffer, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes)
                .Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }
}
"@

function Get-ToolAliasMap {
    $text = @(& powercfg.exe /aliases 2>&1)
    $exit = $LASTEXITCODE
    if ($exit -ne 0) { throw "powercfg /aliases exited $exit" }
    $map = [System.Collections.Hashtable]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($line in $text) {
        $match = [Regex]::Match($line, '^\s*([0-9a-fA-F-]{36})\s+([A-Za-z0-9_]+)\s*$')
        if ($match.Success) { $map[$match.Groups[2].Value] = $match.Groups[1].Value }
    }
    return $map
}

$abi = [PowerAliasProbe]::spanky_native_version()
$required = [PowerAliasProbe]::Required()
$rows = [PowerAliasProbe]::Rows()
Write-Output ("ABI=0x{0:X8} required={1} rows={2}" -f $abi, $required, $rows.Count)

# The export must refuse a buffer one byte short with the size it needs, so a
# managed reader can grow and retry instead of accepting a truncated table.
$short = [PowerAliasProbe]::ReadWithCapacity($required - 1)
Write-Output ("CAPACITY_GATE short={0} want={1}" -f $short, (-$required))

$native = [System.Collections.Hashtable]::new([StringComparer]::OrdinalIgnoreCase)
foreach ($row in $rows) {
    $cells = $row.Split("`t")
    if ($cells.Length -ne 2) { throw "row without two cells: $row" }
    $native[$cells[0]] = $cells[1]
}

$tool = Get-ToolAliasMap
Write-Output ("toolAliases={0} nativeAliases={1}" -f $tool.Count, $native.Count)

$differences = New-Object System.Collections.Generic.List[string]
$caseOnly = 0
foreach ($key in $tool.Keys) {
    if (-not $native.ContainsKey($key)) { [void]$differences.Add("MISSING $key tool=$($tool[$key])"); continue }
    if ($native[$key] -cne $tool[$key]) {
        if (([string]$native[$key]).ToLowerInvariant() -eq ([string]$tool[$key]).ToLowerInvariant()) { $caseOnly++ }
        else { [void]$differences.Add("GUID $key tool=$($tool[$key]) native=$($native[$key])") }
    }
}
foreach ($key in $native.Keys) {
    if (-not $tool.ContainsKey($key)) { [void]$differences.Add("EXTRA $key native=$($native[$key])") }
}
Write-Output ("PARITY checked={0} differences={1} caseOnly={2}" -f $tool.Count, $differences.Count, $caseOnly)
foreach ($difference in $differences) { Write-Output ("DIFF " + $difference) }

# Every token the app resolves through the map must resolve the same way on
# both paths, including the ones deliberately left unresolved.
$tokens = @('SCHEME_BALANCED', 'SCHEME_MAX', 'SCHEME_MIN', 'SUB_DISK', 'SUB_VIDEO',
    'SUB_SLEEP', 'SUB_PROCESSOR', 'DISKIDLE', 'VIDEOIDLE', 'STANDBYIDLE',
    'HIBERNATEIDLE', 'PROCTHROTTLEMAX', 'PROCTHROTTLEMIN', 'SCHEME_CURRENT', 'NOT_A_TOKEN')
$tokenFailures = 0
foreach ($token in $tokens) {
    $a = if ($tool.ContainsKey($token)) { [Guid]::Parse($tool[$token]).ToString('D') } else { $token }
    $b = if ($native.ContainsKey($token)) { [Guid]::Parse($native[$token]).ToString('D') } else { $token }
    if ($a -ne $b) { $tokenFailures++; Write-Output ("TOKEN_DIFF $token tool=$a native=$b") }
}
Write-Output ("TOKEN_RESOLUTION tokens={0} failures={1}" -f $tokens.Count, $tokenFailures)

# Timing: the tool is one process launch plus text parsing; the native call is
# a memcpy of a static table. The managed reader repeats the same call the app
# makes after its cache is cold.
$toolMs = 0.0
for ($i = 0; $i -lt 5; $i++) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    [void](Get-ToolAliasMap)
    $sw.Stop()
    $toolMs += $sw.Elapsed.TotalMilliseconds
}
$toolMs = $toolMs / 5

$nativeMs = 0.0
for ($warm = 0; $warm -lt 3; $warm++) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    for ($i = 0; $i -lt $Repeat; $i++) { [void][PowerAliasProbe]::Rows() }
    $sw.Stop()
    $nativeMs = $sw.Elapsed.TotalMilliseconds
}
$perCallTool = $toolMs
$perCallNative = $nativeMs / $Repeat * 1000.0
Write-Output ("TIMING tool={0:N1} ms native={1:N3} us speedup={2:N1}x repeats={3}" -f `
    $perCallTool, $perCallNative, ($perCallTool * 1000.0 / $perCallNative), $Repeat)

if ($differences.Count -gt 0 -or $tokenFailures -gt 0 -or $short -ne (-$required)) {
    Write-Output 'PROBE_FAILED'
    exit 1
}
Write-Output 'PROBE_OK'
