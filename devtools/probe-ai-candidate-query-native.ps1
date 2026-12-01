# Dávka 127: ověří, že ztenčený spanky_ai_candidate_query (bez op=2 a bez
# třetího řetězce) pořád vrací stejné verdikty jako před změnou a op=2 už
# zvrátí na -1 (= žádná evidence, nikdy povolení kandidáta přijmout).
$ErrorActionPreference = 'Stop'
$dll = Join-Path $PSScriptRoot '..\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll'
$dllCs = '"' + ((Resolve-Path $dll).Path).Replace('\', '\\') + '"'
Add-Type -Language CSharp @"
using System.Runtime.InteropServices;
public static class CandidateQueryProbe {
  [DllImport($dllCs, CallingConvention = CallingConvention.Cdecl)]
  public static extern uint spanky_native_version();
  [DllImport($dllCs, CallingConvention = CallingConvention.Cdecl)]
  public static extern int spanky_ai_candidate_query(uint op,
    [MarshalAs(UnmanagedType.LPWStr)] string first, uint firstLength,
    [MarshalAs(UnmanagedType.LPWStr)] string second, uint secondLength);
}
"@ | Out-Null

$version = [CandidateQueryProbe]::spanky_native_version()
if ($version -lt 0x000D8100) {
    throw "ABI $('{0:X8}' -f $version) lacks the slimmed candidate query (needs >= 0x000D8100)."
}

function Invoke-Query([uint32]$op, [string]$first, [string]$second) {
    $fl = if ($null -eq $first) { 0 } else { $first.Length }
    $sl = if ($null -eq $second) { 0 } else { $second.Length }
    return [CandidateQueryProbe]::spanky_ai_candidate_query($op, $first, $fl, $second, $sl)
}

# (op, first, second, očekávaný verdikt) — hodnoty vycházejí z candidate_group/observed
$cases = @(
    @(0, 'perf.synthetic',  $null,                       1),
    @(0, 'sys.inventory',   $null,                       1),
    @(0, 'unknown.tweak',   $null,                       0),
    @(1, 'sys.gamedvr',     'anything',                  1),
    @(1, 'unknown.tweak',   'explorer',                  2),
    @(1, 'perf.synthetic',  'explorer',                  0),
    @(1, 'sys.inventory',   'explorer',                  3),
    @(1, 'sys.inventory',   'CompatTelRunner.exe',       0),
    @(1, 'ui.thumbcache',   'notepad',                   4),
    @(1, 'ui.searchfeed',   'notepad',                   5),
    @(1, 'ui.startrecommend', 'notepad',                 6),
    @(3, 'explorer',        $null,                       1),
    @(3, 'CompatTelRunner.exe', $null,                  1),
    @(3, 'notepad',         $null,                       0),
    @(2, 'components',      'explorer',                 -1),
    @(4, 'perf.synthetic',  $null,                      -1)
)

$mismatch = 0
foreach ($case in $cases) {
    $actual = Invoke-Query ([uint32]$case[0]) $case[1] $case[2]
    $mark = if ($actual -eq $case[3]) { 'OK  ' } else { $mismatch++; 'CHYBA' }
    Write-Output ("{0} op={1} first='{2}' second='{3}' -> {4} (ocekavano {5})" -f `
        $mark, $case[0], $case[1], $case[2], $actual, $case[3])
}
if ($mismatch -ne 0) { throw "$mismatch verdiktu nesedí." }

# Dlouhé vstupy musí zůstat odmítnuté: limit prvního řetězce je 256 pro op 0/1.
if ((Invoke-Query 0 ('x' * 257) $null) -ne -1) { throw 'Dlouhy id nesmi projet.' }
Write-Output ("CANDIDATE_QUERY_ABI_OK version={0:X8} cases={1} mismatches=0 removedOp2=-1" -f `
    $version, $cases.Count)
