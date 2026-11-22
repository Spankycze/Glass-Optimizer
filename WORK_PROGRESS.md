## 17.53.0 — 22. 11. 2026, otevřený cyklus (dávka 39)
- Zdroj bumpnut na 17.53.0 po ověření 17.52.0; na této verzi zatím nebylo nic měřeno ani
  vydáno. Plán: zbytek řízených cest, které ještě racci text nástroje, a mutace doložitelné
  idempotentním zápisem; **Debloater/GTweak funkcí až úplně nakonec**. Před jakýmkoli
  tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.

## 17.52.0 — 22. 11. 2026, Dávka 38 (vydáno a nainstalováno, commit `3fa0449`)
- **Stav úloh a jejich definice čte najednov nativně.** `GetRuntimeStates` otevíral
  `GetFolder`/`GetTask` pro každou cestu zvlášť a každou vlastnost nechal přes `dynamic`;
  `GetRuntimeState`, `IsRunning`, `TryGetNextRunTimeUtc` a `TryGetTaskXml` si otevřely
  vlastní spojení Scheduleru. Nově `spanky_get_task_runtime_list` (24B řádky) a
  `spanky_get_task_xml_utf16` přes typované `IRegisteredTask` — jedno spojení na dávku,
  `split_names` na složku/list, `folder_cache` i pro `Err`. ABI `0x000D2900`
  (`TaskRuntimeAbi 0x000D2800`, `TaskXmlAbi 0x000D2900`).
- **Dvě opravené nerovnosti z měření:** `NativeRunTimeUtc` převádí `FromOADate` a až pak
  aplikuje řízený práh (`DateTime.MinValue.AddDays(1).ToOADate()` padá, binder dal z nuly
  `1899-12-29T23:00Z`), a `PtrToStringUni` se volí s délkou v karakterech, ne bajtech →
  kontrola sudosti + `MaxTaskXmlBytes`.
- **Dále native-first:** per-delete revalidace duplicitního plánu z
  `TryGetActivePowerScheme` místo `powercfg /getactivescheme`, `TryDeletePowerScheme`
  s read-backem a `TryFlushDnsCache` v `GTweakPrivacyBlockService`. Write cesty
  (`SetEnabled`/`SetEnabledBatch`) a `schtasks /Create` guardu se nedotčeny.
- Měřeno elevovaně týmž buildem: `NATIVE_TASK_RUNTIME tasks=254 nativeMs=184 managedMs=224
  present=254/254 speedup=1.22x parity=ok stable=227 volatile=27 repeat=ok`,
  `NATIVE_TASK_XML reads=60 mismatch=0 speedup=1.64x`, `NATIVE_TASK_PROBE xmlSame=ok
  lenNative=957 lenCom=957 nonAscii=True cjk=True`, `NATIVE_TASK_ABSENCE same=ok` (×2),
  `NATIVE_POWER_DUPLICATE countBefore=8 countMiddle=9 countAfter=8 deleteCode=0
  activeUnchanged=True`. Kontrola volatility: `NATIVE_TASK_SELFDRIFT
  managedTwiceDiffering=27 nativeDiffering=27 insideSelfDrift=27 outsideSelfDrift=0` —
  27 rozdílů si odporuje i řízený čtenář sám se sebou, ne chyba konverze.
- CoreTests `116/116` (24/24 release politik + 92/92 power), allowlist 9 souborů beze
  změny, žádné nové UI ani test. Čtyři AC jističe `Never` (`DISKIDLE`, `VIDEOIDLE`,
  `STANDBYIDLE`, `HIBERNATEIDLE`) nedotčeny; živý power plán se měnil jen idempotentním
  zápisem AlreadyActive.
- Brána `RELEASE_OK total=154,15s`, CoreTests `24/24` (release stage),
  `ARCHITECTURE_GATE verified=43/43`, installer
  `99963C797EF33EC500EBD8C08F18414DE0614FBD2CD1DBF767B334A71030B095` (46,88 MB),
  `INSTALLER_EXIT=0`, `APP_VERSION=17.52.0.0`, `HKLM=17.52.0`, native DLL
  `c1aca27266c1e8d3…` = táž DLL jako u elevované zkoušky. Sonda nad instalovaným jádrem:
  `INSTALLED_ABI=0x000D2900`, `INSTALLED_RUNTIME_BATCH rc=0 flags0=1 flags1=1`,
  `INSTALLED_XML chars=1294`. Jediné varování brány:
  `RELEASE_PERFORMANCE_REGRESSION smoke-software-updater current=12 717ms median=7 868ms`
  (updater cesta se dávkou 38 nedotkla, `LOCAL_UPDATE_BRIDGE_SKIPPED`), brána končí 0.
- **Další krok:** dávka 39. Před jakýmkoli tvrzením o verzi znovu
  `get-live-project-state.ps1 -AsJson`; **Debloater/GTweak funkcí až úplně nakonec**.

## 17.51.0 — 22. 11. 2026, Dávka 37 (vydáno a nainstalováno, commit `48edec5`)
- **Preflight aplikace profilu už neračí text nástroje:** `TryBuildPerformanceApplyPreflightNative()`
  staví tutéž bilanci duplicit z `TryGetPowerSchemeSnapshot()`
  (`PowerEnumerate(ACCESS_SCHEME)` + `PowerReadFriendlyName`); `ComposeCleanupPlan()` a
  `EnsureAppliedPowerScheme()` jsou ortaké pro obě cesty, testy 204/207 beze změny. ABI
  `0x000D2700`, žádný nový Rust kód. `NATIVE_PREFLIGHT nativeMs=11 toolMs=41 parity=ok`,
  `NATIVE_READBACK active=ok`, `SMOKE37_EXIT=0`.
- Brána `RELEASE_OK total=138,48s`, CoreTests `24/24`, `ARCHITECTURE_GATE verified=43/43`,
  installer `332E1A06…412564B5` (46,87 MB), `INSTALLER_EXIT=0`,
  `INSTALLED_EXE_VERSION=17.51.0.0`, `UNINSTALL[Glass Optimizer] 17.51.0`, native DLL
  `AA08129D…699F54DF` = táž DLL jako u zkoušky. `RUNTIME_HOST_SAFE_RETRY` v bráně je
  vlastní self-healing cesta (`MSB3030` → rebuild s project references), brána končí 0 a
  `RUNTIME_HOST_VERSION_GUARD_OK` potvrzuje verzi.

## 17.50.0 — 22. 11. 2026, Dávka 36 (vydáno a nainstalováno, commit `5531bfd`)
- **Žádný nový Rust kód, ABI `0x000D2700`.** Aplikační cesty začaly volat exporty z 17.48.0:
  `ListPowerSchemeGuidsAsync` → `TryGetPowerSchemeSnapshot()` (místo dvou `/list` spawnů na
  aplicování), `RestoreBalancedPowerPlanAsync` + AI obnova → `TrySetActivePowerScheme` s
  read-backem `TryGetActivePowerScheme`, `FlushDnsAsync` → `TryFlushDnsCache`.
  `ListPowerSchemeGuidsWithToolAsync` zůstává vědomě A/B baseline; nástroj je fallback.
- `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23 parity=ok`, `NATIVE_SETACTIVE reapplied=ok`
  (důkaz = idempotentní zápis již aktivního GUID), `SMOKE36_EXIT=0`. Zamítnuto po průzkumu:
  firewall read (dvojitá cache), `whoami /groups` (smyslem je elevovaný tok dítěte),
  `AutomaticManagedPagefile` put, `powercfg /aliases`, `schtasks /Create` guardu,
  `pnputil /remove-device`. Brána `RELEASE_OK total=124,32s`, installer
  `D1B854126763F23165488569A9C992675BB9C7A8A0DB5B37B87EDA031B0E9E43`, `InstalledVersion=17.50.0.0`.

## 17.49.0 — 22. 11. 2026, Dávka 35 (vydáno a nainstalováno, commit `696ab6a`)
- `spanky_set_task_enabled` píše `IRegisteredTask::SetEnabled`, tentýž slot jako
  `schtasks /Change`; `toggle nativeMs=3 toolMs=27`, `systemPrincipal=0x80041318 refused` —
  proto zůstávají `PowerPlanGuardService` (`/Create /F`) a `pnputil /remove-device` u
  nástroje.
- `analyzer-regression-gate.ps1` vrací 42 (`current=6549 baseline=3708`, vše AsyncFixer01 v
  cizích souborech) — zastaralý baseline vůči ~340 cizím dirty souborům, záměrně
  neaktualizován; `build-release.ps1` ho nekonzumuje.
