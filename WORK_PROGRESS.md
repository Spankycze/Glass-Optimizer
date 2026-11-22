## 17.46.0 — 22. 11. 2026, Dávka 31 (dokončeno, vydáno 17.45.0, commity `e63ca48` + `9fc3a86`)
- Ghost USB se čte nativně: `spanky_get_disconnected_devices_utf8(class, buffer, capacity)`
  (ABI `0x000D2400`) diffuje `DIGCF_PRESENT` proti všem devnode pro jednu třídu nebo pro vše.
  `RustNativeCore.TryGetDisconnectedDevices(classFilter)` validuje každý řádek a při anomálii
  vrací null, takže pnputil fallback zůstává zachován.
- Opravena produkční vada: vzorec `"(?:USB|HID)\[^
]+"` eskapoval hranatou závorku místo
  zpětného lomítka, panel tedy hlásil `ghosts=0` navzdory čtyřem odpojeným zařízením.
- Měření aplikací: `GHOST_USB_CACHE_SMOKE_OK freshMs=39-41 count=0` → `freshMs=5 count=4`,
  `USB_PAGE_RENDERED ghosts=4`. Ve stejném procesu/harnessu 2,07 ms vs 15,28 ms spawn
  (7,4x), parita 4/4 USB a 60/60 bez filtru ignoring case, guard `−1 / −1 / −2990`.
- Druhá vrstva téhož defectu: guard scripts bez BOM se pod Windows PowerShell 5.1 chovaly
  chybně (`CONTEXT_MENU_GUARD cleanup action missing` uprostřed brány). BOM plus
  `-Encoding UTF8` u `Get-Content -Raw` v auditu, watcheru a třech guardích; 5.1.26100 i 7.7.0
  teď dávají stejné `*_OK` a brána prošla `RELEASE_OK total=128,45s`.
- `MSB3030` v `runtime-host-publish` ošetřuje vlastní `RELEASE_HOST_SAFE_RETRY`, nejde o selhání.
- Open: Dávka C (mutace) čeká na výslovný souhlas; Debloater/GTweak až úplně nakonec.
- Další read kandidáti: periodický `schtasks /Query /TN` v telemetry snapshotu, `powercfg /qh`
  a `/aliases`, `fsutil 8dot3name query` / `disablelastaccess`, `bcdedit /enum`; `netsh int tcp
  show global` zůstává zamítnuté (lokalizovaný výstup). Mrtvý `ManagementScope` shim v
  `NativeNicTuningService.cs:24-35` a nerefencované `Wmi*Scope.cs` lze smazat.
