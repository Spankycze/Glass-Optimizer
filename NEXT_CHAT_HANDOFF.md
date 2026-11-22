# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~12:45 (Spankyvole), live gate potvrzen:
- **Zdroj 17.59.0** (bumpнула ho brána), **ověřené vydání 17.58.0**, **instalováno 17.58.0.0**
  (installer SHA `1F5D73128D2571FE49D855CFBC4900D78007613FB086DAA31FAEF8E0F13201BA`, 46,91 MB,
  `EXE_FILE=17.58.0.0`, `EXE_PRODUCT=17.58.0+a4a1326…`, `HKLM[SpankyhoOptimizer] Glass
  Optimizer=17.58.0`, nainstalovaná `Spanky.NativeCore.dll` `12683FA6F335AEB301DCEBEC…` =
  tatéž jako ve `src/…/Native/` i jako DLL, nad které běžel paritní harness; install dir je
  `C:\Program Files\Spankyho Optimizer` s mezerou, ne `SpankyhoOptimizer`.
- **Dávka 43 = commit `a4a1326`, bez nového ABI** (crate 13.8.0, `0x000D2D00`): 11 souborů,
  12 read-only míst převedených na již vydané `spanky_read_registry_value_utf8` a
  `spanky_read_registry_key_values_utf8` - `CatalogService.Part02`, `AppDetectionService`,
  `ShellToolkitService`, `AppThemeService`, `ShortcutAppearanceService`, `InputLatencyService`,
  `InterruptLatencyService`, `LegacyMultimediaTuningService`, `WriteAheadTransactionService`,
  `CursorThemeService` a nový sdílený `RustNativeCore.ValueOf(rows, name)`.
- Měřeno bez eskalace: uninstall chůze 3,4x-3,9x (`HKLM 145/435 24,5 ms vs 6,2 ms`,
  `HKLM32 166/498`, `HKCU 41/123`), deníkový tvar `APPLIED_DWORD targets=12 rounds=30 agree=11
  differs=0 noVerdict=1 5,2x`, `WIRED_PARITY points=13 checked=13 noVerdict=0 differs=0
  snapshotKeys=4 rows=33 snapshotDiffers=0`, `SERVICES keys=783 rows=6355 differs=0`.
- **Brána:** `RELEASE_OK total=134,90s`, `ARCHITECTURE_GATE verified=43/43`,
  `READONLY_CORE_GATE verified=24/24`. Objevila se v ní `MSB3030` na kopii Core.dll ve cestě
  `runtime-host-publish` - kompakt se staví bez self-contained hosta, brána doběhla zeleně;
  příště ověřit, jestli tam byla už před touhle dávkou, než to označíme za staré.
- **Změřené negativity, proto reverted:** existence celého klíče přes výchozí hodnotu vyšla
  `ratio=0,8` (`ContextMenuService.ClassicMenuEnabledAt`/`CommandEnabledAt` zůstávají managed).
  `GetValueKindSafe` NENÍ mrtvý - fallback v `ReadRuleValue` ho volá, jeho smazání rozbilo build.
- **Okamžitý další krok (dávka 44):** bodová čtení v čistých souborech bez nativní cesty -
  `AiSystemResourceManagerService.Catalog` (ř. 97-121 snapshot ImagePath/Type/Start + bodově
  `Enum\Count`, ř. 383-410 + `Parameters\ServiceDll`, ř. 437-443 `Start`), `WinhanceUiService`
  (ř. 28-33 `IsPromoted`, ř. 61-62 snapshot `Intl`), `PerformanceProfilesService` (ř. 49
  `ProcessorNameString`, ř. 457/477/516 `ACSettingIndex`). Managed zůstávají zapisující cesty
  s read-back (`StartupManagerService.Part03`), `ContextMenuService` a GTweak až úplně nakonec.
- **Pozor, co jsem v téhle relaci pokazil:** nejprve jsem vyslovil místa v `PowerPlanService.cs`
  a `WindowsClockService.cs`, které v repozitáři neexistují - inventuru je třeba vždy udělat
  grepem, ne z paměti. Reálný seznam je o dva řádky výš.
- **Recept, který drží commit čistý:** `git status --porcelain` tu lže (content filters),
  počítat `git diff --numstat`; cizí práci v témž souboru oddělí `git diff -U3 -- <file>` +
  `git apply --cached`, ale `-U3` filtr NESMÍSH na cizí blok, jinak se sloučí. Python zápis
  CRLF dokumentů musí psát `
` explicitně, jinak diff naskočí na stovky řádků. Vlastní
  blob se skládá z `git cat-file blob HEAD:<path>`. Elevovaný install nechává `$LASTEXITCODE`
  prázdný - úspěch se dokazuje až `EXE_FILE`/`HKLM`/hashem DLL.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): `SystemRepairDiagnostics
  Service.cs` (53/42), `WindowsModernizerService.Part02/03`, TFM `net11.0` napříč csproj,
  `.github/workflows/windows-build.yml`, smazané `.opencode/skills/ds-*`, ~330 dalších souborů
  a untracked testy. Do nich nesahat ani je nekommitovat.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`, allowlist 9/116
  a 43/43, striktní brány. Žádné nové diagnostické UI.
