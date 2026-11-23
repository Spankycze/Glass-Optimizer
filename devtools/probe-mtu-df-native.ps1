# Dávka 76 důkaz: MTU active set + DF echo, nativní cesta vs. netsh/ping.exe.
# Spouštět zvýšeně (SetIpInterfaceEntry i netsh nastavují MTU) a jen s idempotentním
# zápisem: nastavuje se hodnota, kterou už rozhraní má, takže síť zůstává stejná.
param([string]$LogPath = "$PSScriptRoot\..\artifacts\mtu-df-native.log")

$ErrorActionPreference = 'Stop'
$dll = (Resolve-Path (Join-Path $PSScriptRoot '..\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll')).Path
$lines = New-Object System.Collections.Generic.List[string]
function Say([string]$text) { $lines.Add($text) }

$source = @'
using System.Runtime.InteropServices;
public static class NetNative
{
    [DllImport("__DLL__", CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_try_get_interface_mtus(uint interfaceIndex, ushort family, out uint mtu);
    [DllImport("__DLL__", CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_try_set_interface_mtu(uint interfaceIndex, ushort family, uint mtu);
    [DllImport("__DLL__", CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_try_ipv4_df_echo(uint destinationAddress, ushort payloadBytes, uint timeoutMs);
}
'@
Add-Type -TypeDefinition ($source.Replace('__DLL__', $dll.Replace('\','\\')))

function Read-NativeMtu([uint32]$interfaceIndex) {
    $mtu = [uint32]0
    if (([NetNative]::spanky_try_get_interface_mtus($interfaceIndex, 2, [ref]$mtu)) -ne 1) { return $null }
    return $mtu
}

$nic = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object { $_.NetworkInterfaceType -ne 'Loopback' -and $_.OperationalStatus -eq 'Up' } |
    Sort-Object Speed -Descending | Select-Object -First 1
if ($null -eq $nic) { Say 'ZADNY_UP_ADAPTAR'; $lines | Set-Content -Path $LogPath -Encoding utf8; exit 1 }

$index = [uint32]$nic.GetIPProperties().GetIPv4Properties().Index
$dotnetMtu = [uint32]$nic.GetIPProperties().GetIPv4Properties().Mtu
$nlMtu = Read-NativeMtu $index
$netshShow = [uint32]((netsh.exe interface ipv4 show subinterfaces |
    Where-Object { $_ -match "\s$([regex]::Escape($nic.Name))\s*$" } |
    ForEach-Object { ($_ -split '\s+')[1] }) | Select-Object -First 1)
Say ("ADAPTER name={0} index={1} dotnet={2} native={3} netshShow={4}" -f $nic.Name, $index, $dotnetMtu, $nlMtu, $netshShow)

if ($null -eq $nlMtu -or $netshShow -ne $nlMtu) {
    Say 'SKIPPING_SETS_KUDY_SE LISI'
    $lines | Set-Content -Path $LogPath -Encoding utf8
    exit 2
}

$toolSetMs = @()
for ($i = 0; $i -lt 3; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $out = & netsh.exe interface ipv4 set subinterface "`"$($nic.Name)`"" "mtu=$nlMtu" store=active 2>&1
    $sw.Stop()
    $toolSetMs += [double]$sw.ElapsedMilliseconds
    if ($LASTEXITCODE -ne 0) { Say ("NETSH_FAIL exit={0} {1}" -f $LASTEXITCODE, ($out -join ' ')) }
    if ((Read-NativeMtu $index) -ne $nlMtu) { Say 'NETSH_ZMENIL_MTU_NEBEZPECNE' }
}
$nativeSetMs = @()
for ($i = 0; $i -lt 3; $i++) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $rc = [NetNative]::spanky_try_set_interface_mtu($index, 2, $nlMtu)
    $sw.Stop()
    $nativeSetMs += [double]$sw.ElapsedMilliseconds
    if ($rc -ne 1) { Say ("NATIVE_SET_FAIL rc={0}" -f $rc) }
    if ((Read-NativeMtu $index) -ne $nlMtu) { Say 'NATIVE_ZMENIL_MTU_NEBEZPECNE' }
}
Say ("SET_IDEMPOTENT_MS tool min={0:N0} med={1:N0} max={2:N0} | native min={3:N0} med={4:N0} max={5:N0}" -f
    ($toolSetMs | Measure-Object -Minimum).Minimum, (($toolSetMs | Sort-Object)[1]), ($toolSetMs | Measure-Object -Maximum).Maximum,
    ($nativeSetMs | Measure-Object -Minimum).Minimum, (($nativeSetMs | Sort-Object)[1]), ($nativeSetMs | Measure-Object -Maximum).Maximum)
Say ("MTU_POSE_ZUSTAL native={0} netshShow={1}" -f (Read-NativeMtu $index),
    ([uint32]((netsh.exe interface ipv4 show subinterfaces | Where-Object { $_ -match "\s$([regex]::Escape($nic.Name))\s*$" } |
        ForEach-Object { ($_ -split '\s+')[1] }) | Select-Object -First 1)))

foreach ($target in '1.1.1.1', '203.0.113.199') {
    $dest = [System.BitConverter]::ToUInt32(([System.Net.IPAddress]::Parse($target)).GetAddressBytes(), 0)
    foreach ($payload in 1444, 1460, 1464, 1472) {
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $ping = & ping.exe -n 2 -w 1200 -f -l $payload $target 2>&1
        $pingExit = $LASTEXITCODE
        $sw.Stop()
        $toolMs = [double]$sw.ElapsedMilliseconds
        $toolVerdict = ($pingExit -eq 0) -and (($ping -join "`n") -match '(?i)TTL=')

        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $first = [NetNative]::spanky_try_ipv4_df_echo($dest, [uint16]$payload, 1200)
        $nativeVerdict = ($first -eq 1)
        if ($first -ne 1) { $nativeVerdict = ([NetNative]::spanky_try_ipv4_df_echo($dest, [uint16]$payload, 1200) -eq 1) }
        $sw.Stop()
        $nativeMs = [double]$sw.ElapsedMilliseconds

        Say ("ECHO target={0} payload={1} tool_ms={2:N0} tool={3} native_ms={4:N0} native={5} parity={6} first_rc={7}" -f
            $target, $payload, $toolMs, $toolVerdict, $nativeMs, $nativeVerdict, ($toolVerdict -eq $nativeVerdict), $first)
    }
}

$lines | Set-Content -Path $LogPath -Encoding utf8
