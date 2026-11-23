# Dávka 78 důkaz: zápis MTU nativním exportem po opravě SitePrefixLength.
#
# Pokus je idempotentní: zapisuje hodnotu NlMtu, kterou rozhraní už má, takže
# aktivní MTU ani spojení se nezmění. Ověřuje se návratový kód a read-back
# týmž API. Jediný trvalý vedlejší efekt je legacy pole SitePrefixLength
# (64 -> 0), které Windows pro IPv4 nastavení vyžaduje nulové.
#
# Spouštět zvýšeně: SetIpInterfaceEntry vyžaduje administrátora.
param([string]$LogPath = "$env:TEMP\mtu-set-native-fix.log")

$ErrorActionPreference = 'Stop'
$dll = (Resolve-Path (Join-Path $PSScriptRoot '..\src\SpankyhoOptimizer\Native\Spanky.NativeCore.dll')).Path
$lines = New-Object System.Collections.Generic.List[string]
function Say([string]$text) { $lines.Add($text); $lines | Set-Content -Path $LogPath -Encoding utf8 }

$source = @'
using System.Runtime.InteropServices;
public static class MtuSetNative
{
    [DllImport("__DLL__", CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_try_get_interface_mtus(uint interfaceIndex, ushort family, out uint mtu);
    [DllImport("__DLL__", CallingConvention = CallingConvention.Cdecl)]
    public static extern int spanky_try_set_interface_mtu(uint interfaceIndex, ushort family, uint mtu);
}
'@
Add-Type -TypeDefinition ($source.Replace('__DLL__', $dll.Replace('\','\\')))

Say ("DLL=" + $dll)
Say ("DLL_SHA=" + (Get-FileHash $dll -Algorithm SHA256).Hash)

$adapters = [System.Net.NetworkInformation.NetworkInterface]::GetAllNetworkInterfaces() |
    Where-Object { $_.NetworkInterfaceType -ne 'Loopback' -and $_.OperationalStatus -eq 'Up' }
foreach ($nic in $adapters) {
    $props = $nic.GetIPProperties()
    $v4 = $props.GetIPv4Properties()
    if ($null -ne $v4) {
        $index = [uint32]$v4.Index
        $mtu = [uint32]0
        $readRc = [MtuSetNative]::spanky_try_get_interface_mtus($index, 2, [ref]$mtu)
        if ($readRc -ne 1 -or $mtu -lt 576) { Say ("V4_SKIP name={0} index={1} read_rc={2} mtu={3}" -f $nic.Name, $index, $readRc, $mtu); continue }
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $setRc = [MtuSetNative]::spanky_try_set_interface_mtu($index, 2, $mtu)
        $sw.Stop()
        $after = [uint32]0
        $reReadRc = [MtuSetNative]::spanky_try_get_interface_mtus($index, 2, [ref]$after)
        Say ("V4_IDEMPOTENT_SET name={0} index={1} before={2} set_rc={3} ms={4:N0} after={5} read_rc={6} parity={7}" -f
            $nic.Name, $index, $mtu, $setRc, $sw.Elapsed.TotalMilliseconds, $after, $reReadRc, ($setRc -eq 1 -and $after -eq $mtu))
    }
    $v6 = $props.GetIPv6Properties()
    if ($null -ne $v6) {
        $index = [uint32]$v6.Index
        $mtu = [uint32]0
        $readRc = [MtuSetNative]::spanky_try_get_interface_mtus($index, 23, [ref]$mtu)
        if ($readRc -ne 1 -or $mtu -lt 1280) { Say ("V6_SKIP name={0} index={1} read_rc={2} mtu={3}" -f $nic.Name, $index, $readRc, $mtu); continue }
        $setRc = [MtuSetNative]::spanky_try_set_interface_mtu($index, 23, $mtu)
        $after = [uint32]0
        $reReadRc = [MtuSetNative]::spanky_try_get_interface_mtus($index, 23, [ref]$after)
        Say ("V6_IDEMPOTENT_SET name={0} index={1} before={2} set_rc={3} after={4} read_rc={5} parity={6}" -f
            $nic.Name, $index, $mtu, $setRc, $after, $reReadRc, ($setRc -eq 1 -and $after -eq $mtu))
    }
}

$netsh = netsh.exe interface ipv4 show subinterfaces | Where-Object { $_ -match '^\s*\S' } | Select-Object -Skip 1
Say ("NETSH_SHOW`r`n" + ($netsh -join "`r`n"))
Say 'HOTOVO'
