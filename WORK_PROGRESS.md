## 17.54.0 — 22. 11. 2026, otevřený cyklus (dávka 40)
- Zdroj bumpnut na 17.54.0 po ověření 17.53.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán dávky 40: `ReadAvailableDriverUpdates` (WUA) přes typed COM
  (`Win32::System::UpdateAgent` je v crateu, chybí jen feature v `Cargo.toml`), zbytek
  `dynamic` rozcestníků ve `TaskSchedulerComService*` (nejistotou je řízená vrstva, ne
 horkém místě), a inventura mrtvých mostních exportů. **Debloater/GTweak funkcí až úplně nakonec.**
  Před jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.

## 17.53.0 — 22. 11. 2026, Dávka 39 (vydáno a nainstalováno, commit `8684816`)
- **Dvojice definic se čte jedním spojením.** `ReadStatusAsync` (stránka i tick strážce),
  preflight před smazáním, `TryGetConfiguredGuidAsync` a úvodní + finální read-back
  `EnsureAsync` otevíraly `Schedule.Service` zvlášť na Logon a zvlášť na Boot.
  `spanky_get_task_xml_batch_utf16` (ABI `0x000D2A00`) vrací `count` řádků
  `i32 status` + `i32 délka` + UTF-16 payload, `split_names` a `folder_cache` ze dávky 38.
- **Verdikty jsou shodné s jednočtením:** `0x40000001` = „nejsem ochoten posoudit“ →
  volající si pro tu jednu cestu zavolá dosavadní jednotlivou; absence zůstává `null`,
  každé jiné odmítnutí letí jako `COMException` se stejným textem a v pořadí jmen, takže
  dávka nemůže pustit `/Create /F` tam, kde by postupná čtení zavřela dveře dřív.
  Jednotlivá zůstávají záměrně kontrola bezprostředně před každým `/F`.
- **Pět ošetření vypínalo celé jádro:** `TryGetActivePowerScheme`, `TrySetActivePowerScheme`,
  `TryQueryServiceStartType`, inventura stavů služeb a inventura zařízení měly
  `catch { _available = false; }` — benigní výjimka nad jedním špatným payloadem sepsala
  nativní cesty na zbytek životnosti procesu. Teď odpouští jen `DllNotFound`/`BadImageFormat`,
  `EntryPointNotFound` vyřadí pouze daný export a špatný payload vrací „žádný verdikt“.
- **Odešly tři exporty bez uživatele:** `TryQueryServiceState`, `TryChangeServiceStartType`,
  `TryReadProcessCpuTime` i jejich `DllImport`y. Konvence `TryQueryServiceStartType`
  (`0` = odmítnutí s `error`, `1` = úspěch) je oproti Rustu ověřená, obráceně není.
- Měřeno ve stejném procesu a buildu: `ABI=0x000D2A00`,
  `BATCH_SIZE n=2 singleMs=1,17 batchMs=0,88 speedup=1,33x parity=ok`, `n=4 1,58x`,
  `n=8 1,48x`, `n=16 1,92x`, `n=32 1,81x`, `n=33 singleMs=22,52 batchMs=11,44 1,97x`,
  `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok` (parita = stejné bajty i HRESULT).
- Brána `RELEASE_OK total=127,54s`, CoreTests `24/24` (release stage) a lokálně `116/116`,
  `ARCHITECTURE_GATE verified=43/43`, `cargo clippy --release` čistý, installer
  `452729377ABBF9D659F5A418C4A5CFD39724C3DF32F7644BFA20CE798645FD8B` (46,90 MB),
  `INSTALLER_EXIT=0`, `EXE_FILE=17.53.0.0`, `EXE_PRODUCT=17.53.0+8684816…`,
  `HKLM[Glass Optimizer]=17.53.0`, instalovaná nativní DLL
  `2BA9120611F69260…` = táž DLL jako build a zkouška. Žádné varování brány.
- Žádné nové diagnostické UI, žádný test ani případ; allowlist 9/116 a 43/43 beze změny.
- **Další krok:** dávka 40. Živý power plán se neměnil, čtyři AC jističe `Never` nedotčeny.

## 17.52.0 — 22. 11. 2026, Dávka 38 (vydáno a nainstalováno, commit `3fa0449`)
- `spanky_get_task_runtime_list` (24B řádky) a `spanky_get_task_xml_utf16` nad typovaným
  `IRegisteredTask`; `GetRuntimeStates`/`IsRunning`/`TryGetNextRunTimeUtc` už neotevírají
  Scheduler na položku. Dvě opravené pasti: `DateTime.MinValue.AddDays(1).ToOADate()` padá
  (kalendářní minimum je pod OLE epocou) a `PtrToStringUni` bere charaktere, ne bajty.
- Měřeno elevovaně: `tasks=254 nativeMs=184 managedMs=224 parity=ok`, XML `reads=60
  mismatch=0 speedup=1.64x`, `NATIVE_TASK_SELFDRIFT insideSelfDrift=27 outsideSelfDrift=0`
  (27 rozdílů je volatilita plánu, ne konverze), `NATIVE_POWER_DUPLICATE deleteCode=0`.
- Brána `RELEASE_OK total=154,15s`, installer `99963C797EF33EC5…030B095`,
  `HKLM=17.52.0`, `INSTALLED_ABI=0x000D2900`.

## 17.51.0 — Dávka 37 (commit `48edec5`), 17.50.0 — Dávka 36 (commit `5531bfd`)
- Preflight aplikace profilu se počítá z GUID (`PowerEnumerate` + `PowerReadFriendlyName`),
  `NATIVE_PREFLIGHT nativeMs=11 toolMs=41 parity=ok`; aplikační cesty volají vydané exporty
  (`TryGetPowerSchemeSnapshot`, `TrySetActivePowerScheme`, `TryFlushDnsCache`),
  `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23`. ABI `0x000D2700`, obě brány `RELEASE_OK`.

## 17.49.0 — Dávka 35 (commit `696ab6a`)
- `spanky_set_task_enabled` píše `IRegisteredTask::SetEnabled` (táž slot jako
  `schtasks /Change`), `toggle nativeMs=3 toolMs=27`; `RegisterTask` s principálem
  `ServiceAccount` vrací `0x80041318`, proto `PowerPlanGuardService /Create /F` a
  `pnputil /remove-device` zůstávají u nástroje.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) — záměrně neaktualizováno; `build-release.ps1` ho nekonzumuje.
