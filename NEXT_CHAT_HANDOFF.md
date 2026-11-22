# Next chat handoff

## Živý stav (23. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.79.0`, VerifiedRelease `17.78.0`, Installed `17.78.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,93 MB, SHA256
  `A1E7372E92FD4B5B125052393676E478B61FF153B7EEAAE4AFD7361FAEE316A7`,
  install exit 0, HKLM `DisplayVersion=17.78.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer`. Runtime ABI `0x000D2F00`,
  `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Commity: `51c5dff` (korekce důkazu 74), `8c3d8a6` (dávka 74), `0a5441a`
  (dávka 73). Dávka 75 bez kódu, jen dokumenty a pomůcka.

## Dávka 75 – zbylé kandidáty portu změřeny, žádný nepřejde (bez vydání)

- `FirewallStateService.ReadFresh` (late-bound `dynamic` COM): 0,79 ms na čtení při
  cache 20 s + persistenční cache. `winget --version` 121,8 ms proti
  `Get-AppxPackage Microsoft.DesktopAppInstaller` 128,9 ms a lišícímu se stringu.
  `netsh int tcp show global` 70,0 ms, kde výstupní text je produkt.
  `LianLiSlInfinityService` řídí `Thread.Sleep(120)` na kanál.
- Memory je nativní (`TryReadMemoryState`, `TryReadPagefileUsage`,
  `TryGetMemoryCompressionState`); zbylé WMI je jen metoda Enable/Disable, tedy
  mutace bez možnosti ověření bez živé změny. powercfg, schtasks, `wevtutil el`,
  `ipconfig /flushdns`, snapshot adaptérů i registry point-reads jsou už
  native-first s nástrojovým fallbackem; `SLOW powercfg.exe` v `process.log` je
  nástrojová strana A/B harnessu.
- Očíslený úkol na Debloateru (pořadím poslední, nesáhl jsem na něj): fold nad
  diakritikou ve filtru seznamu = 0,537 ms a 238 623 B alokace na kláves při
  300 řádcích × 3 pole × 7 dotazech. Řešení je managed memoizace, ne port.

## Další krok

- Stojící pokyn: pokračovat na Rust ve velkých dávkách. Read i mutační strana je
  teď měřeně uzavřená (dávky 68 zdroj, 69 produkční časy, 71 davkové procesy,
  75 zbylí kandidáti). Smysl má jen Debloater/GTweak, který uživatel nechal
  úplně na konec, a uvnitř něj nebezpečné mutace; před ním je jen alokační
  memoizace foldu ve filtru Debloateru (managed).
- Debloater opatrně: strážné brány, čtecí cesty a ochranná omezení zůstanou,
  žádné živé odinstalace ani plošné vypínání služeb.

## poučení pro příště

- Mikrobenchmark v PowerShellu nadhadnotí smyčku o dva řády (fold tam vyšel
  92 µs, ve zkompilovaném C# 0,54 ms na průchod 900 řádků × 3 poli). Rozhodovat
  musí zkompilovaná sonda.
- Agregátor markerů musí vyloučit `ageMs`: je to stáří cache, ne čas práce. Bez
  toho vyjde `BCD_UI_PERSISTENT_HIT` jako 2,7 s práce, ač je to 46 minut stáří.
- A/B sonda musí brát tvary vstupů z výrobní tabulky (počty jmen, počty řádků),
  ne z volitelné sondy; rozdíl N=2 proti N=4 už zde otočil verdikt.
- `build-release.ps1` pouze přes `pwsh` 7. Pod `powershell.exe` 5.1 selže na
  `[Convert]::FromHexString` a nevznikne žádný instalátor.
- Odstranění jedné logovací věty bez složených závorek pod `if` změní sémantiku –
  `if` si vezme následující příkaz; kompilátor nevaruje a brána to chytila jen
  přes smoke.
- Pozadí třídy okna (ne obsah `Gridu`) rozhoduje bliknutí před prvním XAML
  vykreslením; hodnota `hbrBackground` je sdílená pro všechna okna třídy, takže
  idempotence se testuje nad hodnotou třídy, ne nad handlem (GDI handle jsou
  procesové).
- Počet stejných řádků v logu nedokazuje opakování v jednom procesu:
  `LogService` zapisuje bez PID a brána i instalátor pouštějí aplikaci víckrát.

## Neměnit

- `PowerPlanGuardService.BuildGuardScript` — čtyři `call :ensure` na
  `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0`,
  `SUB_SLEEP HIBERNATEIDLE 0` a stejné čtyři v `PerformanceProfilesService`.
- `src/SpankyhoOptimizer.Core/Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`,
  `WindowsModernizerService.Part03.cs`.
- `tools/CoreTests/CoreTests.csproj`: 9 zdrojů, 116 testů (24 v bráně,
  92 cíleně), QualityTests 43 zvlášť. Přidávat testy ani starou 3 372-case
  sadu nespouštět.
- Žádná nová diagnostická UI, žádné živé změny NIC/DNS/registru/driverů,
  žádný restart Windows, Chrome, Firefox ani RuntimeHostů mimo instalátor.

## Postup cyklu

Změna → cílený důkaz (sonda na `src/.../Native/*.dll` pod `pwsh`, tvary
vstupů z výrobních dat) → blok CHANGELOG **před** bránou → commit →
`build-release.ps1` pod `pwsh` 7, výstup do souboru → SHA instalátoru →
`--silent-install` přes UAC → EXE/DLL/HKLM kontrola →
`get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
