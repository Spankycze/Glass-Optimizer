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
  `RuntimePolicyAbi` zůstává `0x000D1900`, crate 13.9.0.

## Dávka 67 (17.73.0, commit `ab0bd1b`)

- Inventura síťových adaptérů je jedna davka `GetAdaptersAddresses`:
  `spanky_get_mtu_adapter_snapshot_utf8` má 12 sloupců (přibyl
  `IPV4_UNICAST_CSV`) a `DnsProfileService.GetActiveDnsSummary` ji čte
  native-first s managed fallbackem. Aplikace resolverů a rollback zůstaly
  managed, protože zapisují.
- Nejdřív musely pryč dvě skryté degradace vydaného exportu: `GATEWAY` byl
  vždy prázdný (chyběl `GAA_FLAG_INCLUDE_GATEWAYS`), `DNS_CSV` se třídil a
  deduplikoval se ztrátou pořadí, které hlásí `.NET` a s nímž pracuje
  zobrazení i fingerprint před/po. `.NET` navíc ignoruje `sin6_scope_id`,
  takže zóna `%N` se vypisovat nesmí.
- Důkaz: `compared=6 dnsSameOrder=6 gwSame=6 fieldCount=12`,
  `targetListIdentical=True`; výběr adaptéru 15,24 → 2,675 ms (5,70×),
  summary 15,09 → 2,586 ms (5,84×), alokace 51 016 → 11 296 B.
- Agregát procesů běží v režimu 6 bez systémového `TH32CS_SNAPTHREAD`
  (obě cesty sdílejí `render_process_snapshot(mode)`): 420 řádků v obou
  režimech, 11,0 → 6,6 ms, syrový snapshot 39,2 → 11,4 ms.
- Past: `break` u první použitelné brány není oříznutý výčet; bez
  `gateway_found` vracel export `-1` při jakékoli velikosti bufferu.

## Další krok

- Žádný povinný nedokončený úkol. Read strana portu je po dávce 67 znovu
  vyčerpaná; mimo GTweak/Debloater (až nakonec) zůstávají jen nástrojové
  mutace (`wevtutil cl`, `pnputil /remove-device`, `schtasks /TR`,
  power-plan guard `/Create`) a spouštěče procesů.
- Měř, ne pohybuj: zamítnuto s číslem counters procesu podle jména 0,90×,
  indexy procesů 0,44–0,49×, `SteamReadOnlyInventoryService` mrtvý kód;
  dřív `powercfg /aliases` 55,7 ms, `bcdedit /enum` (elevace + lokalizovaný
  text), `netsh int tcp show global` 55 ms, `winget --version` 96 ms.
- Spodní mez zápisů zůstává managed: durabilní zápis 1 550 µs proti
  registry operaci 6,7–10,8 µs.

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
