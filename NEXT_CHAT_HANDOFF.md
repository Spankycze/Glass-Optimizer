# NEXT_CHAT_HANDOFF

Stav 22. 11. 2026 ~12:20 (Spankyvole):
- **Zdroj 17.58.0** (bumpнула ho brána), **ověřené vydání 17.57.0**, **instalováno
  17.57.0.0** (installer SHA
  `80580F6C99F53BA266252E15EA4957DFA66F7B4BD9915533109C5EFB22B8FB6C`, 46,90 MB,
  `EXE_FILE=17.57.0.0`, `EXE_PRODUCT=17.57.0+2ea7a9e…`,
  `HKLM[SpankyhoOptimizer] Glass Optimizer=17.57.0`, instalovaná
  `Spanky.NativeCore.dll` `12683FA6F335AEB301DCEBEC…9F4A59B0` = táž DLL jako ve `src/…/Native/`
  i jako DLL, nad které běžel paritní harness; `RELEASE_OK total=137,38s`,
  CoreTests `116/116`, QualityTests `43/43`, `ARCHITECTURE_GATE` v bráně pass).
- **Dávka 42 = commit `2ea7a9e`, bez nového ABI** (crate 13.8.0, `0x000D2D00`): zapojená
  bodová čtení `RegistryBackupStore` (dávková capture s lenivým handlem, `SaveOriginalAsync`,
  `IsOriginalStateRestoredAsync`), detekce `TweakFactory.Dword`, capture
  `AdvancedCenterService`, capture `MainWindow.SetStartupDelayAsync` a tři sondy
  `AudioEnhancementsTweakService`; Run inventura `WindowsModernizerService` jde celoklíčovým
  snapshotem. Nejvíc dávek na jednom místě, žádný nový Ruský kód.
- **Oprava dekodéru (důsledek měření, ne tušení):** `TryDecodeValue` parsil DWORD/QWORD
  `int.TryParse`/`long.TryParse` přes neznaménkový text jádra, takže hodnota od 2^31 výš
  (typicky `0xFFFFFFFF`) znamenala no-verdict – a v `Control Panel\Desktop` tím padalo
  celých 49 hodnot. Teď `uint`/`ulong` + `unchecked` cast na `Int32`/`Int64`, tedy tutéž
  odpověď jako `RegistryKey`; mění se jen cesta, která ji dá.
- Měřeno bez eskalace (harness jen čte): `BACKUP values=354 differs=0 nativeRefusals=0`
  (druhy `DWord:168 String:133 MultiString:29 Binary:17 ExpandString:6 QWord:1`),
  `ABSENT differs=0` + shodný chybějící klíč, `AUDIO endpoints=14 differs=0`,
  `STARTUPDELAY payloadEqual=True`, `DETECT dwordValues=168 differs=0 negativeValues=1`,
  `RUN snapshotRows=8 differs=0` (pořadí i množina), `AB_POINT reads=17700 nativeMs=262
  managedMs=1431 = 5,5x`, `AB_SNAPSHOT keys=13 nativeRows=managedRows=13500 54 ms vs 79 ms`.
- **Záměrně zůstává managed:** `TweakEngine.DetectRegistryHive` – jeden handle na skupinu cest
  a k tomu N bodových lookupů, přesně případ dávky 29, kde point-read prohrává. Řízená handleem
  zůstává writable recheck a read-back po zápisu. No-verdict vždy padá na managed čtení.
- **Okamžitý další krok (dávka 43):** `ServiceCatalogService.Scan` a
  `AppDetectionService.AddFromUninstall` potřebují stromový (ne point) registry export –
  inventorováno, nezahájeno; inventura mrtvých exportů mostu přes `NativeLibrary.TryGetExport`
  (grep přes `DllImport` nestačí). **Debloater/GTweak funkce až úplně nakonec.** Před
  jakýmkoli tvrzením o verzi znovu `get-live-project-state.ps1 -AsJson`.
- **Recept, který drží commit čistý:** cizí práci v souborech oddělí filtrovaný patch –
  `git diff -U3 -- <file>`, ponechat jen hunk s vlastní signaturou, `git apply --cached
  <patch>`; obešlo se tak 163 cizích řádků ve `MainWindow.Startup.cs` (Launchery tlačítka)
  a procesní port v `WindowsModernizerService.cs`. Python zápis CRLF dokumentů MUSÍ být s
  `newline='\r\n'` – opravný zápis CHANGELOGU s `newline=''` z něj udělal LF a diff naskočil
  na 440 řádků; odhalit se to dá `git diff --cached --numstat` (35/0 je správně).
  Elevovaný install přes `Start-Process -Verb RunAs` nechal `$LASTEXITCODE` prázdný, takže
  se úspěch prokazuje až `EXE_FILE`/`HKLM`/hashem DLL.
- Souběžná cizí práce v pracovním stromě (necommitnutá, zachovaná): TFM `net10.0` → `net11.0`
  ve `SpankyhoOptimizer.csproj`, procesní inventura v `WindowsModernizerService.cs`, WMI úklid
  v `NativeSystemProbeService.Part02.cs`, `Launchery` odebrání v `MainWindow.Startup.cs`,
  `PowerPlanGuardService.cs`, `WindowsActions.Part02.cs`, `FanProfileService.cs`,
  `AdaptivePowerRuntimeService.*`, ~330 dalších souborů a untracked testy.
- Neměnit: čtyři `Never` hodnoty time-off plánu (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v `PerformanceProfilesService`
  i `PowerPlanGuardService.BuildGuardScript`, `Contracts.cs`, `MainWindow.Workloads.cs`,
  `HardwareTelemetryBridgeService.Snapshot.cs`, `MainWindow.Regression.cs`, allowlist 9/116
  a 43/43, striktní brány. Žádné nové diagnostické UI.
