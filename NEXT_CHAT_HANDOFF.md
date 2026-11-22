# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.74.0`, VerifiedRelease `17.73.0`, Installed `17.73.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `7C0AB095041A2D8A7AE73739CA31CFF5A20BC137294B3D0A124C74D648F43B49`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `32575C104AEF92F8ADBFDF4F171196FA84CEB00FC1B855D3D21D9D7124ACA3A6`, 667 648 B,
  stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer`. Runtime ABI `0x000D2F00`,
  `RuntimePolicyAbi` `0x000D1900`, crate 13.9.0.
- Dávky 68 a 69 nic nevydaly: žádná změna kódu nepřžila měření, strom je čistý.

## Dávka 69 (produkční logy, žádné vydání)

- Seřazení všech `*Ms=` z logů za 2 dny podle p90 × počet: největší rodiny
  jsou skládání UI (`ms` N=65 633 = `VIRTUAL_DEFERRED`,
  `SIDEBAR_DEFERRED prepareMs=64–103`, `TITLEBAR_CAPTION_STAGE`,
  `OVERVIEW_CARDS_STAGE`, `THEME_STARTUP_RESOURCE_STAGE`), nikoli read;
  `walkMs/xmlMs` (N=1 563) už hlásí `source=native`; `freshMs` je winget
  smoke, `baselineMs` (268 ≈ 1 / 7 min) startovní A/B smoke.
- Rozklad poslední čtecí cesty `spanky_get_task_inventory_utf8`
  (`rows=188`, payload 11 063 B): native min 77,87 / med 86,51 / max
  92,81 ms, managed dekódování 0,05 ms, managed projekce + řazení 0,07 ms
  ⇒ cizí managed zbytek ~0,1 % celku, portovat tu není nic. Zbylých 72 ms
  jsou COM volání uvnitř Rustu (2 vtable na úlohu), bez změřeného
  levnějšího API.

## Dávka 68 (měření, žádné vydání)

- `AppDetectionService.AddFromUninstall`: 352 klíčů, managed 6,82 ms proti
  2× nativnímu point-read 32,86 ms = **0,21×** (parity True, 0 fallbacků,
  allokace 275 584 → 352 024 B). Nativní cesta otevírá každý klíč z kořene,
  .NET drží rodičovský handle; cena je ~11,7 µs vs 6,5 µs na operaci.
- Experiment `GetIfTable2` (`spanky_get_interface_traffic_utf8`, ABI
  `0x000D3000`, crate 13.10.0): 32/32 řádků, GUID musí být
  `{UPPERCASE-BRACES}` (= `NetworkInterface.Id`), 64bit `InOctets/OutOctets`
  shodné 0 rozdílů, refresh 13,41 → 1,14 ms. **Vráceno**, protože produkční
  2s tick na držené listu je 0,048 ms (traffic tabulka 23,8× pomalejší) a
  `OperStatus` není injektivní (`Up→1` i `Unknown→1/2/6`). DLL obnoven z
  HEAD blobu, `cargo fast-check` OK, žádné mrtvé exporty.
- `RegistryAtomicSnapshot.Capture`: produkční `APPLY_PHASE count=12 …
  snapshotMs=3–4` z `totalMs=25–32` ⇒ strop 4 ms, tvar NAMES+DEEP (1,1×) ⇒
  zamítnuto. `txBeginMs` 3–4 ms (21 ms studený) = durabilní zápis, mutace
  zůstávají managed.
- Zavřeno ve stejné třídě důkazu: ~20 readů
  `SystemRepairDiagnosticsService`, readback/rollback `DnsProfileService`,
  `ContextMenuService`, `CursorThemeService`, `ShortcutAppearanceService`.
  `winget --version` už má native-first `TryGetVersionInfo`;
  `netsh int tcp show global` bez exportu je TTL + machine-stable cachovaný.
- GTweak/Debloater: v detekcích žádné čtecí nástroje; `wevtutil cl`,
  `netsh advfirewall`, `takeown`, `icacls`, `compact`, `.ps1` jsou mutace.

## Další krok

- Read strana portu je vyčerpaná z obou stran: dotazem na zdroj (dávka 68)
  i z produkčních časů (dávka 69). Pokračovat má smysl jen na uživatelsky
  zadaném cíli (UI, mutace, Debloater), ne dalším měřením stejné třídy.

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

Změna → cílený důkaz (sonda na `src/.../Native/*.dll` pod `pwsh`) → blok
CHANGELOG **před** bránou → commit → `build-release.ps1` (výstup do souboru,
ne do roury) → SHA instalátoru → `--silent-install` přes UAC → EXE/DLL/HKLM
kontrola → `get-live-project-state.ps1 -AsJson` → commit record → 0 dirty.
