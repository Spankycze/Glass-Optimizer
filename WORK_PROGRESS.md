## 17.73.0 - 22. 11. 2026, Dávka 66 vydána a nasazena jako 17.72.0

- Vydání 17.72.0: brána `RELEASE_OK 125,95 s`, kompakt 46,94 MB, SHA
  `CE88BD2884DC5BFFB62E38A848486503F28E551D60F326A856E1EE827A9DBDAA`,
  `--silent-install` přes UAC s EXIT=0, EXE `17.72.0.0`, HKLM `17.72.0`,
  instalovaná DLL `F14D9087E5CB0200B3CD56D4854275E298672A95E42DACC1718A72DB63E3EE8D`
  (672 256 B) = totožná s verzí uloženou v `src/SpankyhoOptimizer/Native`.
  Zdroj po bráně 17.73.0.

- Nový nativní export `spanky_get_event_log_channels_utf8` (ABI `0x000D2E00`,
  crate 13.8.0, `RuntimePolicyAbi` beze změny) nad `EvtOpenChannelEnum` +
  `EvtNextChannelPath`; modul `native/Spanky.NativeCore/src/event_log.rs`,
  feature `Win32_System_EventLog`. Konec na `ERROR_NO_MORE_ITEMS`, růst bufferu
  na `ERROR_INSUFFICIENT_BUFFER`/`ERROR_MORE_DATA` podle `used` (karaktery),
  chybový kód se skládá z obou zápisů (syrový i `0x8007xxxx`).
- Důkaz: `PARITY checked=1168 missing=0 extra=0` proti `wevtutil el` se
  stejnou filtrací. Časování jedna davka při 64 KB hintu medián **3,80 ms**
  proti mediánu **21,82 ms** za proces = **5,7×**. Požadavek snapshotu
  50 599 B, proto hint 64 KB (při 32 KB dvě enumerace = 8,8 ms).
- Zapojeno v `GTweakMaintenanceService.ClearEventLogsAsync` native-first se
  zachovaným fallbackem `wevtutil el`; `wevtutil cl` zůstává nástrojový zásah
  (mutace). Odstraněn mrtvý `WindowsActions.GetActivePowerPlanAsync`.
- Metoda: sonda musí dekódovat jen `written` bajtů - včetně ukončovací nuly
  vyjde jeden fantomový kanál navíc, produkční `TryReadUtf8Snapshot` to nedělá.
- Zamítnuto s číslem: `powercfg /aliases` 55,7 ms (alias API v windows 0.62.2
  neexistuje, GUID_ALIAS/`PowerReadAliasAttributes` chybí), `bcdedit /enum`
  (elevace + parita lokalizovaného textu), `netsh int tcp show global` 55 ms
  (žádné čtecí API), `winget --version` 96 ms a `whoami /groups` 17,5 ms
  (jen smoke). Mutace `wevtutil cl`, `pnputil /remove-device`, `schtasks`
  zůstávají nástrojové.
