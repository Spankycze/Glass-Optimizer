## 17.74.0 - 22. 11. 2026, Dávka 69: produkční logy vybraly poslední kandidáty, žádný release

- Místo dalšího odhadu jsem seřadil všechna `*Ms=` z logů za 2 dny podle
  p90 × počet. Největší rodiny mají identifikovaný původ a žádný z nich
  není read ve smyslu portu: `ms` (N=65 633, P50 3 / P90 140) jsou výhradně
  stavy skládání UI (`VIRTUAL_DEFERRED`, `SIDEBAR_DEFERRED prepareMs=64–103`,
  `TITLEBAR_CAPTION_STAGE`, `OVERVIEW_CARDS_STAGE`,
  `THEME_STARTUP_RESOURCE_STAGE`, `*_MODULES_BATCH`); `walkMs/xmlMs`
  (N=1 563) už hlásí `source=native`; `freshMs=5 445` je winget smoke
  (podproces), `activatedMs=239` runtime-ready signál, `finalsettlegcms`
  a `prewarmnavms` GC a navigace, `baselineMs` (268 výskytů ≈ 1 / 7 min)
  jsou startovní A/B smoke, ne per-tick režie.
- Rozklad té jediné zbývající čtecí cesty (`spanky_get_task_inventory_utf8`,
  ABI `0x000D2F00`, `rows=188`, payload 11 063 B): nativní volání
  **min 77,87 / med 86,51 / max 92,81 ms**, managed dekódování
  **0,05 ms**, managed projekce + řazení **0,07 ms**. Cizí managed zbytek je
  ~0,1 % z celku ⇒ portovat se tu nedá nic; dalších 72 ms leží uvnitř
  COM stromu (2× vtable volání na úlohu, `GetTasks` + `GetFolders` na
  složku), kde nemám změřené levnější API.
- Dávka 69 proto nemá žádnou kódovou změnu, žádný bump, bránu ani instalaci.
  Strom je čistý (`git diff --numstat` prázdný), živý stav nezměněn:
  Source `17.74.0`, VerifiedRelease `17.73.0`, Installed `17.73.0.0`,
  installer SHA `7C0AB095…43B49`, DLL `32575C10…ACA3A6`.
- Úklid: smazány `tmp-logrank68.ps1`, `tmp-inv69.cs`, `tmp-inv69.ps1`,
  `tmp-live69.json`.

## 17.74.0 - 22. 11. 2026, Dávka 68: měření uzavřela read stranu portu, žádný release

- Dávka 68 měla cero kódových změn, které přežily. Tři zbývající třídy
  kandidátů byly změřeny a zamítnuty; strom je čistý, instalovaná verze
  zůstává `17.73.0.0` (Source `17.74.0`, VerifiedRelease `17.73.0`).
- `AppDetectionService.AddFromUninstall` (HKLM64 + HKLM32 + HKCU, `keys=352`):
  managed `OpenSubKey` + dva `GetValue` = **6,82 ms**, dva nativní point-read
  přes `spanky_read_registry_value_utf8` = **32,86 ms** ⇒ **0,21×**,
  `nativeFallbacks=0`, `parity=True`, allokace 275 584 → 352 024 B.
  Nativní volání otevírá každý klíč z kořene zvlášť a bez zahřáté hinty
  dělá dva průchody; i odhad na jednu call je 11,7 µs proti 6,5 µs managed.
- Experiment s `GetIfTable2` (`spanky_get_interface_traffic_utf8`,
  `GUID/IF_INDEX/IN_OCTETS/OUT_OCTETS/OPER_STATUS`, ABI `0x000D3000`,
  crate 13.10.0): parita `nativeRows=32 managedNics=32 matched=32
  idMissing=0 rxMismatch=0 txMismatch=0`, GUID musí být ve tvaru
  `{UPPERCASE-BRACES}` (tvar `NetworkInterface.Id`), 10s refresh
  **13,41 → 1,14 ms (11,8×)**, allokace 92 304 → 40 B. Přesto **vráceno**:
  produkční 2s tick `ReadNetworkRates` na držené listu stojí jen
  **0,048 ms**, traffic tabulka 32 rozhraní **1,143 ms** = 23,8× ztráta na
  lince, a `MIB_IF_ROW2.OperStatus` není injektivní (`Up→1` 16×,
  `Unknown→1` 24×, `Unknown→2` 128×, `Unknown→6` 56×, `Down→2` 32×),
  takže by změnil detekci výpadku adaptéru. Žádný mrtvý export nezůstal:
  `lib.rs` zpět na `0x000D2F00`, Cargo 13.9.0 + lock, DLL obnoven z blobu
  HEAD na `32575C104AEF92F8ADBFDF4F171196FA84CEB00FC1B855D3D21D9D7124ACA3A6`,
  `cargo fast-check` prochází, `git diff --numstat` prázdný.
- `RegistryAtomicSnapshot.Capture` (dávka 12 tweaků, tvar NAMES + DEEP):
  produkční logy `APPLY_PHASE count=12 … snapshotMs=3–4 z totalMs=25–32`
  ⇒ horní strop úspory 4 ms na uživatelské akci, u DEEP tvaru dříve změřeno
  1,1× ⇒ zamítnuto. `txBeginMs` 3–4 ms (21 ms studený) odpovídá durabilnímu
  zápisu, proto mutace zůstávají managed.
- Zavřeno ve stejné důkazní třídě (malé klíče, .NET drží rodičovský handle):
  `SystemRepairDiagnosticsService` ~20 bodových readů, readback/rollback
  `DnsProfileService`, `ContextMenuService`, `CursorThemeService`,
  `ShortcutAppearanceService`. `AdvancedCenterService` už má `winget`
  verzi native-first přes `TryGetVersionInfo` (proces jen bez aliasu);
  `TcpGlobalStateService` (`netsh int tcp show global`) nemá export a je
  TTL + machine-stable cachovaný, nové ABI bez důkazu nepřidávám.
- GTweak/Debloater probe: v detekcích nezbyl žádný čtecí nástroj,
  `wevtutil cl`, `netsh advfirewall`, `takeown`, `icacls`, `compact` a
  userské `.ps1` jsou mutace ⇒ zůstávají nástrojové.
- Úklid: smazány `tmp-appdet68.ps1`, `tmp-traffic68.ps1`,
  `tmp-traffic68b.ps1`, `tmp-bind68.ps1`, `tmp-native68.log`,
  `tmp-live68.json`.

## Still open

- Read strana portu je vyčerpaná s měřením u každé třídy; mimo
  GTweak/Debloater (až nakonec) nezůstává žádný wait na port. Dávka 69
  potvrdila totéž z produkčních časů, ne z dotazu na zdroj.
- Další smysl má jen uživatelsky zadaný cíl (UI oprava, mutace, Debloater),
  ne další měření téže třídy.
