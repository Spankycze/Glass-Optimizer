$ErrorActionPreference = 'Stop'
$root = 'C:\ProgramData\SpankyhoOptimizer'
$files = 'performance.log','perf.log','ui.log','optimizer.log','hardware.log','network.log','tasks.log','services.log','overview.log','regression.log','navigation.log','profile.log'
$rx = [regex]'(?<marker>[A-Z][A-Z0-9_]{5,})(?<rest>[^\r\n]*)'
$agg = @{}
foreach ($f in $files) {
    $p = Join-Path $root $f
    if (-not (Test-Path $p)) { continue }
    foreach ($line in [IO.File]::ReadLines($p)) {
        $m = $rx.Match($line)
        if (-not $m.Success) { continue }
        $marker = $m.Groups['marker'].Value
        $nums = [regex]::Matches($m.Groups['rest'].Value, '(?<key>[A-Za-z][A-Za-z0-9]*Ms|ms|elapsedMs|totalMs)=(?<val>\d+)')
        if ($nums.Count -eq 0) { continue }
        foreach ($n in $nums) {
            $key = $marker
            $v = [double]$n.Groups['val'].Value
            if (-not $agg.ContainsKey($key)) { $agg[$key] = [System.Collections.Generic.List[double]]::new() }
            $agg[$key].Add($v)
        }
    }
}
$rows = foreach ($k in $agg.Keys) {
    $l = $agg[$k]
    $l.Sort()
    $p90 = $l[[int][Math]::Min($l.Count - 1, [Math]::Floor($l.Count * 0.9))]
    [pscustomobject]@{ Marker = $k; N = $l.Count; MedianMs = [math]::Round($l[[int]($l.Count/2)],1); P90Ms = [math]::Round($p90,1); Weight = [math]::Round($p90 * $l.Count / 1000, 1) }
}
$rows | Sort-Object Weight -Descending | Select-Object -First 25 | Format-Table -AutoSize | Out-String -Width 120
