# Next chat handoff

## Živý stav (22. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson`)

- Source `17.73.0`, VerifiedRelease `17.72.0`, Installed `17.72.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,94 MB, SHA256
  `CE88BD2884DC5BFFB62E38A848486503F28E551D60F326A856E1EE827A9DBDAA`.
- Nativní jádro: `Spanky.NativeCore.dll`
  SHA256 `F14D9087E5CB0200B3CD56D4854275E298672A95E42DACC1718A72DB63E3EE8D`,
  672 256 B, stejné v `src/SpankyhoOptimizer/Native` i v
  `C:\Program Files\Spankyho Optimizer`. Runtime ABI `0x000D2E00`,
  `RuntimePolicyAbi` zůstává `0x000D1900`, crate 13.8.0.

## Dávka 66 (17.72.0, commit `80f9ddf` + record)

- `wevtutil.exe el` jako primární čtení seznamu kanálů nahrazeno
  `spanky_get_event_log_channels_utf8` (`EvtOpenChannelEnum` +
  `EvtNextChannelPath`, nový modul `native/Spanky.NativeCore/src/event_log.rs`,
  Cargo feature `Win32_System_EventLog`). Parita `1168/1168`, missing 0,
  extra 0; jedna davka při 64 KB hintu medián 3,80 ms proti 21,82 ms za
  proces (5,7×). Požadavek snapshotu 50 599 B - při 32 KB hintu dvě
  enumerace (8,8 ms).
- Dvě metodické pasti: binding vrací win32 kód buď syrový nebo jako
  `0x8007xxxx` (smyčka musí skládat obojí, jinak konec enumerace vypadá jako
  selhání); sonda musí dekódovat jen `written` bajtů, jinak vyjde jeden
  fantomový kanál navíc.
- Zapojeno v `GTweakMaintenanceService.ClearEventLogsAsync` native-first se
  zachovaným fallbackem `wevtutil el` a logem `EVENT_LOG_CHANNELS provider=…`.
  `wevtutil cl` zůstává nástrojová mutace. Smazán mrtvý
  `WindowsActions.GetActivePowerPlanAsync`.

## Další krok

- Žádný povinný nedokončený úkol; read strana portu je po dávce 66 vyčerpaná
  znovu. Měř, ne pohybuj: zamítnuto s číslem `powercfg /aliases` 55,7 ms (alias API v
  windows 0.62.2 chybí), `bcdedit /enum {current}` (elevace + parita
  lokalizovaného textu), `netsh int tcp show global` 55 ms (žádné čtecí API),
  `winget --version` 96 ms a `whoami /groups` 17,5 ms (jen smoke).
- Mutace vyžadují živý zásah, který je zakázán (`wevtutil cl`,
  `pnputil /remove-device`, `schtasks /TR`, power-plan guard `/Create`).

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
