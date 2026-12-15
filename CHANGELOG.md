# Changelog

## 17.370.0
- **Odstranění bílého a černého probliknutí při zapínání a vypínání aplikace (`App.xaml`, `MainWindow`, `NativeTitleBarService`):**
  - **Tmavý výchozí motiv XAML Islandu (`App.xaml`):** přepnuto `RequestedTheme` z `Light` na `Dark`, aby XAML root a výchozí `SystemBackdropConfiguration` neblikaly světle při inicializaci ani při odpojení `RootGrid`.
  - **Nativní tmavý režim a DWM cloaking při startu (`NativeTitleBarService.Part02.cs`, `MainWindow.Part02.cs`, `MainWindow.Shell.cs`, `App`):** před `Window.Activate()` je nastaven `DWMWA_USE_IMMERSIVE_DARK_MODE` a okno zůstává zakloakované (`DWMWA_CLOAK = 1`, znovu potvrzené přes `Activate()`/`Activated`) až do připojení `DesktopAcrylicController` a prvního vykresleného Dark Glass snímku po `CompleteDeferredShellBackdrop` (s 450 ms pojistným časovačem).
  - **Čisté zavírání bez probliknutí (`AppWindow.Closing` / `Closed`):** před odpojením `OptimizerGlassBackdrop` a XAML stromu se okno okamžitě zakloakuje (`DWMWA_CLOAK = 1` + `DwmFlush()`), takže DWM nevykresluje prázdný bílý povrch během teardownu.

## 17.369.0
- **Kompletní úklid ověřeného mrtvého kódu (`shrink-anything`):**
  - **Odstraněny nepoužívané interní P/Invoke obálky a typy:** `TryBgFilterActiveIndices`, `TryBgStartupMatchesToken`, `TryBgShouldKeepPreferenceEntry`, `BgActivityRowKeyNative` (`RustNativeCore.TweakPreflight.cs`), `TryTelemetryBridgeIsSnapshotFresh` (`RustNativeCore.AiResourceTelemetry`), `TryAudioIsTrustedEndpointPath` (`RustNativeCore.SpicetifyAudio`), `TryTitleBarSetDwmU32Attribute` (`RustNativeCore.TitleBar.cs`), `TryScanPciInterruptSummary` + `PciInterruptSummaryNative` (`RustNativeCore.SystemProbesExt.cs`) a `ServiceRowViewModel` (`ComponentRowViewModels.cs`).
  - **Odstraněno 6 celých mrtvých servisních souborů a nepoužívané metody služeb (~1 050 řádků):** `LauncherGamingModeService`, `RuntimeHostNativeSessionPolicy`, mrtvý NIC affinity experiment v `InterruptLatencyService` (`InterruptLatencyService.Phases.cs`), `NativeNicTuningService.Part04.Phases2.cs`, `PowerShellCenterService.Profile.Phases3.cs`, `UsbHidInventoryService.Phases2.cs`, a nepoužívané metody v `PowerShellCenterService`, `PerformanceProfilesService`, `NativeNicTuningService`, `WindowsActions`, `WindowsFeatureStateService`, `WindowsModernizerService`, `NativeSystemProbeService`, `NetworkDiagnosticsService`, `ShellHealthService`, `CursorThemeService`, `AiCloudProfileService`, `GoogleDriveOAuthService`, `AiSystemResourceManagerService`, `LauncherCacheService`, `AiWorkloadContextPolicy` a `AiSharedWorkloadPolicy`.
  - **Oba Rust craty (`Spanky.RuntimeHost`, `Spanky.NativeCore`)** ověřeny přes `shrink-anything` s 0 mrtvými položkami.

## 17.368.0
- **Audit mrtvého kódu (`shrink-anything`) a oprava filtrů Debloateru:**
  - **Oprava prázdných tlačítek filtru v Debloateru (`MainWindow.Debloat.Part02.Phases2.cs`):** `DebloatUpdateFilterButtons` nebyla nikde volána, takže tlačítka `Doporučené` / `Vše` / `Vybrané` zůstávala prázdná bez počtů a aktivního zvýraznění; napojena do `DebloatUpdateCount`.
  - **Odstranění ověřeného mrtvého kódu:** odstraněny nepoužívané metody/funkce `RestoreDisabledCoreAsync` + `AiCloudProfileService.Part02.Phases.cs`, `CreateIosSpringEase` (`MainWindow.Motion.cs`) a `program_files_root` / `program_files_x86_root` (`Spanky.RuntimeHost/src/paths.rs`).

## 17.367.0
- **Kritická oprava detekce CPU topologie a bezpečnostních hranic v Rust `compositor_guard`:**
  - **Oprava zahozeného posledního fyzického jádra a L3 domény (`topology.rs`):** `GetLogicalProcessorInformationEx` vrací variabilní 48bajtové záznamy (`PROCESSOR_RELATIONSHIP`/`CACHE_RELATIONSHIP`), ale smyčka dříve kontrolovala plnou velikost unionu `SYSTEM_LOGICAL_PROCESSOR_INFORMATION_EX` (80 bajtů), čímž na 8jádrovém CPU zahazovala 8. fyzické jádro (`phys=7 log=14` místo `phys=8 log=16`) a na dual-CCD X3D mohla zahodit poslední L3 doménu. Opraveno na čtení 8bajtové hlavičky a typovaného záznamu bez přesahu — hry a pracovní zátěž nyní využijí všechna dostupná jádra (`work_mask=0x3FFF`, `dwm_mask=0xC000`).
  - **Omezení retry smyčky a kontrola hranic bufferu v `NtScanner` (`scanner.rs`):** `STATUS_INFO_LENGTH_MISMATCH` má horní limit 8 pokusů s minimálně dvojnásobným růstem a `read_unicode_name` kontroluje, že `UNICODE_STRING.Buffer` leží uvnitř snapshot bufferu.
  - **Bez úniku `disable_power_throttling` v `ForegroundTracker` (`smoothness.rs`):** `disable_power_throttling` se volá pouze tehdy, když je proces skutečně zaevidován k obnově při `Alt+Tab`.

## 17.366.0
- **Hloubkový audit a opravy AI Smoothness Engine (`compositor_guard` + `AI Runtime UI`):**
  - **Ochrana multi-procesových aplikací v popředí a automatická obnova I/O/RAM (`engine.rs`):** procesy stejné aplikace jako aktivní okno (např. podprocesy prohlížečů a Electronu) už nejsou na pozadí škrceny a při přepnutí okna se ihned obnoví; obecné procesy na pozadí vyžadují 2 po sobě jdoucí zatížené tiky před snížením I/O/RAM a po návratu do klidu (`< 3 %` CPU) se automaticky vrátí na výchozí prioritu místo trvalého setrvání v `VeryLow`.
  - **Spolehlivější `Alt+Tab` obnova v `ForegroundTracker` (`smoothness.rs`):** otevření procesu s `PROCESS_QUERY_INFORMATION` (fallback na `LIMITED`) pro spolehlivé `NtQueryInformationProcess(ProcessIoPriority)` a okamžité vypnutí `EcoQoS` při přepnutí okna.
  - **Ochrana proti oříznutí odznaků v UI (`MainWindow.AiSystemRuntime.Phases.cs`):** zkrácené popisky podmodulů a ořez dlouhého názvu procesu u `Boost:` (`<= 14` znaků bez `.exe`), aby se pás podmodulů nikdy neořezával ani na užším okně.
  - **Tray hover popup (`paint.rs` + `FanTrayIconService.Popup`):** rozšířená Dark Glass pilulka s jednoznačným popiskem `DWM OPTIMIZER · AKTIVNÍ` / `PAUZA` / `VYPNUTO`.

## 17.365.0
- **Chytřejší AI plánování bez smyček rollbacků a přesný přehled aktivních optimalizací (`ai_system` + `AI Runtime`):**
  - **Ukončení zbytečných smyček rollbacků (`ai_system/util.rs`, `discovery.rs`):** opakovaně selhávající nebo chráněné položky (`rollbacks >= 5`, případně `os error 5` / `Přístup byl odepřen` při `rollbacks >= 3`, např. `DPS`, `parport`, `sermouse`) přecházejí do 7denního backoffu / vyřazení, aby nezdržovaly AI od skutečných kandidátů.
  - **Přesná horní metrika `Aktivní AI` (`MainWindow.AiSystemRuntime.Part02.cs`):** místo zavádějícího `Uspané: 0` zobrazuje skutečný součet aktivních AI optimalizací (živý Smoothness Engine + uspané služby/úlohy) s rozpisem `Smoothness: X · Uspané: Y`.

## 17.364.0
- **Oprava cesty čtení `compositor-guard-status.json` v UI (`AiSystemResourceManagerService.cs`):** sjednocena cesta čtení živého stavu `WinCompositorGuard & AI Smoothness` na `%LOCALAPPDATA%\SpankyhoOptimizer\FanAgent\compositor-guard-status.json` (s fallbackem na `ProgramData`), aby UI ihned zobrazovalo živá data z běžícího `Spanky.RuntimeHost`.

## 17.363.0
- **Grafický DWM stav v tray popupu a živý přehled AI optimalizací v UI (`Spanky.RuntimeHost` + `MainWindow.AiSystemRuntime`):**
  - **Tray hover popup (`paint.rs` + `FanTrayIconService.Popup`):** přidána samostatná Dark Glass pilulka vpravo dole s barevným okrajem, horním specular odleskem a svítícím stavovým indikátorem (`DWM · AKTIVNÍ` smaragdově, `DWM · POZASTAV.` jantarově, `DWM · VYPNUTO` tlumeně).
  - **Živý stav v UI (`AI Runtime → Správa Windows`):** `Spanky.RuntimeHost` atomicky publikuje živý `compositor-guard-status.json`; každý přepínač v `Správa Windows` (Power Plan, WinCompositorGuard & AI Smoothness, Služby, Plánované úlohy, Ovladače/zařízení) nyní zobrazuje barevný stavový odznak (`AKTIVNÍ` / `HLÍDÁ` / `POZASTAV.` / `VYPNUTO`), živý popis aktuálně optimalizovaných položek a u `WinCompositorGuard & AI Smoothness` přehledný grafický pás všech podmodulů (`DWM GPU`, `Jádra`, `I/O & RAM`, `EcoQoS`, `Audio HIGH`, `Timer 0.5 ms`, `Quantum 0x26`, `Boost` aktivního okna).

## 17.362.0
- **AI Smoothness Engine v `Spanky.RuntimeHost` (`compositor_guard` + `smoothness.rs`):** plně automatické, AI-řízené a crash-recovery žurnálem jištěné zrychlení a zplynulení systému bez ručního nastavování:
  - **Adaptivní I/O a Memory priorita (`NtSetInformationProcess(ProcessIoPriority=VeryLow)` + `SetProcessInformation(ProcessMemoryPriority=Low)`):** automaticky tlumí diskové fronty a stránkování u těžkých procesů a kompilátorů na pozadí s okamžitou obnovou při přepnutí do popředí.
  - **Dynamický Timer Resolution (`NtSetTimerResolution` 0.5 ms):** aktivuje se automaticky jen ve hře (`game_active`) nebo při zátěži aktivního okna / DWM a po 15s klidu se sám uvolní.
  - **Event-driven Foreground Boost (`SetWinEventHook(EVENT_SYSTEM_FOREGROUND)` < 5 ms):** okamžitá reakce při `Alt+Tab` — aktivní okno dostane `ABOVE_NORMAL` + vypnutý EcoQoS, předchozí okno se ihned vrátí na původní prioritu.
  - **EcoQoS pro minimalizované těžké aplikace:** prohlížeče a Electron aplikace (`chrome`, `msedge`, `brave`, `firefox`, `code`, `slack` aj.) při minimalizaci přecházejí do `EcoQoS` + `BELOW_NORMAL` + nízkého I/O/Memory (hudba a hlasové hovory vyňaty) a při obnovení okna se ihned vrátí.
  - **Ochrana `audiodg.exe`:** izolace mimo vytížená pracovní jádra, vypnutý EcoQoS a `HIGH_PRIORITY_CLASS` proti praskání a DPC špičkám.
  - **Automatické `Win32PrioritySeparation` (`0x26` Short/Variable/3:1):** šetrně ladí výchozí Windows hodnoty (`0x02`/`0x18`/`0x1A`) bez přepisu vlastního ladění uživatele a s plnou obnovou v žurnálu při vypnutí nebo pádu.

## 17.361.0
- **Nativní Rust integrace WinCompositorGuard (`Spanky.RuntimeHost` + tray + UI AI Runtime):** kompletní Rust port jádra `LoreanXavier/WinCompositorGuard` (v1.1.7, MIT) v `native/Spanky.RuntimeHost/src/compositor_guard/*` — detekce CPU topologie (dual-CCD Ryzen X3D, multi-CCD, Intel hybrid P/E/LP-E), vyhrazení jádra pro `dwm.exe`, WDDM `REALTIME` GPU priorita pro `dwm.exe` a `BELOW_NORMAL` pro neaktivní GPU/compute procesy, neutralizace zaseklých `Priority 15` runaway vláken, ochrana shell/input-hook procesů před poklesem pod `NORMAL`, compiler governor, MMCSS `SystemResponsiveness` (`0 -> 10`), DWM stall auto-heal s backoffem a atomický crash-recovery žurnál s úplnou obnovou při vypnutí nebo pádu. Doplněn živý stav `DWM Guard aktivní / pozastaven / vypnutý` do tray hover popupu, přepínač do kontextového menu traye, přepínač zapnout/vypnout do UI sekce `AI Runtime → Správa Windows` (`AiSystemRuntimeConfig.CompositorGuardEnabled`) a upstream check skript `devtools/check-wincompositorguard-upstream.ps1`.

## 17.360.0
- **Zpevněná Dark Glass průhlednost tray hover popupu (`Spanky.RuntimeHost` + `FanTrayIconService.Popup`):** zvýšeno krytí layered okna z `226/255` (~89 %) na `242/255` (~95 % krytí / ~5 % jemná průsvitnost) se sladěným fade-inem `64→124→176→216→242`.

## 17.359.0
- **Jemná Dark Glass průhlednost tray hover popupu (`Spanky.RuntimeHost` + `FanTrayIconService.Popup`):** cílová průhlednost layered okna nastavena na `226/255` (~89 % krytí / ~11 % kouřové sklo) se sladěnou 5-krokovou fade-in křivkou `56→112→162→200→226`, při zachování ostré čitelnosti textu a read-back ověření `LWA_ALPHA`.

## 17.358.0
- **Dark Glass upgrade tray hover popupu (`Spanky.RuntimeHost` + `FanTrayIconService.Popup*`):** nativní Windows 11 zaoblení a stín přes `DwmSetWindowAttribute` (`DWMWCP_ROUND` + `DWMWA_BORDER_COLOR`, s fallbackem na `SetWindowRgn`); Dark Glass paleta karty (`#0D1522` / `#131E2E` / `#18263A` pro podkartu `FAN · RPM`, 1px horní specular odlesk, status indikátor se září); 4-úrovňová typografická hierarchie (zvýrazněná teplota CPU, tlumené popisky, pravé tabulární zarovnání `F1–F4` RPM); plynulý 5-krokový fade-in (`64→255`, ~100 ms přes `WM_TIMER` s okamžitým `KillTimer`) a lehký cursor-leave watchdog proti zaseknutému popupu při ztracené zprávě `NIN_POPUPCLOSE`. Aktualizován GDI pixel smoke (`1x/2x/3x` DPI) a doplněn Rust unit test (`Spanky.RuntimeHost` `155/155`, `0` Clippy warningů).

## 17.357.0
- **Motion & Dark Glass interakční polish (`MainWindow.Motion.*` + `App.xaml`):** `AnimateSidebarLiquidGlide` při rychlém přepínání zastavuje předchozí kompozitní animace (`Translation`/`Scale`/`Opacity`), aktualizuje `CornerRadius` při změně motivu a používá plynulejší 3-bodovou křivku průhlednosti a vyváženější spring (`dampingRatio 0.78/0.68`, `period 42/40 ms`); `AnimateDialogIn` a `AnimateDialogOutPhase` opraveny na centrovaný `CenterPoint` s fallbackem `440×240` (žádné škálování z levého horního rohu při prvním zobrazení) a doplněny o symetrický vertikální spring lift/slide (`Translation 10→0 / 0→6 px`); zjemněn spring u `AnimateLiquidPillEntrance` (se stopem předchozích animací) a haptický mikro-impuls `AnimateLiquidToggleLens` (`1.055×0.96`, `dampingRatio 0.68`); v `App.xaml` přidány Dark Glass focus ring zdroje (`FocusVisualPrimaryBrush`/`FocusVisualSecondaryBrush`).

## 17.356.0
- **UI polish Dark Glass (`App.xaml` + `MainWindow.MaterialButtons` + `ui-holistic-audit.ps1`):** sjednocena minimální čitelnost všech šablon v `App.xaml` nad 10.5 pt (`StartupRowTemplateV209`, `TaskRowTemplateV136`, `TweakVirtualRowTemplate`: mikro-badge `8.5`/`9`/`9.5`/`10.2` → `10.5`–`11`, zvednutý kontrast sekundárních popisků na tmavém skle `Opacity` `0.55–0.68` → `0.72–0.82`, čistší odsazení řádků a jednoznačná `AutomationProperties.Name`/`HelpText` u tlačítka odstranění); v `MainWindow.MaterialButtons` sdílená statická instance `FontFamily` bez per-button alokace, zřetelný translucentní hover stav u primary tlačítek (`BluePrimaryHoverSurface`), průsvitné disabled sklo (`GlassDisabledSurface`/`GlassDisabledEdge`) a `UseSystemFocusVisuals = true`; `ui-holistic-audit.ps1` rozšířen o kontrolu `minFont=10.5` i pro `App.xaml`. Ověřeny plné sady `CoreTests` (116/116), `Spanky.NativeCore` (917/917), `Spanky.RuntimeHost` (154/154) a `cargo clippy --all-targets` (`0` warningů).

## 17.355.0
- **0 Clippy warningů v `Spanky.RuntimeHost` a `DnsReadbackGuardSmokeAsync`:** odstraněno všech 5 Clippy varování v `Spanky.RuntimeHost` (`EppTickContext` a `EppTickState` místo 9-prvkového tuple a 10–13 argumentů v `tick_epp_tuner`/`tick_transition_and_heal`, odstranění prázdných řádků po atributu/doc komentáři v `epp/functions/part1.rs` a `tray/hover/part1.rs`); `DnsProfileService.RunReadbackGuardSmokeAsync` převedeno na čistý `async/await` bez 2× `.GetAwaiter().GetResult()`, v `SourceArchitectureTests` odebrán `DnsProfileService.Part02.Phases.Phases.cs` ze stropů `GetAwaiter/GetResult` (8 → 7 souborů, 17 → 15 výskytů).

## 17.354.0
- **Odstranění `GetAwaiter().GetResult()` v `FaultInjectionService` a sjednocení spouštění PowerShell 7:** `FaultInjectionService.ThrowIfInjected` převedeno na čistě synchronní cestu se sdíleným parserem pravidel (`TryResolveRule`/`ThrowImmediateRule`) bez alokace `Task` a bez `.GetAwaiter().GetResult()`; `MainWindow.PowerShellPage.OpenPowerShell7Async` sjednoceno na `ProcessRunner.StartDetached`; v `SourceArchitectureTests` odebrán `FaultInjectionService.cs` ze stropů `GetAwaiter/GetResult` (9 → 8 souborů, 18 → 17 výskytů). Ověřeno `rust-anything` (`analyze` nad `Services/`: `caution/defer`, C# `bridge` nepodporován) a `fast-anything` (`C#` pouze `Profile`, bez automatického `Replay/Swap`) — projekt už využívá vlastní nativní `Spanky.NativeCore` a `Spanky.RuntimeHost`.

## 17.353.0
- **Odstranění blocking sync-over-async dluhu a sjednocení spouštění procesů (`Services/` + `QualityTests`):** `NativeNicTuningService.CanReachInternet` převedeno z `TcpClient.ConnectAsync().Wait(...)` na `Socket.BeginConnect` s explicitním `WaitOne` (bez unobserved task exceptions); `NativeNicTuningService.Part03.RunNicCommandCore` převedeno z 6× `GetAwaiter().GetResult()` na událostní `OutputDataReceived`/`ErrorDataReceived` + `WaitHandle.WaitAny`; `DnsBenchmarkService.Phases` přejmenoval tuple prvek `Result` na `Probe`; přímá volání `Process.Start` v `SafeModeLauncherService`, `WindowsActions.Phases2`, `WindowsModernizerService.Part03` a `GpuDriverService.Part02` sjednocena přes `ProcessRunner.StartDetached`. V `SourceArchitectureTests` vyprázdněn `baselineMax` pro sync-over-async (8 → 0 souborů), zkrácen `knownDebt` pro přímý `Process.Start` (14 → 7 souborů) a odstraněny vyčištěné stropy `GetAwaiter().GetResult()` (11 → 9 souborů, 25 → 18 výskytů).

## 17.352.0
- **Rozklad všech zbývajících cílů >=30 napříč pásmy 150-299 (179 souborů, jedna vlna):** pásma 150-199 (103 souborů), 200-249 (52) a 250-299 (24) — member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=30 řádků (ověřeno band30.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.351.0
- **Rozklad všech zbývajících cílů >=40 napříč pásmy 150-299 (127 souborů, jedna vlna):** pásma 150-199 (66 souborů), 200-249 (49) a 250-299 (12) — member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=40 řádků (ověřeno band40.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.350.0
- **Rozklad všech zbývajících cílů >=50 napříč pásmy 150-299 (132 souborů, jedna vlna):** pásma 150-199 (77 souborů), 200-249 (34) a 250-299 (21) — member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=50 řádků (ověřeno band50.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.349.0
- **Rozklad všech zbývajících cílů >=60 napříč pásmy 150-299 (92 souborů, jedna vlna):** pásma 150-199 (42 souborů), 200-249 (32) a 250-299 (18) — member/phase helpery, handled návraty a stavové objekty, mj. přesuny celých těl metod do stejně-signaturovaných helperů a odstranění osiřelých docblocků po dříve přesunutých metodách (RustNativeCore.Probes.PowerTasks). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=60 řádků (ověřeno band60.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.348.0
- **Rozklad všech zbývajících cílů >=70 napříč pásmy 150-299 (74 souborů, jedna vlna):** pásma 150-199 (38 souborů), 200-249 (21) a 250-299 (15) — member/phase helpery, handled návraty a stavové objekty, mj. přesun celé vnořené třídy SampleProcessLoadState do vlastního souboru (AdaptivePowerRuntimeService.Tick.State) a rozdělení fault-case smoků GTweakPortCatalog na fáze A/B. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=70 řádků (ověřeno band70.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.347.0
- **Rozklad všech zbývajících cílů >=80 napříč pásmy 150-299 (97 souborů, jedna vlna):** pásma 150-199 (46 souborů), 200-249 (32) a 250-299 (19) — member/phase helpery, handled návraty, stavové objekty a partial rozdělení (mj. HardwareTelemetryBridgeService.Publish, SystemRepairDiagnosticsService.Scan, GTweakPortCatalog smoky, AiThirdPartyIdleAutomationService, SpicetifyService, MainWindow LianLi/Tools.RestoreHistory/PowerPlan.Cards/VisualQa/Navigation/OverviewReferenceMeters/WindowsModernizer/SectionCore/Defender/Shell, changelog popup, FanProfileService, AdaptiveCpuAccessDeniedCache, WindowsActions, AdaptivePowerRuntimeService, AdaptivePowerEppTuner, CpuTemperatureService, StartupAndSystemServices, StorageOptimizationService, InstalledAppService, NativeNicTuningService, TaskSchedulerService.Smoke, RustNativeCore probes, App/App.Lifecycle, AiCloudProfileService, ChrisTitusIntegrationService, PersistentHardwareCacheService, AiSystemResourceManagerService, ServiceCatalogService, TweakPreflightService, DataRootCleanupService, WindowsModernizerService). Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=80 řádků (ověřeno band80.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.346.0
- **Rozklad všech zbývajících cílů >=100 napříč pásmy 150-299 (65 souborů, jedna vlna):** pásma 150-199 (22 souborů), 200-249 (26) a 250-299 (17) — member/phase helpery, handled tuple návraty, stavové objekty a partial rozdělení vnořených tříd. Zahrnuje mj. GTweakMaintenanceService, MainWindow (DebloatProgress, SystemPageCache, LegacyTweaks, ComponentPages, OverviewDashboard včetně Chart/Cursor partialů, VisualQa, Regression, DnsBenchmarkPopup související cesty, PowerNetwork, Shell, ThemesPageCache, Motion, TopUpdaterBar, TweakVirtualization, ContextMenu), AiUnusedPnpDeviceOptimizationService, AiSystemResourceManagerService (TasksItem, Restore, Priority, Tasks, ServicesItemGate), HardwareTelemetryBridgeService, AdaptivePowerRuntimeService, TaskSchedulerComService související návaznosti, TweakEngine, AiStorageGuardianService související návaznosti, MtuOptimizerService, AdvancedCenterService, AiMaintenanceOpportunityPolicy ranking, GTweakPortCatalog smoky (DesktopIcons, StringTweak, Cabc, PointerPrecision, ServiceStart, DesktopLabelShadow, TypeOverlay), App.LaunchCore (legacy dispatch/window), SystemStateSnapshotService, RegistryBackupStore, PerformanceProfilesService, StartupManagerService, CatalogService PrivacyTweaks, AudioEnhancementsTweakService, SafeTempCleanupService, NetworkDiagnosticsService, CpuTelemetrySelectionReducer, GpuDriverService, AiForeground (NativeOwnedWindow smoke, ResponsePolicy), AiTweakRuntimeService a AiSelfOptimizationService související návaznosti. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=100 řádků (ověřeno bandall.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.345.0
- **Rozklad všech zbývajících cílů >=120 napříč pásmy 150-299 (79 souborů, jedna vlna):** pásma 150-199 (41 souborů), 200-249 (16) a 250-299 (22) — member/phase helpery, handled tuple návraty a stavové objekty pro capture-heavy lokální funkce a delegáty. Zahrnuje mj. AiSystemResourceManagerService (MaintenanceVerdict, Tick), AiTweakRuntimeService, MainWindow (OverviewReferenceMeters, SectionCore.Attach, Defender, LianLi, PowerShellCenter, TweakCards, Regression, DnsBenchmarkPopup, PowerPlan, StyledDialogs, VisualQa, OptimizationAdvisor), TaskSchedulerComService, TweakEngine, AiStorageGuardianService, AiUnusedLocationOptimizationService, AdaptivePowerEppTuner, App.Cli pipeline smoky, WindowsDefaultGuardService.Restore, SystemInsightService, RegistryBackupStore, TaskSchedulerService.Snapshots, AiThirdPartyIdleAutomationService, FanTrayIconService a AiSelfOptimizationService. Beze změny chování ani veřejných exportů (striktní release brána prošla, 0 warningů). V pásmech 150-299 zbývá 0 cílů s metodou >=120 řádků (ověřeno bandall.py; v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.344.0
- **Rozklad všech zbývajících cílů >=150 napříč pásmy 150-299 (34 souborů, jedna vlna):** GTweakPortCatalog smoky DesktopIcons/StartLayout předchozí vlny doplněny o StringTweakSmoke, ExplorerHomeSmoke, CabcSmoke, PointerPrecisionSmoke, RealtekIdleSmoke, SettingSyncSmoke, FilterKeysShortcutSmoke, RotatingLockScreenSmoke a ClassicMenuSmoke (stavové smoke helpery s fázemi a fault větvemi), RegistryBackupStore.TargetIdentitySmoke (identity/rejection/batch fáze), AiUnusedBluetoothOptimizationService (consent/main fáze Tick), AiSystemResourceManagerService.TasksItem/Blocked (gate/counts/publish fáze), AdaptivePowerRuntimeService.Tick (scan/report), TickPhases (fallback scan) a Part02 (sample/load/publish fáze TickAsync), SystemRepairDiagnosticsService.BadTweaks.Eval (native/managed) a Part02.Part02 (repair fáze A/B/C), WindowsModernizerService (snapshot/context/startup/task/service případy), WindowsDefaultGuardService.Restore (monitor/per-rule fáze), AiMaintenanceOpportunityPolicy.Phases3 (ranking setup/assertions), AiSelfOptimizationService (gate/measure), AiPowerControls.Part02 (content/attach přes live-view/build fáze), GpuDriverCenter.Part02.Part02 (deferred render fáze A-D), AiSystemRuntime.Part03 a Part03.Part02 (snapshot smoke fáze a actions shell/items/tail), SectionCore.Build.Phases (dispatch fáze 1-3), LianLi.Part03 (RGB studio header/controls/actions), StartupAndSystemServices.Part02 (load fetch/finalize/publish) a StartupManagerService.Part03.Part02.Part02 (delete větve registry/folder/task), FanProfileService.Core.Phases3 (target/readback/curve fáze), TweakEngine.Restore.Phases2 (per-intent + verify fáze), BackgroundActivity.Part02.Part02.Phases2 (card head/actions), StyledDialogs.Part02.Part02.Core (cancellable progress setup/flow), DebloatActions/TopUpdaterBar/ProcessRunner/GpuDriverCenter z předchozí vlny beze změny, VisualQa.Dialogs.Part02 (keyboard activation checks), VisualQa.Input.Part02.Part02 (page scroll resize/sections), VisualQa.SizeMatrix.Part02 (cursor layout try fáze), OverviewReferenceMeters.Part02 (gauge header/blocks/finish) a ExostenzaProgress (install flow). Beze změny chování ani veřejných exportů. V pásmech 150-299 zbývá 0 cílů s metodou >=150 řádků (v pásmu 300+ zůstává jen generovaná DnsBenchmarkCatalog tabulka).

## 17.343.0
- **Rozklad pásma 200-249 (závěrečná vlna, všechny zbývající cíle >=150, 19 souborů):** GTweakPortCatalog OneDriveNavSmoke, MultiStringSmoke, ThisPcFoldersSmoke, GallerySmoke a StartLayoutSmoke (stavové smoke helpery s fázemi a fault větvemi), App.Cli.Integrations (core/tail dispatch), MainWindow.DebloatActions.Part02 (dialog controls/render/layout nad stavovým objektem), MainWindow.TopUpdaterBar.Part02 (content/attach fáze), ProcessRunner.Part02.Part02 (streaming core), MainWindow.GpuDriverCenter (detect/live-header/hero/cards fáze), AiUnusedLocationOptimizationService (consent/main fáze), WindowsModernizerService (UI snapshot/context-menu/startup/task/service případy), AiSystemResourceManagerService.TasksItem (gate/restore-guard/trial fáze), AdaptivePowerRuntimeService.Tick (scan/report fáze nad stavovým objektem), SystemRepairDiagnosticsService.BadTweaks.Eval (native/managed větve), MainWindow.Navigation (routing/setup/body fáze ShowSectionAsync), DesktopUpdateNotificationWindow (layout/status/progress/buttons fáze konstruktoru), AiMaintenanceOpportunityPolicy.Phases3 (ranking setup/assertions) a AiSelfOptimizationService (gate/measure fáze). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 0 cílů s metodou >=150 řádků (max. člen nyní 148 řádků).

## 17.342.0
- **Rozklad pásma 200-249 (5. dávka, 5 souborů): MainWindow.OverviewDashboard.Gauge, FanTrayIconService.Popup.Part04, MainWindow.DebloatProgress, GTweakPortCatalog.ExeWarningsSmoke a MainWindow.SectionCore:** Gauge AnimateGauge (249 → caller 48 + Phases 245; missing-sample guard, labels vč. early-return handled, appearance, spark paint a finish fáze jako helpery, peak/min/refreshSpark předávány parametry), FanTray Popup Part04 RunHoverPositionSmoke (244 → caller 44 + Phases 231; hover pozice, anchor/DPI, menu tracking a dispatch/callback/icon/cleanup skupiny jako helpery), DebloatProgress RunDebloatProgressAsync (235 → caller 58 + Phases 241; shell, ClosePopup/Add jako metody a run body vč. try/catch/finally nad stavovým objektem, using CTS v calleru, Interlocked counter jako int[] holder), ExeWarningsSmoke (221 → caller 21 + Phases 153 + Faults 104; definice případy 1-10, mutační případy 11-15 a fault případy 16-22 nad stavovým objektem, sdílené failed/priorWrites jako pole stavu) a SectionCore ShowSectionCoreAsync (229 → caller 29 + Phases 239; shell vracející handled+navPhase, catalog fáze vracející tweakCacheKey/systemForeground/systemCatalogMs/deferSystemCatalog a render fáze jako helpery). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 18 cílů s metodou >=150 řádků.

## 17.341.0
- **Rozklad pásma 200-249 (4. dávka, 4 soubory): StartupAndSystemServices.StartupManagerService.Part03.Part02, StartupAndSystemServices.StartupManagerService.Part03, AiTweakMeasuredRuntime.Part02 a MainWindow.TweakVirtualization.Part02:** StartupManager Part03.Part02 SetEnabledAsync (231 → caller 70 + Phases 193; scheduled-task, startup-folder a registry-move větve jako helpery, guards/elevation i dispatch podle sourceKind zůstávají v calleru), StartupManager Part03 RunRegistryMoveCollisionSmoke (229 → caller 29 + Phases 133 + Phases2 125; collision/late-collision/strict-delete/inventory/rollback-guard/stale-inventory skupiny jako helpery), AiTweakMeasuredRuntime.Part02 EvaluateMeasuredAsync (231 → caller 29 + Phases 133 + Phases2 133; init/cleanup/sample/trial-start/eval fáze jako handled/tuple helpery nad stavovým objektem trial/sample) a vnořená třída TweakVirtualRowViewModel v MainWindow.TweakVirtualization.Part02 přeměněna na partial s Refresh/OnChanged členy přesunutými do nového souboru Part02.ViewModel (239 → caller 137 + ViewModel 128). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 23 cílů s metodou >=150 řádků.

## 17.340.0
- **Rozklad pásma 200-249 (3. dávka, 4 soubory): TweakEngine.Part06, AiMaintenanceOpportunityPolicy.Phases2, WindowsDefaultGuardService.Policy a MainWindow.OverviewStatusRegression:** Part06 ApplyTweakIntentAsync (233 → caller 65 + Part06.Phases 232; setup v calleru vč. scope, run body a rollback/cancel/failure větve jako helpery nad stavovým objektem, catch/finally/rethrow sémantika beze změny), AiMaintenanceOpportunityPolicy.Phases2 CheckOrderedIndicesCases (228 → caller 24 + Phases3 221; ranking případy vracející oldWin a quiet-epoch případy jako helpery), WindowsDefaultGuardService.Policy RunJournalContentionSmoke (238 → caller 47 + Policy.Journal.Phases 108 + Policy.Journal.Phases2 133; collision/concurrent/lease/seven-approvals fáze jako helpery, consentPath předáván z concurrent helperu, try/finally cleanup zůstává v calleru) a OverviewStatusRegression (232 → caller 56 + Phases 221; lokální funkce Reset/BuildCard/Complete/Check/Require/Loaded jako metody a dvě skupiny checků jako helpery nad stavovým objektem results/failed/snapshot). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 27 cílů s metodou >=150 řádků.

## 17.339.0
- **Rozklad pásma 200-249 (2. dávka): GTweakPortCatalog.WallpaperQualitySmoke a GTweakPortCatalog.ThemeModeSmoke:** WallpaperQualitySmoke (244 → caller 20 + Phases 135 + Faults 147; definice případy 1-5, mutační případy 6-10 a fault případy 11-18 nad stavovým objektem s in-memory delegáty, sdílené failed/oldWrites jako pole stavu) a ThemeModeSmoke (240 → caller 21 + Phases 112 + Faults 165; definice případy 1-2, mutační případy 3-8 a fault případy 9-19 nad stavovým objektem, sdílené failedCapture jako pole stavu). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 31 cílů s metodou >=150 řádků.

## 17.338.0
- **Rozklad pásma 200-249 (1. dávka): App.Cli.Repair a GTweakPortCatalog.PcHealthSmoke:** Cli.Repair DispatchRepairAsync (249 → caller 16 + Cli.Repair.Phases 116 + Cli.Repair.Phases2 150; smoke bloky rozděleny na dvě handled poloviny, pořadí i exit kódy beze změny) a PcHealthSmoke (246 → caller 21 + PcHealthSmoke.Phases 154 + PcHealthSmoke.Faults 127; definice případy 1-11, mutační případy 12-15 a fault případy 16-25 nad stavovým objektem s in-memory delegáty). Beze změny chování ani veřejných exportů. Z pásma 200-249 zbývá 33 cílů s metodou >=150 řádků.

## 17.337.0
- **Rozklad pásma 250-299 (15. dávka, závěrečná): GTweakPortCatalog.UarSmoke a GTweakPortCatalog.CeipSmoke:** UarSmoke (254 → caller 21 + UarSmoke.Phases 157 + UarSmoke.Faults 135; definice případy 1-11, mutační případy 12-16 a fault případy 17-25 nad stavovým objektem s in-memory delegáty, sdílené failed/beforeWrites jako pole stavu) a CeipSmoke (252 → caller 21 + CeipSmoke.Phases 150 + CeipSmoke.Faults 138; definice případy 1-11, mutační případy 12-15 a fault případy 16-25 nad stavovým objektem, sdílené failed/oldWrites jako pole stavu). Beze změny chování ani veřejných exportů. Tím je pásmo 250-299 s obří metodou >=200 řádků dokončeno (30/30 cílů).

## 17.336.0
- **Rozklad pásma 250-299 (14. dávka): TweakFactory.DwordSmoke a RegistryBackupStore.RestoreAllSmoke:** DwordSmoke (254 → caller 20 + DwordSmoke.Phases 147 + DwordSmoke.Faults 142; definice případy 1-2, mutační případy 3-9 a fault případy 10-19 nad stavovým objektem s in-memory delegáty, sdílené failed/beforeWrites jako pole stavu) a RestoreAllSmoke (254 → caller 19 + RestoreAllSmoke.Phases 139 + RestoreAllSmoke.Faults 145; případy 1-8 a 9-18 nad stavovým objektem calls/errors/invalid/succeeds). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývají 2 soubory s obří metodou >=200 řádků.

## 17.335.0
- **Rozklad pásma 250-299 (13. dávka): MainWindow.GlassStabilitySmoke a MainWindow.BackgroundActivity.Part02.Part02:** GlassStabilitySmoke (276 → caller 92 vč. zbývajících metod + Phases 100 + Phases2 149; lokální funkce Check jako statická metoda nad results/failures seznamy a skupiny checků native-card/shadow+gradient/acrylic-inventory/titlebar/popup-lifecycle jako helpery, report tail zůstává v calleru) a BackgroundActivity render panel (258 → caller 33 + Phases 114 + Phases2 179; header s filtrem, stats/notices vracející handled a karty fáze nad stavovým objektem render — přejmenování kvůli kolizi s loop proměnnou state). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 4 soubory s obří metodou >=200 řádků.

## 17.334.0
- **Rozklad pásma 250-299 (12. dávka): PerformanceProfilesService.ApplyCore a MainWindow.SectionCore.Build:** ApplyCore ApplyPerformancePowerProfileCoreAsync (252 → caller 38 + ApplyCore.Phases 204 + ApplyCore.Phases2 77; setup stavu vč. Report hlášení jako metody, run body (preflight/plan/settings/activate/verify/persist) a rollback větev jako helpery, catch rethrow i finally InvalidateCache zůstávají v calleru, guardCommitted větev vrací z rollback helperu) a SectionCore.Build BuildSectionPageAsync (276 → caller 68 vč. BuildSubSelector + Phases 190 + Phases2 77; dispatch řetěz podle klíče rozdělen na dvě handled poloviny se stejným pořadím). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 6 souborů s obří metodou >=200 řádků.

## 17.333.0
- **Rozklad pásma 250-299 (11. dávka): MainWindow.OverviewDashboard.LiveMetrics a MainWindow.Cursor:** LiveMetrics RunLiveMetricsSamplingAsync (273 → caller 68 + Phases 245; idle gate vracející tick/gpu/disk/activeOverview, sampling fáze vracející snapshot vč. gpu/disk/cpu/ram/network/generací/firstActiveSample a UI fáze vracející shouldBreak jako helpery, smyčka i delay zůstávají v calleru) a Cursor BuildCursorPage (282 → caller 77 vč. zbývajících členů + Phases 240; shell, preview-row/show-active/apply/refresh lokální funkce jako metody a packs fáze nad stavovým objektem). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 8 souborů s obří metodou >=200 řádků.

## 17.332.0
- **Rozklad pásma 250-299 (10. dávka): MainWindow.StyledDialogs.Part02.Part03 a TweakEngine.Restore:** StyledDialogs Part03 RunPowerProfileProgressPopupAsync (265 → caller 46 + Phases 136 + Phases2 154; shell, close gate/mount/queues v calleru, progress callback jako factory metoda a run body vč. try/catch/tail nad stavovým objektem, using CTS v calleru) a TweakEngine.Restore RestoreOriginalCoreAsync (286 → caller 67 + Restore.Phases 89 + Restore.Phases2 179; příprava batch řádků vracející canUse+builder, validace vracející případnou single-error odpověď (jinak null) a audit/restore loop jako helpery, errors list zůstává v calleru). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 10 souborů s obří metodou >=200 řádků.

## 17.331.0
- **Rozklad pásma 250-299 (9. dávka): MainWindow.CursorCommunityPopup a MainWindow.AiProgress:** CursorCommunityPopup ShowCommunityCursorPopupAsync (266 → caller 94 + Phases 236; setup stavu, shell deconstruction v calleru, resize handler, CloseDialog jako metoda, tlačítka vč. ApplySelectedCursorAsync jako metody a mount/await completion tail nad stavovým objektem, RebuildCommunityCursorCards voláno se stejnými argumenty) a AiProgress RunAiModulesProgressAsync (265 → caller 45 + Phases 154 + Phases2 148; shell, ClosePopup/SchedulePendingDrain/AppendLine jako metody a run body vč. try/catch/finally nad stavovým objektem, using CTS zůstává v calleru, atomické Interlocked countery jako int[]/long[] holdery). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 12 souborů s obří metodou >=200 řádků.

## 17.330.0
- **Rozklad pásma 250-299 (8. dávka): AiSystemResourceManagerService.ServicesItemGate a GTweakPortCatalog.LockScreenTimeoutSmoke:** ServicesItemGate EvaluateServiceGateAsync (262 → caller 30 + Phases 160 + Phases2 128; build post-controller inputu vracející cached vstupy, native gate větev a managed fallback jako helpery, using controller zůstává v calleru a dispatch TryEvaluate zůstává na stejném místě) a LockScreenTimeoutSmoke (261 → caller 21 + Phases 131 + Faults 166; definice případ 1, mutační případy 2-7 a fault případy 8-14 vč. compound/cancel/pre-cancelled nad stavovým objektem s in-memory delegáty, sdílené threw/oldWrites jako pole stavu). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 14 souborů s obří metodou >=200 řádků.

## 17.329.0
- **Rozklad pásma 250-299 (7. dávka): AudioEnhancementsTweakService.Part02.Part03 a UserFeatureProfileService.Smoke:** Audio permission-flow smoke (265 → caller 35 + Phases 126 + Phases2 177; mutex evidence, restore continuation, endpoint/partial, best-effort restore vracející attempted/restored/blocked/disconnected, cancellation, malformed journal vracející blockedJournals+valid a bounded journal file fáze jako helpery) a UserFeatureProfile fail-closed smoke (264 → caller 36 + Smoke.Phases 154 + Smoke.Phases2 131; setup vracející path/good/goodJson/loaded/stableStamp, atomic replace, exclusive writer, rejected (vrací počitadlo), boundary/BOM (vrací aktualizované počitadlo), oversized save a boundary-write/locked/plan fáze jako helpery, root try/finally cleanup zůstává v calleru). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 16 souborů s obří metodou >=200 řádků.

## 17.328.0
- **Rozklad pásma 250-299 (6. dávka): MainWindow.BackgroundActivity a MainWindow.StyledDialogs.Part02.Part02.Part02.Part02:** BackgroundActivity cache smoke (273 → caller 40 + BackgroundActivity.Phases 106 + BackgroundActivity.Phases2 201; setup vracející expander, cancel-before/queued, preference sonda, sample/freshness vracející probeHost/otherHost/sample/changedSample, loading gate, refresh gates, karty a cache-reuse fáze jako helpery) a StyledDialogs progress predicate smoke (266 → caller 31 + Phases 101 + Phases2 128 + Phases3 87; setup vracející overlaysBefore, setup-failure, success/cancelled predicate, duplicate single-flight, ignores-cancellation, verifier lock+loop a finishing-cancel fáze jako helpery, overlaysBefore předáván parametrem). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 18 souborů s obří metodou >=200 řádků.

## 17.327.0
- **Rozklad pásma 250-299 (5. dávka): MainWindow.ContextMenu.Part03 a MainWindow.Debloat.Part02:** ContextMenu.Part03 BuildContextMenuTweaker (265 → caller 31 + Phases 133 + Phases2 154; intro, toggles (16 přepínačů), rows/cache finalize a deferred řádky vč. lokální QueueContextMenuRow jako helpery, toggle lokály v deferred factories čtou z contextState polí, toggles/maintenance panely vrací rows helper) a Debloat.Part02 BuildDebloatPageAsync (265 → caller 27 + Phases 135 + Phases2 89 + Phases3 99; loading větev, rows snapshot, shell (repeater/list/filtry), lokální funkce Matches/CountSelected/UpdateCount/RefreshList/MakeFilterButton jako metody nad stavovým objektem a layout fáze). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 20 souborů s obří metodou >=200 řádků.

## 17.326.0
- **Rozklad pásma 250-299 (4. dávka): AiSystemResourceManagerService.TickWork a GTweakPortCatalog.StoreUpdatesSmoke:** TickWork RunMaintenanceTickAsync (270 → caller 70 + TickWork.Phases 141 + TickWork.Phases2 129; recovery, AI-off, security/window (vrací safeMaintenanceWindow) a scans fáze vč. lokálních scan funkcí a kind loopu jako helpery, persist/cloud/health tail i catch/finally lease logika zůstávají v calleru) a StoreUpdatesSmoke (268 → caller 21 + Phases 166 + Faults 139; definice/original případy 1-12, mutační případy 13-16 a fault případy 17-22 nad stavovým objektem s in-memory delegáty, sdílené failed/writesBefore jako pole stavu). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 22 souborů s obří metodou >=200 řádků.

## 17.325.0
- **Rozklad pásma 250-299 (3. dávka): WindowsDefaultGuardService.Policy.Part02 a AiTweakRuntimeService.Part02:** Policy smoke (298 → caller 54 + Policy.Phases 154 + Policy.Phases2 148; cancelled sondy, registry sémantika, timing/budget, backup/evidence a consent/green-ethernet skupiny jako helpery, sdílené byName/at předávány parametry/returnem) a AiTweakRuntime TickCoreAsync (275 → caller 36 + Part02.Phases 207 + Part02.Phases2 89; journal reconciliace, dispatch (feedback/restore/apply) vracející defs+enabled a health fáze jako helpery, ownership lease i gate finally zůstávají v calleru). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 24 souborů s obří metodou >=200 řádků.

## 17.324.0
- **Rozklad pásma 250-299 (2. dávka): GTweakPortCatalog.SpeechModelSmoke a AiSystemResourceManagerService.Tick:** SpeechModelSmoke (277 → caller 21 + Phases 192 + Faults 122; definice/original případy 1-10, mutační případy 11-17 a fault případy 18-25 nad stavovým objektem s in-memory delegáty, sdílené fault/oldApplies jako pole stavu) a AiSystemResourceManagerService.Tick TickAsync (283 → caller 66 + Tick.Phases 199 + Tick.Phases2 100; příprava, sub-tick pomocníci, gates vč. third-party ticku, cadence a decision fáze jako handled/tuple helpery, tail s maintenance lease a RunMaintenanceTickAsync zůstává v calleru). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 26 souborů s obří metodou >=200 řádků.

## 17.323.0
- **Rozklad pásma 250-299 (1. dávka): MainWindow.LianLi.Part02 a App.Cli.Pages:** LianLi.Part02 BuildFanRpmSurface (299 → caller 33 + Phases 230 + Phases2 90; top/slider/live-grid, akce a AI Smart toggle extrahovány nad stavovým objektem, lokální busy/suppress proměnné zůstávají v helpech svých lambd) a App.Cli.Pages DispatchPagesAsync (276 → caller 15 + Phases 145 + Phases2 147; smoke bloky rozděleny na dvě handled poloviny, pořadí i exit kódy beze změny). Beze změny chování ani veřejných exportů. Z pásma 250-299 zbývá 28 souborů s obří metodou >=200 řádků.

## 17.322.0
- **Rozklad AiThirdPartyIdleAutomationService.Part03 a FanProfileService.Core:** Part03 TickCoreAsync (508 → caller 64 + Part03.Phases 215 + Part03.Phases2 230 + Part03.Phases3 111; pre-try příprava, journal, gates, scans, recovery a apply fáze jako handled/tuple helpery, lease i pořadí early-returnů beze změny) a FanProfileService.Core RunAgentCoreAsync (614 → caller 65 + Core.Phases 206 + Core.Phases2 149 + Core.Phases3 180 + Core.Phases4 166; inicializace agenta a fáze smyčky head/sense/temp/control/post nad stavovým objektem, await-using lane/publisher zůstávají v calleru před smyčkou, mutex/finally/tray dispose beze změny). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní jen 1 generovaná datová tabulka.

## 17.321.0
- **Rozklad MainWindow.DnsBenchmarkPopup.Part02.cs:** 577 → caller 102 + DnsBenchmarkPopup.Phases 297 + DnsBenchmarkPopup.Buttons 145 + DnsBenchmarkPopup.Run 158. Shell dialogu (progress/results a apply panel), render výsledků, náhled resolver pickeru, tlačítka včetně rollbacku a běh benchmarku extrahovány jako helpery nad stavovým objektem popupu; lokální funkce ClosePopup nahrazena metodou DnsClosePopup nad stejným stavem. Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 3 (z toho 1 generovaná datová tabulka).

## 17.320.0
- **Rozklad App.LaunchCore a AiThirdPartyIdlePolicy.Part02:** App.LaunchCore (368 → caller 165 + LaunchCore.Phases 112 + LaunchCore.Phases2 156; cursor/MTU/section-soak/perf-trace smoky a zbývající smoke dispeče jako handled-helpery vracející bool, pořadí dispečů i Environment.Exit kódy beze změny) a AiThirdPartyIdlePolicy.Part02 (370 → caller 131 + Phases 268; obří podmínkové skupiny smoke metody extrahovány jako CheckIdlePolicyStartupCases/CheckIdlePolicyDecisionCases, fixtury předávány parametry). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 4 (z toho 1 generovaná datová tabulka).

## 17.319.0
- **Rozklad NicAdvanced a GTweakPortCatalog.ServiceStartSmoke:** MainWindow.PowerNetwork.NicAdvanced (389 → caller 113 + Phases 190 + AbTest 159; shell karty, toggle a A/B test jako helpery nad stavovým objektem karty) a GTweakPortCatalog.ServiceStartSmoke (315 → caller 20 + Phases 204 + Faults 149; smoke případy 1–13 a fault případy 14–20 nad stavovým objektem s fake SCM delegáty). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 8.

## 17.318.0
- **Rozklad DebloatActions, BadTweaks a AiMaintenanceOpportunityPolicy:** MainWindow.DebloatActions.Part02 (303 → caller 203 + Phases 127; smoke selekce a post-dialog potvrzení extrahovány, lokální funkce Render/ApplySelection/UpdateCount zůstávají v calleru a smoku se předávají jako delegáty), SystemRepairDiagnosticsService.BadTweaks (315 → caller 72 + BadTweaks.Phases 84 + BadTweaks.Eval 222; probes/registry/eval/final fáze s dříve spuštěnými souběžnými sondami) a AiMaintenanceOpportunityPolicy.Part02 (330 → caller 18 + Phases 130 + Phases2 228; smoke skupiny jako helpery, sdílené fixtury předávány parametry). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 9.

## 17.317.0
- **Rozklad MainWindow.DebloatActions.Part02.cs a AdaptivePowerEppTuner.cs:** DebloatActions (303 → caller 203 + Phases 127; smoke selekce a post-dialog potvrzení extrahovány, lokální funkce Render/ApplySelection/UpdateCount zůstávají v calleru) a EppTuner (342 → caller 196 + Phases 175; opportunity/cooldown guardy a fázový stroj jako int? helpery s časným návratem). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 10.

## 17.316.0
- **Rozklad MainWindow.StyledDialogs.Part02.Part02.cs a AiPowerTelemetryEvidenceSmoke.cs:** RunCancellableWithProgressAsync try/catch/finally přesunuto do generického helperu RunCancellableWithProgressCoreAsync (caller 66 + Core 277); smoke telemetrie rozdělena na 18 číslovaných skupin ve dvou Phases souborech (caller 32 + Phases 255 + Phases2 183, lokální funkce Check/Window jako statické metody, třída nově partial). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 12.

## 17.315.0
- **Rozklad MainWindow.CursorCommunityPopup.cs (638 → caller 268 + CursorCommunityPopup.Build 272 + CursorCommunityPopup.Part02 160):** shell dialogu a Rebuild karet extrahovány do BuildCommunityCursorShell/RebuildCommunityCursorCards (sdílený stav v CommunityCursorRebuildState), zbylé metody přesunuty do Part02; tlačítková a mount fáze zůstávají v ShowCommunityCursorPopupAsync kvůli zachytávání lokálů. Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 14.

## 17.314.0
- **Rozklad MainWindow.OverviewDashboard.GaugeSmoke.cs (543 → caller 40 + GaugeSmoke.Phases 132 + GaugeSmoke.Segments 167 + GaugeSmoke.Network 171 + GaugeSmoke.Readouts 151):** RunOverviewGaugeHotpathSmokeAsync rozdělena na materializaci, měření hotpathe, fill recovery, rolling window, segment/resource kontroly, skipped-frame a slow-tick regrese, síťové kontroly, legacy strip, detached readouts a header odolnost; lokální funkce Frame/VerifySegmentLevel/VerifyGaugeResources jako metody. Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 15.

## 17.313.0
- **Rozklad AiSystemResourceManagerService.Tasks.cs a MainWindow.AiSystemRuntime.Part02.cs:** Tasks (320 → caller 58 + TasksPhases 99 + TasksItem 222; collect/states/order/item fáze jako u Services) a AiSystemRuntime.Part02 (342 → caller 83 + AiSystemRuntime.Phases 293; runtime panel, scope, self+safety a guard repair jako helpery). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 16.

## 17.312.0
- **Rozklad MainWindow.Startup.View:** BuildStartupManagerAsync (374 → caller 153 + Startup.View.Phases 267); cold cesta, načtení dat, BuildRows, hero, delay+sekce a background fáze extrahovány do pojmenovaných helperů (immediateInsights předávány do BuildRows, startupDelayDisabled vrací hero fáze). Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 18.

## 17.311.0
- **Rozklad AiSystemResourceManagerService.Services.cs (662 → caller 155 + ServicesPhases 73 + ServicesItem 167 + ServicesItemGate 262 + ServicesItemTrial 133):** EvaluateServicesAsync rozdělena na fast-recovery sběr, výpočet pořadí kandidátů, per-service orchestrátor a fáze pre-gate/gate/pozorování/trial-start; break/continue/return ze smyčky jako flow kódy. Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 19.

## 17.310.0
- **Rozklad MainWindow.SectionCore:** ShowSectionCoreAsync (594 → caller 229 + SectionCore.Build 276 + SectionCore.Attach 158); sub-selector, key-build větve a attach-cache větve extrahovány do pojmenovaných helperů (returny jako handled příznak), shell a render tail zůstávají v orchestrátoru. Beze změny chování ani veřejných exportů; C# souborů >=300 řádků nyní 20.

## 17.309.0
- **Třetí vlna rozkladu obřích metod:** AiSystemResourceManagerService.Maintenance.cs (429 → 44 + MaintenancePhases 183 + MaintenanceVerdict 276; per-item try rozdělen na inspect/sample/verdict/apply fáze, break/continue jako flow kódy) a AdaptivePowerRuntimeService.Tick.cs (611 → 244 + TickPhases 270 + TickWorkingSet 154; SampleProcessLoad rozdělena na native/fallback větve, working-set čtení a metriky). Beze změny chování, ABI ani veřejných exportů; C# souborů >=300 řádků nyní 21.

## 17.308.0
- **Druhá vlna rozkladu obřích metod:** PerformanceProfilesService.Apply (411 → dispatcher 23 + ApplyCore 252 + ApplyPhases 219; lambda rozdělena na preflight, vytvoření plánu, smyčku nastavení a persistenci), AdaptivePowerRuntimeService.Part02 (517 → 174 + Part03/Part04; C# protějšek Rust ticku rozdělen do 6 fází) a TweakEngine.Part02 (446 → 60 + Part05–07; preflight, backup+transakce, per-item apply a commit extrahovány, break/continue převedeny na flow návratové kódy). Beze změny chování, ABI ani veřejných exportů; C# souborů >=300 řádků nyní 23.

## 17.307.0
- **První vlna rozkladu obřích souborů:** mechanickým dělením po členech odděleno 6 C# souborů (vč. vícedílného StartupAndSystemServices.SystemServices.cs se 4 třídami); extrahovány fáze z TickAsync v AiSystemResourceManagerService.Tick.cs (682 → 283 řádků, helpery v nových TickPhases/TickWork), z CLI dispatcherů App.Cli.Diagnostics/Ui/Tweaks/Pipeline/PowerNetwork (každá větev vlastní metoda) a z App.Smoke.cs (409 → 131, gaty v App.Smoke.Gates); Rust adaptive_power/runtime/tick.rs (538 → 196) rozdělen na orchestrátor + 6 fází v tick/phases.rs a tick/phases_epp.rs. Beze změny chování, ABI ani veřejných exportů; C# souborů >=300 řádků nyní 26 (z 39), Rust >=500 jen datová tabulka latin.rs.

## 17.306.0
- **Modularizace Rust modulů 500–599 řádků do podmodulů:** rozděleno 25 souborů (Spanky.NativeCore: tweak_engine_core_rules, ai_maintenance/observation a feedback, appx_inventory, adaptive_power_runtime_rules, tweak_history_rules, changelog, worker_ipc_security, shell_handlers, spicetify_rules, startup_manager_rules/tests, power_guard/tests, process_snapshot/write, ps_syntax_rules/syntax, default_guard, ai_fan, launcher_names, user_feature_profile/tests, tool_output/tests, recommended; Spanky.RuntimeHost: epp/samples, sampler, sensors, motherboard_sensors, tray/hover) na rodičovský modul + part1/part2 podmoduly, velké inherentní impl bloky děleny po metodách, inline testy do tests.rs; beze změny chování, ABI ani veřejných exportů. Výjimky zůstávají tick.rs (jediná obří metoda) a net_tables/fold/latin.rs (datová tabulka FOLD).

## 17.305.0
- **Modularizace Rust modulů ≥600 řádků do podmodulů:** rozděleno 17 souborů (Spanky.NativeCore: ffi_rules 876 ř. → 3 chunky, pdh_counters, network_diagnostics_rules, process_runner_rules, process_cpu_history, sensor_sanity_rules, crash_loop_guard, reg_batch_restore, telemetry_bridge_rules, adaptive_process_load, atomic_file, interrupt_latency, bcd_store; Spanky.RuntimeHost: power_plan_guard, hardware_bridge, time a epp/functions rozdělený po metodách jediného impl bloku) na rodičovský modul s typy/konstantami + part1/part2 podmoduly s funkcemi a impl bloky (pub(super)), inline testy přesunuty do tests.rs; beze změny chování, ABI ani veřejných exportů, rodič re-exportuje původní jména.

## 17.304.0
- **Třetí vlna modularizace C# do `partial` tříd:** rozdělení souborů v pásmu `300–399` řádků napříč `Services/`, `MainWindow.*`, `App.*` a `installer/` do menších partial souborů beze změny chování, ABI ani veřejných exportů.

## 17.303.0
- **Další vlna modularizace celé aplikace do `partial` tříd:** rozdělení zbývajících C# souborů v pásmu `400–499` řádků napříč `Services/`, `MainWindow.*`, `App.*` a `installer/` do menších partial souborů beze změny chování, ABI ani veřejných exportů.

## 17.302.0
- **Modularizace celé aplikace do `partial` tříd:** rozdělení zbývajících velkých C# souborů (`>= 500` řádků) napříč `Services/`, `MainWindow.*`, `App.*` a `installer/` do menších partial souborů beze změny chování, ABI ani veřejných exportů.

## 17.301.0
- **NativeCore:** pět shodných UTF-8 výstupních helperů sjednoceno do jednoho (`write_utf8_buffer` v `lib.rs`, bez změny ABI), odstraněn nepoužitý testovací import a seskupeny argumenty test helperu `resolve` (`clippy --all-targets -- -D warnings` bez varování), obnovena původní sémantika `spanky_ai_candidate_observation_start` v `ai_maintenance/observation.rs` (omezení kreditu na `min(60, required - 30)` a zachování `now_kind`).
- **Release guardy:** 5 statických guardů (`dev-cycle.ps1`, `desktop-update-notification-guard.ps1`, `tools/verify-native-service-actions.ps1`, `tools/verify-network-transition-batch.ps1`, `tools/verify-repair-parallel.ps1`) převedeno na `Get-SpankySourceText`, aby korektně pokrývaly rozdělené partial soubory.
- **Údržba: pět velkých souborů rozděleno do partials, beze změny chování a veřejných exportů:**
  - **`Services/TweakEngine.Part02.cs` (720 → 446 řádků) + nový `TweakEngine.Restore.cs`:** restore-original polovina (`RestoreIntent`, `RestoreIntentStillCurrent`, `RestoreOriginalAsync`, `RestoreOriginalCoreAsync`) oddělena od `ApplyCoreAsync`.
  - **`MainWindow.PowerPlan.cs` (796 → 252 řádků) + `MainWindow.PowerPlan.Details.cs` a `MainWindow.PowerPlan.Cards.cs`:** adaptivní detaily, ověření/oprava power guardu a doporučené/advanced karty (`QueuePowerRecommendedBatch`, `QueuePowerAdvancedBatch`) v samostatných souborech.
  - **`Services/PerformanceProfilesService.cs` (1206 → 174 řádků) + `.Apply.cs`, `.PowerCfg.cs`, `.Smoke.cs`:** apply profilu (4× AC `Never` časovače zachovány), powercfg/nativní helpery a aliasy, nativní a task mutation smoke.
  - **`Services/UserFeatureProfileService.cs` (783 → 256 řádků) + `.Save.cs`, `.Smoke.cs`, `.Migration.cs`** a **`Services/TaskSchedulerService.cs` (746 → 166 řádků) + `.Snapshots.cs`, `.Cache.cs`, `.Smoke.cs`, `.Safety.cs`:** uložení/migrace profilu a mutace, snapshoty, cache a dávková bezpečnost plánovaných úloh.
- **Nativní jádro `Spanky.NativeCore`:** nový `src/upgrade_table_tests.rs` (11 testů) pokrývá sdílené UTF-16 helpery `trim`/`fold_unit`/`is_space` — tabulku whitespace (U+200B se neořezává, U+00A0 a U+3000 ano), ASCII fast-path s hranicí `0x7F`/`0x80`, expanzní pravidla (`ß`, ligatury), surrogate halfy a invariant neměnné délky při foldování (`410/410` Rust unit testů).
- **Kontroly a mapa:** `SourceArchitectureTests` přesměrovány na nové partials (`MainWindow.PowerPlan.Details/Cards.cs`, `TweakEngine.Part03.cs`, `PerformanceProfilesService.Apply/PowerCfg.cs`) a na revidovaný seznam `Process.Start` dluhu (`AppUpdateService.Launch.cs`), žádná assertion neoslabena; `.gg-feature-map.json` má 30 featur / 5 oblastí a nově obsahuje i celou nativní vrstvu.

## 17.300.0
- **Odebrání Google OAuth a cloudové zálohy:**
  - **`MainWindow.AiSystemRuntime.cs` & `MainWindow.AiSystemRuntime.Part02.cs`:** odstraněna karta „Cloud a záloha“ (Google přihlášení, odhlášení, ruční synchronizace, načtení cloud paměti a přepínač cloud sync) i zbytečné čtení OAuth/cloud stavu při otevření stránky AI Runtime.
  - **`AiSystemResourceManagerService.cs` & `AiSystemResourceManagerService.Tick.cs`:** výchozí `CloudSyncEnabled = false` a odstraněno periodické nahrávání AI stavu na pozadí.
  - **`GoogleDriveOAuthService.cs` & `AiCloudProfileService.cs`:** odstraněna živá OAuth/HTTP/DPAPI/Drive komunikace (žádné síťové přenosy ani ukládání tokenů) při zachování čistých bezpečnostních/smoke kontraktů pro release bránu.

## 17.299.0
- **Vlna 15 migrace do `Spanky.NativeCore` (`ABI 0x000D9200` → `0x000D9300`):**
  - **`update_rules.rs` & `RustNativeCore.UpdateRules.cs`:** bezalokační nativní ověření oficiální vazby GitHub release manifestu (`spanky_update_has_official_github_binding` bez `Uri`/`string.Split` alokací) a deterministické srovnání .NET verzí (`spanky_update_is_newer_version`) pro `AppUpdateService` se zachovaným C# fallbackem (`399/399` Rust unit testů, `0` varování).

## 17.298.0
- Další vlny migrace logiky a optimalizací do nativního Rust jádra `Spanky.NativeCore` (**vlny 13–14, ABI `0x000D9000` → `0x000D9200`**, +2 nové moduly, +9 `extern "C"` FFI exportů, `397/397` Rust unit testů, `0` varování v Rustu i C#):
  - **Wave 13 (`0x000D9100`, `upstream_rules.rs`):** bezalokační validace 40znakových GitHub commit SHA a ZIP cest (`ValidateSnapshotZip` bez `string.Split` alokací), TTL 1 h pro `UpstreamUpdatePolicy.ShouldProbe` a 24h brána/verifikace pro `ChrisTitusIntegrationService`.
  - **Wave 14 (`0x000D9200`, `repair_diag_rules.rs`):** `#[repr(C)]` bitmaskové vyhodnocení 15 prahových pravidel `BadTweaksRegistry`, klasifikace kritických úloh údržby a výsledného stavu skenu pro `SystemRepairDiagnosticsService`.
- **Nativní `Spanky.RuntimeHost` & C# startup/UI:**
  - `tray.rs` a `ai_smart.rs`: nahrazeno `push_str(&format!(...))` za přímý zápis `write!` bez mezialokací `String` (`41/41` unit testů, 0 varování).
  - `App.LaunchCore.cs`, `App.Lifecycle.cs` a `MainWindow.PowerNetwork.Mtu.cs`: sjednocena zbývající `int.TryParse` volání na `NumberStyles.Integer` + `CultureInfo.InvariantCulture`.

## 17.297.0
- Další vlna migrace čisté byznys, parserové, rozhodovací a diagnostické logiky C# služeb do nativního Rust jádra `Spanky.NativeCore` (**vlny 9–12, ABI `0x000D8C00` → `0x000D9000`**, +20 nových modulů, +167 `extern "C"` FFI exportů, `389/389` Rust unit testů, `0` varování v Rustu i C#):
  - **Wave 9 (`0x000D8D00`):** `powershell_center_rules.rs`, `fan_profile_rules.rs`, `tweak_history_rules.rs`, `user_feature_profile.rs`.
  - **Wave 10 (`0x000D8E00`):** `spicetify_rules.rs`, `audio_tweak_rules.rs`, `startup_manager_rules.rs`, `process_runner_rules.rs`, `ai_resource_rules.rs`, `telemetry_bridge_rules.rs`.
  - **Wave 11 (`0x000D8F00`):** `adaptive_power_runtime_rules.rs`, `tweak_engine_rules.rs`, `ai_resource_ops_rules.rs`, `third_party_idle_rules.rs`.
  - **Wave 12 (`0x000D9000`):** `power_plan_guard_rules.rs`, `network_diagnostics_rules.rs`, `sensor_sanity_rules.rs`, `ps_syntax_rules.rs`, `tweak_engine_core_rules.rs`, `ai_journal_read_policy.rs`.
  - Všech 167 FFI vstupních bodů obaleno v `catch_unwind`, 0 produkčních `.unwrap()`/`.expect()`, 1:1 shoda `#[repr(C)]` layoutů a zachované bezpečné C# fallbacky pro starší DLL.

## 17.296.0
- Rozsáhlá migrace systémových, I/O, Registry a rozhodovacích C# služeb do nativního Rust jádra `Spanky.NativeCore` (**ABI `0x000D8400` → `0x000D8C00`**, 19 nových modulů, +75 `extern "C"` FFI exportů, `279/279` Rust unit testů, `0` varování v Rustu i C#):
  - **Služby, kurzory, shell & procesy (`0x000D8500`–`0x000D8700`):** `scm_query.rs` (`spanky_change_service_start_type`), `cursor_theme.rs` (DPI, validace/aplikace/reload kurzorů, desktop tapeta, `SHChangeNotify`), `unelevated_launch.rs` (`explorer.exe` token launch), `context_actions.rs` (Unicode clipboard + atomické vytváření souborů).
  - **HID & DWM (`0x000D8800`):** `lianli_hid.rs` (`LianLiSlInfinityService` HID ventilátory, PWM, ARGB, RPM) a `native_titlebar.rs` (`NativeTitleBarService` DWM/barvy/zaoblení/proby).
  - **Bezpečnost, USB, atomické I/O & Crash Guard (`0x000D8900`):** `worker_ipc_security.rs`, `usb_power.rs` FFI, `atomic_file.rs` (`CREATE_NEW` + `FlushFileBuffers` + `ReplaceFileW`/`MoveFileExW`), `crash_loop_guard.rs`.
  - **Paměť, policy, batch Registry, proby & AI runtime (`0x000D8A00`–`0x000D8C00`):** `memory_state.rs`, `tweak_policy.rs`, `reg_batch_restore.rs`, `tweak_preflight.rs`, `background_activity_rules.rs`, `shell_health.rs`, `context_menu_probe.rs`, `interrupt_latency.rs`, `nic_tuning_rules.rs`, `ai_tweak_runtime.rs`, `ai_security_health.rs`.
  - Všech 75 FFI vstupních bodů obaleno v `catch_unwind`, 0 produkčních `.unwrap()`/`.expect()`, RAII handle/HKEY/GDI guardy a zachované bezpečné C# fallbacky pro starší DLL.

## 17.295.0
- Doplnění NVMe APST/NOPPME AC ochrany do výkonového profilu **Spankyho Performance**:
  - **`PerformanceProfilesService.cs`:** při aplikaci profilu `Spankyho Performance` se nově pod `SUB_DISK` na AC nastavují a read-backem ověřují 5 NVMe parametrů (`Primary/Secondary NVMe Idle Timeout = 0`, `Primary/Secondary NVMe APST latency = 0 ms`, `NVMe NOPPME = Off`), čímž se brání `stornvme` resetům (Event ID 129) u NVMe řadičů při zachování všech 4 AC `Never` časovačů a bezpečného přeskočení na systémech bez těchto NVMe klíčů.

## 17.294.0
- Odstranění posledních 3 varování `CA2201` v `SpankyhoOptimizer.Core` (**0 varování napříč celou C# i Rust solution**):
  - **`TaskSchedulerComService.Part02.cs`:** ruční `throw new COMException(...)` nahrazeno za `Marshal.GetExceptionForHR(hr) ?? new InvalidOperationException(...)` pro přesné zachování COM/HRESULT mapování bez porušení `CA2201`.

## 17.293.0
- Dokončení 100 % deterministického `CultureInfo.InvariantCulture` parsování čísel v `Services`:
  - **`RustNativeCore.Probes.cs`, `RustNativeCore.Signing.cs`, `ShellHealthService.cs`, `StorageOptimizationService.cs`, `SystemInfoService.cs`, `SystemRepairDiagnosticsService.cs`, `WindowsModernizerService.Part03.cs`:** sjednoceno zbývajících 43 číselných `TryParse` nad nativními FFI, SMBIOS, registrem a CLI výstupy na `NumberStyles.Integer` + `CultureInfo.InvariantCulture` a doplněn `CultureInvariant` + `500 ms` timeout k dynamickému `Regex.Match` v `StorageOptimizationService.ParseFirstInt`.
  - Ověřen nulový počet varování a `push_str(&format!(` alokací napříč oběma Rust craty (`Spanky.NativeCore` `192/192`, `Spanky.RuntimeHost` `41/41`, `clippy --all-targets -- -D warnings` 0).

## 17.292.0
- Kompletní dokončení modularizace `native/Spanky.NativeCore/src/lib.rs` (`7 837 → 278` řádků, celkem `-97,2 %` oproti původnímu monolitu; beze změny FFI ABI):
  - Vyčleněno zbývajících 8 ucelených doménových modulů:
    1. `pnp_devices.rs` — SetupAPI / CM PnP enumerace, driver/device inventář, USB/HID a Intel Bluetooth řízení,
    2. `process_snapshot.rs` — `NtQuerySystemInformation` a ToolHelp snapshoty procesů,
    3. `net_adapters.rs` — IP Helper adaptéry, MTU, DNS/ICMP/firewall a NIC CIM pohledy,
    4. `scm_query.rs` — SCM stav/konfigurace/závislosti služeb a registr služeb,
    5. `system_probes.rs` — NVML, Lian Li HID tachometer, Authenticode, paměť/pagefile, identita systému a lokální tiskárny,
    6. `storage_volumes.rs` — pevné svazky, adresáře, NTFS komprese a temp sweep,
    7. `ffi_windows_bridges.rs` — FFI bridge vrstva pro BCD, Task Scheduler, Shell/EventLog, Appx, registr, audio a ver_info,
    8. `ffi_rules.rs` — FFI exporty pravidel, validátorů a formátovačů.
  - `lib.rs` nyní obsahuje pouze kořenové deklarace modulů, sdílený `Guid`, UTF-8/UTF-16 FFI buffery a kořenové unit testy (`cargo clippy --all-targets -- -D warnings` 0 varování, `192/192` testů).

## 17.291.0
- Deterministické `CultureInfo.InvariantCulture` parsování native/CLI výstupů v `Services` a vyčlenění `power_scheme.rs` v `Spanky.NativeCore`:
  1. **`CultureInfo.InvariantCulture` (`AtomicFileService`, `GameReadyCompatibilityService`, `GTweakPortCatalog.ServiceStartTransaction`, `PerformanceProfilesService`, `PrivilegedProcessRunner`, `RustNativeCore.Probes`, `RustNativeCore.Registry`, `RustNativeCore.Signing`):** sjednoceno 35 číselných `TryParse` volání nad nativními FFI a CLI výstupy na `NumberStyles.Integer` + `CultureInfo.InvariantCulture`.
  2. **Modularizace `Spanky.NativeCore` (`native/Spanky.NativeCore/src/power_scheme.rs`, `lib.rs`):** vyčleněna celá Win32 Power Scheme FFI vrstva (`spanky_read_ac_power_value_index`, `spanky_get_active_power_scheme`, `spanky_get_active_power_scheme_name_utf8`, `spanky_get_power_scheme_snapshot_utf8`, `spanky_set_active_power_scheme`, `spanky_write_ac_power_value_index`, `spanky_duplicate_power_scheme`, `spanky_delete_power_scheme`, `spanky_get_power_alias_rows_utf8`, `-368` řádků z `lib.rs`), sjednoceno duplicitní čtení `PowerReadFriendlyName` do sdíleného helperu a přidán unit test `write_guid_lowercase_matches_canonical_windows_scheme_guid`.

## 17.290.0
- Dokončení 100 % statických `[GeneratedRegex]` v `Services` a vyčlenění `pdh_counters.rs` v `Spanky.NativeCore`:
  1. **`[GeneratedRegex]` s `matchTimeoutMilliseconds: 500` a `CultureInvariant` (`DnsResolverCatalogService`, `GpuDriverService.Part02`, `GTweakToolsetService`, `PerformanceProfilesService.Part02`, `PowerShellCenterService`, `StartupAndSystemServices.SystemServices`, `SystemRepairDiagnosticsService`):** převedeno posledních 10 statických `Regex.Matches` na compile-time generované regulární výrazy (včetně `CultureInfo.InvariantCulture` u parsování portů v `DnsResolverCatalogService`) a doplněn `500 ms` timeout k dynamickému BCD regexu.
  2. **Modularizace `Spanky.NativeCore` (`native/Spanky.NativeCore/src/pdh_counters.rs`, `lib.rs`):** vyčleněna celá vrstva perzistentních PDH čítačů pro Disk, GPU a logická CPU jádra (`spanky_try_read_disk_pdh`, `spanky_try_read_gpu_pdh`, `spanky_try_read_logical_cpu_peak` + jejich `dispose` FFI exporty, `-504` řádků z `lib.rs`) se 2 novými unit testy (`191/191` testů v `Spanky.NativeCore`).

## 17.289.0
- Dokončení sdílené cache `SolidColorBrush` a `[GeneratedRegex]` v `MainWindow` + další modularizace `Spanky.NativeCore`:
  1. **Sdílená cache `ThemeColor(...)` (`MainWindow.CursorCommunityPopup.cs`, `MainWindow.Shell.cs`, `MainWindow.VisualQa.Dialogs.cs`):** nahrazeny poslední zbytečné alokace `new SolidColorBrush(...)` za sdílenou cache bez jakékoli změny vzhledu.
  2. **`[GeneratedRegex]` s explicitními timeouty (`MainWindow.Spicetify.cs`, `MainWindow.VisualQa.SizeMatrix.cs`):** převedeny poslední 2 statické regexy v `MainWindow` na compile-time generované regulární výrazy s `RegexOptions.CultureInvariant`.
  3. **Modularizace `Spanky.NativeCore` (`hid_probe.rs`, `smbios_memory.rs`, `lib.rs`):** vyčleněny vrstvy HID discovery (`spanky_find_hid_controller_path_utf8`) a SMBIOS memory/baseboard inventáře (`spanky_try_read_smbios_memory_inventory_utf8`, bezalokační `writeln!`, nový unit test `smbios_memory_inventory_parses_board_and_dimms`; celkem `-334` řádků z `lib.rs`).

## 17.288.0
- Dotažení `[GeneratedRegex]` pro zbývající statické vzory v `Services` a vyčlenění `scm_status.rs` v `Spanky.NativeCore`:
  1. **`[GeneratedRegex]` s explicitními timeouty (`PrivilegedProcessRunner.cs`, `WindowsActions.Part02.cs`, `PerformanceProfilesService.cs`):** převedeno posledních 8 pevných regexů v `Services` na compile-time generované regulární výrazy (včetně bezpečnostních allowlistů `netsh`, `powercfg`, `pnputil`).
  2. **Modularizace a zarovnané buffery (`native/Spanky.NativeCore/src/scm_status.rs`, `lib.rs`):** vyčleněny `read_scm_status_counts` a `read_scm_status_snapshot_utf8` (`-201` řádků z `lib.rs`), přechod na 8-bajtově zarovnaný `Vec<u64>` buffer pro `EnumServicesStatusExW` a bezalokační `writeln!` místo per-service `.to_string()`.

## 17.287.0
- Dokončení vlny `[GeneratedRegex]` v `Services`, sdílené cachování `SolidColorBrush` na horkých cestách Overview/TopUpdaterBar a další modularizace `Spanky.NativeCore`:
  1. **`[GeneratedRegex]` s `matchTimeoutMilliseconds: 500` (`PowerShellCenterService`, `SystemRepairDiagnosticsService`, `GhostUsbService`, `StorageOptimizationService`, `PerformanceProfilesService` + `Part02`):** převedeno 22 zbývajících statických runtime regexů na compile-time generované regulární výrazy s explicitními timeouty a `RegexOptions.CultureInvariant`.
  2. **Sdílená cache `SolidColorBrush` (`MainWindow.OverviewReferenceMeters.cs`, `MainWindow.OverviewReferenceMeters.Render.cs`, `MainWindow.TopUpdaterBar.cs`):** nahrazeny opakované alokace `new SolidColorBrush(...)` za sdílenou cache `ThemeColor(...)` bez jakékoli změny vzhledu.
  3. **Modularizace `Spanky.NativeCore` (`native/Spanky.NativeCore/src/cpu_topology.rs`, `lib.rs`):** vyčleněny FFI exporty CPU set topologie a high-resolution waitable timerů (`-112` řádků z `lib.rs`) s novým unit testem `parse_cpu_set_counts_tracks_cores_groups_and_efficiency_classes`.

## 17.286.0
- Compile-time `[GeneratedRegex]` s ReDoS timeouty v klíčových službách a modularizace `Spanky.NativeCore`:
  1. **`[GeneratedRegex]` s `matchTimeoutMilliseconds: 500` (`AppUpdateService.cs`, `GpuDriverService.cs`, `CatalogService.cs`, `PerformanceProfilesService.cs`):** nahrazeny statické runtime regexy za compile-time generované regulární výrazy s explicitními timeouty a `RegexOptions.CultureInvariant` (včetně HTML parsování Exostenza v `GpuDriverService`).
  2. **Modularizace `Spanky.NativeCore` (`native/Spanky.NativeCore/src/disk_probe.rs`, `lib.rs`):** vyčleněna celá vrstva enumerace fyzických disků a čtení teploty (`enumerate_physical_disks`, `read_disk_temperature`, `interface_detail_path`, `disk_bus_name`, `disk_instance_id`, `-324` řádků z `lib.rs`) se 2 novými unit testy.

## 17.285.0
- Paralelizace 11 nezávislých read-only statických preflight auditů v `build-release.ps1` (`ForEach-Object -Parallel -ThrottleLimit 8`) se zachováním všech výstupů a fail-closed chybových zpráv.

## 17.284.0
- Odstranění zbytečného 8s čekání v `ThemesPageCache` smoke testu a early-exit v `DetachedHostCleanupSmoke` (produkční 8s TTL beze změny):
  1. **`MainWindow.ThemesPageCache.cs` & `dev-cycle.ps1`:** `RunThemesPageCacheSmokeAsync` ověřuje úplně stejnou asynchronní cestu `Task.Delay` + `DispatcherQueue.TryEnqueue(Low, () => ExpireThemesCacheForEpoch(epoch))` s testovací prodlevou `250 ms` místo 8s spánku (`-7,75 s` z `ui-bundle`); produkční `ThemesPageCacheTtl = TimeSpan.FromSeconds(8)` zůstává 100 % zachováno.
  2. **`MainWindow.DetachedHostCleanupSmoke.cs`:** přidán early `break` v první smyčce hned po vyčištění `host` (stejně jako ve druhé smyčce).

## 17.283.0
- Vícejádrová Zstd komprese release payloadu a zkrácení zbytečných prodlev ve smoke testech (při zachování všech prahů a kontrol):
  1. **Vícejádrový `PayloadPacker` (`tools/PayloadPacker/Program.cs`, `build-release.ps1`):** zapnuta paralelní Zstd komprese (`ZSTD_c_nbWorkers`, 2–8 vláken), 1 MB výstupní buffer, `CultureInfo.InvariantCulture` a přímé spouštění sestavené `PayloadPacker.dll` místo opakovaného `dotnet run`.
  2. **Zkrácení pevných prodlev ve smoke testech (`MainWindow.Regression.cs`, `App.Cli.Pages.cs`, `MainWindow.GlassStabilitySmoke.cs`):** `RunCriticalSectionLeakAuditAsync` optimalizováno na 8 prewarm + 15 měřených cyklů (161 přechodů, stejné prahy RAM/handles), `RunNavigationTailLatencySmokeAsync` na 3 + 20 cyklů (40 přechodů) a zkráceny pevné `Task.Delay` v `GlassStabilitySmoke`.

## 17.282.0
- Další zrychlení striktní release brány bez oslabení jediné kontroly:
  1. **Paralelní `RuntimeHost` + `gui-publish` (`build-release.ps1`):** nezávislý Rust `Spanky.RuntimeHost` build nyní startuje paralelně s C# WinUI `dotnet publish`, se zachycením výstupu, kontrolou exit kódu, `FileVersion` a SHA-256 manifestu.
  2. **Enumerace zdrojů mimo `bin`/`obj` (`black-surface-audit.ps1`, `native-dll-system32-guard.ps1`):** nahrazen `Get-ChildItem -Recurse` za přímou enumeraci adresářů, která vůbec nevstupuje do vygenerovaných složek `bin`/`obj`.

## 17.281.0
- Zrychlení Rust release profilů, statických preflight auditů a release brány (při zachování 100 % bezpečnostních a funkčních kontrol):
  1. **Rust release profily (`native/Spanky.NativeCore/Cargo.toml`, `native/Spanky.RuntimeHost/Cargo.toml`):** přepnuto z jednovláknového `lto = "fat"` + `codegen-units = 1` na `lto = "thin"` + `codegen-units = 8` pro plné využití vícejádrového CPU (spolu s globálním `lld-link` v `~/.cargo/config.toml`).
  2. **Rychlé statické preflight audity (`black-surface-audit.ps1`, `native-dll-system32-guard.ps1`):** nahrazeno řádkové `Get-Content` + per-line regex skenování za předkompilovaný `[regex]` s rychlým `ReadAllText` / `IndexOf` pre-filtrem (stejné pokrytí souborů i porušení).
  3. **Optimalizace `build-release.ps1`:** přidán `--no-restore` u `InstallerUiTests` buildu a `system-cold-render-smoke` sjednocen na 1 ověřený průchod s 1 retry při přechodné chybě.

## 17.280.0
- Oprava nezarovnaného dereference v `Spanky.NativeCore`, dosažení 0 produkčních `.unwrap()`/`.expect()` v obou Rust cratech a 0 varování buildu v `SpankyhoOptimizer.csproj`:
  1. **Oprava alignment UB (`native/Spanky.NativeCore/src/lib.rs`):** nahrazen nezarovnaný `[0u8; size_of::<STORAGE_DEVICE_NUMBER>()]` + unsafe deref `*(number_bytes.as_ptr().cast::<STORAGE_DEVICE_NUMBER>())` za zarovnaný typovaný `STORAGE_DEVICE_NUMBER::default()`, a `[0u8; size_of::<GET_LENGTH_INFORMATION>()]` za typovaný `GET_LENGTH_INFORMATION::default()`.
  2. **0 produkčních `.unwrap()`/`.expect()` v obou Rust cratech (`lib.rs`, `ai_maintenance.rs`, `logging.rs`):** odstraněno všech 20 zbývajících produkčních `.unwrap()`/`.expect()` v `Spanky.NativeCore` (FFI DLL) a poslední `.expect(...)` v `Spanky.RuntimeHost` (`logging.rs` při spuštění logovacího vlákna).
  3. **0 varování v `SpankyhoOptimizer.csproj` a omezení dekódování ikon (`App.cs`, `DesktopStatusNotificationWindow.cs`, `DesktopUpdateNotificationWindow.cs`):** opraveno poslední `CA1806` u `int.TryParse` v `App.cs` s `NumberStyles.Integer` + `CultureInfo.InvariantCulture`; doplněn `DecodePixelType.Logical` + `DecodePixelWidth = 36` pro `AppLogo.png` v desktopových notifikacích.

## 17.279.0
- Audit, opravy a optimalizace Debloateru napříč C# a nativním Rust inventářem (bez živých Appx zásahů a bez změny vzhledu UI):
  1. **Časovač read-backu a `CA2016` (`DebloatService.cs`):** sjednocen 15s read-back timeout v `RemoveAsync` a `RestoreAsync` na `.WaitAsync(readbackDeadline.Token)` bez duplicitního časovače (0 `CA2016` varování v `SpankyhoOptimizer.Core`), odstraněny nepoužité `using` direktivy a formátování doby trvání v auditním journalu převedeno na `CultureInfo.InvariantCulture`.
  2. **Inkrementální refresh log a konzistentní klasifikace (`InstalledAppService.cs`):** `RefreshDetailFromFreshSummaryAsync` při malém počtu změněných balíčků (≤ 8, typicky Store update) dořeší jen chybějící loga (včetně `TryRebasePersistedLogo`) místo kompletního fallback skenu všech balíčků; `RestoreTarget` sjednoceno na `IsMicrosoftPackageName` pro balíčky `MicrosoftWindows.*`.
  3. **Nižší paměťová zátěž ikon a rychlejší filtrování UI (`DebloatRowViewModel.cs`, `MainWindow.Debloat.cs`):** přidán `DecodePixelType.Logical` + `DecodePixelWidth = 36` u `BitmapImage` pro 33×33 px ikony seznamu; `ApplyDebloatLogos` klíčuje loga podle `PackageFullName` (s fallbackem na `PackageName`) bez alokace `GroupBy`; odstraněn duplicitní počáteční bind `ItemsRepeater` a vícenásobné `source.Count(...)` průchody při výběru a vyhledávání.
  4. **Robustnější a rychlejší nativní inventář (`native/Spanky.NativeCore/src/appx_inventory.rs`):** jednotlivý nečitelný balíček v `read_rows` už neshazuje celý nativní scan do managed fallbacku (zrušení přes `cancel` zůstává zachováno), `resource_name` běží bez alokace `String` a `resolve_explicit_logo` vybírá nejlepší variantu jedním průchodem `O(N)` bez `Vec` a `sort_by`; doplněny 2 unit testy.

## 17.278.0
- Převod zbývajících čistých Win32 paměťových služeb do nativního Rust jádra (`Spanky.NativeCore` ABI `0x000D8400`, nulová změna vzhledu):
  1. **`MemoryPressureService` v Rustu (`memory_pressure.rs`, `RustNativeCore.MemoryPressure.cs`):** exporty `spanky_is_window_background` (`IsIconic` / `GetForegroundWindow`) a `spanky_trim_current_working_set` (`K32EmptyWorkingSet`) převzaly nativní obsluhu pozadí okna a soft working-set trimu bez C# P/Invoke na horké cestě.
  2. **`GTweakMemoryPurgeService` v Rustu (`memory_purge.rs`, `RustNativeCore.MemoryPurge.cs`):** export `spanky_purge_memory_caches` převzal `OpenProcessToken` + `LookupPrivilegeValueW` + `AdjustTokenPrivileges` + `NtSetSystemInformation` (file cache + standby list) do Rustu bez `GCHandle.Alloc(..., Pinned)` v C#.

## 17.277.0
- Další vlna odstranění produkčních panic cest v obou Rust cratech (`Spanky.RuntimeHost`, `Spanky.NativeCore`) a pokračující modularizace `AI System Runtime`:
  1. **Adaptivní Power Engine bez `.expect(...)` (`adaptive_power/epp.rs`, `adaptive_power/runtime.rs`):** odstraněno všech 8 produkčních `.expect(...)` větví při preflightu/trialu EPP tuneru, aktivním plánu a tepelném logování (nahrazeno přímým pattern matchingem `let Some(...)` / `if let`).
  2. **NativeCore (`usb_power.rs`):** odstraněno produkční `.unwrap()` při alokaci heap bufferu čtení registru přes `Option::insert`.
  3. **Modularizace `AI System Runtime` (`ai_system_win32.rs`, `ai_system.rs`):** vyčleněna Win32 registry/provenance vrstva (`read_service_start`, `write_service_start`, `split_executable`, `trusted_direct_file`, `validate_service_provenance`, `validate_driver_provenance`, `ServiceRegistryRow`) do samostatného modulu `ai_system_win32.rs` (-231 řádků z `ai_system.rs`; celkem -763 řádků rozděleno do 3 modulů).

## 17.276.0
- Odstranění produkčních panic cest v `Spanky.RuntimeHost`, další modularizace `ai_system` a 0 varování v `Spankyho.QualityTests`:
  1. **Bezpečný fallback bez paniců (`ai_smart.rs`, `power_plan_guard.rs`):** odstraněno všech 6 produkčních `assert!`/`.expect(...)` v `CurrentCultureNumbers`, `locale_text`/`locale_string`, `AiSmartDateTime::to_roundtrip` a `baseline_label` (nahrazeno bezpečným fallback formátováním a `if let Some(...)`); odstraněny 2 `.expect(...)` větve při parsování GUID tabulky v `power_plan_guard.rs`.
  2. **Modularizace `AI System Runtime` (`ai_system_policy.rs`, `ai_system.rs`):** vyčleněny čisté doménové politiky, brána tichého okna (`SafeWindowGate`), `Baseline`, `AiSystemHealthFingerprint` a validace cest do samostatného modulu `ai_system_policy.rs` (-320 řádků z `ai_system.rs`).
  3. **Kvalita testů (`SourceArchitectureTests.cs`):** odstraněna zbývající `MA0023` varování u regexů přes `RegexOptions.ExplicitCapture` a pojmenované skupiny.

## 17.275.0
- Snížení SSD zápisů a CPU režie `AI System Runtime` (`Spanky.RuntimeHost`) a dočištění varování analyzátorů:
  1. **Kompaktní ownership journal a fast-path `persist_items` (`ai_system_types.rs`, `ai_system.rs`):** zápis `ai-system-runtime-items.json` převeden na kompaktní JSON (`save_items_compact`) a `persist_items` v běžném případě ověřuje shodu revize přímým porovnáním bajtů bez zbytečné deserializace a dvojité serializace všech položek (s plným sémantickým fallbackem při zásahu jiného procesu).
  2. **Strukturální cooldowny (`ai_system.rs`):** doplněny 3 nejčastější strukturální důvody (`task není povolený`, `služba není v Automatic/Demand stavu`, `Native snapshot nemá verdikt`) do 120min cooldownu místo opakovaného sondování každých 20 minut.
  3. **Kvalita testů (`SourceArchitectureTests.cs`):** odstraněna zbývající `MA0009` varování u regexů.

## 17.274.0
- Oprava dvou klíčových blokací v `AI System Runtime` (`Spanky.RuntimeHost`) a vyčištění analyzer varování:
  1. **Obnova přerušeného `ServiceStop` (`ai_system.rs`):** `perform_service_restore` nyní při obnově služby (např. `DPS`) správně připouští stav `observed.start == original` se zastavenou službou (`service_start_allows_restore`), místo aby ji trvale odmítal jako cizí změnu a držel celý AI engine v `recovery_required`. Cizí změny (např. externí `Disabled`) zůstávají striktně chráněné.
  2. **Validace `ImagePath` kernel driverů (`ai_system.rs`):** přidána normalizace standardních NT/Windows prefixů `\SystemRoot\...` a relativního `System32\...` (`normalize_system_image_path`) před striktní kanonizací cílového souboru v `System32\drivers`, čímž se odemklo 7 legitimních ovladačů z `DRIVER_ALLOWLIST`.
  3. **Kvalita testů (`SourceArchitectureTests.cs`):** doplněny explicitní regex timeouty (`MA0009`).

## 17.273.0
- Oprava živých provozních závad v `AI System Runtime` a adaptivním `Power Planu`, odlehčení startu UI a modularizace Rust hosta:
  1. **AI System Runtime (`ai_system.rs`):** bezpečná obnova z konfliktu revize ownership journalu (`reload_journal_from_disk`) při ne-mutačním zápisu nebo před OS mutací místo trvalého uzamčení v `write_faulted`, při zachování striktního fail-closed chování po rozběhlé OS mutaci.
  2. **Automatický Power Plan (`adaptive_power/ownership.rs`, `runtime.rs`):** rozpoznání kanonického základu vlastního profilu `Spankyho Performance` a návratu na `original` pro odblokování potlačených dynamických pák (`CPMINCORES`, `PERFINCTHRESHOLD`, `PERFDECTIME`) po aktualizaci plánu, při zachování respektu k ručním zásahům uživatele i všech 4 AC `Never` časovačů; odstraněny zbývající `.expect(...)` větve v `ownership.rs`.
  3. **Start UI (`App.cs`, `MainWindow.cs`):** sloučení post-activation údržby do jediné odložené sekvenční pipeline (2,5 s) a odložení startovního warmup metadat/sítě (450 ms) mimo první vykreslení okna.
  4. **Kódová hygiena (`Spanky.RuntimeHost`):** vyčlenění statických allowlistů a katalogu volitelných funkcí Windows z `ai_system.rs` do samostatného modulu `ai_system_catalog.rs`.

## 17.272.0
- Komplexní hloubková optimalizace napříč aplikací (výkon a systémové prostředky,
  `AI Performance Engine`, automatický `Power Plan` pro Ryzen 7 3700X / X570 /
  RTX 3060 Ti / Windows 11):
  1. **Výkon a systémové prostředky (`Spanky.NativeCore`, WinUI 3 UI):**
     zero-allocation PDH CPU peak (`spanky_try_read_logical_cpu_peak`), plochá
     arena procesových názvů a sjednocený `NtQuerySystemInformation` průchod s
     ověřením zarovnání `ImageName.Buffer` v `lib.rs`; oprava úniku WinRT COM
     `CompositionScopedBatch` a race condition v `MainWindow.Motion.cs`;
     kompletní úklid updater timeru/storyboardu/bitmapy a sidebar lens v
     `MainWindow.Lifecycle.cs`; odložení těžké fáze `IdlePrewarmService` (5,2 s)
     mimo kritické startovní okno; znovupoužití nacachovaného `AppWindow` a
     `HWND` v `MainWindow`.
  2. **AI Performance Engine (`Spanky.RuntimeHost`):** kompaktní atomický zápis
     health souboru s fingerprintem a 60s heartbeatem (`ai_system.rs`,
     `ai_system_types.rs` — konec zápisů každých 1,5 s); Schmitt-trigger
     hysteréze tichého okna (`<= 18 %` vstup, `18–24 %` držení, `> 24 %` /
     `>= 35 %` exit) + 45s post-game hold; adaptivní cooldown strukturálně
     blokovaných kandidátů (120 min místo 15 min), zero-allocation `item_index`
     a podmíněný `dirty` zápis; adaptivní intervaly `smoothness.rs` (45 s při
     hře a klidném `Normal`, přeskočení disk PDH při hře) a `fan_agent.rs`
     (metadata cache pro `fan-profile.json`, adaptivní `loop_delay` při
     zachování 1s tepelné ochrany `>= 70 °C` a adaptivní AI dispatch).
  3. **Automatický Power Plan (`Spankyho Performance`, parita C# i Rust):**
     dynamické core parking pro Zen 2 2×CCX (`CPMINCORES` 25 % Idle / 50 %
     Balanced / 100 % Performance), vyladěné prahy boostu proti idle šumu
     (`PERFINCTHRESHOLD` 35 % / 20 % / 10 %, `PERFDECTHRESHOLD` 12 %,
     `PERFCHECK` 30 ms v Idle, `PERFDECTIME` 3 v Balanced, `LATENCYHINTEPP` 10)
     a oprava chyby neaplikované rampy při změně režimu se shodným EPP/Boost.
     Zachován jediný plán, bez trvalého EPP 0 a všechny 4 AC `Never` časovače.

## 17.271.0
- Výrazné zlepšení účinnosti `AI System Runtime` v Rust `Spanky.RuntimeHost`
  (`native/Spanky.RuntimeHost/src/ai_system.rs`):
  1. Oprava `split_executable` pro standardní neuvozovkované `System32` služby
     s argumenty (`C:\WINDOWS\System32\svchost.exe -k ...`) při zachování
     fail-closed odmítnutí nejednoznačných cest s mezerou v adresáři — odemčeno
     14 legitimních `svchost` služeb z allowlistu (včetně běžící `DPS`,
     `WdiSystemHost`, `WdiServiceHost`, `MapsBroker`, `GraphicsPerfSvc`).
  2. Realistické `safe_window` (`MAX_QUIET_LOAD` 5 % → 18 %, bez tvrdé blokace
     na `real_idle` při klidném ne-herním desktopu) a zachování rozběhnuté
     baseline přes krátké přechodné CPU špičky (reset jen při hře nebo vypnutí).
  3. Měřitelný RAM benefit (`MIN_RAM_BENEFIT_MIB` 128 → 16 MiB) uznávaný při
     A/B/A ověřování, pokud nenastane CPU regrese.
  4. Rychlejší hledání akceschopných kandidátů v `discover_one` (přeskočí až 8
     blokovaných/cooldown položek za tick, stále nejvýše 1 mutace na tick).

## 17.270.0
- Globální Liquid Glass polish pro všechny sekce aplikace:
  1. Centrální skleněné tokeny (`MainWindow.Glass21.cs`): 3-stop diagonální
     Fresnelovy skleněné okraje (`GlassEdgeBrush`, `GlassBlueEdgeBrush`), bohatší
     hloubka hlaviček a vyvýšených panelů (`GlassSurfaceElevatedBrush`,
     `GlassHeroSurfaceBrush`) a čitelnější skleněný hover/stisk.
  2. Tlačítka a plovoucí lišta (`MainWindow.MaterialButtons.cs`,
     `MainWindow.Shell.Part02.cs`): diagonální Fresnelovy okraje na primárních i
     sekundárních tlačítkách napříč všemi sekcemi a zaoblená skleněná `ActionBar`.
  3. Karty tweaků (`MainWindow.TweakCards.cs`): skleněné čipy ikon se zaoblením
     a Fresnelovým okrajem, zaoblené řádky v ne-kompaktním režimu.

## 17.269.0
- Liquid Glass GPU animace inspirované `MasterKPG/rust-glass` přes nativní
  `Microsoft.UI.Composition` (respektují nastavení animací, 0 % zátěž v klidu):
  1. Klouzavá skleněná pilulka v levém menu (`AnimateSidebarLiquidGlide` v
     `MainWindow.Motion.cs`, napojení v `MainWindow.Shell.Part02.cs`): sdílená
     průsvitná skleněná kapka s Fresnelovým okrajem se při přepnutí sekce
     pružinově přelije ze staré na novou položku bez zásahu do layoutu tlačítek.
  2. Pravá GPU pružina (`SpringVector3NaturalMotionAnimation`) pro vstup dialogů
     a vynoření horního updater pillu (`AnimateLiquidPillEntrance`), plus plynulý
     přechod ukazatele průběhu v `MainWindow.TopUpdaterBar.cs`.
  3. Optická čočka na přepínačích (`AnimateLiquidToggleLens` v
     `MainWindow.ToggleStyle.cs`) při přepnutí a směrový Fresnelův okraj na
     aktivní položce menu i horním updater pillu.

## 17.268.0
- Horní Dark Glass dot-matrix updater a vizuální vylepšení Přehledu:
  1. Horní updater pill (`MainWindow.TopUpdaterBar.cs`, `MainWindow.UpdateNotifications.cs`,
     `MainWindow.HeroDragRegion.cs`, `MainWindow.OverviewDashboard.Gauge.cs`,
     `MainWindow.Glass21.cs`): vycentrovaná Dark Glass dot-matrix pilulka v horní
     liště zobrazená pouze při dostupné aktualizaci, české texty (`Aktualizace`,
     `Aktualizuji` s ukazatelem průběhu a procenty, scramble animace `Restartuji...`),
     passthrough drag region pro spolehlivé klikání.
  2. Hlavička a karty Přehledu (`MainWindow.BlackUi.cs`,
     `MainWindow.OverviewReferenceMeters.cs`, `MainWindow.OverviewReferenceMeters.Render.cs`,
     `MainWindow.OverviewDashboard.Gauge.cs`, `MainWindow.OverviewDashboard.cs`,
     karta historie změn): odstraněn pravý odznak `Optimizer připraven`,
     sjednoceny skleněné segmenty karet `Síť` a `Teplota / Stav systému`, klidnější
     `—` místo `N/A`, vyšší kontrast sekundárních popisků, zarovnání `Posledních 60 sekund`
     a čistší formát karet `Stav optimizeru` a historie změn.
- Dávka 222 vydána a nainstalována jako `17.267.0` (zarovnání `Vec<u32>` v
  `Spanky.NativeCore/src/lib.rs`, únik GC pinů v `RustNativeCore.Signing.cs`,
  `using` na `Process` a plné systémové cesty v 6 C# souborech, doplnění
  inženýrských zásad do `AGENTS.md`; Dark Glass UI beze změny).
  Brána `RELEASE_OK total=183,49s` (end-to-end `276,32s`),
  `VERSION_BUMP_OK 17.267.0 -> 17.268.0`, instalátor
  `45D25612B224C61F65D5D0AC38B50491FCE8436BA9AD9FCB3D5A0123E03FFCEE`
  (47 035 350 B), `INSTALL_EXIT=0`, EXE/Core/host `17.267.0.0`, HKLM `17.267.0`,
  `Spanky.NativeCore.dll` přebudována (`445D03A1…`, 1 303 040 B). Testy:
  NativeCore 179/179 + clippy 0, CoreTests 116/116, QualityTests 43/43. Živě:
  `LastError=""`, `Blocked=69`, čtyři AC `Never` beze změny (`0x00000000`).

## 17.267.0
- Dávka 222 (k vydání jako `17.267.0`): opravy zarovnání v `Spanky.NativeCore`,
  úniků GC pinů a `Process` handlů, PATH hardening v C# službách a doplnění
  inženýrských pravidel v `AGENTS.md` (vzhled UI beze změny):
  1. NativeCore (`lib.rs`): nahrazen nezarovnaný `Vec<u8>` + `*(ptr.cast::<u32>()) = 8`
     v obou `SetupDiGetDeviceInterfaceDetailW` smyčkách zarovnaným `Vec<u32>`
     (odstranění UB pro Rust dereferenci i Win32 `SP_DEVICE_INTERFACE_DETAIL_DATA_W`).
  2. C# FFI (`RustNativeCore.Signing.cs`): `GCHandle.Alloc(..., Pinned)` v
     `TrySetNtfsCompression` a `TrySweepTempFiles` přesunuty dovnitř `try` s
     `IsAllocated` guardem ve `finally` (prevence úniku GC pinů).
  3. C# bezpečnost a handle (`MainWindow.PowerShellPage.cs`,
     `ContextMenuNativeActions.cs`, `WindowsModernizerService.Part03.cs`,
     `WindowsActions.cs`, `GTweakMaintenanceService.cs`,
     `NativeNicTuningService.Part03.cs`): `using` na `Process.Start` a plné
     systémové cesty pro `pwsh.exe`, `explorer.exe` a `powershell.exe` (prevence
     úniku `Process` handlů a PATH hijackingu).
  4. Pravidla projektu (`AGENTS.md`): doplněny ověřené inženýrské zásady pro
     elevované nástroje, nativní paměť/handly, Rust zarovnání a `InvariantCulture`,
     při výslovném zachování schváleného Dark Glass UI.
  Ověřeno: NativeCore `cargo test --lib` 179/179 + clippy 0, CoreTests 116/116,
  QualityTests 43/43.
- Dávka 221 vydána a nainstalována jako `17.266.0` (12 opravených souborů:
  8 v C# službách/UI/instalátoru + 4 v `native/Spanky.NativeCore`).
  Brána `RELEASE_OK total=172,20s` (end-to-end `266,68s`),
  `VERSION_BUMP_OK 17.266.0 -> 17.267.0`, instalátor
  `843DC339A5DFF516F95337D947899572943268B31C57C32C7EEB1A62A4185C89`
  (47 035 350 B), `INSTALL_EXIT=0`, EXE/Core/host `17.266.0.0`, HKLM `17.266.0`,
  `Spanky.NativeCore.dll` přebudována na 1 303 040 B / `71B21348…089420C80`.
  Testy: RuntimeHost 31/31 + clippy 0, NativeCore 179/179 + clippy 0,
  116/116 CoreTests, 43/43 QualityTests. Živě: `ai-system-runtime-health.json`
  aktualizován v `04:11:11` (`LastError=""`, `Blocked=69`, `Managed=0`), čtyři
  AC `Never` beze změny (`0x00000000`).

## 17.266.0
- Dávka 221 (k vydání jako `17.266.0`): 12 opravených souborů z paralelního
  auditu C# služeb/instalátoru a `native/Spanky.NativeCore`:
  1. NativeCore (`dir_walk.rs`, `ntfs_compression.rs`): odstraněn chybný
     příznak `first` ve smyčce `FindFirstFileW`/`FindNextFileW`, který dříve
     vždy přeskočil první vrácenou položku.
  2. NativeCore (`icmp_echo.rs`): v `send_v6` okamžitý návrat při chybě
     `Icmp6SendEcho2` mimo `ERROR_IO_PENDING`, `drop(handle)` před
     `CloseHandle(event)` a `timeout_ms.saturating_add(250)`.
  3. NativeCore (`lib.rs`): `GpuPdhState.buffer` změněn na `Vec<u64>` +
     kontroly zarovnání/hranic v `spanky_try_read_gpu_pdh`, bezpečné UTF-16
     čtení přes `as_chunks::<2>()` v `driver_registry_string`/`reg_value_string`,
     `Vec<u16>` + clamp délky v `spanky_try_read_service_registry_string`,
     odstraněn duplicitní blok `GetProcessMemoryInfo` v `write_process_snapshot`
     (ABI beze změny).
  4. C# služby a UI (`GpuPdhUsageService.cs`, `GpuNvapiUsageService.cs`,
     `RustNativeCore.Probes.cs`, `LianLiSlInfinityService.cs`,
     `DesktopStatusNotificationWindow.cs`): vynulování `_buffer`/`_bufferCapacity`
     po `FreeHGlobal` proti double-free, uložení `_unload` až po úspěšném
     `NvAPI_Initialize`, `try/finally` s guardy kolem `AllocHGlobal`/`GCHandle`
     a horní limit pro `_taskXmlHint`/`_taskXmlBatchHint`, `break` + kontrola
     rozsahu `required` v `SetupDiEnumDeviceInterfaces`, spuštění `_autoHide`
     i ve fallback větvi `ShowWithoutActivation()`.
  5. Instalátor (`InstallerMain.Part03.cs`, `InstallerMain.Part05.cs`,
     `InstallerWindow.Restored.cs`): plné cesty v `System32`/`Windows` pro
     `powershell.exe`, `schtasks.exe`, `icacls.exe` a `explorer.exe`, `using`
     na `Process` a `try/catch` s logováním v `OpenInstalledFolder`.
  Ověřeno před bránou: RuntimeHost 31/31 + clippy 0, NativeCore 179/179 +
  clippy 0, CoreTests 116/116, QualityTests 43/43, installer build 0 chyb/0 varování.
- Dávka 220 vydána a nainstalována jako `17.265.0` (pasivní AI sledování v
  RuntimeHostu + opravy v `ContextMenuService.cs` a `PayloadArchive.cs`).
  Brána `RELEASE_OK total=168,11s`, `VERSION_BUMP_OK 17.265.0 -> 17.266.0`,
  instalátor `31924E7920D35D77D9C37CCDC3133C838F3C1F41447A9053AB3C75C13712202A`
  (47 035 350 B), `INSTALL_EXIT=0`, EXE/Core/host `17.265.0.0`, HKLM `17.265.0`,
  `Spanky.NativeCore.dll` beze změny `15285EF7…`. Testy: host 31/31 + clippy 0,
  116/116 CoreTests, 43/43 QualityTests. Živě: `ai-system-runtime-items.json`
  aktualizován s 107 čerstvě pozorovanými službami bez otevřeného UI,
  `LastError=""`, `Blocked=69`, čtyři AC `Never` beze změny (`0x00000000`).

## 17.265.0
- Dávka 220 (k vydání jako `17.265.0`): zlepšení AI pasivního sledování + opravy
  v C# službách a instalátoru:
  1. RuntimeHost (`ai_system.rs`): převzato periodické read-only pasivní
     sledování 81 volitelných Windows funkcí a AI kandidátů každých 10 minut
     mimo hraní (`spanky_get_service_status_snapshot_utf8` + nativní politiky
     `spanky_ai_observation_next`, `spanky_ai_probe_must_refresh`,
     `spanky_ai_has_long_stopped_observation`). Dlouhodobé důkazy o nečinnosti
     služeb se tak sbírají nepřetržitě i bez otevřeného UI, bez nového procesu
     a bez jakýchkoli mutací Windows; zároveň se automaticky léčí starší
     budoucí `Feature*` razítka.
  2. Kontextové menu (`ContextMenuService.cs`): opraven únik dvou `RegistryKey`
     handlů v `SetClassicMenuAt` (větev zápisu i rollbacku nyní používá `using`).
  3. Instalátor (`PayloadArchive.cs`): parsování `expectedFiles` a
     `expectedBytes` v manifestu používá `NumberStyles.None` a
     `CultureInfo.InvariantCulture`.
  Ověřeno: host `cargo test --lib` 31/31, `cargo clippy --all-targets -- -D warnings`
  čistý, CoreTests 116/116, QualityTests 43/43.
- Dávka 219 vydána a nainstalována jako `17.264.0` (10 oprav napříč aplikací:
  5 v Rust RuntimeHostu + 5 v C# UI/službách). Brána `RELEASE_OK total=136,05s`,
  `VERSION_BUMP_OK 17.264.0 -> 17.265.0`, instalátor
  `9B57264ECF58ECCA151BB79846022E495493B56611EEBB57C6269550496A6617`
  (47 023 062 B), `INSTALL_EXIT=0`, EXE/Core/host `17.264.0.0`, HKLM `17.264.0`,
  `Spanky.NativeCore.dll` beze změny `15285EF7…`. Testy: host 29/29 + clippy 0,
  116/116 CoreTests, 43/43 QualityTests. Živě: `LastError=""`, čtyři AC `Never`
  beze změny (`0x00000000`).

## 17.264.0
- Dávka 219 (k vydání jako `17.264.0`): deset ověřených oprav napříč celou
  aplikací (5 v Rust RuntimeHostu + 5 v C# UI a službách):
  1. RuntimeHost (`ai_system.rs`, `fan_agent.rs`): odstraněny duplicitní
     instance `AiSystemSmoothnessGuardService` a `AiSchedulerAutoEvidenceService`
     v `AiSystemResourceManagerService` — dříve běžely paralelně s
     `AgentRuntime` na dvou vláknech, soutěžily o globální PDH dotazy v
     `Spanky.NativeCore.dll`, zapisovaly souběžně `ai-system-smoothness.json`,
     spouštěly duplicitní `SpankySchedulerEvidenceProbe` vlákna a při ukončení
     `fan_agent.rs` uvolňoval PDH ještě před zastavením `ai_maintenance` lane.
  2. RuntimeHost (`ai_system.rs`): opravena zastaralá AI baseline při zavření
     `safe_window` — mrtvá větev `!safe_window` v `discover_one` nahrazena
     explicitním `reset_discovery_focus` v `tick()` a kontrolou ticha
     `Baseline::is_stale()`.
  3. RuntimeHost (`ai_system.rs`): výchozí zdravý běh
     (`OptionalDevicesEnabled=true`, `CloudSyncEnabled=false`,
     `DisableWindowsSearchIndexing=false`) už nezapisuje falešnou chybu
     `LastError` (`AUXILIARY_DISABLED`) do `ai-system-runtime-health.json`.
  4. RuntimeHost (`smoothness.rs`): fallback `current()` nyní odmítá záporný
     věk (budoucí razítko / skok hodin zpět) stejně jako nativní `smoothness_fresh`.
  5. RuntimeHost (`adaptive_power/runtime.rs`): opraveno poškozené mezerníkování
     v `SampleMetrics::take_summary`.
  6. WinUI popup (`DesktopPopupWindowFrame.cs`): ošetřena `NotImplementedException`
     / `COMException` z `AppWindow.IsShownInSwitchers = false` (když shell
     `ITaskbarList` vrátí `E_NOTIMPL`), která dříve přerušila `TryConfigure()`
     ještě před odstraněním rámečku, změnou velikosti a zaoblením okna;
     `WS_EX_TOOLWINDOW` už okno ze switcherů skrývá nativně.
  7. Spicetify UI (`MainWindow.Spicetify.cs`): parsování procent průběhu
     instalace nyní podporuje i desetinná procenta s 200ms regex timeoutem a
     `CultureInfo.InvariantCulture` (nepadá na české lokalizaci).
  8. Windows Update probe (`NativeSystemProbeService.Part02.cs`):
     `PauseUpdatesExpiryTime` se parsuje přes `DateTimeOffset.TryParse` s
     `CultureInfo.InvariantCulture` a `DateTimeStyles.RoundtripKind` místo
     lokalizačně závislého `DateTime.TryParse`.
  9. System Repair (`SystemRepairDiagnosticsService.cs`): stejná oprava
     `DateTimeOffset.TryParse(..., InvariantCulture, RoundtripKind)` na obou
     místech detekce a opravy dlouhodobé pauzy Windows Update.
  10. Aktualizace (`AppUpdateService.cs`): `CheckAsync` nově nehlásí zrušení
      (`OperationCanceledException`) při zavření okna jako `[ERR]` a
      `CheckOfficialGithubAsync` ověřuje JSON vlastnosti přes `TryGetProperty`
      + `ValueKind` (čistá `InvalidDataException` místo syrové `KeyNotFoundException`).
  Ověřeno: host `cargo test --lib` 29/29, `cargo clippy --all-targets -- -D warnings`
  čistý, CoreTests 116/116, QualityTests 43/43.
- Dávka 218 vydána a nainstalována jako `17.263.0` (shoda počtu blokovaných).
  Brána `RELEASE_OK total=176,07s`, `VERSION_BUMP_OK 17.263.0 -> 17.264.0`,
  instalátor `1038A9D63045E527ED4875D58A191B7C51E1031AC62ED7A71C6C91B60EA48B90`
  (47 023 062 B). Read-back: EXE i `SpankyhoOptimizer.RuntimeHost.exe`
  `17.263.0.0`, HKLM `17.263.0`, `Spanky.NativeCore.dll` beze změny
  1 302 016 B / `15285EF7D0F972B9E47C59507EF39C733575E4B36D30EAC73C3F23B57AB84144`.
  Testy: host `cargo test --lib` 27/27, `cargo clippy --all-targets` bez hlášení,
  116/116 CoreTests a 43/43 QualityTests v bráně.
  Živě potvrzeno po instalaci: `ai-system-runtime-health.json`
  `UpdatedUtc=2026-12-04T23:34:11Z`, `Blocked=69` (předtím 150),
  `Managed=0`, `Restored=0` — změnily se jen dvaadvacet řádků inventury.
## 17.263.0
- Dávka 218: host `update_health_counts` počítal `Blokováno` jako každý neprázdný
  `BlockedReason`, kdežto appka skrývá read-only inventuru přes
  `AiOptionalFeatureSummaryPolicy.CountsAsBlocked` (nativní
  `spanky_ai_counts_as_blocked`). Tentýž údaj tak psaly dva procesy různým
  pravidlem: živý deník měl 150 „blokovaných“, z toho 81 jen pasivní
  sledování volitelných funkcí. Host nyní uplatňuje týchž osm podmínek
  (`is_passive_observation`); na stejném deníku vychází 69 skutečných vet.
  Změna je jen ve výpisu stavu, žádná nová pravomoc k zásahu do Windows.
  Host `cargo test --lib` 27/27 (přibyl kontrolní test pasivní řádky) a
  `cargo clippy --all-targets` bez hlášení.
- Dávka 217 vydána a nainstalována jako `17.262.0` (nepodepsané DWORD buňky).
  Brána `RELEASE_OK total=171,66s`, `VERSION_BUMP_OK 17.262.0 -> 17.263.0`,
  instalátor `317BBF54D44EA4F987ECC28DC7B100AA7093A6B36A55E127B9F9F0F7EF17F404`
  (47 023 062 B). Read-back: EXE `17.262.0.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.262.0.0`, HKLM `17.262.0`.
  `Spanky.NativeCore.dll` beze změny: 1 302 016 B,
  `15285EF7D0F972B9E47C59507EF39C733575E4B36D30EAC73C3F23B57AB84144` —
  oprava žije jen na straně konzumentů, podpis exportu zůstal.
  Testy: host `cargo test --lib` 26/26, 116/116 CoreTests, 43/43 QualityTests.
- Měření, která tento release podpírají: 23 blokovaných služeb má v
  nainstalované DLL platný šestibuněčný řádek; sken 776 klíčů
  `SYSTEM\CurrentControlSet\Services` našel nula hodnot `Start` mimo 0 až 4;
  Inventura 28 úloh potvrdila, že 15 je reálně `Disabled` a 8 v naplánovaných
  úlohách neexistuje, tedy verdikty hosta jsou správné, ne zkreslené.
- Uzavřeno bez zásahu: `TryGetFixedVolumeSnapshot` i
  `TryGetFixedVolumeMetadata` sice řádek po řádku přeskakují, ale producent
  filtruje nevyhovující svazky sám (`GetDriveTypeW`, `GetVolumeInformationW`,
  `total == 0`, `available > total`), takže jediná cesta ke zahozenému řádku
  je poškozená dáta. Zamítnuto, protože `AiStorageGuardianService` nemá
  řízený fallback a vrácení `null` by strážce úložiště zbavilo všech svazků
  místo jednoho.

## 17.262.0
- Dávka 217: číselné buňky řádku služby a výsledku NTFS komprimace se přestaly
  číst jako podepsané. Registr i `last_error` produkují nepodepsaný DWORD, a
  proto každá hodnota od `0x80000000` výš dosud zahodila celý řádek. U NTFS
  sweepu to byl nejhorší možný okamžik — selhání `FSCTL_SET_COMPRESSION` vrací
  HRESULT tvaru `0x8007xxxx`, řízená vrstva vydala `false` a volající spustil
  `compact.exe` znovu nad entries, které NativeCore už stihl zkomprimovat.
  Obě strany (C# `TryReadServiceRegistryNumber`, `ParseNtfsCompressionRow` i
  Rust host `parse_service_registry`) nyní čtou `u32` a podepsanou hodnotu
  vracejí dvou doplňkovým převodem, tedy stejně jako Win32 LONG volajícímu.
  Podpisy exportů se neměnily, `Spanky.NativeCore.dll` zůstává bez zásahu.
- Změřen dluh ověření dávky 216: 23 služeb hlásících
  `Service registry payload má neplatné číslo` má v nainstalované DLL řádky
  `Type=16|32`, `Start=2|3|4`, `Enum\Count=-` — všech šest buněk dnešní
  dekodér přijme. Sken 776 klíčů `SYSTEM\CurrentControlSet\Services` našel
  0 hodnot `Start` mimo 0 až 4, takže verdikt nemůže dnes vzniknout.
  Časové razítko bloku (`CooldownUntilUtc` 10:27 UTC) je ~12 h před opravou a
  host vyhodnotí jednoho kandidáta za tick jen v klidovém okně
  (`safe_window`: CPU pod prahem, reálná nečinnost), proto soubor stále
  obsahuje zastrálý důvod. Úbytek `Blocked` je nutné potvrdit v klidu stroje.
- Dávka 216 vydána a nainstalována jako `17.261.0` (řádek služby konečně
  odpovídá na obou stranách, zavřená brána EPP pokus jen pozastaví).
  Brána `RELEASE_OK total=191,88s`, `VERSION_BUMP_OK 17.261.0 -> 17.262.0`,
  instalátor `088C4B14561F371CD16A6ED020382D3A0D044E07D0DAA9250476F2774F5FB390`
  (47 027 158 B).
  Read-back: EXE `17.261.0.0`, HKLM `17.261.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.261.0.0`.
  `Spanky.NativeCore.dll` beze změny: 1 302 016 B,
  `15285EF7D0F972B9E47C59507EF39C733575E4B36D30EAC73C3F23B57AB84144` — obě
  opravy jsou výhradně na straně konzumentů, podpis exportu zůstal.
  Testy: 116/116 CoreTests, 43/43 QualityTests, `cargo test`
  Spanky.RuntimeHost 26/26 (přibyla regresní sonda na pořadí sloupců a na
  escape formát buněk).

## 17.261.0
- Dávka 215 vydána a nainstalována jako `17.260.0` (opakování okna po změně
  práce). Brána `RELEASE_OK total=174,82s`,
  `VERSION_BUMP_OK 17.260.0 -> 17.261.0`, instalátor
  `A475D694D785082E095FD433F3D7408881A7CF341455EF415F92F58545BE6F22`.
  Read-back: EXE `17.260.0.0`, HKLM `17.260.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.260.0.0`.
  `Spanky.NativeCore.dll` se změnil podle očekávání: 1 302 016 B,
  `15285EF7D0F972B9E47C59507EF39C733575E4B36D30EAC73C3F23B57AB84144`
  (předtím 1 303 040 B / `1770781E…FBA861FB`).
  Testy: 116/116 CoreTests, 43/43 QualityTests, `cargo test` NativeCore
  179/179 před bránou.
- **Dávka 216 — obsah tohoto vydání:** AI katalog dosud ani na jedné straně
  nepoužil nativní řádek služby. Řízená čtečka četla `Enum\Count` z sloupce
  `Parameters\ServiceDll` a naopak, a navíc odmítla jakkoli vyžádanou položku,
  kterou registr oprávněně neobsahuje. Z 776 služeb jich obě volitelné
  položky má jen 48, 333 žádnou, tedy všech 776 vrátilo „žádný verdikt“ a
  volající si přečetl totéž řízeně podruhé. Rust host navíc považoval `^`
  kdekoli uvnitř hodnoty za escape kód, ačkoli producent značí escapovanou
  hodnotu právě jedním `^` na začátku: cesta s `^` kandidáta zahodila a
  doslovné `^I` uvnitř `ImagePath` přepsala na tabulátor. Obojí opraveno jen
  na straně konzumenta, podpis exportu i DLL se nemění. Dále pokus EPP
  nereaguje na krátké zavření brány jako na chybu práce — brána jen
  pozastaví, celek omezuje `TrialLimit` 360 s a rozestup posoudí nativní
  pravidlo srovnatelnosti okna. Cíleně: host 26/26 (`cargo test`),
  116/116 CoreTests, 43/43 QualityTests.

## 17.260.0
- Dávka 215: změna práce uvnitř jednoho měřicího okna už pokus nezahodí.
  `spanky_ai_epp_window_can_retry` považoval za opakovatelné jen důvody
  „Measurements too noisy", „Insufficient observation window" a
  „Duplicate/out-of-order/gapped measurements". Kód 13
  „Workload changed within window" dovnitř neprošel, takže i jednorázové
  přepnutí aplikace uprostřed okna ukončilo celou A/B/A (`Trial interrupted:
  noisy or incomplete window: Workload changed within window`) a po
  prodlevě 300 s to opakovalo znovu. Živý důkaz: 22:33:39Z. Oprava vyhodí jen
  dané okno a zopakuje jeho sběr ve stejné fázi se stejnou hodnotou
  EPP; rozpočet zůstává 2 opakování na fázi a 3 na pokus, tvrdý strop pokusu
  360 s se nemění, takže lease není držen déle. Termostatický problém,
  neplatný vzorek ani změna plánu zůstávají neopakovatelné.
- Dávka 214 vydána a nainstalována jako `17.259.0` (doplnění tolerance výkyvů
  práce k opravě pořadí hodin). Brána `RELEASE_OK total=177,31s`,
  `VERSION_BUMP_OK 17.259.0 -> 17.260.0`, instalátor
  `243B0EE83AA9AE838E52DDD40F1398182C2F47ECEAA9DA71302F8906D40DBF85`
  (47 023 062 B). Read-back: EXE `17.259.0.0`, HKLM `17.259.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` 1 995 776 B
  (`878C2AA9BAD88903F4DE0CE82FAD165A8DE8F1961EFDCA5B746EFCAF990EC1B7`,
  výstavba 22:18), `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB`).
  Testy: 24/24 v bráně, 116/116 CoreTests, 43/43 QualityTests,
  `cargo clippy --all-targets` bez varování, `dotnet build -c Release` bez
  chyb.

## 17.259.0
- Dávka 214 vydána a nainstalována jako `17.258.0`. Brána
  `RELEASE_OK total=173,13s`, `VERSION_BUMP_OK 17.258.0 -> 17.259.0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,84MB`, instalátor
  `00AAE102B155FDB089D27BE04026C7FBAED8674F3C961F7A80CEA4DA5666C14D`
  (47 018 966 B). Read-back: EXE `17.258.0.0`, HKLM `17.258.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` 1 995 776 B
  (`6162FD1A44CEB10C2B36BD018D750C400FB6A67BE6D7DF480B22876E8E95277B`),
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB`).
  Testy: v bráně 24/24, cíleně 116/116 CoreTests, 43/43 QualityTests,
  `cargo test --lib` 24/24, `cargo clippy --all-targets` bez varování.
- Živý důkaz opravy hodin: poprvé stav přežil tick a `EppEvidence` nesl
  `EPP A/B/A: A1` (22:07:44), tedy rozjetý pokus. Před fixem se pokus zrušil
  vždy v ticku svého vzniku, takže tato hodnota nebyla pozorovatelná.
- Dávka 214 přidává omezenou odolnost vůči výkyvům práce, protože živé měření
  ukázalo druhý skutečný blokátor: režim engine přepnul Balanced → Performance
  dvakrát za 90 s a každé přepnutí pokus zahodilo. Místo okamžitého zahození
  snesie rozjetý pokus nejvýš šest neúspěchů brány (`MAX_GATE_BLIPS`), během
  nichž se nezbírají vzorky a EPP se vrací na základ 20. Všech 18 vzorků
  tedy stále pochází z okna, která bránou prošla, a strop celého pokusu zůstává
  360 s (`ai_epp_timing` dotaz 0), takže lease není držen déle než dosud.
  Stejná tolerance je zrcadlově i ve twinovi `AdaptivePowerEppTuner.cs`
  (`MaxGateBlips`), aby se obě implementace nerozešly. Bez nového ABI.

## 17.258.0
- Dávka 214 — učení EPP se na tomto stroji nikdy nedokončilo, a to
  deterministicky. `AdaptivePowerEppTuner::tick` načal monotonický čas
  (`monotonic_now`) před předzkuškou a startem pokusu, ale `trial_started` si
  nechal přečíst až o deset řádků později ve stejném ticku. Kontrola
  `trial_timeout` má větev `now < previous`, která znamená „hodiny se vrátily,
  pokus zahodit“, takže první kontrola vyhlásila timeout vždy, v ticku vzniku
  pokusu a s nulovým počtem vzorků. Deník `ai-verified-epp.json` to dokládá
  řetězcem `Trial interrupted early: plan changed, trial timed out or lease
  lost`; slovo `early` dá pouze `early_abort` s `baseline < 6`, tedy nic jiného
  než tentýž tick. Startovaly tak jen předzkušky, nikdy ne A/B/A, a EPP zůstalo
  trvale na základu 20.
- Oprava: `trial_started` přebírá již načtený `monotonic_now` a druhé čtení
  QPC i jeho větev selhání mizí. Řád je nyní shodný s druhou implementací
  `AdaptivePowerEppTuner.cs`, která `Stopwatch.GetTimestamp()` čte až po
  `_trialStartStamp`, takže se jí ta samá chyba nedotkla. Bez změny ABI, bez
  nového exportu, bez zásahu do živého plánu.
- Rozpočet pokusu po opravě: `SAMPLES_PER_WINDOW = 6` ve třech fázích, vzorky
  nejdéle po 5 s (`ai_epp_timing` dotaz 1), tick smyčky po 3 s
  (`loop_delay`), tedy nejméně ~108 s proti stropu 360 s. Prodleva po tomto
  typu přerušení je 300 s (`epp_cooldown`), takže opakování běží každé 3 minuty.
- Dávka 213 vydána a nainstalována jako `17.257.0`. Brána
  `RELEASE_OK total=172,25s`, `VERSION_BUMP_OK 17.257.0 -> 17.258.0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,84MB`, instalátor
  `756EE5962DEB783065E2A75D42FCC2716CDFE0FC81C2054E81AC351E0AE0C6F2`
  (47 014 870 B), `INSTALL_EXIT=0`.
- Read-back: EXE `17.257.0.0`, HKLM `17.257.0`,
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB`),
  `SpankyhoOptimizer.RuntimeHost.exe` 1 996 288 B
  (`715976B673AFB7347022BE7180974B440BA3FE74611E6F55C6C7C1708C9233B2`).
  Velikost hosta je shodná s předchozí dávkou náhodou; doklad je hash, který
  sedí přesně na čerstvě postavenou binárku z `artifacts` a její čas výstavby
  (21:32) je až po opravě zdrojů (21:28).
- Testy: v bráně 24/24, cíleně 116/116 CoreTests, 43/43 QualityTests,
  `cargo test --lib` 24/24, `cargo clippy --all-targets` bez varování.
- Živý důkaz po instalaci: čtyři požadované AC hodnoty drží `Never`
  (`disk`, `display`, `sleep`, `hibernate` na `0x00000000`). `perf-inc-time`
  je skryté nastavení, tedy `powercfg /query` je nevypíše a `0x00000001`
  potvrzuje až `powercfg /qh` — hodnota sedí na to, co stráž zapisuje.

## 17.257.0
- Dávka 213: cílený audit času, ticků a periodických bran v pěti souborech.
  Pět kandidátů, tři opraveny, dva zamítnuty s důvodem v kódu.
- `qpc_frequency()` se volala jednou v `new()` a `unwrap_or(0)` z dočasného
  selhání udělal trvalý stav: `spanky_ai_power_refresh_due` s frekvencí 0
  vrací `0`, tedy legální „ne“ — 30s read-back ověřování a samooprava
  čtrnácti základních nastavení by se už nikdy nespustily a bez jediné
  logovací řádky. Host frekvenci zotaví při prvním úspěšném `qpc_now()`
  v táku a při dalším selhání chybu propaguje najevo.
- `DotNetDateTime::utc_now()` počítal přes `duration_since(UNIX_EPOCH)`
  s `unwrap_or_default()`. Jsou-li hodiny před rokem 1970 (mrtvé CMOS,
  obnovený snapshot), vrátil vždy tutéž platně vypadající konstantu
  `1970-01-01`, čas tedy stál: každá uplynulá doba vyšla nulo, logy i vzorky
  ztichly a stráž `(timestamp.ticks() > 0)` v `parse_heartbeat` ji pustila
  dál. Nově jde přes `from_system_time`, který umí i záporný posun, takže
  hodiny zůstávají pravé a jdou dopředu. Přidán test, který to dokládá.
- Dvě zbývající logovací brány (`CPU_RUNTIME`, `AUTO65_COOLING_LIMIT`)
  počítaly prostý rozdíl stěnových časů bez větve pro skok dozadu, kdežto
  zbytek souboru používá `power_wall_clock_due`. Po korekci hodin se rozdíl
  stal záporným a termická stopa zmizela po celou dobu korekce.
- Zamítnuto: stabilizátor zátěže prý po záporném skoku hodin zamrzne
  navždy. Opak je pravda — `update_distinct` má větev s resetem pro krok
  alespoň 1 minutu, takže menší krok se spraví sám a větší obnoví stav
  okamžitě. Dále zamítnut `CancellationToken.None` při zápisu deníku
  vlastnictví v kompenzaci: je to zdokumentovaná invarianta, protože
  přerušený zápis by připravil o jediný autoritativní zdroj pro vypnutí
  a pro strážce při přihlášení.
- Testy: `cargo test --lib` 24/24 (přibyl test předepochových hodin),
  `cargo clippy --all-targets` 0 varování. Na spravované C# straně žádná změna
  nemusela být.
- Dávka 212 vydána a nainstalována jako `17.256.0`. Brána
  `RELEASE_OK total=158,21s`, `VERSION_BUMP_OK 17.256.0 -> 17.257.0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,84MB`, instalátor
  `9E752CA271B7DF5239DCBF22A0958822F7F027671AE25A20E6C7487236A4650C`
  (47 014 870 B), `INSTALL_EXIT=0`.
- Read-back: EXE `17.256.0.0`, HKLM `17.256.0`,
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB` —
  změna je jen v hostovi), `SpankyhoOptimizer.RuntimeHost.exe` 1 996 288 B
  (předtím 1 994 752 B) a značky `AI_POWER_RESTORE_ACTIVATE_FAILED` i
  `perf-inc-time` nalezeny přímo v nainstalovanovi.
- Živý důkaz po instalaci: čtyři požadované AC hodnoty drží `Never`
  (`disk`, `display`, `sleep`, `hibernate` na `0x00000000`) a `perf-inc-time`
  je `0x00000001`, tedy strážce nic neposunul. Posledních čtyřicet řádků
  `power.log` bez jediné `[ERR]` a bez planého markeru.

## 17.256.0
- Dávka 212: čtyři dosud odkládané vady zavřeny najednou.
- Strážce power plánu získal pátou chráněnou hodnotu, `perf-inc-time`
  (`984cf492-…`) s pevnou hodnotou 1, až za čtyřmi `Never` časovači, protože
  smyčka končí při prvním odmítnutí. Skutečný živý read-back prokázal, že
  jde o posílení, ne o změnu: `0x00000001`.
- `perf-dec-time` (`d8edeb9b-…`) do strážce záměrně nepatří a byl opět vyřazen.
  Deník vlastnictví ji drží jako AI páku se základem `Original=1` a režimovým
  cílem `Applied=4`, kdežto živý plán měl `0x00000006` — cíl výkonového
  režimu. Konstanta ve strážci by buď přepsala uživatelův základ, nebo by
  bila s hostem. Ohlídána tedy zůstává pouze hodnota, kterou aplikace sama
  garantuje jako základ plánu.
- Obnova AI pák už neztratí důvod. Když se po částečné obnově nepovede
  zpětná aktivace plánu, původní souhrn `neúplná (n/m)` zůstává hlavní
  výjimkou a příčina aktivace se přidává jako další věta; nový marker
  `AI_POWER_RESTORE_ACTIVATE_FAILED` hlásí, že stroj zůstal v režimu AI.
- `RunPowerMutationWithRollbackAsync` už nesmaže příčinu. Povede-li se
  kompenzace, původní výjimka se šíří beze změny; selže-li i ona, vzniká
  `InvalidOperationException` s oběma texty a s původní výjimkou jako
  `InnerException`, tedy kompenzace původní příčinu nenahradí.
- Úklid duplicitních plánů se vrací s důkazem, ne s nadějí. Po odstranění se
  plán znovu vyčíslí a výsledek hlásí přeživší GUIDy, ověřený počet a stav
  aktivního plánu; pokud výčet po úklidu selže, text to řekne nahlas místo
  tichého „bez problémů hotovo“.
- Audit rozhraní FFI a validací (čtením zdroje, ne odhadem) našel šest míst,
  kde se selhání nebo zkrácená data tvářila jako zdravý stav:
  - `TryReadPagefileUsage` hlídal oříznutí podmínkou `length >= buffer.Length`,
    ale jádro ořezává na `capacity - 1`, tedy ochrana byla mrtvá a zkrácený výčet
    stránkovacích souborů se předal jako kompletní. Mez se nyní kontroluje u
    největší možné délky; dosáhne-li jí, aplikace raději neřekne nic.
  - Dekodér `REG_MULTI_SZ` spojoval buňky naivním `Split("^Z")`, čímž
    spolehl na to, že se `^Z` v obsahu neobjeví. Escapování ale zdvojuje kárku,
    takže prvek s textem `^Z` koduje na `^^Z` a naivní rozdělení ho přeřízne:
    ze tří hodnot byly čtyři a z `^Z` se staly `^` a prázdný řádek. Nový
    rozdělovač spotřebovává `^` vždy jako pár, takže oddělí jen skutečnou
    dvojici. Ověřeno sondou: staré dělení 4 díly (`prvni`, `^`, prázdné,
    `druhy`), nové 3 díly se zachovaným vnitřním prázdným prvkem.
  - Odebrání položky Tento počítač končilo tichým `return`, když se nadřazený
    podklíč nepodařilo otevřít pro zápis. Čtením nalezený podklíč ale
    zamítnutý zápis není „nemáte co odebrat“ — položka zůstala na místě a
    hláška tvrdila opak. Nyní se oba případy rozlišují a odmítnutí hází.
  - Registrace úlohy FanAgentu vracela úspěch jen na nulovém HRESULTu. Kontrola
    přítomnosti se vytáhla do jednoho čtenáře a uplatňuje se i po zápisu,
    takže neúspěšná registrace padá na existující cestu přes `schtasks`.
  - `REG_LINK` se vracel jako hex text, kdežto `RegistryKey.GetValue` pro něj
    dává `null`. Hodnota se nyní vrací jako žádná, aby srovnání nesčítalo data,
    které .NET nikdy nedodá.
  - Dávkový export pro zapínání úloh vrací kromě počtu řádků i kód 87 pro
    zamítnuté argumenty. Buffer pojme dvojnásobek řádků, takže 87 se do něj
    vejde a nevyřízená paměť by se četla jako verdikty. Přidána horní mez.
- Ověřeno po všech deseti zásazích: Build `0 upozornění / 0 chyb` (50,63s),
  `cargo test --lib` 23/23, `CoreTests` 116/116, `QualityTests` 43/43,
  `--startup-smoke 3,74s`, `--section-smoke 4,13s`. Čtyři požadované AC
  `Never` zůstávají na živém plánu `0x00000000` a `perf-inc-time` na
  `0x00000001`, tedy žádná změna nastavení Windows bez pokynu.

- Dávka 211 vydána a nainstalována jako `17.255.0`. Brána
  `RELEASE_OK total=160,30s`, `VERSION_BUMP_OK 17.255.0 -> 17.256.0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,84MB`, instalátor
  `5D6D90982A27B388332B42607309187B08B483ED3D53E607BA354306881BC7D5`
  (47 018 966 B), `INSTALL_EXIT=0`.
- Read-back: EXE `17.255.0.0`, HKLM `17.255.0`,
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB` —
  změna je jen v hostovi), `SpankyhoOptimizer.RuntimeHost.exe` 1 994 752 B
  (předtím 1 992 704 B) a všechny tři nové markery
  `AI_POWER_SETTING_OUT_OF_RANGE`, `AI_FOREGROUND_IDENTITY_UNREADABLE`,
  `AI_POWER_PROFILE_BATTERY_UNKNOWN` nalezeny přímo v nainstalovaném hostovi,
  tedy doručeny.
- Živý důkaz po instalaci: pět nových řádků `power.log`, žádná `[ERR]` a
  žádný planý marker — hraniční značky mlčí na zdravém stroji, jak mají.
  `POWER_SNAPSHOT_FRESH ms=7,1 source=native-core`,
  `POWER_ADAPTIVE_PROFILE_SMOKE_OK epp=20 coreMin=100 inc=10 dec=8`.
  Ověřeno číselným primitivem, že čtyři požadované AC hodnoty zůstaly
  `Never`: `SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`, `SUB_SLEEP STANDBYIDLE`
  i `SUB_SLEEP HIBERNATEIDLE` mají `0x00000000`.

## 17.255.0
- Dávka 210 vydána a nainstalována jako `17.254.0`. Brána
  `RELEASE_OK total=160,26s`, `VERSION_BUMP_OK 17.254.0 -> 17.255.0`,
  `BUILD_CHECKPOINT_OK kind=release`, instalátor
  `E0BE265B0361812AAF879988AD295AB49A675DAF54AB236636CBE7404F6AC0F0`
  (44,83 MB Compact), `DESKTOP_COMPACT_SETUP_OK`, `INSTALL_EXIT=0`.
- Read-back: EXE `17.254.0.0`, HKLM `17.254.0`,
  `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB` —
  změna je jen v hostovi), `SpankyhoOptimizer.RuntimeHost.exe` 1 992 704 B
  (předtím 1 989 632 B) a všechny tři nové markery
  `AI_POWER_ACTIVE_SCHEME_UNREADABLE`, `AI_POWER_ROLLBACK_FAILED`,
  `AI_POWER_RESTORE_JOURNAL_WRITE_FAILED` nalezeny přímo v nainstalovaném
  hostovi, tedy doručeny.
- Živý důkaz po instalaci: `power.log` přibyl bez jediné `[ERR]`, tick
  `POWER_SNAPSHOT_FRESH ms=6,8` a `ms=20,6 source=native-core`,
  `POWER_ADAPTIVE_PROFILE_SMOKE_OK epp=20 coreMin=100 inc=10 dec=8`.
  Ověřeno novým číselným primitivem, že čtyři požadované AC hodnoty zůstaly
  `Never`: `SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`, `SUB_SLEEP STANDBYIDLE`
  i `SUB_SLEEP HIBERNATEIDLE` mají `0x00000000`.
- Dávka 211: `--update-smoke` hlásil „žádná novější verze" jako selhání
  (exit 44), i když kontrola dorazila na zdroj a porovnala verze. Nyní
  končí `UPDATE_SMOKE_OK | newer=false | current=…` s exitem 0; selhání
  zůstává jen pro nenastavený zdroj, nedostupný manifest a neúspěšné
  stažení. Živě změřeno na zdroji 17.255.0: `EXIT=0`.
- `GetSystemPowerStatus` vrací `BatteryFlag = 255`, když stav nelze zjistit.
  Dosud se 255 počítal jako „desktop", tedy `core_min = 100` místo 10.
  `has_system_battery` teď vrací chybu pro 0 i pro 255; profil zůstává
  desktop, ale s hranovací značkou `AI_POWER_PROFILE_BATTERY_UNKNOWN`.
- `PowerEnumerate` odmítl už na první položce a vrátil prázdný výčet, což
  strážce četl jako „plán byl smazán" a zapsal `reason=plan-missing` pro
  plán, který je na místě. Prázdný výčet je teď chyba, ne absence.
- `explicit_ac_value` pokládal odepřený přístup i jinou chybu registru za
  „přepětí není, plán dědí". Volající pak zapsal override, který plán
  nikdy neměl, a označil ho za opravu. Jedině `ERROR_FILE_NOT_FOUND`
  znamená dědění; hodnota mimo `REG_DWORD` o čtyřech bajtech se teď
  zamítá místo tichého přeskočení.
- Při selhání AI zápisu se deník nevrátil, pokud se nepodařilo vrátit ani
  živou hodnotu. Řádek zůstal `Managed` s `Applied`, které nikdy nesedělo,
  a příští obnova z toho odvodila ruku uživatele a AI se vypnula. `catch`
  v `MutateAiSettingAsync` teď vždy vrátí deník a `AI_POWER_MUTATE_FAILED`
  nese obě příčiny zvlášť (`navrat=…`, `denik=…`).
- Read-back z registru neměl horní hranici: stejný uložený DWORD se jeví
  jako `-1` a `powercfg` by `-1` při obnově odmítl. Odtud `read < 0` se
  zamítá, stejně jako nativní větev.
- Nečitelný výčet nastavení napájení skončil jako „žádné nastavení zde
  není", takže každá položka byla „nepodporovaná", seznam neshod zůstal
  prázdný a volající ohlásil ověřeno bez jediné kontroly. Nyní to vrhá.
- `read_ac_setting` sloučil DWORD nad `i32::MAX` s „přepětí nemá override";
  páka se pak neovládá a v deníku se neobjeví. Hranovací značka
  `AI_POWER_SETTING_OUT_OF_RANGE` to odlišuje bez změny toku řízení.
- Čtení identity přední oblasti se polykalo: odmítnutí i „žádné okno"
  daly tutéž nulu, strážce shody prohlásil přední oblast za změněnou a
  `tick` vrátil `Ok(())` dřív, než napsal status. Trvale odmítající API
  tedy vypnulo AI motor bez jediné značky. Nová hraniční značka je
  `AI_FOREGROUND_IDENTITY_UNREADABLE`; „skutečně žádné okno" zůstává
  zdravý stav bez značky.
- Ověřeno: `cargo check` bez varování, `cargo test --lib` 23/23,
  `build-test.ps1` 0 upozornění / 0 chyb, `--startup-smoke 3,76 s`,
  `--section-smoke 4,37 s`, CoreTests 116/116, QualityTests 43/43.
- Zamyšleno a odloženo s důvodem: strážcovská tabulka `SETTINGS` nemá
  `perf-dec-time` (`d8edeb9b-…`), který AI ovládá — doplnění by vyžadovalo
  sedmé pole kontraktu `Request` (nová ABI brána) a hlavně zápis do živého
  plánu s výchozí hodnotou, kterou nemám doloženou. Bez ní by „oprava"
  mohla zapsat špatně. Také `activate_scheme` a úklid duplicit plánů reportují výsledek bez zpětného čtení; ponecháno, protože obě cesty
  už jednou čtou aktivní plán a riziko tichého omylu tam není.

## 17.254.0
- Dávka 209 vydána a nainstalována jako `17.253.0`. Brána
  `RELEASE_OK total=162,49s` (celý průchod `207,83 s`),
  `VERSION_BUMP_OK 17.253.0 -> 17.254.0`, `BUILD_CHECKPOINT_OK kind=release`,
  `RELEASE_PERF_HISTORY_OK records=12`, instalátor
  `8D4890F1170BF981055FCB004E0B02F9826CFC086CD49FBD3CEA5637A2FCA66B`
  (47 010 774 B), `DESKTOP_COMPACT_SETUP_OK`.
- Tichá instalace skončila `INSTALL_EXIT=0`. Read-back: EXE `17.253.0.0`,
  HKLM `17.253.0`, `Spanky.NativeCore.dll` beze změny (1 303 040 B,
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB`) —
  deník ovládá host. `SpankyhoOptimizer.RuntimeHost.exe` narostl z
  1 989 120 B na 1 989 632 B a oba markery
  `AI_POWER_RESTORE_ROW_UNREADABLE` i `AI_POWER_RESTORE_ROW_UNPARSEABLE`
  jsou v nainstalovaném hostovi nalezené, tedy doručené, ne jen ve zdrojích.
- Živý důkaz po instalaci: `power.log` 31 nových řádků, z toho nula `[ERR]`,
  poslední tick `POWER_SNAPSHOT_FRESH ms=20,3 source=native-core`; deník
  vlastnictví má 7 řádků, všechny klíče kanonicky malými písmeny, 5 držených
  a 2 potlačené. Marker `UNREADABLE` zatím nepadl, protože žádná páka nemá
  smazaný cíl — jde o pojistku, ne o opravu probíhající chyby.

- Dávka 210: ověřování hodnot power plánu přestalo lhát.
  `VerifyPowerValueFallbackAsync` porovnával podřetec výstupu `powercfg /qh`,
  který kromě hodnoty tiskne i minimum, maximum a krok. Na živém stroji se pro
  `SUB_SLEEP HIBERNATEIDLE` s hodnotou `0` tvářilo jako ověřené i `expected=1`
  (důkaz: `exp=1 old=True new=False`). Teď se čte pouze řádek
  `AC Power Setting Index` a srovnává číslem; výstup bez něho je neověřené
  nastavení, nikoli náhodná shoda. Pokus nahradit dotaz parametrem
  `/getacvalue` byl zamítnut ještě před kompilací — `powercfg` na 26300 žádný
  `GETACVALUE` nemá (`/?` uvádí jen `SETACVALUEINDEX`, dotaz vrátí
  `Invalid Parameters`, RC=1) a volání by házelo místo verdiktu.
- `TryReadPlanAcValueNative` vrací neúspěch i pro `read > int.MaxValue`;
  jako `int` by se `0xffffffff` uložilo do rollbacku záporně a `powercfg` by
  takovou hodnotu odmítl.
- Aktivní plán: chyba čtení a „není náš“ mají tutý návratový tvar, což patnácti
  managed a deseti nativním volajícím splývá obě příčiny. Obě strany teď tisknou
  `AI_POWER_ACTIVE_SCHEME_UNREADABLE` hraničně (`stage=scheme|name`, resp.
  zpráva výjimky), aby trvalý stav zaplavil kanál v každém ticku; řízení toku se
  nemění a po úspěšném čtení se značka resetuje.
- `mutate_setting`: nezdařený rollback dosud ztrácel chybu deníku, takže
  příští `decide_restore` odvodil cizí zásah. Přibývá
  `AI_POWER_ROLLBACK_FAILED key=… deník=zapsan|nezapsan: …` a text výjimky nese
  i chyvu deníku.
- `restore_core`: selhání zápisu deníku u konkrétní páky označuje
  `AI_POWER_RESTORE_JOURNAL_WRITE_FAILED key=… ponecháno v režimu AI`; dosud
  nesoučet `failed/total` uváděl jen první chybu z jiné páky a klíč se nikam
  nedostal.
- Aktualizace: instalátor dostává PID aplikace, která popup pustila
  (`--automatic-update-popup-source=`), ne PID samotného popupu. Popup čeká na
  instalátor a instalátor `WaitForUpdateSourceExit()` čekal na popup, tedy
  2,5 s marně a pak aplikaci zabil. Bez argumentu se chová jako dřív.
- `PerformanceProfilesService.Part02`: řádek aktivního adaptéru tiskl
  `{Název} | {Název} | {rychlost}`, teď `{Název} | {rychlost}`.
- Ověřeno: `cargo check` bez hlášení, `cargo test --lib` 23/23, CoreTests
  116/116, QualityTests 43/43, `build-test.ps1` smoky 3,13 s a 3,86 s
  (celkem 7,46 s). Zamítnuto s důvodem: rozdělení zámků guardu a `ownership`
  (hodnoty přicházejí z profilu v argumentech úlohy, tedy konvergují),
  povinná Authenticode kontrola staženého instalátoru (naše stavby nepodepisujeme,
  aktualizace by přestala fungovat), `metricDue` wall clock (jen tlumení logu),
  `CA2201` výjimky s HRESULT (záměrný přenašeč kódu), `CA2016` v
  `DebloatService.cs:213` (ekvivalentní deadline) a mrtvé pole
  `LastInstalledVersion` (odstranění ohroží deserializaci stávajícího stavu).

## 17.253.0
- Dávka 209: obnova AI pák přestala mlčet. `restore_core` i
  `RestoreAllAiSettingsCoreAsync` dovedly řádek, jehož živou hodnotu nelze
  přečíst (uživatel smazal plán nebo `ACSettingIndex`), k tichému `continue`.
  Páka zůstala vedená jako držená a bez jediné stopy nebylo zjistit, proč se
  nevrátila. Obě strany teď zapisují do stávajícího kanálu `power` se
  shodnými markery `AI_POWER_RESTORE_ROW_UNREADABLE` a
  `AI_POWER_RESTORE_ROW_UNPARSEABLE`; řízení toku se nemění, řádek zůstává
  držený a neovlivňuje součet chyb.
- Rust dostal marker pro nepřiřaditelný identifikátor plánu v dávce 208,
  managed strana ho neměla vůbec. Teď obě rozlišují „nejde oslovit“ od
  „nejde přečíst“.
- Audit sdílených formátů, tedy stejné třídy chyby, jakou způsobila dávka 208:
  mechanické porovnání množin klíčů pro všech deset souborů, které zapisuje i
  čte obě strany, dopadlo shodně. `adaptive-power-runtime.json` 48/48,
  `fan-agent-health.json` 25/25, `fan-profile.json` 30/30,
  `hardware-telemetry-bridge.json` 13/13, `ai-verified-epp.json` 6/6,
  `ai-system-runtime.json` 12/12, `ai-system-runtime-items.json` 50/50,
  `ai-system-runtime-health.json` 24/24, `ai-system-actions.json` 5/5,
  `ai-system-smoothness.json` 13/13. Shodují se i kořeny cest:
  `program_data_root()` je tentýž adresář jako `LogService.Root` i
  `StateDirectory` a `ai-smart-model.json` má na obou stranách stejnou
  přednost aktuálního uživatelského záznamu před starým ProgramData.
- Protokol srdce fan agentu drží: zápis i čtení `fan-agent-heartbeat.txt` je
  `PID|UTC-O` s 28 znaky včetně sedmi desetinných, jen tisknutelná ASCII,
  jeden oddělovač, strop 96 B, omezení stáří na čase souboru i na čase
  hlášeném a ověření identity procesu. Host proto nemůže mylně považovat
  živého agenta za mrtvého.
- Čtyři hodnoty `Never` zůstávají i po přesunu stráže plánu do Rustu:
  `power_plan_guard.rs` střeží disk, displej, uspání i hibernaci jako
  `Source::Fixed(0)`.
- Dávka 208 vydána a nainstalována jako `17.252.0`. Brána
  `RELEASE_OK total=191,43s` (celý průchod `248,91 s`),
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `NATIVE_CACHE_HIT`,
  instalátor `77B3BD84D0F2AC28C78A00DE4A0A68B3C2D998D8BF9ED69FC00FF184154CE4BB`
  (47 010 774 B). Tichá instalace skončila `INSTALL_EXIT=0`, read-back EXE
  `17.252.0.0` a HKLM `17.252.0`.
- Oprava je v nainstalovaném hostovi prokazatelně: `SpankyhoOptimizer.RuntimeHost.exe`
  narostl z 1 988 608 B na 1 989 120 B a obsahuje marker
  `AI_POWER_RESTORE_ROW_UNPARSEABLE`. `Spanky.NativeCore.dll` zůstala beze
  změny (1 303 040 B, `1770781E…A861FB`), protože deník ovládá host.
- Živý důkaz: host po instalaci přepsal `ai-power-ownership.json` (7 řádků,
  všechny klíče kanonicky malými písmeny, 2 potlačené ruční zásahy) a v
  `power.log` ani `runtime-host.log` není od 19:10 jediná chyba.

## 17.252.0
- Dávka 208: deník vlastnictví AI pák má jeden tvar klíče pro oba zapisovatele.
  Správce `AdaptivePowerRuntimeService` skládal klíč řádku přesně z řetězce
  registru (`ActivePowerScheme` + `|` + nastavení), rustový host totéž
  nastavení ukládá vždy malými písmeny. Jedna páka se tak mohla rozdělit na
  dva řádky a `load_ownership` v tom vidí poškozený snímek: od té chvíle
  odmítne číst vlastní deník a celá adaptivní vrstva se mlčky vypne, dokud
  soubor někdo nesmaže. Nový `OwnershipKey` sjednocuje klíč při zápisu a
  `LoadAiPowerAsync` vrací slovník lhostejný k velikosti písmen.
- Ruční zásah se přestal respektovat jen proto, že byl zapsán jinak.
  Původní slovník byl při existujícím souboru citlivý na velikost písmen,
  takže řádek s `Suppressed` zapsaný druhým zápisem vyhledání minulo a AI
  přepsala boost, o kterém deník říkal, že ho drží uživatel.
- Obnova nezapomene na páku, jejíž plán nepoznala. `restore_core` řádek s
  GUIDem ve tvaru výstupu `powercfg` (s kulatými závorkami) jen přeskočil,
  nechal ho `managed` a o ničem neinformoval: AI byla vypnutá a páka zůstala
  navždy po ní. Teď o tom existuje záznam `AI_POWER_RESTORE_ROW_UNPARSEABLE`.
- Sada plánů pro návrat aktivace se počítá z kanonického identifikátoru.
  Dřív se do ní vkládal syrový text ze souboru, takže položka s GUIDem
  velkými písmeny nikdy neodpověděla `active.to_string()` a plán se po
  obnově neznovu neaktivoval — Windows dál držel hodnoty AI i po jejím
  vypnutí. Správcovská verze tento krok dělala lhostejným na velikost písmen
  a port to ztratil. Test `restored_scheme_id_matches_the_active_scheme_text`
  drží obojí: velká písmena se přečtou, závorkový tvar ne.

## 17.251.0
- Dávka 207: obnova AI pák neskončí v polovině. `restore_all` procházel
  řízené páky v jednom cyklu a jakákoli nedostupná páka (zámek plánu,
  odmítnutí accessu) ukončila celou obnovu `?` propagací. Zbytek pák
  přitom zůstal zapsaný v režimu AI a deník je nikdy nedal ven, takže
  uživatel ztratil kontrolu nad vlastním plánem. Každý řádek teď běží
  izolovaně: chyba jednoho se sčítá, loguje jako
  `AI_POWER_RESTORE_ROW_FAILED` a cyklus pokračuje. Návrat se chová jako
  celek — pokud alespoň jeden řádek selhal, vrací se chyba
  „Obnova AI pák je neúplná (chybějící/celkem)”. Deník přesto obsahuje
  všechny doposud zapsané obnovy.
- Rozhodnutí o obnově je čistá funkce, ne řada `if`. Nové
  `decide_restore` rozeznává tři stavy: návrat na základ plánu uvolňuje
  vlastnictví, cizí hodnota mezi tím vlastní vlastnictví potlačí a teprve
  hodnota přesně rovná zápisu AI zapíše původní hodnotu zpět. Test
  `restore_decision_covers_every_live_journal_shape` kontroluje všechny
  tři tvary, které deník na reálném stroji skutečně obsahuje.
- Snímek vlastnictví má strop ještě před načtením. `load_ownership`
  kontroloval velikost až po `fs::read`, takže poškozený nebo úmyslně
  nafouknutý soubor se nejdřív celý natáhl do paměti a teprve pak zamítl.
  Nyní se velikost ověřuje z `fs::metadata` a načítání se vůbec
  nezačne; kontrola po přečtení zůstává jako pojistka proti útoku
  mezerou mezi zjištěním velikosti a čtením.
- Chybové texty znovu říkají, co se nepovedlo. Dvě místa v `ai_system.rs`
  tiskla `{:?}` nad UTF-16 vektorem místo jména služby či cesty úlohy,
  takže řádek v deníku obsahoval tolik čísel, jak bylo dlouhé jméno,
  a nic užitečného. Popisovač se teď pojí se čitelným řetězcem a stejné
  pojmenování `packed` používají i sousední funkce; `blocked_reason` má
  znovu výpovědní hodnotu.

## 17.250.0
- Dávka 206: kontrola aktualizací neselže, když GitHub neodpoví.
  `CheckOfficialGithubAsync` ukládá naposledy ověřený release (verzi, URL
  installeru, SHA-256 a text changelogu) atomárně přes `AtomicFileService`
  do `github-release-cache.json`. Když se API neozve nebo odpoví chybným
  stavem (`HttpRequestException`, timeout, `SocketException`), vrací se
  tento ověřený výsledek místo hlášky o selhání, takže upozornění i
  automatická aktualizace fungují dál. Stáří je omezeno na 30 dní a manifest
  se znovu projde pravidlem `IsGithubManifest`, tedy týmiž kontrolami
  původu, shody tagu s verzí a délky digestu, které ho pustily původně.
  Chyba ve *formě* odpovědi (`InvalidDataException`) chybou zůstává — změna
  kontraktu se nesmí schovat za zastaralou cache.
- Zavření okna se konečně chová jako zrušení. `OperationCanceledException`
  z `CheckDesktopUpdateNotificationsAsync` spadla do obecného
  `catch (Exception)`, a proto každé vypnutí appky zanechalo v deníku chybu
  kontroly aktualizací, ke které nedošlo. Teď má vlastní zachycení a
  žádný ERR nezapisuje.
- Zablokovaná stránka Guru3D už nepřeruší řetězec upozornění.
  `CheckExostenzaAsync` pouštěl `HttpRequestException` do celé
  `CheckDesktopUpdateNotificationsAsync`; osm chyb `403 (Forbidden)` v
  deníku pocházelo z CDN, která návštěvy dočasně blokuje, a ne z GitHubu.
  Nedostupná stránka se teď chová jako „nelze zjistit": prázdný výsledek se
  uloží do `DriverReleaseCacheService` s desetiminutovou platností, takže
  další spuštění CDN nevytěžávají, a `--gpu-driver-smoke`, centrum
  ovladačů i náhled Exostenzy s prázdnou hodnotou počítají už dříve.
- Ověřeno naživo: `--update-smoke` zapsal reálný release `17.249.0`
  s digestem `1E42B3C5…AF6DAF`, který se shoduje s hashem vydaného
  instalátoru. Při dočasně záměrně nedostupné adrese API se vrátil týž
  ověřený manifest a deník obsahoval jen `GITHUB_RELEASE_CACHE_USED`
  a `GITHUB_RELEASE_CHECK_FALLBACK_CACHE`, žádnou chybu. `--gpu-driver-smoke`
  po změně prochází s `exostenza=621.47 | direct=yes`.
- Cache se testuje bez sítě: do `RunRetentionSmoke`, který už je součástí
  brány, přibyl ověřovací řádek `UPDATE_GITHUB_CACHE_SMOKE_OK
  newer=1 current=1 rejected=5 network=0` — novější verze se nabídne,
  instalovaná ne, a pět podob najednou se zamítne: cizí host, zkrácený
  digest, chybějící podpis, cizí podpisový algoritmus a stáří přes 30 dní.
  `CoreTests` **116/116**, `Spankyho.QualityTests` **43/43**, Release build
  **0 chyb**; zůstávají čtyři zdůvodněné nálezy analyzátoru
  v `SpankyhoOptimizer.Core`.
- Žádná změna ABI, exportů ani veřejného povrchu C#, proto žádný záznam
  v `quality-reviewed-api-retirements.txt`.

## 17.249.0
- Dávka 205: úklid varování bez změny chování. `cargo clippy --all-targets` pro
  `spanky-runtime-host` hlásí **0 varování** (předtím 28); `Spanky.NativeCore`
  zůstával čistý. Strokově opravených 22 nálezů: `io::Error::other` místo
  `Error::new(ErrorKind::Other, ...)` (5 míst), `is_none_or` místo
  `map_or(true, ...)` (4), `is_multiple_of` a `as_chunks::<N>()` v dekodérech
  UTF-16/UTF-32, `matches!(row.start, Some(2..=4))`, `strip_prefix('"')` v
  `split_executable`, odvozený `Default` pro `ProbeResult`,
  `and_then(DotNetDateTime::from_system_time)` místo zbytečné uzávěrky a
  `output.clear()` místo `truncate(0)`.
- Tři místa, kde by slučování parametrů jen přidalo vrstvu, mají
  `#[expect(clippy::too_many_arguments, reason = ...)]`: `feedback_aba` (osm
  naměřených vstupů jedné A/B/reference evaluace), `control_auto65` (kontext
  jednoho regulačního ticku) a `publish_health` (pole publikovaného health
  snapshotu).
- `ExperimentLease::try_acquire` otevírá lease s `.truncate(true)` a
  repetitivní `set_len(0)` zmizelo, protože `CREATE_ALWAYS` soubor vyprázdní.
  Obsah `pid=...` i výhradní `share_mode(0)` se nemění. V
  `calculate_hover_position` se dvě větve se stejným tělem sloučily přes `||`
  v původním pořadí podmínek; v `parse_task_xml_tags` zůstaly oba pozdní `let`
  vázány přímo u hodnot.
- C#: všech šest collection expression cílených na parametr
  `IReadOnlyList<InstalledAppInfo>` a `IReadOnlyList<StartupEntry>` nahrazeno
  polem `new[] { ... }` v `MainWindow.Debloat.cs` a `MainWindow.Startup.cs`;
  Release build appky má **0 varování**.
- Ověřeno: `cargo test --lib` **21/21**, `cargo fmt --check` na všech mých
  místech čistý (zbývající hlášené rozdíly jsou starší a nedotčené), cílené
  power-plan testy **92/92** (184 ms), Release build `SpankyhoOptimizer`
  0 varování. Žádná změna ABI, exportů ani veřejného C API povrchu, proto
  žádný záznam v `quality-reviewed-api-retirements.txt`.

## 17.248.0
- `run_agent` v `native/Spanky.RuntimeHost/src/fan_agent.rs` obnoví vlastní
  smyčku po panicu, nejvýše třikrát za život procesu (`AGENT_LOOP_PANIC_RESTARTS`),
  a to až poté, co `shutdown()` uvolnil pozadí writery a singleton mutex.
  Původní chování: `catch_unwind` kolem `runtime.run` při panicu vrátil chybu s
  `restart_requested = false`, proces skončil a na tomto stroji ho už nikdo
  nevrátil — `SpankyhoOptimizer-FanAgent` úloha má pouze logon trigger,
  `--fan-watchdog` úloha neexistuje a v HKCU Run žádná hodnota pro AI agenta
  nezůstává (ověřeno `Get-ScheduledTask`, 4. 12.). Přesně to odpovídá týdennímu
  tichu vrstvy, které zaznamenala dávka 200 (status JSON z 3. 10. při běhu
  hosta). Horní mez zabraňuje restartovací bouři u deterministické chyby.
- Deník nese `AGENT_LOOP_RESTARTED panics=N`, aby byl restart dohledatelný;
  žádné nové UI diagnostiky, žádné změny ABI ani exportů.
- Ověřeno: `cargo check` 0 chyb (2,97 s), `cargo clippy` bez nového nálezu v
  změněném úseku, `cargo test --lib` **21/21**, `cargo fmt --check` beze změny
  oproti předchozímu stavu.
## 17.247.0

- **Neplatný verdikt NativeCore už nezabije AI Smart smyčku.** `ai_smart.rs`
  skládalo rozhodování přes `require_native`, které při výsledku mimo
  dokumentovaný rozsah kódů panikovalo; totéž dělaly decodéry `workload`,
  `phase`, `mode`, `direction` a `SmartDateTime::from_abi`. Panic uvnitř
  `runtime.run` sice zachytí `catch_unwind` (`fan_agent.rs:1516`), ale
  `restart_requested` zůstane `false` – agent se už nerestartuje. Přesně ten
  řetěz deník z 2. 12. ukazuje: „AI system runtime shutdown failed",
  „Fan/AI agent cleanup failed", „Runtime host terminated unexpectedly".
  Nesoulad verzí DLL a hosta tedy AI vrstvu umlčí natrvalo, což je tentýž
  mechanismus, jímž dávka 199–200 umlčila self-heal.
- **Nové chování:** takový tick se vynechá a vrátí degrádované rozhodnutí
  (`enabled=false`, režim `OFF`, bias 0), tedy žádný nahodilý zásah do chlazení.
  Decodéry jsou teď totalní – kód mimo rozsah znamená neutrální hodnotu
  (`Unknown`, `None`, `OFF`, „teplota je stabilní", `DateTime.MinValue`).
  Selhání operace se hlásí jednou za operaci (`AI_SMART_NATIVE_VERDICT_FAILED`),
  aby trvalý version skew nezaplavil deník.
- **Žádná změna ABI, exportů ani UI:** mění se jen rozhodování uvnitř hosta.
  Ověřeno `cargo check` (0 chyb), `cargo clippy --lib` (žádné varování v
  `ai_smart.rs`), `cargo fmt -- --check` (žádný diff v `ai_smart.rs`) a
  `cargo test --lib` **21/21**.
- **Brána 17.247.0: `RELEASE_OK total=154,85s`, end-to-end 206,92s.** Dále
  `RELEASE_FULL_SMOKE_OK`, `RELEASE_READONLY_SERVICE_POLICY_OK elapsedMs=299`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, CoreTests 24/24 přímo v
  bráně, `NATIVE_CACHE_HIT` (NativeCore se letos měnit nemuselo) a
  `RUNTIME_HOST_VERSION_GUARD_OK 17.247.0`.
- **Vydáno a nainstalováno 4. 12. 2026 v 10:19 SEČ:** Compact instalátor
  `641F4EFE5AAAD693289B0427782FDD595F48DB3960B8D480F7716A6EC5A6835A`
  (46 998 486 B, 44,80 MB, `--silent-install` pod běžným UAC, exit 0).
  Read-back: `SpankyhoOptimizer.exe` **17.247.0.0**,
  `SpankyhoOptimizer.RuntimeHost.exe` **17.247.0.0** (1 983 488 B),
  `SpankyhoOptimizer.Core.dll` **17.247.0.0**, HKLM `DisplayVersion`
  **17.247.0**, `Spanky.NativeCore.dll`
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB` /
  1 303 040 B beze změny. Živý stav: `SourceVersion 17.248.0`.

## 17.246.0

- **Opraven release smoke stráže power plánu, který nemohl nikdy projít.** Průchod
  bránou 17.246.0 padl na `--full-smoke` s kódem 51 („Power Plan guard argument
  smoke failed: registered-command-not-owned,flag-not-first", `App.Cli.Ui.cs:524`
  chytá výjimku a `Environment.Exit(51)`). Dávka 197 (`0656869`) smoke přepsala pro
  backend `runtime-host` a zavedla v něm dvě assertace, které si protiřečí:
  1. vlastnictví registrované úlohy se rozhoduje proti **důvěryhodné
     nainstalované** cestě hosta (`TryReadOwnedGuardTaskGuid`,
     `PowerPlanGuardService.Part02.cs:113-151` čte `GuardHostPath()`), ale smoke
     stavěl `<Command>` z `C:\Synthetic\Spankyho Optimizer\…`. Syntetická cesta
     nunca nemůže být uznána jako naše, takže kontrola selhala vždy.
  2. `IsGuardHostFlagFirst` vyžaduje, aby režimový přepínač byl celý první token,
     ale dostával `expectedLogon` — tedy uvozenou cestu **+** přepínač. Před
     přepínačem je text, ne mezera, takže kontrola selhala vždy.
- **Oprava je jen v assertech, ne v ochraně.** Smoke teď bere `GuardHostPath()`
  (přesně tu cestu, kterou `BuildCreateArguments(guid, boot)` registruje) a obě
  pravidla aplikuje na `expectedArguments`, tedy zbytek za prvním tokenem, jak ho
  `schtasks` uloží do `<Arguments>`. Bez nainstalovaného hosta smoke padá s
  výslovným textem místo aby důkaz tiše přeskočil — produkt bez něj registraci
  odmítá také. Žádná změna ochranného pravidla, žádná změna registrovaných
  argumentů, žádné ABI.
- **Rust buildy mají Kache jako jediný wrapper.** `build-native.ps1` i
  `build-runtime-host.ps1` dřív nastavovaly `RUSTC_WRAPPER` pouze z
  `SPANKY_SCCACHE`, takže release cesty šly bez inkrementálního cache. Teď
  se přednostně najde `kache.exe` na `PATH` a teprve bez něj se padá zpět na
  sccache.
- **Cargo cíl release hosta přežívá mezi release.** `build-release.ps1` ho dosud
  skládal do `…\runtime-host-publish\target`, který brána před buildem smaže,
  takže se každé vydání recompilovaly odvislosti od nuly. Nově míří na
  `%LOCALAPPDATA%\SpankyDevCache\SpankyhoOptimizer\RuntimeHostReleaseTarget`,
  tedy stále mimo publish adresář, ale trvale. Izolace vůči sdílenému dev cíli,
  kterému může držet načtené binárky zdrojový smoke, zůstává.
- **`CARGO_TARGET_DIR` se vrací, nemaže.** `build-runtime-host.ps1` po buildu
  promennou smazal (`Remove-Item Env:\`), čímž zničil i hodnotu, kterou do
  procesu vložil volající. Stávající hodnota se teď čte před buildem a
  obnovuje v `finally`, takže ani selhání `cargo build` nenechá do brány
  proteklou cizí cílovou složku.
- **Cache nástrojů sdílené s globálními instalacemi.** `dev-perf-env.ps1`
  ukazuje `NPM_CONFIG_CACHE` a `UV_CACHE_DIR` na uživatelské cache místo
  adresářů pod `SpankyDevCache`, aby se balíčky nestahovaly dvakrát.
- **Zápis 17.245.0 má opravené důkazy.** Jeho dvě tvrzení se po změření na
  živém stroji ukázala neplatná (absence `ADAPTIVE_SELF_HEAL` nic nedokazuje,
  protože `power` je horký modul, a citované časové razítko patřilo odstavené
  kopii statusu v `%PROGRAMDATA%`); oprava je v odstavci 17.245.0 výše.
- **Výčet power nastavení přes `powercfg` se na tomto Windows nedá použít jako
  důkaz nepřítomnosti.** Dočasně jsem tvrdil, že část náběhových pák není v
  aktivním plánu a self-heal je proto bez účinku. `powercfg /query <scheme>
  <subgroup>` tu vytiskne shodně jen 6 procesorových nastavení u *každého* plánu
  včetně vestavěné Rovnováhy, pro EPP `36687f9e`, boost `be337238`, dec-policy
  `40fbefc7`, perf-check `4d2b0152`, dec-time `d8edeb9b` a inc-threshold
  `06cadf0e` vrátí jen hlavičku plánu, a `powercfg /dump` GUIDy neobsahuje.
  Skutečný stav drží deník `ai-power-ownership.json`: `Managed=true` pro EPP 20,
  boost 4, dec-policy 1→0, perf-check 15 a dec-time 1→4, kdežto
  `set_verified_power` (ownership.rs:110) vyžaduje zápis s rovností read-back, a
  živý status hlásí `VerifiedPowerSettingTransitionsThisSession: 30`. Páky tedy
  fungují; tvrzení jsem nikam nepředal jako vlastnost produktu a opravuji je i v
  pracovním postupu.
- **Žádná změna chování produktu:** žádné ABI, žádný export, žádný UI zásah.
  Jde o vydavatelskou infrastrukturu, opravu záznamu a opravu release smoke;
  ochranné pravidlo pro stráž power plánu ani registrované argumenty se nemění.
- **Brána 17.246.0: `RELEASE_OK total=120,03s`, end-to-end 167,16s.**
  `RELEASE_FULL_SMOKE_OK` tedy poprvé, co tento smoke v betonu drží; dále
  `RELEASE_READONLY_SERVICE_POLICY_OK elapsedMs=310`, CoreTests **116/116**
  (24/24 přímo v bráně, 92 power-plan regulí cíleně), Quality **43/43**,
  `NATIVE_CACHE_HIT`, `RUNTIME_HOST_CACHE_HIT` a
  `RUNTIME_HOST_VERSION_GUARD_OK 17.246.0`.
- **Vydáno a nainstalováno 4. 12. 2026 v 10:03 SEČ:** Compact instalátor
  `838A82C540646933A8CDE1BA924A2D1021F90CE2717ADBB8A7F5D75BBA3D04BC` (44,82 MB,
  `--silent-install` pod běžným UAC, exit 0). Read-back:
  `SpankyhoOptimizer.exe` **17.246.0.0**, `SpankyhoOptimizer.RuntimeHost.exe`
  **17.246.0.0**, `SpankyhoOptimizer.Core.dll` **17.246.0.0**, HKLM
  `DisplayVersion` **17.246.0**, `Spanky.NativeCore.dll`
  `1770781EA887AF32DE44CC7B88A35F334F5F9EDF87B66534B6D98AD0FBA861FB` /
  1 303 040 B. Živý stav: `SourceVersion 17.247.0`,
  `ReleaseEvidenceStatus VERIFIED_CHECKPOINT_DESKTOP_HASH`.

## 17.245.0

- **Příčina minutových panik adaptivního ticku: `unwrap_or` vyhodnocuje svůj
  argument vždy.** `ensure_base_settings` držela cíl položky jako `Option<i32>`
  a cíl počítala přes `fixed.unwrap_or(match name { … _ => unreachable!(…) })`.
  Pro řádek s pevnou hodnotou je `fixed` `Some`, jenže Rust vyhodnotí argument
  `unwrap_or` i přesto – a tamní `unreachable!()` odpálí paniku. Stalo se už v
  první položce katalogu (`cpu-min` je pevná pětka), tedy pokaždé, co se větev
  self-healu provedla. Katalog je teď typovaný výčet `BaseTarget`
  (`Fixed(hodnota)` versus pojmenovaný cíl profilu či režimu), takže se na
  nepopsanou větev nedá dosáhnout a úplnost hlídá kompilátor. Chyba je ve
  kódu od portu orchestrace do Rustu (`a9a84d5`, zdroj 17.155.0); živě se
  projevila od 06:42 dnes, kdy běžící host poprvé prošel podmínkou
  `power_managed && tuner_plan_active && active == plan`.
- **Co panika stála:** tick skončil dřív, než se sestavil status a než se
  dostala na řadu chladicí logika `AUTO65_COOLING_LIMIT` (zápis
  `maybe_write_status` leží za panikou). Ukazatel `last_base_heal_stamp` se
  neaktualizoval, takže padalo každých 60 s: v `power.log` je 106 řádků
  `tick panicked` od 06:42:30 do 08:28:06, potom instalace hosta restartovala a
  nových řádků je nula.
- **Koriguji důkazy tohoto zápisu po ověření na živém stroji.** Dřívější
  tvrzení o nich neplatilo:
  - Absence `ADAPTIVE_SELF_HEAL` v logu nic nedokazuje – `logging::info`
    zahazuje INFO horkého modulu `power`, pokud není zapnutý performance režim
    (`logging.rs:100`), tedy nula řádků by byla i při funkčním self-healu.
  - Čas 3. 10. 08:38 patří odstavené kopii
    `%PROGRAMDATA%\SpankyhoOptimizer\adaptive-power-runtime.json` (62 dní
    stáří). Živý zápis jde do
    `%LOCALAPPDATA%\SpankyhoOptimizer\FanAgent\adaptive-power-runtime.json`
    (`paths.rs:76`) a po opravě se obnovuje průběžně (stáří 6 s při kontrole).
  Funkčním důkazem, že tick dochází za dřívější panic místo, je právě tohle
  obnovování plus nula nových panic řádků po restartu hosta.
- **Koriguji tvrzení z 17.244.0:** „adaptivní vrstva nepřepisuje nic" bylo
  mylné. `apply_mode` (EPP, Boost, práh, kontrolní krok, hold) běží v ticku
  *před* větvi self-healu, takže přepnutí režimu fungovalo. Neplatilo to od
  okamžiku, kdy se panika přestala chytat jako chyba – a INFO hlášky o tom v
  produkčním režimu nejsou, protože `power` je horký modul.
- **AI se po restartu Windows vypnula sama:** `mutate_setting` považovala
  jakékoli `current != applied` za ruční zásah a páku trvale potlačila. Jenže
  přesně to dělá `power-plan-guard` při startu a přihlášení a `restore_all` při
  vypínání – vracejí základ plánu. Živý deník to má černé na bílém:
  `core-min` má `Original=100 Applied=25 Suppressed=True` a v plánu je
  skutečně 100. Nové pravidlo: návrat na základ plánu (`current == original`)
  ruční zásah není, potlačení se zruší a páka se znovu ujme; vlastní hodnota
  uživatele (`50`) se potlačí pořád. Stejné pravidlo zrcadlově v řízené
  `AdaptivePowerRuntimeService.Runtime.cs`.
- **Potlačení je konečně vidět:** `AI_POWER_MANUAL_OVERRIDE` se psal jako INFO
  do horkého modulu, tedy do produkčního logu se nikdy nedostal. Teď je to
  `error` a text říká `suppressed`, aby odpovídal stavu záznamu.
- **Ověřeno:** `cargo test --lib` 21/21 (tři nové predikativní testy na
  `is_manual_override`/`back_on_plan_base` nad živými tvary deníku),
  `cargo clippy --lib` bez nálezu ve změněných souborech, QualityTests 43/43,
  build hlavního projektu Release. Bez změny ABI.

## 17.244.0

- **Diagnostika panik z 17.243.0 se sama oslepila: reference na box není
  payload.** `catch_unwind` vrací `Box<dyn Any + Send>` a `&payload` se tiše
  koercuje na `&(dyn Any + Send)` nad samotným boxem, ne nad jeho obsahem.
  `downcast_ref::<&str>()` i `downcast_ref::<String>()` pak míjejí a každá
  panika hlásí jen „non-string panic payload". Přesně to ukázal živý deník:
  `Adaptive runtime power tick panicked: non-string panic payload`. Nový
  `panic_detail_boxed` box nejdřív rozbalí a `panic_detail` zůstal soukromý,
  aby se past nedala opakovat. Dva regression testy drží obojí: rozbalený box
  vynese text paniky, reference na box vynese fallback.
- **Čtyři místa paniku zahodila úplně:** `scheduler_evidence::run_probe`
  mapoval paniku sondy na `Err(())`, tedy na „nedokončené měření“ – AI se
  chovala, že důkaz není, aniž by se dalo poznat, že selhala logika.
  `WM_PAINT` hover popupu volal `record_hover_failure` bez důvodu a dvě
  rozhodnutí v `update_ai_guards_and_submit` (`allows_background_experiment`,
  `allows_new_priority_trial`) končila na `unwrap_or(false)`, tedy jako
  trvalé tiché odmítání experimentů. Chování zůstává bezpečné, ale příčina se
  teď pokaždé zapíše.
- **Host má panic hook do deníku:** do stderr bezkonzolového procesu se nikdo
  nedívá, takže místo vzniku paniky nešlo zjistit. `logging::init` nyní
  zaznamenává `PANIC_SITE <soubor>:<řádek>`, a to jednou za místo, aby
  opakovaná minutová panika nevytlačila ostatní obsah logu.
- **Nález ze živého systému, dosud nevyřešený:** `Adaptive runtime power
  tick panicked` běží od 06:42, tedy od instalace `17.242.0`, každých 60 s
  (75 záznamů v `optimizer.log` i `power.log`). Adaptivní vrstva proto v
  terénu nepřepisuje nic – ani EPP, ani Boost, ani novou náběhovou rampu.
  Všechny `.expect()` v `tick` kryje podmínka, která v danou chvíli platí,
  takže zdroj leží hlouběji v nativních voláních; příčinu ukáže až toto vydání.
- **Testy:** `cargo test --lib` 18/18 v RuntimeHostu (dříve 16/16, přidány dva
  regression testy na panic payload), `cargo clippy --lib` bez nového nálezu
  ve změněných souborech. Bez změny ABI: mění se jen interní diagnostika
  hosta, žádné rozhraní.

## 17.243.0

- **Paniky v hosti konečně řeknou příčinu:** patnáct míst v `fan_agent.rs`,
  `tray.rs`, `hardware_bridge.rs` a `latest_only_lane.rs` zahazovalo payload
  `catch_unwind` a do deníku psalo jen „… panicked". To má dva důsledky:
  (1) deník nedokáže rozlišit dvě různé paniky ze stejného místa, protože
  deduplikace chyb jde za textem zprávy – druhá, nová panika vypadala jako
  opakování té první a zmizela; (2) `io::Error` z `join()`u vláknového workeru
  nesl jen obecný text, takže volající viděl „worker panicked" bez důvodu.
  Pomocné funkce `panic_detail` a `panic_report` (doteď lokální v
  `latest_only_lane.rs`) přesly do `logging.rs` a volání sjednotila; zápis je
  i nadále pod `catch_unwind`, aby se panika z window procedure neopakovala.
- **Adaptivní vrstva měla málo pák: přidána náběhová rampa (dávka 198):**
  AI dosud přepínala jen EPP a Boost. To stačí na to, *jak moc* si procesor
  řekne, ne na to, *jak často a kdy* ho Windows přepnou – a právě tam vznikají
  mikro-zásekky. Režim nyní mění i tři náběhové páky podskupiny
  `54533251-82be-4824-96c1-47b60b740d00`: práh zvýšení výkonu
  `06cadf0e-…`, délku kontrolního kroku `4d2b0152-…` a nově i dobu držení taktu
  `d8edeb9b-…` (počet za sebou jdoucích kroků pod poklesovým prahem). Cíle
  počítá `AdaptivePowerProfile::ramp_targets`: klid vyšší práh a okamžitý pokles
  (šetří), vyvážený režim základ, výkon nižší práh i kratší krok, ale držení
  taktu šestinásobné, aby se kratším krokem nezkrátila i setrvačnost
  (vždy ~60 ms). Vše pět v jedné transakci – polovičně přepnutý režim
  (krátký krok + pozdní hold) je přesně ta trhanost, proti níž rampa stojí.
- **Klidový režim je agresivnější, protože nic nestojí:** `1 => 26 | (4 << 8)`
  místo `30 | (3 << 8)`. Režim se přepíná až po ticku, takže první sekundu po
  návratu uživatele stále platí klidová hodnota; boost se žádá jen při zátěži,
  takže agresivnější klidovou hodnotu nic ne stojí.
- **Self-heal léčí cíle aktuálního režimu, ne základ profilu:** katalog
  `ensure_base_settings` rostl z 12 na 14 položek (`984cf492-…` čas zvýšení
  pevně 1, `d8edeb9b-…` čas snížení dle režimu). Bez toho by každých 30 s
  smazal výsledek přepnutí režimu a roztočil plán mezi dvěma hodnotami.
- **Odstraněn mrtvý `clamp_performance_epp`:** sahal po poli, které v profilu
  není, a na noteboocích je zbytečný – tepelnou ochranu už dělá `choose_mode`
  (`thermal_votes ≥ 2` ⇒ zpět na vyvážený režim). Navíc by rozsynchrónizoval
  A/B/A ladění EPP, které porovnává čtenou hodnotu s referenční: podražená
  hodnota by se nikdy neshodovala a pokus by skončil timeoutem.
- **Živě ověřeno, že nové páky existují:** `PowerReadACValueIndex` na aktivním
  plánu `0edf4e96-…` vrátilo pro `d8edeb9b-…` i `984cf492-…` hodnotu 1 (exit 0),
  ač v registru plánu žádný explicitní klíč nemají – cesta zápisu tedy neprochází
  přes „chybí ⇒ přeskoč". Současné hodnoty: EPP 12, krok 15 ms, práh 10,
  poklesový práh 8, Boost 4.
- **Testy:** dva Rust unit testy nad tabulkou a mezními hodnotami
  (`ramp_targets_*`); `cargo test --lib` 16/16 v RuntimeHostu, 179/179
  v NativeCore, CoreTests 116/116, QualityTests 43/43. Managed zrcadlo tabulky
  běží jako další bod stávajícího service smoke bundlu
  (`ADAPTIVE_RAMP_TARGETS_SMOKE`), který brána vyhodnocuje podle exit kódu –
  tedy bez nového testovacího souboru, jak vyžaduje dohodnutý rámec
  „CoreTests zůstává devět zdrojů / 116 testů". `cargo check` i build
  aplikace bez chyb a varování.

## 17.242.0

- **Účet API po starších dávkách: čtyři změněné podpisy musely do ledgeru:**
  `api-compat-gate.ps1` hlásil `API_COMPAT_BREAK unreviewed=4` na `.ctor` a
  `Deconstruct` recordů `OperationJournalEntry` a `RegistryBackupValue`.
  Odešly se při rozšíření záznamů (přídavná `AppliedDword` a další pole),
  tedy v dávkách `23b81af` a `684ab8e`, jen nikdy nedostaly záznam o revizi.
  Připsány byly čtyři přesné řádky baseline (CRLF, bez duplicit), brána znovu
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=616 added=150 entries=6093`.
  Žádný člen se kvůli tomu nesměl vrátit ani zakapslovat: jde o interní
  sestavení aplikace, ne o veřejnou knihovnu.

## 17.241.0

- **Hlídání power plánu je režim RuntimeHostu, soubor `power-plan-guard.cmd`
  zmizel:** oba plánované úkoly (`\SpankyhoOptimizer-PowerPlanGuard` a
  `-Boot`) nyní spouštějí nainstalovaný `SpankyhoOptimizer.RuntimeHost.exe` s
  příznakem `--power-plan-guard` a šesti hodnotami
  `<guid> <epp> <core-min> <inc> <dec> <perf-check>`. Důvod je bezpečnostní:
  SYSTEM úkol spouštěl skript v `C:\ProgramData\SpankyhoOptimizer`, kam má
  zápis běžný lokální uživatel, a `DataRootSecurityService` to mohlo srovnat až
  po registraci. Nový `power_plan_guard.rs` (607 řádků) čte a píše jen skrze
  ověřené NativeCore exporty, před zápisem ověří, že plán Windows ještě zná
  (`spanky_get_power_scheme_snapshot_utf8`), a aktivaci opakuje maximálně
  3× se 2sekundovým odstupem; chybové kódy `1..4` rozlišují neplatný požadavek,
  chybějící plán, nepovedenou mutaci a neshodu aktivního plánu. Registrace
  odmítne běžet, pokud nainstalovaný host nezná příznak
  (`IsGuardHostVersionCurrent`), jinak by starý host spustil fan/AI agenta jako
  LocalSystem. ABI se nemění: export `spanky_guard_exec_owned_guid_utf16` má
  pořád čtyři texty a výstup `1/0/-1`, jen posledním dvěma parametrům se
  přeložil význam (`trusted_cmd` → `trusted_host`, `script` → `flag`); čtečky
  deníku zachovávají stejnou gramatiku záznamu, takže staré i nové zápisy
  projdou touž regularizací. Zbytky `.cmd`/`.ps1` z předchozích instalací
  maže úklid, `DataRootSecurityService` místo skriptu zpevňuje status log.
- **Oprava: formát času v hosti násobil hodiny a minuty dělitelem 100× větší:**
  `time.rs` dělil `ticks_in_day` číslem `3_600_000_000_000` (místo
  `36_000_000_000`) a `60_000_000_000` (místo `600_000_000`), takže
  `2026-12-04T04:26:39,7338421Z` se zapsalo jako `00:02:39.7338421` a zpět
  se-parsovalo na jiný okamžik. Není to jen kosmetika: ze stejné funkce čte
  heartbeat fan agenta `watchdog::is_heartbeat_fresh`, který mimo první minutu
  každé hodiny tvrdil, že živý agent nežije, a watchdog proto znovu startoval
  `--fan-agent`. Stejně zkreslené byly časy v AI deníku i ve status logu
  hlídání. Opraveno oba směry a přichyceno sedmi testy, které projdou celých
  24×60 hodin a minut a srovnají výstup s `DateTime.ToString("O")`.
- **Oprava: tři wrappery v hosti četly HRESULT jako verdikt `0/1`:**
  `get_active_power_scheme`, `set_active_power_scheme` a `read_ac_power_value`
  chovaly `0` jako „nic nenalezeno" a `1` jako úspěch. Nativní exporty ale
  vracejí `PowerGetActiveScheme`/`PowerSetActiveScheme`/`PowerReadACValueIndex`,
  kde `0` je úspěch; řídicí vrstva `RustNativeCore.*` testuje stejné `== 0`.
  Důsledek: `active_spanky_scheme` vrátil `None` vždy, celá orchestrace
  `apply_mode` / `ensure_base_settings` / `restore_all` v hosti byla od dovozu
  `a9a84d5` mrtvá a moc nad power plánem držel výhradně managed engine.
  Absence nastavení se teď rozlišuje jen od `0x80070002` a `0x80070490`
  (windows-rs skládá Win32 chyby do `0x8007xxxx`), ostatní kódy zůstávají chyba,
  takže odmítnuté čtení se nesmí tvářit jako „nastavení neexistuje".
- **Ověřeno, že oba engines nemůžou plán přetahovat:** host i aplikace sdílejí
  deník `ai-power-ownership.json` pod týmž meziprocesovým zámkem
  (`<deník>.lock`, `FileShare.None`, 60 s / 50 ms retry, kódy `0x80070020`/
  `0x80070021`), drží stejný `Local\SpankyhoOptimizer.FanAgent.SingleInstance`
  (resp. `.AiAgent.`) mutex a před startem agenta se oba ptají na čerstvost
  heartbeatu, který akceptuje jméno aplikace i hosta. Session politika
  (`spanky_runtime_host_should_run_in_session`) navíc nechává agenty běžet jen
  mimo Session 0, tedy právě v jedné interaktivní relaci.
- **Oprava: zkrácené čtení kanálu Event Logu se vydávalo za odpověď:**
  `read_windows_update_errors` vracelo spočítaný podíl i po selhání enumerace,
  takže UI mohlo ohlásit „Bez nedávných chyb" místo „neověřeno". Nyní
  nekompletní výčet nemá verdikt; managed strana má sentinel
  `UpdateErrorCountUnknown = -1` a limit sondy `80` je konstanta, kterou UI
  zobrazí jako „80+ nedávných chyb".
- **Oprava: diagnostika opravů schovávala nepovedené dotazy:** čtyři place
  `catch { }` ve `SystemRepairDiagnosticsService` (memory compression,
  SvcHostSplitThresholdInKB, IPv6 transition, inventura úloh) mlčky počítaly
  výsledek jako čistý. Selhání teď sbírají jménoprovideru a stav je
  „Nepodařilo se ověřit: …", tedy `healthy = false`, nikoli „Bez nalezeného
  driftu".
- **Oprava: po upgradu zůstal plán bez hlídání:**
  `PerformanceProfilesService` při zachování plánu přesunulo hlídání jen tehdy,
  když už nějaké existovalo a mířilo jinam. Pokud úkol zmizel (odinstalace,
  cizí cleanup), plán zůstal nezajištěný a žádná automatická cesta ho nevrátila.
  Neexistence je teď brána jako drift a hlídání se zaregistruje – ale jen pro
  právě aktivní plán, aby záměrně nezapnuté boot-time aktivace nepřepsalo volbu
  uživatele.
- **Přechod ze staré generace hlídání nesmí stroj zamrzet:** nová generace
  pozná vlastní úkol jen podle akce na ověřeného hosta, jenže reálné stroje
  mají v plánovači ještě starou podobu
  `cmd.exe /D /S /C ""C:\ProgramData\SpankyhoOptimizer\power-plan-guard.cmd" <guid> …"`.
  Ta počítala jako „cizí nebo neočekávaná definice", takže
  `EnsureGuardTasksMayBeReplaced` zablokoval `schtasks /Create` a upgrade by stroj
  nechal v půlce; stejně by `ResolveConsistentGuardTaskGuid` zablokoval čištění
  duplicít power plánů, protože starý úkol plán stále chránil. Proto přibyl export
  `spanky_guard_legacy_cmd_owned_guid_utf16` s vlastní bránou
  `GuardLegacyCmdAbi = 0x000D8300` (`spanky_native_version` 0x000D8200 →
  0x000D8300, crate `spanky-native-core` 13.94.0 → 13.95.0) a spravovaným
  fallbackem pro starší jádro. Přijímá `cmd.exe` z `Environment.SystemDirectory`,
  trojici spínačů `/D /S /C` (libovolná velikost písmena, tabulátor jako
  oddělovač), náš skript bezpodmínečně na prvním místě a za ním GUID plus
  nejvýš 11 skalárů bez shell metaznáků; obě rozepsání vnější uvozovky
  (`""…"` i bez ní) jsou platná. Odmítnuté zůstávají stejné hrany jako u
  dřívějšího pravidla: cizí skript, naše cesta až za cizím příkazem, druhý
  příkaz přes `&`, `0x14`, 12. hodnota, NUL znak, ne-ASCII text a
  nevyvážená uvozovka.
- **Prevzetí je právo úkol přepsat či smazat, nikdy právo ho spustit:**
  `IsGuardTaskMigratable` (přepis i mazání) akceptuje obě generace, zatímco
  `IsOwnedGuardTaskXml`, `TaskXmlMatches` a `EnsureGuardTaskMayBeRun` zůstaly
  jen pro hosta. Důvod je přesně ten, proč `.cmd` mizí: skript ležel ve složce,
  kam má zápis lokální administrátor, a spustit ho jako LocalSystem by
  znamenalo spustit cizí kód. Starý úkol se proto po migraci nahradí, ne
  ponechá jako „funkční hlídání", a plán se zjišťuje
  `TryReadGuardTaskGuidAnyGeneration` přes obě generace.
- **Oprava: statická brana přepisu čekala jména z minulého refaktoringu:**
  `tools/verify-network-transition-batch.ps1` ověřovala literál
  `transitionUnknown = true`, ale davka 197 sloučila stav do kolekce
  `unverifiable`. Očekávání převedeno na nová slova a zároveň zpřísněno:
  brana teď vyžaduje i `issues.Count == 0 && unverifiable.Count == 0`, takže
  rozlišení „nezjištěno" od „potvrzený drift" nesmí zmizet.
- **Oprava: brána zveřejňovala lokální update bridge do chráněného data
  rootu:** `build-release.ps1` s přepínačem `-PublishLocalUpdateBridge` zkopíroval
  instalátor do `%ProgramData%\SpankyhoOptimizer\release-bridge` jako běžný
  uživatel, jenže data root zpevňuje instalátor na práva pouze pro
  administrátora. Brána proto spadla na `Access to the path … is denied` až po
  kompletním buildu a vydání release tím skončilo za `RELEASE_MANIFEST_OK`.
  Nyní sonda ověří zakládání, přepis a mazání v obou cílových adresářích hned v
  preflightu a neúspěch oznámí jako `LOCAL_UPDATE_BRIDGE_NOT_WRITABLE`
  (release pak buď běží elevovaně, nebo se přepínač vynechá). Měří se u
  reálného stavu stroje: sonda vrátila `False`, dokud data root zůstával
  zamčený. Součástí je atomická publikace – instalátor i `local-update-manifest.json`
  a `update-source.txt` se zapisují do dočasné sousední cesty, instalátor se
  pojmenuje až po vlastní kontrole SHA-256, takže běžící aplikace nikdy nevidí
  půlku souboru. Zjistilo se i to, že bridge byl posledních ~50 release
  zastaralý (manifest nabízel `17.184.0`); žádnou škodu to ale nezpůsobilo,
  protože `AppUpdateService.IsNewerVersion` nabízí jen `remote > installed`,
  tedy sestupná výzva k aktualizaci nevznikla.
- **Živě ověřeno na reálném stroji (4. 12. 2026, 04:45 UTC):** přes produkční
  cestu (registrace úkolu → `RunNowAsync` → read-back) skončil host s
  `EXIT=0`, jedním novým záznamem
  `[2026-12-04T04:45:06.1092012Z] OK guid=0edf4e96-2df5-46e6-843d-aca5b93e0861 repaired=0 attempt=1`
  se správnou hodinovou minutou, 126 ms a `AC_VALUES_UNCHANGED` (18 AC hodnot před i
  po), status log 17 071 → 17 169 B. Cílové testy: 7× `time`, 2×
  `power_plan_guard` (host), 17× `power_guard` (NativeCore).
- **Migrační brána ověřena nad skutečnými úkoly (4. 12. 2026, elevovaně, jen
  pro čtení):** oba žijící úkoly `\SpankyhoOptimizer-PowerPlanGuard` i `-Boot`
  měly uloženou přesně podobu
  `/D /S /C ""C:\ProgramData\SpankyhoOptimizer\power-plan-guard.cmd" 0edf4e96-2df5-46e6-843d-aca5b93e0861 20 00000014 100 00000064 10 0000000a 8 00000008 15 0000000f"`
  a produkční cesty na nich vrácely `IsGuardTaskMigratable = True` s
  `guid=0edf4e96-…`, tedy `REPLACE_ALLOWED=ano` a
  `RESOLVED_GUID=0edf4e96-…`, zatímco `IsOwnedGuardTaskXml = False` a
  `TaskXmlMatches = False` – cizí úkol nadále zůstává odmítnut. PARITY sonda
  hlásí `ABI 0x000D8300 … TOTAL_DIFFERENCES 0 … PROBE_POWER_GUARD_OK` na 30
  textových a 7 XML případech (spravovaná oracle × export × propojená cesta),
  `cargo test` 22/22, `dotnet test tools/CoreTests` 116/116.

## 17.240.0

- **Přepsaná revize zdrojů nesmí zůstat na disku jako „známě dobrá":**
  `UpstreamSourceUpdateService.DownloadSnapshotAsync` smazal
  adresář `previous` až na začátku příští výměny, takže po úspěšném
  přepnutí zůstala celá stará revize ležet bez užitku. Přestože
  `RecoverInterruptedSnapshotSwap` čte `previous` jen tehdy, když
  `current` chybí, tato již nepoužitelná kopie zůstávala kandidátem
  na obnovu i týdny stará. Naměřeno na reálném stroji: 6 adresářů
  `previous` = 91 991 KB (≈89,8 MiB), z toho `winhance/previous`
  ze 7. 10. 2026 a `removewindowsai/previous` ze 29. 10. 2026 — tento
  zdroj už není v seznamu `CoreSources`, takže ho neměl kdo smazat.
  Výměna byla vytažena do `CommitSnapshotSwap`, která po
  zaktivování nové revize `previous` uvolní; krizové okno mezi
  oběma přejmenováními je stále chráněné a neúspěšná výměna vrací
  starý `current` na místo. Smoke `RunInterruptedSnapshotRecoverySmoke`
  nyní ověřuje obojí (vyčištěný `previous` i obnovu po nezdařené
  aktivaci).
- **Read-back DNS musí potvrdit i pořadí, ne jen množinu:**
  Zápis nastavuje prioritu vědomě — `set dnsserver address=` je
  primární resolver a `add dnsserver index=N` řadí další — a UI slibuje
  „Nastavuji → Primární DNS: X • Sekundární DNS: Y". Ověření po zápisu
  ale zjišťovalo jen `expected.All(current.Contains)`, tedy že obě
  adresy nějak existují. Prohozená dvojice (typicky po zásahu DHCP
  nebo jiného nástroje) proto prošla jako úspěch a uživatel dostal
  opak toho, co aplikace napsala. Nové `ResolversMatchExpectedOrder`
  porovnává sekvenčně pouze rodiny, do kterých zásah smí sahat, takže
  cizí rodina (např. IPv6, kterou plán neměnil) stále neruší výsledek
  a chybějící či nadbytečný resolver se chová jako dřív. Stejná díra
  byla i v ověření rollbacku, kde snapshot drží pořadí přesně tak,
  jak ho zápis zadal. `RunReadbackGuardSmoke` nyní odmítá
  prohozenou dvojici i prohozenou dvojici vedle cizí rodiny.
- **Úklid staged hosta nesmí vstoupit do odkazu:**
  `PruneRuntimeHostStages` enumeruje obsah každé staged verze
  rekurzivně, aby změřil uvolněné bajty a exkluzivním otevřením
  ověřil, že host běží. Použil přitom `SearchOption.AllDirectories`,
  což na .NET 11 do adresářových odkazů vstupuje (doloženo sondou:
  `stage/link/precious.txt` se ve výčtu objeví). Soubor za odkazem
  pak aplikace zamkla cizímu procesu, započítala jeho velikost mezi
  „uvolněné" a jediný zaneprázdněný cizí soubor by celý stage navěky
  označil za „in use" — tedy přesně opak toho, čemu úklid slouží.
  Pravidlo ve stejném souboru (`PruneUnreachableFiles`) i
  pravidlo v `ArchiveSafetyService` přitom výslovně zakazují rekurzi
  přes reparse pointy; jen tato větev ho nedodržela. Výčet nyní
  používá `EnumerationOptions` s `AttributesToSkip = ReparsePoint` a
  `IgnoreInaccessible = false`, takže se chování při nedostupné
  větvi nemění. Smoke `RunRecognitionSmoke` staví stage s odkazem na
  cizí adresář a trvá na tom, že cizí soubor zůstane nedotčený a
  nezapočítaný; na systému bez oprávnění tvořit symbolické odkazy se
  tato část oznámí jako `stagedLinkSkipped=false`.

## 17.239.0

- **Chybné čtení nativního exportu nesmí smazat naučený model:**
  `AiWorkloadForecastService.Persist()` volal
  `RustNativeCore.TryReadAiWorkloadForecastState`, který při neúspěchu
  vrátí `false` a svá výstupní pole vynuluje. Větev pro `false` ale
  hodnoty i tak přiřadila a vzápětí zapsala soubor, takže přechodný
  výpadek exportu (obsazený handle, zrušená operace) zničil
  týdny naučených tichých hodin nejen v paměti, ale trvale na disku.
  `UseManagedFallback()` měl tutéž chybu. Nyní obě místa při `false`
  ponechají řízenou kopii modelu, nechají `_dirty` platit a jen
  zahodí nativní handle; další cyklus model buď znovu načte, nebo
  teprve zapisuje po skutečně úspěšném čtení.
- **Odinstalace zastavuje procesy podle cesty, ne podle jména:**
  vygenerovaný `Uninstall-SpankyhoOptimizer.ps1` končil u
  `Get-Process -Name $names`, kde
  `$names = @('SpankyhoOptimizer','SpankyhoOptimizer.RuntimeHost')`.
  Důsledek byl dvousměrný: zabit byl i proces, který v cílové složce
  vůbec neleží (vývojářský nebo přenosný build spuštěný jinde, a to i
  ve chvíli, kdy právě zapisuje registry), a naopak přehlédnuté
  dodávané pomocné procesy (`RestartAgent.exe`) nechaly celou instalaci
  ležet jen bez registrovaného odinstalačního záznamu. Nový
  `BuildProcessStopBlock()` sbírá PID podle `Path` pod
  `$resolved` + oddělovačem, čeká na ukončení nejvýš 5 s a jméno
  už se nikde nevyskytuje. Falsifikační sonda na starém pravidle:
  `RestartAgent.exe` zůstal naživu, cizí `devbuild\SpankyhoOptimizer.exe`
  zabit byl.
- **Skripty pro Windows PowerShell 5.1 musí nést UTF-8 BOM:**
  odinstalační skript i skript spuštěný při běhu,
  `RemoveWindowsAi.runtime.ps1`, se zapisovaly bez BOM, zatímco je
  spouští `powershell.exe` (5.1), který soubor bez BOM dekóduje
  v ANSI kódové stránce — na tomto hosti cp1250. Naměřeno: místo
  `…,200,…,237` přišlo `66,101,122,112,101,258,136,…,258,173`,
  tedy jedno písmeno rozpadlé na dva znaky. Česká ochranná hláška
  cesty je pak nečitelná a hlavně se rozpadne cesta instalace
  obsahující nestandardní znak, takže kontrola selže jinak, než
  zamýšlí, a `rmdir` nemaže nic. Oba zapisovače nyní emitují
  `UTF8Encoding(encoderShouldEmitUTF8Identifier: true)`.

## 17.238.0

- **Instalátor kontroluje a stahuje přesně tu složku, kterou balíček
  skutečně načítá:** `InstallerPrerequisites.HasDesktopRuntime10` hledal
  `Microsoft.WindowsDesktop.App` ve verzi 10 a `DotNetUrl` ukazoval na
  `windowsdesktop-runtime-10.0.12-win-x64.exe`. Hlavní aplikace je
  framework-dependent WinUI 3: její `runtimeconfig.json` vyžaduje
  `Microsoft.NETCore.App` 11 a Windows App SDK nese balíček vlastní
  (self-contained), takže se `WindowsDesktop.App` nikdy nerezolvuje.
  Důsledek ve dvou směrech: stroj, který měl Desktop Runtime 10, ale
  neměl `Microsoft.NETCore.App` 11, kontrolou prošel, nainstaloval se
  balíček, který aplikace nikdy nerezolvuje, a po dokončení aplikace
  nenaskočila. Obráceně: stroj s .NET 11 bez Desktop 10 vypadal jako
  „požadavek nesplněn“ a stáhl zbytečných 60 032 984 B. Nyní
  `HasRequiredDotNetRuntime` zjišťuje `RequiredRuntimeFramework`
  o `RequiredRuntimeMajor` (11), `DotNetUrl` je odvozen od
  `DotNetRuntimeRelease` a `DotNetSha512` je overitelný SHA-512 staženého
  binárního balíčku (32 924 288 B). Jméno konstanty záměrně neobsahuje
  „Version“: brána zakazuje v `InstallerMain.cs` jakýkoli řetězec
  `Version = <tři čísla>`, aby se verze instalátoru nemohla rozcházet s
  `Directory.Build.props`, a pin cizího balíčku je jiný fakt. Poprvé to
  bránu zastavilo právě tady.
- **Odinstalace smaže i zástupce, který instalátor skutečně vytvořil:**
  `FinishInstall` zapisuje `Glass Optimizer.lnk`, vygenerovaný
  `Uninstall-SpankyhoOptimizer.ps1` ale mazal jen `Spankyho Optimizer.lnk`
  ze starších verzí — oba názvy se rozšly v davce, která produkt
  přejmenovala. Po odinstalaci zůstali dva mrtví zástupci, kteří spouštěli
  smazaný adresář. Jména jsou teď jedna konstanta
  (`InstalledShortcutNames` + `LegacyShortcutNames`) a skript se skládá z
  jejích hodnot.
- **Hodnoty autopouštění aplikace už nepřežijí odinstalaci:** aplikace za
  chodu zapisuje do `HKCU\...\Run` hodnoty
  `GlassOptimizerBackgroundUpdate`, `Glass Optimizer AI Agent`,
  `Spankyho Fan Agent` a `Spankyho Fan Watchdog` (důkaz: hodnoty jsou
  živé v registrech nainstalované aplikace a odinstalační skript o nich
  nic nevěděl). Windows by je zkoušel spustit při každém přihlášení, i
  když cílový spouštěč už neexistuje. Skript je teď maže z `Run` i
  `RunOnce` a v obou registry pohledech.
- **Vypnutá cizí autopouštění se vrací zpět:** manažer startování cizí
  položky nevymazává, ale přesune je do vratného úložiště
  `SpankyhoDisabled` (registry i složky Startup). To po odinstalaci zůstalo
  ležet a uživatel měl trvale vypnuté aplikace, které nikdy nevypínal.
  Skript úložiště vybírá: položku, kterou uživatel mezitím vytvořil pod
  stejným názvem, nepřepisuje, položku mířící do odinstalovaného adresáře
  zahodí a prázdné úložiště smaže. Chování je ověřeno spuštěným skriptem na
  vlastním dočasném klíči a dočasných složkách.
- **Strážce cesty odinstalace vychází z instalační cesty:** skript tvrdě
  porovnával `'Spankyho Optimizer'`; jakmile by se výchozí cíl změnil,
  odinstalace by spadla na „Bezpečnostní kontrola cesty odinstalace
  selhala.“ a/nebo by mazala jiný adresář. Nyní se název odvozuje od
  `Path.GetFileName(DefaultDirectory)`.
- **Regresní sada instalátoru 65 → 68:** nové testy drží kontrakt
  požadované složky (včetně toho, že starší ani novší major se nesmí
  přijmout), vazbu mezi pinem stažení a detekcí, úplnost odinstalačního
  skriptu nad všemi vytvořenými názvy a chování návratu úložných položek.
  Vygenerovaný skript navíc prochází parserem PowerShellu 5.1 i 7.

## 17.237.0

- **Archiv z GitHubu neztratí kořen ani důvod:**
  `ChrisTitusIntegrationService.StageImmutableRepoAsync` bral adresář, ze
  kterého se staví verzovaný snapshot, přes
  `Directory.EnumerateDirectories(extracted).Single()`. Balíček bez kořenového
  adresáře nebo se dvěma skončil jako rámcová `InvalidOperationException`
  („Sequence contains no elements", resp. „…more than one element"), která
  nepojmenovala nic — ani archiv, ani důvod. Ostatní porušení tvaru archivu
  v téže metodě odpovídají typovaným `InvalidDataException` s `owner/repo@sha`
  na pěti místech. Nyní se kořen volí z jednoho výčtu: jeden se vezme jako
  dřív, z více vyhovuje jen ten, který skutečně obsahuje požadovaný soubor, a
  nejednoznačnost je typovaná chyba s počtem kořenů.
- **Dvě registry vlastnosti téhož ovladače nejsou pád:**
  `NativeNicTuningService.DisableRealtekGreenEthernetNoRestart` hledal klíč
  `EnableGreenEthernet` přes `SingleOrDefault()` dvakrát — před zásahem i pro
  zpětné přečtení. Ovladač, který klíč vydá dvakrát (varianta od výrobce
  počítače nebo pozůstatek po reinstallu balíčku), způsobil rámcovou
  `InvalidOperationException` místo explicitní odpovědi, kterou vlastní text
  chyby už sliboval („jednoznačnou vlastnost"). Stejné čtení přitom o
  třicet řádků výš řeší `matches.Length != 1` — opsané místo se rošlo.
- **Přetečení rozsahu u zálohy registry neunikne typovanému zamítnutí:**
  `RegistryBackupStore.Denormalize` dekoval DWORD a QWORD přes
  `int.Parse`/`long.Parse` a volající `catch` lovil jen `FormatException`.
  Text, který je sice číslo, ale přesahuje podepsaný rozsah, letí
  `OverflowException` — tedy mimo oba chytané tvary, bez identity záznamu a
  přímo před zápisem do registru. Odblokováno obojí: parsování s kontrolou
  rozsahu a chytání šířené o přetečení.
- **Rozbitý záznam víceřádkové hodnoty už nic nepřepíše:**
  pro `REG_MULTI_SZ` `Denormalize` vracel prázdné pole pokaždé, když uložený
  obsah nebyl pole — tedy i u utrženého nebo ručně opraveného řádku.
  `PlanExistingValueRestore(false, null)` na to odpoví `RestoreOriginal` a
  `key.SetValue` pak zapsal nula položek místo skutečného seznamu a hlásil
  úspěch. To je tichá ztráta dat na cestě, jejíž komentář výslovně zakazuje
  považovat částečný výsledek za zdárnou obnovu. Prázdné pole zůstává
  platným výsledkem pro pole `[]` a pro chybějící hodnotu (význam nulového
  `REG_MULTI_SZ`), ostatní tvary se zamítají typovaně.
- **Oficiální ovladač odpoví i tehdy, když NVIDIA nic nevrátila:**
  `GpuDriverService.CheckOfficialAsync` četl `GetProperty("IDS")[0]` bez
  ohledu na tvar odpovědi. Prázdné pole, `null`, chybějící `IDS` nebo
  číselná verze daly `IndexOutOfRangeException`, `KeyNotFoundException`
  resp. `InvalidOperationException`; GPU Driver Center je vypíše uživateli
  jako cizojazyčné rámcové hlášky do dialogu, místo toho, aby vrátil
  odpověď „automatická kontrola pro tento model není dostupná", kterou už
  tři větve téže metody znají. Prázdná verze se navíc dosadila jako
  skutečné vydání. Ověření tvaru odpovědi nyní vrací `null` bez uložení do
  cache, takže další pokus může uspět.

## 17.236.0

- **Bezpečnostní audit nespadne na registrové hodnotě, která není číslo:**
  `AiSecurityHardeningService.Read` volal `Convert.ToInt32` bez ochrany na
  nativní i managed cestě. `REG_BINARY` nebo `REG_MULTI_SZ` u některé z
  jedenácti sledovaných politik znamenal výjimku mimo `try` — audit skončil
  dřív, než cokoli ztvrdil, a při dalším cyklu dopadl stejně. Nový
  `RustNativeCore.TryCoerceDword` vrací pro takový typ null a čtecí místo
  dosazuje sentinel `NonNumericValue`: hodnota, kterou nelze přečíst jako
  DWORD, je vždy nevyhovující (tedy se ztvrdí) a nikdy se nerovná
  sledovanému `AppliedValue` (ruční override proto zůstává zachován).
- **Sken oprav přežije zaplacené tweaky:** deset míst v
  `SystemRepairDiagnosticsService` (`ScanLocalAsync` a
  `RepairBadTweaksLocalAsync`) převádělo devět jmenovaných hodnot —
  `GameDvrFseBehaviorMode`,
  `OverlayTestMode`, `EnableOverlay`, `ThumbnailAutorun`,
  `ThumbnailWowAutorun`, `DisablePagingExecutive`, `SystemResponsiveness`,
  `ShippedWithReserves` a `NoAutoUpdate` přes `Convert.ToInt32` nad syrovým
  objektem z registru mimo `try`. Jedna binární hodnota zahodila už nalezené
  nálezy a zbývající kontroly, v repair cestě zanechala poloviční stav.
  Fallback je hodnota, kterou Windows používá při chybějící položce, takže
  nad platnými DWORDy se výsledek vůbec nemění.
- **Katalog služeb se nenechá zhatit jedním rozbitým klíčem:**
  `ServiceCatalogService.ScanManaged` četl `Type` a `Start` přes
  `Convert.ToInt32` v cyklu nad `HKLM\SYSTEM\CurrentControlSet\Services\*`
  bez ochrany — instalační klíč s `Type` jako `REG_BINARY` znehodnotil
  celou fallbackovou katalogovou službu, ne jen svou položku. Nečitelný
  `Type` je nyní „neklasifikovatelná služba“ (padá jen daná položka) a
  nečitelný `Start` dostává výchozí hodnotu Windows 3 (manuální).
- **Číselný žurnál nedostane nedefinovaný hive ani typ hodnoty:**
  `Enum.TryParse` dokumentovaně přijímá libovolný číselný řetězec, takže
  poškozený `windows-modernizer-backup.json` mohl projít s `RegistryHive`
  123 a spadnout až v rámci na `IndexOutOfRangeException` bez identity
  záznamu, nebo zapsat hodnotu s typem `Unknown`/`None`. `RestoreReg`
  i `RegistryBackupMatches` nyní kontrolují `Enum.IsDefined` a `RestoreReg`
  odmítá typovaným `InvalidDataException` i `Unknown`/`None` a nečitelný
  číselný payload — místo tichého zápisu nuly za původní hodnotu.
- **Jazyk UI zůstane platný i po poškozeném stavovém souboru:**
  `LanguageService.Load` bral výsledek `Enum.TryParse` bez `Enum.IsDefined`,
  takže `Language: "5"` v `ui-state.json` zůstal navěky jako aktuální
  jazyk, který není ani čeština, ani angličtina. Pouze pojmenovaný člen je
  uložená předvolba; cokoliv jiného opět spolehlivě padá na detekci
  systémového jazyka.
- Společný koerční helper `RustNativeCore.TryCoerceDword` (invariantní
  kultura, wrap nepodepsaného DWORDu, kontrola rozsahu u QWORDu) je jediné
  místo, kde se registrový objekt mění na DWORD — žádný z volajících si
  nepřepisuje vlastní `catch` a ani jeden nezměnil výchozí hodnotu.

## 17.235.0

- **Poškozená záloha registry teď odpoví jako celá:**
  `RegistryBackupStore.DecodeOriginalSnapshot` dekodoval base64 payload i
  číselnou hodnotu přes `Convert.FromBase64String`, `JsonSerializer` a
  `int.Parse` bez ochrany — jeden ručně poškozený řádek v
  `registry-backups.json` unikl jako syrový `FormatException` bez identity
  položky. Nyní oba kroky hlásí `InvalidDataException` s `Key` záznamu,
  stejně jako dříve typ hive.
- **Obnova registry nepadá na neplatném hive:** `RestoreAsync` volal
  `Enum.Parse<RegistryHive>(value.Hive)` přímo — neplatný nebo číselný
  řetězec v trvanlivém záznamu padl jako `ArgumentException` až uvnitř
  obnovy. Nyní `TryParse` + `Enum.IsDefined` s `InvalidDataException`
  pojmenovanou podle id položky; chování nad platnými daty se nemění.
- **Špatný řádek nabídky ovladačů už neshodí stahování:**
  `GpuDriverService.DownloadCoreAsync` budoval `new Uri(release.DownloadUrl)`
  z řetězce staženého ze sítě bez kontroly — malformed URL znamenala
  `UriFormatException` před první HTTP requestem a dokonce i před
  vytvořením cache adresáře. Nyní `Uri.TryCreate` s kontrolou schématu
  http/https a stejnou českou hláškou jako pro prázdné URL.
- **Katalog GTweak nástrojů snese vlastní regex:** `GTweakToolsetService`
  kompiloval `urlPattern`/`filePattern` z dodávaného JSON assetu bez
  ochrany a bez limitu — jeden rozbitný vzor by vyletěl z `DownloadAsync`
  a jeden pathologický by se mohl zavěsit na megabajtovém HTML. Nyní
  `CompileCatalogPattern` se dvousekundovým rozpočtem; neplatný nebo
  vypršený vzor jen přeskočí automatický odkaz (fallback Zdroj zůstává).
- **Ověření:** dispoziční sonda `PROBE191_OK` (16 strukturálních +
  16 behaviorálních přes reflexi na sestaveném Core; katastrofický regex
  `((a+)+$)` skutečně ukončen timeoutem), Debug build 0/0, plná release
  brána níže.

## 17.234.0

- **Rollback DNS už nepadá na dvou stejných jménech adaptérů:**
  `DnsProfileService.RollbackAsync` stavěl read-back slovník
  `ToDictionary(x => x.Name, OrdinalIgnoreCase)` přes všechna rozhraní.
  Windows legálně připouští dva adaptéry se stejným FriendlyName (dvě
  „Ethernet“), a pak uprostřed read-backu — už po zápisech netsh — vyletěl
  `ArgumentException` a DNS zůstala napůl obnovená bez dalšího zpracování.
  Nyní se duplicity srážejí `GroupBy` first-wins; pro unikátní jména se
  chování nemění.
- **Jeden poškozený záznam nesmí zastavit zbytek obnovy registry:**
  `RestoreReg` v `WindowsModernizerService.Part03` četl hive přes
  `Enum.Parse` s přímým indexem a binární hodnoty přes syrové
  `Convert.FromBase64String`. Poškozený nebo zkrácený backup abortil smyčku
  ~40 id při obnově UI baseline i síťových nastavení — zbytek položek
  zůstal neobnovený a jeho chyby skryté. Hive se nyní ověřuje
  `Enum.TryParse` s typovanou `InvalidDataException` i identifikací id,
  Formát base64 se balí do stejné typované chyby, a nové
  `RestoreRegBatch` zkusí všechna id a selhání raportuje najednou.
- **Storage sonda už nemůže vrátit null z ne-nullable metody:**
  `NativeSystemProbeService.ReadStorage` vracel po uvolnění zámku znovu
  přečtené `_storageProbeCache`; souběžná invalidace (PnP/teploty)
  mezitím pole nulovala a `SystemInsightService` pak narazil na NRE na
  `native.Count`. Vrací lokální `committed` uchopené uvnitř zámku.
- **Ověření:** dočasná sonda pod TEMP s fixtures OLD (blob HEAD) proti
  pracovnímu stromu — závod s invalidačním vláknem dal na starém tvaru
  45 674 null návratů, na novém nula; duplicate-mirror slovník i abort
  vs. batch obnova ověřeny behaviorálně, plus 13 statických strážích.
  `PROBE190_OK` 22/22; Debug build 0 varování 0 chyb.

## 17.233.0

- **Přehled už nesmí občas vrátit prázdnou nabídku:** `GetAppHealthAsync`
  četl `_appHealthCache` dvakrát bez zámku, zatímco
  `InvalidateWindowsUpdateCaches()` pole nuluje vně zámku. Mezi kontrolou
  a návratem zasáhla souběžná invalidace a metoda vrátila `null` navzdory
  ne-nullable podpisu — volající pak narazil na NRE. Hodnota se nyní
  zachytává do lokální proměnné a vrátí se přímo čerstvý seznam.
  Stress sonda reprodukovala na starém tvaru 3 045 null návratů, na
  novém nula.
- **Zlyhaný průzkum winget se nedrží navěky:** selhání i úspěch se
  ukládaly do `_wingetHealthCache` bez časového razítka, takže dočasně
  nedostupný `winget` zůstal v přehledu natrvalo. Selhání expiruje po
  30 sekundách, úspěch zůstává cacheovaný.
- **Feature-set už netvrdí stav po ztracené odpovědi workeru:**
  `CatalogService.FeatureOff` invalidoval `WindowsFeatureStateService`
  jen při úspěšném ACK. Ztracená, zamítnutá či timeoutovaná odpověď
  ale neprokazuje, že DISM neběžel — invalidace je nyní v `finally`.
- **Obnova snapshotu invaliduje services i power plan:**
  `SystemStateSnapshotService.RestoreAsync` dosud nevolal žádnou
  invalidaci (volající UI resetuje jen cache stránky restore). Větev
  `service-set-batch` nyní kryje i cestu selhání přes `finally`
  (`StartupManagerService.InvalidateCache(false)`) a přepnutí aktivního
  plánu invalidateje `PowerPlanStateService` bez ohledu na výsledek.
- **Rollback performance profilu už nenechá zastaralý plán:** při
  výjimce po aktivaci nového plánu catch přepnul schéma zpět a smazal
  vytvořený plán, ale `throw` obešel invalidaci suksesové cesty. Celý
  blok je obalený `finally { PowerPlanStateService.InvalidateCache(); }`,
  který je s úspěšnou cestou idempotentní.

## 17.232.0

- **Debloater prestává zastarale tvrdit seznam po zlyhané mutaci:** větve
  `RemoveAsync` s nedospělou nebo zamítnutou odpovědí workeru a obě
  větve `Interrupted` (zrušení při dispatched odebrání i obnovení) nyní
  volají `InstalledAppService.InvalidateCache()`. Dřív se cache zahazovala
  jen na cestě před ACK; ztráta IPC odpovědi přitom není důkaz, že
  privilegovaná mutace neběžela. Sonda věrně reprodukovala staré
  chování (nula invalidací při ztrátě odpovědi i při zrušení) a nové
  (jedna invalidace, shodné verdikty i popisky).
- **Pauza Windows Update z klienta invaliduje i po pozdější chybě:**
  větve s workerem drží vlajku `dispatched` a jakákoli výjimka po
  dispatched (i nesouhlas read-backu) zahodí stavovou cache, podobně jako
  místní větev.
- **Plány spotřeby a komprese paměti invalidují ve `finally`:**
  `RestoreBalancedPowerPlanAsync`, `SetUsbSelectiveSuspendAsync` a
  `SetCurrentPowerOptionAsync` volají `PowerPlanStateService.InvalidateCache()`
  bez ohledu na to, která ochrana blokády, nástrojový zápis nebo read-back
  selže; `SetMemoryCompressionAsync` invaliduje stav paměti ve `finally` a
  při selhání nativního zápisu zahodí i vlastní cache procesů.
- **Přepínače TCP globálně a adaptivní sken drží čerstvá data:**
  nastavení `NetshGlobal` invaliduje `TcpGlobalStateService` ve `finally`;
  devět metod `WindowsModernizerService` (Part02), tři v Part03 a
  `ApplyAdaptiveRecommendedAsync` invalidují adaptivní sken ve `finally`,
  `ClearFileDialogHistory` invaliduje před agregovaným vyhodením.
- **Oprava špatných tweaků a BCD read-back:** `RepairBadTweaksAsync`
  invaliduje po dispatched workeru i při chybě čtení;
  `BcdEditStateService.Invalidate()` se nyní volá uvnitř smyčky ještě
  před verdiktem, takže i odvolaný nebo proražený delete zůstane
  v BCD cache promítnut.
- Bez živých systémových mutací, bez stálých testů, bez zásahu do vzhledu;
  dvanáct sáhnutí do devíti souborů, Debug build 0/0.

## 17.231.0

- **Plánovač úloh nedává zastaralý snímek po podařené mutaci:** vyhodnocení
  `SetEnabledAsync` i davkové `SetEnabledBatchAsync` drží vlajku
  `dispatched`, takže i výjimka nebo zrušení při zpětném čtení COM volá
  `InvalidateCache()`. Dřívější uložení stavu v workeru, jehož read-back
  neproběhlo, nechalo cache tvrdit starou hodnotu až do TTL. Cesty úspěchu
  i odmítnutí neplatné cesty se chovají beze změny.
- **Mazání položek spouštění neslibuje smazané:** tři větve `DeleteAsync`
  (registřík, složka, plánovaná úloha) invalidují cache v `finally`, i když
  selže read-back po úspěšném smazání. Větev úloh invaliduje i inventuru
  plánovače, aby se smazaná úloha neobjevovala v obou seznamech.
- **Jméno feature pro DISM má plot:** `SetFeatureAsync` na hranici workeru
  odmítá jméno delší než 128 znaků nebo s čímkoli mimo písmena, číslice,
  tečku, pomlčku a podtržítko. Payload z workeru je nedůvěryhodný a jméno se
  skládalo přímo do argumentové řádky; jde o stejnou disciplínu ověření
  před privilegovaným COM jako u `SetTaskAsync`.
- **Mutace PowerShell centra invalidují za každé situace:** instalace,
  aktualizace i hromadná aktualizace zdrojů a ověření PSResourceGet volají
  `InvalidateStatusCache()` (a u winget i cache dostupnosti klienta)
  v `finally`. Externí `pwsh` může selhat nebo být zrušen až po zápisu;
  čtecí místa zůstala bez invalidace, protože nic nemění.
- **Instalace Spicetify marketplace nepodvodí stav:** invalidace stavové
  cache se přesunula do `finally` úklidu stagingu, takže zrušený nebo
  chybový běh instalátoru po částečném zápisu nenechá UI tvrdit starý stav.
- **Obnova MTU je symetrická s aplikací:** `RestoreOriginalAsync` invaliduje
  doporučení v `finally`; `ApplyAsync` už invalidoval v `catch`. Zrušení
  read-backu po zapsané hodnotě už nenechá generovat doporučení z původní
  metriky.
- Reprodukční sonda potvrdila, že staré kódování nechává po odvolané mutaci
  čerstvou `false` u jednotlivé i davkové operace plánovače a nový kód
  správně zahodí cache; cesty úspěchu, neshody read-backu i odmítnutí
  neplatné cesty zůstaly identické. Statické stráže drží `finally`
  invalidace a plot jmen. Debug build 0 chyb, CoreTests 116/116.

## 17.230.0

- **Historie bez ztracených souběžných dávek:** přidání, obnova i sanitizující
  čtení drží společný souborový zámek přes celý čtecí/zapisovací krok. Závěrečný
  zápis obnovy již nepřepíše dávku přidanou další spolupracující instancí.
  Zámek se nedrží přes samotné obnovy tweaků, takže jiná instance během
  dlouhé obnovy nečeká 60 sekund a neselže; příznaky obnovení se slučují do
  aktuálního obsahu souboru.
- **Provozní deník bez ztracených řádků:** připsání a zkrácení sdílejí stejný
  meziprocesní zámek. Kontrola limitu používá skutečnou délku po zápisu,
  nikoli procesně lokální odhad ignorující další zapisovače.
- **Zrušení načítání historie:** požadavek se propaguje jako zrušení, není
  spolknut jako nečitelná/prázdná historie; zrušený čekatel nic nezapisuje.
- **Aktuální výjimky doporučení:** dříve úspěšně načtený profil se nedrží navždy.
  Nové výjimky i poškození souboru se projeví při dalším sestavení doporučení;
  opravený profil opět funguje bez restartu.
- **Schopnosti Windows se neztratí trvale:** neověřitelná odpověď WMI
  (např. těsně po startu stroje) se již neverifikuje jako „chybí“. Takový
  snímek se po 30 sekundách zkusí znovu; plně ověřený výsledek zůstává
  cache bez opakování dotazů.
- **Úklid starých stagingů hosta nepoškozuje běžící hosta:** před smazáním
  se zkontroluje uzamčení každé souboru. Pokud host stále drží binárku,
  celá složka zůstane beze změny dokud neskočí; dřívější rekurzivní mazání
  z ní mezitím vytrhalo nepojaté knihovny.
- Pět + tři závady ověřeny před/po na vlastních dočasných datech, dvou
  nezávislých sadách statického stavu a skutečné souborové zámce. Kladné
  kontroly pokrývají běžnou obnovu, cache, uložení preferencí a uvolnění
  zámku po chybě/zrušení; stávající bezpečnostní smoke úklidu zůstává zelený.
  Starší nespolupracující zapisovače ochrana nezahrnuje. Bez nových stálých
  testů, živých systémových mutací či změn vzhledu; Debloater ponechán.

- **Společná dávka 17.230.0 ověřena a nainstalována:** striktní brána
  `RELEASE_OK total=210,02s`, celkem i s přípravami 262,60 s; 24/24 povinných
  readonly CoreTests, 43/43 QualityTests, úplné UI/service/full smoke a po
  bráně 116/116 CoreTests (334 ms). Instalátor SHA256
  `1FA04B861607DB18C1AEC154B8A1A73FA186AE756DAF53BD0C38E6F37181E920`
  (46 945 238 B) ověřen před běžnou UAC, instalace doběhla exit 0.
  Read-back: EXE/Core/RuntimeHost `17.230.0.0`, HKLM `17.230.0`; nainstalované
  hashe EXE `99B73FA9…B2EEBDD`, Core `BA99B218…8F0DCC`,
  host `01D2AD15…C20A48F`. NativeCore `C8B39583…CFEC40E4`
  (1 299 456 B) beze změny proti 17.229, zdroj automaticky posunut na 17.231.0.

- **Společná dávka 17.229.0 ověřena a nainstalována:** osm skupin závad
  v obnově snapshotů, ochraně preferencí, power fallbacku, startup cache a úklidu.
  Striktní brána 207,43 s, celkem 267,71 s; 43/43 QualityTests, úplné
  UI/service/full smoke a následně 116/116 CoreTests (341 ms).
- Instalátor SHA256 `D87E3A3781BFE245B8FA612BE4B545857B42EA14B5BABE408BBB56DF7044144E`
  ověřen před běžným UAC, instalace exit 0. EXE/Core/RuntimeHost `17.229.0.0`,
  HKLM `17.229.0`; čtyři instalované hashe souhlasí se sestavenými soubory.
  NativeCore beze změny, zdroj automaticky posunut na 17.230.0.
- Chybové větve i platná obnova ověřeny izolovaně bez skutečných systémových
  mutací; Win32 export pouze načten a nalezen, nevolán. Bez nových stálých
  testů, změn vzhledu, Git commitu a vzdáleného publikování. Nejde o audit
  všech chyb aplikace; Debloater zůstává až na konec.

## 17.229.0

- **Snapshoty: identita a neplatná data:** obnova odmítá cesty mimo vybranou
  složku a odkazy; ID uvnitř dat musí souhlasit se složkou. Neúplné/null položky
  již nesrážejí seznam historie, neplatný záznam nezakryje platné snapshoty.
- **Zrušení obnovy:** zrušené načítání nebo dávka služeb/úloh už není obyčejnou
  chybou, po které pokračuje další systémový zápis. Token se ověřuje mezi fázemi.
- **Zachování preferencí KEEP:** obnova vybraných systémových částí nepřepisuje
  aktuální uživatelské ochrany starým profilem; prázdný výběr nic nemění.
- **Pravdivý výsledek obnovy:** chybějící tweaky a bezpečností zablokované služby
  či úlohy se hlásí jako neobnovené, nikoli jako úplný úspěch.
- **Plán napájení:** neplatné GUID zastaví vybranou obnovu ještě před mutacemi;
  úspěch se potvrzuje zpětným čtením. Záložní Win32 import opravuje název exportu
  na PowerSetActiveScheme místo neexistujícího PowerSetActiveSchemeManaged.
- **Startup cache:** diskové čtení rozběhnuté před invalidací už nevrací ani
  neukládá starý inventář po změně startupu.
- **Bezpečný úklid cache:** rekurzivní výpis nepřechází přes adresářové odkazy;
  kontrola samotného souboru dříve dovolila smazat obsah mimo kořen úklidu.
- Osm skupin závad potvrzeno před opravou a ověřeno po opravě. Sondy používají
  skutečné metody, náhrady systémových mutací a vlastní dočasné soubory/junction.
  Win32 export ověřen pouze čtením. Bez živých změn power plánu, služeb, úloh,
  startupu a preferencí; stálé testy a vzhled nerozšířeny, Debloater ponechán.

- **Společná dávka 17.228.0 ověřena a nainstalována:** startup bez desktop.ini,
  správné vyhodnocení předání shellu a zachování historie při zrušení obnovy.
  Striktní brána 209,29 s, celkem 273,64 s; 43/43 QualityTests, úplné
  UI/service/full smoke a následně 116/116 CoreTests (290 ms).
- Instalátor SHA256 `2F0286196534DD7C3729329F6BC021D6D33F9A9EAF8BF06FB245ABF9F1976AA7`
  ověřen před běžným UAC, instalace exit 0. EXE/Core/RuntimeHost `17.228.0.0`,
  HKLM `17.228.0`; čtyři instalované hashe souhlasí se sestavenými.
  NativeCore beze změny, zdroj automaticky posunut na 17.229.0.
- Mutující chybové větve ověřeny izolovaně, nikoli změnami skutečného startupu,
  registrů či prohlížeče. Síť mimo tuto dávku, Debloater ponechán nakonec.
  Bez nových stálých testů, změn vzhledu, Git commitu a vzdáleného publikování.

## 17.228.0

- **Startup bez systémových metadat:** desktop.ini už není spouštěná aplikace
  a nelze jej přesunout/odebrat přes starý inventář. Starší persistentní snímek
  obsahující tuto položku se odmítne a inventář se načte znovu.
- **Spouštění přes shell:** úspěšné předání odkazu či dokumentu existující aplikaci
  již nehlásí chybu jen proto, že Windows nevrátil nový proces. Skutečné chyby
  i chybějící proces při přímém spuštění zůstávají neúspěchem.
- **Historie obnovy při zrušení:** ověřené návraty se zapíší i při zrušení dávky;
  dosud nedotčené příznaky zůstanou zachovány. Po ověření jednotlivého návratu
  pozdní zrušení nevynechá zápis historie. Samotné změny jsou nadále zrušitelné.
- Tři chyby reprodukovány před opravou, po opravě ověřeny izolovanými skutečnými
  metodami včetně částečné chyby obnovy a falešného výsledku shellu. Bez živých
  změn Windows, nových stálých testů a změn vzhledu.

- **Tři opravy NIC ve společné 17.227.0 ověřeny a nainstalovány:** souběh A/B,
  jednoznačné ON a čerstvý souhrn. Striktní brána 157,55 s, celkem 204,77 s;
  43/43 QualityTests, UI/service/full smoke a následně 116/116 CoreTests (209 ms).
- Instalátor SHA256 `1624878F1DF373A96B5932C57EEAB33A166D8F92B292FBD1A0551E98106F0516`
  ověřen před normálním UAC, instalace exit 0. EXE/Core/RuntimeHost `17.227.0.0`,
  HKLM `17.227.0`; všechny čtyři instalované hashe souhlasí se sestavenými.
  NativeCore beze změny, zdroj automaticky posunut na 17.228.0.
- Ověření bez živých síťových mutací; stálé testy nerozšířeny, vzhled zachován.
  Zámek nekoordinuje externí procesy a změny Windows; při změně trasy zůstává
  odmítnutí obnovy s varováním. Starší instalační aktualizační scénář nebyl dostupný,
  stávající varování analyzátorů zachována. Bez Git commitu a vzdáleného publikování.

## 17.227.0

- **NIC A/B bez prokládání mutací:** celá baseline, pokus, obnova a zpětné čtení
  drží společný zámek s ostatními kartami a NIC profilem. Samostatný přepínač
  drží zámek také přes ověření; vlastník jej při zápisu nezískává podruhé.
  Čekání je omezené a zrušitelné, chybové větve jej uvolňují až po obnově.
- **Jednoznačné zapnutí:** neurčitá hodnota typu Auto již není náhradou za ON.
  Bez známé zapnuté hodnoty se operace odmítne před zápisem; Yes a režimy Flow
  Control zůstávají podporované.
- **Čerstvý síťový souhrn:** invalidované nebo zrušené čtení již nevrací starý
  výsledek a neplní cache. Neúspěšný čekatel na NIC operaci neinvaliduje vlastníka.
- Všechny tři chyby reprodukovány před opravou; po opravě izolovaně ověřeny
  skutečné metody, fronta a UI obsluhy včetně chybové obnovy a zrušení.
  Bez živých síťových mutací, nových stálých testů a změn vzhledu.

- **Společná dávka 17.226.0 ověřena a nainstalována:** oprava identity NIC a čtyři
  další síťové opravy níže. Striktní brána bez vynechání kontrol: 171,34 s,
  včetně příprav 220,22 s; 43/43 QualityTests, UI/service/full smoke a následně
  všech 116/116 CoreTests (217 ms). Zdroj automaticky posunut na 17.227.0.
- Instalátor SHA256 `FB4902025C048CF94FF6C08971DF5889662DDAF3B46BA6CA022BF3B6518EA6FE`
  ověřen před instalací přes běžné UAC, exit 0. EXE/Core/RuntimeHost `17.226.0.0`,
  HKLM `17.226.0`; čtyři instalované binárky mají stejné hashe jako sestavené.
  NativeCore nezměněn. Žádný Git commit ani vzdálené publikování.
- Ověření neprovádělo živé síťové mutace. Scénář aktualizace ze staršího
  instalátoru nebyl dostupný; stávající varování analyzátorů zůstávají.
  Tehdy otevřená serializace A/B je řešena aktuální změnou výše; při změně trasy
  může být obnova nadále odmítnuta s varováním, nikoli provedena na jiné NIC.

## 17.226.0

- **Dávka čtyř dalších funkčních oprav sítě:** jména NIC a vlastností se nepoužijí
  jako masky; zápis/restart vyžadují přesný jediný objekt. Chrání to názvy s `[` či
  `*` i obnovu přes RegistryKeyword. Kontrakt InputObject/DisplayValue potvrzen
  čtením metadat skutečných cmdletů, bez jejich mutačního spuštění.
- **Pozdní výsledky NIC:** invalidace zvýší generaci obou nativních cache.
  Staré načítání je nesmí znovu naplnit ani se vrátit jako aktuální výsledek;
  totéž platí ve fasádě před trvalým uložením a předáním UI.
- **Zrušení pingu:** měřicí zámky zůstávají držené do doběhnutí již odeslaného
  pingu. Dříve zrušené čekání uvolnilo výhradní měření, zatímco nativní ping
  ještě běžel. Zrušení se nyní předá po doběhnutí právě probíhajícího vzorku.
- **Zrušení na cache hitu:** souhrn NIC, capabilities a přechodové síťové stavy
  respektují již zrušený token i s připravenou cache; nezahájí zbytečné načítání.
- Vše reprodukováno před opravou a ověřeno po ní nad skutečnými metodami
  s náhradami Windows/sítě. Stálé testy nerozšířeny, živá síť nezměněna.
- Předchozí oprava identity adaptéru prošla branou 17.225.0 (168,62 s, celkem
  219,17 s), instalátor `AD967391795992EBC0AC732B43C6ADB5F9631D621D733BB149F15726A688CEBD`.
  Nebyla samostatně nainstalována: uživatel požádal o větší společnou dávku.

## 17.225.0

- **Identita síťového adaptéru:** přepnutí NIC již nevybírá aktivní adaptér
  podruhé mezi čtením hodnot a zápisem. Izolovaná reprodukce před opravou
  četla Ethernet a zapisovala Wi-Fi; nyní celá mutace i vlastní obnova drží
  jednou vybraný adaptér.
- Přepínače a A/B předávají adaptér původní karty. Kontrola probíhá až uvnitř
  fronty mutací; jiný aktivní adaptér zápis zablokuje. Zpětné čtení jiné karty
  není důkazem úspěchu ani obnovy. Chybějící identita zakáže ovládání.
- Ověřeno izolovaně nad skutečnými metodami a obsluhami UI: změna trasy před
  zápisem, zastaralá karta, odmítnutí obnovy na jiné kartě, neúspěšné zpětné
  čtení, zrušení a běžný A/B návrat. Stávající A/B safety smoke prošel.
  Bez zápisů do živé sítě a bez rozšiřování stálých testovacích sad.
- Omezení: při změně aktivní karty mezi kroky A/B se obnova nepřesměruje;
  aplikace oznámí neověřený původní stav. Celý A/B cyklus zatím nemá společný
  zámek proti mutacím z jiných karet.

- Záznam nasazení oprav MTU a NIC ve vydání **17.224.0** (3. 12. 2026).
  Striktní brána: `RELEASE_OK total=169,40s`, celý průchod 209,38 s;
  CoreTests 116/116 (235 ms), QualityTests 43/43 a UI/service/full smoke prošly.
  Scénář upgradu ze staršího instalátoru nebyl spuštěn, protože nebyl dostupný.
- Compact instalátor ověřen SHA256
  `EF2FE2A62A9556D6A2848D6423B746BDF97AD883B0FCB6C0F3AEACD5ADBFC35B`,
  instalace přes běžné UAC skončila 0. EXE/Core/RuntimeHost mají 17.224.0.0,
  HKLM 17.224.0; čtyři nasazené binárky odpovídají hashům ověřeného publish.
  Zdroj se automaticky posunul na 17.225.0; nejde o další sestavené vydání.
- Bez testovacích změn živé sítě a bez rozšíření stálých testovacích sad.
  Dočasná sonda odstraněna. Stávající varování analyzátorů přetrvávají.

## 17.224.0

- **Přepínače síťové karty:** neznámá, prázdná či nepodporovaná hodnota se již
  nepovažuje za zapnutí. Nečitelný stav nedovolí mutaci ani falešné potvrzení
  úspěchu; při chybě se UI nevrací ke staré hodnotě z vytvoření karty.
- **A/B test NIC:** původní hodnota se čte znovu po potvrzení a obnovuje přesně,
  ne jako ON/OFF. Flow Control „Rx Enabled“ se tak při obnově nemění na
  „Rx & Tx Enabled“. Zpětné čtení vyžaduje původní text hodnoty i při obnově
  po částečném selhání. Přepínač a A/B tlačítko jsou blokovány už během dialogu;
  zrušení dialogu je opět odblokuje.
- Izolované ověření skutečných obsluh s náhradami UI a síťových služeb prošlo:
  neznámý stav, nečitelný výsledek, přesná obnova, částečné selhání, chybná
  vrácená hodnota a souběh potvrzovacího dialogu. Prošel i původní A/B safety
  smoke. Bez skutečných zápisů NIC a rozšíření stálých testovacích sad.

- **Opravy MTU Optimizeru:** minimum IPv6 se kontroluje před zápisem IPv4;
  zrušení se kontroluje také před nativním zápisem a po testu konektivity.
  Automatická obnova zasahuje jen protokoly s pokusem o změnu, pokračuje i po
  selhání obnovy druhého protokolu a úspěch vyžaduje zpětné čtení. Selhání obnovy
  se předá společně s původní chybou; UI již bez důkazu netvrdí, že MTU obnovilo.
- Ověřeno kompilací aplikace a Core v Release (0 chyb), CoreTests 116/116 (274 ms),
  QualityTests 43/43 a izolovanou sondou skutečných produkčních metod s náhradou
  síťových závislostí. Neplatné IPv6: 3 simulované zápisy před opravou → 0;
  zrušení během kontroly konektivity: 2 → 0. Ověřena i částečná změna, selhání
  zápisu obnovy, nesouhlas zpětného čtení, úspěch a shodná výchozí hodnota.
  Bez změny živé sítě, nových testovacích souborů či případů ve stálých sadách.
  Následná striktní brána i instalace 17.224.0 prošly; viz záznam výše.

- **Ověřeno a nainstalováno 17.223.0 (3. 12. 2026, 14:08):** striktní brána
  `RELEASE_OK total=161,83s`, celý průchod 201,13 s. CoreTests 116/116 (228 ms),
  QualityTests 43/43, úplné UI/service/full smoke kontroly zachovány a úspěšné.
- Úklid včetně výpisu po odstranění nechtěného průchodu TEMP: **21 621 → 544 ms**.
  Souhrnný závěr včetně testů: **29 864 → 8 592 ms**; glass 7 167 ms, GitHub 419 ms,
  crash 459 ms. Fixtura odstraněna, zbylé soubory 0, varování fáze se neopakovalo.
  Výsledky jsou dva skutečné běhy stejné brány před/po opravě, ne příslib výkonu UI.
- Compact instalátor ověřen proti checkpointu, poté nainstalován přes běžné UAC
  (`--silent-install`, exit 0). SHA256
  `5A589E0D03BFECDB032F01E8AC5ACF89BE14A02948ACE81207F0572513A0ACAC`.
  EXE/Core/RuntimeHost mají 17.223.0.0, HKLM 17.223.0; všechny čtyři nasazené
  binárky mají hash shodný s publish adresářem. Zdroj automaticky posunut na 17.224.0.
- Přetrvávají stávající varování analyzátorů CA2201, CA2016, CsWinRT1032 a MA0009.
  Žádný nový testovací soubor, diagnostické UI ani změna živých systémových nastavení.

## 17.223.0

- Opraven skutečný zdroj zpomalení závěru release brány: rekurzivní `Get-ChildItem`
  nad již smazanou cestou interpretoval poslední část jako filtr a procházel okolní
  TEMP. Po potvrzeném odstranění se teď vrací počet souborů nula bez enumerace;
  zbylá fixtura se čte výhradně přes `-LiteralPath`. Mazání zůstává omezené na
  vlastní fixturu, včetně původního opakování. Žádný smoke test ani timeout se nemění.
- Příčina reprodukována v izolované fixtuře: starý příkaz našel soubor v sousední
  složce, přestože požadovaná cesta neexistovala; doslovná cesta tam nevstoupila.
  Kontrolní čtyři běhy mazání shodných 810 souborů (149 486 140 B) daly PowerShell
  154,21/154,89 ms a .NET 98,57/97,22 ms. Přepis samotného mazání proto nebyl proveden.
- Před opravou prošla striktní brána 17.222.0 (192,22 s, celkem 241,06 s):
  glass 7 278 ms, GitHub 489 ms, crash 472 ms, úklid včetně výpisu 21 621 ms.
  Instalace 17.222.0 potvrzena návratem 0, verzemi EXE/Core/hosta, HKLM i hashi;
  SHA256 instalátoru `99CE7B7C0B07E08DB907BB268937AEE9917DF60F76205A693918014D2FD44C5E`.
  Následná brána po opravě potvrdila úklid 544 ms (výsledek v předání 17.224.0);
  nejde o tvrzení rychlejšího UI.

## 17.222.0

- Závěr release brány samostatně měří glass, GitHub a crash smoke i odstranění
  instalační fixtury. Časy ukládá do stávající historie; původní souhrnná fáze,
  pořadí testů, timeouty a podmínky úspěchu zůstávají beze změny. Jde o interní
  měření brány, nikoli novou diagnostiku UI nebo doložené zrychlení aplikace.

- **Předání 17.221.0 (3. 12. 2026, 13:43):** dávka 187 prošla nezměněnou
  striktní bránou (`RELEASE_OK total=187,54s`, celkem s přípravami 256,31 s).
  Povinné sady 24/24 a 43/43, UI/service bundle i full smoke prošly; následná
  celá sada CoreTests dala 116/116 (228 ms). Zdroj brána posunula na 17.222.0.
- Oficiální Compact instalátor se SHA256
  `3A0BAE02D0C9DCBEFF3A380DEBD34037141C1B36587C9B8DB35F5EB10988142A`
  ověřen proti checkpointu a nainstalován přes UAC (`--silent-install`, exit 0).
  EXE, Core i RuntimeHost mají 17.221.0.0, HKLM hlásí 17.221.0. Zpětně potvrzena
  shoda hashů nainstalovaného Core, NativeCore a RuntimeHostu s publish adresářem.
- NativeCore SHA256 `C8B3958394B4C0C839077C496261323CC0348C7162BC39DF0DDF7A23CFEC40E4`,
  RuntimeHost `73D8F55BD2AC807F8873E82AA2062D0D537116056173FE896E3105B607791280`.
  ABI a podpisy exportů beze změny.
- Omezení: chybové větve služeb a SFC neověřovány živou mutací. Existující
  klasifikátor úloh a skrytý tray smoke prošly nad čerstvým Core (24 cyklů,
  USER handles 3 → 3). Žádný nový testovací soubor ani případ přidán.
- Brána oznámila zpomalení `crashdump-runtime-cleanup` na 35 586 ms proti
  mediánu 9 104 ms; příčina zatím neověřena. Nezaměňovat za měření výkonu UI.

## 17.221.0

- **Dávka 187 — poctivé chybové verdikty a bezpečné zpětné čtení:** RuntimeHost
  při čtení XML uznává jen trojici prokazatelné absence, nikoli širší inventurní
  množinu. Čištění starých watchdog úloh v C# i Rustu a existující mutační sonda
  potvrzují odstranění přes XML. Komentáře nativních exportů již neslibují důkaz
  odstranění pouhým návratem nuly; vadný řádek dávky nese HRESULT `0x80070057`,
  zatímco smluvený návrat celé operace `87` zůstává beze změny.
- Služba bez čitelného původního stavu se nemění. Neúspěšné zpětné čtení již
  nevyvolá slepý kompenzační zápis ani nepravdivé hlášení o obnovení; prokázaná
  absence služby dál zachovává kód `1060` pro dávkové přeskočení.
- Chyby zařízení rozlišují CONFIGRET od Win32 a od nativních záporných sentinelů.
  SFC s nenulovým návratem, včetně `1`, skončí hlášením neúplného výsledku, nikoli
  potvrzením dokončení. Kontrakt IPC se nemění.
- Tlačítko obnovy MTU je skryté do ověření důvěryhodnosti zálohy a sdílí tentýž
  výsledek se stavovou větou; pozdní odpověď předchozí navigace se neuplatní.
  Tray popup uchovává skutečnou příčinu selhání průhlednosti; nesoulad zpětného
  čtení se již nevydává za Win32 chybu z posledního úspěšného volání.
- Průběžné ověření: Release sestavení aplikace, `cargo check --all-targets
  --locked` obou projektů, CoreTests **116/116**, QualityTests **43/43**.
  Tyto sady samy nepokrývají všechny chybové větve. Živé změny služeb, sítě,
  zařízení ani Appx nebyly provedeny; výkonnostní zlepšení netvrdíme.

- **Předání `17.220.0` (3. 12. 2026, 09:44 SEČ):** striktní brána skončila
  `RELEASE_OK total=158,29s`, vestavěná verze `17.220.0`, kompilovaný zdroj
  `17.221.0` (`VERSION_BUMP_OK 17.220.0 -> 17.221.0`). Brána ověřila
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `RELEASE_FULL_SMOKE_OK` a
  `RELEASE_PERF_HISTORY_OK`. Celá sada CoreTests běžela zvlášť po bráně a dala
  **116/116** (230 ms). Release kompilace má čtyři záměrná varování:
  `TaskSchedulerComService.Part02.cs:112/156/209` (CA2201, zápis nese HResult)
  a `DebloatService.cs:206` (CA2016, read-back musí dokončit i po zrušení).
- **Obě nativní knihovny se mění, žádný `NATIVE_CACHE_HIT`:** na rozdíl od
  dávky 185 zde `NATIVE_BUILD_OK 29,91s` dalo `Spanky.NativeCore.dll`
  `A1880788A251A8C7ED5EEE0B973CE36676A90C3DBEA2A0772B40065B8086723C` /
  1 299 456 B (předtím `41289313…C8710EFA6`, tentýž objem) a
  `RUNTIME_HOST_BUILD_OK 41,22s` dalo hosta
  `2EF16424F14E0CFBC145F5FCA65D99561EE930AAA42E96F6545000D0343A1B37` /
  1 955 328 B (předtím `9A971FE3…C571DAA3` / 1 953 792 B). Nová ABI brána
  potřeba není: dávka 186 mění jen interní predikáty a skládání hodnot u
  vydaných exportů, `spanky_native_version()` zůstává `0x000D8200`.
- Instalace stávajícím trvalým souhlasem: oficiální Compact instalátor
  `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`, SHA256
  `D36B425F2EC2B1066357EA66EB2FE634AC8BDAED7F8CD0493E4C903D144D4FCF`
  (46 941 142 B), ověřen proti `LAST_RELEASE_CHECKPOINT.json` před spuštěním;
  `--silent-install` přes běžnou UAC vrátil exit `0`. Zpětné čtení z
  `C:\Program Files\Spankyho Optimizer`: `SpankyhoOptimizer.exe` (274 944 B) i
  `SpankyhoOptimizer.Core.dll` (4 947 456 B) mají `17.220.0.0`, HKLM
  `DisplayVersion = 17.220.0` a nasazená DLL i host sedí přesně na hash publishu
  z brány. Po instalaci běží dva hosté (`HARDWARE_BRIDGE_READY
  version=17.220.0`), hlavní aplikace neběží.
- **Živě doověřeno na instalovaném buildu (3. 12. 2026 09:50 SEČ, bez zásahu do
  systému):** `MtuOptimizerService.RollbackSnapshotIsTrustedAsync` vrací nad
  záznamem `mtu-rollback.json` z dřívější verze `False` a `RestoreOriginalAsync`
  na něj odpoví `InvalidOperationException` hláškou o chybějící značce zdroje.
  Odmítnutí padne dřív, než se adaptér vůbec načte, tedy před jakýmkoli zápisem;
  hash souboru (`33487E2F…316BB2AF4`, 125 B) i živé MTU (`netsh`: Ethernet 1492)
  zůstaly po obou pokusech nedotčené. Stejný read-back prokázal kulatý test
  serializace: nový tvar zapíše `"ValueSource": "ip-interface-row"` a po
  přečtení dá `HasTrustedSource = true`, starší tvar bez klíče dává `false` ⇒
  formát zůstává čitelný oběma směry.
- **Nedokryté:** skutečné přepsání rollback záznamu optimem změřeno nebylo, živý
  zápis MTU je trvale zakázaný. Místo něj platí předchozí dva odstavce a markery
  z brány: `TASK_ASYNC_PERSISTENT_SMOKE_OK readers=8 callerMs=0
  extraComScans=0` (dávka přes `GetRuntimeStates` bez COM fallbacku),
  `MTU_READBACK_SMOKE_OK adapter=Ethernet ipv4=1492 ipv6=1488` (read-back ze
  stejného API jako zápis), `MTU_PROBE_SMOKE_OK current=1492 recommended=1492
  conclusive=True` a `AI_TASK_VERIFIED_HOLD_SMOKE_OK … writes=0`.

## 17.220.0

- **Předání `17.219.0` (3. 12. 2026, 08:08 SEČ):** striktní brána skončila
  `RELEASE_OK total=185,38s`, vestavěná verze `17.219.0`, kompilovaný zdroj
  `17.220.0` (`VERSION_BUMP_OK 17.219.0 -> 17.220.0`). Brána ověřila
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43` a `RELEASE_FULL_SMOKE_OK`;
  cílená bezpečnostní sada běžela zvlášť a dala `92/92` (172 ms), celkem
  `116/116`.
- **Mění se jen RuntimeHost:** `NATIVE_CACHE_HIT` ⇒
  `Spanky.NativeCore.dll` stále `41289313C1FA949F134F5DE2D4EFA959C50DEDB8825493FB9699247C8710EFA6`
  / 1 299 456 B. `SpankyhoOptimizer.RuntimeHost.exe` je nově
  `9A971FE3FC952559C524E40250D0AF491AC2F7512E3E08062137D2CAC571DAA3` /
  1 953 792 B (předtím `4B1F9B4E…D67E35E9` / 1 954 816 B);
  `RUNTIME_HOST_BUILD_OK 48,83s`.
- Instalace stávajícím trvalým souhlasem: oficiální Compact instalátor
  `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`, SHA256
  `3C75A368EBE9FEA9F8887FA8D6AF5C0DFE06FF86F1F80F379FB1248C80B1DE50`
  (46 941 142 B), ověřen proti `LAST_RELEASE_CHECKPOINT.json` před spuštěním;
  `Start-Process -Verb RunAs -Wait` vrátil exit `0`. Zpětné čtení z
  `C:\Program Files\Spankyho Optimizer`: `SpankyhoOptimizer.exe` i
  `SpankyhoOptimizer.Core.dll` `17.219.0.0`, HKLM `DisplayVersion = 17.219.0`,
  nasazený RuntimeHost `17.219.0.0` s hashem přesně jako publish z brány.
- **Dávka 186 — třída chyb „chybně popsaný error code“ (3. 12. 2026):** audit
  `0x8007xxxx` proti syrovým Win32 číslům došel k pěti místům. Množina „úloha
  neexistuje“ žila ve třech kopiích, které se rozšly:
  `native/Spanky.NativeCore/src/tasks.rs` (`is_absence`) znala
  `0x80070002`/`0x80070490`/`0x80041325`, `TaskSchedulerComService` znala
  `0x80070002`/`0x80070003`/`0x8004130F` a třetí kopii v
  `native/Spanky.RuntimeHost/src/native.rs` nesl konstantu `0x8004130F` pod
  názvem `TASK_NOT_FOUND`. `spanky_get_task_runtime_list` přenáší syrové
  HRESULTy plánovače, takže řádek mimo řízenou množinu zahodí celou davku na
  živé COM. Dále: `process_runner.rs` skládal návrat `ShellExecuteW` (≤32 jsou
  `SE_ERR_*`) do `from_raw_os_error`, tedy `0` dalo „(os error 0)“ = text
  úspěchu; `file_meta.rs` psal do jednoho sloupce dvakrát jiný tvar kódu
  (syrové `GetLastError` proti HRESULTu) proti kontraktu `lib.rs:1600`;
  `sync.rs` označoval `WAIT_FAILED` (návrat `0xFFFFFFFF`) za chybový kód;
  komentář v `ai_evidence.rs` mluvil o 32bit Windows, kde jde o vlastnost
  `u32` tick pole.
- **Změřeno, ne odhadnuto:** davka `spanky_get_task_runtime_list` nad 30
  cestami (28 z výrobní tabulky + 2 umělé absence), třikrát za sebou, buffer
  předem zaplněný sentinelom `0xAA`: `rc=0`, 20× `0x00000000`, 10×
  `0x80070002`. `0x80070490` ani `0x80041325` se neobjevily nikdy, proto je
  sjednocení množiny **pojistka pro jiné instalace**, ne odstranění současné
  ztráty. Jediný kód, který davku skutečně zahodí, je `0x8007007B`
  (`ERROR_INVALID_NAME`) u cesty s koncovým lomítkem — to zůstává záměr (pad
  na živý COM), výrobní tabulka ani deník `ai-optional-task-ownership.json`
  takový tvar nemá.
- **Rozdělení množiny, protože jedna predikáta držela i mazání:**
  `IsMissingTaskError` byla současně klasifikátor čtení i předpoklad „už to
  neexistuje“ pro `IsKnownAbsentTaskException`, který chytá
  `DeleteRegisteredTaskIfPresent` a `DeleteIfExists`, a přes
  `TryGetTaskXml`/`TryGetTaskXmlBatch` byla vstupem deštruktivního preflightu
  `PowerPlanGuardService.DisableAsync` — ten bere `null` jako „není
  registrována“ a guard skript maže vždy. Rozšíření na pět kódů by při obecném
  `ERROR_NOT_FOUND` smazalo skript a nechalo úlohu žít = tichá ztráta ochrany.
  Nyní **čtecí** množina pěti kódů (`0x80070490` a `0x80041325` označené
  `read only`, značí jen „řádek nejde do inventáře“) a **mazací /
  autorizační** `IsProvablyAbsentTaskError` přesně po trojici
  `{0x80070002, 0x80070003, 0x8004130F}` = původně vydané chování.
  `RunTaskMissingVsUnreadable190Smoke` drží obě strany dělení (čtení uvnitř,
  mazání vně, `0x80070005` vně obou) a `DeleteRegisteredTaskIfPresent` s
  `0x80070490` musí hodit.
- **MTU: rozhodování jen přes `NlMtu`, rollback nese zdroj.** Naživo tři čísla
  pro týž adaptér: `NlMtu` IPv4 **1492**, `NlMtu` IPv6 **1488**, sloupec
  snapshotu z `GetAdaptersAddresses` **1488** a `Get-NetAdapter.MtuSize`
  **1500**. Zápis i read-back jdou přes IP interface row, ale baseline se
  počítal ze snapshotu — `C:\ProgramData\SpankyhoOptimizer\mtu-rollback.json`
  z 23. 9. drží `1488/1488`, takže obnova by IPv4 snížila o 4 B.
  `MtuRollbackSnapshot` má přídavný člen `ValueSource = "ip-interface-row"`
  (formát je vratný oběma směry, starý build neznámé jméno přeskočí),
  `RestoreOriginalAsync` bez značky **odmítne** a `RollbackSnapshotIsTrustedAsync`
  z toho věty „Původní stav: uložen ze starší verze, obnovení je blokováno“.
  Zápis i obnova přeskočí rodinu, jejíž baseline už cíl nosí
  (`MTU_APPLY_SKIPPED`, `MTU_RESTORE_SKIPPED`). Způsobilost adaptérů má jednu
  predikátu `IsEligibleMtuAdapter` pro UI i priviligovaného workera a worker
  navíc ověří popis z druhé snapshoty; na tomto stroji sluč mění nula
  rozhodnutí (`name=Ethernet type=6 up=1 speed=2500000000 mtu=1488`,
  `oldUI=True newShared=True oldWorker=True`).
- **Vědomá změna chování navenuk (podmínka revize, bez nové ABI brány):**
  `native/Spanky.RuntimeHost/src/startup_registration.rs:192-208` teď po
  verdiktu „není registrováno“ pokračuje v registraci, ale
  `TASK_CREATE_OR_UPDATE` aplikuje výhradně na vlastní název
  `SpankyhoOptimizer-FanAgent`; `delete_task` folduje na úspěch jen tři vlastní
  legacy watchdog názvy a `ai_system.rs:1703` zůstává tvrdé zamítnutí. Cizí
  úloha se tím nikdy nepřepíše, vlastní se resetuje z uživatelského vypnutí.
- **Ověření:** `dotnet build -c Release --no-incremental` bez chyb (10
  předexistujících varování), CoreTests **116/116**, QualityTests **43/43**,
  `cargo check --all-targets` čistě v obou crates (spanky-native-core 13.94.0,
  spanky-runtime-host 17.155.0). Dělení predikát i vratnost rollback formátu
  dokázala reflektivní sonda mimo repozitář nad sestaveným
  `SpankyhoOptimizer.Core.dll` (sedm kódů × tři pohledy,
  `RunTaskMissingVsUnreadable190Smoke = True`). Žádný nový testovací soubor,
  žádná změna podpisu exportu. Naživu nezměřeno: `DisableAsync` s
  `0x80070490` od skutečného plánovače, worker IPC cesta a věta v UI — kryje
  to brána a čtení po instalaci. Na rozdíl od davky 185 se **mění
  `Spanky.NativeCore.dll`** (`tasks.rs`, `file_meta.rs`); brána ji rebuilduje
  přes `build-native.ps1 -StrictHash`.

## 17.219.0

- **Dávka 185 — mutex, jehož vlastník upřel modifikační práva (3. 12. 2026):**
  `acquire_named_mutex` a `acquire_named_mutex_cancellable` v
  `native/Spanky.RuntimeHost/src/sync.rs` volaly jen `CreateMutexW`, který žádá
  `MUTEX_ALL_ACCESS`. Na už existujícím objektu s DACL bez modifikačních práv
  proto obě větve vrátily `0x80070005`, ačkoli čekání stačí `SYNCHRONIZE`.
  Volající (`hardware_bridge.rs:132`, `fan_profile.rs:166`, `fan_agent.rs:1451`,
  `watchdog_runtime.rs:60`) skončili na „Přístup byl odepřen. (os error 5)“
  místo aby na zámku počkali. Dávka 183 přidala fallback pouze do
  `create_world_mutex`. Nyní obě cesty sdílejí `create_or_open_mutex`: po
  `ERROR_ACCESS_DENIED` se otevře existující mutex jen s právem k čekání,
  chybějící objekt zůstává chyba.
- **Důkaz sondou nad skutečnými funkcemi (tři fáze):** před opravou
  `D185 hostile plain=err raw=Some(5) kind=PermissionDenied cancellable=err
  raw=Some(5) world=guard`, po opravě `D185 hostile plain=guard
  cancellable=guard world=guard`. Kontrola bez DACL zůstala `guard`/`guard`
  a kontrola se stále chová: oprava nezměnila chování ke drženému mutexu
  (`elapsed_ms=317 verdict=none`, před opravou `308 verdict=none`). Hostinný DACL: SDDL
  `D:(D;;0x000F0001;;;WD)(A;;0x00100000;;;WD)` nasazené
  `SetKernelObjectSecurity`. Sonda zároveň vyvrátila mýtus `bInitialOwner`:
  na existujícím objektu vlastnictví nedá, vlastník se musí projevit
  `WaitForSingleObject` (první pokus dal falešné `elapsed_ms=0 verdict=guard`).
- **Rozsah změny:** `create_or_open_mutex` je soukromá funkce, podpis žádného
  vydaného exportu se nemění ⇒ žádné nové ABI. Mění se jen zdroj RuntimeHost,
  tedy se rebuilduje `SpankyhoOptimizer.RuntimeHost.exe`;
  `Spanky.NativeCore.dll` zůstává. `cargo clippy --lib` hlásí nula varování v
  `sync.rs`, `rustfmt --check` ukazuje pouze dvě dříve existující místa, která
  jsem se nedotýkal.

- **Předání `17.218.0` (3. 12. 2026, 07:40 SEČ):** striktní brána skončila
  `RELEASE_OK total=170,89s`, vestavěná verze `17.218.0`, kompilovaný zdroj
  `17.219.0` (`VERSION_BUMP_OK 17.218.0 -> 17.219.0`). Brána ověřila
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43` a `RELEASE_FULL_SMOKE_OK`;
  cílená bezpečnostní sada běžela zvlášť a dala `92/92` (143 ms), celkem
  `116/116`. Druhý čistý run bez `RELEASE_PERFORMANCE_REGRESSION`.
- **Mění se jen RuntimeHost:** `NATIVE_CACHE_HIT` ⇒
  `Spanky.NativeCore.dll` stále `41289313C1FA949F134F5DE2D4EFA959C50DEDB8825493FB9699247C8710EFA6`
  / 1 299 456 B. `SpankyhoOptimizer.RuntimeHost.exe` je
  `4B1F9B4E3961481860257CD03C7546B750D52DD00EBA16D5260FD7F8D67E35E9` /
  1 954 816 B (předtím `CF418D56…9D759FB5` / 1 954 304 B). Host se rebuildoval
  `RUNTIME_HOST_BUILD_OK 45,11s` s `cached=False`, protože dávka 184 mění jeho
  zdroj – nutný důsledek, ne regrese nástrojů.
- Instalace stávajícím trvalým souhlasem: oficiální Compact instalátor
  `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`, SHA256
  `B2862EA1C1CFAB9CA86A5C0025F2185E161DABBCF194BCE738557C2A45553CD6`
  (46 945 238 B), ověřen proti `LAST_RELEASE_CHECKPOINT.json` před spuštěním;
  `Start-Process -Verb RunAs -Wait` vrátil exit `0`. Zpětné čtení:
  `SpankyhoOptimizer.exe` `17.218.0.0`, HKLM `DisplayVersion = 17.218.0`,
  nasazený RuntimeHost `17.218.0.0` se hashí přesně jako publish z brány.

## 17.218.0

- **Dávka 184 — mrtvé čekání na zámek majetkového deníku (3. 12. 2026):**
  `native/Spanky.RuntimeHost/src/sync.rs` se rozhodoval o opakování podle
  `matches!(error.code().0, 32 | 33)`, kdežto `windows` vrací `0x80070020`
  (sdílení) a `0x80070021` (zámek). Větev s 60sekundovým deadline a 50ms
  krokem proto nikdy neběžela: `acquire_path_file_lock` vrátil chybu hned
  a `adaptive_power/ownership.rs:25` (`apply_mode`, `restore_core`) z ní
  udělaly tvrdé selhání zápisu `ai-power-ownership.json`, ačkoli soupeř
  držel zámku jen na chvíli. Sonda volající skutečnou produkční funkci (držitel
  `CreateFileW` s `FILE_SHARE_NONE` nad `<cesta>.lock`, zrušení po 400 ms)
  dala před opravou `elapsed_ms=0 verdict=err raw=Some(32) kind=Other`,
  po opravě `elapsed_ms=401 verdict=cancelled`; kontrolní krok téže sondy
  nad uvolněnou zámkou dal `elapsed_ms=0 verdict=guard`, čekání tedy
  neblokuje zbytečně.
- **Druhý defekt ve třech místech témže souboru:** větve pro selhání
  `WaitForSingleObject` stavěly `io::Error` z návratové hodnoty, což je vždy
  `WAIT_FAILED` (`0xFFFFFFFF`). Sonda s již zavřeným tokenem: starý tvar dal
  `OS Error -268435457 … (os error -1)` (MessageBufferResource na českém OS
  neexistuje), nový `Neplatný popisovač. (os error 6)` – důvod se teď čte až
  `GetLastError()` a to **před** `CloseHandle`, protože i uzavření handle
  umí poslední chybu přepsat. `process.rs:88` navíc posílal HRESULT do
  `from_raw_os_error` pro jinou než `ERROR_INSUFFICIENT_BUFFER` chybu, čímž
  se čtení SID hlásilo se záporným číslem místo kódu.
- Žádný vydaný export se nemění (RuntimeHost je vnitřní binárka), tedy žádné
  ABI ani bumper crate; `cargo fast-check` čistý, 5/5 Rust testů, Clippy bez
  nálezu v obou souborech, rustfmt upozorňuje jen na řádky z dávky 181
  (nedotčeno).

- **Předání `17.217.0` (3. 12. 2026, 07:23 SEČ):** striktní brána skončila
  `RELEASE_OK total=178,50s`, vestavěná verze `17.217.0`, kompilovaný zdroj
  `17.218.0` (`VERSION_BUMP_OK 17.217.0 -> 17.218.0`,
  `BUILD_CHECKPOINT_OK kind=release`). Brána ověřila
  `RELEASE_READONLY_CORE_GATE verified=24/24` a
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`; cílená bezpečnostní sada
  běžela zvlášť a dala `92/92`, tedy celkem `116/116`. Žádné
  `RELEASE_PERFORMANCE_REGRESSION` – po přešetření šumu u `17.216.0` první
  čistý run.
- **Mění se jen RuntimeHost, NativeCore zůstává:** `NATIVE_CACHE_HIT`,
  `Spanky.NativeCore.dll` stále `41289313C1FA949F134F5DE2D4EFA959C50DEDB8825493FB9699247C8710EFA6`
  / 1 299 456 B (nainstalovaná i commitnutá).
  `SpankyhoOptimizer.RuntimeHost.exe` je `17.217.0.0` /
  `CF418D5662583F5D4E080A43D34204B7DCF65F657CF97615BE69AFA09D759FB5` /
  1 954 304 B (předtím `0C1B8EC9…17144A4CB`, tatáž délka). Publish hosta
  počkal `RELEASE_HOST_PUBLISH_MS 47302` s `RUNTIME_HOST_PUBLISH_OK
  cached=False`, protože tato dávka mění zdroj hosta – cache minula záměrně,
  nejde o regressi.
- Instalace proběhla stávajícím trvalým souhlasem přes SHA ověřený oficiální
  Compact instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA256 `0B96EF7F7DEAB647DF70A8184B472CB94DC5AB946E37884FE486CA2FE2DD25F6`
  (46 937 046 B), ověřeno proti `LAST_RELEASE_CHECKPOINT.json` před spuštěním;
  `Start-Process -Verb RunAs -Wait` vrátil exit `0`. Zpětné čtení:
  `SpankyhoOptimizer.exe` FileVersion `17.217.0.0`, HKLM
  `DisplayVersion = 17.217.0`, nasazený RuntimeHost se hashí přesně shoduje s
  `artifacts\.cache\runtime-host-publish` i `app-publish` z brány.

## 17.217.0

- **Dávka 183 — mrtvý fallback blokády sběrnice ISA/PCI (3. 12. 2026):**
  `native/Spanky.RuntimeHost/src/sync.rs` otevíral existující mutex jen tehdy,
  když se `CreateMutexW` stal chybovým kódem `5`. Knihovna `windows` ale
  oznamuje odmítnutí jako `0x80070005`, tedy větev nikdy neběžela a ochrana
  sběrnice se prostě nevytvořila: `sensors.rs:200` přešla přes
  `.ok()??` na čtení **bez** zámky `Global\Access_PCI` a
  `motherboard_sensors.rs:126` chybu rovnou šířila ven. Sonda na témž kódu
  (cizí vlastník s DACL `D:(D;;0x000F0001;;;WD)(A;;0x00100000;;;WD)`, tedy
  zakázané modifikační právo, povolené čekání) dala před opravou
  `acquire=err raw=Some(5) kind=PermissionDenied`, po opravě `acquire=guard`.
  Druhý defekt ve stejné větvi: fallback žádal `MUTEX_ALL_ACCESS`, což tentýž
  vlastník taky upře (sonda `OpenMutexW(ALL_ACCESS) → 5`), kdežto
  `SYNCHRONIZE` prošel a `WaitForSingleObject` vrátil `WAIT_OBJECT_0`. Proto
  fallback žádá jen `SYNCHRONIZE` – guard potřebuje čekání, ne vlastnictví;
  `Drop` guardu volá `ReleaseMutex` a jeho výsledek zahodí už na cestě přes `CreateMutexW`,
  takže se nic nového nedědí. Táž třída se dohledala mechanickým skenem
  (`code().0 == <malé číslo>`): `process.rs:46` porovnával `OpenProcess` s `87`
  (sonda dala syrové `87` = `0x80070057` pro PID 0 i neexistující PID), tedy
  „proces zmizel“ se jevil jako I/O chyba. `appx_inventory.rs:353`
  (`0x80004003`), `tasks.rs` (konstanty `0x8007xxxx`) a `file_meta.rs`
  (`GetLastError()`) zůstanou, jak jsou – tam jde o skutečné COM nebo syrová
  čísla. Žádný vydaný export se nemění, tedy žádné ABI; mění se jen RuntimeHost.

- **Předání `17.216.0` (3. 12. 2026, 07:08 SEČ):** striktní brána skončila
  `RELEASE_OK total=178,25s`, celkový end-to-end `248,06s` (včetně preflightu a
  instalátorového UI), vestavěná verze `17.216.0`, kompilovaný zdroj `17.217.0`
  (`VERSION_BUMP_OK`, `BUILD_CHECKPOINT_OK kind=release`). Brána ověřila
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43` a `RELEASE_FULL_SMOKE_OK`.
  Protože dávka 182 mění zdroje `Spanky.NativeCore`, přepočítala se knihovna:
  nainstalovaná i commitnutá `Spanky.NativeCore.dll` je nyní
  `41289313C1FA949F134F5DE2D4EFA959C50DEDB8825493FB9699247C8710EFA6` /
  1 299 456 B (předtím `687C4116E8F4C1C6…` / tatáž délka).
  `SpankyhoOptimizer.RuntimeHost.exe` je `17.216.0.0` /
  `0C1B8EC9600470CDD95140080FA5AB31FF6CB2B742B6C8B5CCA4DFE17144A4CB` /
  1 954 304 B.
- **Varování brány je šum měření, ne regrese:** brána tiskla
  `RELEASE_PERFORMANCE_REGRESSION smoke-service-bundle current=12,640ms
  median=6,143ms limit=10,143ms`. Historie
  `artifacts\.cache\release-time-history.json` má za 11 předchozích runů hodnoty
  5 680 – 8 391 ms; `smoke-ui-bundle` zůstal obvyklý (25 647 ms) a celkový čas
  178 246 ms je v pásmu. Tentýž spouštěcí výstup (`--release-service-smoke` z
  `artifacts\.cache\app-publish`) byl změřen znovu: 6 767 ms a 5 170 ms, tedy
  uvnitř pásma. Změna dávky 182 je jen aritmetické rozbalení chybového kódu bez
  nového I/O, takže 6,5 s přidat nemůže. Závěr: vyřízeno jako vyšetřený šum,
  žádná oprava.
- Instalace proběhla stávajícím trvalým souhlasem přes SHA ověřený oficiální
  Compact instalátor `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  SHA256 `08E4E3BB08E07810EA3AB123C344AE95C343E33E7CD55DE13F1E67AFC9413F1A`
  (46 937 046 B), ověřeno proti `LAST_RELEASE_CHECKPOINT.json` před spuštěním.
  Zpětné čtení: `SpankyhoOptimizer.exe` FileVersion `17.216.0.0`, HKLM
  `DisplayVersion = 17.216.0`, hash nasazené nativní knihovny shodný s buildem
  brány i se zdrojovým stromem.

## 17.216.0

- **Dávka 182 — jedina normalizace HRESULT v NativeCore (3. 12. 2026):** crate
  měl tři kopie téhož rozbalení `0x8007xxxx` na Win32 číslo –
  `event_log::win32_code` (už `pub(crate)`, používají ji `ntfs_compression`,
  `powershell_modules` a `lib`), soukromou kopii v `archive_tree` a
  `service_error_code` v `lib.rs`. `archive_tree` i `service_error_code` nyní
  delegují na `event_log::win32_code`; srovnání zůstává stejná, protože
  poměry `(code as u32) & 0xFFFF_0000 == 0x8007_0000` i návrat
  `code & 0xFFFF` jsou identické a u skutečných COM statusů obě verze vrací
  původní bits (`as u32 as i32` je ztrátově nevratná jen mimo tento obor).
  Ověřeno existující sadou 175/175 Rust testů, `cargo fast-check` bez chyb.
  Žádný export se nemění, tedy žádné ABI ani bumper crate verze; mění se jen
  hash nativní knihovny. Stejná trojitá lokalita se kontrolovala i na hranici
  ABI: `firewall::set_all` záměrně vrací `0x8007_001F` a `file_meta::read`
  počítá kód z `GetLastError()` (syrové číslo, správně), řídící strana
  `SpankyhoOptimizer` nesrovnává nativní kód s Win32 číslem – mechanickým
  skenem porovnání `errorCode == <konstanta>` v `src/SpankyhoOptimizer`
  nenalezeno žádné.

- **Předání `17.215.0` (3. 12. 2026, 07:03 SEČ):** striktní brána skončila
  `RELEASE_OK total=169,54s`, vestavěná verze `17.215.0`, kompilovaný zdroj
  `17.216.0`. V bráně proběhlo `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43` a `RELEASE_FULL_SMOKE_OK`.
  `NATIVE_CACHE_HIT` potvrdil, že se `Spanky.NativeCore` neměnil – nainstalovaná
  knihovna zůstává `687C4116E8F4C1C6A3AAD5E1C32773B1CE3DB6EA98DD884A29EDA63F2F8DC2D6`
  / 1 299 456 B. RuntimeHost se rebuildoval (`RUNTIME_HOST_BUILD_OK 43,69s
  version=17.215.0 sha256=DE7DEF11E07D6F920E04CD3ACE8F6CF240D8CDC4A33312F27BEB6FA762AD4880`).
  Compact instalátor má SHA256
  `825F2F869A83452BF5992EBA6E9A16D2ECEC6DDAE3E4C4666881D9F5D42DB9CC`
  (46 932 950 B, `COMPACT_INSTALLER_RELEASE_OK compact=44,76MB`). Tichá
  instalace
  přes běžnou UAC vrátila exit 0 a read-back ukázal EXE, Core i RuntimeHost na
  `17.215.0.0` a `HKLM DisplayVersion 17.215.0`; hash nainstalovaného
  RuntimeHostu `DE7DEF11E07D6F92…` se rovná binárce změřené v bráně, tedy
  oprava dávky 181 je v nasazené aplikaci prokázaná. Cílená sada `CoreTests`
  zůstala `116/116` (240 ms).

## 17.215.0

- **Dávka 181 — chyby z `windows` se do `io::Error` převáděly v podobě HRESULT
  (3. 12. 2026):** 27 míst v osmi modulech `Spanky.RuntimeHost`
  (`atomic_file`, `hardware_bridge`, `lianli_hid`, `native`, `pawnio`,
  `process`, `sync`, `time`) stavělo `io::Error::from_raw_os_error(error.code().0)`,
  jenže `error.code().0` je `HRESULT::from_win32`, nikoli Win32 číslo. Sonda
  přes veřejné `atomic_file::write_bytes_atomic` proti destinaci držené bez
  `FILE_SHARE_DELETE` to změřila: před opravou `kind=Uncategorized`,
  `raw_os_error=Some(-2147024891)` a text „Přístup byl odepřen. (os error
  -2147024891)“ — přesně ten nečitelný zápis, který dávka 179 viděla v
  produkčním deníku. Po opravě `kind=PermissionDenied`, `raw_os_error=Some(5)`
  a „(os error 5)“. Nový `win32_error.rs` rozbaluje jen facility `0x8007`,
  skutečné COM statusy ponechává. Změna má i funkční důsledek: první větev
  `is_retryable_move_error` (`kind() == PermissionDenied`) byla až doposud
  mrtvá, fungovala jen záloha přes čísla. Naměřeno, že `std` z čísel dá
  `2 → NotFound`, `5 → PermissionDenied`, ale `32/33 → Uncategorized` –
  číselné větve proto zůstávají a lokální rozbalení v `hardware_bridge`
  zůstává jako pojistka pro chyby z jiných zdrojů; duplicity `FACILITY_WIN32`
  se tím zbavilo a konstanty přešly na `i32`. V `pawnio`, `process`, `sync`,
  `time`, `native` a `lianli_hid` žádná klasifikace podle `kind()` zatím není,
  takže tam oprava znamená především správný kód v hlášení. Exporty se
  nemění, `Spanky.NativeCore.dll` zůstává `687C4116…2F8DC2D6` / 1 299 456 B.
  23 míst předává funkci přímo, aby z toho nevzniklo nové varování Clippyho.

- **Předání `17.214.0` (3. 12. 2026, 06:37 SEČ):** striktní brána skončila
  `RELEASE_OK total=167,26s`, vestavěná verze `17.214.0`, kompilovaný zdroj
  `17.215.0`. V bráně proběhlo `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43` a `RELEASE_FULL_SMOKE_OK`.
  Nativní knihovna se přepočítala: `NATIVE_BUILD_OK 30,00s size=1269KB` s
  `sha256=687C4116E8F4C1C6A3AAD5E1C32773B1CE3DB6EA98DD884A29EDA63F2F8DC2D6`
  (1 299 456 B), což je i hash commitnuté
  `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll`. RuntimeHost se
  rebuildoval jen kvůli zvýšení verze (`RUNTIME_HOST_CACHE_MISS`),
  `RUNTIME_HOST_BUILD_OK 40,44s version=17.214.0` s
  `sha256=91F1589D7EA6AD5B77D242B9FF2D891804135781B509C2E8240D6A2A2947D6E7`.
  Compact instalátor vznikl s `COMPACT_INSTALLER_RELEASE_OK compact=44,76MB`,
  SHA256
  `2EB2D4F55BF053C574162E96EC10797F62705DEF33CB64BE349685BC3DE154EF` a
  46 937 046 B. Tichá instalace přes běžnou UAC vrátila exit 0 a read-back
  ukázal `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.Core.dll` i
  `SpankyhoOptimizer.RuntimeHost.exe` na `17.214.0.0` a `HKLM`
  `DisplayVersion 17.214.0`. Nainstalovaný RuntimeHost i nativní knihovna mají
  stejné hashe jako binárky změřené v bráně, tedy oprava dávky 180 je reálně
  v nasazené aplikaci. Cílená sada `CoreTests` zůstala `116/116`. Tiskový
  manager zůstává zastavený, takže přínos opravené nativní větve se nadále
  nedá časově změřit bez živé změny služby.

## 17.214.0

- **Dávka 180 — nativní dotaz na tiskové fronty byl nedosažitelný kód (3. 12. 2026):**
  `spanky_try_read_local_printer_usage` v `native/Spanky.NativeCore/src/lib.rs`
  si po velikostním dotazu `EnumPrintersW` ověřoval, že šlo o
  `ERROR_INSUFFICIENT_BUFFER`, porovnáním `error.code().0 != 122`. Binding ale
  Win32 chybu vrací v podobě `HRESULT::from_win32`, tedy `0x8007007A`, takže
  podmínka platila za jakékoli situace a nativní větev vrátila `0`; AI sonda
  `AiOptionalPrinterUsageProbe` tak pokaždé dopadla na řízený P/Invoke fallback
  a obě enumeration proběhla dvakrát. Sonda ukázala skutečné tvary:
  `Error::from_thread()` po `SetLastError(122)` dalo `0x8007007A` (stará
  podmínka `vzdát se=true`, nová `pokračovat=true`) a živý
  `EnumPrintersW` na tomto stroji vrátil `0x800706BA` (dekódováno 1722,
  tiskový manager neběží). Oprava používá existující
  `event_log::win32_code`, která sjednocuje syrový i `0x8007xxxx` tvar –
  třetí kopie téhož poznatku v crateu zůstává, čtvrtá nepřibyla. Do zbytku
  crateu i RuntimeHostu byl stejný omyl hledán mechanicky: `appx_inventory.rs`
  porovnává `0` a opravdové COM `0x80000403`, `tasks.rs` má konstanty
  `WIN32_FILE_NOT_FOUND`/`SCHED_E_NOT_FOUND` už v `HRESULT` podobě a
  `tray.rs` volí `io::Error::last_os_error()` po `SetLastError(0)`, což syrové
  číslo správně je. Podpis exportu se nemění, proto ani ABI bumper ne; mění se
  hash nativní knihovny. Časový přínos nelze na tomto stroji změřit, protože
  tiskový manager je zastavený a jeho spuštění je živá změna služby, zde
  zakázaná – důkaz zůstává u tvaru chyby a u toho, že nativní větev vůbec
  dochází ke slovu.

- **Předání `17.213.0` (3. 12. 2026, 05:59 SEČ):** striktní brána skončila
  `RELEASE_OK total=177,03s`, vestavěná verze `17.213.0`, kompilovaný zdroj
  `17.214.0`. V bráně proběhlo `RELEASE_READONLY_CORE_GATE verified=24/24`,
  QualityTests `43/43` a `RELEASE_FULL_SMOKE_OK`; Compact instalátor vznikl s
  `COMPACT_INSTALLER_RELEASE_OK compact=44,76MB`, SHA256
  `28CB91CB004899B1172CD76B81AD190503570A0F6BA4AF87C59097C6CAA767CA` a
  46 932 950 B. Tichá instalace přes běžnou UAC vrátila exit 0 a read-back
  ukázal `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.Core.dll` i
  `SpankyhoOptimizer.RuntimeHost.exe` na `17.213.0.0` a `HKLM`
  `DisplayVersion 17.213.0`. Nainstalovaný RuntimeHost má hash
  `38E3CE441CBF75F6C4CE4CF7B4EFBC1B9C30D6794C6805688BF80F48FBA536D6`, tedy
  totožný s binárkou změřenou v bráně (`RUNTIME_HOST_VERSION_GUARD_OK`).
  Změna natives se dotkla jen RuntimeHostu: `RUNTIME_HOST_CACHE_MISS`
  způsobilo 50,16s rebuild a čas `RELEASE_HOST_PUBLISH_MS 50399` proti
  předchozím ~0,8s; `Spanky.NativeCore` zůstala `NATIVE_CACHE_HIT` na
  `AC7411739F56115D64932CF903BCC3290B1254F5531662AF3CBAB9619598E2AC` /
  1 297 920 B. Cíleně změřeno i `116/116` CoreTests (274 ms). Živý takt bridge
  neběží z uživatelské relace, proto důkaz zůstává u sondy a brány. Obsahem
  vydání je dávka 179 v následující sekci.

## 17.213.0

- **Dávka 179 — retry atomického přejmenování nativního hardwarového bridge byl mrtvý kód (3. 12. 2026):**
  Produkční deník `hardware.log` obsahuje od 17. 11. do 3. 12. osmkrát
  `HARDWARE_BRIDGE_SNAPSHOT_IO_RETRY failures=1` s původní příčinou
  `HARDWARE_BRIDGE_SNAPSHOT_IO stage=atomic-move: Přístup byl odepřen.
  (os error -2147024891)`. `is_retryable_move_error` v
  `native/Spanky.RuntimeHost/src/hardware_bridge.rs` porovnávala
  `raw_os_error()` s hodnoty 32 a 33 a jinak spoléhala na
  `ErrorKind::PermissionDenied`. Selhání `MoveFileExW` ale přes windows-rs
  přichází jako `HRESULT::from_win32`, tedy `-2147024891`
  (`0x80070005`), a `std` z toho dá `ErrorKind::Uncategorized`. Cílená sonda v
  dočasném adresáři strhla destinaci handlem bez `FILE_SHARE_DELETE` a
  zavolala skutečné `MoveFileExW`: `GetLastError` vrátil 5, srovnávací běh bez
  držitele rename povolil, staré pravidlo řeklo `retryable=false`, nové
  `retryable=true`. Trojpokusový backoff 40/80 ms se tedy nikdy nedostal ke
  slovu a každé pomíjivé odmítnutí stálo celý dvousekundový takt bridge a
  zanechalo chybový záznam. Oprava rozbalí facility-Win32 `HRESULT` na
  syrové Win32 číslo a kromě 32/33 považuje za opakovatelné i 5
  (`ERROR_ACCESS_DENIED`); sdílení dočasného souboru zůstává záměrně jen
  `FILE_SHARE_READ`, protože právě ono brání zveřejnit cizí nedopsaný temp.
  Změna je pouze v interní funkci, žádný export ani ABI se nedotkla; brána hlásí
  `NATIVE_CACHE_HIT` a nativní knihovna `Spanky.NativeCore` zůstává
  `AC7411739F56115D64932CF903BCC3290B1254F5531662AF3CBAB9619598E2AC` /
  1 297 920 B, mění se jen binární RuntimeHost.

- **Předání `17.212.0` (3. 12. 2026, 05:40 SEČ):** striktní brána skončila
  `RELEASE_OK` s `totalMs=158,250` a `outcome=OK`, vestavěná verze `17.212.0`,
  kompilovaný zdroj `17.213.0`. V bráně proběhlo `RELEASE_READONLY_CORE_GATE
  verified=24/24`, QualityTests 43/43 bez selhání a `RELEASE_FULL_SMOKE_OK`;
  Compact instalátor vznikl s `COMPACT_INSTALLER_RELEASE_OK compact=44,75MB`.
  Jeho SHA256 je `6FE318C44FF13244E348BE396C8F84AB1D92301E79173266427A3980B1478CFD`
  a 46 928 854 B – shoda pro kontrolní bod brány, `artifacts\release` i kopii na
  ploše. Tichá instalace přes běžnou UAC vrátila exit 0, `HKLM\...\Uninstall\
  SpankyhoOptimizer` hlásí `DisplayVersion=17.212.0` a zpětné čtení z
  `C:\Program Files\Spankyho Optimizer` dává `SpankyhoOptimizer.exe`
  (274 944 B), `SpankyhoOptimizer.Core.dll` (4 942 336 B) i
  `SpankyhoOptimizer.RuntimeHost.exe` (1 953 280 B) s `FileVersion`
  `17.212.0.0`; `Spanky.NativeCore.dll` zůstává
  `AC7411739F56115D64932CF903BCC3290B1254F5531662AF3CBAB9619598E2AC` /
  1 297 920 B, davka 178 měnila jen řízený kód.
- **Sondy na instalovaném buildu (3. 12. 2026, 05:44 SEČ):**
  `--worker-stream-smoke`, `--process-callback-smoke`, `--process-timeout-smoke`
  a `--process-cancel-smoke` skončily všechny exit 0 a po běhu nezůstal
  žádný proces aplikace.

## 17.212.0

- **Dávka 178 (3. 12. 2026, 1 soubor, jen řízený kód):** Release kompilace
  hlavní aplikace ukázala osm míst s varováním analyzátoru. Čtyři opravena v
  `WorkerHostService.cs`: tři zápisy do výstupu workera
  (`Console.Out`/`Console.Error.WriteLineAsync`) zahazovaly token, takže
  vlastní čtyřicetiminutowá uzávěrka workera je nedokázla přerušit – pokud
  rodičovský proces přestal rouru číst, zápis visel bez možnosti zrušení a
  `Task.Delay` mezi nimi zrušitelné bylo. Nově se token přeposílá; `stream`
  akce i nadále tiskne `STREAM_OUT_1`, `STREAM_ERR_1`, `STREAM_OUT_2` ve
  stejném pořadí. Čtvrté místo je zbytečné volání přetížení
  `JsonSerializer.Serialize(object, Type)` v `TryWriteFailure` – obecné
  přetížení dává nad `internal sealed record WorkerFailure(string WorkerError)`
  stejné bajty a čtecí strana (`WorkerClientService.cs:111`) kontroluje
  vlastnost `WorkerError`.
- **Záměrně ponecháno (s důvodem):** tři `CA2201` ve
  `TaskSchedulerComService.Part02.cs` (`112/152/202`) jsou vrácená rozhodnutí
  z dřívší davky – `COMException` nese konkrétní HResult pro volajícího.
  `CA2016` v `DebloatService.cs:206` zůstává schválně: read-back po obnovení
  balíčku musí doběhnout i při zrušení operace, aby se vynuloval
  `readbackPending` a výsledek se zapsal; takovou změnu nelze ověřit bez
  živého odběru/registrace balíčku, což uživatel výslovně zakázal.
- **Důkaz:** po změně zbývají v Release kompilaci právě tato čtyři místa
  (`DebloatService.cs:206`, `TaskSchedulerComService.Part02.cs:112/152/202`),
  `dotnet build` Debug 0 chyb, CoreTests **116/116** (241 ms),
  QualityTests **43/43** (3 s) a čtyři stávající sondy na kompilovaném EXE
  s exit 0: `--worker-stream-smoke`, `--process-callback-smoke`,
  `--process-timeout-smoke`, `--process-cancel-smoke`. Nový testovací
  případ nepřidán.
- **Předání `17.211.0` (3. 12. 2026, 05:14 SEČ):** striktní brána skončila
  `RELEASE_OK` s `totalMs=167,250` a `outcome=OK`, vestavěná verze `17.211.0`,
  kompilovaný zdroj `17.212.0`. V bráně proběhlo 24/24 CoreTests a 43/43
  QualityTests bez selhání a `RELEASE_FULL_SMOKE_OK`. Kompaktní instalátor má
  SHA256 `C1F6799257E4DEE234EEDE9B856692099C9C9924D916085FC118CABDC04AE66A` a
  46 928 854 B (`COMPACT_INSTALLER_RELEASE_OK compact=44,75MB`); hash se rovná
  kontrolnímu bodu brány i kopii na ploše. Tichá instalace přes běžnou UAC
  vrátila exit 0. Zpětné čtení z `C:\Program Files\Spankyho Optimizer`:
  `SpankyhoOptimizer.exe` (274 944 B), `SpankyhoOptimizer.Core.dll`
  (4 942 336 B) i `SpankyhoOptimizer.RuntimeHost.exe` (1 953 280 B) mají
  `FileVersion` `17.211.0.0`, `HKLM\...\Uninstall\SpankyhoOptimizer` hlásí
  `DisplayVersion=17.211.0` a `Spanky.NativeCore.dll` zůstává
  `AC7411739F56115D64932CF903BCC3290B1254F5531662AF3CBAB9619598E2AC` /
  1 297 920 B – dávka 177 měnila pouze řízený kód.
- **Zveřejněno (3. 12. 2026, 05:25 SEČ, `tools/Publish-GitHubRelease.ps1`):**
  na GitHubu je jediný release `v17.211.0` označený jako Latest, tag ukazuje na
  záznamové commit `e4c6491`. Vrácené `RELEASE_ASSETS_OK` potvrzuje asset
  `Glass_Optimizer_Setup_Compact.exe` se digest
  `sha256:c1f6799257e4dee234eede9b856692099c9c9924d916085fc118cabdc04ae66a` –
  tedy týmž souborem, jenž brána sestavila a instalace nainstalovala – dále
  `CHANGELOG.md` (421 311 B) a `README.md` (5 329 B); `kept=1 pruned=1`, starý
  `v17.210.0` i jeho tag jsou pryč.
- **Oprava poznámek vydavače (3. 12. 2026, `tools/Publish-GitHubRelease.ps1`):**
  skript bral jako text release vždy **nejnovější** blok changelogu, ale tím je
  po zápisu předání blok `17.212.0` – doposud zveřejněný `v17.210.0` se tedy
  veřejně hlásil hlavičkou `## 17.211.0`, tedy verzí, která nikdy zveřejněna
  nebyla. Nově `New-ReleaseNotesFile` vybírá blok podle verze z tagu a teprve
  bez shody padá zpět na nejnovější blok. Ověřeno přímo na funkcí extrahované
  z souboru: `v17.211.0` → hlavička `## 17.211.0` bez stop bloku `17.212.0`,
  neexistující `v17.999.999` → chování původní; na publikovaném release je
  první řádek `## 17.211.0`.

## 17.211.0

- **Dávka 177 (3. 12. 2026, řízený kód, bez změny nativní knihovny):**
  inventura ručních výměn souborů ukázala, že deseti místům chyběla bariéra
  `Flush(true)` mezi zápisem dočasného souboru a jeho přejmenováním přes
  původní soubor – tedy táž třída vady, kterou dávka 176 našla u textových
  pomocníků. Bez bariéry může výpadek napájení přejmenovat prázdnou nebo
  nedokončenou kopii souboru, který je jedinou kopií uživatelského nastavení
  či dokladu pro vrácení změny. Nový společný základ je
  `AtomicFileService.WriteDurableTemp` a `WriteDurableTempAsync` (text i bajty,
  UTF-8 bez BOM, `FileMode.CreateNew`); zachováno zůstalo pravidlo každého
  volatele, protože u řady cest mezi zápisem a výměnou běží čtecí kontrola nebo
  podmíněné přepsání. Opravená místa: nastavení běhové doby AI, deník
  vlastnictví změn AI (obě větve), snímek pro vrácení profilu DNS, soubor
  schválení strážce výchozích nastavení (obě dvě cesty), migrace profilu
  funkcí, nastavení animací rozhraní, kompaktace historie PSReadLine,
  ochranný skript power plánu a soubor hosts.
- **Druhý nález téhož auditu – předvídatelné stavební cesty:** zápis do
  `hosts` používal stále tentýž název `hosts.spanky.tmp` ve systémovém
  adresáři a deník vlastnictví AI `ItemStatePath + ".tmp"`. Živý důkaz
  neověřitelného úklidu: v `C:\Windows\System32\drivers\etc` leží
  `hosts.spanky.tmp` (828 B z 27. 10. 2026) a v `C:\ProgramData\SpankyhoOptimizer`
  `ai-smart-model.json.tmp` (213 B z 3. 10. 2026) – pozůstatky starších staveb,
  které žádný výměnný mechanismus neuvolňuje. Obě cesty nyní píší do
  nepředvídatelného sourozeneckého souboru a po výměně smažou svou dřívější
  pevnou příponu; název `ai-smart-model.json.tmp` zůstává na disku, protože ho
  už žádná současná zapisovací cesta nevytváří.
- **Záměrně bez změny (s důvodem):** snímky hardwarové telemetrie
  (`hardware-snapshot.json.tmp`, pevný název) se přepisují každý tik a
  `Flush(true)` by platilo za každý z nich; jde o regenerovatelnou čtecí cache
  živých čítačů, ne o doklad pro vrácení změny. Dále bez zásahu: deklarativní
  politika WinUtil a stažené binární podsoubory (Zoicware, aktualizace aplikace)
  – obojí je znovu stažitelné; rotace deníků v `LogService` – append-only data.
- **Důkazy:** `dotnet build -c Release` 0 chyb (8 varování jen v nesouvisejících
  souborech `WorkerHostService.cs` a `TaskSchedulerComService.Part02.cs`,
  tj. stávající základna), CoreTests **116/116**, QualityTests **43/43**.
  Cílené sondy na instalovaném i novém kódu: `--atomic-file-smoke` s novými
  značkami `durableStaging=true stagingCreateNewGuard=true`,
  `--windows-default-guard-smoke` s `consentWrites=8/8` a
  `liveRegistryWrites=0`, `--feature-profile-migration-smoke` s
  `noStagingLeaks=true realUserFilesTouched=0` a
  `--powershell-profile-transaction-smoke` s `rollback=true commit=true
  configRollback=true`, všechny exit 0 a bez zásahu do živého systému.
- **Přiznané meze:** samotnou trvanlivost nelze ověřit bez fyzického odpojení
  napájení, proto je prokázána přítomností bariéry v kódu a zpětným čtením
  každé dotčené cesty; žádné tvrzení o úspoře času ani paměti – bariéra
  naopak zápis o milisekundy prodlužuje, což u těchto cest (nejsou v tikové
  smyčce) změření nepožadujeme. Úklid `hosts.spanky.tmp` proběhne při
  příštím skutečném přepínání bloku, neživé testování souboru hosts je
  zakázáno.

- **Předání `17.210.0` (3. 12. 2026, 02:43 SEČ):** striktní brána skončila
  `RELEASE_OK` s `totalMs=214,328` a `outcome=OK`, vestavěná verze `17.210.0`,
  kompilovaný zdroj `17.211.0`. Kompaktní instalátor má SHA256
  `CDE8E71F32E6D9F559FE127D81C873DBD75F27695FA5FA29BB98839A2091BC52` a
  46 928 854 B; jeho hash se rovná hodnotě kontrolního bodu brány i kopii na
  ploše. Tichá instalace přes běžnou UAC vrátila exit 0. Zpětné čtení:
  `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.Core.dll` (4 940 288 B) i
  `SpankyhoOptimizer.RuntimeHost.exe` (1 953 280 B) mají `FileVersion`
  `17.210.0.0`, `HKLM\...\Uninstall\SpankyhoOptimizer` hlásí
  `DisplayVersion=17.210.0` a `Spanky.NativeCore.dll` zůstává
  `AC7411739F56115D64932CF903BCC3290B1254F5531662AF3CBAB9619598E2AC` /
  1 297 920 B – dávka 176 měnila pouze řízený kód. Po instalaci neběží
  žádný proces aplikace ani hosta.

## 17.210.0

- **Byte zápis musí být na disku dřív, než přejmenuje (dávka 176,
  `Services/AtomicFileService.cs`, `Services/ChrisTitusIntegrationService.Part02.cs`):**
  obě textové cesty v `AtomicFileService` mají od začátku bariéru
  `stream.Flush(true)` – tj. data leží v stabilním úložišti ve chvíli, kdy
  `Replace` podrží novou verzi souboru. Cesta `WriteAllBytesAtomic` bariéru
  neměla, ačkoli přes ni jde token z Google Drive, blokované seznamy
  `AiSystemResourceManager`, predikce zátěže i snapshot deníku; výpadek
  napájení tak mohl podržet soubor, jehož obsah se vůbec nedostal na disk.
  Nově píše přes `FileStream` se stejným `FileMode.CreateNew` (sidecar s GUID
  nesmí existovat) a `Flush(true)` před výměnou.
- **Vrácení uživatelského configu nesmí přijít o vlastní podklad:**
  `UserFileSnapshot.Dispose` obnovoval původní bajty příkazem
  `File.WriteAllBytes(_path, _before)`, tedy přes ten samý inode – ořez a zápis,
  při kterém pád uprostřed zničí jedinou kopii, protože snímek žije jen v
  paměti a hned po `Dispose` se vynuluje. Nyní jde přes
  `AtomicFileService.WriteAllBytesAtomic`, takže se buď podrží stará, nebo
  nová verze, nikdy ne jejich směs.
- **Co zůstalo záměrně:** `fan-agent-task.xml` je jen postranný soubor, který
  `schtasks /Create` čte okamžitě, a razítka verze (`AgentVersionPath`,
  `ExostenzaCleanupMarkerPath`, `RegistrationPath`) se chovají idempotentně –
  jejich zkrácení způsobí akorát opakovaný zápis, ne ztrátu vratnosti.
- **Důkaz, ne odhad:** reálný běh přes `--powershell-profile-transaction-smoke`
  (`App.Cli.Integrations.cs:120`) skončil `EXIT=0` a v deníku je
  `POWERSHELL_PROFILE_TRANSACTION_SMOKE_OK rollback=true commit=true
  configRollback=true noNetwork=true` – tentýž test ověřuje, že se config
  vrátí, že se commitnutá verze nevrátí a že se nepovedený nový soubor smaže.
  `dotnet build` 0 chyb / 0 varování, CoreTests **116/116**, QualityTests
  **43/43**, bez nového testovacího případu.
- **Na GitHubu zůstává jen nejnovější vydání (dávka 175,
  `tools/Publish-GitHubRelease.ps1`):** publish skript dosud staré release
  nechal být, takže veřejná stránka nabízela 25 instalátorů a u každého
  `README.md` a `CHANGELOG.md` z doby jeho vzniku. Nově skript po ověření
  vlastních assetů smaže vše mimo `-KeepReleases` nejnovějších (výchozí 1) a
  volitelně i jejich tagy (`-DeleteOldTags`). Pořadí se řadí podle verze z tagu,
  ne podle času publikování – naslepo vytvořený release bez verze by jinak
  sesadil skutečně nejnovější sestavení; tag, který verzi nedává, končí na
  nule a je odstraněn první. Publish cílového tagu se nemaže nikdy a selhání
  jednotlivého mazání hlásí `RELEASE_PRUNE_FAILED` i s textem od `gh`, aby
  zbytek seznamu zůstal nedotčen.
- **Doklad (reálný běh, ne jen čtení kódu):** `gh release delete` v `gh`
  2.106.0 flag `--delete-tag` nezná – správně je `--cleanup-tag`. Ověřeno
  dočasným release `prune-selftest`, který GitHub označil za *Latest*: skript
  hlásí `RELEASE_ASSETS_OK tag=v17.209.0 installer=BC585BDD…F5E3
  files=Glass_Optimizer_Setup_Compact.exe,CHANGELOG.md,README.md kept=1
  pruned=1` a po něm zůstává jeden release (`17.209.0` jako Latest) a jeden tag.
  Vzdálených release i tagů ubylo 24, respektive 33; jejich mapping zůstal
  lokálně (tagy se dají kdykoli znovu nahrat).
- **Živý deník po `17.209.0` je čistý:** všech 16 řádků
  `Corrupt state quarantined` nese `JsonException: fixture`, 4×
  `Unobserved task exception` nese `InvalidOperationException: synthetic` a
  `Overview data failed` (36×), `Saved feature preferences unavailable` (64×),
  `Saved exclusions unavailable` (20×) i `State read failed; original file
  preserved` (4×) padnou výhradně do minut, ve kterých běží smoke. Pouze
  `RUNTIME_READY_INVALID_ISOLATED_MARKER_PATH` (6×) má vlastní příčinu:
  `Test-OptimizerRuntimeReadyIsolation.ps1` záměrně podává cizí cestu markeru
  (`SpankyhoOptimizer-NotAllowed-…`) a `App.cs` ji správně odmítne. Žádná
  reálná produkční vada se nenašla, proto žádná změna aplikace.
- **Záznam předání (3. 12. 2026, 02:20):** `17.209.0` (dávka 174) prošlo plnou
  striktní bránou – `RELEASE_OK total=201,75s`,
  `RELEASE_PERF_HISTORY_OK version=17.209.0 totalMs=201750 records=12`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,75MB` (46 924 758 B),
  `COMPACT_INSTALLER_SHA256 BC585BDD…F5E3` (vlastní `sha256sum` shoda),
  `COMPACT_INSTALLER_OK version=17.209.0 ms=1340`, `RELEASE_MANIFEST_OK`,
  `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=211 files=32 totalScanned=718`,
  `COMPACT_BUNDLE_EMBEDDED_DLL_SHA256_OK version=17.209.0 entries=4`,
  `RELEASE_FULL_SMOKE_OK`, `CRITICAL_LEAK_RELEASE_SMOKE_OK`,
  `VERSION_BUMP_OK 17.209.0 -> 17.210.0`. Crate se nepřekládalo –
  `NATIVE_CACHE_HIT` na DLL `AC741173…E2AC` / 1 297 920 B, dávka měnila jen
  řízený kód. Mimo bránu `dotnet build` 0 chyb / 0 varování, CoreTests
  **116/116** a QualityTests **43/43** beze změny počtů případů.
- **Instalace a zpětné čtení:** oficiální Compact instalátor spuštěn
  `--silent-install` přes normální správovské UAC. Read-back potvrzuje
  `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.Core.dll` i
  `SpankyhoOptimizer.RuntimeHost.exe` na `17.209.0.0`, HKLM
  `DisplayVersion=17.209.0` a `Spanky.NativeCore.dll`
  `AC741173…E2AC` / 1 297 920 B. Hosté z instalace běží na High IL, zavření
  proto vyžádalo správcovský proces; po něm zůstalo 0 procesů.
- **Živý důkaz samotné opravy (čtením, bez zásahu do systému):** deník má
  3 193 řádků a čtyři záznamy `debloat/remove`, z nichž dva jsou `Verified`.
  Oba leží až za třicátým řádkem, takže před touto dávkou nenabízely obnovu
  vůbec; po ní se oba připnou do seznamu a zůstává jich nanejvýš dvanáct.

## 17.209.0

- **Obnovitelné odebrání nesmí zmizet z dohledu (dávka 174,
  `src/SpankyhoOptimizer/MainWindow.Tools.cs`):** seznam centra obnovy zobrazoval
  jen `journal.Take(30)` a čerpal z pouhých 80 řádků deníku, takže odebrání
  aplikace, po němž následovalo třicet jiných operací, ztratilo tlačítko
  „Obnovit aplikaci“ – neprotože by obnova nebyla možná, ale protože se její řádek
  už nevypsalo. Nový `SelectRestoreRows` drží okno 30 nejnovějších operací a
  navíc připne nejnovější obnovitelné odebrání každého balíku, které do okna
  nespadlo; připnutých řádků je nanejvýš 12, panel tedy neroste bez meze. Čtení
  deníku jde z 80 na 200 řádků (to je i default čtečky), takže se zobrazí i starší
  historie, a popisek sekce říká „Posledních 30 operací a obnovitelná odebrání“.
  Podmínka obnovitelnosti přešla do `RestorableRemoval`, takže seznam i výběr
 používují týž verdikt; žádné nové ovládací prvky ani diagnose do UI přidány nejsou.
  Ověřeno kompilací, sadami 116/116 CoreTests a 43/43 QualityTests bez nového
  případu a živými smoke centrem obnovy v bráně.
- **Záznam předání (3. 12. 2026, 01:55):** `17.208.0` (dávka 172) prošlo plnou
  striktní bránou – `RELEASE_OK total=212,40s`,
  `RELEASE_PERF_HISTORY_OK version=17.208.0 totalMs=212395 records=12`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,75MB` (46 928 854 B),
  `COMPACT_INSTALLER_SHA256 C5C4A850…983E3` (vlastní `sha256sum` shoda),
  `COMPACT_INSTALLER_OK version=17.208.0 ms=2377`, `RELEASE_MANIFEST_OK`,
  `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=211 files=32 totalScanned=718`,
  `COMPACT_BUNDLE_EMBEDDED_DLL_SHA256_OK version=17.208.0 entries=4`,
  `VERSION_BUMP_OK 17.208.0 -> 17.209.0`. Crate se překládal už před bránou,
  protože dávka měnila i klasifikaci balíků, proto brána hlásí `NATIVE_CACHE_HIT`
  na novém DLL `AC741173…E2AC` / 1 297 920 B. `cargo test --release` **175/175**
  včetně stráže parity FFI struktur. Mimo bránu `dotnet build` hlavní appky:
  0 chyb, 0 varování, CoreTests **116/116** a QualityTests **43/43** beze změny
  počtů případů.
- **Instalace a zpětné čtení:** oficiální Compact instalátor spuštěn
  `--silent-install` přes normální správovské UAC. Návratový kód elevovaného
  `Start-Process` se nedá přečíst, proto důkaz ze stavu na disku:
  `SpankyhoOptimizer.exe` i `SpankyhoOptimizer.Core.dll` mají FileVersion
  `17.208.0.0`, `SpankyhoOptimizer.RuntimeHost.exe` `17.208.0.0`, HKLM
  `DisplayVersion=17.208.0` a `Spanky.NativeCore.dll` v Program Files nese
  `AC741173…E2AC` / 1 297 920 B, tedy tutéž hash jako DLL v repozitáři.
  Hosté z instalace běží na High IL, takže jejich zavření také vyžádalo
  správcovský proces; po něm zůstalo 0 procesů appky i hostů.

## 17.208.0

- **Záznam předání (3. 12. 2026, 01:25):** `17.207.0` (dávka 171) prošlo plnou
  striktní bránou – `RELEASE_OK total=191,64s`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,74MB` (46 912 470 B),
  `COMPACT_INSTALLER_SHA256 0ED16F0F…E2A6` (vlastní `certutil` shoda),
  `INSTALLER_OK version=17.207.0 ms=1894`, `RELEASE_MANIFEST_OK`,
  `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=211 files=32 totalScanned=718`,
  `COMPACT_BUNDLE_EMBEDDED_DLL_SHA256_OK version=17.207.0 entries=4`.
  Rust crate se nepřekládalo – `NATIVE_CACHE_HIT`, `Spanky.NativeCore.dll` zůstává
  `6AA55E31…9702` / 1 297 920 B, protože dávka měnila jen řízený kód.
  Mimo bránu `dotnet build` hlavní appky: 0 chyb, 0 varování; CoreTests **116/116**
  a QualityTests **43/43** beze změny počtů případů.
- **Instalace a zpětné čtení:** oficiální Compact instalátor spuštěn
  `--silent-install` přes normální správovské UAC, exit 0;
  `SpankyhoOptimizer.exe` FileVersion `17.207.0.0`,
  `HKLM\...\Uninstall\SpankyhoOptimizer` `DisplayVersion=17.207.0`,
  DLL v Program Files odpovídá hashi z brány. Instalace sama spustí naplánovanou
  úlohu `SpankyhoOptimizer-FanAgent` (hláška plánuje, ne chyba), procesy appky
  zůstávají mimo měření zavřené.
- **Obnova registru zná svého vlastníka (dávka 172, `RegistryBackupValue.cs`,
  `RegistryBackupStore.cs`, `TweakFactory.cs`, `GTweakPortCatalog.CabcTransaction.cs`,
  `GTweakDebloatPostCleanupService.cs`):** záložní záznam měl původní hodnotu, ale
  ne to, co do klíče zapsal Optimizer. Hromadné „Vrátit registry" proto u původně
  neexistující hodnoty nedokázalo prokázat, že ji vytvořil Optimizer, takže
  vytvořený řádek v klíči zůstal; u původně existující hodnoty naopak přepsalo i
  cizí změnu, protože plán dostal „bez důkazu" od historického volajícího. Záznam
  nese `AppliedDword` – DWORD, který zápis po sobě ověřil – a `RestoreAsync` z něj
  výchozí očekávání vezme (`expectedAppliedDword ??= value.AppliedDword`).
  Zdroj hodnoty je vždy doklad, ne hádání: dávkové zálohování přebírá
  `RegistryEnabledValue`, což je tentýž údaj, jehož shodu ověřuje
  `WriteAheadTransactionService` a `RegistryAtomicSnapshot`; `TweakFactory.Dword`,
  CABC (`1`, resp. `0` jen na Windows 11) a zásada `Dsh` (`0`) hlásí vlastní
  literal přes `RecordAppliedDwordAsync` poté, co Windows hodnotu četbou potvrdil.
  Starší záznam bez pole se pole dozví při dalším zálohování téhož tweaku.
  Sonda nad dočasným souborem (žádný zápis do Windows, čtení neexistujících
  klíčů HKCU): dávkové uložení zapíše `1`, jednotlivé uložení pole ponechá
  prázdné, další dávka doplní `5` do starého záznamu a vedlejší záznam se
  nezmění, nahlášená ověřená hodnota přepíše na `7` a znovu načtený soubor
  vrací `AppliedDword` přes zdrojově generovaný JSON.
- **Inventura aplikací nesmí ztratit ani přidat řádek (dávka 172,
  `InstalledAppService.cs`):** trvanlivý odkaz se psal až za zámkem, takže
  starší běh inventury mohl po přepnutí generace zapsat zastaralý seznam na disk
  a příští start načetl staré aplikace. Zápis jde uvnitř stejného zámku jako
  generační kontrola. Deduplikace řadila podle `PackageName`, čímž skryla druhou
  architekturu nebo verzi téhož balíčku; řádek teď odpovídá `PackageFullName`,
  tedy identitě, podle níž odstraňování i výsledek „ponechám" počítají.
- **`MicrosoftWindows.*` už není aplikace třetí strany (dávka 172,
  `InstalledAppService.cs`, `native/Spanky.NativeCore/src/grouping.rs`):**
  skupiny i štítek rizika znají jen předponu `Microsoft.`, takže
  `MicrosoftWindows.Client.WebExperience` mělo štítek „Volitelná aplikace třetí
  strany" a kategorii Third-party, ačkoli jde o součást shellu Windows.
  Pravidlo je doplněno ve stejné podobě v nativním jádře i ve spravovaném
  fallbacku; `MicrosoftCorporation.` zůstává cizí vydavatel (test na Minecraft).
- **Sdílený deník pozná, kdo operaci provedl (dávka 172,
  `OperationJournalService.cs`, `MainWindow.Tools.cs`):** deník leží v
  `ProgramData`, tedy mimo hranici uživatele, a Centrum obnovy z něj nabízelo
  vrácení i pro cizí účet. Každý řádek teď nese SID jednajícího účtu a
  nabídnout se dá jen ten vlastní; řádky bez SID (zapsané dříve) se pořád počítají
  jako historie, ale žádnou změnu neprovádějí.

- **Obsah vydání:** krok `Dsh` v Debloateru už nepřepíše cizí zásadu – rozhodovací
  tabulka rozlišuje `0` (drží Optimizer, vrací Centrum obnovy), `1` (dokumentovaná
  výchozí hodnota Windows, smí se změnit) a cokoliv jiného (cizí vlastník, zásada
  se ponechá a výsledek odebrání to řekne). Žádný živý zápis do registru se pro
  ověření nespouštěl; chování je ověřeno kompilací, existujícími sadami a bránou.

## 17.207.0

- **Krok Dsh pozná cizí zásadu (dávka 171, `Services/GTweakDebloatPostCleanupService.cs`):**
  `Describe` dosud považoval **každou** nenulovou DWORD hodnotu
  `AllowNewsAndInterests` za svou, takže plán skončil na `BlockNow` a krok přepsal
  libovolnou cizí hodnotu (2, 3, zásada nastavená jinou GPO nebo správcem) nulou,
  ačkoli komentář vedle plánu sliboval opak. Nyní rozlišuje tři stavy: `0` drží
  Optimizer a vrátí ji Centrum obnovy, `1` je dokumentovaná výchozí hodnota Windows
  a smí se změnit, cokoliv jiného je `ForeignSetting` – zásada se nepřepíše a
  výsledek odebrání to oznámí. Změna je pouze v rozhodovací tabulce, žádný živý
  zápis do registru se pro ověření nespouští; ověřeno kompilací a existujícími
  sadami 116/116 CoreTests a 43/43 QualityTests bez nového testovacího případu.
- **Záznam předání (3. 12. 2026, 00:40):** `17.206.0` (dávka 170) prošlo plnou
  striktní bránou – `RELEASE_OK total=220,73s`,
  `RELEASE_PERF_HISTORY_OK version=17.206.0 totalMs=220728 records=12`,
  `NATIVE_BUILD_OK 36,50s size=1267,5KB` (crate se rebuildoval kvůli closure bez
  `unwrap`, `sha256=6AA55E316F096759C86E0C95B176E0473EEFB8D0CCA299DE531959F1995A9702`),
  `COMPACT_INSTALLER_RELEASE_OK compact=44,73MB` (46 904 278 B),
  `RELEASE_MANIFEST_OK`, `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=211 files=32 totalScanned=718`,
  `COMPACT_BUNDLE_EMBEDDED_DLL_SHA256_OK version=17.206.0 entries=4`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `VERSION_BUMP_OK 17.206.0 -> 17.207.0`.
- **Instalace:** `--silent-install` přes běžnou UAC; SHA256 desktop instalátoru
  `D1D3D9FAAAA911F55EA3D948F97CA354E70A53F07F23A4350420BDB2D9C96B1D` se rovná
  `COMPACT_INSTALLER_SHA256` z brány. Read-back: EXE `17.206.0.0` (274 944 B),
  Core `17.206.0.0` (4 931 584 B), host `17.206.0.0` (1 953 280 B), HKLM
  `17.206.0`, `Spanky.NativeCore.dll` **1 297 920 B** /
  `6AA55E31…9702` (předtím `73922221…158F` při stejné velikosti).
- **Živě na instalované `17.206.0` (elevovaně):** `--gpu-detection-smoke` dal
  `GPU_DETECTION_SMOKE_OK coldMs=72 warmMs=3 gpu=NVIDIA GeForce RTX 3060 Ti
  version=621.47 pnpGenerationChanged=true staleDiskRejected=true` ⇒ fixace
  šířky flagu drží i v této sestavě. `--idle-cpu-smoke` dvakrát za sebou
  `full10sMs=921,9` (`uiCostMs` 625,0 a 578,1) – stejná hladina jako včerejší
  řada těsně po instalaci (953,1 → 812,5 → 781,2); étalon `671,9` z `17.198.0`
  zatím nedohnán, ale měření startují z různých stavů procesu ⇒ hlášeno jako
  **nezjištěna regrese, neprokázán ani přínos**, kontrola po delším chodu stroje.
- **Deník po instalaci:** 27 řádků `[ERR]`/`[WARN]` od 00:39 a všech 27 patří
  injektovaným self-check smokům – `Saved feature preferences unavailable` 16×,
  `Saved exclusions unavailable` 5×, `Corrupt state quarantined` 4× a
  `State read failed; original file preserved` 1× ze `SelfHealingJsonService`
  smoku s pevným datem 2026-10-21, `operation-queue-smoke-<guid> TIMEOUT` 1×.
  Žádná organická chyba. Procesy appky i oba hosté po měření uzavřeny, 0 zbývají.
- **Co vydání nese:** odstraněnou panicovou cestu ve výměnné closure
  `spanky_ui_page_cache_evictions` (rust-doctor na změněných řádcích 99 → 100,
  `cargo test --release` 175/175) a opraveného GitHub vydavače, který teď
  umí release vytvořit, nikoli jen doplnit assety.

## 17.206.0

- **Záznam předání (3. 12. 2026, 00:10):** `17.205.0` (dávka 169) prošlo plnou
  striktní bránou – `RELEASE_OK total=208,83s`,
  `RELEASE_PERF_HISTORY_OK version=17.205.0 totalMs=208830 records=12`,
  `NATIVE_BUILD_OK 35,21s size=1267,5KB` (crate rebuildován kvůli kompilačním
  fixacím velikostí FFI struktur,
  `sha256=73922221DCE50452E06AECE74FCCA86340503B28D47D8CFE6383EF5ED597158F`),
  `COMPACT_INSTALLER_RELEASE_OK compact=44,73MB` (46 904 278 B),
  `RELEASE_MANIFEST_OK`, `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=211 files=32 totalScanned=718`,
  `COMPACT_BUNDLE_EMBEDDED_DLL_SHA256_OK version=17.205.0 entries=4`.
  V bráně 24/24 CoreTests a 43/43 QualityTests, před ní cíleně 92/92.
- **Mimobránové doklady:** `cargo test --release` nad nativním crate **175/175**
  po rebuildu, `dotnet build … SpankyhoOptimizer.Core -c Release
  --no-incremental` bez chyb, `AUTO_WATCH_RESULT pass=True check=CompileOnly`.
- **Instalace:** `--silent-install` přes běžnou UAC; SHA256 desktop instalátoru
  `5251A0BEC43980A88B8E395EF8F4902BF3FB700D2CA39B50C9D822E138A51573` se rovná
  `COMPACT_INSTALLER_SHA256` z brány. Read-back: EXE `17.205.0.0` (274 944 B),
  Core `17.205.0.0` (4 931 584 B), host `17.205.0.0` (1 953 280 B), HKLM
  `17.205.0`, `Spanky.NativeCore.dll` **1 297 920 B** /
  `73922221DCE50452E06AECE74FCCA86340503B28D47D8CFE6383EF5ED597158F` shodný
  s bránou (předtím `DB6755A7…` / 1 296 896 B).
- **Živě na instalované `17.205.0` (elevovaně):** `--gpu-detection-smoke` dal
  `GPU_DETECTION_SMOKE_OK coldMs=65 warmMs=3 gpu=NVIDIA GeForce RTX 3060 Ti
  version=621.47 pnpGenerationChanged=true staleDiskRejected=true` ⇒ reálné
  jméno adaptéru doopravdy prochází fixovaným `byte` flagem až do nativního
  reduceru. `--idle-cpu-smoke` třikrát za sebou: `full10sMs=953,1` (ihned po
  instalaci), `812,5`, `781,2` ze 10 000 ms; étalon z `17.198.0` byl `671,9`.
  Rozptyl téže sestavy je 172 ms a klesající řada odpovídá zahřívání po
  instalaci ⇒ nárůst se nehlásí jako regrese, kontrola přijde po delším chodu
  stroje. 0× `[ERR]` a 0× `[WARN]` v posledních 260 řádcích `optimizer.log`,
  procesy appky i hosté po měření uzavřeni.
- **Rust kontrola (3. 12. 2026, vydáno v `17.206.0`):** `rust-doctor` nad změněnými řádky
  dal 44 nálezů v celém crateu a 3 na řádcích dávky 169 – všechny jsou
  strukturní délky souborů. Skutečný nález ležel o kousek dál: v
  `spanky_ui_page_cache_evictions` brala `eligible` jméno oddílu přes `unwrap`,
  přestože stráž běží o čtyři řádky výš v samostatné smyčce mimo dosah
  closure. Nahrazeno `let Some(section) = … else { return false }`, což je
  pro dosažitelné stavy totožné a cesta k panicu zmizí. Crate 13.94.0,
  `cargo fast-check` 3,22 s, `cargo test --release` **175/175**, skóre
  rust-doctoru na změněných řádcích **99 → 100** (nejhorší úroveň P3).
  Deset zbývajících `unwrap` v produkci převádí `&[u8; N]` z předem seřízlých
  řezů nebo sahá na `last()` za zkrácenou podmínkou, tedy nemohou selhat; `expect` v `ai_maintenance.rs` mají vlastní zdůvodnění.
- **Oprava vydavače (3. 12. 2026):** `tools/Publish-GitHubRelease.ps1` uměl jen
  doplnit assety už existujícího release. `gh release view` píše „release not
  found“ na stderr a pod `$ErrorActionPreference = Stop` z toho vznikla
  `NativeCommandError` dřív, než skript ověřil tag. Druhý důvod: GitHub střílí
  text release na 125 000 znacích a `CHANGELOG.md` jich má mnohem víc, proto
  skript posílá pouze nejnovější blok a celou historii ponechává jako asset.
  Selhání `create` i `upload` teď tiskne i text od `gh`. Ověřeno reálným
  vydáním `v17.205.0` (tři assety, text 2 472 znaků).
- **Podklad pro zveřejnění:** lokální sken bez odesílání kódu (safe-anything,
  offline) nad `src`, `tools`, `native`, `devtools` a `Installer` – 1 188
  souborů, **0 nálezů**; kontrola vzorů pro tokeny a soukromé klíče přes
  1 975 trackovaných souborů – **0 shod**.

## 17.205.0

- **Záznam předání (2. 12. 2026, 23:10):** `17.204.0` (dávka 167) prošlo plnou
  striktní bránou – `RELEASE_OK total=202,12s`,
  `RELEASE_PERF_HISTORY_OK version=17.204.0 totalMs=202124 records=12`,
  `NATIVE_CACHE_HIT` (dávka mění pouze managed kód),
  `COMPACT_INSTALLER_RELEASE_OK compact=44,73MB` (46 900 182 B),
  `RELEASE_MANIFEST_OK`, `RELEASE_MANIFEST_FIXTURE_GATE_OK`,
  `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`. V bráně QualityTests **43/43**
  a řízená podmnožina CoreTests **24/24**; před bránou cílených **92/92**
  bezpečnostních testů napájecího plánu.
- **Instalace ověřena třemi nezávislými skutečnostmi:** nezávislé
  `Get-FileHash` shodné s hashem brány
  `6B8E916A83ACE79A36FC5C2EA21881599925792C26053A1826346E2232E4BEC5`,
  elevovaný `--silent-install` s `EXIT=0`, read-back HKLM `17.204.0` a
  EXE/Core/`SpankyhoOptimizer.RuntimeHost.exe` `17.204.0.0`.
  `Spanky.NativeCore.dll` je i po instalaci 1 296 896 B
  `DB6755A7D3D363CE…`, tedy beze změny.
- **Dávka 168 (2. 12. 2026, bez vydání):** tři záměrná místa
  `COMException` v `TaskSchedulerComService.Part02.cs` se nemění, čtvrté (`EnableFailureMessage`) opraveno na
  `Marshal.GetExceptionForHR(code)?.Message ?? "Task Scheduler úlohu nezměnil."`
  – `COMException` s vlastním textem vrací přesně tentýž řetězec, proto je
  výsledek identický a zmizí jen zahozená objektová alokace. Doklad:
  `dotnet build src/SpankyhoOptimizer.Core -c Release --no-incremental` hlásí
  v souboru `CA2201` už pouze na řádcích `112/152/202` (dřív `91/113/153/203`).
- **Uzavřeno měřením, ke změně nevedlo:** předběžné počítání řádků v
  `TryParseAdaptiveProcessCpuRows` a `TryParseProcessCpuHistoryRows` tvoří
  10,5–21,5 µs z 49–101 µs celého parsování (16–21 %), ale celé parsování
  běží ~20–60× za minutu, tedy úspora je v jednotkách ms za minutu a List se
  alokuje tak jako tak; odměřeno sondou nad `SpankyhoOptimizer.Core.dll` s
  payloady 4 270 / 21 360 / 38 450 B. `TcpGlobalStateService` už má UI cestu
  native-first (`RustNativeCore.TryGetTcpGlobalState`, `netsh` jen fallback),
  `GetAiBackendActivitySummary` staví tři sbírky nad šesti jmény.
- **Dávka 169 (2. 12. 2026, bez vydání):** audit tichých defektů přes rozhraní.
  Skalární kontrola 471 exportů proti 482 deklaracím vrátila jediný nález:
  `spanky_gpu_telemetry_build` měl v C# parametr `uint hasFirstGpuName` proti
  rustovskému `u8`, ač nativní stráž je `has_first_gpu_name > 1`. Hodnota 256 se
  x64 konvencí zabalí na nulu, takže by `256` prošlo jako „bez názvu“ a smazalo
  `state.first_gpu_name`. Deklarace i volání jsou na `byte`, chování 0/1 se
  nemění. Parita 15 struktur, které skutečně překračují rozhraní, drží: řízená
  sonda nad `SpankyhoOptimizer.dll` a `SpankyhoOptimizer.Core.dll` změřila
  `Marshal.SizeOf` 20 managed dvojníků a všech 20 souhlasí s rozměry na straně
  Rustu, žádné posunutí pořadím ani offsetem. Dvojníkem `PerformanceSample` je
  `AiPerformanceEvidence` a `AiFeedbackResult` je `FeedbackNativeResult`, proto
  dosavadní kontrola shodných jmen nic nenašla. Nově jich 12 pevně drží i
  kompilátor (`const _: () = assert!(size_of::<…>() == N)` v sedmi souborech);
  `cargo fast-check` prochází za 2,90 s, tedy i rozměry 128/104/72/64/56/48/24/20/16
  jsou potvrzené, ne odhadnuté.

## 17.204.0

- **Záznam předání (2. 12. 2026, 22:45):** `17.203.0` (dávka 166) prošlo plnou
  striktní bránou – `RELEASE_OK total=234,33s`,
  `NATIVE_CACHE_HIT` (dávka odebírá pouze managed kód),
  `COMPACT_INSTALLER_RELEASE_OK compact=44,72MB` (46 891 990 B),
  `RELEASE_MANIFEST_OK`, `RELEASE_MANIFEST_FIXTURE_GATE_OK`,
  `INSTALLER_ERROR_UI_REGRESSIONS_OK count=65`. V bráně QualityTests **43/43**
  a řízená podmnožina CoreTests **24/24** (`Úspěšné! - Neúspěšné: 0`).
- **Instalace ověřena třemi nezávislými skutečnostmi:** nezávislé
  `Get-FileHash` shodné s hashem brány
  `C43FEA6C0A852073F134CFDF41FD4D7D26C547B2B9215897B4668B2659DB079F`,
  elevovaný `--silent-install` s `EXIT=0`, read-back HKLM `17.203.0`,
  EXE/Core/RuntimeHost `17.203.0.0` a `Spanky.NativeCore.dll`
  1 296 896 B `DB6755A7D3D363CE…` beze změny. Na instalované binárce
  `--native-perf-smoke` vrací `NATIVE_PERF_SMOKE_OK rust=True
  managedCount=203 rustCount=203`, tedy nativní cesta přes upravené soubory
  facade funguje.
- **Dávka 167 — CIM adaptér se konečně dekóduje (2. 12. 2026):**
  `spanky_get_net_adapter_cim_utf8` byl jediný P/Invoke v celém repozitáři,
  který předává UTF‑16 parametry bez `LPWStr`. Mechanický audit 464
  `#[no_mangle]` exportů (z toho 141 s `*const u16`) proti všem
  `[DllImport]` deklaracím našel jediné místo; zbývajících 49 deklarací má
  `[MarshalAs(UnmanagedType.LPWStr)]` správně. Rust volá
  `read_bounded_utf16` (`lib.rs:5435`), tedy ANSI buffer se dekodoval jako
  UTF‑16 a navíc se přes něj četlo až 256 pozic nad jeho konec.
- **Změřeno sondou nad vydanou DLL (`ABI 0x000D8200`), ne odhadováno:**
  dosavadní marshaling vrací `-1/-1/-1/-1` pro všechny tři adaptéry stroje,
  `LPWStr` vrací `1/-1/-1/-1` pro `Ethernet` a `1/-1/-1/0` pro `Wi-Fi`. Na
  nově sestaveném `SpankyhoOptimizer.Core.dll` vrací `TryGetNetAdapterCim`
  `duplex=True` pro `Ethernet` i `Wi-Fi` a `rsc=False` pro `Wi-Fi`. RSS a
  počty front zůstávají neznámé, protože
  `MSFT_NetAdapterRssSettingData` v Medium IL vrací nula instancí; elevovaný
  proces je dostane. Obohacení CIM tedy v produkci mlčky selhalo vždy.
- **Uzavřeno měřením, ke změně nevedlo:** prázdný výsledek RSS není chyba
  dotazu, ale chybějící elevace zkušebního procesu.
- **Ostatní opravy téhož nálezového seznamu:** pět závodů
  `Task.WhenAny(…, Task.Delay(…))` po sobě nenechává doběhnut časovač
  (`App.Lifecycle.cs`, `OperationCoordinator.cs`,
  `MainWindow.UpdateNotifications.cs`, `MainWindow.GlassContinuationSmoke.cs`,
  `StartupAndSystemServices.SystemServices.cs`). `RuntimePolicyResult` už
  nehasí ruční `NullReferenceException` a `EppTimeResult` netvaří
  `ArgumentOutOfRangeException` s parametrem, který jejich metoda nevlastní;
  `ForegroundResponseCanProbe` a `SmartSanitize` používají `nameof`. Návratový
  kód `spanky_wmi_events_stop` není zahazen – nečekaná hodnota označí facade za
  nedůvěryhodnou, což dnešní export (vrací konstantu `STARTED`) neprokáže.
- **Záměrně nezměněno:** tři `COMException` v
  `TaskSchedulerComService.Part02.cs` (záměrně nesou skutečný HResult a dvě
  místa je zachycují) a `DebloatService.cs:206` (přeposlání deadline tokenu by
  z `TimeoutException` udělalo `OperationCanceledException` v cestě, kterou
  zakázané živé testování Debloateru nesmí ověřit).
- **Ověření:** `devtools/auto-watch-check.ps1` vrací `pass=True check=Tests
  ms=25759 files=10`. Po `extended-analyzers.ps1` už v dotčených souborech
  není jediné `CA2016`, `CA1507`, `CA1806` ani `CA2201`. Diff je čistě managed,
  `Spanky.NativeCore.dll` zůstává `DB6755A7D3D363CE…` / 1 296 896 B, proto
  žádná nová ABI brána a žádný záznam v
  `quality-reviewed-api-retirements.txt`.

## 17.203.0

- **Dávka 166 — mrtvé nativní obaly (2. 12. 2026):** mechanický tokenový sken
  všech 805 sledovaných `.cs` souborů nachází ve 486 obalech `RustNativeCore`
  přesně tři bez jediného volání: `SmartLearningDue`, `TryAiFanBiasCompute` a
  `ReduceAdaptiveProcessLoadRaw`. Odebrány jsou i jejich `[DllImport]`
  deklarace, protože každá slouží pouze vlastnímu obalu. Diff je čistě
  deleční (`git diff --ignore-cr-at-eol --numstat` = `0 57`), veřejné API se
  nemění, proto žádný záznam v `quality-reviewed-api-retirements.txt` a žádná
  nová ABI brána. Cílená kontrola `devtools/auto-watch-check.ps1` vrací
  `AUTO_WATCH_RESULT pass=True check=CompileOnly ms=14052 files=2`.
- **Důvod, proč Rust zůstává beze změny:** `spanky_ai_smart_learning_due`
  volá vlastní `ai_smart_runtime.rs` a `spanky_ai_fan_bias_compute` váže
  `Spanky.RuntimeHost` přes `symbol::<AiFanBiasCompute>` v `native.rs`.
  Oba exporty tedy žijí dál, mrtvý byl pouze managed obal. Třetí export
  `spanky_reduce_adaptive_process_load_binary` už žádného spotřebitele nemá,
  ale jeho odebrání by osamostatnilo soukromou `reduce()` a její testy v
  `adaptive_process_load.rs`, proto čeká na vlastní dávku s přestavbou DLL.
- **Podklad před zásahem, ke změně nevedl:** produkční logy od 1. 12. neobsahují
  žádnou reálnou výjimku — 496× `Saved feature preferences unavailable`
  pochází ze sondy `RunFeatureProfileFailClosedSmoke`, která sdílí soubor v
  `Temp\spanky-feature-load-<guid>`, a 333× `Overview data failed` mají
  výhradně text `fixture`. Opakující se `Invalid AI app OWNER journal`
  (61 za hodinu) ustalo 27. 11., od té doby se neobjevilo. Diskovou stopu
  `C:\ProgramData\SpankyhoOptimizer` (141 MB) drží tři adresáře:
  `release-bridge` má retenci pouze nejnovějšího instalátoru,
  `UpstreamSources` je offline katalog a `visual-current` jsou snímky,
  tedy žádná neomezená akumulace.

- **Záznam předání (2. 12. 2026, 22:35):** `17.202.0` (dávka 165) prošlo plnou
  striktní bránou – `RELEASE_OK total=247,14s`,
  `RELEASE_PERF_HISTORY_OK version=17.202.0 totalMs=247 141 records=12`,
  `NATIVE_CACHE_HIT` (dávka měnila pouze managed kód),
  `RUNTIME_HOST_VERSION_GUARD_OK 17.202.0`, `RELEASE_FRESH_BINARY_GUARD_OK
  version=17.202.0`, `RELEASE_MANIFEST_FIXTURE_SUITE_PASS total=9 valid=1
  rejected=8`, `COMPACT_INSTALLER_RELEASE_OK compact=44,72MB
  selfContainedBuilt=false` (46 891 990 B). V bráně QualityTests **43/43**
  (`Úspěšné! - Neúspěšné: 0, Celkem: 43`); CoreTests 116/116 změřeno tentýž
  den před bránou vlastním `dotnet test` s TRX.
- Instalace oficiálním Compact `--silent-install` přes běžnou UAC: exit 0,
  SHA256 instalátoru
  `03B74AC56C4CBED174DD2ACF769B5AFD2B4A951D091D90F9CC8554626E61F9DD`
  ověřeno i mimo bránu (`Get-FileHash` sedí na `COMPACT_INSTALLER_SHA256`).
  Read-back tři samostatné skutečnosti: HKLM `17.202.0`,
  `SpankyhoOptimizer.exe` / `SpankyhoOptimizer.Core.dll` (4 932 608 B) /
  `Spanky.RuntimeHost.exe` všechny `17.202.0.0`,
  `Spanky.NativeCore.dll` 1 296 896 B s hash `DB6755A7D3D363CE…D1ADA5D2DBF17C06`
  **beze změny**. Live gate `VERIFIED_CHECKPOINT_DESKTOP_HASH`,
  Source `17.203.0`, jeden desktop instalátor.
- **Chování ověřeno na nasazené binárce, ne jen na výstupu buildu:** elevované
  `C:\Program Files\Spankyho Optimizer\SpankyhoOptimizer.exe
  --crash-dump-smoke` dalo exit 0, tedy zpráva o pádu na reálné instalaci
  skutečně obsahuje text výjimky (při jeho absenci by skončila na 53).
  Po běhu zůstalo 19 reportů (předtím 78), oba dočasné soubory smoke smazala;
  zanechané `SpankyhoOptimizer.RuntimeHost` procesy uzavřeny elevovaným
  `taskkill /F` po jednotlivých PID, konec `zbiva=0`.

## 17.202.0

- **Záznam předání (2. 12. 2026, 21:52):** `17.201.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=260,91s`,
  `RELEASE_PERF_HISTORY_OK version=17.201.0 totalMs=260 908 records=12`,
  `NATIVE_CACHE_HIT` (dávka 164 měnila pouze managed kód),
  `RUNTIME_HOST_VERSION_GUARD_OK 17.201.0`, `RELEASE_FRESH_BINARY_GUARD_OK
  version=17.201.0`,
  `COMPACT_INSTALLER_SHA256 7478FB7E19D9CE8396E4C212517100BFD36FF0DED4BB86D56230C480A8B04EEF`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,72MB selfContainedBuilt=false`
  (46 887 894 B). Instalace oficiálním Compact `--silent-install` přes UAC:
  HKLM `17.201.0`, `SpankyhoOptimizer.Core.dll` `17.201.0.0`, EXE i
  RuntimeHost `17.201.0.0`, `Spanky.NativeCore.dll`
  `DB6755A7D3D363CEA1212F12E7FDCD8C1EA1E8A8675E1FDBD1ADA5D2DBF17C06` /
  1 296 896 B beze změny. V bráně CoreTests **116/116** a QualityTests
  **43/43**; live gate `VERIFIED_CHECKPOINT_DESKTOP_HASH`, jeden desktop
  instalátor.
- **Dávka 165 – zpráva o pádu konečně říká, co spadlo.** Volání
  `CrashDumpService.TryWrite` stojí ve třech `catch` blocích (`App.cs:108`
  WinUI, `App.cs:116` AppDomain, `App.cs:146` Launch), ale výjimku nikdy
  nedostává. Report proto popisuje stroj (pracovní sada, handly, seznam
  sestavení a modulů) a jeho důvod v něm chybí; sekce `Stack:` obsahuje
  `Environment.StackTrace` uvnitř samotného diagnostického kódu, tedy
  volací řetězec reportéru. Důkaz na tomto stroji: 78 souborů v
  `crash-reports` mělo příčinu nedohledatelnou, bylo nutné ji vypátrat z
  `startup.log` podle časových razítek (`Missing --worker-out` 30×,
  „Worker IPC output path must be a direct, unique JSON file" 26×,
  „Balík už Windows nedrží lokálně" 2×). Přidán overload
  `TryWrite(string source, Exception? fault)`, který do reportu zapíše
  sekci `Fault:` s plným `ToString()` (typ, zpráva, zásobník, vnitřní
  výjimky); původní jednoparametrická `TryWrite(string)` zůstává jako
  delegace, aby se veřejná signatura měněná nebyla. Volající předávají
  svou výjimku.
- **Dávka 165 – retenční okno reportů.** Adresář reportů žádné retenční
  okno neměl, takže každé očekávané odmítnutí workeru trvale zanechalo
  soubor ~11 KB. Nový zápis smaže starší záznamy a ponechá nejnovější
  `ReportRetention = 20`; řadí se klesajícím jménem, které začíná
  `yyyyMMdd-HHmmss`, tedy nejnovější první – stejný vzor jako
  `SelfHealingJsonService` (tam `Skip(3)`). Na tomto stroji klesl počet
  souborů z **78 na 19** (uvolněno ~1,03 MB) a po dalším běhu jich zůstává
  19.
- **Dávka 165 – důkaz, že kontrola něco zjistí.** `--crash-dump-smoke`
  už jen netvrdí, že report existuje a má alespoň 4096 B (to plní padding,
  který brána požaduje). Nyní zapíše i report s umělou výjimkou a z
  přečtených bajtů ověří, že obsahuje její text; jinak končí na exitu 53.
  Ověřeno mutací: dočasné předání `null` místo výjimky dalo
  `MUTACE_EXIT=53`, po návratu `OPRAVA_EXIT=0`. Tentýž build potvrdil
  `Počet chyb: 0` a CoreTests **116/116**, QualityTests **43/43**
  (počet `outcome="Passed"` v TRX).
- **Dávka 165 – zamítnuto s důvodem:** `Launch_*` reporty už pro
  `--worker` nevznikají, `Program.RunWorker` si chybu sám zapíše jako
  `EARLY_WORKER_FAILED` do logu a vrací 70; zbylé pocházejí ze sestavení
  před přesunem dispatche do `Program.Main`. Zakládat proto další kanál
  důvodů ke selhání workeru by bylo duplicitní. Živá cesta
  `--worker service-set` bez `--worker-out` posloužila jen jako nezměňující
  sonda (exit 70, zásah do služeb ani registrů žádný).

## 17.201.0

- **Dávka 164 – deník dávek už nepřebije vlastní historii.**
  `TweakBatchHistoryService.ReadInternalAsync` rozlišuje „soubor neexistuje" od
  „soubor existuje, ale nepřečetl jsem ho" a vrací `(Items, Readable)`.
  Předtím jakékoli selhání čtení – zamčený soubor, poškozená deserializace,
  zrušený token – vrátilo prázdný seznam, `AddAsync` ho vyložil jako „zatím žádná
  historie" a `AtomicFileService` nahradil celý soubor jedinou novou dávkou. Na
  tomto stroji to znamenalo ztrátu 24 reálných dávek, tedy i možnost „Vrátit
  dávku". `AddAsync`, `RestoreAsync` i `RestoreItemAsync` teď při nečitelném
  souboru zápis odmítnou a obnovu nezapojí; obnova vrací čitelnou příčinu místo
  mátoucího „Batch nebyl nalezen". Skutečně poškozené JSON se nechává
  karanténovat existujícím `SelfHealingJsonService`, takže zůstává
  `tweak-batches.corrupt-*.json` a deník se dál normálně zapisuje.
- **Živá telemetrie Přehledu se obnoví po přechodné chybě.** Tělo
  `RunLiveMetricsLoopAsync` nemělo ochranný rámec kromě bloku teplot GPU, takže
  jediná výjimka ze sensoru worker ukončila natrvalo: `_liveMetricsCts` zůstal
  nenull a `StartLiveMetricsAfterFirstRenderAsync` se volá pouze jednou
  (`MainWindow.cs:242`). Odběr teď běží uvnitř restartovací smyčky s backoffem
  5–25 s, stropem 5 po sobě jdoucích rychlých pádů a pravidlem, že minutový běh
  se počítá jako zotavení. V produkčních denících pád telemetrie není doložen
  (9 záznamů, všech 9 `cancelled`), jde o previzi.
- Ověřeno: `dotnet build -c Release` pro Core i aplikaci exit 0 za 22,45 s,
  CoreTests **116/116**, QualityTests **43/43** počítáno z TRX.

- **Záznam předání (2. 12. 2026, 20:08):** `17.200.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=260,33s`,
  `RELEASE_PERF_HISTORY_OK version=17.200.0 totalMs=260 326 records=12`,
  `NATIVE_CACHE_HIT` (NativeCore se pro tuto dávku neměnila),
  `RUNTIME_HOST_BUILD_OK 71,68s size=1907,5KB version=17.200.0
  sha256=7122FADF52AC35E36443AEAC57F4B76DC85AAB3268180695B448D6C837CC2C51`,
  `RUNTIME_HOST_VERSION_GUARD_OK 17.200.0`, `RELEASE_FRESH_BINARY_GUARD_OK`,
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK`,
  `COMPACT_INSTALLER_SHA256 24263C81FC557E22410BB443CBF02F96B041C65EE636C350C474F2F66F14DE5E`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,71MB selfContainedBuilt=false`
  (marker udává MiB pod štítkem „MB"; skutečně `46 883 798 B`, tedy
  **stejná velikost jako `17.199.0`**),
  `INSTALLER_ISOLATION_JUNCTION_REJECTED_OK exit=32 targetUntouched=true testOnly=true`,
  `RUNTIME_READY_OK 764ms`, `RELEASE_FULL_SMOKE_OK`. V bráně CoreTests 24/24 a
  QualityTests 43/43; **116/116** nad týž zdrojem změřeno před bránou.
  Vydání nese dávku 159b (životní cesta Debloateru se ptá na rozsah odebrání).
- **Instalace (stojící autorizace):** SHA instalátoru ověřena proti záznamu
  brány, `--silent-install` přes běžnou UAC, exit 0. Read-back:
  `SpankyhoOptimizer.exe` `17.200.0.0` / 274 944 B,
  `SpankyhoOptimizer.Core.dll` `17.200.0.0` / 4 931 072 B / `963F0EE715FE4AE8…`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.200.0.0` / 1 953 280 B s hashem
  `7122FADF…2C51` **shodným s-hashem brány**, HKLM `DisplayVersion 17.200.0`,
  `Spanky.NativeCore.dll` **1 296 896 B** / `DB6755A7D3D363CE…` beze změny.

## 17.200.0

- **Dávka 159b – rozsah odebrání je v Debloateru živý**
  (`src/SpankyhoOptimizer/MainWindow.DebloatActions.cs:97-140`):
  dosud `allUsers` tekl jen do nedosažitelného dialogu (jediný volající
  `ShowInstalledDebloatDialogAsync` posílal `smokeOnly: true`), takže
  `RemovalOptions.RemoveForAllUsers` v `WorkerMutationService.cs:146` se v
  produkci nikdy nepoužil. Životní cesta `RemoveSelectedDebloatAsync` teď po
  potvrzení rizik zobrazí `ShowStyledContentAsync` s comboboxem „Aktuální
  uživatel / Všichni uživatelé", při volbě všech účtů vyžaduje druhé potvrzení a
  teprve pak volá `RunDebloatProgressAsync(chosen, token, allUsers: removeAllUsers)`.
  Text dialogu říká i to, proč je to jiná operace: odebrání všem uživatelům
  nenechává lokální staging, vrátit jde jen přes Store.
- **Žádná nová API plocha:** měněné metody jsou `private`, ledger zůstává na
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=610 added=134 entries=6083`.
  CoreTests **116/116**, QualityTests **43/43**, `build-test.ps1` „Počet chyb: 0"
  (jediné `CS0162` zase jen ve `SpankyDevCache` XAML dočasném souboru).
- **Co záměrně ověřené není:** živé kliknutí na novou volbu rozsahu. Cesta k ní
  vyžaduje zaškrtnutou řádku, což přepisuje uložené výjimky v
  `debloat-keep.txt`, a pokračování by odebralo reálný Appx balík – oboje je
  zákaz. Ověřeno tedy kompilací, cílenými testy a `--section-smoke`, které
  sekci Debloater postaví a hotové tlačítko nasadí.

- **Dávka 159a – dohled nad úklidem (jen čtení, 2. 12.):** inventura 585
  sledovaných assetů našla 44 „bez reference" (2 604 973 B), což jsou
  **falešní kandidáti** – `SpankyhoOptimizer.csproj:90` zahrnuje
  `Assets\Tools\CursorsCommunity\**\*` a
  `CursorCommunityPackService.cs:57` adresář balíčků enumeruje za běhu, tedy
  název `.cur` se v kódu vůbec neobjeví. Nic se nemazalo; `LICENSES/*.txt`
  zůstávají kvůli licencím komunitních sad. Nebalené zbývají jen dva
  design-mockup SVG v `docs/` (22,4 kB).
- **Ověřena nedosažitelná větev Debloateru:** `ShowInstalledDebloatDialogAsync`
  má jediného volajícího a ten předává `smokeOnly: true`
  (`MainWindow.DebloatActions.cs:227`), takže vše za smoke blokem – potvrzovací
  dialogy, `EnsureRecentRestorePointAsync` i
  `RunDebloatProgressAsync(..., allUsers)` – se v produkci neprovede. Živá cesta
  `MainWindow.DebloatActions.cs:118` volá vždy `allUsers: false`, tedy
  `RemovalOptions.RemoveForAllUsers` (`WorkerMutationService.cs:146`) se nikdy
  nepoužije. Rozhodnutí (nabízet rozsah všem uživatelům, nebo plumbing odstranit)
  zůstává na zadavateli; bez živého testování Appx se ověřit nedá.
- **Živě změřeno na instalované `17.199.0`:** 70 čerstvých řádků deníku,
  **0× `[ERR]`, 0× `[WARN]`**; po minimalizaci 90 s pracovní sada **16,42 MiB**
  a **281,2 ms** CPU (0,31 % jednoho jádra). Appka i oba hosté po měření
  uzavřeny, zbývá 0 procesů.

- **Záznam předání (2. 12. 2026, 19:41):** `17.199.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=254,63s`,
  `RELEASE_PERF_HISTORY_OK version=17.199.0 totalMs=254 633 records=12`,
  `NATIVE_CACHE_HIT` (NativeCore DLL se pro čistě deleční úklid neměnila),
  `RUNTIME_HOST_BUILD_OK 60,29s size=1907,5KB version=17.199.0
  sha256=BC382AD9E5B8E6B5ADF72F593C73C9578969794427E3AA32A6E3B4F067227EF3`,
  `RUNTIME_HOST_VERSION_GUARD_OK 17.199.0`, `RELEASE_FRESH_BINARY_GUARD_OK`,
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK`,
  `COMPACT_INSTALLER_SHA256 1494F5BF8A0BA048939F3D414877EC06CB4BCEF3CFE3900625BE4FC8E6AC8E9B`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,71MB selfContainedBuilt=false`
  (marker udává MiB pod štítkem „MB"; skutečně `46 883 798 B`, tedy oproti
  `17.198.0` **−4 096 B**),
  `INSTALLER_ISOLATION_JUNCTION_REJECTED_OK exit=32 targetUntouched=true testOnly=true`,
  `RUNTIME_READY_OK 726ms`, `RELEASE_FULL_SMOKE_OK elapsed=14,89s`. V bráně
  CoreTests 24/24 a QualityTests 43/43; zbývajících **92/92** power-plan
  regresí změřeno zvlášť před bránou, tedy **116/116**.
  Vydání nese dávku 159 (devět mrtvých typů Core, −384 řádků / 13 312 B).
- **Instalace (stojící autorizace):** SHA instalátoru ověřena proti záznamu
  brány i proti `LAST_RELEASE_CHECKPOINT.json`, `--silent-install` přes běžnou
  UAC, exit 0. Read-back: `SpankyhoOptimizer.exe` `17.199.0.0` / 274 944 B,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.199.0.0` / 1 953 280 B s hashem
  `BC382AD9…7EF3` **shodným s-hashem brány**, `SpankyhoOptimizer.Core.dll`
  `17.199.0.0` / 4 931 072 B / `059557335FD4E558…CFEACBE3`,
  `Spanky.NativeCore.dll` **1 296 896 B** / `DB6755A7D3D363CE…` beze změny,
  HKLM `DisplayVersion 17.199.0`.

## 17.199.0

- **Dávka 159 – vyčištěný mrtvý kód Core (`src/SpankyhoOptimizer/Services/`):**
  sken 817 deklarovaných typů nad `git ls-files` (žádný výskyt názvu mimo
  vlastní deklaraci, ani ve vlastním souboru) dal devět typů s nulovým uživatelem.
  Odebráno 7 souborů a 2 vnořené deklarace: `AiFanBiasPolicy` (stejný
  výpočet biasu drží Rust), `AiSmartLearningPolicy`, `AiToolCacheService`,
  `BackgroundWorkSchedulerService` + `BackgroundWorkSnapshot`,
  `FanPlatformHealthService` + `FanPlatformHealth`, `RealtimeReconnectPolicy`,
  `RuntimeHostStartupPolicy` (živou náhradu drží
  `RuntimeHostNativeSessionPolicy.cs:33`) a `CursorSkin` (vlastní `Skins`
  bylo staženo dřív). Celkem **−384 řádků / 13 312 B**, z toho čtyři
  stopnuté legacy testy `tools/CoreTests/*Tests.cs`, které nejsou v
  devítisouborovém allowlistu `CoreTests.csproj`, tedy se nikdy nekompilovaly.
- **Dvě věci záměrně zůstávají, protože mrtvé nejsou:**
  `LauncherGamingModeService` (název je kontrakt s
  `native/Spanky.NativeCore/src/launcher_names.rs`) a
  `Microsoft.Web.WebView2` v app csproj (pinuje verzi, kterou jinak
  `Microsoft.WindowsAppSDK.WinUI@2.3.6` stáhne jako 1.0.3719.77).
  `cargo shear` je na obou crates čistý a `IDE0005` nenašel jedinou
  zbytečnou `using` directive (0 ze 194 souborů).
- **Důkazy:** `API_COMPAT_OK unreviewed=0 reviewedRetirements=610 added=134
  entries=6083` (ledger `quality-reviewed-api-retirements.txt` +89 řádků
  přesně z baseline), CoreTests **116/116**, QualityTests **43/43**,
  `Počet chyb: 0`.
- **Vydáno a nainstalováno: `17.198.0`** (dávka 158). Brána
  `RELEASE_OK total=206,36s`,
  `RELEASE_PERF_HISTORY_OK version=17.198.0 totalMs=206 355 records=12`,
  `NATIVE_CACHE_HIT` (NativeCore `Spanky.NativeCore.dll` beze změny,
  1 296 896 B), `RUNTIME_HOST_BUILD_OK 49,61s size=1907,5KB
  version=17.198.0 sha256=78441CEFBD987E5CF7A8485B824A06C3E0873E2920EACCE4CAAE2F2D1443DCFA`,
  `RUNTIME_HOST_VERSION_GUARD_OK`, `RELEASE_FRESH_BINARY_GUARD_OK version=17.198.0`,
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK`,
  `INSTALLER_ISOLATION_JUNCTION_REJECTED_OK exit=32 targetUntouched=true testOnly=true`,
  `RUNTIME_READY_OK 640ms`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_END_TO_END elapsed=249,35s`. V bráně CoreTests **24/24** a
  QualityTests **43/43**; zbývajících **92/92** power-plan regresí změřeno
  zvlášť (178 ms) ⇒ celkem **116/116** a **43/43**.
- **Instalace:** `COMPACT_INSTALLER_SHA256
  E75E2E95009DB4EB7C6F092BFF9EA5B9B66AE415CE2B73B82C4377E6EFA6777F`,
  soubor **46 887 894 B** (44,72 MiB; štítek „MB“ v
  `COMPACT_INSTALLER_RELEASE_OK compact=44,72MB` znamená MiB),
  `--silent-install` přes běžnou UAC, `INSTALL_EXIT=0`. Read-back:
  `SpankyhoOptimizer.exe` `17.198.0.0` / `17.198.0+9bb397b` (274 944 B),
  `SpankyhoOptimizer.RuntimeHost.exe` `17.198.0.0` (1 953 280 B,
  SHA256 `78441CEF…DCFA` ≡ hash z brány ⇒ Rust oprava je skutečně
  nainstalovaná), HKLM `DisplayVersion=17.198.0`.
- **Živé ověření opravy Defenderu na instalované `17.198.0`:** elevovaný
  `multi-section-benchmark.ps1 -SectionsCsv Defender,Přehled -Cycles 5
  -PauseMs 105` dal `actions=10 actionsCompleted=10 uiaLostActions=0
  lostSections={}` a **`defender failed` před 49 / po 49**, tedy nula nových
  odmítnutí. Stejný harness na `17.197.0` přidal **+3** (4 → 4 návštěvy).
- **Důvod odmítnutí obnovy se zatím neobjevil:** poslední
  „shutdown nemůže bezpečně obnovit vlastněné prostředky“ je z 15:09,
  tedy z `17.197.0` před instalací. Po `17.198.0` žádné odmítnutí nenastalo;
  až nastane, deník už ponese konkrétní příčinu místo obecné věty.

## 17.198.0

- **Dávka 158a – sekce Defender se při návratu vůbec nevykreslila
  (`src/SpankyhoOptimizer/MainWindow.Defender.cs`):**
  `AttachDefenderStaticShell` volal `ContentStack.Children.Add` přímo na dva
  cachované prvky (`_defenderStaticHero`, `_defenderStaticStatus`). WinUI
  stále počítá předchozího vlastníka (dočasný `StackPanel` z předchozí
  návštěvy), takže `UIElementCollection.Add` hodil
  `COMException 0x800F1000` („Nebyly nalezeny žádné nainstalované součásti“)
  a výjimka ukončila `BuildDefenderPageAsync` – uživatel viděl prázdnou
  sekci. V `navigation.log` je 93 takových stacků od 2026-11-13 do
  2026-12-02 15:49, v `crash-fingerprints.json` `navigation/defender` 40×.
  Odklizená cesta ve stejném souboru (`Defender.cs:70-72`) už přes
  `TryAddToPanel` šla; cached větev ji obcházela.
- **Oprava:** oba prvky procházejí `AttachCachedElement`, tedy
  uvolněním známých vlastníků a `catch` kolem `Add` (stejný vzorek jako
  dávky 134–136). Měřeno cíleně, elevovaným
  `tools/NavigationMemoryBench/multi-section-benchmark.ps1`
  (`-SectionsCsv Defender,Přehled -Cycles 4 -PauseMs 105`):
  nainstalovaná `17.197.0` **+3× `defender failed`** (46 → 49),
  opravený build **+0×** (49 → 49), oba běhy `actions=8 actionsCompleted=8
  uiaLostActions=0 lostSections={}`.
- **Dávka 158b – shutdown hlásil výsledek bez důvodu
  (`native/Spanky.RuntimeHost/src/ai_system.rs`):** při
  `journal_error`, `abi_error` nebo `write_faulted` vrátil
  `shutdown()` jen obecnou větu „shutdown nemůže bezpečně obnovit vlastněné
  prostředky“ a konkrétní příčinu zahodil, přestože ji v tu chvíli znal a
  v `tick()` ukladá do `LastError`. Deník tak 14× i 2. 12. psal
  nevyjasnitelné odmítnutí obnovy. Zpráva nyní nese příčinu
  (`deník: …` / `ABI: …` / `trvalý ownership zápis selhal`); text nikde
  mimo Rust neslouží jako klíč.
- **Zavřeno měřením, ne opraveno:** `AttachCachedElement` (58×) a
  `AddElementToSubHost` (14×) házely stejnou výjimku jen 1. 12. do 18:09,
  resp. 19:32 – od davků 134–136 mají 0 výskytů.
  `EARLY_WORKER_FAILED` s `FormatException` (invalid Base-64,
  `WorkerPayloads.cs:50`) 4× dnes 11:41–11:47 přišel z ručního
  `--worker-arg`, ne z aplikace: oba odesílaté
  (`CatalogService.cs:210`, `DebloatService.cs:43`) kódují
  `WorkerPayloads.Encode`.

- **Dávka 157 – kontrakt trvalých JSON souborů mezi C# a Rustem
  (`native/Spanky.RuntimeHost/src/{ai_system_types,adaptive_power_types,ai_smart,fan_health,hardware_bridge,smoothness}.rs`):**
  Rust host od portu neuměl přečíst deník `ai-system-runtime-items.json`.
  Strojový důkaz je `ai-system-runtime-health.json` →
  `LastError = expected value at line 1 column 1259` (psáno hostem
  2. 12. 00:09 UTC). Selhání načtení nastaví `journal_error`, a `shutdown()`
  pak **odmítne `restore_all_owned`** – tedy obnovu toho, co engine na
  Windows drží.
- **Příčina 1 – enum:** `AiOptionalFeatureUsage` měl odvozené
  `Deserialize`/`Serialize`, takže očekával a psal jméno (`"InUse"`), kdežto
  `System.Text.Json` bez `JsonStringEnumConverter` ukládá číslo
  (`"FeatureObservedUsage":0`). Ověřeno na skutečném stroji: 150 z 150
  řádků má číslo. Vlastní `Deserialize` nyní přijímá oba tvary a
  `Serialize` píše výhradně číslo, aby i příští četba na C# straně prošla.
- **Příčina 2 – tichá ztráta dat (závažnější):** `rename_all = "PascalCase"`
  z `…_mib` udělá `…Mib`, kdežto managed writer píše `…MiB`, a
  `System.Text.Json` porovnává jména case-sensitively. Osm RAM polí
  (`BaselineAvailableRamMiB`, `VerificationMemoryTotalMiB`,
  `VerificationMemoryMinMiB`, `VerificationMemoryMaxMiB`,
  `CandidateAvailableRamMiB`, `CandidateMemoryMinMiB`,
  `CandidateMemoryMaxMiB`, `LastVerifiedAvailableRamBenefitMiB`)
  a `LatestMeasuredAvailableRamBenefitMiB` ve health se tedy **načetla jako
  nic** a první zápis hosta by je z deníku smazal. Pole mají explicitní
  `#[serde(rename)]`; sonda nad reálným deníkem dala
  `rows=150 mib_values=150 file_keys=50 out_keys=50`, tedy žádný ztracený
  klíč ani hodnota.
- **Příčina 3 – řádek `device`:** `AiWriteAheadSerializationPolicy.cs`
  pouští `service`/`task`/`driver`/`device` a `LoadItems` device řádky
  přeskočí. Rust je buď zahodil s chybou celého deníku, nebo by je bral
  jako vlastnictví. `load_items` je nyní filtruje stejně jako C#.
- **Mechanický audit celé třídy (15 Rust structů, 247 klíčů):** úplně stejný
  rozpis psaní jednotek zbýval už jen v pěti souborech, opraveno
  celkem 19 klíčů – `ClockMHz` a šest `…WorkingSetMiB`
  (`adaptive-power-runtime.json`, 48 klíčů na obou stranách),
  `AvgClockMHz` ve dvou structech `ai_smart.rs` (jejich vlastní
  `BaselineVisitor` přitom `AvgClockMHz` čte, jen ho odvozený zápis
  psal jinak), `EffectiveClockMHz` ve `fan_health.rs` a
  `hardware_bridge.rs`, `FreeRamGiB` ve `smoothness.rs`.
  Živý důkaz před opravou: `fan-agent-health.json`
  `EffectiveClockMhz=327`, `ai-system-smoothness.json` `FreeRamGib=3,0`,
  `adaptive-power-runtime.json` `ClockMhz=327`,
  `SearchIndexerWorkingSetMib=39,61` – hodnoty na disku, které
  managed strana s case-sensitivním čtením nikdy neviděla.
- **Bez nového ABI:** měněná je jen binárka `Spanky.RuntimeHost`,
  `Spanky.NativeCore.dll` zůstává `DB6755A7D3D363CE…` / 1 296 896 B.
  Testy: `usage_accepts_legacy_numbers_and_names`,
  `usage_round_trips_in_the_managed_number_form`,
  `ram_fields_keep_the_managed_mib_spelling`,
  `snapshot_keeps_the_managed_unit_spelling`,
  `model_clock_key_matches_its_own_deserializer` (5/5), `cargo clippy`
  nepřidal žádný warning za touto změnou, `cargo fmt -- --check` čistý.
- **Uzavřené zjištění o přežívajících hostech:** dva
  `SpankyhoOptimizer.RuntimeHost.exe` po zavření appky **nejsou únik** –
  startuje je plánovač úloh (`--fan-agent` / `--ai-agent` LogonTrigger s
  `IgnoreNew`, `--hardware-telemetry-bridge` BootTrigger pod SYSTEM),
  což je záměrný headless režim. Job object se nepřidává, zabíjel by
  právě tyto agenty a kolidoval by s `RestartOnJobFailure` 3×/min.

- **Záznam předání (2. 12. 2026, 16:21):** `17.197.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=171,14s`,
  `RELEASE_PERF_HISTORY_OK version=17.197.0 totalMs=171 144 records=12`,
  `NATIVE_CACHE_HIT` (NativeCore DLL se pro tuto dávku neměnila),
  `RUNTIME_HOST_BUILD_OK 37,76s size=1907,5KB version=17.197.0
  sha256=9AE9ECD62C6D9DB0C58BDD1F897226A42DD74BF3AF133F7B749AC8D6FC48CAEE`,
  `RUNTIME_HOST_VERSION_GUARD_OK 17.197.0`, `RELEASE_FRESH_BINARY_GUARD_OK`,
  `COMPACT_INSTALLER_SHA256 13E78709CCB16D64FD79F79C1AD29D2E2B62AA2D71AD94B8E201084AB120B6C9`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,72MB` (marker udává MiB pod štítkem
  „MB"; skutečně `46 887 894 B`, tedy oproti `17.196.0` **přísunek +4 096 B**),
  `COMPACT_BUNDLE_REJECT_PASS` ×2 + `COMPACT_BUNDLE_INTEGRITY_FIXTURE_SUITE_PASS valid=1 invalid=2`,
  `INSTALLER_ISOLATION_JUNCTION_REJECTED_OK exit=32 targetUntouched=true testOnly=true`,
  `RUNTIME_READY_OK 681ms`, `RELEASE_FULL_SMOKE_OK` (12,5 s). V bráně
  CoreTests 24/24 a QualityTests 43/43; zbývajících **92/92** power-plan
  regresí změřeno zvlášť (`--filter` na třech třídách), tedy **116/116**.
  Vydání nese dávku 157 (kontrakt trvalých JSON).
- **Instalace (stojící autorizace):** SHA instalátoru ověřena proti záznamu
  brány i proti `LAST_RELEASE_CHECKPOINT.json`, `--silent-install` přes běžnou
  UAC, `INSTALL_EXIT=0`. Read-back: `SpankyhoOptimizer.exe` `17.197.0.0` /
  274 944 B, `SpankyhoOptimizer.RuntimeHost.exe` `17.197.0.0` / 1 953 280 B s
  hashem `9AE9ECD6…CAEE` **shodným s-hashem brány** (teda v balíčku je
  skutečně opravený host), `SpankyhoOptimizer.Core.dll` `17.197.0.0`,
  `Spanky.NativeCore.dll` **1 296 896 B** / `DB6755A7D3D363CE…` beze změny,
  HKLM `DisplayVersion 17.197.0`, 811 souborů / 149 372 545 B.
- **Živý důkaz opravy na instalované `17.197.0`:** `fan-agent-health.json`
  nese `Version 17.197.0` a `EffectiveClockMHz=228,0` (dříve `…Mhz=327`),
  `adaptive-power-runtime.json` `ClockMHz=251,0`,
  `SearchIndexerWorkingSetMiB=41,51`, `SearchProtocolHostWorkingSetMiB=20,49`,
  `SearchFilterHostWorkingSetMiB=12,2` (dříve `…Mib`, tedy pro C# nečitelné),
  `ai-smart-model.json` `AvgClockMHz=2735,0`, `ai-system-smoothness.json`
  `FreeRamGiB=2,35` a `ai-system-runtime-health.json` už nehlásí
  `expected value at line 1 column 1259`. Ověřeno i obráceně, že žádná strana
  nepoškozuje klíč druhé: `FanAgentHealth` 25↔25,
  `HardwareTelemetryBridgeSnapshot` 13↔13, `AiSystemSmoothnessHealth` 13↔13,
  `AiSmartRuntimeModel` 8↔8, `AiSmartWorkloadBaseline` 7↔7,
  `AdaptivePowerRuntimeStatus` 48↔48.

- **Záznam předání (2. 12. 2026, 15:47):** `17.196.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=190,27s`,
  `RELEASE_PERF_HISTORY_OK version=17.196.0 totalMs=190 271 records=12`,
  `NATIVE_CACHE_HIT` (do vydání šla commitnutá fat-LTO DLL),
  `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `RELEASE_WINMD_PAYLOAD_TRIM removed=25 bytes=2363320`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_UI_SMOKE_BUNDLE_OK`,
  `RELEASE_FULL_SMOKE_OK`, `INSTALLER_FIXTURE_CLEANUP removed=True files=0`.
  Vydání nese dávku 156 (fat LTO).
- **Instalace (stojící autorizace):** SHA
  `1FEA5CDE6DD33C1C2115A48C2B215E673E69D15D18AEFCD67E0E0729CE84A119`
  ověřeno proti záznamu brány, `--silent-install` přes běžnou UAC.
  Read-back: `SpankyhoOptimizer.exe` `17.196.0.0` / 274 944 B,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.196.0.0` / 1 951 744 B,
  `Spanky.NativeCore.dll` **1 296 896 B** / `DB6755A7D3D363CE…`,
  HKLM `DisplayVersion 17.196.0`, 811 souborů / **149 365 427 B**
  (−34 544 B proti `17.195.0`), 73 DLL, 0 `.winmd`. Kompaktní instalátor
  46 883 798 B proti 46 904 278 B, tedy **−20 480 B**.
- **Živý důkaz na instalované `17.196.0`**
  (`tools/NavigationMemoryBench/multi-section-benchmark.ps1`, elevovaně,
  12 cyklů × 20 sekcí, `pauseMs=105`): `actions=240 completed=240
  uiaLost=0 lostSections= stale=0 settle=0`, pracovní sada 299,91 → 345,02 MiB,
  privátní 220,06 → 257,72 MiB, `processCpuMs=13468,8` proti `wallMs=27040`.
  Klidový ocas po minimalizaci: WS klesla na **17,88 MiB**
  (`idleCpuMs=218,75` za 90 s), první obnovení sekce `wallMs=7`.
  Fat LTO tedy nic neztratila – UI chování i útlum pracovní sady sedí.

## 17.196.0

- **Dávka 156 – fat LTO v obou Rust cratech (`native/Spanky.NativeCore/Cargo.toml`,
  `native/Spanky.RuntimeHost/Cargo.toml`):** oba profily měly `lto = "thin"`.
  Přepnutím na `fat` přes `CARGO_PROFILE_RELEASE_LTO` (bez zásahu do repozitáře)
  jsem změřil velikost i výkon: `spanky_native_core.dll`
  1 316 864 → **1 296 896 B** (−19 968 B, −1,52 %) a host binárka
  1 978 368 → **1 948 672 B** (−29 696 B, −1,50 %).
- **CPU a alokace zůstaly stejné:** čtyři střídavá měření
  `devtools/probe-activity-process-ranking-native.ps1 -Rounds 4000 -Repeats 5`
  dala `capture30DirectMedianMs` 1,702 / 1,695 ms pro thin proti 1,722 / 1,692 ms
  pro fat a `capture30OldRankMedianMs` 17,776 / 18,166 proti 17,764 / 17,735 ms;
  alokační počty jsou identické (`directAllocB=2976040`, `oldRankAllocB=8864040`).
- **Bez ztráty ABI:** `dumpbin /exports` ukazuje se starou DLL **shodných
  487 exportů**; paritní sondy běží nad novou DLL bez jediného rozdílu –
  `AI_SCHEDULER_EVIDENCE_NATIVE_OK comparisons=55513 diffs=0`,
  `CANDIDATE_QUERY_ABI_OK cases=16 mismatches=0`,
  `FAN_CURVE_NATIVE_OK curveCases=65536 curveDiffs=0 targetCases=6080 targetDiffs=0`,
  `AI_WORKLOAD_FORECAST_NATIVE_OK addsCompared=330108 queriesCompared=330108 diffs=0`.
  `panic = "unwind"` jsem ponechal – `abort` by z nativní paniky udělal smrt
  procesu místo `-1` sentinelu, a `codegen-units = 1` už nastavené bylo.
- **Záznam předání (2. 12. 2026, 15:31):** `17.195.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=173,22s`, `RELEASE_END_TO_END elapsed=209,13s`,
  `RELEASE_PERF_HISTORY_OK version=17.195.0 totalMs=173 224 records=12`,
  `NATIVE_CACHE_HIT`, `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `COMPACT_INSTALLER_SHA256
  86E014AA57FD5BB1851BA4C4F0E0B6EC64D6D3C44050A7BEDDCAAFF6EECE459F`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_UI_SMOKE_BUNDLE_OK`,
  `RELEASE_FULL_SMOKE_OK`, `INSTALLER_FIXTURE_CLEANUP removed=True files=0`.
  Vydání nese dávku 155 (prořezání nedosažitelných staging kopií hosta).
- **Instalace (stojící autorizace):** SHA ověřeno proti záznamu brány,
  `--silent-install` přes běžnou UAC, `INSTALL_EXIT=0`. Read-back:
  `SpankyhoOptimizer.exe` i `SpankyhoOptimizer.RuntimeHost.exe` `17.195.0.0`,
  HKLM `DisplayVersion 17.195.0`, `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF…` beze změny, 811 souborů / 149 399 971 B, 73 DLL, 0 `.winmd`.
- **Živý důkaz úklidu (dávka 155):** start instalované appky vypsal
  `STAGE_CLEANUP runtimeHostStagesPruned=32
  runtimeHostStagesBytes=1458534088 runtimeHostStagesKept=0
  current=17.195.0 elapsedMs=298`; `%LOCALAPPDATA%\SpankyhoOptimizer\RuntimeHost`
  je od té doby prázdný (0 adresářů / 0 souborů) – uvolněno **1,36 GB** za
  298 ms, mimo první kreslení.

## 17.195.0

- **Dávka 155 – prořezání nedosažitelných staging kopií runtime hosta
  (`Services/DataRootCleanupService.cs`, `Services/RuntimeHostStagePath.cs`,
  `Services/FanProfileService.cs`, `App.cs`):** starší buildy si odkládaly
  kompletní self-contained hosta do
  `%LOCALAPPDATA%\SpankyhoOptimizer\RuntimeHost\<verze>`. Dnes už nic tyto
  adresáře nevytváří a `FanProfileService.ResolveRuntimeHostPath()` hledá
  **vždy jen verzi běžícího assembly**, takže žádná jiná položka se nedá
  spustit. Živý stroj k 2. 12. 2026: **32 adresářů / 1 695 souborů /
  1 458 534 088 B (1,36 GB)**, z toho verze běžící appky `17.195.0` vůbec
  neexistuje. `PruneRuntimeHostStages(root, currentVersion)` maží jen adresáře
  mimo tuto verzi, přeskočí reparse point a host, jehož soubory drží běžící
  proces (zámazek), kořen nikdy nesmaže. Verze je jedná autorita
  `RuntimeHostStagePath.CurrentVersion`, aby úklid a spouštěč nemohly rozejít.
  Úklid běží odloženě mimo první kreslení. Produkční smoke
  `--data-root-cleanup-safety-smoke` (exit 0) nově dokazuje i to, že aktuální
  staging zůstává i s obsahem, druhý průchod nemá co mazat a chybějící kořen
  nic nedělá: marker `rootRecursiveDeletes=0 … stagedRuntimeHostsPruned=true
  currentStagePreserved=true`. CoreTests **116/116**, QualityTests **43/43**,
  native DLL beze změny (dávka je jen C#).

- **Záznam předání (2. 12. 2026, 15:24):** `17.194.0` prošlo plnou striktní
  bránou – `RELEASE_OK total=173,77s`,
  `RELEASE_PERF_HISTORY_OK version=17.194.0 totalMs=173 766 records=12`,
  `NATIVE_CACHE_HIT`, `COMPACT_INSTALLER_SHA256
  1A620E2A0D30BF652F4362BB63EDD281E172F83B437CA27B7F67C38080ED8697`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_UI_SMOKE_BUNDLE_OK`, `RELEASE_FULL_SMOKE_OK`,
  `CRITICAL_LEAK_RELEASE_SMOKE_OK`. Vydání nese dávku 154 (prořezání
  nedosažitelné legacy upstream cache, 60,85 MB pryč).
- **Instalace (stojící autorizace):** SHA ověřeno proti záznamu brány,
  `--silent-install` přes běžnou UAC, `INSTALL_EXIT=0`. Read-back:
  `SpankyhoOptimizer.exe` i `SpankyhoOptimizer.RuntimeHost.exe`
  `17.194.0.0`, HKLM `DisplayVersion 17.194.0`,
  `Spanky.NativeCore.dll` `1 316 864 B` / `8870B1BF…` – beze změny,
  dávka je jen C#. 811 souborů / 149 394 697 B.
- **Oprava formátování zdroje pro `17.195.0` (`App.cs:451`):** předchozí edit
  sloučil otevírací složenou závorku `AcquireSingleInstanceWithHandoffAsync()`
  do jednoho řádku. Chování se nemění; náprava zařazena až po vydání
  `17.194.0`, aby certifikovaný hash odpovídal zdroji, který byl nainstalován.

## 17.194.0

- **Záznam předání (2. 12. 2026, 14:52):** `17.193.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=176,88s`,
  `RELEASE_END_TO_END elapsed=214,09s`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `RELEASE_WINMD_PAYLOAD_TRIM removed=25 bytes=2363320`,
  `RELEASE_UI_SMOKE_BUNDLE_OK`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,73MB`; v bráně CoreTests 24/24 a
  QualityTests 43/43, před bránou změřeno zvlášť **116/116** a **43/43**.
  Instalátor `81C6E37244D4573156D0390C4F86B9CC90F1043ED395ED55339F210EEAA7BACD`
  nainstalován `--silent-install` přes běžnou UAC s `INSTALL_EXIT=0`; read-back
  EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.193.0.0`, HKLM
  `DisplayVersion 17.193.0`, **73 DLL**, **0 souborů `.winmd`**,
  149 386 716 B.
- **Effect dávek 149–152 zůstává disk:** instalátor 47,93 → **44,73 MB**
  (−3,20 MB) a 87 → 73 managed DLL, ale odebraná sestavení, bitmapy ani
  metadata se v živé cestě nenahrávala, takže o RAM ani CPU se tehdy tvrdit
  nedalo. Dávka 153 to mění – na instalované appce se po minimalizaci v klidu
  objevil `WORKING_SET_BACKGROUND_TRIM beforeMiB=218,5 afterMiB=0,2
  freedMiB=218,3` a pracovní sada klesla na **57,0 MiB** (po šesti minutách
  76,2, po obnovení okna 94,0) oproti **215–222 MiB** před změnou.
  `IsHungAppWindow` bylo celou dobu `False`, okno šlo obnovit. Přesné znění:
  jde o vrácené residentní stránky, privátní rezerva zůstala
  145,8–147,3 MiB a stránky se po návratu dopočítají; žádné tvrzení o úspoře
  CPU ani rezervy.
- **Dávka 154 – nedosažitelná legacy upstream cache konečně zmenšena:** klon
  upstream zdrojů se přesunul do `%LOCALAPPDATA%`, ale
  `ProgramData\SpankyhoOptimizer\UpstreamSources` zůstal celý – 91,8 MB.
  `UpstreamSourceUpdateService` čte vždy nejdřív současný kořen a na legacy jen
  když tam daná relativní cesta chybí (`:143`, `:464`), takže zdvojené soubory
  už nemohou být nikdy přečteny. `DataRootCleanupService.PruneUnreachableUpstreamCache()`
  maží právě je a pak nejnižší prázdné adresáře – nikdy rekurzivně, nikdy
  soubor bez dvojníka, reparse point přeskočí. Živě: 2 502 souborů /
  96 228 074 B → 164 souborů / 32 418 850 B, uvolněno **63 809 224 B**,
  smazáno 2 338 souborů a 577 adresářů, 164 dosud dosažitelných souborů
  (revize `previous\`) zachováno, `elapsedMs=705` – úklid běží odloženě za
  prvním kreslením. Ověřeno `--data-root-cleanup-safety-smoke` (exit 0,
  `unreachableDupesPruned=true reachableLegacyFilesPreserved=1`, druhý průchod
  idempotentní), CoreTests 116/116, QualityTests 43/43,
  `Spanky.NativeCore.dll` beze změny.
- **Dávka 154 – ověření pozadí `17.193.0` měřením:** 90 vzorků po 5 s s
  minimalizovaným oknem. Útlum nastartoval 45 s po minimalizaci
  (213,4 → 38,8 MiB), pak se pracovní sada ustálila na 80,5 MiB a privátní
  rezerva zůstala 148–151 MiB. V pozadí 12,3 ms CPU na sekundu (≈1,2 % jednoho
  jádra), maximum 46,8 ms/s; za 445 s 59 → 40 vláken a 1 527 → 1 457 handlů.
  Jde o požadovanou práci AI enginu, proto se žádný další pozastavovač
  nezavádí.

## 17.193.0

- **Záznam předání (2. 12. 2026, 13:52):** `17.192.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=182,69s`,
  `RELEASE_END_TO_END elapsed=220,05s`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `RELEASE_WINMD_PAYLOAD_TRIM removed=25 bytes=2363320`,
  `RELEASE_UI_SMOKE_BUNDLE_OK`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=44,74MB`; v bráně CoreTests 24/24 a
  QualityTests 43/43, před bránou změřeno zvlášť **116/116** a **43/43**.
  Instalátor `D65102F55C2949997A5F677F8594B2B5A843AC68FADA1D5041A03A73D014AB54`
  nainstalován `--silent-install` přes běžnou UAC s `INSTALL_EXIT=0`; read-back
  EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.192.0.0`, HKLM
  `DisplayVersion 17.192.0`, **73 DLL**, **0 souborů `.winmd`** a
  149 383 900 B celkem v `C:\Program Files\Spankyho Optimizer` (předtím
  151 744 765 B). Protože brána pouští `--release-ui-smoke` z rozbaleného
  balíčku, ověřuje ořez metadat sama; navíc jsme smoke zopakovali na
  nainstalované appce – `exit=0 ms=25785` a
  `RELEASE_UI_SMOKE_BUNDLE_OK count=32`, tedy beze změny chování i mimo build
  strom. Instalátor klesl z 45,37 na **44,74 MB**; od `17.188.0` (47,93 MB)
  jsou to čtyři dávky a **−3,19 MB** na disku. O RAM ani CPU se nic netvrdí –
  metadata se v živé cestě nikdy nenahrávala.
- **Dávka 153 – útlum pracovní sady se konečně setká s reálnou klidovou
  hodnotou:** brána `BackgroundTrimMinWorkingSetBytes` stála na 256 MiB, ale
  nainstalovaná `17.192.0` drží v klidu **215–222 MiB** pracovní sady.
  Počítači `System.Runtime` (291 vzorků) ukázaly, že správaná hromada je jen
  **5,6 MiB** a GC rezervuje **15,9 MiB** – zbytek je nativní vrstva WinUI,
  privátní paměť drží ~148 MiB. Deník `optimizer.log` z dneška dokládá, že
  útlum dosud běžel pouze po navigaci (`beforeMiB=258,9`, `312,2`), nikdy v
  klidu, tedy práh nikdy nesplnil svůj účel.
- **Práh snížen na 192 MiB** (pod naměřenou planinu). Kontrola podlahy v
  `RunIdleCacheTrimSmoke` se přesunula z 192 na 160 MiB, aby zůstala pod
  prahem; žádný nový test ani diagnostika do UI nepřibyla.
- **Změřeno na Release sestavě, ne odhadováno:** po minimalizaci v klidu
  `WORKING_SET_BACKGROUND_TRIM beforeMiB=215,3 afterMiB=0,2 freedMiB=215,1`,
  pracovní sada 214,9 → **56,9 MiB**, po šesti minutách 74,3 MiB, po
  obnovení okna 87,8 MiB. `IsHungAppWindow` bylo po celou dobu `False`.
  Privátní paměť se nezmenšila (147,6–148,5 MiB): vrací se pouze residentní
  stránky, které se při dalším použití dopočítají. Žádné tvrzení o úspoře
  CPU ani rezervy.

## 17.192.0

- **Záznam předání (2. 12. 2026, 13:31):** `17.191.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=176,92s`,
  `RELEASE_END_TO_END elapsed=213,73s`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=45,37MB`; v bráně CoreTests 24/24 a
  QualityTests 43/43, před bránou změřeno zvlášť **116/116** a **43/43**.
  Instalátor `36E63445D4B566684B440BCC209741D013FB9814F524943E2A979BF4CDEDF825`
  nainstalován `--silent-install` přes běžnou UAC s `INSTALL_EXIT=0`; read-back
  EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.191.0.0`, HKLM
  `DisplayVersion 17.191.0`, **73 DLL** a v `C:\Program Files\Spankyho Optimizer`
  už žádné `System.Drawing.Common`, `System.Private.Windows.Core`,
  `System.Private.Windows.GdiPlus` ani `Microsoft.Win32.SystemEvents`.
  Protože `RELEASE_FULL_SMOKE_OK` spouští i `--shortcut-overlay-smoke`, je
  přepsaná GDI sonda včetně pozitivní kontroly ověřena samotnou bránou, ne
  jen ručním během. Instalátor klesl z 45,95 na **45,37 MB**; od `17.188.0`
  (47,93 MB) jsou to tři dávky a **−2,56 MB** na disku. O RAM ani CPU se
  nic netvrdí – odebrané sestavení se v živé cestě nenahrávalo.
- **Dávka 152 – WinRT metadata ven z balíčku (−2 363 320 B ve výstupu):**
  WindowsAppSDK nakopíruje vedle exe i `.winmd`, ačkoliv aktivace běží přes
  `app.manifest` a projekční sestavení. Zkusili jsme to cesty MSBuild
  (`ReferenceCopyLocalPaths`, `ResolvedFileToPublish`) a žádné z nich
  metadata nedrží – kopii dělají targets, které nevlastníme, proto výstup
  čistí `build-release.ps1`-marker `RELEASE_WINMD_PAYLOAD_TRIM`.
- **Důkaz A/B, ne dojem:** ze stejné Release sestavy dvakrát
  `--release-ui-smoke` povýšeně – `EXIT=0 MS=25806 WINMD=25` proti
  `EXIT=0 MS=25391 WINMD=0`, oběh `RELEASE_UI_SMOKE_BUNDLE_OK count=32`,
  nula `[ERR]` v `release-ui-smoke.log`. Soubory se po měření vrátily
  (`obnoveno_winmd=25`), pak teprve změnil release skript.
- **Změřeno dříve na stejné sestavě:** metadata jsou 2 363 320 B z
  103 184 088 B výstupu. Instalátor musí po bráně ukázat méně než 45,37 MB,
  jinak tvrzení stahujeme. Jde o disk: metadata se v živé cestě nenačítala,
  o RAM ani CPU nic netvrdíme.

## 17.191.0

- **Dávka 151 – `System.Drawing.Common` pryč, sonda přepsaná na GDI:** jediné
  použití celého balíčku v `src` bylo v `--shortcut-overlay-smoke`
  (`new Icon(...)` → `ToBitmap()` → `GetPixel`). Sonda nyní nechává ICO
  dekódovat Windows přes `LoadImageW` + `GetIconInfo` + `GetDIBits` a scansuje
  alfa kanál z 32bpp DIBu, tedy tatáž vrstva, kterou používá shell. Zesíleno o
  **pozitivní kontrolu**: stejná sonda musí na přiloženém `Assets/App.ico`
  naměřit alespoň 64 neprůhledných pixelů a vyšší alfa než na průhledné
  ikoně, jinak by tvrzení prošlo i s nulovým bufferem.
- **Změřeno:** output klesl z 77 na **73 managed DLL** a součet jejich
  velikostí z 105 077 664 na 103 184 088 B, tedy **−1 893 576 B**
  (`System.Drawing.Common`, `System.Private.Windows.Core`,
  `System.Private.Windows.GdiPlus`, `Microsoft.Win32.SystemEvents`).
  `dotnet build -c Release --no-incremental` 0 chyb, CoreTests **116/116**,
  QualityTests **43/43** a sonda `SHORTCUT_OVERLAY_SMOKE_OK` naživu
  (13:19:46) včetně kontroly. Žádné ABI: přibyl jen C# P/Invoke ve stejné
  třídě, native DLL se nemění.
- **Záznam předání (2. 12. 2026, 12:14):** `17.190.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=175,13s`,
  `RELEASE_END_TO_END elapsed=211,55s`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=45,95MB`; v bráně CoreTests 24/24 a
  QualityTests 43/43, před bránou změřeno zvlášť **116/116** a **43/43**.
  Instalátor `A585859B094EB989FBD590464A66F81DCF82C038791BC10C343355EC7183814D`
  nainstalován `--silent-install` přes běžnou UAC s `INSTALL_EXIT=0`; read-back
  EXE i RuntimeHost `17.190.0.0`, HKLM `DisplayVersion 17.190.0`. V
  EXE i RuntimeHost `17.190.0.0`, HKLM `DisplayVersion 17.190.0`. V kořeni
  `Assets` zůstalo jediné PNG (`AppLogo.png`) plus čtveřice
  `Assets/Hardware/*.png`, kdežto před bránou jich tam bylo osm.
  Instalátor zmenšil o 0,88 MB proti `17.189.0`; sečteno s dávkou 149 je to
  **−1,98 MB** za dvě vydání.

## 17.190.0

- **Dávka 150 – mrtvé bitmapy přehledu pryč (−917 474 B v balíčku):**
  `Assets/HeroTargetExact.png` a šestice `Assets/Overview*Visual.png` měly
  jediný odkaz v celém repozitáři – `Content` položku v
  `SpankyhoOptimizer.csproj`. Živá cesta přehledu čte `Assets/Hardware/…`
  přes `MainWindow.BlackUi.cs:231`, řetězec `Visual.png` se v kódu nevyskytuje
  a žádné skládání cesty k těmto sedmi souborům neexistuje; `git log -S` ukazuje,
  že na nic takového odkazoval kód naposledy v `ef1bf21`. Nešlo o duplicitní
  bitmapy – `md5sum` se
  `Hardware/*.png` liší – šlo o pozůstatek po redesignu přehledu. Ponechán
  `WinUtilServicePolicy.NOTICE.txt`, to je licence, ne asset. Build 0 chyb,
  CoreTests **116/116**, QualityTests **43/43**, `Assets/Hardware` v outputu
  beze změny.
- **Záznam předání (2. 12. 2026, 12:02):** `17.189.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=197,46s`,
  `RELEASE_END_TO_END elapsed=238,71s`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=False`, `RELEASE_FULL_SMOKE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`,
  `COMPACT_INSTALLER_RELEASE_OK compact=46,83MB`; v bráně CoreTests 24/24 a
  QualityTests 43/43, před bránou změřeno zvlášť **116/116** a **43/43**.
  Instalátor `5B6D7BDB0B854A7B4B2015B89087DCF1FB2223892ED39A4FF62AE46FFE7A9BB6`
  nainstalován `--silent-install` přes běžnou UAC s `INSTALL_EXIT=0`; read-back
  EXE i RuntimeHost `17.189.0.0`, HKLM `DisplayVersion 17.189.0`,
  `Spanky.NativeCore.dll` `1 316 864 B` beze změny a **77 DLL** v Program
  Files místo 87. Kompaktní instalátor zmenšel z 47,93 MB na 46,83 MB.
  Working set ani klidová CPU se neměří znovu: odebraná sestavení se
  nikdy nenahrála, takže dávka mění pouze velikost balíčku na disku.

## 17.189.0

- **Dávka 149 – odebrané mrtvé přímé NuGet reference (disk, ne RAM):** z
  `SpankyhoOptimizer.Core.csproj` pryč `Azure.Core`, `Google.Protobuf`,
  `System.ClientModel`, `System.Memory.Data`, `Microsoft.Bcl.AsyncInterfaces`,
  `Microsoft.Bcl.HashCode`, všech šest `Microsoft.Extensions.*` a celá
  identity trojice `Microsoft.Identity.Client`,
  `Microsoft.Identity.Client.Extensions.Msal`,
  `Microsoft.IdentityModel.Abstractions`. Důkazy: nulový zásah v celém
  repozitáři (metoda ověřena na známých tokenech – `LibreHardwareMonitor`
  5 souborů, `System.Management` 15), `GetReferencedAssemblies()` nad
  sestavením Core i aplikace uvádí u všech jmen `referenced=False`, a
  `dotnet nuget why` prokázal, že je nedrží žádný ponechaný balíček.
  Ponecháno: `BlackSharp.Core` (transitivně z `LibreHardwareMonitorLib` přes
  `DiskInfoToolkit` a `RAMSPDToolkit-NDD`) a `Microsoft.Web.WebView2`
  (drží ho `Microsoft.WindowsAppSDK.WinUI@2.3.6`). `OpenTelemetry` zůstává
  podmíněný přes `EnableOpenTelemetry`, proto se v IL výchozího buildu
  neobjevuje – nešlo o mrtvou referenci.
- **Změření úspory:** publish `win-x64` klesl z 87 na 77 managed DLL a z
  108 390 616 na 105 077 664 B, tedy **−3 312 952 B (−3,06 %)**. Working set
  se nemění – tato sestavení se nikdy nenahrála, protože na nic
  neodkazují; úspora je disk a velikost instalátoru. `dotnet build -c
  Release --no-incremental` 0 chyb za 45,62 s, CoreTests **116/116**,
  QualityTests **43/43**; žádná funkce tímto zásahem nezmizela.
- **Záznam předání (2. 12. 2026, 11:54):** `17.188.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=190,30 s`,
  `RELEASE_END_TO_END elapsed=232,22 s`,
  `RELEASE_PERF_HISTORY_OK version=17.188.0 totalMs=190 302 records=12`,
  `NATIVE_CACHE_HIT`, `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `RELEASE_FULL_SMOKE_OK`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`; v bráně CoreTests 24/24 a
  QualityTests 43/43, zvlášť změřeno **116/116** a **43/43**. Instalátor
  `AF0AB2B60C44E5218F68B902FA185AEDA94CEB8D568513A4E2B4FAA009A9F28A` byl
  přepočten na Desktopu a shoduje se s `SETUP_SHA256`; instalace
  `--silent-install` přes běžnou UAC vrátila `INSTALL_EXIT=0`. Read-back:
  EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.188.0.0`, HKLM
  `DisplayVersion 17.188.0`, `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF…` beze změny (dávka měnila jen C#).
- **Dávka 146 – privilegovaný worker už nesplácí start WinUI:** dispatch
  `--worker` se přesunul z `App.LaunchCoreLegacyAsync` do `Program.Main`
  před `Application.Start`, takže dělník běží na MTA vláknu bez
  dispatcheru, který stejně nikdo nepumpuje. Interleaved A/B na stejném
  stroji (nainstalovaný `17.187.0` = pozdní dispatch proti novému buildu
  = raný, 7+7 běhů, `selfdiag`): median **400 ms → 189 ms (2,12×)**, min
  346 → 181, max 678 → 216. Dřívější A/B v témže buildu přepínaným
  switchem dalo 297 → 127 ms (2,34×). Na instalovaném `17.188.0` opakovaně
  změřen elevovaný `selfdiag`: median 196 ms (min 184, max 234) proti
  312 ms před změnou. Chování se nemění: `repair-scan`
  `exit=0` a 1 709 B odpověď, `delay-smoke` 30 209 ms `{"Ok":true}`,
  chybný payload `exit=70` s obálkou `{"WorkerError":…}` a záznamem
  `EARLY_WORKER_FAILED` v `optimizer.log`. Žádné nové ABI, DLL beze
  změny; blokování čeká v `Program.cs`, proto architektonický test
  `Synchronous_GetAwaiter_GetResult_calls_do_not_expand` zůstal bez
  výjimky – CoreTests **116/116**, QualityTests **43/43**.

## 17.188.0

- **Záznam předání (2. 12. 2026, 11:25):** `17.187.0` prošlo plnou striktní
  bránou bez `-SkipRuntimeTest` – `RELEASE_OK total=199,82 s`,
  `RELEASE_END_TO_END elapsed=243,20 s`,
  `RELEASE_PERF_HISTORY_OK version=17.187.0 totalMs=199 819 records=12`,
  `NATIVE_CACHE_HIT`, `RUNTIME_HOST_PUBLISH_OK cached=False`,
  `RELEASE_FULL_SMOKE_OK`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`; v bráně CoreTests 24/24 a
  QualityTests 43/43, zvlášť změřeno **116/116** a **43/43**. Instalátor
  `48BCE89F9129909958C3287739A93B152B61024B157EC4AE539E5F164A457008` byl
  ověřen proti `SETUP_SHA256` a nainstalován `--silent-install` přes běžnou
  UAC; read-back: EXE i `SpankyhoOptimizer.RuntimeHost.exe` `17.187.0.0`, HKLM
  `DisplayVersion 17.187.0`, `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF…EEE1D` beze změny (dávka měnila jen C#). `AGENTS.md` byl
  doplněn o pravdivou větu o evikci working setu (dávka 144), takže
  rozpor „No RAM cleanup/optimization in this Optimizer“ je pryč.
- **Živé testování odebírání a registry Appx balíčků bylo zrušeno
  pokynem uživatele** („nechci testovat pridavani a odeborani balicku“).
  Rozdělaný UI ovladač (`Obnovit aplikaci` přes UI Automation) proto nebyl
  dokončen a žádné další odebrání či registrování se nedělá – ani přes UI,
  ani přes `Add-AppxPackage`. Zůstávají jen dříve změřené skutečnosti:
  odstranění reálně proběhlo a deník ho potvrdil
  (`remove Verified … 0,9s`), a obnova neprovisionovaného balíku nyní
  oznamuje čitelný důvod místo prázdného „selhal: “.
- **Návrat stroje do původního stavu:** při ověřování byla odebrána
  `Microsoft.WindowsCalculator`, takže byla neprodleně vrácena
  (`Add-AppxPackage -RegisterByFamilyName`), s read-backem
  `Microsoft.WindowsCalculator_11.2607.0.0_x64__8wekyb3d8bbwe` `Status=Ok` –
  shodné s původní registrací. `4DF9E0F8.Netflix` zůstává `1` (obnova z
  Microsoft Store z předchozí etapy). Spuštěné instance aplikace i oba
  `SpankyhoOptimizer.RuntimeHost` byly po měření ukončeny (`AFTER=0`).

## 17.187.0

- **Dávka 145: privilegovaný dělník konečně řekne, proč selhal.** Živý chod
  Debloateru (odebrání `4DF9E0F8.Netflix` pro aktuálního uživatele,
  verifikace za `1,1 s`) potvrdil, že odebrání i deník fungují, ale obnova
  skončila řádkem `Failed` s detailem „Worker debloat-restore selhal: “, tedy
  s prázdným důvodem. Příčina: `ElevatedWorkerProcessService.RunAsync` vrací
  `ProcessResult(exit, "", "")`, protože elevated proces spuštěný přes
  `UseShellExecute` nemá zachytané proudy, a `WorkerHostService` zapsal
  odpověď pouze při úspěchu. Skutečný důvod
  (`Balík už Windows nedrží lokálně; obnovit ho může jen Microsoft Store.`)
  tak zůstal jen v `startup.log` dělníka a uživatel ho neviděl. Nově dělník
  při výjimce zapíše obálku `{"WorkerError":"…"}` na předem ověřenou IPC
  cestu a `WorkerClientService` ji přečte dřív, než se rozhoduje podle
  návratového kódu; prázdné proudy už nedají prázdné hlášení, ale kód procesu.
  Ověřeno živě na novém buildu: exit `70`, soubor existuje a nese plnou
  českou větu. Stejný průběh doložil, že verdikt jádra byl pravdivý –
  balíček nebyl provisionovaný (`Get-AppxProvisionedPackage -Online` má 30
  záznamů, Netflix 0) ani zalistovaný (`-Staged` 0), a vrácen byl až
  instalací z Store (`4DF9E0F8.Netflix_7.0.8.0_neutral__mcm4njqhnhss8`,
  status `Ok`). Řádek `AGENTS.md` o zákazu čištění RAM nyní odpovídá
  skutečnosti – nahrazen formulací o povoleném měkkém working-set trimu z
  dávky 144.

- **Záznam předání:** `17.186.0` prošel striktní bránou (`RELEASE_OK
  total=86,39 s`, `RELEASE_END_TO_END elapsed=131,13 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,92MB`,
  `SETUP_SHA256 2DFDE91430395F6CB02747496D2F7615598CE9D31305BF66625FE86F6BD62B31`,
  `RELEASE_PERF_HISTORY_OK version=17.186.0 totalMs=86 388 records=12`) a byl
  elevovaně nainstalován (`Compact --silent-install`, exit `0`). Read-back:
  `SpankyhoOptimizer.exe`, `SpankyhoOptimizer.Core.dll` i
  `SpankyhoOptimizer.RuntimeHost.exe` `17.186.0.0`, HKLM `DisplayVersion`
  `17.186.0`, `InstallLocation` `C:\Program Files\Spankyho Optimizer` a
  `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF927D2E2827DADD3AA43773989743D279E7309262F20733254F9EEE1D` –
  byte-identický se zdrojem, dávka 144 mění pouze C# a ABI zůstává
  `0x000D8200`. V bráně proběhly CoreTests 24/24 a QualityTests
  `verified=43/43`, před bránou celých **116/116** (265 ms) a **43/43** (3 s);
  dále `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_RUNTIME_READY_ISOLATION_OK`,
  `RELEASE_FULL_SMOKE_OK`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=True` a
  `INSTALLER_FIXTURE_CLEANUP removed=True files=0`. První pokus o bránu padl na
  `NATIVE_DLL_GUARD missing System32 restriction` – čtyři nová `DllImport`
  musela dostat `DefaultDllImportSearchPaths(System32)`, po doplnění hlásí
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=203 files=31`. Druhý pokus navíc
  zadrhla fáze `RELEASE_SCOPED_ROLLBACK_GATE`: dočasná adresářová zámka v
  `TEMP` zvedla chybu `Access to the path '…\primary' is denied` a instalátor
  `requireAdministrator` na to odpověděl modalním dialogem, který bránu
  nechal viset. Táž fáze spuštěná samostatně, dvakrát za sebou a se stejným
  `TEMP`, vrátila exit `0` ⇒ šlo o průběžný stav relace, ne o vadu kódu;
  brána pak prošla na první dobrou. Práce `032d2aa`, `e3fff34` a `6992cce`.

## 17.186.0

- **Dávka 144: proces vrací working set operačnímu systému, když je pozadu.**
  Uživatel 2. 12. 2026 výslovně zvolil cestu „uvolnit RAM“ i přesto, že
  `AGENTS.md` má stále řádek „No RAM cleanup/optimization in this Optimizer“;
  ten tak po tomto rozhodnutí neodpovídá skutečnosti a čeká na opravu.
  Zásah je měkký: vrací jen rezidentní stránky, commitnutá paměť, vlastní
  cache ani nastavení Windows se nemění a odpařené stránky se při dalším
  použití načtou samy.
- Nový `MemoryPressureService.TryTrimBackgroundWorkingSet` volá
  `K32EmptyWorkingSet(GetCurrentProcess())` a visí na konci
  `RunIdleCacheTrimOnce` – žádné nové časovače, žádné ABI, žádná UI
  diagnostika. Každý nový `DllImport` musí nést
  `DefaultDllImportSearchPaths(System32)`, jinak brána padne na
  `NATIVE_DLL_GUARD missing System32 restriction`
  (`native-dll-system32-guard.ps1:33-35`). Troje nezávislé dveře: operační
  systém musí hlásit okno na pozadí
  (`IsIconic || GetForegroundWindow() != hwnd`), working set musí
  přesáhnout 256 MiB a mezi zásahy platí pětiminutový odstup. Vlastní
  podlaha je nižší než `IsElevated()` (420 MiB), protože naměřené plateau
  po navigaci je ~314 MiB a pod tou by tlaková brána zásah nikdy nepustila.
  `Window.Activated` se při minimalizaci nemusí vyvolat, proto se pozadí
  zjišťuje ze stavu okna v operačním systému, ne z události.
- **Past: `EmptyWorkingSet` není export kernel32.** Existuje jen jako makro
  v `Psapi.h`, skutečné entry point je `K32EmptyWorkingSet`. První dvě
  měřicí kola proto vypadala jako selhání návrhu: volání hodilo
  `EntryPointNotFoundException`, které polykalo `catch → return false`, a
  working set zůstal flat 315–323 MiB. `DllImport` teď míří na `K32`
  symbol explicitně a každé selhání píše
  `WORKING_SET_BACKGROUND_TRIM_FAILED win32Error=…`, takže se o něm nedá
  pochybovat.
- Měřeno stejným strojem (4 cykly × 20 sekcí, `PauseMs=105`, 130 s tail po
  minimalizaci zvenčí; harness má nově `-IdleTailMinimize` a
  `-IdleTailRestoreProbe`). Kontrola `17.185.0` držela 309,54–310,66 MiB a
  po 200 s skončila na 309,57 MiB. Nový build držel 311,75–313,89 MiB
  osmdesát sekund, v 90. sekundě padl na 17,38 MiB
  (`beforeMiB=312,2 afterMiB=0,2 freedMiB=312,0`) a po dalších 40 s bez
  zásahu byl na 28,67 MiB. Privátní paměť se za celou dobu hnula o 0,54 MiB
  (236,13 → 235,59 MiB), což je důkaz měkké evikce: vrací se jen rezidentní
  stránky. Celkový CPU za 130 s idle byl 312,5 ms, zásah tedy nezpůsobil
  pracovní smyčku.
- Cena návratu se na konečném buildu neprojevila: první tři kliky po
  obnovení okna stály 6, 20 a 1 ms proti 7, 21 a 1 ms u kontroly, working
  set za ně narostl z 55,0 na 148,61 MiB a `actions=80` zůstalo bez
  ztracených sekcí. Starší kolo s 200 s tailem naměřilo 30, 122 a 11 ms;
  příčinu rozdílu jsme neosvědčili, proto se jako cena uvádí výsledek
  konečného měření.
- Ověřeno: CoreTests **116/116** (265 ms), QualityTests **43/43**,
  `NATIVE_DLL_SYSTEM32_GUARD_OK imports=203 files=31`,
  `--full-smoke` dává `FULL_SMOKE_OK` s
  `FULL_SMOKE_NAVIGATION_FAILURE_GUARD_OK count=0` a
  `IDLE_CACHE_TRIM_SMOKE_OK`. Smoke záměrně volá
  `RunIdleCacheTrimOnce(allowMemoryPressureTrim: false)`, takže zásah
  během měření neproběhne; brána se ověřuje na pevných hodnotách
  (`BackgroundTrimAllowed`) jako pravdivostní tabulka. Čistě managed zásah
  ⇒ `Spanky.NativeCore.dll` se nemění.

## 17.185.0

- **`17.184.0` vydáno plnou striktní bránou bez `-SkipRuntimeTest`.**
  `RELEASE_OK total=97,48s`, `RELEASE_END_TO_END elapsed=121,74s`,
  `RELEASE_READONLY_CORE_GATE verified=24/24`,
  `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`, `NATIVE_CACHE_HIT`,
  `RUNTIME_HOST_PUBLISH_OK cached=True`,
  `COMPACT_INSTALLER_OK version=17.184.0 sizeMB=47.91`,
  `SETUP_SHA256 82FF6ACF12E05DF2DB97A8FBE6EE8BB7A7F8DF81AB742D46A97A8AE52BA73E20`.
  Tím je dluh z `## 17.184.0` splacen: blok `verifiedRelease` je ve checkpointu
  a živý stav hlásí `VERIFIED_CHECKPOINT_DESKTOP_HASH`,
  `VerifiedReleaseVersion 17.184.0`.
- **Oprava brány: kořen fixture pro release bundle se teď staví pod TEMP, který
  dětský instalátor skutečně dědí.** Brána padala třikrát na
  `Current installer release bundle failed: 32`, i když tentýž artefakt
  mimo ni vrátil exit 0. Příčina: `dev-perf-env.ps1:37-38` (dot-source
  v `build-release.ps1:45`) přesune `TEMP`/`TMP` na
  `%LOCALAPPDATA%\SpankyDevCache\SpankyhoOptimizer\Temp` a elevované dítě
  tuto hodnotu dědí, kdežto fixture se dosud zakládala pod uživatelskou
  buňkou `%LOCALAPPDATA%\Temp`, což guard v `installer/InstallerMain.cs:43-103`
  odmítne. Diagnóza `INSTALLER_TEST_ROOT` to prokázala
  (`procTemp=getPathTemp=…SpankyDevCache…`, `rootCreated=False`).
  Bezpečnostní vlastnost zůstává: kořen je stále čerstvá izolovaná složka pod
  akceptovaným TEMP, `32` pouze přepíná kandidáta, jakýkoli jiný nenulový
  kód bránu zastaví a totéž platí i po vyčerpání všech kandidátů.
- **Ověřeno po instalaci** (`--silent-install`, exit 0): EXE,
  `SpankyhoOptimizer.RuntimeHost.exe` i `SpankyhoOptimizer.Core.dll`
  `17.184.0.0`, HKLM `DisplayVersion 17.184.0`,
  `Spanky.NativeCore.dll` `8870B1BF927D2E2827DADD3AA43773989743D279E7309262F20733254F9EEE1D`
  / 1 316 864 B beze změny (dávka 142 je čistě managed).
  Cílená sada `tools/CoreTests` změřena zvlášť: **116/116**, 0 chybných,
  316 ms.
- **Brána po sobě nechávala ležet fixture data.** `Remove-Item $testRoot` na
  konci runtime smoke měl `-ErrorAction SilentlyContinue`, takže zamčený soubor
  znamenal tiše ponechaný strom s ~2 800 soubory; odmítnuté kořeny (kandidát s
  exitem `32`) se nemazaly vůbec. Teď se odmítnutý kandidát maží hned a
  konečný úklid má jeden pokus po 500 ms a marker
  `INSTALLER_FIXTURE_CLEANUP removed=… files=…`, aby rezidu nebyl skrytý.
  Ručně vymazány zbytky z předchozích běhů: **10 284 souborů**, 0 složek.
  QualityTests **43/43** po úpravě (test `SourceArchitectureTests:388` trvá na
  prefiku `SpankyhoOptimizer-ReleaseGate-` v politikám cest – zachováno).
- **Dávka 143: Ventilátory (LianLi) dostávají stránkovou cache.** Byla to
  jediná těžká sekce bez cache: `MainWindow.LianLi.cs` ji sice stavěl po
  částech, ale `_lianLi*` pole držela každou TextBlock z minulé návštěvy,
  takže se nic neznovupoužilo a nic se neuvolnilo. Nový
  `src/SpankyhoOptimizer/MainWindow.LianLiPageCache.cs` (TTL 60 s) přepisuje
  osvědčený vzor GPU stránky: `TryAttachLianLiPageCache` volané z
  `MainWindow.SectionCore.cs` před `BuildLianLiPageAsync`,
  `CaptureLianLiPageCache()` na jejím konci a zařazení do rozpočtu v
  `MainWindow.Lifecycle.cs` (retained seznam 19 → 20 položek, evict switch,
  TTL sweep). Výběr eviction běží přes už vydaný `spanky_ui_page_cache_*`,
  který si délku seznamu spočítá sám ⇒ **žádné nové ABI**.
- **Ochrany, bez kterých by cache lhala:** vyřadí se, když čerstvý (≤10 s)
  health hlásí `HidOk=false` – plné sestavení je jediné místo, kde se vykreslí
  offline stav ovladače. Flag `_lianLiRgbStudioRendered` (až na konci
  `LoadLianLiRgbStudioDeferredAsync`) zabraňuje znovupoužít strom, ve kterém
  přerušený odložený render zanechal placeholder „Načítám RGB Studio…“ nebo
  jen část dlaždic. `StartFanTelemetry` drží jednu sběrnou smyčku na
  navigační generaci, aby reattach z cache nestohoval další.
- **Živý důkaz na novém buildu** (elevovaná UIA sonda, Ventilátory →
  Nastavení → Ventilátory): `texts=77 rgbTiles=9 placeholderLines=0`, jediná
  lišící se textová hodnota je právě naměřená teplota CPU. `--full-smoke`:
  `FULL_SMOKE_OK total=10027 ms`,
  `FULL_SMOKE_NAVIGATION_FAILURE_GUARD_OK count=0`; CoreTests **116/116**,
  QualityTests **43/43**.
- **A/B měření – přínosem je CPU a churn, ne celkový working set.** Stejný
  harness (`multi-section-benchmark.ps1`, 6 cyklů × 20 sekcí, `PauseMs 105`,
  `IdleTailMs 20000`), kontrola = nainstalovaná `17.184.0` (`ram-ctl-143`),
  novinka = tentýž build s cache (`ram-new-143`): Ventilátory
  `cpuMs 812 → 484` (**−40 %**), `privateDeltaMiB 17,08 → 5,50`,
  `wsDeltaMiB 17,58 → 6,82`. Součty se hýbou v hladině šumu:
  `wsGrowth 149,45 → 148,61 MiB`, `privateGrowth 122,68 → 121,01 MiB`,
  `processCpuMs 10 515,6 → 10 421,9`, idle tail `321 → 317 MiB`.
  Důvod je už změřený dříve: rozpočet drží nejvýš pět těžkých stromů a jejich
  odpojení nevrátí working set zpátky operačnímu systému (135s idle trim
  uvolnil 1,78 MiB při 83 zemřelých handlech). Další snížení RAM proto
  vyžaduje méně elementů na stránku, ne jinou politiku cache; snížení
  `MaxHeavyPages` by jen prodražilo navigaci.

## 17.184.0

- **Korekce důkazu u `17.183.0`: brána běžela s `-SkipRuntimeTest`, vydání tedy
  není plně ověřeno.** `build-release.ps1:1503` při tomto přepínači záměrně
  předá prázdný `VerifiedSha256`, takže `update-build-checkpoint.ps1`
  nezapíše blok `verifiedRelease` a `get-live-project-state.ps1` pak
  oznámí `ReleaseEvidenceStatus=SHA256_NOT_VERIFIED` a
  `VerifiedReleaseVersion=null`. Nejde o chybu skriptu: přepínač odpouští
   čtení živého stavu i runtime smoky (`settingsPreservation`, `recovery`,
  `crashDump`, `themeRender`, `startupRender` a další –
  `build-release.ps1:1290-1292`), a artefakt bez nich se nesmí tvářit jako
  certifikovaný. Instalace proběhla a read-back sedí (EXE,
  `SpankyhoOptimizer.RuntimeHost.exe` i `SpankyhoOptimizer.Core.dll`
  `17.183.0.0`, HKLM `DisplayVersion 17.183.0`, SHA256 instalátoru
  `FB026C96DEC4442023FFF9CCD1D1BA7397B1147BAF9941D0BCD471584575FB51`,
  47,90 MB, DLL `8870B1BF…EEE1D` / 1 316 864 B beze změny, `NATIVE_CACHE_HIT`),
  **ale jako ověřené vydání se počítá až plný bránový běh bez
  `-SkipRuntimeTest`**, který následuje pro `17.184.0`.
- **Přínos dávky 142 změřen na nainstalované appce `17.183.0.0`** (stejný
  harness, elevovaný runner, 30 cyklů × 20 sekcí, `PauseMs 105`):
  `actions=600 lost=0 stale=0 settle=0 scroll=0`, **63,1 ms CPU na navigační
  akci** proti 129,2 ms před změnou (**2,05× méně**), konečný working set
  `402,03 MiB` proti `416,38 MiB`, růst `3,09 MiB` na cyklus proti `3,53`.
  Podle sekcí: Power Plan 66,1 ms, Personalizace 53,1 ms, GPU / Display 51,6 ms
  na návštěvu.

## 17.183.0

- **Dávka 142 – navigace: rozpočet odpojených XAML stromů přestal platit CPU i RAM za nic.**
  Práh `UiPageCacheBudgetPolicy.PressureWorkingSetBytes` byl 256 MiB, což instalovaná appka
  překročí hned po první sekci, takže při procházení 20 sekcí cache každé druhé kliknutí
  vyhodila a stránka se stavěla od nuly. Změřeno `tools/NavigationMemoryBench/multi-section-benchmark.ps1`
  (30 cyklů × 20 sekcí, `PauseMs 105`, elevovaný runner, tentýž stroj za sebou,
  `actions=600 lost=0 stale=0` na obou stranách): **129,2 ms CPU na akci → 71,0 ms**,
  tedy **1,82× méně CPU**; podle sekcí Power Plan 241,7 → 60,4 ms, Personalizace
  203,1 → 53,6 ms, GPU / Display 141,1 → 55,7 ms na návštěvu. Paměť není kompromis:
  konečný working set **416,38 → 398,05 MiB** a růst **3,53 → 2,88 MiB na cyklus**,
  protože studené překreslení alokuje nové nativní stromy. Práh se zvedá místo zpřísnění
  proto, že uvolnění stromů paměť nevrátí: vlastní 90sekundový nečinnostní úklid sice
  běží (`handly 1 705 → 1 622`), po 135 s nečinnosti ale working set klesl jen o
  **1,78 MiB** (444,82 → 443,04) a soukromá zůstala na 359 MiB. Nových **512 MiB**
  tedy rozpočet slouží jako strop, pod nímž se vyprazdňovalo bez užitku; cesta
  skutečného tlaku `MemoryPressureService.IsElevated()` → `TrimUiPageCachesForMemoryPressure`
  a 90s nečinnostní úklid na 3 stránky se nemění. Žádná změna Rustu ani ABI.
- **Odstraněn mrtvý index vlastníka odpojených elementů.** `_detachedNavigationOwners`
  měl tři čtecí větve a komentář slibující O(1) hledání, jenže se do něj nikde nezapisovalo
  (grep v celém repozitáři vrátil pouze `Remove`/`TryGetValue`), takže každé napojení
  minulo a spadlo buď na logického vlastníka, nebo do skenu fronty `_detachedNavigationHosts`.
  Živý index `_cachedElementAttachHosts` z davky 134 se teď používá i v `AttachCachedElement`,
  včetně guardu `Children.Contains`, a prázdný slovník i jeho mrtvá větev v `TryAddToPanel`
  zmizely. Ochrana proti O(children) zápisu při odpojení zůstává zachovaná
  (`QualityTests`: `Assert.DoesNotContain` nad cyklem `_detachedNavigationOwners[child] = host;`).
  Ověřeno: CoreTests **116/116**, QualityTests **43/43**, Release build bez chyb.

- **Záznam předání:** `17.182.0` prošel striktní bránou (`RELEASE_OK total=165,13 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 71ACBDF9513485821BD1B79FC3EE87D394A0C4FE80F7C338CDD62F8136D857C8`,
  `RELEASE_PERF_HISTORY_OK version=17.182.0 totalMs=165 133 records=12` bez varování
  předepsaného výkonu) a byl elevovaně nainstalován (`--silent-install`, exit `0`,
  PID `15112`). Read-back: `SpankyhoOptimizer.exe` `17.182.0.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.182.0.0`, HKLM `DisplayVersion` `17.182.0`,
  `InstallLocation` `C:\Program Files\Spankyho Optimizer` a
  `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF927D2E2827DADD3AA43773989743D279E7309262F20733254F9EEE1D` –
  stejný hash jako zdroj, dávka 141 mění pouze C#. V bráně proběhly CoreTests
  24/24 (189 ms) a QualityTests 43/43 (4 s), po bráně celých **116/116** (336 ms)
  na vydaném stromu, `RELEASE_SOURCE_ARCHITECTURE_GATE verified=43/43`,
  `RELEASE_READONLY_CORE_GATE_OK`, `RELEASE_SCOPED_ROLLBACK_GATE_OK`,
  `RELEASE_READONLY_SERVICE_POLICY_OK elapsedMs=336`,
  `RELEASE_MANIFEST_ARTIFACT_HASHES_OK version=17.182.0` a tamper fixture
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK`. `NATIVE_CACHE_HIT` – crates se
  nepřekládaly. Práce `22dad1a`.

## 17.182.0

- **Dávka 141 – Debloater: post-odebrací úklid je vratný a napojený.** Volba
  uživatele „jen vratné": `GTweakDebloatPostCleanupService` přestal být veřejná
  třída se smrtí zavolanou metodou a dělá po ověřeném odebrání jedinou změnu –
  zásadu `HKLM\SOFTWARE\Policies\Microsoft\Dsh\AllowNewsAndInterests = 0` proti
  opakovanému nabízení widgetů. Před zápisem se původní stav uloží do
  `RegistryBackupStore` pod `gt.ui.widgetsreoffer.original-v1`, tedy ho vrátí
  Centrum obnovy („Vrátit registry"). Odmítnuté jednorázové deletice
  (`UScheduler_Oobe` podstromy, kontextové obsluhy „3D Print") zůstávají vypuštěné
  – nic v aplikaci je nedokázalo vrátit. Třída je `internal`, proto ubyla dvě
  veřejná API položka; `quality-reviewed-api-retirements.txt` má oba přesné
  řádky baseline a `api-compat-gate.ps1` hlásí
  `API_COMPAT_OK unreviewed=0 reviewedRetirements=523 added=134 entries=6170`.
  Nové `RegistryBackupStore.HasOriginalAsync` odděluje „už blokuje Optimizer" od
  „blokuje něco jiného": cizí hodnotu zásady třída přebírat odmítne.
  Rozhodnutí je čistá funkce `Plan`, kterou `devtools/probe-debloat-postcleanup.ps1`
  změří proti nezávislému PowerShell orákulu: `TABLE combos=32 differences=0`,
  `COVERAGE None=16 / BlockNow=10 / AlreadyBlocked=2 / ForeignSetting=4`, plus
  `STORE ghostHasOriginal=False`, `STATE blockedByOptimizer=False` a
  `APPLY irrelevant-name=1527c705-… silent=True` – sonda nic nezapisuje.
  `DebloatService.RemoveAsync` úklid volá až po read-backu a jeho selhání
  nikdy nepřepne verdikt z úspěšného odebrání: výsledek zůstává
  „Balíček odebrán a ověřen." s větí o blokování a do deníku přibude
  `debloat/reoffer-block` se stavem `Verified` nebo `Failed`. `RestoreAsync`
  naopak poctivě řekne, že zásadu stále drží Optimizer. `build-fast.ps1`
  `BUILD_CHECKPOINT_OK kind=build built=17.182.0 source=17.182.0` za 40,77 s,
  CoreTests **116/116** (209 ms), QualityTests **43/43** (4 s); DLL se
  nemění, dávka je jen C#. Živý zápis do HKLM není změřen – dokázal by ho až
  skutečný výmaz aplikace, což bez pokynu nedělám.

- **Záznam předání:** `17.181.0` prošel striktní bránou (`RELEASE_OK total=162,26 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 1C1D46395A76A0EDA4F98DA1794CBA3ED6F31E8EDA956C85E75197FD939DE4AF`,
  `RELEASE_PERF_HISTORY_OK version=17.181.0 totalMs=162 265 records=12` bez varování
  předepsaného výkonu) a byl elevovaně nainstalován (`--silent-install`, exit `0`).
  Read-back: `SpankyhoOptimizer.exe` `17.181.0.0` (`17.181.0+64f7322…`),
  `SpankyhoOptimizer.RuntimeHost.exe` `17.181.0.0`, HKLM `DisplayVersion` `17.181.0`,
  `InstallLocation` `C:\Program Files\Spankyho Optimizer` a
  `Spanky.NativeCore.dll` `1 316 864 B` /
  `8870B1BF927D2E2827DADD3AA43773989743D279E7309262F20733254F9EEE1D` – nová DLL
  nese `spanky_native_version` `0x000D8200` s tabulkami akcí pro `debloat-restore`.
  V bráně proběhly CoreTests 24/24 a QualityTests 43/43, po bráně celých
  **116/116** (221 ms) na vydaném stromu, `RELEASE_SOURCE_ARCHITECTURE_GATE
  verified=43/43`, `RELEASE_READONLY_CORE_GATE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, `RELEASE_MANIFEST_ARTIFACT_HASHES_OK
  version=17.181.0` a tamper fixture `valid=1 invalid=2`.

## 17.181.0

- **Záznam předání:** `17.180.0` prošel striktní bránou (`RELEASE_OK total=169,65 s`,
  end-to-end `195,89 s`, `COMPACT_INSTALLER_RELEASE_OK compact=47,90MB`,
  `COMPACT_INSTALLER_SHA256 2AE7CEB84A7E31D3195BD8830576E29D47E930AF5AF5F031C0F7581329A76997`)
  a byl elevovaně nainstalován (`--silent-install`, exit `0`). Read-back:
  `SpankyhoOptimizer.exe` `17.180.0.0` (`17.180.0+639a755…`),
  `SpankyhoOptimizer.RuntimeHost.exe` `17.180.0.0`, HKLM `DisplayVersion`
  `17.180.0`, `InstallLocation` `C:\Program Files\Spankyho Optimizer`,
  `Spanky.NativeCore.dll` `1 317 376 B` / `2A20CCAB…CB389E2` beze změny –
  dávka 139 mění pouze C#. V bráně proběhly CoreTests 24/24 (165 ms) a
  QualityTests 43/43 (4 s), `RELEASE_SOURCE_ARCHITECTURE_GATE_OK`,
  `RELEASE_SCOPED_ROLLBACK_GATE_OK`, tamper fixture `valid=1 invalid=2` a
  `RELEASE_PERF_HISTORY_OK version=17.180.0 totalMs=169 652 records=12` bez
  varování předepsaného výkonu.

- **Záznam předání:** `17.179.0` prošel striktní bránou (`RELEASE_OK total=118,87 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,89MB`,
  `COMPACT_INSTALLER_SHA256 4FA03394D310F41DD285EA9D214FF142956D6C1617CD0C64FE2AF783E44345A6`)
  a byl elevovaně nainstalován (`--silent-install`, exit `0`). Read-back:
  `SpankyhoOptimizer.exe` `17.179.0.0` (`17.179.0+54b5d21…`),
  `SpankyhoOptimizer.RuntimeHost.exe` `17.179.0.0`, HKLM `DisplayVersion`
  `17.179.0`, `InstallLocation` `C:\Program Files\Spankyho Optimizer`,
  `Spanky.NativeCore.dll` `1 317 376 B` / `2A20CCAB…CB389E2` beze změny –
  dávka 137 a 138 mění pouze C# a PowerShell skripty.
  Brána nehlásila žádné varování předepsaného výkonu
  (`RELEASE_PERF_HISTORY_OK version=17.179.0 totalMs=118 867 records=12`);
  nejdelší fáze změřeny `ui-service-gates=39 028 ms` a `app-publish=23 393 ms`.
  Nově v bráně prošel `RELEASE_SCOPED_ROLLBACK_GATE_OK` a
  `RELEASE_COMPACT_BUNDLE_TAMPER_GATE_OK` s fixturou `valid=1 invalid=2`.

- **Debloater umí vzít odebraný balík zpět (dávka 140):** dřív se dala aplikace
  jen odebrat. `OperationJournal` sice zapsal `Verified`, ale žádná akce záznam
  nevrátila, což porušovalo pravidlo „změny musí být bezpečné, vratné a ověřené".
  Nová akce `debloat-restore` znovu zaregistruje balík, který Windows stále drží
  lokálně: worker ověří identitu a ochranu, přiřadí přes AppModel Repository
  staging kořen, vyžaduje `AppxManifest.xml` a zavolá `AddPackageAsync` na téže
  identitě. Čtení zpět rozhoduje i tehdy, když worker selhal nebo se ztratil –
  nasazení balíku je plně pozorovatelné, takže aplikace nehlásí falešnou
  nejistotu. Tlačítko „Obnovit aplikaci" sedí v existujícím výpisu v Centrum
  obnovy, žádné nové diagnostické UI.
  Pořadí guardů prokázala sonda: chráněný balík
  (`MicrosoftWindows.Client.CBS_1000.26100.505.0_x64__cw5n1h2txyewy`) padne na
  ochraně dřív než na idempotenci (34,35 ms), registrovaný balík vrátí `WorkerAck`
  bez jediného volání nasazovacího API (19,29 ms) a 160 aplikací se před i po
  běže počítá stejně, neexistující identita dostane větu „Balík už Windows nedrží
  lokálně; obnovit ho může jen Microsoft Store." (1,4 ms). Odvozený kořen
  `C:\Windows\SystemApps\Microsoft.Windows.FilePicker_cw5n1h2txyewy` skutečně
  obsahuje `AppxManifest.xml` (`exists=True`). Skutečné znovu-zaregistrování
  lokálně udržovaného balíku sonda záměrně nedělá – vyžadovalo by nejdřív
  nějakou aplikaci odebrat, což bez pokynu neděláme.
  Kvůli nové akci se musely měnit tabulky jádra: `worker_actions.rs` má teď
  34 privilegovaných a 38 dispatchovaných jmen, `spanky_native_version` šlo
  `0x000D8100` → `0x000D8200`, crate `13.93.0` → `13.94.0` a brána
  `WorkerActionTablesAbi` na `0x000D8200`, aby na nové jméno starší jádro
  odmítlo a rozhodla managed lista. Bez toho by staré jádro řeklo
  „neprivilegovaná, nedispatchovaná" a zásah by běžel mimo worker.
  Ověřeno: `cargo test --release` **175/175**, sonda akcí hlásí
  `ABI 0x000D8200`, `TABLE PRIVILEGED items=34 differences=0`,
  `TABLE HANDLED items=38 differences=0`, `TABLE_COVERAGE privileged=34/34`,
  `TOTAL_DIFFERENCES 0`, `PARITY_OK`; `DEV_BUILD_OK 29,19 s`,
  CoreTests **116/116** (218 ms), QualityTests **43/43** (4 s) a
  `RESTORE_PROBE_OK apps=160 unchanged`.

- **Slib na bod obnovení se konečně ověřuje (dávka 139, `ed734c4`):** osm
  mutujících cest čekali na `CreateRestorePointAsync` /
  `EnsureRecentRestorePointAsync` a výsledek zahodili. Na stroji, kde Windows
  žádost přijme a **záznam nenapíše** (změřeno v dávce 137), tak aplikace
  tvrdila „Před změnou se vytvoří Restore Point" a žádná záchrana neexistovala.
  Vlastní zásah zůstává možný – každá tweak karta, AI modul i plugin má své
  undo –, jen aplikace řekne, na co se lze spolehnout:
  `WarnIfRollbackUnavailableAsync` (5 cest s undo v aplikaci) a
  `ReportMissingRollback` (3 cesty s GPU driverem, fallback je předchozí
  driver ve Správcu zařízení). Dvě destruktivní větve odebírající aplikace
  už blokují samotní (`MainWindow.DebloatActions.cs:108`, `:476`).
  Ověřeno: `build-fast.ps1 -ForceFull` → `DEV_BUILD_OK 16,15 s`,
  CoreTests **116/116** (240 ms), QualityTests **43/43** (4 s).

- **Záznam předání:** `17.178.0` prošel striktní bránou (`RELEASE_OK total=169,93 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,88MB`,
  `SETUP_SHA256 B9B3ACAA8BCE133C228462A8DF0EF92E9ED909FCB4BA79CAED267975E7507ED2`)
  a byl elevovaně nainstalován. Read-back: `SpankyhoOptimizer.exe` `17.178.0.0`
  (`17.178.0+b9e7720…`), `SpankyhoOptimizer.RuntimeHost.exe` `17.178.0.0`,
  HKLM `DisplayVersion` `17.178.0`, `InstallLocation` `C:\Program Files\Spankyho Optimizer`,
  `Spanky.NativeCore.dll` `2A20CCAB…` beze změny – dávka 137 mění pouze C#.
  Brána znovu jen varovala u dob buildu (`runtime-host-publish` 47,25 s nad
  limitem 35,69 s), výsledek `RELEASE_PERF_HISTORY_OK` zůstal zelený.
- **Měřeno, ne odhadováno: `ReturnValue == 0` v skutečnosti neznamená nic.** Elevovaně,
  jen pro čtení i se stejnou dotazovací větou, kterou používá NativeCore:
  `SELECT Description, CreationTime FROM SystemRestore` v `root\default` měl
  dva řádky (`Windows Update` 30. 11. 01:45, `Installed GG Coder` 1. 12. 10:01),
  volání `SystemRestore.CreateRestorePoint` s popisem
  „Spankyho Optimizer - Gate verification" vrátilo `RETVAL=0` a výčet zůstal
  dvouřádkový po 8 s i po minutě. Stejný výsledek dal dokumentovaný
  `Checkpoint-Computer -RestorePointType APPLICATION_INSTALL` – bez výjimky, bez
  záznamu. Nezávislé čtení `Get-ComputerRestorePoint` potvrdilo `16 Windows Update`,
  `17 Installed GG Coder` a `LastIndex=17` v registry, tedy že za posledních 24 h
  přibyl nula bodů a nejde o ořez výpisu.
- **Proto brána rozeznává dvě různé otázky.** `CreateRestorePointAsync` je teď
  strohý: po přijaté žádosti čeká až 8 s, než se záznam objeví ve výčtu, jinak vrací
  `false` (značky `RESTORE_CREATE_VERIFIED`, `RESTORE_CREATE_NOT_VISIBLE`,
  `RESTORE_CREATE_REJECTED`; při nedostupné nativní vrstvě `RESTORE_CREATE_UNVERIFIABLE`).
  Tlačítko „Vytvořit bod obnovení" v Centru obnovy pak už uživateli neřekne, že bod
  vytvořil, když Windows vytvoření tiše omezilo.
- **Debloater zůstává použitelný.** `EnsureRecentRestorePointAsync` má po
  neúspěšném vytvoření druhou šanci přes `RecentRollbackExists`: brána potřebuje
  rollback, ne autorství rollbacku, takže bod mladší než 24hodinové throttle okno
  stačí a píše se `RESTORE_GATE_ROLLBACK_EXISTS newestAgeH=…`; bez jakéhokoli
  čerstvého bodu píše `RESTORE_GATE_BLOCKED` a Debloater oznámí „Bod obnovení nebyl
  vytvořen. Žádné aplikace nebyly odebrány." Ověřeno: CoreTests 116/116, QualityTests 43/43.
- **Brána hlásila chybu instalátoru, kterou způsobil způsob jejího spuštění.** `RELEASE_SCOPED_ROLLBACK_GATE_FAILED
  exit=1` nevzniklo vadným rollbackem: `build-release.ps1` spouštěla self-test
  `--test-transaction-scoped-post-move-rollback` přes konzolové `dotnet <Setup.dll>`,
  tedy na středním integritním tokenu build shellu. Instalátor je ale
  `requireAdministrator` aplikace, takže na tomto tokenu nedosáhne ani do pískoviště
  v dočasné složce, ani na zápis `setup.log` – obě operace vrátily odepření přístupu
  a uživatele to bolelo chybovým dialogem „Glass Optimizer Setup". Táž věta přes
  vlastní apphost instalátoru prošla na první pokus, `ELEV_EXIT=0` s kompletním
  průběhem `RECOVERY`/`TRANSACTION … rollback complete oldMoved=True newMoved=True`.
  Brána teď používá apphost, stejně jako ostatní install-testy; assertions i kódy
  testu zůstávají. Druhý zádrhel má stejný původ: `-ArgumentList` necituje cestu s
  mezerami, instalátor pak vidí čtyři argumenty, testní větev se přeskočí a on se
  otevře vlastní UI – brána visí, dokud ji někdo nezavře. Argument se proto předává
  quoted, ověřeno `GATEFORM_EXIT=0` za 1,96 s. Proměnná pro apphost se nesmí
  zaměnit s řizenou DLL: `Test-OptimizerCompactBundle.ps1` dostává `dll` a porovnává
  jméno položky v bundle manifestu, takže po zaměně padl na
  `COMPACT_BUNDLE_MANAGED_DLL_NOT_FOUND`. Mají proto vlastní proměnné.
  `SourceArchitectureTests` nově hlídá, aby se `dotnet` varianta nevrátila.
  Ověřeno: QualityTests 43/43.

## 17.178.0

- **Přepínač AI Smart Runtime trpěl přesně touž chybou jako loga Debloateru.**
  `ApplyAiSmartAsync` volal `EnsureLianLiSupportedAsync(...).ConfigureAwait(false)`
  a zůstal na thread-poolu, kde pak sahal na `DispatcherObjecty`: `aiSmart.IsEnabled`,
  `SetFanStatus` ani `ShowMessageAsync` tam běžet nemohly. Detekce je USB enumerace
  a zápis profilu durabilní IO, obě tedy zůstávají přes `Task.Run` mimo UI vlákno,
  ale `await` nad ním už `ConfigureAwait(false)` nemá – ten by context shodil pro
  zbytek metody. Stejný vzorec drží sousední handler AUTO 65.
- **Brána bodu obnovení se rozhodovala z lži.** `CreateRestorePointAsync` vracel
  úspěch jen podle `ReturnValue == 0` z metody `SystemRestore.CreateRestorePoint`
  v `root\default`. Provider odpoví i v okamžiku, kdy žádný záznam nevznikl, a
  Debloater na tom staví tvrdé „před odebráním musí existovat rollback". Nyní se po
  přijaté žádosti ověřuje, že se záznam skutečně objeví ve výčtu, který už ostatně
  čte i kontrola čerstvosti – přes vydaný export `spanky_get_system_restore_records_utf8`,
  takže žádné nové ABI. Bez potvrzení do 8 s (16× 500 ms) vrací `false` a Debloater
  oznámí „Bod obnovení nebyl vytvořen. Žádné aplikace nebyly odebrány." Když je
  nativní výčet nedostupný (`null`), zůstává přijatý `ReturnValue` jediný důkaz a
  místo blokování se zapíše `RESTORE_CREATE_UNVERIFIABLE`.
- **Důkaz z tohoto stroje, elevovaně a jen pro čtení (1. 12. 2026):** výčet
  `root\default SystemRestore` vrací právě dva záznamy – `Windows Update`
  (`20261130014548`) a `Installed GG Coder` (`20261201100105`) – a žádný s popisem
  „Spankyho Optimizer". Přes 2 543 záznamů v `operation-journal.jsonl` (obory
  `tweak` a `ai`) a dvanáct volajících míst brány (osm `EnsureRecentRestorePointAsync`,
  čtyři `CreateRestorePointAsync`, z toho tři hazí návratovou hodnotu) tedy není
  doložitelný ani jeden bod obnovení, který by aplikace vytvořila. To samo o sobě
  nedokazuje, že volání proběhla, ale přesně to `ReturnValue == 0` nedokáže rozlišit
  – a to je ten defekt.
- **Záznam předání:** `17.177.0` prošel striktní bránou (`RELEASE_OK total=170,13 s`,
  `COMPACT_INSTALLER_RELEASE_OK compact=47,89MB`,
  `SETUP_SHA256 037CECB4C7EBDBFA597A5DC910144D0FE9F6B38793261E24FAF5993392CDE79E`)
  a byl elevovaně nainstalován. Read-back: `SpankyhoOptimizer.exe` `17.177.0.0`,
  `SpankyhoOptimizer.RuntimeHost.exe` `17.177.0.0`, HKLM `DisplayVersion` `17.177.0`,
  `Spanky.NativeCore.dll` `2A20CCAB…CB389E2` / `1 317 376 B` beze změny – dávka 136
  mění pouze C#. Brána pouze varovala u dob buildu
  (`runtime-host-publish` 47,6 s, `app-publish` 73,5 s nad mediánem), ne u výsledku.

## 17.177.0

- **Opraveno: loga aplikací v seznamu Debloateru se nikdy nezobrazila.**
  `EnrichDebloatLogosAsync` bral snapshot na thread-poolu a se `ConfigureAwait(false)`
  v něm zůstal, takže `ApplyDebloatLogos` volal `SetIconPath` mimo UI vlákno.
  `SetIconPath` u platné cesty zvedne `PropertyChanged` pro vázané řádky
  `ItemsRepeateru`, tato výjimka ale končila v `catch { return false; }`.
  Produkční log to skrývalo: 148 z 148 passů hlásilo
  `Deferred logo enrichment applied=0/80 resolved=72` a každá dlaždice zůstala
  na generické zástupné ikoně šablony.
- **Oprava ověřena na dev buildu 17.177.0:** vložení ikon jde nyní přes
  dispatcher, výsledek je `2026-12-01 22:03:45.927 [T2] Deferred logo enrichment
  applied=72/80 resolved=72`. Celý pass zůstává ve stejné milisekundě jako
  hydratace detailu (`22:03:45.913`), tedy přidaná práce UI vlákna je pod
  1 ms; z 876 ms celého kroku je 129 ms inventura a 144 ms summary, ne ikony.
- **Přejmenován pomocník, ne připsána nová vrstva:** `DispatchBackgroundActivityUiAsync`
  byl obecný (na dispatcher hodí `Action`, počká na ni, při zrušení uvolní
  čekatele), jen se jmenoval podle jedné sekce. Nese jméno
  `DispatchDeferredUiAsync`; všech 7 dosavadních volání zůstalo ve stejném souboru
  a jejich chování se nezměnilo.
- **Staženy dva mylné závěry.** Zaprvé: `applied=0` nedokazoval, že se
  `SetIconPath` ke konstrukci `BitmapImage` nedostane – dostal, ale konstrukce i
  notifikace proběhly mimo UI vlákno a skončily v polykané výjimce. Zadruhé:
  položka „`winget list` `freshMs` p90 11 374 ms" mezi zbývajícími zpomaleními
  platila pro Winget Software Updater, který byl odstraněn už v `17.154.0`;
  hodnoty pocházely z `winget.log` s posledním zápisem 26. 11. 2026.

## 17.176.0

- **Opraveno: ochrana nativního kódu byla mrtvá.** Všech 113 `catch_unwind`
  guardů v crates se vztahuje na produkční cesty, ale release profil běžel s
  `panic = "abort"`, který unwinding zakazuje – jakákoli panika uvnitř exportu
  ukončila celý proces místo domluveného sentinelu `-1` a řízeného
  přesunu na managed fallback. Dokládáno dvěma sondami se přesně tými flagy
  jako reálný build (`-C panic=abort -C lto=thin -C opt-level=3
  -C codegen-units=1 -C strip=symbols`): abort variant skončil na
  `0xC0000409` (-1073740791), unwind variant vrátil hodnotu a exit 0.
  Profil nyní obsahuje `panic = "unwind"`, crate 13.92.0 → 13.93.0,
  DLL `D230ABE2…3A1B25` / 1 052 672 B → `2A20CCAB…CB389E2` / 1 317 376 B.
  Žádná signatura exportu se nezměnila, proto ABI brány zůstávají.

- **Změřena cena opravy, tučná varianta zamítnuta.** `unwind` přidává
  264 704 B image (+25,1 %) a studený build 8,82 s → 35,39 s (teplý 27,55 s).
  `lto = "fat"` by z toho vrátilo jen 19 968 B (-1,5 %) za 79,06 s. Přes
  reálné exporty se žádný z profilů neprojevil v CPU ani ve špičkové
  pracující množině (smoothness nejlépe 773 / 807 / 792 ms, adaptive
  626 / 651 / 654 ms, peak WS 182,8 / 173,9 / 172,9 MiB – vše v mezích
  šumu sondy), takže `lto` zůstává `"thin"`.

- **Ušetřeny alokace ve výčtu SetupAPI.** V `enumerate_pnp_coverage`,
  `read_pnp_health_counts` a `enumerate_disconnected_usb_hid` se 2 KiB
  buffer na instanční cestu vytvořil pro každý node zvlášť. Nul-terminace
  úspěšného `SetupDiGetDeviceInstanceIdW` dovoluje použít jediný buffer na
  celý výčet,
  takže `spanky_get_pnp_coverage_utf8` nyní alokuje 1 buffer místo 473
  (204 present + 269 celkem nodeů na tomto stroji). Rychlost se v mezích
  šumu nezměnila (5 çift proložených běhů, mediány 8,774 vs 8,741 ms,
  rozptyl 8,36–9,62 ms) – hlášena je pouze úspora alokací.

- **Změřeno, kde se CPU a RAM skutečně spotřebovává:** v klidu má
  RuntimeHost `0,00 %` jednoho logického jádra / 3,34 MiB a `~0 %` / 6,50 MiB.
  **Hodnota 7,61 % / 225,67 MiB pro hlavní managed proces byla mylná a je
  stažena:** odběr začal 75 s po startu, takže zachytil nedokončenou startovní
  práci (prewarm, hydrataci, kontrolu aktualizací). Přeměřeno na instalované
  verzi elevovanými counters nad 523 s nečinnosti: průměr `0,57 %` jádra,
  medián `0,00 %`, p95 `3,13 %`, alokace 25,4 KB/s, 3 časovače, 0 kontencí a
  pracující množina, která z 225,9 MiB po 8 s klesla na `182,9 MiB` po 20
  minutách. Rust strana je na svém dně a managed vrstva klidový dluh nemá.

## 17.175.0

- **Doplněno uvolnění vlastníka cached elementu.** Dosavadní čtyři větve
  `TryAddToPanel` neodstranila všechna odmítnutí `0x800F1000`: panel, který ještě
  nebyl realizovaný ve vizuálním stromu, neohlásí svůj child přes
  `VisualTreeHelper` ani přes `Parent`, takže šel uvolnit jen speciální rezervou
  pro statický shell úložiště. Nový index `_cachedElementAttachHosts` si po
  každém úspěšném připojení pamatuje cílový panel, před přesunem z něj element
  vyžádá a záznam smaže při úklidu odpojených hostitelů, takže nezadržuje panel,
  který byl z navigace vyřazen. Odmítnutí nyní zapisuje i identitu hosta, elementu
  a zbývajícího držitele, takže další zásah vychází z logu, ne z dohadu.

## 17.174.0

- **Opraveno: pád aplikace při rychlém střídání sekcí.** `UIElementCollection.Add`
  odmítl znovu připojit kartu storage, `ScheduleStorageActions` volaný z
  `DispatcherQueue` callbacku výjimku nechytil a CoreMessaging ji uložil jako
  *stowed exception* → proces skončil s `0xC000027B` bez jediné stopy v logu a
  bez zásahu crash handlerů. Nový `TryAddToPanel` před připojením uvolní všechny
  čtyři známé vlastníky elementu (vizuální, indexovaný, logický, legacy fronta)
  a zbylé odmítnutí pouze zapíše do logu; storage cache se v takovém případě
  invaliduje a sekce se příště postaví znovu. Stejnou ochranu dostává i
  `AttachCachedElement` a odkloněné cached přidání GPU nástrojů, driveru karty a
  statického shellu Defenderu. Rychlý sweep 105 ms nyní přežije 480/480 akcí
  (dřívější běhy padly po 86, 106 a 126 akcích).

- **17.173.0 vydán striktní bránou a nainstalován:** `build-release.ps1` končí
  `RELEASE_OK total=195,44 s` (end-to-end `222,13 s`),
  `COMPACT_INSTALLER_RELEASE_OK compact=47,82MB selfContainedBuilt=false`,
  `RELEASE_MANIFEST_OK`, `DESKTOP_COMPACT_SETUP_OK`,
  `SETUP_SHA256 2513EBA6F0019761B4870CC30E2EE96DBCC5C7EC753F284B45EF91DDF2DE62D3`
  a `BUILD_CHECKPOINT_OK kind=release built=17.173.0 source=17.174.0`. `Compact
  --silent-install` spuštěný elevovaně vrátil exit `0`; EXE je `17.173.0.0`,
  HKLM `DisplayVersion` `17.173.0` a nainstalovaná
  `Spanky.NativeCore.dll` má `1 056 256 B` / `D85D250F…96FD8`, tedy přesně
  zdrojovou binárku. Brána sama nahlásila
  `RELEASE_PERFORMANCE_REGRESSION runtime-host-publish current=71,659ms
  median=42,106ms limit=63,160ms`, ale končí `RELEASE_PERF_HISTORY_OK`, takže
  šlo o varování, ne o zamítnutí.
- **Kotvy se po bumpu přepisují v záznamovém commitu:** `build-release.ps1`
  zvýší `SpankyVersion` za `RELEASE_OK`, proto `SourceArchitectureTests.
  Bundled_changelog_latest_heading_matches_release_version` okamžitě padne,
  dokud `CHANGELOG.md` nemá `## 17.174.0` a `## WORK_PROGRESS` v `STATE.md`
  nezačíná `### 17.174.0`.
- **Zápis důkazu o vydání do release checkpointu funguje živě:** nově zapsaný
  `.ai-state/LAST_RELEASE_CHECKPOINT.json` nese `verifiedRelease` a
  `get-live-project-state.ps1` z něj vrátil `17.173.0` /
  `VERIFIED_CHECKPOINT_DESKTOP_HASH` bez ruku do textových souborů; přepis
  `BUILD_CHECKPOINT.json` na `kind=build` během ověřování jej nevymazal.

## 17.173.0

- **Odstraněný pozůstatek síťové analýzy:** `AdvancedCenterService` už nemá rekord
  `NetworkAnalyzerStatus`, pět jeho cache polí (`_networkCache`, `_networkCacheAt`,
  `NetworkGate`, `_networkInFlight`, `_networkGeneration`) ani metodu
  `InvalidateNetworkAnalyzer`. Čtecí `GetNetworkAnalyzerAsync` byla vyřazena už v
  17.172.0, cache tedy nikdo nečetl a zbývala pouze tři volání resetu – dvě v
  `DnsProfileService` (po aplikaci DNS a po rollbacku) a jedno v
  `SystemInsightService.InvalidateNetwork`. Tím odpadá i dosud nepoužitý parametr
  `invalidateAnalyzer`; oba volající, kteří ho předávali jako `false`, zůstávají se
  `dropPersistent: false` a chovají se úplně stejně. Šlo o čistě mrtou cestu, takže
  se nemění chování, UI ani nastavení Windows.
- **Účet publikovaného API:** `quality-reviewed-api-retirements.txt` má 495
  záznamů výhradně v přesném tvaru baseline. Původních 57 zkrácených řádků je
  přepsáno na přesné signatury a pět řádků mimo povrch `SpankyhoOptimizer.Core`
  zůstává jako komentář, protože brána je nemůže v baseline najít. Doplněno je
  181 řádků, které `api-compat-gate.ps1` hlásila jako nezaznamenané: 110 patří
  typům zcela odebraným v kolech mrtvého kódu a 71 je změna signatury stále
  živého člena. Brána poté končí `API_COMPAT_OK unreviewed=0
  reviewedRetirements=495 added=133` s exit `0`; baseline zůstává vědomě
  zastaralý a obnovuje se jen výslovným `-UpdateBaseline`.
- **Odstraněná nedostupná analýza PowerShell skriptů:** `PowerShellCenterService`
  už nemá entry point `AnalyzeScriptsAsync` ani jeho dvě interní větve
  `TryAnalyzeScriptsInProcess` / `TryAnalyzeScriptsInProcessAsync` – a s nimi i
  rekord `ScriptHealthFinding`, `ScriptAnalysisGate`, `ScriptAnalysisTimeout`,
  `ResolveScriptAnalyzerBinary`, `EnumerateScriptFiles`, `EnumerateScriptFilesInto`
  a `DisposeScriptAnalyzerCache`. `AnalyzeScriptsAsync` neměl žádného volajícího:
  mechanický sken přes `src`, `tools`, `tests`, `devtools` a kořenové `.ps1` našel jeho
  název jen ve vlastní deklaraci a v dokumentech, tedy ani XAML handler, ani
  `nameof`, ani dispatch z řetězce. Jde o jedinou zbývající cestu, která v aplikaci
  aktivovala modul PSScriptAnalyzer. Sdílené pomocníky `InvokePowerShellMethod`,
  `GetPowerShellProperty`, `CleanPowerShellMessage`, `ReadDeclaredModuleVersion` a
  `GetConfiguredPowerShellModulePaths` nadále používají živé cesty, proto zůstaly.
  Odebráno 292 řádků ve dvou souborech a dvě už nepotřebná `using`; chování, UI ani
  nastavení Windows se nemění.
- **Účet API po této odmazdě:** `quality-reviewed-api-retirements.txt` má 521
  záznamů, všech 26 nových řádků (typ, konstruktor, 18 generovaných členů a
  signature `AnalyzeScriptsAsync`) je přesnými řádky baseline a
  `api-compat-gate.ps1` končí `API_COMPAT_OK unreviewed=0
  reviewedRetirements=521 added=133` s exit `0`.
- **Ověření:** Release build `Počet chyb: 0` (Core 26, appka 19 existujících
  upozornění), CoreTests `116/116`, QualityTests `43/43` a `git
  diff --ignore-cr-at-eol --numstat` ukazuje čistě deleční zásah `0 292` / `0 1`.
- **Textová pravidla GPU center native-first:** `GpuDriverService` už tři pravidla
  nepočítá v managed kódu. Normalizace `DriverVersion` z WMI na zobrazovanou verzi
  (`NormalizeVersion`), doplnění základu u odkazu z fóra (`MakeAbsoluteGuru3d`) a
  pořadí dvou rozparsovaných verzí (`IsNewer`) přešly do Rustu jako exporty
  `spanky_normalize_nvidia_version_utf8`, `spanky_make_absolute_guru3d_utf8` a
  `spanky_gpu_version_newer` (`tool_output.rs`). Crate je `13.90.0`, nové ABI
  `spanky_native_version() = 0x000D7F00` a vlastní brána `GpuCodecAbi`; kanonická
  DLL `src\SpankyhoOptimizer\Native` má SHA256
  `D85D250F2AA47EFA0EC03C03C331943442ED1E987CB8CF28AAF73B7370096FD8` a
  `1 056 256 B` (předtím `64F0E42D…` / `1 053 696 B`). Managed pravidla zůstávají
  jako fallback a starší core se jich ani nedotkne, protože brána nepustí nic pod
  `0x000D7F00`; chybějící entry point navíc nechává verdikt managed, na rozdíl od
  předchozího zachycení, které vypnulo celý native core.
- **Parita a měření GPU kodeků:** sonda `devtools/probe-gpu-version-native.ps1`
  končí `GPU_VERSION_PARITY_OK` s `1375` srovnáními a `0` rozdíly; každá jednotka
  UTF-16 prošla každou pozicí, kde pravidlo rozhoduje, a `523 394` odmítnutí je
  pouze abstience (jednotka mimo ASCII, text delší než `4095` unitů, méně než
  pět ciferných znaků, vložený NUL). Za stejného běhu: normalizace `1,63 → 0,36 µs`
  na tvar (= `4,49×`), absolutizace odkazu `0,36 → 0,41 µs` (= `0,89×`) a pořadí
  verzí `0,02 → 0,03 µs` (= `0,46×`). Prokázané je zrychlení jen u normalizace;
  zbývající dva exporty jsou přenos pravidla do jádra, ne úspora času.
- **Rozdělení `RustNativeCore.cs`:** jeden soubor se `8202` řádků rozpadl na čtyři
  partialy (`RustNativeCore.cs` `2736`, `.Probes.cs` `2768`, `.Registry.cs`
  `1360`, `.Signing.cs` `1434`) bez změny chování. Mechanické srovnání multisetů
  řádků s HEAD ukazuje `0` ztracených řádků; všech `30` nových řádků patří
  zapojení GPU kodeků a třem navíc uzavírajícím závorkám partialů.
- **Sloučené stavové dokumenty:** devět souborů (`NEXT_CHAT_HANDOFF.md`,
  `WORK_PROGRESS.md`, `CURRENT_STATE.md`, `RESUME.md`, `PROJECT_STATE.md`,
  `PROJECT_WIKI.md`, `PERFORMANCE_BASELINE.md`, `SESSION_HANDOFF.md`,
  `SESSION_HISTORY.md`) nahradil jediný `STATE.md` se stejnými oddíly. Preflight
  `build-release.ps1` nyní kontroluje verzi v `STATE.md` a nejnovější hlavičku
  `CHANGELOG.md`, `get-live-project-state.ps1` čte ověření SHA256 z release
  checkpointu místo `RESUME.md`, a kotva `SourceArchitectureTests` místo
  `PROJECT_STATE.md` hledá kořen podle `Directory.Build.props`.
- **17.173.0 generátory dokumentů přesunuty do `.ai-state`:** konsolidace devíti
  souborů byla neúplná — `update-build-checkpoint.ps1` (přímá součást release) a
  `resume-state.ps1` zapsaly kořenové `CURRENT_STATE.md` a `RESUME.md` znovu. Oba
  nyní píší do `.ai-state\`; stejné určení dostaly generované `PROJECT_STATE.md`,
  `SESSION_HANDOFF.md`, `PROJECT_WIKI.md` a poznámky z `ui-qa-and-release.ps1`.
  `compact-state.ps1`, `smart-status.ps1`, `session-warm.ps1`,
  `context-quality.ps1`, `continue-project.ps1`, `project-wiki.ps1` a
  `ui-complete-task.ps1` čtou `STATE.md`, přesunuté cesty jsou v `.gitignore` a
  `AGENTS.md` už neodkazuje na sloučené dokumenty. Stejného přesunu se dostalo i
  instruction souborům: `AGENT_RULES.md`, `.kilo/commands/stav.md` a
  `skills/release-build.md` nyní čtou `STATE.md`.
- **17.173.0 důkaz o vydání se ukládá do release checkpointu:**
  `get-live-project-state.ps1` už nevytahuje SHA256 z textu `RESUME.md`, ale čte
  `verifiedRelease` z `.ai-state/LAST_RELEASE_CHECKPOINT.json`, který nově zapisuje
  `update-build-checkpoint.ps1` po vlastním přepočtu hash. Protože checkpoint z
  `17.172.0` vznikl dřív než toto pole, gate hlásil `SHA256_NOT_VERIFIED`, dokud se
  záznam nedoplnil z přepočtené hodnoty shodné s uloženou.
- **17.173.0 `STATE.md` zbaven duplikátů a vtípaných snapshotů:** do konsolidace se
  doslova přepsaly generované bloky `## CURRENT_STATE` a `## RESUME` včetně
  zastaralého `Installed 17.171.0` (live gate ukazuje `17.172.0.0`) a dvakrát se
  opakovaly oddíly Živý stav a Ověření. Prázdná hlavička `## NEXT_CHAT_HANDOFF` a
  duplicity jsou pryč, pod `## WORK_PROGRESS` zůstává `### 17.173.0`,
  `### Poslední změna` a `### Otevřeno`; smazáno 105 a přidáno 27 řádků a
  oddíly Živý stav i Ověření jsou nyní právě jednou.
- **Ověření po této dávce:** Core i appka Release `Počet chyb: 0`, CoreTests
  `116/116`, QualityTests `43/43`, `api-compat-gate.ps1` `API_COMPAT_OK
  unreviewed=0 reviewedRetirements=521 added=133` exit `0` (nové členy jsou
  `internal`, veřejný povrch se nemění), Rust `cargo test --release` `175/175`,
  `cargo fmt --check` a `cargo clippy --release` bez hlášení. UI, nastavení Windows
  ani instalace se neměnily; aplikace se nespouštěla.

## 17.172.0

- DNS benchmark používá pro UDP dotazy native-first Rust transport: IPv4 i IPv6,
  omezený timeout, validace délky datagramu a odpověď bez kopírování do dalšího
  pole. Nové ABI `0x000D7D00`, export `spanky_try_dns_udp_query` a crate `13.87.0`.
  C# používá `ArrayPool<byte>` a span parser; původní `UdpClient` fallback zůstává
  pro starý core nebo nečitelný verdikt. Katalog, cache, cancellation, veřejné API,
  vzhled ani nastavení Windows se nemění.
- UDP parita prošla `7/7` pro IPv4/IPv6, NOERROR, NXDOMAIN, krátkou a prázdnou
  odpověď, velký datagram i timeout; C# wrapper `4/4`. DNS benchmark smoke skončil
  exit `0` (`total=24 alive=15 avgMs=3,6 elapsedMs=2342`). CoreTests `116/116` a
  QualityTests `43/43` prošly; finální NativeCore DLL má SHA256
  `531FF6694407DCAEC46F35304551496DABD5E8760CD1AA4237D573A1B942DB21`.
- Síťová latence je native-first v Rust NativeCore: obecný ICMP echo podporuje
  IPv4, IPv6 i hostname přes Winsock a IP Helper, včetně dokončení IPv6 odpovědi
  přes `Icmp6ParseReplies`. Nové ABI `0x000D7C00`, export
  `spanky_try_icmp_echo` a crate `13.86.0`; managed fallback zůstává pro starý
  core nebo nečitelný verdikt. Cache, single-flight gates, pacing, cancellation,
  sumarizace, UI ani nastavení Windows se nemění.
- Loopback parita prošla `32/32` pro `127.0.0.1`, `127.0.0.2`, `::1` a
  `localhost`, včetně úspěšného nulového RTT a invalid input. CoreTests `116/116`,
  QualityTests `43/43`, readonly service smoke i network cache/cancellation smoke
  prošly; Debug build `17.172.0` je úspěšný.
- Interrupt latency inventář čte `MSISupported`, `DevicePolicy` a
  `AssignmentSetOverride` native-first přes existující dávkové registry ABI
  `0x000D7500`. Na zařízení stačí dva native dotazy; managed fallback zůstává pro
  starý core, chybu přístupu nebo nečitelnou hodnotu. UI, veřejné API ani nastavení
  Windows se nemění.
- Shell profile cache smoke nespouští již redundantní externí A/B benchmark
  parseru `pwsh.exe`. Ověřování chování cache a in-process parseru zůstává
  kompletní; běžné runtime fallbacky, mutace, instalace a interaktivní cesty se
  nemění. Vzhled, veřejné API ani nastavení Windows nejsou dotčené.
- Debug build prošel, `--shell-profile-cache-smoke` skončil exit `0` a stávající
  `SHELL_PROFILE_BATCH_STATIC_GUARD_OK` potvrdil in-process-first smlouvu.
- Vývojové a sestavovací cesty (`TEMP`, `TMP`, NuGet HTTP cache, Core `obj`,
  npm/uv cache) směřují na `%LOCALAPPDATA%\SpankyDevCache` na C:; balíčky NuGetu
  i výstupní cesty projektu zůstávají nezměněné. Přímý `build-dev.ps1` nyní načítá
  stejné prostředí jako ostatní build skripty. Stejný tepelný no-op build měl
  medián `398,3 ms` na V: a `321,6 ms` na C: (`19,3 %` méně). Startup smoke po
  změně měl medián `207 ms` a p95 `216 ms` oproti baseline `195/217 ms`; cache
  proto není vydávána jako runtime zrychlení.

- Uvolňovací brána zakládá testovací fixtury instalátoru v reálném TEMP
  interaktivního uživatele, ne v přesměrovaném vývojovém TEMP. Zvýšený podproces
  si ověřuje kořen přes vlastní `GetTempPath()` a cestu mimo něj odmítne
  fail-closed (exit `32`); pravidla izolace guardu se nemění.

- Zjistění stavu volitelných Windows funkcí má native-first záložní čtení přes
  `DismAPI.dll`: `DismInitialize`, `DismOpenSession`, `DismGetFeatureInfo`,
  `DismCloseSession` a `DismDelete` nahrazují proces `dism.exe`, když WMI
  snapshot není dostupný. Stávající ABI i export zůstávají beze změny; primární
  rychlou cestou zůstává CIM. Parita vrátila
  `VirtualMachinePlatform=1`, `HypervisorPlatform=2` a `SMB1Protocol=2`; primární
  CIM zůstal na mediánu `597,36 ms` oproti baseline `593,13 ms`, zatímco
  paralelní procesový fallback měl `1 850,37 ms` a přímé DISM API `756,25 ms`.
  Vzhled, UI ani nastavení Windows se nemění.

- Průchod USER TEMP při úklidu (`SafeTempCleanupService.Scan`) je native-first
  přes nové Rust ABI `0x000D7E00` a export `spanky_sweep_temp_files_utf8`
  (`temp_sweep.rs`, crate `13.88.0`): jediná enumerace `FindFirstFileExW` nese
  atributy i délku, takže odpadá dvojí zjišťování metadat na soubor. Again-check
  před smazáním a potvrzení absence po smazání zůstaly; export vrací jen
  počítadla, žádné cesty přes FFI a nemá sizing mód, protože `delete` je mutace.
  Managed průchod zůstává fallback. Sonda `devtools/probe-temp-sweep-native.ps1`
  tiskne `PROBE_PARITY_OK` (preview `30,4 → 4,9 ms`, clean `80,7 → 52,7 ms`,
  `0` DIFF, ochranné adresáře a junction zachovány).

- Rekurzivní průchod pro agregovaný rozměr adresáře
  (`spanky_get_directory_usage_utf8`, stávající export, žádné nové ABI) nyní
  expanduje frontu adresářů až čtyřmi čtenáři přes `std::thread::scope` a
  `Queue` s `Mutex`/`Condvar`; malá fronta zůstává jednovláknová, mělký strom
  tedy za nitky neplatí. Součet nezávisí na pořadí návštěvy a při pádu čtenáře
  nebo zrušení průchod vrací `None`, takže volající drží vlastní výsledek a
  nikdy nevznikne podhlášení. `DIRWALK_PARITY_OK trees=5`: `%TEMP%`
  `85,9 → 27,2 ms` (`3,16×`), registr LocalAppData `941,9 → 325,5 ms` (`2,89×`,
  92 672 souborů), `pnpm` store `2,59×`, NuGet `1,01×` a Explorer `0,98×`;
  varianta `FindExInfoBasic` + `FIND_FIRST_EX_LARGE_FETCH` dala jen
  `0,94–1,41×` a byla vrácena. Crate `13.89.0`.

- Odstraněn prokazatelně nepoužívaný C# kód: `1 444` řádků a `61,3 KB` v
  `64` souborech, včetně celého `ShellToolkitService.cs` (`542` řádků, jediná
  vazba byla vlastní deklarace) a `95` členů v HEAD-čistých souborech (winget
  toolkit, náhledy kurzorových schémat, LianLi efekty, NIC detaily, watchdog
  smyčka, mrtvé konstanty AI politik, `ProcessRunner.StartBackground` a
  `StartManaged`, cache counter v `DiagnosticsTelemetry`) a
  `WindowsActions.ClearTempAsync`, jež bez volajících mazala celý USER TEMP bez
  časového limitu a bez ochrany cache adresářů. Skan přes `src`, `tools`,
  `devtools` a kořenové skripty zohlednil i řetězce a `nameof`. Přidáno `68`
  záznamů do `quality-reviewed-api-retirements.txt`; plánované cesty návratu
  (`RestoreBalancedPowerPlanAsync`, `ClearFileDialogHistory`,
  `RestoreUiBaselineAsync`) ponechány.

- Vše ověřeno Release buildem s `0` chybami, CoreTests `116/116`, QualityTests
  `43/43` a `cargo test --release` `175/175` se čistým clippy i fmt; diff mrtvého
  kódu je po `git diff --ignore-cr-at-eol --numstat` čistě deleční. Veřejné API,
  UI, vzhled ani nastavení Windows se nemění.

## 17.171.0

- NativeCore rozšířen o další read-only backend cesty pro procesy, telemetrii,
  inventáře, textové kodeky a čtení logů; crate `13.85.0`, ABI `0x000D7B00`.
  Veřejné rozhraní, UI a nastavení Windows zůstávají beze změny.
- Runtime závislost na externím PowerShellu je dále snížená: shell profile probe,
  stav a moduly, kontrola WinGet klienta i existující `Install-PSResource` se
  standardně ověřují ve společném in-process runspace. Externí `pwsh` zůstává jen
  pro instalace, mutace a infrastrukturní fallback.
- Odstraněny redundantní fallbacky a prokazatelně nepoužívané cesty bez oslabení
  bezpečnostních, rollbackových a fail-closed kontrakt. Vzhled ani chování UI se
  nemění; čtyři AC `Never` zůstávají zachované.
- Ověřeno Release buildem, CoreTests 116/116, readonly release Core gate 24/24,
  QualityTests 43/43 a cílenými PowerShell smokes. Striktní release brána dále
  ověřuje installer, startup, UI a read-only service policy.

## 17.170.0

- Chybějící logo AppX/Store balíčku teď doplní obecný fallback na standardní
  soubory `assets` v NativeCore i ve stávající managed cestě. Native resolver
  přijímá i prázdnou relativní cestu; ABI `0x000D7100` a crate `13.75.0` zůstávají
  beze změny. Vzhled, UI ani nastavení Windows nejsou dotčené.
- Fallback ověřen přímými native i managed probe na dočasném balíčku
  s `assets/icon.png` i chybějícím logem. Managed build, startup/section/Debloat
  smoky a CoreTests 116/116 prošly; aktuální balíček `OpenAI.Codex` v systému
  není přítomen.
- Odstraněn prokazatelně nepoužívaný C# a RuntimeHost kód včetně osiřelých
  helperů; veřejné ABI, fallbacky, UI a nastavení Windows zůstávají beze změny.
  CoreTests 116/116 a QualityTests 43/43 prošly.

## 17.169.0

- AppX/Store inventář v Debloateru je native-first v NativeCore: výčet balíčků,
  názvy, identity, framework/resource příznaky, kořeny instalace i logo cesty
  pocházejí z WinRT. Paralelní čtení metadata má šest workerů, zachovává pořadí
  řádků a respektuje cancellation. Vzhled, cache i chování UI zůstávají beze změn.
- Nové ABI `0x000D7100` a exporty `spanky_get_installed_app_rows_utf8`,
  `spanky_find_installed_package_utf8` a `spanky_resolve_installed_app_logo_utf8`,
  crate `13.75.0`. Neúplný výčet nebo chyba metadata vrací fallback; potvrzená
  absence balíčku je samostatný platný verdikt. Odstraňování balíčků zůstává
  managed a read-back po mutaci zůstává fail-closed.
- Parita na živém systému: 81/81 řádků snapshotu, 81/81 logo cest a 594/594
  cílených lookup bez rozdílů. Smoke s novým i starým NativeCore, CoreTests
  116/116 a QualityTests 43/43 prošly. Nastavení Windows se neměnila.

## 17.168.0

- Startup audit čte jméno podpisovatele NativeCore přímo z vloženého certifikátu,
  bez `WinVerifyTrust` a bez změny významu `Signed`/`Unsigned`. U skutečných PE
  se zkouší jen jejich možný embedded podpis; ostatní formáty i nejasné verdikty
  ponechávají stávající managed fallback. UI ani nastavení Windows se neměnily.
- Nové ABI `0x000D7000` a export `spanky_authenticode_signer_utf8`, crate
  `13.74.0`. Stejné `SimpleName`/`Subject` chování jako `CreateFromSignedFile`;
  žádné ověřování důvěry řetězce ani revokací.
- Na 14 startup cestách měly 30 párových průchodů nula rozdílů: finální medián
  `81,724 → 16,136 ms` (`5,07×`), alokace `40 224 → 584 B`. Osm čistých cold
  párů dalo medián `102,582 → 31,632 ms` (`3,24×`) a `41 416 → 856 B`;
  poškozená podepsaná kopie měla stejný verdikt.

## 17.167.0

- Agregát USB/HID power nastavení teď čte NativeCore přímo přes registry API:
  rodiče zůstávají otevřené, názvy podklíčů se streamují a běžná DWORD cesta
  nealokuje textové seznamy. Starší nebo neodpovídající core ponechává
  stávající managed fallback; prázdný výsledek `0/0` je platná odpověď.
- Nové ABI `0x000D6F00` a export `spanky_get_usb_hid_power_counts`, crate
  `13.73.0`. Výstupy se zapisují jen po úplném průchodu; nejasný verdikt
  nevrátí částečný počet.
- Řízené A/B na 120 párech v obou pořadích: `80/9` bez rozdílů, paired median
  `0,6577×` a `0,6681×`. Medián alokací managed strany klesl z `113 848 B`
  na `1 704 B`; UI a nastavení Windows se neměnily.

## 17.166.0

- NativeCore čte MediaConnectState, RSS, RSC a Selective Suspend ve dvou
  paralelních cestách, každé s vlastním `IWbemServices` spojením. Sdílený COM
  pointer se nepoužívá; ABI, TSV formát a kódy `-3/-2/-1` zůstávají nezměněné.
- Řízené A/B na stejném adaptéru: teplá cesta 57,350 → 31,471 ms (1,86×),
  A/A paired median 0,992×. Chladné první volání 76,758 → 114,263 ms, takže
  uplatnění přínosu navazuje na existující startup prewarm.
- Výstupy jsou shodné pro aktivní adaptér, chybějící adaptér i název s uvozovkou;
  mezi 16 párovanými běhy nebyl žádný rozdíl.

## 17.165.0

- Snapshot procesů s working set a CPU čítači čte NativeCore jediným
  `NtQuerySystemInformation` pásem: jméno, PID, velikost working setu, počet
  vláken, CPU čas i creation time pocházejí ze stejného okamžiku. Původní
  Toolhelp/OpenProcess cesta zůstává jako fallback; ABI a exporty jsou nezměněné.
- Runtime ověřuje rozložení Windows struktury na vlastním procesu, aby se při
  neznámém Windows ABI nevracely nesprávné čítače. Parita historie i adaptivní
  historie včetně abandon/commit prošla pětkrát za sebou bez rozdílů.
- Řízené A/B staré a nové DLL: režim 6 13,568 → 4,471 ms (3,03×), režim 3
  15,132 → 4,338 ms (3,49×), adaptivní režim 8 16,299 → 4,918 ms (3,31×;
  paired median 3,17×). A/A kontrola měla paired median 0,996×.

## 17.164.0

- Presence-only dotazy na procesy v NativeCore čtou přímo
  `NtQuerySystemInformation` místo vykreslení celé Toolhelp tabulky do TSV.
  Dvojfázové ABI, filtrování jmen, prázdné výsledky a fail-closed chování
  zůstávají nezměněné; cesta s working-set a CPU čítači zůstává na Toolhelp.
- Řízené A/B na stejných vstupech: agregátor 7,699 → 3,844 ms (2,00×),
  identity procesů 7,627 → 3,975 ms (1,92×).

## 17.163.0

- Tray hover popup se opět zavírá po odjetí myši: konstanty
  `NIN_POPUPOPEN/NIN_POPUPCLOSE` v Rust hostovi byly 0x0404/0x0405, ale shell
  (shellapi.h) posílá `WM_USER + 6 / + 7` (0x0406/0x0407) — událost zavření
  se nikdy neMATCHla a karta zůstávala otevřená, dokud uživatel neklikl.
  Zarovnáno se SDK i s C# servisním kontraktem; devtools smoke
  (`test-fan-tray-hover.ps1`) není součástí release brány, proto to
  validace nezachytila.

## 17.162.0
## 17.162.0

- Freshness kontrol hardware telemetrie přešly na **mtime souboru** (OS značka)
  místo embedovaného `UpdatedUtc`: host procesy pozorují SystemTime s
  per-process posunem (měřeno: konstantní −16h41m = uptime v okamžiku startu
  procesu), takže porovnání dvou „hodin" nikdy neprošlo a fallback teploty
  v agentovi selhával. C# `TryReadFreshCore` i Rust `try_read_fresh` teď
  porovnávají stáří snapshotu vůči souborům, které OS samo označkuje
  (cache write time; zdravotní JSON agenta jako „now" marker). Tím
  provisioning prochází (exit 0) a agent přebírá teplotu z mostu.

## 17.161.0

- Nalezen a opraven kořenový bug hardware bridge: `full_path` v Rust hostovi
  předával `GetFullPathNameW` cestu **bez nulového terminátoru** — API četlo za
  konec vektoru a očekávaný registrační stamp obsahoval odpad z haldy
  (přes log: stamp končil `exe??`). Most se proto lákal na první iteraci smyčky
  a nikdy nezveřejňoval snapshot; provisioning vždy hlásil `ready=False`.
  Vstup se teď nulou ukončuje (kódovací konvence projektu). Ověřeno v SYSTEM
  contextu: most s opravou běží a zveřejňuje čerstvý snapshot s teplotou
  (`CpuTempC≈53 °C` přes PawnIO).

## 17.160.0

- Hardware bridge host má sledovatelný životní cyklus: READY (včetně dostupnosti
  senzorového backendu a očekávaného stampu), LOOP_BREAK (zrušeno vs. nesou-
  hlasá registrace), REGISTRATION_MISMATCH (skutečně přečtený vs. očekávaný
  obsah) a STOPPED se zapisují do modulu `setup`, protože INFO záznamy hot
  hardware modulů se mimo performance diagnostiku zahazují — bez nich bylo
  tiché ukončení mostu nediagnostikovatelné.

## 17.159.0

- Hardware telemetrie bridge znovu funguje. Tři vzájemně provázané bugy
  zabránily tomu, aby most host po startu zůstal běžet a zveřejňoval
  snapshot: (1) Rust host čte a zapisuje bridge data v `SpankyhoOptimizer`
  bez mezery — přesně tam, kam kouká spravovaná čtečka (dosud míchal cestu
  instalačního adresáře s mezerou a datovou cestu bez ní); (2) chybějící
  registrační stamp se vyhodnocoval jako odlišná registrace
  (`read_registration` vracel pro neexistující soubor prázdný řetězec místo
  „bez registrace“), takže se smyčka mostu zlomila na první iteraci a proces
  čistě skončil; (3) provisioning v Rust hostovi pletl ověřenou neexistenci
  úlohy s nezjistitelným čtením — nový tri-state verdict umožňuje vytvoření
  na čerstvém stroji, Unverifiable zůstává fail-closed.
- Rozhraní bridge (úloha `\SpankyhoOptimizer-HardwareTelemetryBridge`,
  SYSTEM principal) zůstává beze změny; opravené chování ověřeno na živém
  systému: úloha Ready, most proces běží a zveřejňuje čerstvý snapshot.

## 17.158.0

- Tray znovu ukazuje teplotu CPU: PawnIO moduly (`AMDFamily17`, `IntelMSR`,
  `LpcIO`) se nyní nasazují s releasem do `assets\pawnio\modules` vedle
  Rust hosta a jsou součástí fingerprintu payloadu. Bez nich senzory
  nemohly číst teplotu — agent hlásil `CpuTempC:null` a `SensorFallback`,
  tray varování a popup bez dat. (Moduly se předtím nikdy nenasadily,
  teplota nebyla dostupná ani na vývojové verzi.)
- Opravena registrace fan agent úlohy v Rust hostovi: `current_user_sid`
  porovnával `Error::code().0` (plný HRESULT) s holým Win32 kódem 122, takže
  úmyslný size-probe `GetTokenInformation` (ERROR_INSUFFICIENT_BUFFER,
  0x8007007A) padal jako skutečná chyba. Porovnává se teď plný HRESULT.

## 17.157.0

- Hardware bridge provisioning je opravitelný i na čerstvém stroji: nový
  `TaskRegistrationVerdict` rozlišuje ověřenou neexistenci úlohy od
  nezjistitelného čtení. Původní cesta pro nahrazení vyžadovala ověření
  EXISTUJÍCÍ úlohy, takže tam, kde žádná nebyla, se bridge úloha nikdy
  nevytvořila a instalace končila exit 42. Nezjistitelný stav zůstává
  fail-closed.
- Provisioning je nyní sledovatelný: `EnsureRegisteredBestEffort` loguje vstupy
  brány (elevace, existenci, trusted path) a průběh provádění. Diagnostika jde
  do modulu `setup`, protože INFO záznamy hot hardware modulů se mimo
  performance diagnostiku zahazují — předchozí tlumené selhání bylo
  neodladitelné.

## 17.156.0

- Rust `SpankyhoOptimizer.RuntimeHost.exe` je nyní Windows GUI subsystém
  (`#![windows_subsystem = "windows"]`): naplánovaná úloha ho spouští v
  uživatelské relaci a přepnutý konzolový subsystém z 17.155.0 blikal prázdným
  černým oknem konzole. Sondy komunikují exit kódy, logy jdou do souborů —
  žádný konzument stdout tím neutrpí.
- `--provision-hardware-bridge` se zpracovává v `Program.Main` před WinUI
  startem (stejný vzor jako `--background-update`) místo v `App.OnLaunched`.
  Instalátor dává provisioning 12 s; čerstvě nainstalovaná WinUI aplikace
  (AV skeny, JIT) se k původní větvi nedostala včas, takže instalace končila
  exit 42 a bridge úloha se nikdy nevytvořila. Mrtvá větev v `App.cs` byla
  odstraněna.

## 17.155.0

- RuntimeHost je plně přepnutý na Rust: release pipeline staví nativní
  `SpankyhoOptimizer.RuntimeHost.exe` (cargo, izolovaný target, `--locked`) a
  spravovaný projekt `SpankyhoOptimizer.RuntimeHost` byl odstraněn; v instalaci
  už chybí jeho `.dll`, `.deps.json` a `.runtimeconfig.json`. Host exe nese
  vloženou verzi `VERSIONINFO` (nový `build.rs`, binární `.res` bez `rc.exe`),
  verze pochází výhradně z `Directory.Build.props`. Host cache je nezávislá na
  GUI publish a klíčuje se na přesné bajty `Spanky.NativeCore.dll`; změna jen
  v hostích zdrojích se publikuje bez přepublikování GUI. Rozhraní (příkazy,
  název procesu, staging cesty) zůstává beze změny. Poznámka: samostatný nativní
  exe je větší než bývalý spravovaný wrapper, celá instalace se proto mírně
  zvětšila.
- Power profile apply drží rollback původních AC hodnot existujícího plánu,
  obnovuje je v opačném pořadí a ověřuje read-back. Jeden řízený retry cílového
  zápisu předchází dočasnému nesouladu; nepotvrzená oprava už nevrátí falešný úspěch.
- Desktop `CoreMin=100`, notebook `10`, `PERFDECPOL=1`, EPP/thresholds/boost a čtyři
  AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE`) jsou sjednocené
  mezi apply, read-back, UI popisky, guardem i runtime self-healem.
- Synchronní aktivace power profilu čeká na skutečný read-back místo pevné 450 ms
  pauzy; aliases se resolvují jednou, AWAYMODE má GUID a latency hints jsou ověřované.
  Souhrn profilu odpovídá `Rocket / Single`.
- Nouzová teplotní hranice 90 °C byla kompletně odstraněná; thermal guard parita
  `1260/1260` měla `0` rozdílů.
- AI `BuildPrediction` skládá finální text bez mezilehlých stringů. Parita `420/420`
  v `cs-CZ` i `en-US`, měření `0,9417×` a alokace `344 → 240 B` (`-30,2 %`).
- Quiet-window append i epoch výpočet používají existující `ArrayPool` buffery;
  queue limit, UTC pravidla, native-first a fallback pořadí zůstávají.
- Workload forecast statistiky se invalidují při změně modelu. Izolované měření
  `GetStatistics` 300 000× kleslo z `44,63` na `3,18 ms`; nejde o celou aplikaci.
- `build-state.ps1` v rámci jednoho build procesu sdílí source snapshot a obsahové
  SHA-256; XAML reuse kontrola neprochází `bin/obj` ani zbytečně nehledá intermediate
  XAML assembly. `Get-SpankyHashForFiles` používá statické SHA-256 API a jeden
  `StringBuilder`; A/B celého fingerprintu `114,91 → 80,21 ms` (`1,433×`), alokace
  `22 435 680 → 21 522 976 B` (`-4,1 %`), všech pět hashů zůstalo stejných.
- WinUI XAML výstupy se opakovaně používají jen po ověření SHA-256 vstupů i výstupů;
  při jakékoli změně target spadne do původních XAML passes. Finální Debug audit:
  cache `605,6 ms`, reuse `5 528,3 ms`, běžný build `19 906,1 ms` (`72,2 %` úspory);
  Release A/B `5 189,5 → 20 977,1 ms` (`~75,2 %`), v obou případech binární shoda.
  Audit má povinný warm-up, protože existence stampu nedokazuje jeho čerstvost.
- Full Smoke slučuje dvě cache kontroly do jednoho readonly procesu a zbylé tři krytí
  ponechává uvnitř stávajícího Full Smoke; dedup guard hlídá všechny odstraněné body.
  Počet samostatných app procesů klesl `40 → 36`, timeouty `30/120 s` zůstaly.
  Resource bundle `1 682,8 ms`, Full Smoke `14 388,8 ms`; nejde o celou Full cestu.
  Změna `build-test.ps1` nebo `build-state.ps1` invaliduje test cache.
- Ověřeno: quick smoke `7,96 s`, CoreTests `116/116`, QualityTests `43/43`,
  readonly smokes exit `0`, workflow SelfTest úspěšný, `cargo check` úspěšný,
  Debug installer `0` chyb a `0` upozornění. Celá `-Full` cesta nebyla spuštěna,
  protože obsahuje mutující power-plan guard/apply branže.
- Source `17.155.0` zůstává nevydaný; VerifiedRelease a Installed zůstávají `17.154.0`.

## 17.154.0

- Winget Software Updater je kompletně odstraněn: služba, UI, CLI větve, veřejné
  install/upgrade helpery, native parser/export i release/build smokes. Aktualizace
  Optimizeru, Spicetify, Oh My Posh, Shell Toolkit, katalog a Winget health check zůstaly;
  61 odstraněných public API je zaevidovaných.
- Native TCP čtení `spanky_get_tcp_global_state` přináší RSS, auto-tuning a ECN bez
  procesu, scalar ABI `0x000D6D00`. Kompletní veřejný `netsh` snapshot a managed
  fallback zůstávají; UI má samostatný native flight.
- Cursor `AnimatedRoleCount` je slabě memoizován; bundled cursor a wallpaper náhledy
  sdílejí omezené `BitmapImage` zdroje. Quiet-window append a epoch calculation jsou
  jeden native export `0x000D6E00`; managed queue, fallback a veřejné API zůstávají.
- Activity capture přímo mapuje už seřazený native top 30; druhé C# řazení, starý
  ranking export/wrapper i interní CLI benchmark jsou pryč. Native mode 4 drží
  bounded top 30 se stabilním tie-orderem a odkládá UTF-16 dekódování jmen až na výstup.
- `NtQuerySystemInformation` začíná na 256 KiB `MaybeUninit` bufferu a používá
  grow-only hint až do 64 MiB. ABI ani managed fallback se nemění.
- Rust telemetry sdílí `copy_units`, `ordinal_contains_units` i `borrow_utf16_units`
  přes `net_semantics`; tři kopie alokačního helperu, dvě contains kopie a lokální
  UTF-16 `text` wrappery jsou pryč. ABI `0x000D6E00` se nemění; CPU probe
  `4096` scénářů/`262144` addů a GPU probe `4096` scénářů/`131072` addů měly `0` rozdílů.
- `normalize_process` už nepřevádí název přes `Vec<u16>` a druhý `String`, ale vrací
  půjčený `&str`; ABI i verdikty se nemění. Helper A/B měl medián `425,4259 → 16,2712 ms`
  (`26,14×`) a `7 100 000 → 0` alokací. Srovnatelná FFI dvojice byla
  `157 908 → 42 597 ms` (`3,71×`); jde o tuto cestu, ne o celkovou rychlost aplikace.
  Rozšířená parita `692 224` scénářů měla stejný hash `52954F18E7A383B1` i stejné počty verdiktů.
- `borrow_utf16_capped` validuje NUL-terminované UTF-16 bez alokace a šest AI exportů
  teď používá půjčené jednotky: workload classify, trusted overhead, fan bias,
  EPP window retry, foreground comparable a managed-task restore. ABI i fallback zůstávají.
  Parita celkem `725 968` scénářů měla `0` rozdílů. Srovnatelné FFI A/B (`200000×7`):
  classify `42,3982 → 13,1375 ms` (`3,23×`), trusted `34,8928 → 16,3392` (`2,14×`),
  fan `30,4031 → 17,5889` (`1,73×`), EPP `17,2148 → 10,4977` (`1,64×`),
  foreground `27,8989 → 8,5869` (`3,25×`), task `21,0717 → 7,9999` (`2,63×`).
  Jde o měření těchto cest, ne o celkovou rychlost aplikace.
- Activity probe: `4096` scénářů, `513305` řádků, `0` rozdílů; staré řazení
  `26 800 → 9 465 ms`, alokace `27 840 040 → 14 880 040 B` (součty za `rounds=20000`).
  Kontrolovaný A/B `500×7`: `9,6503 → 9,2662 ms/snapshot`, ratio `0,9602`.
  Nejde o celkovou rychlost aplikace.
- Task Scheduler předkontrola boot/logon triggerů přes `Definition/Triggers/Type`
  držela paritu `253` řádků a `62` startup (`3BAFA249…EDD42`), ale medián `550 ms`
  oproti baseline `230 ms` (`2,39×` pomalejší). Experiment byl plně vrácen.
- `IsProtectedPackageName` už používá předpočítané tečkové prefixy bez LINQ alokací.
  Benchmark po inicializaci třídy nad `113` skutečnými balíčky a `22 600` voláními
  dal medián `12,462 → 3,785 ms`
  (`3,29×`), alokace `29 544 000 → 0 B` a `0` rozdílů ve verdiktech. Ostatní velké
  Debloater cesty už byly uzavřené auditem.
- Po zero-copy UTF-16: Rust `175/175`, CoreTests `116/116`, QualityTests `43/43`;
  vynucený Debug build `0` chyb, startup/section `3,48/3,89 s`, `test-quick` `7,54 s`.
  Parita `725 968` scénářů měla `0` rozdílů; kontrolní hashe `35B081BDFBE624A5`,
  `459572E8F5030971` a `3EB9E2F4C83B4AEF`. Clippy `0` varování a cílený rustfmt prošly.
- NativeCore crate `13.70.0`, ABI `0x000D6E00`, SHA
  `FDAE7822C024D3270801210E8A93831E5370B1D93D5B5C0A14BC37C2DDDDF473`
  (`864 768 B`). UI, XAML, vzhled, hlas, čtyři AC `Never` i nastavení Windows se neměnily.
- `shrink-anything` audit odstranil `1 457` řádků prokazatelně nepoužívaného kódu
  v 25 souborech: mrtvé overview karty/grafy, animace, UI větve, `SelectedFixer`,
  `GameReady`, šest osiřelých AI smoke metod, čtyři interní helpery, nepoužité
  installerské stavy, binary registry reader i zastaralý generátor ikon.
  `RegistryBatchScope.TryReadBinary` je zaevidované API retirement; používané
  katalogové method groups, CLI policy smokes i veřejné API s možným externím voláním zůstaly.
- Overview range-label guard je po odstranění nevolaného chart builderu zápornou kontrolou,
  aby se `BuildOverviewPerformanceChart`, `SetOverviewRange` a jejich label pole nevracily;
  ostatní render/cache guardy zůstávají.
- Po úklidu měly aplikace i installer `0` chyb; CoreTests `116/116`, QualityTests `43/43`,
  startup/section smokes `7,89 s`, cílený auto-watch check i release UI bundle `32/32`
  prošly. Po zkonzolidování helperů byl srovnatelný běh `8,20 s`.
  Fresh shrink scan: `904` souborů, `217 038` řádků; safe nálezy jsou pouze
  oprávněná Coyote discovery a používaná Rust závislost `windows-core`. Tři skupiny
  identických Rust helperů jsou zkonzolidované; ostatní duplicity nebyly automaticky sloučeny.
- API gate přijal `215` reviewed retirements; globálně zatím hlásí `54` nesouvisející
  unreviewed odstranění a `135` přidání. Nové `TryReadBinary` retirement není unreviewed.
- Strict release `RELEASE_OK` pro `17.154.0`: readonly Core `24/24`, Quality `43/43`
  i release UI/service/full smokes prošly. Compact installer
  `A4BA9479D8BA4BD1CAC6F697EB0BBF78460526A4527021192197649456279688`
  (`49 341 398 B`) je na ploše jako jediný installer.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.154.0.0`, HKLM `17.154.0`,
  NativeCore SHA `FDAE7822C024D3270801210E8A93831E5370B1D93D5B5C0A14BC37C2DDDDF473`.
  Source po bráně postupuje na `17.155.0`.

## 17.153.0

- Inventář sedmi PowerShell modulů už při standardní instalaci PowerShell 7
  nezpouští `pwsh.exe`. Stejná ověřená filesystemová logika jako u statusu čte
  `PSModulePath`, versionované adresáře a neversionované `.psd1` manifesty.
- Při chybějícím standardním PowerShellu, neznámé podobě manifestu nebo
  nestandardním prostředí zůstává původní procesní fallback. Single-flight,
  45s TTL cache, pořadí modulů a prázdné verze u nenainstalovaných modulů se nemění.
- A/B probe měla `0` rozdílů u všech sedmi modulů. V tomto prostředí byl medián
  `3,11 ms` oproti `518,19 ms` u `pwsh` fallbacku a p90 `12,00 ms` oproti
  `526,04 ms`; alokace klesly `58 384 → 43 736 B`. Jde o měření této cesty,
  ne o celkovou rychlost aplikace.
- Build, CoreTests `116/116` a QualityTests `43/43` prošly. Žádné Rust zdrojové
  soubory, ABI, UI, XAML, vzhled, hlas, čtyři AC `Never` ani nastavení Windows se neměnily.
- Strict release `RELEASE_OK` za `127,38 s` (end-to-end `154,17 s`); readonly Core
  `24/24`, Quality `43/43` a release UI/service/full smokes prošly. Compact installer
  SHA `66D9946FD5E285CD4738CB0891DB42285B182B77ECF7D1B11AC7B76F43D02F09`.
- Instalace exit `0`; EXE/Core/RuntimeHost `17.153.0.0`, HKLM `17.153.0`.
  NativeCore SHA `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`
  (`880 640 B`) sedí se zdrojem; ABI `0x000D6C00` zůstalo beze změny.
- Nainstalovaný `--powershell-status-cache-smoke` skončil exit `0`; source po bráně
  postupuje na `17.154.0`.

## 17.152.0

- `TaskExecutableMissing` čte první `<Command>` z task XML novým native exportem
  `spanky_read_task_command_utf8`. NativeCore crate `13.68.0`, ABI `0x000D6C00`;
  jednou se otevře soubor do limitu `1 MiB`, podporují se UTF-8 i UTF-16 LE/BE
  s BOM, case-insensitive tagy, stávající HTML dekodér, trim whitespace a uvozovek.
- Neplatné kódování, chybějící tag, příliš velký soubor nebo starší ABI vrací
  `-1` a zachovává původní managed čtení. `Environment.ExpandEnvironmentVariables`,
  `Path.IsPathRooted` a finální `File.Exists` zůstávají beze změny v C#.
- Probe měla `10/10` syrových i finálních shod na skutečných task XML, `7/7`
  syntetických shod a správný fallback pro nevalidní UTF-8. Sizing i krátký buffer
  vracely `79 B` včetně terminátoru; detekce chybějícího executable zůstala `1`.
- Ve třech opakovaných bězích po 300 střídavých párech byl native medián přibližně
  `1–2 %` pomalejší a p90 `2–3 %` rychlejší; alokace klesly `179 752 → 23 960 B`
  (`86,7 %` méně). Jde o měření této cesty, ne o celkovou rychlost aplikace.
- Rust `186/186`, cargo check/Clippy, cílený rustfmt, build, CoreTests `116/116`,
  QualityTests `43/43`, `--full-smoke` i `--release-service-smoke` prošly.
- Strict release `RELEASE_OK` za `133,44 s`; readonly Core `24/24`, Quality `43/43`
  i release UI/service/full smokes prošly. Compact installer SHA
  `DF9AD5027FA40221DB18AD6A26E8EE9D86B72E42DAC5E239C977FAC7DBDB5B16`.
- Read-back EXE/Core/RuntimeHost `17.152.0.0`, HKLM `17.152.0`, NativeCore SHA
  `A520AEF410CE59B104EFF400715CEB37B5924BEDE40AC7F04DB8B769F84E175C`
  (`880 640 B`), runtime ABI `0x000D6C00`; instalace exit `0`, nainstalá parita
  `10/10` syrových i finálních řádků. Zdroj po bráně postupuje na `17.153.0`.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.151.0

- Adaptivní výčet třetích Auto služeb používá nový native export
  `spanky_get_auto_service_rows_utf8`. NativeCore crate `13.67.0`, ABI
  `0x000D6B00`: jeden průchod `HKLM\SYSTEM\CurrentControlSet\Services`, relativní
  registry handly a výstup `name\timagePath\n` pro všechny služby s `Start=2`.
- `ImagePath` zůstává syrový včetně `REG_EXPAND_SZ`; stávající C# filtry,
  `ToLowerInvariant`, expandování a whitelist zůstávají beze změny. Při chybě,
  nepodporovaném druhu hodnoty nebo starším ABI se použije původní managed enumerace.
- Parita je `85/85` syrových Auto záznamů i `25/25` finálních řádků. Ve 300
  střídavých párech klesly alokace `267 616 B → 43 568 B`; medián `9,79 ms → 9,30 ms`
  je jen mírný rozdíl, proto se nejedná o tvrzení o výrazném zrychlení aplikace.
- Sizing i krátký buffer vracely `5 738 B` včetně terminátoru. Rust `186/186`,
  cargo check/Clippy, cílený rustfmt, build, CoreTests `116/116`, QualityTests
  `43/43`, `--full-smoke` i `--release-service-smoke` prošly.
- Audit `DirectorySizeSafe` na skutečném `CrashDumps` našel 10 souborů, 56 MB
  a medián `0,355 ms`; pro zlomek milisekundy se nové ABI nevytváří.
- Strict release `RELEASE_OK` za `122,14 s`, end-to-end `151,27 s`; readonly Core
  `24/24`, Quality `43/43`, full smoke a release service/UI smokes prošly.
  Compact installer SHA `E0404D4BDA447F62E9D4CE15E9531045B87BE6713646F9C55B7CF476BD382F06`.
- Read-back EXE/Core/RuntimeHost `17.151.0.0`, HKLM `17.151.0`, NativeCore SHA
  `D4193A56C61780FE01322CBD133FB1869F420090334207F54B6AAA271E90BB71`
  (`869 376 B`), runtime ABI `0x000D6B00`; instalace exit `0`, nainstalá parita
  `85/85` syrových i `25/25` finálních řádků. Zdroj po bráně postupuje na `17.152.0`.
- Žádné live zápisy registry, UI, XAML, vzhled, hlas, power plán ani nastavení Windows se neměnily.

## 17.150.0

- Adaptivní kontrola shell handlerů používá nový native export
  `spanky_get_shell_handler_rows_utf8`. NativeCore crate `13.66.0`, ABI
  `0x000D6A00`: jeden průchod čtyřmi `ContextMenuHandlers` roots, relativní
  registry handly, striktní textové hodnoty, rozbalení `REG_EXPAND_SZ` a limity.
- Výstup nese `clsid\tpath\n` pro každou neprázdnou registraci. Chybějící
  `InprocServer32` je `-`; neúplná odpověď vrací `-1`/`null`, takže oba původní
  managed skeny zůstávají fallbackem. Duplicity i `Path.IsPathRooted`/`File.Exists`
  zůstávají ve stávající C# rozhodovací logice.
- Probe našla `19/19` stejných řádků a stejné výsledky `1` stale / `5` duplicit.
  Ve 200 střídavých párech byl medián `4,68 ms → 2,83 ms`, p90 `5,58 ms → 3,49 ms`
  a alokace `43 232 B → 17 712 B`; jde o tuto cestu včetně reflection overhead,
  ne o celkovou rychlost aplikace.
- Sizing vrátil `1 431 B` včetně terminátoru, zápis `1 430 B`/`19` řádků. Rust
  `186/186`, cargo check/Clippy, cílený rustfmt, build, CoreTests `116/116`,
  QualityTests `43/43`, `--full-smoke` i `--release-service-smoke` prošly.
- Strict release `RELEASE_OK` za `133,40 s`, end-to-end `164,69 s`; readonly Core
  `24/24`, Quality `43/43`, full smoke i release service/UI smokes prošly.
  Compact installer SHA `65DC06A72C101D9EA551EC05EFE277AAC2DD1F540E7C8CC8B352C554C467E206`.
- Read-back EXE/Core/RuntimeHost `17.150.0.0`, HKLM `17.150.0`, NativeCore SHA
  `51D18D210958DA5925F11D6DA4D7E957847A6472857194163F02894760AD5BDC`,
  runtime ABI `0x000D6A00`; instalace exit `0`, native rows `19`, stale `1`, duplicates `5`.
  Zdroj po bráně postupuje na `17.151.0`.
- Žádné live zápisy registry, UI, XAML, vzhled, hlas, power plán ani nastavení Windows se neměnily.

## 17.149.0

- Cílené čtení několika stavů Windows služeb používá nový native export
  `spanky_query_service_statuses_utf8`. NativeCore crate `13.65.0`, ABI
  `0x000D6900`: jeden cached SCM manager, `OpenServiceW` + `QueryServiceStatus`,
  přímé mapování stavů `1..7` a absent `0` pro chyby `1060` i `203`.
- C# wrapper deduplikuje jména, striktně ověřuje UTF-8, počet a unikátnost řádků
  a používá grow-only buffer hint. Jakýkoli neúplný verdikt vrací `-1`/`null`
  a volající zachovává původní fallback na kompletní service snapshot.
- Native-first cesty dostaly Update Center, AI fast-demand, Fan Platform Health,
  Selected Fixer Checks, Self Diagnostics a System Repair Diagnostics. Kompletní
  inventář AI Discovery zůstává na plném snapshotu; absence služby se už u cíleného
  dotazu nezaměňuje s nečitelným stavem.
- Probe nad `272` řádky měla `0` rozdílů. Ve 120 střídavých měřeních produkčního
  wrapperu byl medián plného snapshotu `1,63 ms`, čtyř služeb `0,62 ms` a deseti
  služeb `1,22 ms`; alokace `89 208 B`, `32 176 B` a `34 424 B`. Jde o tuto cestu
  včetně reflection overhead, ne o celkovou rychlost aplikace.
- Edge cases duplicate/empty/invalid/missing, AI parity (`6` řádků, `0` unreadable)
  i Update Center parity prošly. Rust `186/186`, cargo check/Clippy, cílený rustfmt,
  C# build, CoreTests `116/116`, QualityTests `43/43`, `--full-smoke` i
  `--release-service-smoke` skončily úspěšně.
- Plnící `build-test.ps1 -Full` se zastavil před testy na stávajícím environmentálním
  limitu PowerShell profilu `506,7 ms > 300 ms`; samostatný `--full-smoke` měl exit `0`.
- Strict release `RELEASE_OK` za `127,59 s`, end-to-end `157,38 s`; readonly Core
  `24/24`, Quality `43/43`, full smoke i release service/UI smokes prošly.
  Compact installer SHA `3AC4C427246EF7D48627D6614E2BBC6B5B209BC95A4B9F781E80CA81D8AD5158`.
- Read-back EXE/Core/RuntimeHost `17.149.0.0`, HKLM `17.149.0`, NativeCore SHA
  `7B72355A4B3A015C8A6C63E0D34B6EFD4AE7A087AF7E12DB0F4BD14A8DC6AD87`,
  runtime ABI `0x000D6900`. Zdroj po bráně postupuje na `17.150.0`.
- Žádné live zápisy služeb, UI, XAML, vzhled, hlas, power plán ani nastavení Windows se neměnily.

## 17.148.0

- Windows Firewall se čte native-first přes typované `INetFwPolicy2` COM.
  NativeCore crate `13.64.0`, ABI `0x000D6800`, export
  `spanky_get_firewall_state` vrací masku aktivních profilů i stav
  Domain/Private/Public; dynamické COM zůstává jako fallback.
- Přepínač firewallu zapisuje všechny tři profily přes
  `spanky_set_firewall_all_profiles`, v jádře i v C# ověřuje read-back všech
  profilů a při chybě zachovává stávající `netsh` fallback. Cache se invaliduje
  i při neúplném zápisu; UI, rizikové označení a chování přepínače se nemění.
- Šedesát střídavých párů v jednom procesu mělo `0` rozdílů mezi native a
  dynamickým COM. Teplý medián byl `2,13 ms` versus `2,17 ms`, alokace
  `0 B` versus `776 B`; nejde o prokazatelné zrychlení teplého čtení.
  Pouze čtení `netsh show allprofiles state` mělo medián `42,15 ms` a potvrdilo
  všechny tři profily OFF. Žádný live zápis firewallu se neprováděl.
- Rust `186/186`, cílené rustfmt/Clippy, build, release-service smoke,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict release `RELEASE_OK` za `134,70 s`, end-to-end `162,29 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Compact installer SHA
  `DDD7138FE4AE52ED608F8BCC4A02ECC368795F69EB30EBFA9F32C8B07422C6FC`.
- Read-back EXE/Core/RuntimeHost `17.148.0.0`, HKLM `17.148.0`, NativeCore SHA
  `1AF481111EB9542D3F95F1C9CB88630C6500CD5C66DB04F630F92E11E5589DAE`,
  runtime ABI `0x000D6800`. Zdroj po bráně postupuje na `17.149.0`.

## 17.147.0

- Celý `ServiceCatalogService` se čte native-first jediným průchodem přes
  `HKLM\SYSTEM\CurrentControlSet\Services`. NativeCore crate `13.63.0`,
  ABI `0x000D6700`, export `spanky_get_service_catalog_utf8` používá relativní
  registry handly, striktní `REG_DWORD`/`REG_SZ`/`REG_EXPAND_SZ`, rozbalení
  environment proměnných a stávající escapované buňky.
- C# parsuje UTF-8 snapshot přes `ReadOnlySpan<byte>` a `Utf8Parser`, takže
  nevytváří celý text ani pole řádků a buněk. Při chybě, starším ABI nebo
  nepodporované hodnotě zůstává managed fallback; cache, single-flight,
  generace a `CurrentCultureIgnoreCase` řazení jsou stejné.
- Differential kontrola odpovídá všech `294` služeb včetně pořadí a čtyř
  doporučených cílových služeb. V pěti čerstvých procesech byl medián pěti běhů
  `11,99 ms` managed versus `9,37 ms` native; součet alokací aktuálního vlákna
  v pětiběžovém smoke klesl `2 418 760 B → 1 092 120 B`. Jde o tuto cestu,
  ne o tvrzení o zrychlení celé aplikace.
- Rust `186/186`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  service catalog smoke, buffer boundaries, fallback se starším ABI,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict release `RELEASE_OK` za `131,74 s`, end-to-end `162,27 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Compact installer SHA
  `B59D620A2CEAC94B7172207C0D1B11CC35B2A6DB2407FD35A68E355E3D030943`.
- Read-back EXE/Core/RuntimeHost `17.147.0.0`, HKLM `17.147.0`, NativeCore SHA
  `7C0EAFB7F9E95BCC072C6010DDBDB9E88EC8E4E0E62B121EE2BAA19809CE0AC7`,
  runtime ABI `0x000D6700`. Zdroj po bráně postupuje na `17.148.0`.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.146.0

- Adaptive process load summary se teď vytváří jediným native průchodem.
  NativeCore crate `13.62.0`, ABI `0x000D6600`: společná mode-8 enumerace
  posílá řádky přímo do sdíleného accumulatoru a ten zapisuje `APL2`.
  Produkce už nevytváří textový snapshot ani jej znovu neparsuje; raw snapshot
  a starý reducer zůstávají pro managed fallback, probe a differential kontrolu.
- Stejný accumulator slouží textové i přímé cestě. Sdílené jsou pořadí řádků,
  effective names, counters, targety, retained maska i prepare/commit lifecycle.
  Direct export má `catch_unwind`, strict argumentové kontroly a stávající
  sizing/copy buffer contract; C# dekodér `APL2` zůstává beze změny.
- Probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent a
  4 152 load summary, `diffs=0`. Buffer boundaries, stale-generation guard
  a managed fallback prošly. V 96průchodovém živém A/B byl medián legacy
  `1 141,90 ms` versus direct `939,16 ms`; odstraněný textový snapshot představoval
  `1 155 240 B`. Jde o měření této cesty, ne tvrzení o zrychlení celé aplikace.
- Rust `3/3`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  exportní inventura `468/468`, CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict release `RELEASE_OK` za `129,96 s`, end-to-end `160,55 s`. Compact
  installer SHA `C2820E9CE2DDCC024F17CF96845823E37A1560F25D79005F6F09C44756A157A0`;
  read-back EXE/Core/RuntimeHost `17.146.0.0`, HKLM `17.146.0`, NativeCore SHA
  `CB96E1D81599EE2F9AB40726FDFF8E95BA33F32A70CD18C511974CA21EA5E619`,
  runtime ABI `0x000D6600`.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.145.0

- Adaptive process load summary se přesunula z textového `APLS1` na binární
  `APL2`. NativeCore crate `13.61.0`, ABI `0x000D6500`: Rust zapisuje pevně
  little-endian layout, C# ho parsuje bez řetězcové mezikopíře a starší ABI
  ponechává managed fallback. Raw mode-8 snapshot zůstává v unmanaged bufferu.
- Dekodér ověřuje magic, příznaky, počty, procenta, přesnou délku retained masky,
  sedm target záznamů, PID/instance konzistenci, strict UTF-8 a absenci trailing
  dat. Sizing dotazy, ochrana před přepsáním bufferu a `catch_unwind` zůstávají.
- Differential probe porovnala 4 096 scénářů, 5 860 counter verdictů,
  7 624 coverage verdiktů, 22 096 percent a 4 152 process-load summary bez rozdílů.
  V pevném 384řádkovém A/B za 3 000 kol celé managed/native cesty klesly alokace
  `309 528 064 B → 2 664 064 B`; samotný summary se zmenšil `361 → 333 B`.
  Časový rozdíl je v rozptylu, proto se nevydává za zrychlení.
- Rust testy `3/3`, cílené rustfmt/Clippy, forced build se startup/section smokes,
  exportní inventura `467/467`, CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict release gate skončil `RELEASE_OK` (`121,73 s`, end-to-end `150,69 s`).
  SHA-ověřená Compact instalace skončila kódem `0`; EXE, Core a RuntimeHost mají
  verzi `17.145.0.0`, HKLM `17.145.0`. NativeCore má shodný hash
  `70E27A300B348A9946F8751725D85E8F4DC46AF71010FAA7A2BC972AEC23C7AA`
  a runtime ABI `0x000D6500`. Zdroj po bráně postupuje na `17.146.0`.
- UI, XAML, vzhled, hlas, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.144.0

- Odstraněny mrtvé Apps/Winhance UI části, nepoužívané wrappery, helper typy,
  prázdné CLI smoke větve a izolovaný NativeBootstrap prototype. Živé panely,
  Software Updater core, fallbacky, buildové výstupy ani cizí práce zůstaly zachované.
- Sedm duplicitních katalogových ID a čtyři duplicitní registry targets jsou
  konsolidované přes sdílenou továrnu; UI skupiny a samostatné mutable instance
  zůstávají nezměněné. Duplicate audit: `241` literálů, `169` targets, bez duplikátů.
- Tři fail-closed opravy: chyba čtení externí obnovy už nevrací falešné „neobnoveno“,
  chyba persistence recovery stavu se neztrácí a chyba task inventáře nevytváří
  falešně prázdný modernizační audit.
- NativeCore crate `13.60.0`, ABI `0x000D6400`: odstraněno `14` nepoužívaných
  FFI exportů a odpovídajících C# wrapperů. Finální inventura je `467/467`
  exportů s nulovými chybějícími, nevolanými P/Invoke a nevolanými wrappery.
- Opraveny relativní roots vývojářských launcherů, aktuální .NET 11 release RID
  a explicitní opt-in mazání nečekaných GitHub release assets.
- Vynucený build, startup/section smokes, Rust check/Clippy/rustfmt,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict release gate skončil `RELEASE_OK`; end-to-end doba byla `146,33 s`.
  SHA-ověřená Compact instalace skončila kódem `0`; EXE, Core a RuntimeHost
  mají verzi `17.144.0.0`, HKLM `17.144.0`. NativeCore má shodný hash
  `A84CAA0129758582DCB307F323F3683A1FAA05411D2BF02FB36C468261A0F225`
  a runtime ABI `0x000D6400`. UI, XAML, vzhled, čtyři AC `Never`, power plán
  a nastavení Windows se neměnily.

## 17.143.0

- Bluetooth čtení už neprochází celou PnP inventuru. Stávající class-filtered
  NativeCore export `spanky_get_device_inventory_utf8` nyní obsluhuje adapter,
  peripherals, read-back i health snapshot; při chybě nebo starším ABI zůstává
  fail-closed managed fallback. Finální A/B: `233,37 → 5,23 ms` (`44,58×`),
  parity `1/1` včetně `Class`, `FriendlyName`, `Manufacturer` a `ProblemCode`.
- Nový USB/HID candidate export za ABI `0x000D6300`, crate `13.59.0`, přeskočí
  ne relevantní zařízení před nákladným čtením manufacturer a devnode statusu.
  Kompletní `IsUsbHid` pravidlo zůstává v C#. Parity je `61/61`; A/B
  `233,13 → 157,49 ms` (`1,48×`). Selhání `SetupDiGetClassDevsW` vrací `-1`,
  zatímco úspěšně prázdný výsledek zůstává platnou prázdnou inventurou.
- Persistentní hardware cache používá source-generated JSON metadata pro
  `GpuDriverInfo` a `DeviceInfo[]`. Studená inicializace GPU kodeku klesla
  `56,64 → 6,53 ms`, devices `6,24 → 4,29 ms`; teplé čtení zůstává přibližně
  stejné. Staré generic JSON soubory jsou čitelné, serializace je shodná.
- `cargo check`, Clippy, forced build, startup/section smokes, runtime ABI/export
  audit, wrapper parity, CoreTests `116/116` a QualityTests `43/43` prošly.
  Strict release gate skončil `RELEASE_OK` za `141,13 s`; SHA-ověřená Compact
  instalace skončila kódem `0`. EXE, RuntimeHost a Core mají verzi `17.143.0.0`,
  HKLM `17.143.0`; NativeCore má shodný hash. UI, XAML, vzhled, čtyři AC `Never`,
  power plán a nastavení Windows se neměnily.

## 17.142.0

- `WindowsModernizerService.ReadSnapshot` už dvakrát neenumeruje aktivní
  adaptéry ani vendor služby. Native adapter snapshot a nový cílený service
  export za ABI `0x000D6200`, crate `13.58.0`, dodají jednu sadu verdictů;
  původní managed cesta zůstává jako fallback při starším ABI, nejednoznačných
  datech nebo chybě. Prázdný native adapter výsledek a shodné maximální rychlosti
  zachovávají původní managed volbu.
- Nový service export provádí jeden průchod `HKLM\SYSTEM\CurrentControlSet\Services`
  a otevírá jen relevantní klíče. Stack buffery a porovnávání UTF-16 bez string
  alokací snižují služební A/B na `1,14–1,29×` a alokace z přibližně `48 184 B`
  na `1 600 B` na volání; celý snapshot klesl z `27,92 ms` na `4,35–4,63 ms`
  (`6,0–6,4×`) a z `184 413 B` na `28 784–28 891 B`.
- Všech 13 polí snapshotu i vynucený managed fallback se shodují. Forced build
  a startup/section smokes prošly. CoreTests 116/116 (24 readonly v gate + 92 cíleně)
  a QualityTests 43/43 prošly; strict release gate byl `RELEASE_OK`. UI, XAML, vzhled,
  čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.141.0

- Native process snapshot už pro režimy `3` a `8` nevyjmenovává vlákna druhým
  průchodem `CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD)`. Working set i počet
  vláken bere z jediného `NtQuerySystemInformation(SystemProcessInformation)`;
  ABI `0x000D6100` a formát řádků zůstávají stejné. Původní per-process a
  Toolhelp fallback zůstávají jako záložní cesta při selhání systémového snapshotu.
- A/B nad přesně načtenými DLL a 40 průchody: mode `3` `38,113 → 11,164 ms`
  (`3,41×`), mode `8` `38,181 → 10,232 ms` (`3,73×`). Režimy `6/7` nadále
  vracejí nulový thread count. Dřívější parity probe měla 9 330/9 330 shodných
  mode-`3` řádků; přechodné rozdíly mode `8` se při opakovaném čtení stejného
  PID vyrovnaly.
- Cílené Rust testy 9/9, full smoke, CoreTests 116/116 a QualityTests 43/43
  prošly. UI, XAML, vzhled, čtyři AC `Never`, power plán a nastavení Windows se
  neměnily.

## 17.140.0

- AI RuntimeHost už nečte, neparsuje a nezaloguje stejný deterministicky
  neplatný owner journal minutu po minutě. Po prvním odmítnutí si drží samostatný
  metadata stamp a při dalším retry kontroluje jen existenci, délku a čas zápisu;
  změna souboru znovu projde původní leased validací.
- Cache se týká jen chyb obsahu (`InvalidDataException`, `JsonException`,
  `DecoderFallbackException`). Přechodné I/O chyby i chyby zápisu zachovávají
  dosavadní minutový retry. Explicitní uživatelská obnova journal vždy načítá
  znovu, validovaný journal používá dál vlastní stamp a fail-closed ownership
  zůstává beze změny.
- Před opravou produkční logy registrovaly 72 stejných chyb za 71 minut;
  `journalMaxMs` dosahoval 31,956 ms a tvořil 83–99 % nejhoršího ticku.
  Full smoke, CoreTests 116/116 a QualityTests 43/43 prošly. UI, XAML, vzhled,
  power plán a nastavení Windows se neměnily.

## 17.139.0

- Panel stavu čtyř doporučených služeb čte nyní jejich konfiguraci přímo z
  Windows SCM v Rust NativeCore za ABI `0x000D6100`, crate `13.57.0`. Dosavadní
  „cílené“ čtení ve skutečnosti enumerovalo všechny služby i ovladače a pro každý
  provedlo dva config dotazy; tento nepotřebný full snapshot byl odstraněn.
- Stejné živé dotazy zachovávají service type, start type i fail-closed chování
  při nedostupné konfiguraci. UI, XAML, vzhled, power plán a nastavení Windows se
  neměnily; žádné služby se nezapínají, nevypínají ani jinak nemění.
- Čtyři samostatné A/B smokes potvrdily shodu s plným katalogem. Cílené čtení
  kleslo z předchozích 64,8–97,4 ms na 0,95–1,30 ms a alokace z 736 328 B na
  18 400 B. Pevné CoreTests 116/116, QualityTests 43/43 a cílené Rust testy prošly.

## 17.138.0

- Redukce adaptive process load je nyní v Rust NativeCore
  (`adaptive_process_load.rs`) za ABI `0x000D6000`, crate `13.56.0`. Raw mode-8
  snapshot zůstává v unmanaged bufferu; do managed paměti se kopíruje jen
  kompaktní `APLS1` summary se sedmi allowlist targety a retained maskou.
- Rust zachovává pořadí sčítání CPU, `.NET` whitespace a `OrdinalIgnoreCase`,
  nečitelná/overflow CPU jako unknown, counter reset, duplicate PID i duplicate
  instance chování včetně EpicGamesLauncher side effectu. Thread total se
  saturuje, nullable CPU percent zůstává nullable a working-set target se při
  více instancích neručí. Explicitní cancellation před commitem nesdílí
  částečně zpracovanou historii; starší ABI ponechává managed fallback.
- Rozšířená differential probe porovnala 4 152 process-load vstupů, 329 live
  procesů a 5 860 scalar counter scénářů bez rozdílů, včetně boundary guardů,
  fallbacku a stale-generation invalidace. Při 3 000 kolech nad 384 řádky
  klesl čas raw-boundary redukce z 831,925 ms na 391,053 ms (2,13×) a alokace
  z 309 528 064 B na 14 568 064 B (přibližně 95,3 %).
- Pevné testy prošly 116/116 a 43/43. UI, XAML, vzhled, čtyři AC `Never`,
  power plán a nastavení Windows se neměnily.

## 17.137.0

- Adaptive historie CPU procesů je nyní sloučena s native process snapshotem
  za ABI `0x000D5F00`, crate `13.55.0`. Jeden enumeration pass resolvuje jméno,
  předchozí CPU ticks a bezpečné reuse jména; C# už nevede druhou slovníkovou
  historii ani její lookup/swap. Starší ABI ponechává původní managed fallback.
- Režim `8` zachovává i system-wide thread enumeration režimu `3`, proto není
  jen rychlejším vynecháním práce. Reuse se ruší při neporovnatelném okně,
  periodickém refresh, foreground PID, nečitelném nebo klesajícím CPU counteru.
- Explicitní reset invaliduje připravenou generaci; snapshot i commit selhají
  fail-closed. Retained maska má přesnou délku `ceil(rowCount / 8)` i při
  zmenšeném snapshotu, takže skipped/cancelled řádky a duplicate PID zůstávají
  věrné původnímu dvoufázovému commitu.
- Rozšířená differential probe porovnala 35 580 scalar scénářů a 5 176 řádků
  živých native/fallback historie bez rozdílů, včetně opuštěného prepare, resetu,
  foreground/refresh větví, fallbacku a thread count parity. Při 48 průchodech
  nad 334 procesy klesly adaptive alokace z 9 681 880 B na 2 097 064 B
  (přibližně 78 %); čas 2 099,557 ms proti 2 089,759 ms je v rozsahu šumu,
  takže se netvrdí zrychlení.
- UI, XAML, vzhled, čtyři AC `Never`, power plán a nastavení Windows se neměnily.

## 17.136.0

- Historie CPU procesů se nyní připravuje během stejného průchodu native
  process snapshotu za ABI `0x000D5E00`, crate `13.54.0`. Explicitní handle,
  dvoufázový prepare/commit a retained maska zachovávají pouze řádky, které
  aplikace skutečně zpracovala; starší ABI používá původní managed slovník.
- Rust zachovává PID reuse ochranu přes jméno s `.NET OrdinalIgnoreCase`,
  pořadí duplicate PID, nečitelné CPU řádky, clamp na `long.MaxValue` i
  fail-closed chování při zrušení, stale generation nebo chybné délce masky.
  FFI má null/alignment guardy a `catch_unwind`; UI, XAML a vzhled se neměnily.
- Rozšířená differential probe porovnala 26 364 scalar scénářů a 2 592 řádků
  živých snapshotů bez rozdílů, včetně opuštěného prepare, chybných mask,
  fallbacku a osm průchodů historie. Při 100 průchodech nad 340 procesy klesly
  alokace z 21 512 840 B na 4 342 440 B (přibližně 80 %); čas 1 577,946 ms
  proti 1 568,243 ms je v rozsahu šumu, takže se netvrdí zrychlení.
- Čtyři AC `Never`, power plán, nastavení Windows, DNS, NIC, registry, služby,
  browsery a RAM cleanup zůstávají beze změny.

## 17.135.0

- Časové predikáty AI smoothness guardu jsou nyní v Rust NativeCore
  (`ai_smoothness.rs`) za ABI `0x000D5D00`, crate `13.53.0`: reset po pauze
  delší než 75 s, cooldown poklidového okna a zbývající recovery sekundy.
- Rust zachovává původní pořadí tří poklidových vzorků, `DateTime.MinValue`
  sentinel, budoucí/opatrné časové značky, `TimeSpan` hranice i `Math.Ceiling`.
  Kladné konečné přetečení `double -> int` se saturuje na `int.MaxValue`, jak
  vyžaduje aktuální .NET; neplatné raw výpočty vrací `-1` do managed fallbacku.
- Rozšířená differential probe `devtools/probe-ai-smoothness-native.ps1`
  porovnala skutečné C# politiky i FFI: 77 138 pressure scénářů / 462 834
  porovnání a 21 772 recovery scénářů / 174 150 porovnání, všechny bez rozdílů.
  Zahrnuto je 27 138 hraničních pressure vstupů, 10 raw guardů a tři fallback cesty.
- Starší ABI, chybějící export nebo nedostupný NativeCore ponechávají původní
  managed rozhodnutí. Sampling, PDH, JSON, české texty, XAML a vzhled zůstávají
  managed; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.134.0

- Klasifikace tlaku AI smoothness guardu a predikát udržitelné disk latence jsou
  nyní v Rust NativeCore (`ai_smoothness.rs`) za ABI `0x000D5C00`, crate `13.52.0`.
  Jeden scalar export zachovává pořadí Unknown, memory, CPU, single-core, gaming,
  disk pressure a disk latency; druhý export obsluhuje stejný disk-latency predikát.
- Rust zachovává původní hranice, nullable presence flagy, `NaN`/infinity pravidla,
  požadavek tří konzistentních vzorků i to, že hra nezakrývá skutečný CPU/RAM tlak.
  Neplatné raw flagy vrací `-1`; FFI hranice má `catch_unwind`, bez pointerů a `unsafe`.
- Differential probe `devtools/probe-ai-smoothness-native.ps1` porovnala skutečnou
  C# politiku i FFI: 77 138 scénářů, 462 834 porovnání, 0 rozdílů,
  27 138 hraničních vstupů, 10 raw guardů a tři fallback cesty.
- Starší ABI, chybějící export nebo nedostupný NativeCore ponechávají původní
  managed rozhodnutí. České texty, telemetrie, recovery časování, JSON, XAML a vzhled
  zůstávají managed; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.133.0

- Společné NIC A/B score a verdict pro advanced NIC toggles i interrupt affinity
  jsou nyní v Rust NativeCore (`nic_ab.rs`) za ABI `0x000D5B00`, crate `13.51.0`.
  Jeden export nahrazuje dvě stejné C# implementace a zachovává váhu latency,
  jitteru a loss, minimální zisk 3 % s dolní hranicí 0,5 a loss veto.
- Rust zachovává původní pořadí .NET aritmetiky, `Math.Max` při `NaN`, znaménko
  nuly a striktní porovnání verdiktu. FFI má null/alignment guard, 32bajtový
  `repr(C)` výstup a `catch_unwind`; neplatný výsledek vede do managed fallbacku.
- Differential probe `devtools/probe-nic-ab-native.ps1` porovnala skutečnou
  C# politiku i FFI: 50 021 scénářů, 600 268 porovnání, 0 rozdílů,
  21 hraničních vstupů, tři raw guardy a tři fallback cesty.
- Síťová měření, mutace adaptérů, affinity změny, rollback, read-back, XAML
  a vzhled zůstávají managed. Čtyři AC `Never` a nastavení Windows se neměnily.

## 17.132.0

- Redukce výsledků síťového ping měření je nyní v Rust NativeCore
  (`network_latency.rs`) za ABI `0x000D5A00`, crate `13.50.0`. Jeden export
  přebírá už měřená RTT, jejich počet a počet odeslaných paketů a vrací
  min/average/max/jitter/loss; samotné pingy, cache, semafory a časování zůstávají managed.
- Rust zachovává původní .NET semantiku včetně prázdného výsledku, nulového jitteru
  u jednoho vzorku, chování `NaN` u min/max, znaménka nuly a sčítání v původním pořadí.
  Pointer export má null/alignment/size guards, 40bajtový `repr(C)` výstup a `catch_unwind`.
- Differential probe `devtools/probe-network-latency-native.ps1` porovnala
  skutečnou C# politiku i FFI: 50 019 scénářů, 750 305 porovnání, 0 rozdílů,
  19 hraničních vstupů, 12 raw guardů, sedm wrapper guardů a tři fallback cesty.
- Starší ABI, chybějící export nebo nedostupný NativeCore ponechávají původní
  managed redukci. XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never`
  a nastavení Windows se neměnily.

## 17.131.0

- Fan queued-observation evidence gate je nyní v Rust NativeCore
  (`fan_ai_tick_evidence.rs`) za ABI `0x000D5900`, crate `13.49.0`.
  Scalar funkce bez pointerů a bez `unsafe` rozhoduje, zda může FanAgent použít
  odložené CPU pozorování podle dvou freshness hranic a živé foreground identity.
- Rust zachovává čtyřsekundové okno jako `40 000 000` DateTime ticků, ignoruje
  DateTime Kind jako původní .NET porovnání a validuje flagy `0/1`, rozsah ticků
  i nepoužité argumenty chybějícího statusu. Neplatné raw vstupy vrací `-1`;
  FFI hranice má `catch_unwind`.
- Differential probe `devtools/probe-fan-ai-tick-evidence-native.ps1`
  porovnala skutečnou C# politiku i FFI: 408 378 porovnání, 0 rozdílů,
  202 500 wrapper scénářů, 3 375 DateTime Kind scénářů, 11 raw guardů
  a tři fallback cesty včetně staršího ABI a nedostupné knihovny.
- Fronta, timer, FanAgent a veškeré Windows I/O zůstávají managed. XAML,
  `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never` a nastavení Windows
  se neměnily.

## 17.130.0

- Ochrana vlastních změn Audio Enhancements je nyní v Rust NativeCore
  (`audio_enhancements_ownership.rs`) za ABI `0x000D5800`, crate `13.48.0`.
  Jeden scalar dispatcher bez pointerů a bez `unsafe` rozhoduje o snapshotu nového
  endpointu, aplikaci, ochraně nově zachyceného endpointu před externím přepnutím
  a obnovení původní hodnoty; samotné registry I/O zůstává managed.
- Rust validuje flagy `0/1`, kódy operací i nepoužité argumenty. Neplatné raw
  vstupy vrací `-1`; FFI hranice má `catch_unwind`. Platný záporný verdikt `0`
  zůstává platným nativním výsledkem a nespadá do fallbacku.
- Differential probe `devtools/probe-audio-enhancements-ownership-native.ps1`
  porovnala skutečnou C# politiku i FFI: 1 011 porovnání, 0 rozdílů,
  336 wrapper scénářů, 672 policy scénářů, šest hraničních hodnot, 15 raw guardů
  a tři fallback cesty včetně staršího ABI a nedostupné knihovny.
- Starší ABI, chybějící export nebo nedostupný NativeCore ponechávají původní
  managed rozhodnutí. XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC
  `Never` a nastavení Windows se neměnily.

## 17.129.0

- Read-only scheduler evidence FanAgentu je nyní v Rust NativeCore
  (`ai_scheduler_evidence.rs`) za ABI `0x000D5700`, crate `13.47.0`.
  Tři malé exporty přebírají admission/cadence, kompletitu a severe-jitter gate
  a interpolované P95; Windows I/O, timer handling a ThreadPool zůstávají managed.
- Rust zachovává původní .NET hranice včetně 15/1minutového cadence, dvou rychlých
  retry, 20minutové platnosti evidence, prahu 20 ms a striktního wake budgetu
  pod 250 ms. Neplatné raw vstupy vrací `-1`; pointer export má null/alignment/size
  guards a `catch_unwind`.
- Differential probe `devtools/probe-ai-scheduler-evidence-native.ps1` porovnala
  skutečnou C# službu i FFI: 55 513 porovnání, 0 rozdílů, 21 287 wrapper scénářů,
  34 206 policy scénářů, 12 hraničních vstupů, 35 raw guardů, šest fallback cest
  a osm short-circuitů; zahrnuje DateTime Kind, NaN/infinity a starší ABI.
- XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never` a nastavení
  Windows se neměnily.

## 17.128.0

- Automatická bezpečnost vlastní údržby a cloud uploadu
  (`AiAutomaticWorkloadSafetyPolicy`) je nyní v Rust NativeCore
  (`ai_automatic_workload_safety.rs`) za ABI `0x000D5600`, crate `13.46.0`.
  Jeden scalar dispatcher bez pointerů a bez `unsafe` skládá stávající native
  workload floor a background gate se smoothness freshness, stavem a herním
  režimem; klasifikaci workloadu neduplikuje.
- Rust validuje flagy `0/1`, kódy smoothness stavů a konzistenci absence/freshness;
  neplatné raw vstupy vrací `-1` pro managed fallback. Interval se clampuje do
  45–240 sekund, pressure zvedá minimum na 240 a chybějící/starý snapshot na 180.
  FFI hranice má `catch_unwind`.
- Differential probe `devtools/probe-ai-automatic-workload-safety-native.ps1`
  porovnala skutečnou C# politiku i FFI: 5 407 porovnání, 0 rozdílů, 176 wrapper
  scénářů, 5 376 policy scénářů, 10 hraničních vstupů, 31 raw guardů, tři fallback
  cesty a 12 ověření short-circuit chování.
- Starší ABI nebo chybějící nový export vrací původní managed skládání. Při úplně
  nedostupném NativeCore zůstává původní fail-closed chování workload policy.
  XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never` a nastavení
  Windows se neměnily.

## 17.127.0

- Osm čistých AI admission pravidel (`AiMaintenanceCpuAdmissionPolicy`) je nyní
  v Rust NativeCore (`ai_maintenance_cpu_admission.rs`) za ABI `0x000D5500`,
  crate `13.45.0`. Jeden scalar dispatcher bez pointerů a bez `unsafe` rozhoduje
  o klidové evidence, queue tweaků, bezpečnosti trialu, obnovení trialu,
  recovery-only režimu, volitelné práci a tick intervalu.
- Rust validuje flagy `0/1`, platný workload i nepoužité argumenty; neplatné raw
  vstupy vrací `-1` pro managed fallback. Tick se clampuje do 5–240 sekund a
  recovery/CPU outage zachovává rychlý 5s tick. FFI hranice má `catch_unwind`.
- Differential probe `devtools/probe-ai-maintenance-cpu-admission-native.ps1`
  porovnala skutečnou C# politiku i FFI: 706 porovnání, 0 rozdílů, 260 wrapper
  scénářů, 398 policy scénářů, 10 hraničních vstupů, 69 raw guardů, tři fallback
  cesty a 14 ověření short-circuit chování smoothness guardu.
- Port je architektonický, ne slib zrychlení. Se starším ABI, nedostupnou
  knihovnou, chybějícím exportem nebo chybným stavem zůstává funkční managed
  fallback. XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never`
  a nastavení Windows se neměnily.

## 17.126.0

- Shoda telemetrie mezi FanAgentem a adaptive-power statusem
  (`AiMaintenanceTelemetryAgreementPolicy`) je nyní v Rust NativeCore
  (`ai_maintenance_telemetry.rs`) za ABI `0x000D5400`, crate `13.44.0`.
  Jeden scalar export bez pointerů a bez `unsafe` posuzuje stejný live tick,
  fresh status, UTC časy, finite zátěž, shodu `RealIdle`/`GameActive` a toleranci
  zaokrouhlení CPU `0,11` procentního bodu.
- Rust validuje sedm raw flagů a oba `DateTimeKind`; neplatné raw argumenty
  vrací `-1` pro managed fallback. `NaN`/infinity a chybějící status zůstávají
  platným záporným verdiktem `0`. Rozsah samotného status load se nepřidává;
  zachovává se pouze původní finite difference a CPU validity.
- Differential probe `devtools/probe-ai-maintenance-telemetry-agreement-native.ps1`
  porovnala skutečnou C# politiku i FFI: 77 346 porovnání, 0 rozdílů,
  14 hraničních vstupů, 19 raw guardů a tři fallback cesty. Ověřeno je také
  zachování původního CPU short-circuitu u `DateTime.MaxValue`.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. Jde o architektonický port, nikoli slib
  zrychlení. XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never`
  a nastavení Windows se neměnily.

## 17.125.0

- Finální read-only brána AI write admission
  (`AiMaintenanceBoundaryEvidencePolicy`) je nyní v Rust NativeCore
  (`ai_maintenance_boundary.rs`) za ABI `0x000D5300`, crate `13.43.0`.
  Jeden scalar export bez pointerů a bez `unsafe` posuzuje doporučení nové
  service/task/driver mutace; freshness a workload resolution zůstávají na
  stávajících native cestách.
- Rust ověřuje všech šest raw flagů, oba `DateTimeKind`, platný workload,
  `NaN`/infinity, zápornou zátěž a přesnou hranici 5 %. Chybějící status vrací
  platné `0`; neplatné raw argumenty vrací `-1` pro managed fallback.
- Differential probe `devtools/probe-ai-maintenance-boundary-native.ps1`
  porovnala skutečnou C# politiku i FFI: 26 080 porovnání, 0 rozdílů,
  13 hraničních vstupů, 20 raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 3,390 ms managed
  proti 14,989 ms native (4,42× pomalejší); obě cesty alokovaly 40 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. Držení AI experiment lease, live candidate
  revalidation, XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never`
  a nastavení Windows se neměnily.

## 17.124.0

- Lease gate AI experimentu (`AiPerformanceExperimentCoordinator`) je nyní
  v Rust NativeCore (`ai_experiment_lease.rs`) za ABI `0x000D5200`, crate
  `13.42.0`. Tři scalar exporty bez pointerů a bez `unsafe` rozhodují o wall-clock
  expiraci, monotonic expiraci a možnosti uvolnit osiřelý lease.
- Rust zachovává přesnou .NET aritmetiku, strictní hranici 20 minut, zpětný skok
  hodin, `DateTime.MinValue`, nulové/negative frequency a truth table flagů.
  Neplatné `DateTime` ticky i neznámé flag bity vrací `-1`; platné odpovědi jsou
  pouze `0/1`. Každý export má `catch_unwind` na FFI hranici.
- Differential probe `devtools/probe-ai-experiment-lease-native.ps1`
  porovnala skutečnou C# politiku i FFI: 13 343 porovnání, 0 rozdílů,
  15 hraničních vstupů, 75 raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 10,127 ms managed
  proti 30,867 ms native (3,05× pomalejší); obě cesty alokovaly 40 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. Držení živého file lease zůstává absolutní
  brankou; čas samotný jej neodebere. XAML, `MainWindow*`, hardwarové I/O, vzhled,
  čtyři AC `Never` a nastavení Windows se neměnily.

## 17.123.0

- Rozhodování aktivní inventáry AI, kadenace čtení, scope podmínky a rotace
  service/task/driver je nyní v Rust NativeCore (`ai_maintenance_scheduling.rs`)
  za ABI `0x000D5100`, crate `13.41.0`. Pět exportů vrací kódy, masky, indexy
  nebo ticky; české statusy, `TimeSpan` mapování a pole `Kinds` zůstávají v C#.
- Rust zachovává pořadí guardů, `NaN`/infinity a rozsah CPU 0–100, přesné prahy
  8/20/50/70, výběr libovolných `TimeSpan` ticků, unsigned rotaci i wrapping
  `int` cyklu. Neplatné raw masky vrací `-1`; vadný cadence pointer vrací `0`.
- Differential probe `devtools/probe-ai-maintenance-scheduling-native.ps1`
  porovnala skutečnou C# politiku i FFI: 37 741 porovnání, 0 rozdílů,
  9 hraničních vstupů, 45 raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 6,218 ms managed
  proti 20,161 ms native (3,24× pomalejší); obě cesty alokovaly 40 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou nebo chybějícím exportem zůstává funkční
  managed fallback. Kolekční journalové metody zůstávají managed. XAML,
  `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never` a nastavení Windows
  se neměnily.

## 17.122.0

- Pravidla závislostí Tweak preflightu (`TweakDependencyRulesService`) jsou nyní
  v Rust NativeCore (`tweak_dependency_rules.rs`) za ABI `0x000D5000`,
  crate `13.40.0`. Jeden scalar export bez pointerů a bez `unsafe` přijímá
  desetibitový `u16` stav a vrací bitmasku původních Block/Warn pravidel.
- Rust validuje přítomnost i `Pending` pěti tweaků (`net.rssglobal`, `net.rss`,
  `sys.vbs`, `sys.hvci`, `sys.hypervisor`), odmítá neznámé bity a `Pending`
  bez přítomnosti. Neplatný stav vrací `-1` pro managed fallback.
- Differential probe `devtools/probe-tweak-dependency-rules-native.ps1`
  porovnala skutečnou C# politiku i FFI nad všemi 243 platnými stavy
  v `Ordinal` i `OrdinalIgnoreCase`: 486 scénářů, 498 porovnání, 0 rozdílů.
  Ověřila 13 hraničních vstupů, pět raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 38,874 ms managed
  proti 40,889 ms native (1,05× pomalejší); 280 B proti 320 B na evaluaci.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. Lazy vyhodnocování i texty zůstávají beze změny.
  XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC `Never` a nastavení Windows
  se neměnily.

## 17.121.0

- Fan watchdog heartbeat/cadence a bezpečnostní start policy AI údržby jsou nyní
  v Rust NativeCore (`fan_watchdog_service_start.rs`) za ABI `0x000D4F00`,
  crate `13.39.0`. Sedm scalar exportů bez pointerů a bez `unsafe` rozhoduje
  o restartu agenta, periodicité, shodě process-start timestampu, freshness
  heartbeatu, normalizaci SCM start režimu, držení vlastníka a důvodu blokace.
- Zachovány jsou první/epsilon interval, zpětný skok hodin, tolerance `+2 s`,
  `DateTime` rozsah, future-heartbeat guard, neplatné raw flagy a striktní
  automatic/demand-start brána. Tick odčty používají `i128`; u hranice
  `DateTime.MaxValue` vrací native `-1`, aby původní .NET chování zůstalo ve fallbacku.
- Differential probe `devtools/probe-fan-watchdog-service-start-native.ps1`
  porovnala skutečnou C# politiku i FFI nad 4 096 scénáři: 28 982 porovnání,
  0 rozdílů. Ověřila 312 hraničních vstupů, 17 raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 2,833 ms managed
  proti 4,929 ms native (1,74× pomalejší); obě cesty alokovaly 0 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. XAML, `MainWindow*`, hardwarové I/O, vzhled,
  čtyři AC `Never` a nastavení Windows se neměnily.

## 17.120.0

- Adaptivní kadenace skenu procesů a porovnatelnost CPU oken
  (`AiAdaptiveProcessScanPolicy`) jsou nyní v Rust NativeCore
  (`ai_adaptive_process_scan.rs`) za ABI `0x000D4E00`, crate `13.38.0`.
  Pět scalar exportů bez pointerů a bez `unsafe` rozhoduje o intervalu 2/3/4/5/15 s,
  monotonicím CPU okně, jeho porovnatelnosti, stejném foreground HWND/PID a
  bezpečném opakovaném použití snapshotu.
- Zachovány jsou všechny guardy: `NaN`/infinity a neplatné CPU procento berou
  rychlou 2s cestu, idle bez potvrzené absence uživatele zůstává na 5s,
  porovnatelné CPU okno je nejvýše 60s a snapshot expiruje striktně před `interval`.
  Při smíšeném foreground ani změně HWND/PID se evidence nepoužije.
- Differential probe `devtools/probe-ai-adaptive-process-scan-native.ps1`
  porovnala skutečnou C# politiku i FFI nad 4 096 scénáři: 26 355 porovnání,
  0 rozdílů. Ověřila 1 779 hraničních vstupů, devět raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 19,023 ms managed
  proti 30,866 ms native (1,62× pomalejší); obě cesty alokovaly 40 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. XAML, `MainWindow*`, hardwarové I/O, vzhled,
  čtyři AC `Never` a nastavení Windows se neměnily.

## 17.119.0

- Bezpečnostní politika automatické správy ovladačů (`AiDriverAutomationPolicy`) je
  nyní v Rust NativeCore (`ai_driver_automation.rs`) za ABI `0x000D4D00`,
  crate `13.37.0`. Devět scalar exportů rozhoduje o uvolnění držáku, vhodnosti
  typu a start režimu, freshness evidence, živém SCM stavu, blokaci mutace,
  obnově připojeného zařízení, minimální observaci a důvodu odmítnutí.
- Zachovány jsou fail-closed pořadí guardů, 24hodinový limit držení, zpětně
  posunutý timestamp, 10minutová observation hranice, `DateTimeKind.Utc`,
  clamp 30–60 minut a přesné české/technické texty důvodů v C#.
- Differential probe `devtools/probe-ai-driver-automation-native.ps1` porovnala
  skutečnou C# politiku i FFI nad 4 096 scénáři: 36 906 porovnání, 0 rozdílů.
  Ověřila 42 hraničních vstupů, devět raw guardů a tři fallback cesty.
- Port je architektonický, ne slib rychlosti. Sonda naměřila 30,895 ms managed
  proti 47,506 ms native (1,54× pomalejší); obě cesty alokovaly 40 B.
  Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou, chybějícím exportem nebo chybným stavem
  zůstává funkční managed fallback. XAML, `MainWindow*`, hardwarové I/O, vzhled,
  čtyři AC `Never` a nastavení Windows se neměnily.

## 17.118.0

- Stabilizace AI workload (`Game`/`Idle`/`Background`/`Interactive`) je nyní
  v Rust NativeCore (`ai_workload_stabilizer.rs`) za stateful ABI `0x000D4C00`,
  crate `13.36.0`. Explicitní handle drží kandidáta, hlasy a poslední CPU timestamp;
  24bajtový snapshot zrcadlí celý stav zpět do C#.
- Zachována je přesná hysterese: `Game` vstupuje okamžitě, odchod vyžaduje dva
  hlasy, `Idle` tři a `Background`/`Interactive` dva. Duplicitní nebo starší CPU
  timestamp nehlasuje; zpětný skok hodin alespoň o minutu i `ResetEvidence`
  zahazují veškerou evidence.
- Differential probe `devtools/probe-ai-workload-stabilizer-native.ps1` porovnala
  2 048 scénářů a 96 kroků nad skutečnou C# službou i FFI: 376 731 porovnání,
  786 508 kontrolovaných stavových polí, 0 rozdílů. Ověřila 16 hraničních vstupů,
  12 raw guardů a tři fallback cesty.
- Port je architekturní, ne slib rychlosti. Produkční sonda naměřila 6,393 ms
  managed proti 11,600 ms native (1,81× pomalejší); obě cesty alokovaly 0 B.
  Žádné zrychlení se netvrdí.
- Po každém úspěšném native kroku C# aktualizuje i fallback snapshot, takže
  runtime selhání nepřijde o kandidáta, hlasy ani timestamp. Staré ABI a chybný
  stav zůstávají funkční. XAML, `MainWindow*`, hardwarové I/O, vzhled, čtyři AC
  `Never` a nastavení Windows se neměnily.

## 17.117.0

- Sedm časových/observation politik a čtyři redukce Overview teplot je nyní
  v Rust NativeCore (`observation_policies.rs`) za ABI `0x000D4B00`, crate `13.35.0`.
  Jádro rozhoduje o working-set refresh/freshness, cache stampech, smoothness,
  teplotním freshness, Themes expiry, Overview kadenci, platnosti teplot,
  výběru CPU, počtu čidel a průměru aktivních RPM.
- Zachovány jsou zpětný skok hodin, přesné hranice 8/20/16 s, tolerance
  `+2 s`/`-2 s`, `DateTimeKind.Utc`, striktní teploty `>5 && <125`, první platná
  CPU teplota, rozsah RPM `1..6000` a `Math.Round` ties-to-even. Platný native
  `false`/`null` zůstává verdiktem; `-1` znamená fallback.
- Differential probe `devtools/probe-observation-policies-native.ps1` porovnala
  4 096 scénářů a 49 183 výsledků nad skutečnými policy soubory i FFI: 0 rozdílů.
  Ověřila 31 hraničních vstupů, devět raw guardů a tři fallback cesty.
- Port je architekturní, ne slib rychlosti. Na 50 000 realistických cyklech naměřila
  sonda 25,812 ms managed proti 31,252 ms native (1,21× pomalejší); obě cesty
  alokovaly 40 B. Žádné zrychlení se netvrdí.
- Se starším ABI, nedostupnou knihovnou nebo chybným stavem zůstává funkční
  managed fallback. XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily;
  čtyři AC `Never` ani nastavení Windows nebyly dotčeny.

## 17.116.0

- Finální stabilní výběr top-30 procesů podle working-set MB je nyní v Rust
  NativeCore (`activity_process_ranking.rs`) za ABI `0x000D4A00`, crate `13.34.0`.
  Jádro dostane 16bajtové položky `Mb`/`Id` a vrací indexy; jména, working-set
  čtení, XAML a vzhled zůstávají ve stávajících vrstvách.
- Zachováno je maximum 30 položek, sestupné MB, původní index jako tie-breaker,
  ignorování `Id == 0` bez ztráty indexu a libovolné signed 64bitové vstupy.
  Převod `WorkingSetBytes / 1048576` se nemění.
- Differential probe `devtools/probe-activity-process-ranking-native.ps1`
  porovnala 4 096 scénářů a 513 305 řádků nad skutečnou službou i FFI: 0 rozdílů.
  Ověřila šest hraničních vstupů, osm raw guardů, dva fallbacky a cache/single-flight.
- Benchmark produkční 30řádkové cesty naměřil 89,703 ms managed proti 32,520 ms
  native (2,76× rychleji) a 37 600 040 proti 27 840 040 alokovaných B (26 % méně).
- Se starším ABI, nedostupnou knihovnou nebo chybným výsledkem zůstává funkční
  managed fallback. Žádné nové diagnostické UI; čtyři AC `Never` a nastavení
  Windows se neměnily.

## 17.115.0

- Minutové agregace vzorků procesního monitoringu (`Add`, `Read`, `TakeAndReset`)
  jsou nyní v Rust NativeCore (`adaptive_process_sample_metric_window.rs`) za
  stateful ABI `0x000D4900`, crate `13.33.0`. Jádro drží sumy, min/max a počty
  čtení, cache hitů, obnovení a potlačených CPU AccessDenied pokusů; WinUI,
  XAML, hardwarové I/O a vzhled zůstávají beze změny.
- Zachována je přesná .NET aritmetika: první vzorek, neplatné vstupy bez změny
  stavu, unchecked integer přetečení, IEEE součty, signed-zero chování
  `Math.Min`/`Math.Max` a vynulování po `TakeAndReset`. Snapshot má 152 B.
- Differential probe `devtools/probe-adaptive-process-sample-metric-native.ps1`
  porovnala 4 096 scénářů, 293 020 addů a 55 425 čtení nad skutečnou službou i
  produkční DLL: 0 rozdílů. Ověřila 19 invalid vstupů, 90 hraničních kombinací,
  čtyři null-pointer guards, oba smokes a tři fallback cesty.
- Port je architekturní, ne slib rychlosti. Sonda naměřila 2,682 ms managed proti
  6,274 ms native na 100 000 cyklech; obě cesty alokovaly 0 B. Native FFI je zde
  přibližně 2,34× pomalejší, žádné zrychlení se netvrdí.
- Se starší nebo chybějící knihovnou zůstává funkční managed fallback. Selhání
  handleu resetuje okno a aktuální vzorek se znovu zpracuje managed cestou.
  Žádné nové diagnostické UI; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.114.0

- Učení a vyhodnocení aktivity podle 168 hodinových bucketů je nyní v Rust
  NativeCore (`ai_workload_forecast.rs`) za stateful ABI `0x000D4800`, crate
  `13.32.0`. Jádro drží EMA aktivity a hraní, count a statistiky; JSON persistence,
  minutový throttle a WinUI vzhled zůstávají beze změny.
- Zachováno je přesné chování .NET: `Alpha = 0.05`, první vzorek při count 0,
  saturace `int.MaxValue`, minimum 30 vzorků, hranice 0,70 a jednoduchý dolní
  interval `p - 1,28 * sqrt(p * (1 - p) / count) >= 0,60`. Neznámá hodina
  nikdy neodloží volitelnou údržbu.
- Differential probe `devtools/probe-ai-workload-forecast-native.ps1` porovnala
  4 096 scénářů, 330 108 aktualizací i 330 108 dotazů nad skutečnou službou i
  produkční DLL: 0 rozdílů. Ověřila i chybný persisted stav, neplatná bucket/
  pole, `NaN`/nekonečno, saturaci count, persistence, fallback a funkční smoke.
- Port je architekturní, ne slib rychlosti. Sonda naměřila 5,076 ms managed proti
  6,907 ms native na 100 000 cyklech; žádné zrychlení se netvrdí. Primárním cílem
  je přesun rozhodovací logiky do jediného jádra.
- Při nedostupném ABI zůstává funkční managed fallback; platný native `false`
  je platný verdikt. Runtime selhání se resetuje do managed snapshotu nebo
  čistého advisory modelu. Žádné nové diagnostické UI; čtyři AC `Never`,
  hardwarové I/O a nastavení Windows se neměnily.

## 17.113.0

- Výběr GPU telemetrie z čidel LibreHardwareMonitor je nyní v Rust NativeCore
  (`gpu_telemetry.rs`) za stateful ABI `0x000D4700`, crate `13.31.0`. Jádro
  vybírá teplotu GPU a procentuální zátěž; WinUI vzhled, XAML a hardwarové I/O
  zůstávají beze změny.
- Zachována je přesná pravidla managed implementace: priorita `GPU Core` →
  `Hot Spot` → nejteplejší senzor, zátěž `GPU Core`/`Core`/`D3D 3D` → maximum,
  první vítěz při shodě, fallback jména GPU, hranice rozsahů, embedded NUL,
  osamocené UTF-16 surrogáty a `Math.Round` s ties-to-even. Snapshot má 56 B.
- Differential probe `devtools/probe-gpu-telemetry-native.ps1` porovnala
  4 096 scénářů a 131 072 addů nad skutečným managed reducerem i produkční DLL:
  0 rozdílů. Benchmark použil reálný pas 24 senzorů NVIDIA RTX 3060 Ti.
- Port je architekturní, ne slib rychlosti. Sonda naměřila 2,326 ms managed
  proti 4,972 ms native a 345 664 proti 528 064 alokovaných B; žádné zrychlení
  se netvrdí. Primárním cílem je přesun rozhodovací logiky do jediného jádra.
- Při selhání native sample se fail-closed nezveřejní částečný managed/native
  mix. Se starší nebo chybějící knihovnou zůstává funkční managed fallback.
  Žádné nové diagnostické UI; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.112.0

- `AiProcessCpuEvidencePolicy` je nyní v Rust NativeCore (`ai_process_cpu.rs`)
  za scalar ABI `0x000D4600`, crate `13.30.0`. Jádro rozhoduje o srovnatelnosti
  CPU counter, reprezentativním pokrytí procesů a nullable procentu; WinUI,
  XAML, hardwarové I/O a vzhled zůstávají beze změny.
- Zachováno je rozlišení neznámé hodnoty od skutečné nuly, tick arithmetic
  `TimeSpan`, tolerance counter window, minimum 8 procesů a 75 % pokrytí,
  clamp 0–100 a `.NET Math.Round` ties-to-even. Platný native `false`/`null`
  je verdikt; managed fallback se použije jen při nedostupném rozhraní.
- Differential probe `devtools/probe-ai-process-cpu-evidence-native.ps1`
  porovnala 5 860 counter, 7 624 coverage a 22 096 percent případů nad skutečným
  managed policy i produkční DLL: 0 rozdílů. Benchmark použil reálný native
  snapshot 331 procesů, šest procentních výpočtů a jednu coverage kontrolu.
- Port je architekturní, ne slib rychlosti. Sonda naměřila 46,054 ms managed
  proti 64,254 ms native; žádné zrychlení se netvrdí. Cílem je přesun
  rozhodovací logiky do jediného jádra.
- Se starší nebo chybějící knihovnou zůstává funkční managed fallback. Žádné
  nové diagnostické UI; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.111.0

- Výběr CPU telemetrie z čidel LibreHardwareMonitor je nyní v Rust NativeCore
  (`cpu_telemetry.rs`) za stateful ABI `0x000D4500`, crate `13.29.0`. Jádro
  vybírá teplotu CPU, teplotu desky, celkové zatížení, efektivní takt a package
  power; WinUI vzhled, XAML a hardwarové I/O zůstávají beze změny.
- Zachována je přesná pravidla managed implementace: pořadí priorit senzorů,
  první vítěz na stejné úrovni, maximum jen u fallback priority, prázdné a
  chybějící hodnoty, embedded NUL, osamocené UTF-16 surrogáty a `Math.Round`
  s ties-to-even. Snapshot má 104 B a texty platí až do dalšího `add`/`destroy`.
- Differential probe `devtools/probe-cpu-telemetry-native.ps1` porovnala
  4 096 scénářů a 262 144 addů nad skutečným managed reducerem i produkční DLL:
  0 rozdílů. Zahrnuty jsou absence teploty, prázdné texty, hranice rozsahů,
  GPU/strict/board flagy i realistický pas se 82 senzory.
- Port je architekturní, ne slib rychlosti. Sonda naměřila 34,843 ms managed
  proti 93,223 ms native a 1 840 064 proti 2 760 064 alokovaných B; native cesta
  tedy v tomto fallback selektoru není rychlejší. Primárním cílem je přesun
  rozhodovací logiky do jediného jádra.
- Při selhání native sample se fail-closed nezveřejní částečný managed/native
  mix. Se starší nebo chybějící knihovnou zůstává funkční managed fallback.
  Žádné nové diagnostické UI; čtyři AC `Never` a nastavení Windows se neměnily.

## 17.110.0

- Výpočet čtyřbodové fan-křivky i AUTO65 regulátor cílové teploty jsou nyní
  v Rust NativeCore (`fan_curve.rs`) za safe scalar ABI `0x000D4400`, crate
  `13.28.0`. WinUI vzhled, XAML a hardwarové I/O zůstávají beze změny; řízení
  HID, čtení teplot a zápis otáček nadále patří managed vrstvě.
- Zachováno přesně chování .NET: `Math.Round` s ties-to-even, nezměněná
  `NaN` cesta do prvního segmentu, nekonečné hodnoty na krajních bodech,
  unchecked x64 odečítání a clampy 500–2100 RPM; AUTO65 drží minimum 1620 RPM.
  Koncové body křivky vrací syrové `r1`/`r4`, segmenty clampují jako dříve.
- Differential probe `devtools/probe-fan-curve-native.ps1` porovnala
  65 536 reálně normalizovaných křivek a 6 080 kombinací teploty, cíle a trendu:
  0 rozdílů. Stávající 4 096případový `RunFanCurveAllocationSmoke` prošel
  native-first cestou se shodnými RPM a nulovou alokací; žádné HID zápisy.
- Port je architekturní, ne slib rychlosti. Samostatná P/Invoke sonda naměřila
  4,347 ms managed proti 6,252 ms native na 200 000 volech, takže žádné
  zrychlení se netvrdí. Ve 4kanálovém ticku jde o řádově mikrosekundy; primárním
  cílem je přesun rozhodovací logiky do jediného jádra.
- Se starší nebo chybějící knihovnou se volání ani nezkusí a funkční managed
  fallback vrátí původní výsledek. Žádné nové diagnostické UI; čtyři AC `Never`
  hodnoty power plánu a veškerá nastavení Windows zůstala nedotčená.

## 17.109.0

- Čtení boot konfigurace už nepouští proces. `bcdedit /enum {current}` byl
  poslední primární read, který aplikace spouštěla jako dětský proces; nově
  odpovídá `spanky_get_bcd_current_rows_utf8` přímo z úložiště
  `HKLM\BCD00000000`, které elevovaný proces umí otevřít. `identifier`
  `{current}` se resolve z prvku `Elements\24000001` jediného objektu typu
  boot manager, hodnoty se čtou z podklíče `Elements\<id>` jako hodnota
  `Element`. Změřeno na skutečném store: 9 jmen souhlasí jméno i podoba,
  0 rozdílů, 1,22 ms versus 50,6 ms (41,4×) - a hlavně žádný start procesu.
- Rozsah je záměrný, ne nedělný: úkolem aplikace je zjistit, zda pojmenované
  nastavení v store je a jakou má hodnotu, ne reprodukovat text nástroje.
  Plný text by vyžadoval enumerci svazků a `IOCTL_STORAGE_GET_DEVICE_NUMBER`
  pro `device`/`osdevice`, dosazení aliasů a rozlišení jména podle typu
  objektu (`21000001` je `osdevice` u zavaděče, `filedevice` u jiného objektu).
  Tabulka proto pokrývá 11 id, o která aplikace žádá, a každá mezera -
  neotevřené úložiště, nejednoznačný boot manager, nečitelný typ nějakého
  objektu, nekompletní výčet, payload v rozporu s id, vícehodnotový prvek,
  token mimo tabulku - znamená
  „žádný verdikt". Nástroj pak zůstává fallback a nic se neztenší.
- Zapojeno na jednom místě, `BcdEditStateService`, takže cache, single-flight
  ani invalidace po změně se nezměnily; čtení po odstranění hodnoty
  (`SystemRepairDiagnosticsService`) už nespustí druhý proces a při selhání
  obou cest stále hází. Čtyři chráněné hodnoty power plánu se neměnily.
- Souběžně opraveno vlastní chybou, kterou našlo měření: identifikátor prvku
  se četl jako název hodnoty místo jako podklíč, takže jádro odpovídalo
  „žádný verdikt" na všechno. Testováno na store, kde daná nastavení jsou,
  i na synthetic payloadech; dynamicky vázané exporty zůstávají nedotčené.
- Nové ABI minimum `0x000D4300`, crate `13.27.0`: se starší knihovnou se
  volání ani nezkusí a postup zůstává u nástroje. Žádné nové diagnostické
  zobrazení do aplikace; vzhled a UI se neměnily.

## 17.108.0

- Ověření registrace mostu hardwarové telemetrie odpovídá jádro. Dvě brány ve
  `HardwareTelemetryBridgeService.Snapshot.cs` se přesvědčovaly o existenci
  privilegované úlohy spuštěním `schtasks /Query /TN <název> /FO LIST`; nově
  totéž zodpovídá `spanky_get_task_state` bez procesu. Změřeno proti nástroji
  na 37 skutečných názvech: 23 registrací a 8 absencí souhlasilo, 0 rozdílů;
  3 názvy zůstávají bez verdiktu (prázdný, bílý, 300 znaků), a to je správně -
  tam wrapper vrátí neúspěch a původní dotaz přes nástroj se spustí beze změny.
  Náklad jednoho čtení 24,75 ms versus 0,50 ms (řádově 50×, s tím že číslo
  native obsahuje i P-Invoke režii sondy).
- Oprava měřením, ne odhadem: verdikt „neexistuje" v jádře nikdy neexistoval.
  `state` porovnávalo chybu s `0x80070490`, ale `ITaskFolder::GetTask` i
  `ITaskFolder::DeleteTask` odpovídají na jméno, které scheduler nikdy
  neregistroval, `0x80070002` - úlohy jsou v úložišti XML soubory, takže
  chybějící objekt vypadne jako chybějící soubor. Týmž kódem odpovídá i
  `GetFolder` nad neexistující složkou, takže množina `is_absence` pokrývá
  všechny tři kódy a nezapomíná ani `0x80041325` z hlaviček. Důsledek byl
  dvójí: čtení vrátilo `-1` místo „nenastaveno" a `delete` nesložil „už
  neodstraněno" do úspěchu, jak jeho dokumentace slibuje. Přístup odepřený,
  nedostupná služba a zakázaná vlastnost zůstávají `-1` - brána se nesmí
  rozhodnout, že úloha chybí, jen proto, že jsme si ji nemohli přečíst.
- Zůstává nástrojové a záměrně: `/Create` (RegisterTask odmítá SYSTEM subjekt
  psaný ne-SYSTEM procesem, změřeno `0x80041318`, a mrtvý export nechceme),
  `/End` a `/Run` - mutace bez exportu, jehož paritu by prokázal až stop a
  start živé SYSTEM úlohy.
- ABI bez změny `0x000D4200`, crate `13.26.0`: starší knihovna na novém
  volajícím padá na fallback, proto nová brána nepotřebuje nový strop.

## 17.107.0

- Tři rozhodnutí stráže power plánu odpovídají jádrem (`power_guard.rs`): komu
  z naplanovaných úloh akce `Exec` patří, tedy zda ji vůbec smíme nahradit nebo
  smazat (`spanky_guard_exec_owned_guid_utf16`, vrací i GUID vlastního strážce
  do 37 jednotek UTF-16), který řádek vlastního stavového logu dokládá
  dokončený běh (`spanky_guard_status_line_is_successful`) a zda hodnota BCD,
  jejímž smazáním byl nástroj pověřen, v read-backu `bcdedit /enum {current}`
  pořád je (`spanky_bcd_setting_line_present`). Jde o brány nad textem, který
  už volající drží - portujeme je proto, že hranice musí být fail-closed a musí
  o nich rozhodovat jeden motor, ne proto, že by šlo o rychlost. ABI
  `0x000D4200`, crate 13.26.0.
- Zůstává managed, a záměrně: rozbor XML dokumentu úlohy (zakázané DTD a
  velikostní strop má managed čtečka), okno 16 KB nad stavovým souborem
  (přes hraniční posílat bajty by nepřeneslo žádné pravidlo), porovnání
  `SequenceEqual` nad textem strážného skriptu a text samotný
  (`BuildGuardScript`, `BuildCreateArguments`) - to je produkt, ne verdikt.
- Oprava měřením, ne odhadem: tabulka regulárního výrazu `\s` a
  `char.IsWhiteSpace` jsou týž seznam jednotek. `\s` je
  `[\f\n\r\t\v\x85\p{Z}]` a `\p{Z}` zahrnuje oddělovače řádků U+2028 a U+2029.
  Dosud rozdělené tabulky v jádře proto splynuly v jedinou; sweep nad 65 536
  jednotkami to odhalil jako jediné místo, kde jádro odpovědělo jinak než
  managed pravidlo (4 rozdíly), a test `power_guard` to nyní uzamýká.
- Parita 327 838 verdiktů, 0 rozdílů: E1 36 (včetně cizího skriptu,
  překroutěných přepínačů, environment expanze, redirectu, samostatného
  surrogátu v cestě a payloadu 40 000 znaků), E1-SWEEP 131 070 (jednotka za
  přepínačem `/C` a jednotka mezi skriptem a GUID), E1-XML 7 (skutečné XML
  úlohy produkční cesty), E2 36, E2-SWEEP 65 535 (jednotka uvnitř razítka),
  E3 84 (3 jména × 28 těl výstupu `bcdedit`) a E3-SWEEP 131 070. Export odmítl
  2 vstupy (cesta skriptu mimo ASCII), wrapper odmítl 3 (NUL) a 1 vstup s NUL
  zůstal u managed pravidla. `PROBE_POWER_GUARD_OK`.


- Čtyři strážci argumentů privilegovaného spouštěče odpovídají jádrem: instance
  ID zařízení před `pnputil /remove-device` (`name_rules.rs`,
  `spanky_device_instance_id_is_bus_enumeration`), ověřitelnost manifestu
  aktualizace před stažením (`release_guard.rs`,
  `spanky_github_asset_manifest_is_verifiable`), shoda spouštěče s procesem
  před jeho zabitím (`launcher_names.rs`, `spanky_launcher_startup_matches`)
  a podpora Exostenza u GPU (`spanky_gpu_supports_exostenza`). Jde o pravidla
  nad textem, který volající už drží, portované proto, že hranice musí být
  fail-closed: chybný argument nesmí otevřít bránu k odstranění zařízení,
  stažení cizího manifestu ani zabití procesu podobného jména. ABI
  `0x000D4100`, crate 13.25.0.
- Nový princip v jádru: prázdná jehla nic neodpovídá. `equals_ascii` i
  `contains_ascii` odmítají prázdnou jehlu, ačkoli managed `Equals("","")`
  je true - jediná prázdná jehla, kterou literál v tomto souboru vyprodukuje,
  je rozbitý ne-ASCII literál, a taková chyba nesmí otevřít bránu.
- Wrapper odmítá null, NUL, LF uvnitř procesních jmen (oddělovač seznamu) a
  argument delší než čtecí strop 1 048 575 jednotek; ne-ASCII jehla u spouštěče
  zůstává na managed pravidlu. C# je native-first se zachovaným managed
  fallbackem byte za bytem.
- Parita 524 371 verdiktů, 0 rozdílů: USB 262 164 (20 korpus + sweep 65 536
  BMP jednotek × 4 tvary u značky `USB\`), MANIFEST 22 (včetně LF/CR/NEL
  ocásků a ne-ASCII algoritmů), LAUNCHER 262 176 (30 fixtur + sweep vedle
  značky i vedle jména procesu, české cesty, surrogate hranice, příkaz
  1 100 000 znaků nad stropem = export -1), EXOSTENZA 9. Wrapper odmítl 10
  očekávaných vstupů (NUL/LF), export odmítl 1 přetečení. `PROBE_ARGUMENT_GUARDS_OK`.

## 17.105.0

- Tři tabulky tierů, nad kterými rozhoduje zásah, odpovídá jádro: předpony cest
  naplánovaných úloh (`TaskSafetyService`, 7 kritických + 7 podmíněných), jména
  služeb (`ServiceSafetyService`, 25 kritických + 20 podmíněných) i přípona
  instance jednoho uživatele (`CDPUserSvc_f4a2`), a sekce, do kterých si
  automatický ladící engine nesáhne (`AiAutomaticMutationGuard`, 4 sekce + skupina
  Explorer + předpona `ai.`). Důvod je zákon z dávek 93 a 98-102: omyl ve
  svolující straně vypne servicing úlohu, zastaví kritickou službu nebo pustí
  engine do teritoria vyhrazeného člověku, takže hranice musí být fail-closed -
  ne že by port něco zrychlil. Nově `safety_tiers.rs` se čtyřmi dotazy:
  `spanky_task_path_safety_level`, `spanky_service_name_safety_level`,
  `spanky_ai_tweak_section_is_manual`, `spanky_ai_tweak_id_is_owned`. Odpovědí
  je jedna ze tří úrovní a čísla jsou shodná s `TaskSafetyLevel` i
  `ServiceSafetyLevel`, volající proto jen přetypuje; `-1` zůstává „žádný
  verdikt". ABI `0x000D4000`, crate 13.24.0.
- Jádro tady poprvé nad U+007F neodmítá, ale odpovídá. Stoji to na změření, ne
  na domněnce: všechny položky tabulek jsou ASCII a `OrdinalIgnoreCase`
  nesloží žádnou jednotku ≥ U+0080 na ASCII jehlu - sweep 65 408 BMP jednotek
  proti 26 jehlám vlastních tabulek dal `ascii_fold_would_mislead=0`. Přesně
  jedna jednotka se invariantním velkým písmenem shoduje s ASCII (`017F->S`,
  long s), a právě proto okénko, se kterým se porovnává, musí být celé ASCII.
- Parita 540 verdiktů ve čtyřech korpusích, 0 rozdílů oproti pravidlům přesně tak,
  jak stála před portem: 159 cest úloh (67 kritických / 65 podmíněných / 27
  volných), 172 jmen služeb (78 / 69 / 25), 94 dvojic sekce × skupina (62
  chráněných / 32 volných) a 15 identifikátorů (3 / 12); 498 verdiktů vzalo
  jádro, 7 padlo na čtecí strop. Diff samotných tabulek: 65 položek přijalo
  jádro všech 65 a z 3 476 jednonáhradkových mutací nepřijalo ani jednu
  (`jadro_prijal_mutaci=0`, `rozdilu_core_vs_produkcni_tabulka=0`). Hranice:
  null pointer `-1`, vnitřní nula odmítnuta 4/4 a produkce zůstala stejná 4/4,
  na čtecí hranici 1 048 575 odpověď přišla, o znak výš už ne. Sonda
  `devtools/probe-safety-tiers-native.ps1`.
- Co zůstává záměrně managed: české důvody přiřazené k tieru, brána
  `build >= 26100` a samotné rozbalení `TweakDefinition` - to vše není
  textové pravidlo. Neportují se ani čištění jmen souborů přes
  `Path.GetInvalidFileNameChars()` a `LooksLikeDirectDownload`, které pracují
  nad `Uri`; obojí je gramatika runtime, ne tabulka, a port by ji jen napodoboval.
- Měřeno, aby zůstal popis poctivý, ne jako přínos: jedno zavolání jádrem 1,84 µs
  proti 0,83 µs managed řetězci, tedy jádro je pomalejší a port nic nezrychluje -
  přináší pokrytí a jedinou fail-closed hranici místo pěti kopií tabulek.

## 17.104.0

- Tři tabulky jmen, nad kterými rozhoduje mazání, odpovídá jádro: chráněné
  cache adresáře (`SafeTempCleanupService`), komponenty, které build 26100
  odebral (`WindowsComponentCatalogPolicy`), a dvě jména kořenů, která si
  startup cleanup smí vzít na sebe (`DataRootCleanupService`). Důvod je zákon z
  dávek 93 a 98-101: omyl ve svolující straně tabulky smaže uživatelská data,
  takže hranice musí být fail-closed - ne že by port něco zrychlil. Nově
  `protected_names.rs` (devět + pět + dvě jména) se třemi dotazy:
  `spanky_temp_cache_directory_is_protected`,
  `spanky_service_component_is_retired`,
  `spanky_legacy_root_name_is_recognized`. ABI `0x000D3F00`, crate 13.23.0.
- Parita 396 verdiktů, 0 rozdílů oproti pravidlům přesně tak, jak stála před
  portem: 207 v pěti trecích korpusů (cache cesty a odstrojené komponenty ve
  čtyřech stavbách 22 000 / 26 099 / 26 100 / 26 300, aby zůstalo zachované
  `build >= 26100`; 167 odpovědí jádra, 40 bez verdiktu, 64 přijato / 143
  zamítnuto), 183 v diffu samotných tabulek (16 členů jádro přijalo všechna, ze
  167 mutací nepřijalo ani jednu a 32 jich odmítlo) a 6 případů nad skutečnými
  adresáři. Sonda `devtools/probe-protected-names-native.ps1`.
- Reparse point se jménem z tabulky zůstává zamítnutý, protože u kořenu
  rozhoduje i to, že adresář existuje, není spojení a je prázdný - to textová
  odpověď nenahradí, a proto tam zůstal dohled nad souborovým systémem. Stejný
  důvod má vyňatí jména z cesty (`GetFileName` /
  `TrimEndingDirectorySeparator`) a srovnání verze, které není textové pravidlo
  vůbec.
- Brána nad U+007F není opatrnost nic nedělající: `fold_unit` skládá dlouhé s
  na `S` a tečkované i na `I`, managed `OrdinalIgnoreCase` nesloží nic -
  změřeno na tří příkladech (`managed_shoduje=0`). Žádná jednotka ≥ U+0080 se
  přesto nerovná žádnému ASCII znaku, který tyto tabulky používají: sweep
  65 408 jednotek BMP (včetně surrogate, 0 výjimek) proti 40 jehlám, ktere
  tabulky skutine obsahuji, dal `ascii_fold_would_mislead=0`, tudíž odmítnutí
  nikdy nezadrží shodu. Mimo BMP rozhoduje délka. Null pointer je `-1` u tří
  exportů, facade odmítne text s vnitřní nulou 3/3 a čtecí strop 1 048 575
  odpoví přesně na hranici.
- Poctivé měření (31-52 vstupů × 200 opakování): verdikt managed 0,01-0,02 µs
  proti primému exportu 0,79-1,56 µs, poměr 0,01×-0,09×. Žádné rozhodnutí se
  nezrychlilo - port přesunul tabulku do jádra. Produkční číslo v sondě není
  vypovídací, nese reflexní dispatch; publikuje se jen řádový rozdíl, a ten tu
  není.


## 17.103.0

- Šest strážných pravidel, která stojí před rozbalením, zásahem nebo stažením,
  odpovídá jádro: členové archivu a typy položek (`ArchiveSafetyService`),
  jméno služby, kterou smí transakce pozastavit (`GTweakPortCatalog`), cesta
  naplánovaného úkolu (`TaskSchedulerService`), původ installeru
  (`AppUpdateService`) a tvar commitu upstream zdroje (`WinUtilServicePolicy`).
  Důvod je zákon z dávek 93, 98 a 99 - fail-closed hranice, ne zrychlení. Nově
  `entry_guard.rs`, `name_rules.rs` (80znaková abeceda služby, gramatika cest
  planovače) a `release_guard.rs` (63jednotkový oficiální prefix, 40místý
  objektový identifikátor) se šesti dotazy:
  `spanky_archive_entry_parts_are_safe`, `spanky_archive_listing_types_are_plain`,
  `spanky_service_start_name_is_valid`, `spanky_task_path_is_valid`,
  `spanky_release_installer_url_is_official`, `spanky_git_commit_is_canonical`.
  ABI `0x000D3E00`, crate 13.22.0.
- Parita nad 439 verdiktech šesti korpusů, 0 rozdílů oproti managed pravidlům
  přesně tak, jak stála před portem; jádro se postaralo o 403, 36 odmítnuto
  (93 přijato / 346 zamítnuto). Korpus členů archivu obsahuje i řádky produkčního
  `RunArchiveEntrySmoke`, tedy 3 povolené a 18 zamítnutých jmen, a matici
  52 jmen × 6 předpon.
- Hranice se měří, nedělí se z domněnky: null pointer je `-1` (3 syrové
  exporty), text s vnitřní nulou odmítne facade u všech šesti pravidel, čtecí
  strop 1 048 575 odpoví a jednota navíc už ne - verdikt je v obou případech
  týž. Tvrzení obou modulů, že `OrdinalIgnoreCase` nesloží jednotku ≥ U+0080 na
  ASCII znak, ověřuje sweep přes celých 63 360 jednotek BMP proti 95 ASCII
  jehlám: `ascii_fold_would_mislead=0`. Mimo BMP rozhoduje délka (surr. pár ≠
  jedna jednotka), proto i prefix test odpovídá `false` bez tabulky.
- Kde zůstává managed, je rozhodnutí s důvodem: `IsNullOrWhiteSpace`,
  `IsPathRooted` a `Split('.')[0]` nad cestou jsou gramatika .NET/Win32, jejíž
  přepis by portoval runtime místo pravidla aplikace - změřeno, `IsPathRooted`
  bere na tomto runtime `C:relative\x` i `C:` jako kořenové, ale `a:bat` ne.
  A výjimka u archivu pojmenovává konkrétní segment, proto jádro odpovídá jen
  dotaz „je bezpečný“: přijatý člen druhý průchod nepotřebuje a odmítnutý
  ještě projde segmenty v managed kódu, aby text výjimky zůstal týž.
- Poctivé měření (200–20 opakování, ne jeden běh): verdikt managed 0,01–0,30 µs
  proti primému exportu 0,11–0,47 µs, poměr 0,09× až 1,60×. Žádné pravidlo se
  nezrychlilo řádově - port přesunul rozhodnutí do jádra; produkční cesta
  naměřená sondou (0,20–8,76 µs) v sobě navíc nese reflexní dispatch, který
  sonda potřebuje k přístupu k interním metodám.
- Oprava plánování: handoff uváděl jako cíl `GTweakLocalScriptService` se
  skenem `https?://…`. Soubor žádný sken ani JSON nemá - regex žije v
  `GTweakToolsetService` nad staženým HTML, což je produktová HTTP cesta,
  ne portní kandidát. Reálné zbývající managed brány jsou těch šest výše.

## 17.102.0

- Tři klasifikační seznamy rozhodující o bezpečnosti jsou data v jádře.
  `PrivilegedActions` říká, kterou akci smí worker vzít jen s právy správce,
  `HandledActions` říká, kterou host vůbec dispatchuje, a
  `CriticalServiceDenylist` s `CriticalServiceFragments` rozhodují, které službě
  se nesahovat. U všech tří jde o hranici, která pouští elevovaný proces nebo
  odmítá zásah, tedy o důvod fail-closed - ne o zrychlení. Nově
  `worker_actions.rs` (33 + 37 jmen) a `critical_service.rs` (38 identit + 16
  podřetězců) se třemi dotazy: `spanky_worker_action_requires_elevation`,
  `spanky_worker_action_is_handled`, `spanky_ai_service_is_critical`. ABI
  `0x000D3D00`, crate 13.21.0.
- Parita se počítá nad korporusem jmen, ne nad vzorkem: 583 verdiktů, o které se
  postaralo jádro (ELEVATION 189, HANDLED 226, CRITICAL 168), 0 rozdílů oproti
  managed pravidlům přesně tak, jak stála před portem. Aba se kontrolují
  zvlášť a obousměrně - kopie 33 + 37 + 38 + 16 jmen se porovnává s množinou
  produkce, takže port nemohl převést jiná data, než aplikace gerçekten drží.
  Kontrola pokrytí navíc říká, že všech 33 privilegovaných akcí je zároveň
  dispatchovaných.
- Fail-closed hranice se prokazují, ne předpokládají. Text s vnitřní nulou
  produkční předměstí odmítne (4/4) - a je to stráž, která něco ztrácí: syrový
  export by u 2 z nich přečetl useknuté `sfc` / `service-set` a odpověděl
  pravdu tam, kde managed zná neznámé jméno. Null pointer je `-1` u všech tří
  dotazů, čtecí strop 1 048 575 jednotek platí přesně na hranici a jméno za ní
  stále dopadne na managed verdikt (změřeno: `managed=True wired=True`).
- Brána „jádro odpovídá jen čistě ASCII“ je zdokumentovaná měřením a opravuje
  domněnku z návrhu davky: `OrdinalIgnoreCase` na tomto runtime nesloží `ſ`
  (U+017F) na `S` ani `ı` (U+0131) na `I`, takže u seznamů jmen brána nic
  neztrácí - `ascii_fold_would_mislead=0`. Skutečné rozlišení leží jinde:
  `IsCriticalService` si nad U+007F vybírá větev s `ToLowerInvariant`, a ta
  umí rozložit až do ASCII - jméno `DIS` + U+212A (KELVIN SIGN) v ní je slovo
  `disk`, takže managed řekne „kritická“, kdežto ignore-case větev řekne opak
  (`managed_branches_disagree=1`). Jádro si mezi dvěma managed větvemi vybírat
  nemá, a proto nad U+007F mlčí.
- Měření se hlásí poctivě i když nelichotí: 382 lookupů trvalo managed
  0,027 ms a jádru 2,105 ms, tedy asi 5,5 µs na dotaz. Tenhle port cestu
  neurychluje - přesunul rozhodnutí do jádra. Pro produkci je dopad řádově
  1 ms na stovky kontrol v jednom AI pasu, který sám trvá stovky ms.
- Redundance, kterou port odhalil: ochrana `!string.IsNullOrWhiteSpace(action)`
  v `RequiresElevation` nemůže změnit verdikt - žádné jméno seznamu není mezera
  a členství se ptá celého textu. Sedm mezerných formulací odpovídá shodně
  nepravdou, pět z nich už stihne zodpovědět jádro a dvě (NBSP, zero-width
  space) odmítne na managed cestu.

## 17.101.0

- Rozhodovací tabulka Default Guardu je data v jádře. `WindowsDefaultGuardService`
  je jediné místo, které řekne, že nalezená hodnota je odchylka od výchozího
  stavu Windows; její verdikt pouští buď smazání, nebo přepsat hodnoty pod HKLM
  a určuje, které skupiny smí worker vzít s právy správce. Nově
  `default_guard.rs` (11 pravidel, 8 skupin) se čtyřmi dotazy:
  `spanky_default_guard_expected_kind`, `..._restores_by_removing`,
  `..._needs_administrator` a `..._should_restore`.
- Parita se počítá nad maticí, ne nad vzorkem: 11 pravidel × 9 druhů hodnoty ×
  44 tvarů hodnoty = 4 356 verdiktů s 0 rozdíly (346 vrátit, 3 978 nechat, 32
  výjimek, které vyhodila i stará cesta), k tomu 88 buněk druhu hodnoty, 11
  dotazů na mazání (6 maže hodnotou) a 13 dotazů na skupinu (5 vyžaduje
  správce). Lokální kopie tabulky se pole po pole srovnala s tabulkou produkční,
  takže port převzal právě ta data, která aplikace gerçekten drží.
- Jádro odpovědělo 624× a pětkrát se verdiktu záměrně vyhnulo – u skupiny,
  která v tabulce není – takže managed fallback zůstal po portu dosažitelný a
  změřený, ne jen zachovaný.
- Přes hranici putuje vykreslený text a číslo druhu, nikdy CLR typ. Text "-1"
  pod druhem DWORD by v jádře vypadal jako celočíselná -1, na niž se
  `SvcHostSplitThresholdInKB` vrací; je to jediná dvojice, kde by jádro
  odpovědělo jinak. Produkční předměstí proto pouští jen dvojice, které může
  registru davvero vyrobit – absenci, text pod STRING a číslo pod DWORD. Osm
  takových dvojic sonda řeší zvlášť a všech osm odpoví jako před portem.
- Měřeno: 0,102 µs na managed verdikt proti 0,104 µs na jeden dotaz jádra.
  Sonda kladla jádru tři dotazy na řádek, proto celek vyšel 0,33× – žádné
  zrychlení, portuje se fail-closed hranice před strojovým zápisem.
- Crate `13.20.0`, ABI `0x000D3C00`, `Spanky.NativeCore.dll`
  `B4225CF299E1F69D747A2A642CC670736B5CBFA906A6EC55602F2717777B6C51` / 767 488 B.
  Žádná změna ve vzhledu ani v UI.

## 17.100.0

- Brána privilegovaného spouštění odpovídá v jádře. `PrivilegedProcessRunner`
  je jediné místo, které pustí `netsh`/`powercfg`/`pnputil`/`dism`/`sfc`/
  `ipconfig`/`usoclient` zvýšeným oprávněním; jeho sedm jmen a jeden tvar
  argumentu na každé z nich jsou čistá funkce nad textem, který už volající
  drží, a hranice, která musí být fail-closed. Nově `privileged_gate.rs` s
  exporty `spanky_privileged_executable_allowed` a
  `spanky_privileged_arguments_allowed`.
- Parita 0 rozdílů na 86 dvojicích (43 přijatých, 43 zamítnutých), kde oracle
  = pravidla před portem, kandidát = produkční cesta a třetí metrika říká, že
  jádro skutečně odpovídalo: 85 verdiktů, 1 záměrný ne-verdikt. Řídicí znaky
  (CR, LF, NUL) jádro nehodnotí vůbec – `ValidateRequest` je zamítne dřív, než
  pravidla začnou, a `ValidateRequest` je zamítá i po portu.
- Dvě chování, která port musel ponechat beze změny a měření je ukázalo:
  `switch` nad název spouštěče porovnává ordinálně (název už snížil
  `ValidateRequest`), proto jádro rovněž neskládá; a `int.TryParse` na token
  `U+00A0` + číslice selže (naměřeno `False`), tedy i tam rozhoduje managed
  pravidlo.
- Zjištění z výrobního okruhu, ne změna: reset na DHCP
  `dnsclient set dnsserver name="…" source=dhcp` brána zamítá, protože
  kontrakt vyžaduje ` address=`. Odmítá ho i před portem; chování jsme
  nezasáhli, jen je zdokumentovali.
- Měřeno nad týmž okruhem: pravidla v managed 0,071 ms proti 0,110 ms za
  verdikt jádra za 86 dotazů, tedy 0,64× – port nic nezrychluje, přidá ~0,5 µs
  navíc na kontrolu, která předchází spuštění procesu za milisekundy.
  Vydáváme pro pokrytí a pro fail-closed hranici, ne pro rychlost.
- Fallback zůstává: jádro bez exportu nebo ne-verdikt rozhodují přesně stará
  managed pravidla. Crate `13.19.0`, ABI `0x000D3B00`,
  `Spanky.NativeCore.dll`
  `FFF8D7FF1ADABF4A26DDD5E77FB3510ECB0551CD0B1C6FBC3329E47E14E8F7AA` / 760 320 B.
  Žádná změna ve vzhledu ani v UI.

## 17.99.0

- Tabulka resolverů se skládá z textu staženého sítě, takže čtyři searche nad
  cizím tvarem odpovídají jádro: `spanky_parse_dns_upstream_utf8` přečte
  volací místa `CreateUdpTcp`/`CreateDoh`/`CreateDot`/`CreateDoq`, výchozí
  porty, HTTPS bránu a slučování klíčů bez rozdílu velikosti písmen.
- Měřeno na skutečném dokumentu (62 188 B, 340 volacích míst): sken v jádře
  0,344 ms proti 0,520 ms přes `Regex`, tedy 1,51×; celek přes hranici FFI
  0,752 ms, protože UTF-8 kódování a dekódování řádků ten rozdíl spotřebují.
  Vydáváme pro pokrytí, ne pro rychlost – žádné tvrzení o zrychlení.
- Parita 0 rozdílů na 226 vstupech, kde jádro odpovědělo, s oraclem = původní
  managed builder a kandidátem = produkční cestou `ParseUpstreamSource`
  včetně mapování na `DnsResolverDefinition`. Tři vstupy nemají verdikt
  záměrně: uvozovka obsahující tab nebo nový řádek se do řádkové tabulky
  nevejde a prázdný dokument; tam služba čte text sama jako dřív.
- Zjištění z měření, ne z dokumentace: `Uri.TryCreate` ořízne bílé okraje,
  bere `\\` jako `/` a prázdný port za dvojtečkou znamená výchozí port
  schématu; `int.TryParse` selže-li, řádek přežívá na výchozím portu
  protokolu; `StringComparer.OrdinalIgnoreCase` skládá znak za znak, kdežto
  Rust `to_lowercase()` může řetězec prodloužit, proto klíč skládá 1:1.
- Crate `13.18.0`, ABI `0x000D3A00`, `Spanky.NativeCore.dll`
  `F33D900620A3C478D6E96BF3A4CAB97D5A2F61CD1D3A5B292BF3D177BFC70F0B` / 749 056 B.
  Žádná změna ve vzhledu ani v UI.

## 17.98.0

- Úklid duplicit výkonového plánu už se na aktivní schému neptá procesem.
  Měřeno: `powercfg.exe /getactivescheme` 20,2 ms (rozptyl 19–22,4 ms) proti
  0,101 ms za `PowerGetActiveScheme` v jádře, tedy 200× a jeden launch, který
  se dále neopakuje na každý kandidát úklidu. Parita zdrojů: 20/20 shodných
  GUID, 0 rozdílů.
- Změna je jen ve volbě zdroje verdiktu. `TryEnsureDuplicatePowerPlanDeletionStillSafeNative`
  posílá GUID přímo do stejné managed kontroly
  `EnsureDuplicatePowerPlanDeletionStillSafe`, takže odmítnutí i text výjimky
  zůstávají stejné; jádro bez exportu stále padá na ověřený nástrojový read.
  Žádné nové ABI – export je vydán dávku 85 a dříve.
- Smoke 205 (`RunPerformanceGuardCommit205Smoke`) zůstává čistě in-memory:
  jeho nový delegát odpovídá „jádro nepoví“, čímž drží původní kontrakt
  kroků `guard → committed → read → remove` bez živého schématu.
- Zamítnuto měřením, ne odhadem: `defrag.exe <disk> /A /U /V` (3 pevné disky,
  29,5–105,6 ms na launch). Na buildu 26300 neexistuje `defragapi.dll`
  (`LoadLibraryExW` selže) a `defragproxy.dll` nabízí jen `DllGetClassObject`,
  tedy COM prostřek pro službu; verdikt „OK/check“ je odpověď `defragsvc`,
  nikoli text, který by šel přečíst z registru. Nástroj zůstává.

## 17.97.0

- Inventura ovladačů skončila v procesu. Měřeno: nativní průchod SetupAPI
  110–160 ms (200 zařízení, 37 906 B), režie spuštění workeru 345–374 ms z
  dávky 85. Worker přitom dědí náš token, takže u čtení bez privilege přidává
  start procesu a nic navíc – stejnou větu už v repozitáři sepsal
  `InstalledAppService` pro detail sken balíčků.
- Nativní průchod má cooperativní zrušení: `spanky_get_driver_inventory_utf8`
  otevírá parametr `cancel` a čte ho jednou na zařízení. Zrušený průchod odpoví
  `-1`, tedy žádný verdikt – zkrácený seznam zařízení se nikdy nepublikuje jako
  kompletní inventura. Měřeno: 400 průchodů s předem nastaveným flagem vrátilo
  `-1` za 1,0–1,4 ms a počtem handle vyrostlo o 2 (569 → 571); zrušení 20 ms
  po startu proběhlo do 31,9 ms.
- Rozpočet 45 s je teď cooperativní (`CancellationTokenSource` + flag), ne
  zabití dětského procesu. Důkaz in-process:
  `WORKER_PROXY_SMOKE_OK drivers=200 apps=81 services=294`.
- Spolu s `drivers` jsem odstranil čtyři další nezapojené read akce workeru
  (`apps`, `services`, `feature-state`, `feature-states`) – žádný volající,
  ověřeno v celém repozitáři. Padl tím i `GetStatesLocalSnapshotAsync` a
  `WorkerExecutionContext.IsWorker` termín ve volbě detailního skenu balíčků.
- `repair-scan` zůstává v workeru z měřitelného důvodu: jeho IPC smoke
  (`--repair-worker-ipc-smoke`) je součástí striktní brány
  (`tools/verify-repair-parallel.ps1`, voláno `build-release.ps1:535`) a
  kontroluje sedm oblastí přes deserializaci i vyřešení health stavu. Přesun
  by znamenál přepis brány, ne úsporu.
- Záměrná změna chování: selhání `SetupDiGetClassDevsW` dřív vrátilo prázdnou
  inventuru (0 zařízení); teď odpovídá `-1` jako žádný verdikt a volající řekne
  „NativeCore driver inventory is unavailable." Zrušení se od nedostupného
  jádra liší – `token.ThrowIfCancellationRequested()` před toutéž výjimkou.
- ABI `0x000D3900` (mění se podpis exportu), crate `13.17.0`.


## 17.96.0

- Řádek `NTFS 8.3 names` v poradci bral číslici „volume state is: N" a popsal ji
  hodnotovou škálou systémové politiky („Enabled on all volumes", „Per-volume").
  Číslice svazku (0/1) a politiky (0–3) nejsou ve stejné škále a ani jedna sama
  neodpovídá na otázku:
  `fsutil 8dot3name query` váží nastavení svazku proti politice a tiskne vlastní
  závěr. Na C: je nastavení svazku `0` (vytváření zapnuto), politika `1`
  (vypnuto na všech svazcích) a nástroj z toho dovozuje `DISABLED` – aplikace
  hlásila „Enabled on all volumes". Text řádku teď čte jedinou souhrnnou větu
  `Based on the above settings, 8dot3 name creation is …`. Kotva na jejím
  úvodu je nutná: týž základ „8dot3 name creation is" se objevuje i v závorkách
  u obou nastavení, kde popisuje nastavení a ne výsledek. Bez věty, tedy i při `Error 5` nebo
  zkráceném výstupu, je výsledek `Nezjištěno`.
- Měřeno, proč u tohoto zjištění zůstává proces: stav konkrétního svazku nemá
  registrační umístění. Probe spuštěný elevated otevřel `SYSTEM\MountedDevices`
  a pro každý název `\DosDevices\` (C:, D:, E:, V:) podklíč nenašel – klíč nese
  jen hodnoty; politika `NtfsDisable8dot3NameCreation` je v
  `Control\Filesystem` jedna pro celý systém a je to právě ona, co `fsutil`
  váží. Teplé čtení `fsutil` trvalo 12 ms, studené 344 ms, takže čtení nástroje
  je nejlevnější zdroj správného závěru.
- Dvě pravidla pro číslice (stav svazku, `8dot3name`) jsem z jádra odebral,
  protože po opravené větě už je nikdo nevolá – nevyužívaný export v DLL
  nenechávám. ABI zůstává `0x000D3800`: případný starý volající dostane `-1`
  a zůstane u vlastního vzoru, takže odebrání pravidla si nevyžádalo nový
  typ ani bránu. Crate `13.16.0`.
- Sonda zkrácená na dvě zbývající pravidla: 815 888 srovnání obou algoritmů,
  0 rozdílů, 36 102 odmlčení z toho 0 v ASCII, a obě odstažená pravidla
  odpoví `-1` (`retiredRules=2 stillAnswering=0`).
- `SSD_TRIM_PARSER_SMOKE_OK` hlídá nově i samotný závěr: plný text `fsutil`
  musí dát `DISABLED`, učený bez souhrnné věty a text s chybou musí dát
  `null`; značka smoke je `… eight=verdict-only …`.

## 17.95.0

- Pět textových otázek, které dosud kladl managed vzor, počítá jádro: číslice
  `NTFS DisableDeleteNotify`, číslice `DisableLastAccess`, číslice stavu svazku a
  stavu `8dot3name` z výstupu `fsutil`, a tři pole argumentu `/setacvalueindex`,
  který si aplikace sama napsala pro `powercfg`.
- Pravidlo `TRIM` potřebovalo hranici slova, takže jádro nese tabulku třídy
  znaku vygenerovanou z běhové odpovědi. Generátor se ptá `[regex]'\b='` na
  každou z 65 536 jednotek; oracle `\w` vynechal právě `U+200C` a `U+200D`, které
  hranice počítá jako slovo, a tabulka s nim nesouhlasila na dvou jednotkách –
  test `the_joiners_are_word_units_although_the_class_is_not` to hlídá.
- Parita měřená, ne odhadovaná: 941 418 srovnání obou algoritmů, 0 rozdílů; 16
  vyčerpávajících auditů po 62 758 jednotkách na pozici, kde se pravidlo rozhoduje
  (před názvem i za číslicí, na pozici písmene, oddělovače, mezery i číslice), a
  88 výrobních tvarů včetně českých hlášek.
- Odmlčení má jen zdokumentované třídy: číslice mimo ASCII a nepárové surrogáty
  (41 656 odmlčení, z toho 0 v ASCII), vnořená NUL, kterou facade odmlčuje už
  před přechodem, a text přes 1 MB. Pravidlo pak neodpoví a volající zůstane u
  svého vzoru; `int.TryParse` zůstává u volajícího, tedy číslo, které odmítne
  managed, je neznámé i tady.
- Čas obou algoritmů na týchž tvarech, devět soběstačných měření: nic se
  nezrychlilo. Celý rozsah poměrů je 0,29–1,70× a měření se navzájem liší víc
  než rodiny mezi sebou: `TRIM` 0,58–1,17×, `DisableLastAccess` 0,70–1,70×, stav
  svazku 0,55–1,04×, `8dot3name` 0,40–0,60×, argument `/setacvalueindex`
  0,41–0,59×, shodný argument 0,80–1,13× a argument bez shody 0,29–0,71×.
  Absolutní rozdíl je všude 0,1–1,6 µs, tedy pod šumem cest, které před otázkou
  platily spuštění nástroje v milisekundách – port odůvodňuje pokrytí, ne
  rychlost.
- Proč tato pravidla zůstávají krátká, měřeno taky: na 20 480 jednotkách prohrává
  sken po jednotkách 0,01–0,02× a zpevnění řetězce místo jeho zkopírování
  marshaléro nic nemění – čtyři měření dávají 1,9–6,5 % tam i zpět. Ten samý
  rozklad zavřel pátého kandidáta, verzi modulového manifestu: prověřit soubor
  celý stojí 6,5–7,7× víc než kompilovaný vzor, který zastaví na první řádce,
  takže `PowerShellCenterService` zůstává u vlastního regexu.
- `fold_unit` má rychlou cestu pro ASCII a dvě strážní procházky textem se slily
  v jedinou (`fold_and_digit_are_provable`); řádek `/setacvalueindex` se skládá
  do jednoho bufferu místo čtyř alokací. Obojí jen šetří práci, kterou pravidlo
  dělá tak jako tak – test `one_pass_answers_what_the_separate_passes_answered`
  drží, že slité stráže odpovídají oběm zvlášť – a v měření se to neojevilo jako
  zrychlení, hodnoty zůstaly v témž pásmu.
- ABI zůstává `0x000D3800`, crate `13.15.0`. Ochranná pravidla a read-back
  zůstávají v managed volajících.

## 17.94.0

- Tři kodeky, které dosud kompilovaly vzorec na místě volání, počítá jádro:
  zpráva z redirected běhu PowerShellu (`#< CLIXML` proudy `Error`/`Output`),
  třída znaku, která z release zdroje udělá název cache balíčku, a přímý
  spouštěcí soubor, který hodnota `Run` ve skutečnosti startuje.
- Kodek zprávy obsahuje kompletní `WebUtility.HtmlDecode`: pojmenované entity
  se dotazují na 253 párů, které jsme vyčetli z běhové tabulky runtime
  (`System.Net.WebUtility+HtmlEntities`), ne z opsaného seznamu; číselná těla
  decimálně i hexadecimálně, neznámá entita se vrací jako text přesně jako
  managed.
- Parita měřená, ne odhadovaná: 1 332 004 srovnání obou algoritmů, 0 rozdílů.
  253 pojmenovaných entit, 57 924 číselných těl (rozsah skalárů v obou zápisech
  plus meze a přetečení) a 22 vyčerpávajících auditů po 65 535 jednotkách na
  pozici, kde se kodek rozhoduje.
- Odmlčení má jen zdokumentované třídy: surrogáty a čtyři jednotky, jejichž
  horní/dolní model se rozcházejí (`İ`, `ı`, `ſ`, kelvinské `K`),
  číslice mimo ASCII, vnořená NUL (tu odmlčuje i facade před přechodem) a
  číselné tělo, které managed ořízne nebo podepíše. Kodek pak neodpoví a
  volající zůstane u svého vzorce.
- Čas obou algoritmů na týchž tvarech: zpráva 49,09 → 25,92 µs (1,89×),
  spouštěcí příkaz 9,50 → 1,96 µs (4,85×), název zdroje 0,52 → 0,58 µs a
  63 KB zpráva 727 → 1 031 µs, tedy obě srovnatelné.
- Zavřeno měřením, ne odhadem: dvě čtení fóra s uvolněním ovladače — verzi z
  titulku a `href` odkazu na příspěvek. Na 63 KB vstupu 11,79 µs proti 612,21 µs
  (0,02×) – sken po jednotkách nemůže následovat SIMD prefix kompilovaného
  regexu a ani samotná ABI hranice (délka stringu + kopie) tam nedá víc než
  řádově 0,16×. Exporty proto nejsou napojené a stránka zůstává u vzorce.
- `fold_unit` má rychlou cestu pro ASCII (malá abeceda se posune o 0x20, ostatní
  pod 0x80 se nemění), což zlevňuje každý ignore-case sken v jádře; chování je
  identické a audity to znovu potvrdily.
- ABI `0x000D3700`, crate `13.14.0`, nová feature `Win32_System_Environment`
  pro substituci proměnného bloku u spouštěcího příkazu. Ochranná pravidla a
  read-back zůstávají v managed volajících.

## 17.93.0

- Pět rozhodnutí, která už text držela v ruce, počítá jádro: `bcdedit`
  `hypervisorlaunchtype Off`, BCD override časování (`disabledynamictick`,
  `useplatformclock`), stav přechodových rozhraní IPv6 z `netsh`, label
  architektury CPU z názvu procesoru a identifikátory souborů na Googlu, které
  stránku nabízejí. Řetězec se nepřepisuje přes proces ani přes FFI dvakrát –
  volající mu už dál jen položí otázku.
- Otázka je konstanta, proto pravidlo přestěhovalo k čtenáři, který text
  vyrobil, místo vzorce kompilovaného na místě volání. Nativní odpověď může
  buď říct totéž co `Regex`, nebo se odmlčet; třetí možnost je vyloučená.
- Parita měřená, ne odhadovaná: 948 597 srovnání obou algoritmů v 15
  vyčerpávajících auditech (65 535 jednotek na audit) plus 166 výrobních tvarů,
  0 rozdílů. Audity pokrývají mezeru kolem hodnoty, zakončení řádku, pozici ve
  slově s ignorovaným velikem, pozici číslice, mezeru u přechodového slova a
  třídu znaku identifikátoru.
- Odmlčování má jen čtyři důvody, všechny zdokumentované: osamocený `CR`,
  U+0085, U+2028 a U+2029 (kotvy `^`/`$` jsme neměřili), jednotka, jejíž horní
  a dolní model se rozcházejí (`İ`, `ı`, `ſ`, kelvinské `K`, surrogáty), číslice
  mimo ASCII (`²`, `½`, arabské, dévanágarí a dalších ~725 jednotek) a
  vnořená NUL. Čeština v `netsh` výstupu (`Zakázáno`, `Vypnuto`) odmlčení
  nepotřebuje – jednotkový fold ji pokryje, ověřeno auditem.
- ABI `0x000D3600`, crate `13.13.0`. Read-back `bcdedit /deletevalue` a
  ochranná pravidla zůstávají čitelná v managed volajícím.

## 17.92.0

- Čtyři rozhodnutí, která už text držela v ruce, počítá jádro: popisek AC
  hodnoty power plánu (`FormatValue`, 78 volání na snapshot), popisek politiky
  přerušení, skupina zařízení pro seznam interruptů a rozklad fixní tabulky,
  kterou tiskne `winget upgrade`. Managed čtení zůstává jako fallback, ne jako
  druhý zdroj pravdy.
- Tabulka `winget` nemá oddělovače – sloupce jsou offsety slov hlavičky, takže
  kodér počítá indexy po UTF-16 jednotkách, tedy přesně po těch, podle kterých
  krájí managed řetězec. Sada bílých znaků je změřená z runtime (25 jednotek;
  U+200B v ní není, U+0085 a U+00A0 ano) a horní mapa nechává jednostupňovou,
  protože .NET folduje po jednotkách – surrogátová polovina si hodnotu ponechá
  a vícesignálová expanze (`ß`, ligatury) needle vytvořit nemůže.
- Fail-closed: neznámý identifikátor hodnoty, text s vnořenou NUL a text s
  nezakrouženým surrogátem verdikt nedostanou a rozhoduje dál managed kód.
  Důvod je v ABI – kernel čte NUL-terminated text, takže by vnořená NUL zkrátila
  vstup, ne jen výsledek, a ztráta páru surrogátů by zapsala jiný znak.
- Chybějící class i description se čtou jako prázdný text, přesně jako je četl
  managed `device.Class ?? string.Empty`; horní mez 4 095 resp. 65 535 jednotek
  je pojistka skenu, ne datový limit. Prázdná odpověď skupiny je verdikt
  „zařízení není v seznamu“, nikoli „nevím“.
- Parita měřena `devtools/probe-label-and-table-codecs-native.ps1` nad
  produkčním katalogem identifikátorů vytaženým ze zdroje: 714 kombinací
  id × hodnota (555 odpovězeno v jádře, všech 159 bez verdiktu leží mimo
  produkční katalog), 14 politik, 29 dvojic class/name (28 v jádře, jediné
  odmítnutí je vnořená NUL), 35 textů tabulky (32 v jádře, 3 odmítnutí jsou
  dva nezakroužené surrogáty a jedna NUL) – 0 rozdílů, 322 řádků porovnáno
  po pěti buňkách.
- Není to tvrzení o zrychlení. Popisky a třídění běží při čtení plánu a
  inventuře zařízení, tabulka jednou za dvouminutový scan; FFI režie je proti
  registry a procesové práci ve stejné cestě zanedbatelná. Přínosem je
  pokrytí Rustu.
- Crate `13.12.0`, ABI `spanky_native_version() = 0x000D3500` se čtyřmi
  bránami (`PowerLabelAbi`, `InterruptPolicyLabelAbi`, `InterruptDeviceGroupAbi`,
  `WingetUpgradeTableAbi`); bez nich zůstává řízené volání, žádné ochranné
  pravidlo se do jádra nepřesunulo.

## 17.91.0

- Skupina řádku se teď počítá tam, kde už text řádku leží. Kategorie ovladačů
  se odvozovala z `class + " " + name` v další managed passi nad řádky, které
  jádro právě sestavilo; nově jede s řádkem jako jedenácté pole a
  `DriverInventoryService` pravidlo neopakuje.
- Stejný osud potkal i skupinu balíčku Debloateru, která se počítala z názvu
  balíčku. Parametr `publisher` se v pravidle nikdy nečetl, proto zmizel.
- Fold je jednosignální horní mapa, tedy totéž, s čím pracoval
  ordinal-ignore-case. Znaky, jejichž horní mapa je vícesignálová (`ß`,
  ligatury), se nerozšiřují, aby needle nikdy nevznikl pouze expanzí.
- Parita měřena na skutečných datech: 202 řádků inventury ovladačů, 0
  rozdílů (2 z nich měly prázdný název, takže pravidlo běželo nad id;
  137 řádků s non-ASCII diakritikou); 179 názvů balíčku (172 reálných +
  7 hraničních), 0 rozdílů a jeden prázdný název bez verdiktu, kde managed
  pravidlo odpoví stejně.
- Není to tvrzení o zrychlení. Úspora na řádku ovladače je ~0,40 µs foldu,
  tedy ~80 µs na celou inventuru, a pass nad 179 názvy balíčku vyšel
  0,48 ms nativně proti 0,59 ms managed – oboje pod rozlišovací schopností.
  Přínosem je pokrytí Rustu, ne výkon.
- Crate 13.11.0, ABI `0x000D3400` se dvěma bránami: `DriverCategoryAbi`
  (skupina je součást řádku, bez ní inventura nevznikne) a
  `InstalledAppGroupAbi` (bez verdiktu zůstává managed pravidlo, nejde o
  ochranné rozhodnutí – štítek `System` drží ochranná pravidla, proto se
  v jádru nikdy neptá na ně).

## 17.90.0

- Detailní inventura Debloateru se počítala ve druhé kopii téže aplikace. Akce
  `apps` není v `PrivilegedActions`, takže se nežádá o elevaci a dětský proces
  dědí token rodiče – proces navíc nepřidal žádné právo, jen čas.
- Měřeno ve výrobních logech týž pas dvakrát: `Installed-app worker inventory
  logos=True` 599 ms oproti `Installed-app local inventory logos=True` 225 ms,
  podruhé 507 ms oproti 162 ms. Samotné spuštění procesu a IPC bylo 345–374 ms,
  tedy 62 % pasu.
- Nenucený detailní požadavek teď jde cestou, kterou výroba už používala pro
  vynucené obnovení: čerstvý souhrn balíčků spojí s trvalou mapou ikon. Když
  mapa nepokryje každý balíček (nově nainstalovaný), fallback udělá týž
  detailní sken v tomto procesu; `GetViaWorkerAsync` je pryč.
- Očekávaný výsledek: 599 → 62 ms při pokryté mapě (9,7×), 599 → 225 ms při
  fallbacku (2,7×). Sken je týž kód jako ten, co dosud běžel v child procese,
  týž token, týž generační stráž cache; `--debloat-cache-smoke` v bráně
  kontroluje, že identity cache a počet řádků zůstávají.
- Procesový worker zůstává tam, kde proces něco nese: privileged mutace
  (zabití při timeoutu, izolace pádu) a streamované akce.

## 17.89.0

- Debloater odpovídal na otázku „je ten jeden balíček ještě registrovaný“ tak,
  že vyjmenoval všechny balíčky všech uživatelů – dvakrát za odebrání
  (ověření cíle na privilegovaném prahu a read-back). `FindPackage(fullName)`
  resp. `FindPackageForUser(sid, fullName)` kladou tutéž otázku přímo a vrací
  týž verdikt.
- Parita `devtools/probe-package-lookup-parity.ps1`: 398 identit, 0 rozdílů,
  0 chyb. Obsahují 124 strojových registrací, 113 registrací aktuálního
  uživatele, všech 207 klíčů AppModel Repository – tedy i 94, jejichž balíček
  už registrovaný není, což je přesně stav po odebrání – 80 verzově pozměněných
  jmen, která nikdy neexistovala, a 100 jmen v jiných písmenech, protože UI
  identitu jen přepíše.
- Měřeno ve stejném běhu: strojový výčet 45,9 ms proti 0,30 ms na cílený dotaz
  (154×), výčet aktuálního uživatele 6,6 ms proti 0,33 ms (20×).
- Registrové klíče registraci nahradit nemohou: 19 registrovaných resource
  balíčků klíč nemá a 94 klíčů přežívá bez registrace, z toho 18 ani neexistuje
  na disku. Read-back proto zůstává na deployment API – to se s výčtem shoduje
  bez výjimky, kdežto klíč by lhal oběma směry.
- Detekce DWORD tweaků četla týž klíč dvakrát, jeden dotaz na data a druhý na
  typ. Typ přitom nese návratová hodnota: `RegistryValueKind.DWord` je jediný
  typ, který se vrací jako `int`. `TweakEngine.DetectRegistryHive`, davková i
  řízená větev `TweakFactory.Dword` a read-back `DwordEnabled` dotazují jednou.
- Měřeno `devtools/probe-tweak-detect-native.ps1` na 168 řádcích výrobní
  tabulky: verdikty 0 rozdílů (105 aktivních, 13 ne, 43 bez hodnoty, 7
  nedostupných klíčů), 1,75 ms → 1,40 ms = 1,25×. Nativní čtení jedné hodnoty
  proti tomu 3,12 ms = 0,56× – otevírá každou cestu od kořene, kdežto řízená
  cesta drží rodiče, proto zůstává řízená čtoucí cesta managed.

## 17.88.0

- `powercfg /aliases` bylo poslední primární čtení přes dětský proces na
  cestě nativních power zápisů: mapa aliasů rozhoduje, zda čtení i zápis AC
  hodnoty vůbec může odpovědět `PowerReadACValueIndex` /
  `PowerWriteACValueIndex`, a bez ní se každé nasazení plánu vracelo ke
  `powercfg`. Nový export `spanky_get_power_alias_rows_utf8` odpoví týž
  seznam bez procesu.
- Symboly aliasů se nevyskytují v registru – klíče pod
  `Control\Power\PowerSettings` jsou GUID a nesou jen lokalizované
  `FriendlyName`. Tabulka tedy patří do nástroje, takže port je přenos dat,
  ne reimplementace systémové služby; 33 párů `SYMBOL` → GUID drží
  `native/Spanky.NativeCore/src/power_alias.rs` a rows vrací ve tvaru, na
  který je řídicí vrstva zvyklá.
- Export je read-only, proto má sizing mód jako ostatní enumerace: `NULL`
  buffer nebo `capacity == 0` řekne požadovanou velikost (1 621 B) a kapacita
  těsně pod ni vrací `-1621`, takže volající sáhne po větším bufferu místo
  aby přijal useknutou tabulku. C# výčet parsuje přísně – řádek bez dvou buněk,
  prázdný symbol nebo GUID, který se nerozparsuje, znamená „žádný verdikt“ a
  čtení jde zpět na nástroj, protože částečná mapa by tiše snížila počet
  nativních zápisů.
- Parita měřena `devtools/probe-power-alias-native.ps1`: 33/33 symbolů
  porovnáno dvakrát, jednou case-insensitive tak, jak je resolvuje aplikace,
  podruhé byte po byteu – **0 rozdílů, 0 rozdílů jen ve velikosti písmen**,
  žádné `MISSING` ani `EXTRA`. Cesta token → GUID, kterou aplikace volá pro
  15 jmen (včetně `SCHEME_CURRENT` a cizího řetězce, jež zůstávají
  nevyřešené na obou cestách), 15/15 shodných. Brána kapacity `-1621` přesně.
- Časování: průměr z 5 pouhých `powercfg /aliases` 58,8 ms proti 200 čtením
  tabulky, tedy 7,58 µs na volání – **7 757×** a o jeden proces méně při
  každém nasazení plánu.
- Crate `13.10.0`, ABI `spanky_native_version() = 0x000D3300`, brána
  `PowerAliasAbi` na stejné hodnotě. Řízení zůstává na čtyřech hodnotách
  `Never` beze změny a živý plán se neměnil.

## 17.87.0

- Komprese NTFS byla jediná zbylá produkční cesta, která pro procházku stromu
  spouštěla `compact.exe`. Nástroj nad konkrétní složkou není dávkové API:
  `compact /C|/U /S:"root" /I /Q "root\*"` projde položky a na každou pošle
  jeden `FSCTL_SET_COMPRESSION`. Nový export `spanky_set_ntfs_compression`
  dělá týž průchod bez dětského procesu a bez cizí procházky.
- Průchod vrací řádek šesti počitadel `entries / applied / already / skipped /
  failed / lastError`. `-1` = žádný verdikt (odmítnutý nebo neprohlédnutelný
  kořen, kořen který je sám odkaz, zrušený průchod, nedokončená procházka,
  moc malý buffer) a C# si pak ponechá nástroj. `failed` napodobuje `/I`:
  položku, které se nedotkne, počítá a neukončuje průchod.
- Export záměrně nemá sizing mód, na rozdíl od enumerací: dotaz, který nemůže
  dostat odpověď, nesmí provést mutaci, o které pak neřekne nic. Sizing mód se
  při měření ukázal jako reálnou chybu (práce se udělala dvakrát a druhý řádek
  lhal `applied=0`), proto je pevná kapacita řádku ověřena před prvním openem.
- Dvě další změřené odhalení při paritě: `FSCTL_GET_COMPRESSION` je
  `0x0009C03C` (hodnota `639044` vrátila chybu 5), a `compact` se uzlu spojení
  ani nedotkne a nevstoupí do něj – původní nativní verze ho zkomprimovala.
  Nativní cesta odkazy vynechává se stejnou semantikou a počítá je v `skipped`.
- Parita měřena dvojčecími stromy po 421 položkách (stejný základ před startem,
  1 uzel spojení, 1 jeho cíl mimo dosah procházky, ReadOnly, skryté položky,
  zero-byte soubor, Unicode `Činení-čárky.txt`, 400 položek v bulku, dvě polohy
  nad délkovou mezí): 421/421 porovnáno nad stejným zdrojem signálu,
  **0 nevysvětlených rozdílů**; 2 oznámené odchýlené polohy při délce celé cesty
  260 a 269 znaků, kde `compact` sám přestane a nativní průchod naproti tomu
  pokračuje, protože slib „rekurzivně“ v dialogu platí. Uzel spojení zůstal 0/0,
  jeho cíl 2/2, atributy u ReadOnly 2081/2081.
- Zrušení: `-1` a 21 navštívených položek se 0 změněnými stavy; C# hodí
  stornování před cestou nástroje, aby nástroj nedokončil práci, kterou uživatel
  právě zastavil. Odmítnuté kořeny (prázdný, relativní, s hvězdičkou,
  neexistující, uzel spojení) vrátí `-1` pokaždé.
- Idempotence: druhý nativní průchod `applied=0 already=420 skipped=1`;
  nad nástrojovým stromem nativní doplní přesně 2 hluboké polohy. Po
  dekompresi je nativní strom celý ve stavu 0, nástrojový ve 2 (stejná mez).
- Čas nad týmiž stromy, dva samostatné průchody sondy: komprimace 192,8 ms
  proti 146,5 ms (1,32×) a 365,1 ms proti 242,4 ms (1,51×), dekomprese 159,8 ms
  proti 135,1 ms (1,18×) a 261,5 ms proti 223,6 ms (1,17×) – a o jeden proces méně.
- Crate 13.9.0, runtime ABI zvýšeno na `0x000D3200` (konstanta
  `NtfsCompressionAbi`), jádro `EDEF32017FEAF9E37991104698B577BFD74311A4504B238D576189CE03C7E685`, 676 352 B.

## 17.86.0

- Výčet kanálů Event Vieweru se stal nativním výčtem v dávce 66, ale mazání
  zůstával jeden `wevtutil.exe cl` na kanál – úklid proto stál stovky procesů.
  Byl to poslední větší spravovaný subprocess-loop v produkční cestě.
- `wevtutil cl <channel>` bez `/bu:` je jediné `EvtClearLog` bez session a bez
  záložního souboru. Nový export `spanky_clear_event_log` volá tutéž API a
  vrací verdikt jako číslo místo exit kódu, který se má parsovat z textu.
- Řídicí pravidlo (fail-closed): `-1` znamená „já neodpovídám“ – prázdné jméno,
  vnořený NUL nebo jméno-delší-než-255-jednotek, což nemůže být kanál, který
  proces kdy dostal. V takovém případě C# wrapper vrací `false` a maintained
  fallback na nástroj zůstává; odmítnutí se nikdy nepočítá jako vymazaný log.
- Měřeno zkompilovanou sondou nad 317 kanály s `RecordCount = 0` (žádná událost
  se tím nemohla ztratit), obě implementace nad týmž seznamem: 0 rozdílů ve
  verdiktu, 315/315 odmítnutí se **stejným Win32 kódem 5** (sonda běží bez
  elevace), 2 úspěchy shodně. Po sweepu zůstalo všech 317 prázdných.
  Chybová cesta: neexistující kanál dal 15007 na obou stranách.
- Čas sweepu: nativně 150 ms (p50 0,44 ms) proti 4 181 ms (p50 12,89 ms) –
  27,94× a o 317 spuštění procesu méně.
- Crate 13.9.0, runtime ABI zvýšeno na `0x000D3100` (konstanta
  `EventLogClearAbi`), jádro `46305DB3970DC964ABB501E5EEB9AB268182096D4501E8E4649A98392B2AB6BD`, 669 696 B.

## 17.85.0

- Zobrazené názvy balíčku zůstaly po dávce 81 na projekci: `Package.DisplayName`
  se maršaluje znovu pro každý nový objekt a stál 36-40 ms teplý a 111-131 ms
  studený průchod nad 81 pending balíčky.
- AppModel Repository u klíče `PackageFullName` ukládá i hodnotu `DisplayName`:
  obchody tam mají hotový text, systémové balíčky shell indirektní podobu
  (`@{…?ms-resource://…}`), kterou umí rozbalit jen shell. Nový export
  `spanky_resolve_indirect_string_utf8` váže `shlwapi!SHLoadIndirectString`
  z `System32` a odpovídá tím jedním voláním místo objektu balíčku.
- Řídicí pravidlo (fail-closed): cached odpověď se přijme jen neprázdná a bez
  `ms-resource:` prefixu. Co shell nerozbalí nebo co je jen identifikátor
  zdroje, zůstává na projekci – aplikaci nikdy neukážeme s hrubým ID.
- Měřeno zkompilovanou sondou na výrobním tvaru (81 pending, šestim čtenářů,
  vlastnost se maršaluje zvlášť pro každý pas): 59/81 přijato, 0 přijatých
  rozdílů, 21 fallback kvůli identifikátoru zdroje, 1 bez cached hodnoty.
  Studený proces 131 → 45 ms, teplý 36-40 → 23-24 ms.
- `PublisherDisplayName` reposář neobsahuje (81/81 jen z projekce, 3 ms),
  zůstává managed.
- Crate 13.9.0, runtime ABI zvýšeno na `0x000D3000`
  (konstanta `ShellIndirectStringAbi`), jádro po `-StrictHash` rebuildu
  `ECC42C82EB9184FFEFDC862CCC1306AC4F2B72FFDD4A8E7D876801324F965BBB`, 669 184 B.

## 17.84.0

- I po jednom readu zbývalo u každého balíčku bez cache maršalování
  `Package.InstalledLocation`, tedy `StorageFolder` ~0,85 ms na balíček; nad
  81 pending balíčky to bylo 68-85 ms teplý a 114-138 ms studený průchod.
- Deployment service si kořen každého balíčku pamatuje v uživatelském
  AppModel Repository (`…\AppModel\Repository\Packages\<PackageFullName>`,
  hodnota `PackageRootFolder`). Klíč sedí přesně na `FullName` – pro všech 113
  balíčků tohoto počítače existoval. Čte se už vydaným bodovým exportem
  `spanky_read_registry_value_utf8`, žádné nové ABI.
- Řídicí pravidlo: cached kořen se přijme jen když v něm opravdu leží
  `AppxManifest.xml`. Dva z 81 balíčků (`Microsoft.MicrosoftEdge.Stable`,
  `NotepadPlusPlus`) mají v reposáři adresář mimo `WindowsApps` – guard je
  odmítne a pro ně zůstává autoritou projekce.
- Měřeno zkompilovanou sondou na výrobním tvaru (81 pending, šestim paralelních
  čtenářů, tentýž guard): teplý průchod 68-85 ms → 1 ms, studený proces
  114-138 ms → 10-24 ms. Verdikty: 79/81 kořenů shodných, 0 přijatých
  rozdílů; výsledné cesty k ikoně 81/81 shodných (2 přes fallback). Alokace
  jsou srovnatelné (16-21 kB proti 17-19 kB), k nim se žádné tvrzení nedělá.
- Přenos jmen se záměrně nedělá: AppModel Repository sice u všech 207 klíčů
  drží i `DisplayName`, ale proti WinRT projekci neshodno ani jednou ze 113
  (81 prázdných hodnot, 32 ve formě `@{…?ms-resource://…}`). Zobrazená jména
  tedy zůstávají na resource mapě balíčku, kde se počítají.
- Změna je jen ve čtecí cestě Debloateru a v jednonákladní cestě `GetLogoPathAsync`:
  žádné nové UI, ochranné brány ponechány, žádný zásah do systému, čtyři
  hodnoty Never beze změny.

## 17.83.0

- Inventura Debloateru četla `Package.InstalledLocation` u každého balíčku,
  který není v cache, dvakrát za sebou: jednou pro rebasing uložené cesty a
  podruhé v náhledu z manifestu, ačkoli obě větve potřebují týž kořen.
  WinRT projekce nemá vlastnost cacheovanou – každý přístup znovu marshalluje
  `StorageFolder`.
- Změřeno samostatnou sondou nad 113 skutečnými balíčky tohoto počítače, tvary
  vstupů z produkčního stavu (všechny klíče trvalé mapy minuly, tedy 113
  pending): dvě čtení 275 ms oproti jednomu 191 ms při studeném startu procesu
  (1,44x), teplý stabilizovaný průběh 165 ms proti 97 ms (1,70x) a 495 096 B
  proti 338 128 B alokací. Samotný duplicitní read stojí 96 ms na 113 balíčků,
  tedy ~0,85 ms na balíček.
- Verdikty obou větví jsou identické: 0 rozdílů ze 113 cest ve všech
  opakováních, 105 nalezených log. Jméno a `FullName` se už podruhé nečtou z
  `Package.Id`, přebírají se z metadata průchodu – tím zmizí i cesta, kdy
  výjimka mimo `try` na `package.Id.FullName` mohla uniknout z `Parallel.For`.
- Přenos do Rustu se u logo inventury nedělá: přenositelná část je psaní na
  disk, což je změřeno na 1 ms teplý / 5 ms studený průchod všech 113 cest
  (`File.Exists`, wildcard a hodnocení variant) a 0–2 ms sken trvalé mapy,
  kdežto zbytek jsou WinRT čtení. Existující export `spanky_get_file_metadata`
  nad týmiž 113 cestami dal 1 ms teplý a 12 ms studený proti managed
  `File.Exists` 1 ms – žádná úspora, žádné nové ABI.
- Změna je jen ve čtecí cestě Debloateru: žádné nové UI, ochranné brány
  ponechány, žádný zásah do systému, čtyři hodnoty Never beze změny.

## 17.82.0

- Rychlá cesta publikování RuntimeHostu v bráně dosud vždy selhala na
  `MSB3030` a brána musela znovu sestavit celý Core. Příčina: i s
  `-p:BuildProjectReferences=false` MSBuild vyhodnotí odkaz na projekt Core na
  cestu `BaseOutputPath\Release\<tfm>\SpankyhoOptimizer.Core.dll`, kterou
  izolované publikování nikdy nevytvořilo.
- Brána nyní do této přesné cesty nakopíruje Core, které právě vydala, a proto
  rychlá cesta proběhne napoprvé; `RELEASE_HOST_SAFE_RETRY` zůstává jen
  pojistkou. Změněna je pouze sestavovací cesta, ne chování aplikace.
- Změřeno odděleně mimo bránu (stejné argumenty, stejný přesměrovaný obj):
  bez seedu `exit=1`, 2 051 ms; se seedem `exit=0`, 666 ms, Core ve výstupu
  4 839 936 B. V bráně to dřív znamenalo jeden zbytečný pokus a navíc celé
  překompilování Core.
- Nová značka `RELEASE_HOST_CORE_SEEDED bytes=…` v logu brány.

## 17.81.0

- Nativní export `spanky_try_set_interface_mtu` dosud pro IPv4 selhal pokaždé:
  `GetIpInterfaceEntry` vrací mrtvé legacy pole `SitePrefixLength` jako 64 a
  `SetIpInterfaceEntry` hodnotu nad 32 odmítá chybou 87, takže se řádek nikdy
  nedal zapsat zpět. Zápis MTU na IPv4 větvi proto padal.
- Oprava: při zápisu pro rodinu AF_INET se `SitePrefixLength` posílá nulový,
  což je dokumentovaná hodnota pro nastavení tohoto nepodporovaného pole.
  Změna je uvnitř existujícího exportu – podpis ani ABI (`0x000D2F00`) se
  nemění.
- Důkaz zvýšenou sondou `devtools/probe-mtu-set-native-fix.ps1`, která píše
  tutou hodnotu MTU, jakou rozhraní už má: Ethernet index 9, IPv4 `set_rc=1`,
  před i po zápisu 1492, read-back týmž API sedí; IPv6 `set_rc=1`, 1488.
  Před opravou byl výsledek `set_rc=0` s chybou 87.
- Jediný trvalý vedlejší efekt na živém rozhraní je legacy `SitePrefixLength`
  64 -> 0, které Windows při IPv4 zápisu vyžadují nulové; aktivní MTU se
  nezměnilo.
- Přeložené jádro `Spanky.NativeCore.dll`, 667 648 B, SHA256
  `12841E90554DF3CA48F7591D7AC8FF12B1D9066DC61AC06CC2EFCFFECDB9CD5E` (dříve
  `7473440E…21C5`). `cargo fast-check` i `cargo clippy --all-targets` čisté.
- Ověřeno stávajícími testy: CoreTests 116/116, QualityTests 43/43, bez
  nových testovacích souborů.

## 17.80.0

- Filtr v seznamu Debloateru i v dialogu výběru překládal každý řádek bez
  diakritiky znovu: při každém klávesi se složila tři pole všech stovek řádků.
  `DebloatSearch.Normalize` nově drží složené texty v memozi, protože složení
  je čistá funkce textu – žádná invalidace není potřeba a položka platí, dokud
  platí její text.
- Změřeno zkompilovanou sondou na výrobním tvaru (300 řádků × 3 pole ×
  7 dotazů): verdikty 2 100/2 100 bez jediného rozdílu. Původní cesta
  3,44 ms a 1 648 800 B na sedm kláves, tedy 0,49 ms a 235 543 B na jeden;
  s memozí 0,52-0,66 ms a 40 B celkem, tedy 0,07-0,09 ms a ~6 B na kláves.
  To je 5,2-6,7× rychleji a 41 220× méně alokací.
- Není to přenos do Rustu: práce je skládání řetězců na managed heapu a přes FFI
  by se jen přidalo kopírování textů. Chování filtru ani veřejné API
  (`Normalize`, `Contains`) se nezměnily.
- Cílené ověření: CoreTests 116/116, QualityTests 43/43, bez nových testovacích
  souborů.

## 17.79.0

- Síťová část Modernizátoru (`OptimizeNetworkAsync`) už nespouští `ping.exe`.
  DF zjištění používá již vydaný nativní export `spanky_try_ipv4_df_echo`
  (`IcmpSendEcho` s `IP_FLAG_DF`); nástroj zůstává jako fallback, když jádro
  nedá verdikt. Rozhodování dosud záviselo na textu výstupu
  (`Output.Contains("TTL=")`), což je citlivé na jazyk systému – to teď mizí.
- Změřeno idempotentním během, bez jakékoli změny MTU (žádná vyšší hodnota
  se nezapisovala): shoda verdiktů 8/8 (1.1.1.1 s payloady 1 444, 1 460, 1 464,
  1 472 a TEST-NET cíl bez odpovědi), nástroj 1 026 ms na jedno zjištění,
  jádro 4 ms při úspěchu a 1 ms při DF zamítnutí; při absenci odpovědi
  2 000 ms proti 2 900 ms. Cyklus tak místo šesti spouštění procesu
  (celkem 6,2 s) nepoužije žádné.
- Zápis aktivního MTU zůstává na `netsh … store=active`, ale přestal být
  nedočtený: po zápisu musí cílovou hodnotu potvrdit read-back
  `spanky_try_get_interface_mtus` (s prodlevami 80, 180 a 350 ms). Dosud se
  výsledek zápisu ignoroval – pokud netsh selhal, smyčka stejně zkoušela MTU,
  které nikdy nenastaveno bylo, a mohla ho zapsat jako persistentní. Pokud
  read-back nesedí, kandidát se přeskočí a nic se nepotvrdí; to je stejný
  verdikt jako DF zjištění, protože obojí omezuje tentýž efektivní MTU
  rozhraní.
- Zjištění, které brání dalšímu portu zápisu: `spanky_try_set_interface_mtu`
  pro AF_INET selže i zvýšeně a se všemi třemi způsoby identifikace
  (řádek po Get, jen Index, jen Luid) s návratovým kódem 87 =
  ERROR_INVALID_PARAMETER; pro AF_INET6 týž export projde. Příčina změřena:
  `GetIpInterfaceEntry` vyplní u IPv4 `SitePrefixLength=64` a
  `SetIpInterfaceEntry` u IPv4 hodnoty nad 32 odmítá, takže round-trip celého
  řádku vždy padne. Důsledek: `MtuOptimizerService.ApplyAsync` teď končí
  na IPv4 větvi hláškou „NativeCore MTU update failed“. Oprava by zapsala
  `SitePrefixLength=0`, což už není idempotentní zápis (legacy pole,
  RFC 3519 je mrtvý), proto ji bez pokynu nedělám a Modernizátor zůstává
  u netsh.
- Cílené ověření: CoreTests 116/116, QualityTests 43/43, appka i Core bez chyb.

## 17.78.0

- Zpřesnění opravy bliknutí z 17.77.0: ochranné porovnání drželo jen naposledy
  použitý handle, takže každé přepnutí motivu vytvořilo nový štětec a vrácení
  na předchozí motiv další. `ApplyClassBackground` má nyní jeden štětec pro
  tmavý a jeden pro světlý motiv a jako test idempotence slouží hodnota třídy –
  ta je sdílená pro všechna okna téže třídy, takže opakované volání nic
  nevytvoří. Při zamítnutí nastavení se štětec uvolní, při úspěchu zůstává
  referencován třídou na celý proces.
- Upřesnění důkazu: dvacet položek `CLASS_BACKGROUND` v logu nainstalované
  aplikace není důsledek přepínání motivů – smoke běhy brány používaly vždy
  tmavý motiv a každá byla vlastní proces. Přínos změny platí pro střídání
  motivů: to už štětec nealokuje znovu.
- Cílené ověření: CoreTests 116/116, QualityTests 43/43, appka i Core bez chyb.

## 17.77.0

- Bliknutí bílé plochy při otevírání i zavírání má dvě příčiny a obě vznikly u nás.
- Dva dozvuky z úklidu diagnostiky v 17.76.0: logovací volání, které bylo jediným
  tělem `if` bez složených závorek, zmizelo a hlavička zůstala – tím spolkla
  příkaz za sebou. Ve `MainWindow.SectionCore.cs` byl `return` za postavou přehledu
  podmíněný `LogService.PerformanceDiagnosticsEnabled`, který je v produkci `false`
  → přehled propadl do obecného sestavení sekce a strana se postavila dvakrát.
  V `PersistentHardwareCacheService.TryReadMachineStable` platila totéž jen pro klíč
  `overview-hardware-identity-v1`; ostatní klíče spadly do větve pro `string`,
  `GetString()` na objektovém payloadu hodila výjimku a `catch { return false; }`
  ji skryl → cache identity hardware nikdy netrefila a profil se znovu zjišťoval.
  Obě cesty jsme vrátili a sken 35 souborů úklidu nyní hlásí `dangling=0`.
- Druhá příčina je v samotném WinUI: třída okna `Microsoft.UI.Window.Win32Window`
  má nenulový `hbrBackground`, a GDI proto vymaže klientskou plochu *systémovým*
  `COLOR_WINDOW` – na tomto stroji změřeno `0xFFFFFF` – v každém snímku, ve kterém
  ještě (už) není kompozitní XAML. Přesně to nastává bezprostředně po `Activate`
  a během animačního zavírání po odpojení ostrůvku. Místo nového UI jsme třídě
  nastavili vlastní štětec `ApplyClassBackground` (`SetClassLongPtrW`, `GCLP_HBRBACKGROUND = -10`)
  s barvou chromu, kterou aplikace už používá (`0x35100C` tmavá / `0xF7F8FC` světlá).
  Ověřeno read-back: hodnota třídy přešla ze `4` na `0x10412` a log potvrdil
  `CLASS_BACKGROUND color=0x35100C`; nastavení se opakuje jen při změně motivu.
- Cílené ověření: CoreTests 116/116, QualityTests 43/43, build appky i Core bez chyb.

## 17.76.0

- Diagnostiku, kterou nikdo nečte, jsme odstranili ze čtyř míst najednou.
  Mrtvé self-check kódy: `CursorDiagnostics` (rekord s 41 API členy),
  `CursorThemeService.GetDiagnostics`, `HotspotValid`, `ShowSelfDiagnosticsAsync`
  a `ExportManualCrashReportAsync` (obojí zavřené vyskakovací „Kontrola
  aplikace“), `SelfDiagnosticsService.RunAsync` + `LastReport` a celý
  `CrashReportService` (80 řádků, na ZIP export z nabídky nástrojů nikdo
  nevolal). Zůstává `SelfDiagnosticsService.RunLocalAsync`, které volá
  worker host (`"selfdiag"`), takže skutečná kontrola neboursaného běhu přetrvává.
- `_PHASE` / `_STAGE` / `_BATCH` časování ze logu: změřeno na živém session
  logu, 45 markerů se v `src/` už nevyskytuje vůbec. `LogService.BeginScope`
  už netiskne `START` a `END` píše jen nad 200 ms – z 424 dopadajících
  `SCOPE END` řádků jich 64 skončilo nad touto mezí, zbylých 403 řádků
  nevypovědělo nic. Na kompletním session logu před změnou (4 216 řádků /
  459 566 B) odstraněné výroby tvořily **1 124 řádků (26,7 %)** a
  **130 889 B (28,5 %)**. Po instalaci sudahová relace neobsahuje ani jeden
  ze 45 markerů a žádné `SCOPE START`.
- Vedlejší efekt: 46 veřejných API signatur, které tím zmizely z
  `SpankyhoOptimizer.Core`, je nutné evidovat jako přezkoumané stažení v
  `quality-reviewed-api-retirements.txt`; bez nich `api-compat-gate.ps1`
  skončí s 42. V manifestu jsou i `CrashReportService` a
  `SelfDiagnosticsService.RunAsync`, takže se nemohou vrátit bez revize.
- Disk: smazáno 147,4 MB, u kterých šlo dokázat, že jsou nečtené nebo
  starší retenčního okna: `etwprof-target` 146,64 MB (356 souborů z
  nedokončeného měření), `ai-action-journal.bin` + `.bin.tmp` (28 431 B –
  jeho název se v `src/` nevyskytuje ani jednou a od smazání se soubor
  neobnovil) a 51 výpisů pádů starších 30 dní
  (735,3 KB). V adresáři zbývá 76 výpisů / 0,86 MB.
- Záměrně jsme nesáhli na to, co diagnostika jen předstírá: `LiveMetrics`
  dashboard je produktová obrazovka, `VerifyPopupCzechLabelsAsync` je
  volaný `RunGlassContinuationChecksAsync`, `.lock` / `.lease` /
  `DriverCache\*.partial` jsou pracovní soubory a `updates\` má vlastní
  retention 14 dní / 2 nejnovější instalátory.
- Zjištění pro příště: 65 `Missing --worker-out` selhání spuštění vygeneruje
  výpis pádu a `Environment.Exit(70)`; žádný aktuální zdroj ani skript
  holé `--worker` nespouští. `CrashDumpService` retenční okno nemá.
- Záchranu před vydáním přinesl `--full-smoke`: tři odmazané výroby logu
  byly jediným těvem `if` bez složených závorek, takže hlavička `if`
  spolkla následující příkaz a změnila sémantiku. `navigationCts.CancelAfter`
  se volal jen při pomalé navigaci, `QueueReferenceOverviewCardBatch` jen po
  uplynutí 8 ms a navazující davka postranní lišty byla podmíněná
  rozpočtovým překročením – proto `overview: layout se ani po čekání
  nenačetl`. Odstranili jsme i ty tři hlavičky a mechanický sken celého
  commitu už žádný takový vzor nenachází.
- Nedělali jsme žádné změny ABI ani nativního jádra; `Spanky.NativeCore.dll`
  zůstává byte-identická.

## 17.75.0

- Náprava dávky 70: davkový snapshot jmen procesů se do `StopProcessesAsync`
  nevrací – změna je kompletně vrácená z produkční cesty ven. Původní měření
  **14,90 ms → 6,92 ms (2,15×)** bylo pořízené se čtyřmi jmény, ale žádná z
  deseti definic `BackgroundActivity` nemá víc než dvě jména. Se dvěma reálně
  běžícími jmény (9 kol, zahřátá velikostní hinta, minimum) stojí dvojí
  managed lookup **5,43 / 5,42 / 5,85 ms** a nativní snapshot
  **6,76 / 6,69 / 6,81 ms**, tedy **0,80–0,86×** – snapshot je pomalejší.
  Zrychluje až při čtyřech jménech (**1,76×**, `12,36 → 7,02 ms`) nebo když
  jedno jméno odpovídá desítkám procesů (`svchost` + `explorer`, 83 PIDů:
  **1,04×**). Úspora allokací (**16 272 B → 856 B**) ztrátu času nenahradí.
- Druhá ztráta byla skrytá v samotném ABI: když žádný z požadovaných procesů
  neběží, snapshot vrátí jediný byte `\n` a velikostní dotaz na něj vrací
  **-1**, což je zároveň sentinel „žádný verdikt“. Wrapper pak spadne na
  managed cestu, takže u neběžící apky by akce zaplatila snapshot i následný
  průchod tabulkou.
- Návrat je obsahový, ne částečný: `StopProcessesAsync` má původní managed
  tvar a spolu s ním zmizely i helpery `StopOneProcess` a
  `StopOneProcessById`, které dávka 70 zavedla (včetně krytí `ArgumentException`
  pro PID zmizený mezi snapshotem a `GetProcessById`). Nativní export
  `spanky_get_named_process_ids_utf8` zůstává zapojený jen na místech, kde byl
  změřený a vydaný dříve.

## 17.74.0

- Dávka 70 (zastavení procesů na pozadí nativně): definice
  `BackgroundActivity` s více procesy platily jeden průchod tabulkou procesů
  na každé jméno. `StopProcessesAsync` teď používá jeden davkový snapshot
  `spanky_get_named_process_ids_utf8` — změřeno **14,90 ms / 136 016 B**
  (čtyři managed lookupy) proti **6,92 ms / 27 496 B**, tedy **2,15×** a
  **4,9×** méně allokací, parita PID **98/98 bez rozdílu**. Kill, čekání na
  ukončení i zpracování chyb jsou týž kód sdílený oběma cestami; single-name
  definice zůstávají managed, protože jeden průchod je levnější než snapshot.
- Zavřeno měřením, port by byl ztráta: Rust snapshot procesů (režim 6) stál
  **12,1–17,7 ms** proti managed `Process.GetProcesses()` **3,6–3,9 ms** —
  `FanPlatformHealthService`, `StartupAndSystemServices` a
  `ForegroundProcessProbe` proto zůstávají managed.
- Zavřeno měřením bez nového ABI: rekurzní hledání souborů (`clink*.exe`,
  `setup.exe`) — `Directory.EnumerateFiles(pattern, AllDirectories)`
  **12,9 / 762,6 / 57,1 ms** proti chodu s jedním handle na adresář
  **77,7 / 5 287 / 108,3 ms**, tj. **0,14–0,53×**; prohledávač se do Rustu
  nepřenáší.
- `SteamReadOnlyInventoryService` zůstává managed: agregátový export
  neposkytuje počty vláken a handleů, které snímek vyžaduje.

## 17.73.0

- Dávka 67 (inventura síťových adaptérů nativně):
  `spanky_get_mtu_adapter_snapshot_utf8` je jeden UTF-8 snapshot se 12 sloupci
  (přibyl `IPV4_UNICAST_CSV`) a je zapojený do čtecí cesty
  `DnsProfileService.GetActiveDnsSummary`. Aplikování resolverů a rollback
  zůstávají managed, protože to jsou zápisy.
- Dvě skryté degradace dosavadního exportu opraveny: `GATEWAY` byl vždy prázdný,
  protože volání nepoužilo `GAA_FLAG_INCLUDE_GATEWAYS` – přes nativní cestu pak
  `GetActiveAdapterAsync` nemohl vybrat adaptér podle brány. `DNS_CSV` se
  třídilo a deduplikovalo, takže ztrácelo pořadí, které hlásí `.NET` a které se
  používá ve zobrazení i ve fingerprintu před/po.
- `IPv6` resolver se nerendruje se zónou `%scope`, protože
  `DnsProperties.UnicastAddresses`/`DnsAddresses` v `.NET` `sin6_scope_id`
  ignorují – s příponou se lišily čtyři z šesti adaptérů.
- Traverzování bran končí na prvním použitelném záznamu, proto předčasné
  `break` nesmí být zaměněné s oříznutým výčtem; hlídá to `gateway_found` a
  fail-closed `-1` zůstává vyhrazené pro skutečně zkrácený seznam.
- Agregát procesů: systémový výčet vláken (`TH32CS_SNAPTHREAD`) je zbytečný pro
  konzumenta, který počítadla nechce – režim 3 nahradil režim 6 a obě cesty
  sdílejí `render_process_snapshot(mode)`.
- Měření na Spankyvole: výběr cílového adaptéru 15,24 → 2,675 ms (5,70×),
  cesta summary 15,09 → 2,586 ms (5,84×), alokace 51 016 → 11 296 B. Parita
  `compared=6 dnsSameOrder=6 gwSame=6 fieldCount=12` a
  `targetListIdentical=True`. Agregát: 420 řádků v obou režimech,
  11,0 → 6,6 ms, syrový snapshot 39,2 → 11,4 ms.
- Zamítnuto po měření: counters export pro proces podle jména (0,90×),
  navázání jen indexů procesů (0,44–0,49×), `SteamReadOnlyInventoryService`
  je mrtvý kód bez volajícího.
- ABI `0x000D2F00` (konstanta `AdapterSnapshotGatewaysAbi`), CoreTests
  116/116, QualityTests 43/43, `cargo clippy` bez hlášení.

## 17.72.0

- Dávka 66 (čtení kanálů Event Logu bez procesu): `wevtutil.exe el` byl
  primární zdroj seznamu kanálů v `GTweakMaintenanceService.ClearEventLogsAsync`
  - spawnutý proces, lokálně formátovaný text a jeho parsení. Nový export
  `spanky_get_event_log_channels_utf8` nad `EvtOpenChannelEnum` a
  `EvtNextChannelPath` odpoví UTF-8 snapshotem, jedna cesta na řádek,
  fail-closed `-1` při chybějícím verdiktu. `EvtClose` uzavíra enumerátor vždy,
  smyčka končí na `ERROR_NO_MORE_ITEMS` (259) a na
  `ERROR_INSUFFICIENT_BUFFER`/`ERROR_MORE_DATA` zvětší buffer podle
  `ChannelPathBufferUsed`, který dokument hlásí v karakterech.
- Twinství chybových kódů: binding vrací `Result`, jehož kód je buď syrové
  Win32 číslo, nebo forma `0x8007xxxx`, proto `win32_code` oboje složí na
  jedno číslo před rozhodnutím. Bez toho by konec enumerace vypadal jako
  selhání.
- Tvrdá parita na živém systému: **`PARITY checked=1168 missing=0 extra=0`**
  proti `wevtutil el` se stejnou filtrací (`IsSafeEventChannelName`,
  `Distinct(StringComparer.OrdinalIgnoreCase)`). Časování: jedna davka při
  64 KB hintu **medián 3,80 ms** (min 3,16 / max 5,98) proti **mediánu
  21,82 ms** za spawnutý proces, tedy **5,7×** a bez procesu. Poznámka k
  metodice: první verze sondy dekovala celý buffer včetně ukončovací nuly a
  jevila jeden fantomový kanál navíc; snapshot se má dekódovat jen z
  `written` bajtů, což produkční `TryReadUtf8Snapshot` dělá.
- Hint je 64 KB, ne 32 KB: požadovaná velikost snapshotu je 50 599 B, takže
  při 32 KB by každé studené čtení zaplatilo enumeraci dvakrát (8,8 ms).
- `wevtutil cl "<channel>"` zůstává nástrojový zásah — je to mutace a
  native verdikt o seznamu se nesmí tvářit jako prázdný seznam. Fallback
  `wevtutil el` zůstává pro starší instalované jádro; provider se píše do
  logu jako `EVENT_LOG_CHANNELS provider=…`.
- Odstraněn mrtvý `WindowsActions.GetActivePowerPlanAsync`
  (`powercfg.exe /getactivescheme`) — nula volajících napříč `src/`,
  `tools/` i `native/`, ověřeno těsně před commitem.
- Zamítnuto s měřením: `powercfg /aliases` (55,7 ms) nemá v windows 0.62.2
  žádnou alias API (GUID_ALIAS, `PowerReadAliasAttributes` chybí) a aliasy
  nejsou v registru; `bcdedit /enum {current}` vyžaduje elevaci a paritu
  lokalizovaného textu; `netsh int tcp show global` (55 ms) nemá zdokumentované
  čtecí API; `winget --version` (96 ms) a `whoami /groups` (17,5 ms) slouží
  jen jako smoke.
- Crate 13.8.0, runtime ABI zvýšeno na `0x000D2E00`, `RuntimePolicyAbi`
  zůstává `0x000D1900`; nový import se proti starší knihovně chová jako
  `EntryPointNotFoundException` a vrací null.


## 17.71.0

- Dávka 65 (čistka nativního ABI): `spanky_try_read_process_cpu_time` byl
  jediný export bez volajícího — žádný `[DllImport]` ani
  `NativeLibrary.TryGetExport` v `src/` ani `tools/` a žádný volič uvnitř
  crates. Jeho zapojený dvojčec `spanky_try_read_current_process_cpu_ticks`
  zůstává, stejně `spanky_runtime_host_should_run_in_session`.
- Metoda skenu: sám výčet `[DllImport]` jmen nestačí.
  `spanky_runtime_host_should_run_in_session` se váže dynamicky ve
  `RuntimeHostNativeSessionPolicy.cs:33`, proto se při prvním průchodu jevil
  jako mrtvý. Až sjednocení `DllImport` jmen a řetězců `TryGetExport` nad
  celým `src/` a `tools/` dalo jeden skutečný nález.
- Audity bez nálezu: 42 akcí v `WorkerHostService` odpovídá `HandledActions`
  a žádná mutující akce nechybí v `PrivilegedActions` (`repair-scan` je
  read-only inventura). Vypnutí jádra hlásí pouze 266 trojic
  `DllNotFound`/`EntryPointNotFound`/`BadImageFormat`; jediné holé
  `catch { }` na `RustNativeCore.cs:4850` je ochranná síť pro WMI událost a
  `_available` nesáhne.
- Třída „smazaný fallback“ nemá druhý výskyt: 70 volání házejících nativních
  metod bez lokálního `catch` bylo vystopováno až k vláknu. Navigace sekce má
  vlastní `try/catch` (`MainWindow.Navigation.cs:129`, záchyty 190/195/205),
  vzorkování i adaptivní výkon běží uvnitř agent smyčky
  (`FanProfileService.Core.cs:360`, `AdaptivePowerEppTuner.cs:117`), odložené
  GPU a storage panely mají `catch` pod voláním.
- Beze změny ponecháno: `WindowsModernizerService.Part03.cs:209` staví
  `schtasks /TR` a stejný důvod jako u `PowerPlanGuardService.cs:75` se
  nedá ověřit bez živého zásahu do Task Scheduleru, který je zakázán.
- Nativní knihovna se proto poprvé po několika vydáních změnila:
  `Spanky.NativeCore.dll` má SHA256 `461371CCD93686865EABFCBE6FA2DE14C4FC78817F35025FE5DE8607E55C3CDA`
  a 670 208 B proti dosavadnímu `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126`.
  Číslo ABI se nemění — z rozhraní nic neubělo pro C# stranu, export byl
  nedostupný.

## 17.70.0

- Dávka 64 (worker privilegia): `disconnected-usb-hid-remove` chyběl v
  `WorkerPrivilegePolicy.PrivilegedActions`, ačkoli podle něj
  `WorkerClientService` volí elevated proces. `SetupDiRemoveDevice` bez
  elevace může jen selhat na přístup, proto je akce vedle
  `usb-power-disable` a `intel-bluetooth-device-state`.
- Dávka 64 (fallback evikcí): port `UiPageCacheBudgetPolicy.SelectEvictions`
  volal `RequireRuntimePolicy()`, který při nedostupném jádře hází, a přišel
  o původní managed výběr. Evikce běží přímo v navigaci
  (`MainWindow.Lifecycle.cs:62`, `:221`) bez `try/catch`, takže by pád
  nativního jádra shodil celou aplikaci. Nativní cesta zůstává první, při
  nedostupnosti se vrací obnovený managed výběr.
- Parita evikcí měřena proti vydanému DLL: 40 000 náhodných inventur (až 25
  položek, velikostně odlišná jména, shodná časová razítka, chybějící jméno i
  chybějící cíl) dalo 0 rozdílů. Časování 200 000 volání: 688 ms nativně proti
  179 ms managed, tedy 3,44 proti 0,90 mikrosekundě. Port tento heuristický
  výběr neurychluje; drží se sjednocením, ne výkonem.
- Vydání dosud neuloženého nativního pokrytí AI cest: kandidátní
  akumulator procesů, davkové dotazy, verdikt zpětné vazby a dotaz deníku
  vlastnictví přes `Spanky.NativeCore` (ABI `0x000D2D00`, vyžadováno
  `>= 0x000D1900`).
- Zamítnuto měření bez změny: naivní escapování v `PowerShellRunner.cs:18` a
  `SpicetifyService.cs:508` nemůže nastat, protože cesta musí končit `.ps1` a
  název tématu je jméno adresáře - obojí vylučuje uvozovku i běhu na konci.
  `schtasks /TR` v `PowerPlanGuardService.cs:75` se nedotýká: střeží čtyři
  hodnoty `Never` a jeho chování nelze ověřit bez živého zásahu do
  Task Scheduleru.

## 17.69.0

- Dávka 63 (transport workeru): `WorkerClientService.Escape` unikalo jen
  uvozovky. Parser argumentů Windows slučuje běh zpětných látek těsně před
  uvozovkou, takže JSON payload s hodnotou končící oddělovačem cesty
  (`...\Temp\`) dorazil do workeru zkrácený a jako neplatný JSON. Nové
  quoteování zdvojnásobí každou běhu před uvozovkou i na konci argumentu.
  Ověřeno reálným .NET round-tripem: stará cesta převezme 3 z 8 vzorků,
  nová 8 z 8. Náklad 200 tisíc volání klesl z 23,2 na 21,0 ms, tedy žádné
  prodražení. Transportní smoke (output path, cleanup, stream) a
  CoreTests 116/116 prošly.
- Zamítnuto měřením: rané dispatchnutí `--worker` v `Program.Main` před
  `Application.Start`. Worker trval 464 ms proti 481 ms (minimum ze 5 běhu
  týhože buildu), protože obsluha končí před vytvořením okna v obou cestách.
  Samotné `Main` se dosáhne za 64 ms.
- Zamítnuto měřením: `Process.GetProcesses()` nahradit hotovým native
  snapshotem. Řídicí smyčka launcheru stojí 7,0 ms a dvě `GetProcessesByName`
  9,1 ms proti 5,4 ms nativního snapshotu, což je pod prahem pro jedno
  kliknutí; nastavení `PriorityClass` navíc potřebuje objekt `Process`, ne
  textovou inventuru.
- Zamítnuto bez implementace: `fsutil behavior query`, `netsh int tcp show
  global` a `pnputil /restart-device` v čistých souborech. `fsutil` vrací
  efektivní stav kernelu místo registrové hodnoty, `GetTcpGlobalParameters`
  pokrývá jen část výpisu a restart zařízení nelze ověřit bez živého zásahu.

## 17.68.0

- Dávka 62 (uživatelská cache): `UserScopedCacheService` skládal cestu ke
  každému klíči od nuly. `Path.GetInvalidFileNameChars()` vrací pokaždé nové
  pole, 42 volání `Replace` proběhla i pro čistá ASCII jména klíčů a adresář
  cache se počítal z `Environment.GetFolderPath` při každém přístupu. sada
  neplatných znaků i adresář jsou teď statická pole a nahrazovací smyčka
  běží až po jednom `IndexOfAny` skenu. Parita ověřena pro čisté i poškozené
  klíče, výstup je shodný. Změřeno 0,880 na 0,135 mikrosekundy na volání
  (6,51x) na 38 volacích místech.
- Zamítnuto měřením, ne implementací: `[GeneratedRegex]` proti ručně
  zavedené instanci s `RegexOptions.Compiled` dalo 0,94x (68,1 ms oproti
  23,1 ms na 420 tisících kontrol), statická `JsonSerializerOptions` oproti
  výchozím 0,99 až 1,10x a source-generovaná deserializace oproti reflexi
  0,96 až 1,27x. Naměřených 4 až 5 ms za parse malé cache v produkci proto
  patří studenému JIT, ne volbě converteru.
- Vráceno: streamové čtení cache místo `File.Exists` a `ReadAllText` pomohlo
  na 14 KB souboru o 1,79x (130 na 73 mikrosekund), ale na 41 KB shrnutí
  dalo 0,97x (392 na 404 mikrosekund). Smíšený výsledek je pod prahem,
  čtení zůstává původní.
- Dále pod prahem: memoizace `LianLiSlInfinityService.Detect()` – replikace
  řízené enumerace HID projde 23 rozhraní za 0,29 až 0,31 ms, tedy ani po
  sečtení čtyř volání při buildu sidebaru nedosáhne na milisekundy.
  `LogService` už sanitizuje cestu za `ModulePathCache.GetOrAdd` a
  přeskočení zápisu shodného shrnutí cache by ořezalo i známku stáří
  `SavedUtc`, takže by TTL startovalo od poslední změny místo od
  posledního obnovení.

## 17.67.0

- Dávka 61 (Debloater): studenou cestu detailu inventáře drží načtení
  `InstalledLocation` a `Logo` každého balíčku zvlášť, a to i tehdy, když byl
  výsledek už minule vyřešen. Paralelně se teď resolvují jen balíčky bez
  platné cache: sériová fáze projde paměťovou i trvalou mapu, sběr missů jde
  ven šesti čtečkami a návraty se serializují zpět do map i počítadel. Stejný
  build, přepnutá jediná konstanta: studený detail 840 ms na 293 ms (2,87x),
  teplý 268 ms na 145 ms, shrnutí 165-173 ms na 41-46 ms. Počítadla i výstup
  zůstávají shodné (`count=81`, `logoCache=81`, 81 missů a pak 81 zásahů,
  `logos=73`).
- Sonda k tomu ukázala, že jde o WinRT čtení: 81 balíčků rozloží log sériově za
  274 ms, s šesti čtečkami za 61 ms a s osmi za 43 ms, přičemž hash vyřešených
  cest je ve všech variantách stejný.

## 17.66.0

- Dávka 60 (Debloater): inventář aplikací četl `DisplayName` a
  `PublisherDisplayName` balíček po balíčku. Obě hodnoty se resolvují z resource
  mapy každého balíčku (~2,3 ms na balíček) a navzájem se neovlivňují, proto se
  teď čtou paralelně šesti čtečkami: 81 balíčků ze 177–184 ms na 48–53 ms u
  shrnutí (3,4–3,8x) a ze 296 ms na 166 ms u detailu (1,78x). Výsledky zůstávají
  identické (`count=81`, `logoCache=81`, `logoHits=81`) a pořadí se zachovává,
  protože paralelní fáze jen plní indexované pole — sdílené mapy log a
  deduplikace `GroupBy(...).First()` zůstávají v sériové fázi. Tentýž sken používá
  i privilegovaný worker, takže zrychlení platí pro obě cesty.
- Bezpečnost čtení: objekt `Package` je agile, prokázáno RCW vytvořenými na STA
  vláknu a čtenými z poolových vláken (113 čtení, 0 selhání). Dřívější kód navíc
  mohl zahodit celý sken, pokud selže i jméno balíčku v logovací hlášce; nyní se
  nepodařené balíčky zaznamenají a sken pokračuje.
- Zamítnuto: `FindPackage()` místo `FindPackages().Any(...)` ve zpětné kontrole
  odebrání. Kontrola čte jen `Id.FullName`, což je 3,1 ms pro 81 balíčků, a
  výměna by změnila semantiku ověření pro všechny uživatele bez měřitelného
  přínosu.

## 17.65.0

- Dávka 55: strážní kontroly vlastníka ve výměnách ExeWarnings, ExplorerHome a
  OneDriveNav už vyčísly jména hodnot, aby otestovaly prázdnotu klíče, ale na
  samotnou hodnotu si sahaly podruhé přes `GetValueNames()`. Jedno vyčíslení se
  teď předává dál: pět klíčů 2 430 µs na 1 231 µs (1,97x), tedy 80 µs na čtení
  a 125 až 154 µs na klíčích se 49 a 77 hodnotami.
- Dávka 58: transakce ukládaly původní hodnotu do zálohy zvlášť pro každou
  položku, což znamenalo jedno úplné přepsání 34kb souboru s durabilní bariérou
  na každé z nich. Šest hodnot stálo 12,66 ms proti 1,55 ms pro jediné psaní,
  a obsah souboru zůstává stejný. Slučuje se to na dvanácti místech:
  SettingSync, LocationExtras, MultiString, OneDriveNav, PointerPrecision,
  RealtekIdle, RotatingLockScreen, SystemInterface dvakrát, MoreSystemInterface,
  TipsToast a ExeWarnings.
- Dávka 56 a 57 jsou zamítnutá měření: bodové nativní čtení v inspektorech
  GTweak dalo 0,90x (602,7 ms managed proti 669,2 ms native), druhý výčet jmen
  v audio a zálohových cestách je záměrný read-back po zápisu nebo čte jiný
  klíč, a 190 ms sidebaru tvoří samotné vytváření ovládacích prvků WinUI,
  protože ikony i štětce už jsou ve sdílené cache.
- Zamítnut je i převod registračních zápisů do Rustu: idempotentní zápis stejné
  hodnoty stojí 6,7 µs, čtení 6,8 µs a otevření klíče 10,8 µs, kdežto jedno
  durabilní psaní souboru 1 550 µs. Rozhoduje disk, ne vrstva kolem něj.

## 17.64.0

- Dávka 49: `spanky_get_named_process_aggregate_utf8` volal sam sebe s nulovým
  bufferem jen kvůli velikosti, což s counters znamená další plnou enumeraci
  procesů, vláken a working setů. Kreslí se teď rovnou do bufferu a poslední
  odsouhlasená délka slouží jako hint: 72,69 ms na 37,62 ms (1,93x) při shodném
  výsledku (`chrome 12`, `firefox 31`, `explorer 1`, otisk `208698F5CA29`).
- Dávka 54: process snapshot má nový režim 6 se stejnou podobou záznamu jako
  režim 3, ale bez projití všech vláken systému. `AiSystemPerformancePolicy` ho
  používá, protože vlákna nikdy nečte: 44,14 ms na 11,88 ms (3,72x), 264/264
  řádků, jména i stavové flagy shodné, jen se mezi dvěma čteními pohnul working
  set. `AdaptivePowerRuntimeService.Tick` zůstává na režimu 3, protože součty
  vláken spotřebovává.
- Dávka 50 až 52: oddělení `.` a `..` bez skládání jména souboru šetří
  11 527 alokací na průchod (1,04x = pod prahem, tvrdíme jen alokace), PDH buffer
  GPU se vrací mezi vzorky a filtr názvu řadiče porovnává UTF-16 přímo; dva
  osamocené dokumentační komentáře zmizely a `cargo clippy` je bez hlášení.
- Dávka 53: oprava dvojmo zakódované češtiny v uživatelské hlášce
  `WriteServiceStartType` — „Nelze otevřít konfiguraci služby“.
- Zamítnuto: držený rodič v `InterruptLatencyService` dal 1,04x při paritě
  13/21/13/5; dva listy na jednoho rodiče se nevyplatí.

## 17.63.0

- Dávka 48: Ověření i aplikace power nastavení otevírají `PowerSettings` a
  `PowerSchemes\<guid>` jednou za průchod a jednotlivé listy otevírají
  relativně z drženého rodičovského handle (`PerformanceProfilesService`).
  26 dvojic kleslo z 1,87 ms na 0,92 ms (2,03x) a 189/189 verdiktů existence
  i `ACSettingIndex` zůstalo shodných. Žádné nové ABI, žádný zásah do plánu.
- Změřeno a záměrně nepoužito: sdružení 16 detekcí kontextového menu pod
  6 rodičů dalo 1,61x (0,50 na 0,31 ms), ale vyžadovalo by polohovou mapu do
  16položkového snapshotu. Riziko záměny verdiktů převyšuje přínos.

## 17.62.0

- Dávka 47: Store zásada se dochovala přes bodové čtení, které už nativní jádro
  umí. `GTweakPortCatalog.StoreUpdatesTransaction` otevřel klíč a pak volal
  `GetValueNames()` (dvakrát za sebou v `DetectStoreUpdatesDisabledAsync`),
  `GetValueKind()` a `GetValue()` – čtyři až pět registrních volání pro jednu
  hodnotu. `InspectStoreOriginal` a `DetectStoreUpdatesDisabledAsync` teď
  používají `RustNativeCore.TryReadRegistryValue`, které odpoví na existenci, typ
  i hodnotu jedním dotazem; `RemoveStoreUpdatesOwnedKeyAsync` si vystačí s jednou
  enumerací, ze které bere počet i jméno vlastněné hodnoty.
- Chování je nezměněné: absenci klíče nativní čtení neohlásí a volající padne
  zpět na managed cestu, takže se nikdy nepublikuje cizí hodnota jako naše.
  Ověřeno na syrových odpovědích exportu: `EnableLUA` -> `DWord=1`,
  `ProductName` -> `String=Windows 10 Home`, neexistující hodnota -> `-`,
  neexistující klíč -> bez verdiktu. Jde o méně volání, ne o změřené zrychlení.
- Žádné nové ABI: crate 13.8.0, `spanky_native_version()=0x000D2D00`.
## 17.61.0

- Dávka 46: dva zbývající místa, kde managed otevíral registry znovu od kořene nebo
  dvakrát enumeroval. `AudioEnhancementsTweakService.EnumerateEndpoints` otevírá
  `…\<id>\FxProperties` relativně z už drženého audio kořene a
  `RegistryBackupStore.RestoreOriginalKey` volá `GetValueNames()` jednou místo dvakrát
  za sebou.
- Měřeno bez zápisu: 14 audio endpointů (Render + Capture), plná cesta od `HKLM`
  0,56 a 1,14 ms na průchod, relativní cesta 0,39 a 0,43 ms. Úspora je tedy řádově
  desetin ms na inventuru - je to volání navíc méně, ne měřitelné zrychlení aplikace.
- Dvojí enumerace při obnově byla čistě redundantní: kontrola „klíč obsahuje právě
  jednu hodnotu se správným jménem" enumerovala jména dvakrát za sebou. Nyní
  `string[] names = fresh.GetValueNames();` a z pole se bere počet i jméno;
  chování včetně odmítnutí cizích dat je stejné.
- **Žádné nové ABI** – crate 13.8.0 a `spanky_native_version()=0x000D2D00` beze změny.
  Nativní bodové čtení se sem nedostává: čte se na již otevřeném handlu, což je
  tvar změřený na 0,3-0,7x.
- Ověřeno: `SpankyhoOptimizer.Core` i app build 17.61.0 bez chyb, CoreTests `116/116`,
  QualityTests `43/43`.

## 17.60.0

- Dávka 45: inventura i mutace USB Device Parameters přestaly přecházet celou cestu od
  `HKLM` pro každé zařízení. Místo `Registry.LocalMachine.OpenSubKey(rootPath + "\\" + a +
  "\\" + b + "\\Device Parameters")` otevírají jediný relativní segment z rodičovského
  handle, který cyklus stejně drží.
- Měřeno na živém stroji bez zápisu (třídy `Enum\USB`, `Enum\USBSTOR`, `Enum\HID`,
  103 listů, tři hodnoty na list): plná cesta 3,8 a 5,9 ms, rodičovský handle 2,9 a 3,8 ms,
  tedy **1,35x až 1,55x** na jeden průchod. Inventura se volá při každém zobrazení sekce USB
  po vypršení TTL cache, mutace davkově při použití tweaku.
- **Ověření sémantiky:** otevření podklíče s `writable: true` z handleu otevřeného jen pro
  čtení se chová stejně jako otevření plnou cestou – u `HKCU\...\Explorer\Advanced` vrátí
  obě cesty platný handle, u `HKLM\SYSTEM\CurrentControlSet\Control\Class\{4d36e968-…}\0001`
  bez elevace obě selžou. Chybějící cesta vrací `null`, ne výjimku, takže
  `if (dp == null) continue` platí beze změny a kontrola přístupu stále probíhá na samotném
  klíči `Device Parameters`.
- Původní hodnoty se ani v jednom případě nečtou ani nemění jinak než dřív; read-back po
  mutaci zůstává na `UsbHidInventoryService.GetPowerSnapshotAsync` nad invalidovaným snímkiem.
- **Žádné nové ABI.** Crate 13.8.0 a `spanky_native_version()=0x000D2D00` beze změny – jde o
  čistě managed snížení počtu systémových volání. Nativní bodové čtení se sem nedostává:
  tvar „otevřít a přečíst tři hodnoty" je změřen na 0,4x, tedy ztráta.
- Ověřeno: build 17.60.0 bez chyb, CoreTests `116/116`, QualityTests `43/43`.

## 17.59.0

- Dávka 43 se vrací, kromě jednoho místa. Přeměření ukázalo, že základ jejích čísel byl
  nafouklý: srovnávací harness balil každý managed read do sondy `GetValueNames()`, což kód,
  který aplikace skutečně běží, nedělá. Proti produkčnímu tvaru tedy vychází:

| tvar managed čtení | poměr | rozhodnutí |
| --- | --- | --- |
| vyjmenuje jména, jen aby ověřil jediné (`HasExactAppliedDword`) | **9,0x** | zůstává nativní |
| otevře hlubokou cestu a přečte jednu hodnotu | 1,1x | vráceno managed |
| rodič už je otevřený, čte se per podklíč | 0,3-0,7x | vráceno managed |
| snapshot celého klíče na dvě až čtyři hodnoty | 0,4x | vráceno managed |

- Vráceno je devět souborů (`AppDetectionService`, `AppThemeService`,
  `CatalogService.Part02`, `CursorThemeService`, `InputLatencyService`,
  `InterruptLatencyService`, `LegacyMultimediaTuningService`, `ShellToolkitService`,
  `ShortcutAppearanceService`) a spolu s nimi i pomocník `RustNativeCore.ValueOf`, který pak
  nemá volajícího. Nativní zůstává `WriteAheadTransactionService.HasExactAppliedDword`,
  jehož managed alternativa opravdu enumeruje jména: devítinásobek je změřený na třech
  klíčích se 3, 22 a 77 hodnotami, 400 opakováních, 125,6 ms proti 13,9 ms.

- Zavádí se tím pravidlo pro další dávky: **A/B se měří proti kódu, který aplikace reálně
  volá**, ne proti ekvivalentní implementaci, která navíc zjišťuje typ. Bodové čtení má smysl
  jen tam, kde managed cesta jde přes seznam jmen; snapshot má smysl jen tam, kde volající
  spotřebuje většinu klíče. Držet otevřený handle a číst z něj zůstává managed i tam, kde se
  vzápětí zapisuje - nativní čtení by přidalo druhou cestu ke stejnému klíči.

- `CursorCommunityPackService.ReadCursorRegistryValue` a
  `WallpaperThemeService.ReadOriginalWallpaperValue` sice `GetValueNames()` volají, ale na
  handlu, který transakce otevřela pro bezprostřední zápis a read-back; tam se převod
  nenabízí. Čistý read-only vzorek tohoto tvaru (`AiTweakRuntimeService`,
  `AiSecurityHardeningService`, `AdvancedCenterService`, `RegistryBackupStore`) už nativní je.


## 17.58.0

- Detektory a inventury přestávají pojmenovávat celý klíč jen proto, aby ověřily jediné jméno. Dvanáct
  read-only míst - detekce ovladače a dva stringové tunery v `CatalogService`, výčet odinstalačních
  záznamů v `AppDetectionService` a resolver Clinku v `ShellToolkitService`, předvolba vzhledu a dvě
  sondy motivu ve `AppThemeService`, šipka a přípona zástupce v `ShortcutAppearanceService`, zpoždění
  myši a klávesnice v `InputLatencyService`, prerušovací affinity v `InterruptLatencyService`, herní
  profil v `LegacyMultimediaTuningService` a admission do deníku v `WriteAheadTransactionService` -
  se rozhoduje jeden nebo dva názvy hodnot. Managed čtení na to použije `GetValueNames()`, tedy úplnou
  enumeraci, a pak za každým jménem lookup navíc. Tahle dávka využívá výhradně již vydané exporty
  (`spanky_read_registry_value_utf8`, `spanky_read_registry_key_values_utf8`), takže nepřidává žádné
  nové ABI ani rustovský kód; tam, kde jeden klíč nese víc hodnot, se volá snapshot a tam, kde jich
  je jedna, bodové čtení.

  (Poměry 3,4x až 3,9x v této sekci platily proti harnessu, který před každým managed
  čtením enumeruje jména; produkční tvar je 0,3x až 0,7x, proto se dávka v 17.59.0 vrací.)
- Kde se to měří, je to citelné. Východí chůze odinstalačních klíčů je na bodová čtení 3,4x až 3,9x
  rychlejší (HKLM 145 podklíčů / 435 hodnot 24,5 ms proti 6,2 ms, HKLM WOW64 166 / 498 a HKCU 41 / 123
  stejně), kontrola deníku ve tvaru „jedna DWORD hodnota na dvaceti trasách“ dává 5,2x (12 cílů, 30 kol,
  27,4 ms proti 5,3 ms). Snapshot na klíčích myši, klávesnice a herního profilu drží 1,5x a odpovídá i
  tam, kde managed cesta vidí prázdný řetězec místo chybějící hodnoty.

- Parita se prokazuje na živém registry, ne na předpokladu: 13 bodových míst prošla s
  `noVerdict=0 differs=0`, snapshoty přes 4 klíče se 33 hodnotami `differs=0` a celá odinstalační chůze
  s 1 056 hodnotami shodná na bodové i snapshotové cestě. Záměrně se nikde nespoléhá na to, že
  „hodnota tam určitě je“ - neověřená odpověď jádra zůstává no verdict a řízení přebírá stávající
  managed větev, včetně typu, který by se mohl expandovat jinak (EXPAND_SZ se akceptuje jen tam, kde
  nativní cesta odpovídá `DoNotExpandEnvironmentNames`), a binární `Link` se vyhodnocuje týmiž čtyřmi
  nulovými bajty jako doteď.

- Změřená nula, která do kódu nevešla: kontrola existence celého klíče nic nezíská. Pokus zapojit
  `ContextMenuService.ClassicMenuEnabledAt` a `CommandEnabledAt` přes čtení výchozí hodnoty dopadl
  0,8x - managed `OpenSubKey` je tam stejně drahý jako jedno `RegQueryValueExW`, a oba návraty byly
  proto vráceny. Stejně tak `GetValueKindSafe` zůstává: není mrtvý, fallback v `ReadRuleValue` ho
  pořád volá, a smazat ho znamenalo rozbít build.

- Vědomé meze: zapisující cesty se čtou dál přes své vlastní handle, protože read-back bezprostředně
  po zápisu patří ke stejné transakci jako on; `ServiceCatalogService.Scan` zůstává managed, neboť
  snapshot nad 783 službami vydá jen 1,3x a soubor je cizí rozpracovaná práce; a `TweakEngine.Detect
  RegistryHive` drží jeden handle na celou skupinu cest, kde bodové čtení prohrává.


## 17.57.0

- Ukládání původní hodnoty přestává číst celý klíč. `RegistryBackupStore` potřeboval u jednoho
  tweaku tři věci - jestli existuje klíč, jestli v něm hodnota je a jakého je typu - a managed
  čtení na to použilo úplný seznam jmen hodnot plus dva lookupy navíc. Na klíči
  `Explorer\Advanced` to je osmdesát `RegEnumValueW` pro jednu zálohu. Teď na tři bodová místa
  (`SaveOriginalBatchAsync`, `SaveOriginalAsync`, `IsOriginalStateRestoredAsync`) stačí jeden
  `RegQueryValueExW`; handle se otevírá lenivě, takže skupina, kterou vyřídilo jádro, se k
  registry vůbec nedostane.

- Stejný princip na čtyřech dalších čtecích místech. Detekce `TweakFactory.Dword` mimo batch
  scope, capture `AdvancedCenterService`, capture `MainWindow.SetStartupDelayAsync` a tři sondy
  `AudioEnhancementsTweakService` (ovládací smyčka, snapshot nových endpointů, obnova) odpovídají
  „existuje / jaký typ / jaká hodnota“ nativně. Inventura Run klíčů v
  `WindowsModernizerService` jde celým klíčem přes `TryReadRegistryKeyValues`, tedy jedna
  enumerace místo seznamu jmen a lookupu za každým jménem.

- Oprava, která se projevila až při měření parity: dekodér četl DWORD a QWORD
  `int.TryParse`/`long.TryParse`, jenže jádro píše neznaménkový text. Hodnota od 2^31 výš -
  třeba `0xFFFFFFFF`, což v registry bývá běžný i u barev a příznaků - se proto zamítla a celý
  klíč `Control Panel\Desktop` s 49 hodnotami padal zpátky na managed čtení. Nyní se dekóduje jako
  `uint`/`ulong` s `unchecked` covem na `Int32`/`Int64`, tedy přesně ty typy,
  které vrací `RegistryKey`; odpověď se nemění, jen ji stíhá vyřídit rychlejší cesta.

- Změna se prokazuje na reálných datech, ne na domešce: 354 hodnot ve 27 klíčích odpovědělo
  shodně s managed cestou (`differs=0`, `nativeRefusals=0`) a zastoupené druhy jsou DWORD,
  STRING, MULTI_SZ, BINARY, EXPAND_SZ i QWORD. Probe na neexistující jméno i na neexistující
  klíč dává tutéž trojici příznaků, 14 zvukových endpointů, Run seznam včetně pořadí i
  detekce 168 DWORD hodnot se čtyřmi kandidáty shodují. Za 17 700 bodových čtení je
  262 ms proti 1 431 ms (5,5x) a 650 celoklíčových snapshotů 54 ms proti 79 ms (1,5x).

- Vědomé meze zůstávají: `TweakEngine.DetectRegistryHive` si drží jeden handle na celou skupinu
  cest, a tam bodové čtení prohrává - proto zůstává managed, stejně jako kontrola nad writable
  handle a read-back bezprostředně po zápisu. Nové ABI ani rustovský kód tahle dávka neobsahuje.


## 17.56.0

- Jedna hodnota se čte bez pojmenování celého klíče. `WindowsDefaultGuardService` potřebuje u svého pravidla vědět tři věci: jestli existuje klíč, jestli v něm hodnota je a jakého je typu. K tomu mu stačil `GetValueKindSafe`, který uvnitř volá `key.GetValueNames()` - tedy úplnou enumeraci jmen všech hodnot - jen proto, aby ověřil, že jedno konkrétní jméno v klíči opravdu je. Na `Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced` to je 77 `RegEnumValueW` volání na jedinou otázku, a s 13, 22, 49 a 77 hodnotami se takhle počítají i další klíče. `spanky_read_registry_value_utf8` (ABI `0x000D2D00`, crate 13.8.0) dělá `RegOpenKeyExW` a jeden `RegQueryValueExW`, který už v té jedné odpovědi má typ i data, takže čtení stojí dvě volání bez ohledu na velikost klíče.

- Řádek mluví touž řečí jako inventura. Nový export nepoužívá vlastní formát: vrací řádek `kind\tdata` v přesně té gramatice buněk, kterou má hotový celoklíčový snapshot, tedy `-` pro chybějící, `~` pro prázdnou hodnotu, `^` jako escape, `x` prefix pro binární data a MULTI_SZ spojený `^Z`. Dekoduje ho týž `TryDecodeValue`, takže se point-read a inventura nemůžou rozjítd - a jméno či text, který začíná na `-` nebo `~`, se pořád dekóduje sám na sebe.

- Dvě odpovědi zůstaly záměrně různé. `ERROR_FILE_NOT_FOUND` znamená „hodnota opravdu chybí“, protože strážce, který má nastavení vrátit, se musí opřít o něco jiného než o vlastní domněnku. Nedostupný klíč naproti tomu nevrací nic, a řídící znak ve jméně, prázdný název klíče, jméno nad 16 383 unitů ani délka, která neodpovídá deklarovanému typu, se počítají taky jako bez verdiktu. Volající pak spadne zpátky na managed čtení, takže nečitelný klíč v UI zůstává `(nezjištěno)` a nikdy nevypadá jako smazané nastavení.

- Portuje se jen to, co se nedrží za ruku. Tři místa ve strážci, `AiTweakRuntimeService.CaptureAsync`, `AiSecurityHardeningService.Read` a dvě čtecí smyčky `AudioEnhancementsTweakService` jsou bodová čtení bez vazby na handle. Kontrola nad writable handle a read-back bezprostředně po opradě zůstávají managed: tam by nativní otevření podruhé znamenalo jiný pohled do klíče než ten, pod kterým se zapisuje.

- Měřeno elevovaně ve stejném procesu nad vydáným jádrem: `PARITY rules=11 present=6 absent=5 no_verdict=0 mismatch=0`, `SWEEP_TOTAL values=246 mismatch=0` - tedy 246 hodnot druhů 1, 2, 3, 4 a 7 bajtově shodných s celoklíčovým exportem -, `EDGE default_value="1\tFile Folder\n"` pro prázdné jméno a `missing_key=no-verdict control_char=no-verdict long_name=no-verdict`, `MARSHALLED rules=11 differs=0` jako důkaz, že `CharSet.Unicode` stringy mostu doručí týž řádek jako ručně pinované UTF-16 buffry, a `median_managed_ms=0,646 median_native_ms=0,253 speedup=2,56x` s `alloc_managed=21707 alloc_native=1800` na jeden sken 11 pravidel.

- QWORD zůstává bez parity důkazu: syntetizovat ho znamenalo zapsat do registry, což vývojová pravidla zakazují, a žádná z naměřených hodnot ho nenosila. Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests (`116/116`) a 43/43 QualityTests beze změny, `cargo clippy --release` čistý.

## 17.55.0

- Přepínání úloh je davka přes typované COM. `SetEnabled` i `SetEnabledBatch` dosud psaly `task.Enabled` přes binder a každá jednotlivá změna si otevřela vlastní `Schedule.Service`. `spanky_set_task_enabled_checked` (ABI `0x000D2C00`) drží jedno spojení, cache složené složky a na jednom handle zopakuje přesně managed sled čtení, zápis, read-back; zápis vydá jen tehdy, když aktuální stav neodpovídá. Verdikt má šest hodnot, které rozlišují „nic jsme nepsali“ od „zapsali jsme a potvrzujeme“, takže se nikdy nevrací změna, která neproběhla. Po prvním odmítnutí se zbytek dávky vynechá a dříve potvrzené změny se vracejí pozpátku přes nově otevřený objekt, řízeně stejným kritériem jako `TryRestoreTaskStateAfterFailure`; text chyby dodává `Marshal.GetExceptionForHR`, proto je na třech zkoušených případech (chybějící složka, chybějící úloha, chyba uprostřed dávky) byte shodný s managed cestou. Měřeno: idempotentní davka pěti úloh `already=5 applied=0 writes=0` na obou cestách, reálné přepnutí a návrat `RESTORED=True` se stavem `off/1 -> on/3 -> off/1`, jednotlivá operace za studena `native 3 ms` proti `managed 13 ms` a zápis `2+2 ms` proti `6+2 ms`.
- Dva mrtvé exporty šly z knihovny ven. `spanky_query_service_state` a `spanky_change_service_start_type` neměly v `src/` ani v `tools/` žádného volajícího: stav služeb i jejich start type má most `spanky_query_service_start_type` a snapshot, a změnu start type produktu záměrně zakazuje, takže oba zůstaly jen jako pozvánka k neověřené mutaci. `spanky_runtime_host_should_run_in_session` mrtvý nebyl - ten bere `RuntimeHostNativeSessionPolicy.cs` přes `NativeLibrary.TryGetExport`.
- Výpis ovladačů z Windows Update se portoval, změřil a stáhl zpět. `spanky_get_driver_updates_utf8` přes `IUpdateSession`, `IUpdateSearcher`, `ISearchResult`, `IUpdateCollection` a `IWindowsDriverUpdate` odpověl přesně totéž co late-bound dotaz (`rows=1 mismatch=0`, shoda i v syrovém OLE datu), ale v izolovaném procesu byl pomalejší: `managed_med=2130ms` proti `native_med=3485ms` a první nativní volání si řeklo o 5,1 s. Binder to není: `IDispatch::GetIDsOfNames` na `DriverClass`, `DriverManufacturer` a `DriverVerDate` odpovídá `DISP_E_UNKNOWNNAME` v každém locale, takže managed čtení používá vlastní cestu a binder se na něm nepodílí. Kde se ony dva sekundy ztrácejí, změřeno nebylo - nejpravděpodobnější je spojení s lokálním agentem, které CLR po prvním `Activator.CreateInstance` drží a každé volání mostu si ho bere znovu. Export i wiring proto odešly z větvě pryč, čtení zůstává u `dynamic` ve `NativeSystemProbeService` a `Win32_System_UpdateAgent` se vrací z `Cargo.toml`; artefakt 17.54.0 se proto neinstaloval.

## 17.53.0

- Dvojice definic se čte jedním spojením. `ReadStatusAsync` - což je cesta, kterou opakuje stránka i tick strážce - si otevřel `Schedule.Service` zvlášť na Logon úlohu a zvlášť na Boot úlohu, a `EnsureAsync` totéž opakoval v preflightu i ve finálním read-backu; `TryGetConfiguredGuidAsync` a preflight před smazáním taky. `spanky_get_task_xml_batch_utf16` (ABI `0x000D2A00`) odpoví přes jednu ruku `count` řádků `i32 status`, `i32 délka`, UTF-16 payload, a složku otevírá podruhé už z cache.

- Rozdělení verdiktů se nesmí lišit od jednočtení, protože na něm stojí rozhodnutí o destruktivním kroku: řádek s `0x40000001` značí „tohle nejsem ochoten posoudit“ a volající si pro tu jednu cestu zavolá dosavadní cestu jednotlivou, chybějící úloha zůstává `null` a každé jiné odmítnutí dál letí jako `COMException` se stejným textem. Pořadí odmítnutí je pořadí jmen, takže dávka nemůže pustit přepnutí dál tam, kde by postupná čtení zavřela dveře dřív.

- Záměrně zůstávají jednotlivá: kontrola bezprostředně před každým `schtasks /Create /F` se nesmí posunout o další jméno, i když je to jen čtení.

- Pět ošetření, které vypnulo celé nativní jádro. `TryGetActivePowerScheme`, `TrySetActivePowerScheme`, `TryQueryServiceStartType`, inventura stavů služeb i inventura zařízení měly `catch { _available = false; }`, takže i benigní výjimka nad jedním špatným payloadem - ne jen chybějící nebo nepoužitelná DLL - z nich sepsala nativní cesty na zbytek životnosti procesu a aplikace pak tichounce spawnovala nástroje. Teď jádro odpouští jen `DllNotFound` a `BadImageFormat`; `EntryPointNotFound` vyřadí pouze daný export a zbytek payloadu vrací „žádný verdikt“, takže se volající chová jako před dávkou.

- Odešly tři exporty, které nikdo nevolal: `TryQueryServiceState`, `TryChangeServiceStartType` a `TryReadProcessCpuTime` i jejich `DllImport`y. Nativní strana je ponechána, ale most víc neslibuje API bez uživatele; `TryQueryServiceStartType` a `TryReadCurrentProcessHandleCount` žijí a jejich návratová konvence (`0` = odmítnutí s `error`, `1` = úspěch) je ověřená oproti Rustu, obráceně není.

- Měřeno ve stejném procesu a buildu nad nativním jádrem `2BA9120611F69260…`: `ABI=0x000D2A00`, `BATCH_SIZE n=2 singleMs=1,17 batchMs=0,88 speedup=1,33x parity=ok`, `n=4 1,58x`, `n=8 1,48x`, `n=16 1,92x`, `n=32 1,81x`, `n=33 singleMs=22,52 batchMs=11,44 speedup=1,97x`, a tvrdá parita znamená shajdně bajty i HRESULT v každém řádku. Verdikt absence sedí přesně: `ABSENCE singleHr=0x80070002 batchHr=0x80070002 same=ok`.

- Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests (`116/116`) a 43/43 QualityTests beze změny, `cargo clippy --release` čistý.
## 17.52.0

- Stav plánovaných úloh už si nevyřizujeme přes DLR binder. `GetRuntimeStates` sice otevíral `TaskComSession.Open` jednou nad celou dávkou, ale pro každou cestu pak zvlášť `GetFolder`/`GetTask` a čtyři `dynamic` přístupy, a `GetRuntimeState`, `IsRunning` i `TryGetNextRunTimeUtc` si otevíraly vlastní spojení Scheduleru na jedinou položku. `IRegisteredTask` v nativním jádře vrací `Enabled`, `State`, `NextRunTime` a `LastRunTime` v typovaném COM řádku, jedno spojení obslouží celou dávku a cesta se jen jednou dělí na složku a list. `spanky_get_task_runtime_list` popsal 24bajtové řádky a `spanky_get_task_xml_utf16` celou definici; ABI jádra je `0x000D2900`.

- Čtení definice šlo dosud týmž binderem i ve `PowerPlanGuardService`, který ji čte dvakrát kolem každého přepnutí, a `TaskSchedulerComService.TryGetTaskXml` ji skládal z `dynamic` vlastností. Oba chody teď používají jeden nativní slot; řízení stavu zůstává na write cestě z 17.49.0, takže se nemění chování ani ABI mutací.

- Dvě nerovnosti vzešly z měření, ne ze čtení: scheduler odpovídá „nikdy se nespustilo“ syrovou nulou a binder z ní dal `1899-12-29T23:00Z`, což řízený čtenář publikoval jako reálné datum - `NativeRunTimeUtc` proto nejdřív převede `DateTime.FromOADate` a až pak aplikuje řízený práh, protože `DateTime.MinValue.AddDays(1).ToOADate()` padá (kalendářní minimum je pod OLE epocou). Na druhé straně `Marshal.PtrToStringUni` bere délku v charakterech, ne v bajtech, takže se délka i lichý výsledek ověřuje před konverzí a definice má navíc strop `MaxTaskXmlBytes`.

- Měřeno elevovaně ve stejném procesu a buildu: `NATIVE_TASK_RUNTIME tasks=254 nativeMs=184 managedMs=224 present=254/254 speedup=1.22x parity=ok stable=227 volatile=27 repeat=ok`, `NATIVE_TASK_XML reads=60 mismatch=0 comMs=64 nativeMs=39 speedup=1.64x`, `NATIVE_TASK_PROBE ms=11 nonAscii=True cjk=True xmlSame=ok lenNative=957 lenCom=957`, `NATIVE_Datemap real=254 exact=227 bothNull=0 nativeNotNullWhereManagedNull=0`, `NATIVE_POWER_ACTIVE same=True` a `NATIVE_POWER_DUPLICATE countBefore=8 countMiddle=9 countAfter=8 deleteCode=0 activeUnchanged=True dupMs=2 delMs=1`. Oněch 27 rozdílů není chyba konverze: kontrola `NATIVE_TASK_SELFDRIFT managedTwiceDiffering=27 nativeDiffering=27 insideSelfDrift=27 outsideSelfDrift=0` ukazuje, že si odporuje i řízený čtenář sám se sebou a že se obě cesty shodnou všude, kde se plán mezitím nestihl proměnit.

- Zbývající spawny téže dávky: per-delete revalidace duplicitního plánu se už neparuje z textu `powercfg /getactivescheme`, nýbrž z `PowerGetActiveScheme`, a samotné mazání duplicate jde přes `PowerDeleteScheme` s read-backem počtu schémat; `GTweakPrivacyBlockService` používá `DnsFlushResolverCache` a `ipconfig.exe /flushdns` zůstává jen jako záloha. Všechny nativní díly padají zpět na nástroj při starším jádře, odmítnutí nebo nesouhlasu - a rozdělení „úloha neexistuje“ versus „je nečitelná“ si i nadále drží `IsMissingTaskError` na řízené straně, proto řádek s jiným HRESULT vrací celou dávku ke COM cestě a `0x80070002` zůstává absencí stejně jako `FileNotFoundException` z binderu.

- Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests a 43/43 QualityTests beze změny.
## 17.51.0

- Preflight aplikace power profilu už neračí text nástroje. Aktivní plán a sadu znovupoužitelných duplicit dosud určovaly dva spawny `powercfg /getactivescheme` a `powercfg /list`, jejichž výstup parsoval fail-closed validátor, a aktivace se potvrzovala třetím spawnem. `PowerEnumerate(ACCESS_SCHEME)` s `PowerReadFriendlyName` vrací tutéž inventuru a příznak aktivního plánu přímo od OS, ne lokalizovanou hvězdičku, takže se obě rozhodnutí počítají z GUID. Složení candidateů pro zachování a mazání je ortaké, proto se nativní sestavení nemůže rozjížd od toho nástrojového.

- Odmítnutí, nejednoznačný aktivní plán i starší jádro ponechávají původní nástrojovou cestu a textový validátor beze změny; `BuildPerformanceApplyPreflight` a `EnsureAppliedPowerSchemeReadback` měly teď jen sdílený GUID základ `EnsureAppliedPowerScheme`, takže testy 204 a 207 zůstávají platné bez jediného nového případu.

- Měřeno elevovaně ve stejném procesu a buildu: `NATIVE_PREFLIGHT nativeMs=11 toolMs=41 reusable=1 toolReusable=1 active=0edf4e96-… parity=ok` a `NATIVE_READBACK active=ok`, ze zkoušky `SMOKE37_EXIT=0`. Parita je tvrdá - liší-li se aktivní GUID nebo množina duplicit, zkouška hází. Stav stroje se nemění: inventura i read-back jsou čisté čtecí operace, po běhu je 8 schémat a ověřovací úloha neexistuje.

- Spolu s tím odchází i cesty, které inventuru opakují: `CleanupDuplicatePowerPlansAsync` použije nativní plán čištění duplicit a při odmítnutí padá zpět na `powercfg`. Per-delete revalidace zůstává u nástroje, protože krmí textový validátor `EnsureDuplicatePowerPlanDeletionStillSafe` a ten má vlastní CoreTests - sintetický výstup by nebyl doklad.

- Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests a 43/43 QualityTests beze změny.
## 17.50.0

- Inventura power schémat a přepnutí aktivního plánu už nejsou proces. `PowerEnumerate` s `ACCESS_SCHEME` vrací tutéž množinu jako `powercfg /list` a `PowerSetActiveScheme` je přesně to, co dělá `/setactive` - oba exporty vydala 17.48.0, jen je aplikační cesty nepoužívaly. `ListPowerSchemeGuidsAsync` proto projde jedno nativní kolečko místo dvou spawnů na každé aplicování a `RestoreBalancedPowerPlanAsync` i AI obnova aktivují nativně s read-backem přes `PowerGetActiveScheme`. Návrat ke `powercfg` zůstává pro starší jádro i odmítnuté volání; ABI se nemění na `0x000D2700`.

- Vyprázdnit resolver cache byl spawn `ipconfig.exe`, ačkoliv `DnsFlushResolverCache` je celý obsah toho, co ten příkaz dělá. `FlushDnsAsync` nyní volá export a nástroj spustí jen při selhání.

- Měřeno elevovaně ve stejném procesu a buildu: `NATIVE_SCHEME_LIST nativeMs=3 toolMs=23 schemes=9 toolSchemes=9 parity=ok` a `NATIVE_SETACTIVE reapplied=ok`, celkem `SMOKE36_EXIT=0`. Parita je tvrdá - pokud se nativní inventura liší od `powercfg /list`, zkouška končí výjimkou, takže 3 ms proti 23 ms nejsou samostatné tvrzení. Důkaz aktivace je idempotentní zápis: zapisuje se GUID, který už aktivní je, read-back musí odpovědět tentýž GUID a plán zůstává nalezený; po běhu je schémat znovu osm a obě ověřovací úlohy neexistují.

- Co záměrně zůstává u nástroje a proč: `powercfg /aliases` se v registru nedrží, takže hardcodovaná tabulka aliase by riskovala tiché „nesupportované nastavení“; `schtasks /Create` ve `PowerPlanGuardService` nemůže na COM `RegisterTask`, protože principál `ServiceAccount` je od ne-SYSTEM autora odmítnut `0x80041318`, což 17.49.0 změřila živou sondou; čtecí validátory, které porovnávají text nástroje, by vyžadovaly syntetizovaný výstup; a `pnputil /remove-device` spolu s GTweak/Debloaterem buď je nevratné, nebo se nedá doložit idempotentním zápisem. Stav firewallu zůstává dvakrát cachovaný, takže přínos by byl srovnatelný jen s chladnou miss.

- Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests a 43/43 QualityTests beze změny.

## 17.49.0

- Přepínač naplánované úlohy už není proces. `IRegisteredTask::SetEnabled` je tentýž vtable slot, který zapisuje `schtasks /Change /Enable` i `/Disable`, takže k němu stačí rukojeť získaná jménem. Nový export `spanky_set_task_enabled` nastoupil nad ABI `0x000D2700`; `MutationAbi` zůstává `0x000D2600`, aby nová konstanta nevypnula cesty, které už starší instalované jádro umí. Spolu s dříve vydanými `spanky_delete_task` a `spanky_get_task_state` zasazuje pět míst ve `WindowsModernizerService` - dva `schtasks /Delete /F` a tři `/Change`. Každé drží ten samý důkaz, který aplikace považuje za platný: po native zápisu se stav přečte ze TaskCache a teprve nesedí-li, běží dál nástroj, takže fallback platí i tam, kde úlohu přečíst nelze.
- Měřeno elevovaně ve stejném procesu a buildu: `NATIVE_TASK_MUTATION_SMOKE register=0x00000000 parity=com read-back=ok systemPrincipal=0x80041318 refused toggle nativeMs=3 toolMs=27 deleted=ok`. Přepnutí úlohy stojí tři milisekundy místo sedmadvaceti, což je ušetřený spawn i s rozehřátím `ntdll`; jedna obnova vydavatele přepíná až dvě úlohy a maže dvě. Stroj zůstal stejný: oba ověřovací názvy `schtasks /Query` hlásí „nelze nalézt“ a `powercfg /list` neobsahuje ověřovací plán.
- Sonda principála ukázala, proč power guard zůstává u `schtasks`: `RegisterTask` s principálem `ServiceAccount` (SID `S-1-5-18`) od ne-SYSTEM autora vrací `0x80041318`, tedy přesně tu definici, kterou guard potřebuje. Nativní cesta by ji musela sestavit jinak než nástroj, a to by nebyla parita - `PowerPlanGuardService` ani `StageRunEntryAsync` se nemění a `BuildGuardScript` zůstává beze změny. Ze stejného důvodu se nepřeneslo odstranění zařízení z `pnputil /remove-device`: je nevratné, a nemůže se tedy doložit idempotentním zápisem, kterým prošly ostatní mutace.
- Žádné nové diagnostické UI, žádný testovací soubor ani případ; allowlist 9/116 CoreTests a 43/43 QualityTests beze změny.

## 17.48.0

- Zasahování do power plánu, resolver cache a naplánovaných úloh už není závislé na spawnutém procesu. Sedm exportů nad novým ABI `0x000D2600` (`RuntimePolicyAbi` zůstává `0x000D1900`): `spanky_write_ac_power_value_index`, `spanky_duplicate_power_scheme`, `spanky_delete_power_scheme`, `spanky_flush_dns_cache`, `spanky_register_task_from_xml`, `spanky_delete_task` a `spanky_get_task_state`. Most `RustNativeCore` je všechny váže na `MutationAbi`, takže proti starší instalované knihovně se chovají jako neznamení a volající běží po staru. Napojeno je devět míst: aplikační smyčka `PerformanceProfilesService` (zápis, duplicata Balanced, aktivace, rollback i úklid duplicátů), `WindowsActions.SetUsbSelectiveSuspendAsync` a `SetCurrentPowerOptionAsync`, `AdaptivePowerRuntimeService.SetVerifiedPowerAsync` s refresh lambda, obě místa `DnsProfileService` a `SystemRepairDiagnosticsService.FlushNetworkLocalAsync` pro `ipconfig /flushdns`, registrace a úklid úlohy agenta v `FanProfileService` a read-only sonda `TaskSchedulerComService.GetEnabled`. `powercfg.exe`, `ipconfig.exe` i `schtasks.exe` zůstávají jako fallback při zamítnutí, na starší knihovně i při nenulovém HRESULT.
- Měřeno ve stejném procesu a buildu, elevovaně: `NATIVE_POWER_AB writes=4 nativeMs=0 toolMs=89`, tedy přibližně 22 ms za každý ušetřený `powercfg` spawn - přes třicet nastavení aplikační smyčky je to řádově půl sekundy, a to ještě před čtením zpět. Zkouška `--native-power-task-mutation-smoke` končí 0 s `NATIVE_TASK_MUTATION_SMOKE register=0x00000000 parity=com read-back=ok deleted=ok` a `NATIVE_MUTATION_SMOKE_OK scheme=temporary-deleted dns=flushed task=registered-deleted`; stroj zůstal identický, `powercfg /list` neobsahuje žádný ověřovací plán, `schtasks /Query /TN SpankyhoOptimizer-NativeMutationSmoke` hlásí „nelze nalézt uvedený soubor" a aktivní GUID se rovná hodnotě pořízení před zkouškou. Hodnoty se píší pouze na duplicát schématu, který zkouška sama smaže, aktivní plán se nikdy neaktivuje.
- Dvě zjištění padla na samotné sondě, ne na kompilátoru. `ITaskFolder::RegisterTask` bere XML jako BSTR včetně deklarace `encoding="UTF-16"` a s `TASK_LOGON_NONE`, pokud definice nese vlastního principála - odmítne jen `LogonType: ServiceAccount` od ne-SYSTEM autora (`0x80041318` s odkazem na element), a `Id` jako dětský element je neplatný (`0x80041316`), protože v schema jde o atribut. Pojmenované mutace záměrně nebyly vpuštěny do `DeleteRegisteredTaskIfPresent` a `RunRegisteredTaskIfAuthorized`: ty vyžadují, aby kontrolní čtení XML i zásah proběhly přes tutéž rukojeť `IRegisteredTask`, protože jméno není důkaz vlastnictví. Exporty `spanky_end_task` a `spanky_set_task_enabled` s takovým místem přišly a byly odstraněny jako mrtvé, ne ponechány bez volajícího.
- Žádné nové diagnostické UI, žádný testovací soubor ani případ: kontrola zůstává kompilační plus cílená elevovaná zkouška, která zároveň nehází z klauzule `finally` (CA2219), takže první selhání zůstává autoritativní a úklid se přesto provede.

## 17.47.0

- Inventura paměti se přes SMBIOS nikdy nedočetla, protože byla otočená FourCC značka poskytovatele. `raw_smbios_table()` skládala první parametr `GetSystemFirmwareTable` z `u32::from_le_bytes(*b"RSMB")`, jenže firmware tabulky se značkují big-endian - `0x52534D42`, ne `0x424D5352` - a na odmítnutý dotaz API odpoví nulovou délkou bez chyby. Export `spanky_get_smbios_memory_inventory_utf8` tak vždy spadl na registry zrcadlo `HARDWARE\DESCRIPTION\System\BIOS`, které drží jen základní desku: žádný řádek `R`, žádné DIMM. `SystemInfoService.IsCompleteIdentity` se proto nikdy nevyplnila a identita se nezapsala do strojově stabilní cache, takže každé otevření přehledu ji četné znovu. Oprava je jeden řádek (`from_be_bytes`) a komentář; ABI zůstává `0x000D2500`, protože export i most vydaly už v 17.45.0 - stará knihovna se chová jako dosud, nová jen odpoví.
- Důkazy na stejném stroji: nezávislý Python parser nad týmž blobem vidí 4 záznamy typu 17, nativní `R` řádky jsou bajtově shodné s orákulem (2 osazené moduly, `identical=True`) za 0,018 ms. `--hardware-identity-smoke` končí 0 s `freshMs=126 cachedMs=0`, soubor `overview-hardware-identity-v1.json` po opravě poprvé existuje a přináší první `HARDWARE_IDENTITY_PERSISTENT_HIT ms=36`. Přehled hlásí `16 GB DDR4-3600 • G.SKILL F4-3600C16-8GTZNC • 2×8 GB` místo samotného součtu. Ostatní čtecí exporty prošly stejnou kontrolou tichých nulových odpovědí: `spanky_get_optional_feature_states_utf8` trvá 1946,6 ms, ale to je cena enumerace `Win32_OptionalFeature` v CIM, ne volání - vrstva už má letusi, souběžné flighty a doplnění neznámých jmen, takže DISM se nespouští. Žádné nové UI, žádný testovací soubor, do systému se nic nezapisuje.

## 17.46.0

- Sondu úložiště už dva dotazy nezaměstnávají procesem. `StorageOptimizationService.ReadAsync` spouštěl `fsutil.exe` třikrát: `behavior query DisableDeleteNotify`, `behavior query disablelastaccess` a `8dot3name query C:`. Nový export `spanky_try_read_last_access_mode(mode)` (ABI `0x000D2500`) čte `NtfsDisableLastAccessUpdate` rovnou a maskuje bit 31, který nástroj tiskne jen jako dolních 31 bitů, takže uložená hodnota 2147483649 se do UI nikdy nedostane jako číslo. Čtení TRIM už od dávky 28 existuje jako `spanky_try_read_ntfs_trim_state`, proto se jen napojilo. Parita i měření ve stejném procesu: režim 1 odpovídá řádku `DisableLastAccess = 1`, enabled=1 řádku `NTFS DisableDeleteNotify = 0`, 0,011 ms proti 8,0 ms respektive 8,4 ms na dotaz. Bez uložené hodnoty export neodpovídá, takže volající čte nástroj dál. `8dot3name` zůstává proces: vyžaduje elevaci a vypovídá o konkrétním svazku, což registry nedrží. `STORAGE_CONCURRENCY_SMOKE_OK concurrentMs=100` a `=101` proti bazálním 95-124 ms, tedy bez regrese; stěnový čas se téměř nemění, protože tři dotazy běžely paralelně - prokázaným přínosem jsou dva procesy méně na každou sondu.

- Zjištění AC hodnoty power nastavení už nepotřebuje `powercfg.exe`. `GetUsbSelectiveSuspendDisabledAsync` a read-back v `VerifyCurrentPowerOptionAsync` parsily text `Current AC Power Setting Index` z výstupu procesu. Helper `TryReadActiveAcValueNative` bere aktivní schéma z nativního snapshotu schémat a hodnotu z již vydaného `spanky_read_ac_power_value_index`; `powercfg` zůstává fallback se stejnými hláškami. Ověřeno ve stejném procesu shodně s `/query`: USB-SUSPEND 0, STANDBYIDLE 0, RTCWAKE 2, a pro nastavení mimo schéma se obě cesty shodnou na „neexistuje“ (nativní rc=2, powercfg rc=1). Rozpracovaný export `spanky_try_read_power_ac_value_dword` byl odstraněn, protože `PowerReadACValue` a `PowerReadACValueIndex` vrací na všech změřených nastaveních stejná čísla a nástrojový řádek odpovídá indexovému API. `VerifyPowerValueFallbackAsync` zůstává nástrojový: na tomto stroji nastává nulkrát (0 nastavení schématu bez `ACSettingIndex`) a přínos by nebyl měřitelný.

- Kontrola nativních importů bránou dosud běžela jen pod pwsh 7. Volání `[IO.Path]::GetRelativePath` je .NET 6 API, takže pod Windows PowerShell 5.1 skončil `MethodInvocationFailed` a celý `build-release.ps1` vrátil návratový kód 1 uprostřed brány, přestože kontrolované soubory v pořádku byly. `$_.FullName.Substring($root.Length+1)` dává stejné relativní cesty a oba hostitelé teď hlásí shodně `NATIVE_DLL_SYSTEM32_GUARD_OK imports=198 files=31 totalScanned=717`. Vedení výstupu do `| tail` přitom maskovalo návratový kód, takže selhání vypadalo jako dokončený běh.


## 17.45.0

- The ghost-USB list no longer depends on tool output text. `GhostUsbService` launched `pnputil /enum-devices /disconnected [/class USB]` and parsed a human-readable table, and its shipped filter pattern `"(?:USB|HID)\\[^\r\n]+"` escaped the bracket instead of the backslash, so it matched nothing forever: `GHOST_USB_CACHE_SMOKE_OK ... count=0` and `USB_PAGE_RENDERED ghosts=0` on a machine with four disconnected USB devices. New export `spanky_get_disconnected_devices_utf8(class, buffer, capacity)` (ABI `0x000D2400`) diffs the `DIGCF_PRESENT` devnode set against the full set for one SetupAPI class, or for every class when no filter is given, and returns instance paths as newline rows. `RustNativeCore.TryGetDisconnectedDevices(classFilter)` rejects any row that is not an instance path and yields no verdict on an oversized or failed read, so `LoadAsync` and the removal guard `IsCurrentlyDisconnectedAsync` keep the corrected pnputil fallback. Same process, same harness: **2,07 ms** native for the USB class against **15,28 ms** for the `pnputil` spawn (**7,4x**, before its parse), 4 of 4 USB rows and 60 of 60 unfiltered rows identical to `pnputil` ignoring case, USB a subset of the unfiltered set, and the shipped pattern confirmed at 0 matches in seven runs while the corrected one yields 4. Unknown class `−1`, over-long class `−1`, 150-byte buffer `−2990`, empty result returns zero rows rather than no verdict.

- Gate scripts that compare Czech UI text no longer depend on which PowerShell runs them. `ai-automation-contract-audit.ps1` and `devtools/auto-watch-check.ps1` and, on the release path, `context-menu-shell-guard.ps1`, `themes-hub-guard.ps1` and `desktop-update-notification-guard.ps1` were UTF-8 without a BOM, so Windows PowerShell 5.1 decoded them as ANSI and every non-ASCII literal turned into mojibake: the audit failed with `AI_AUTOMATION_CONTRACT_FAIL manual-only AI UI contract missing` while `MainWindow.AiSystemRuntime.Part02.cs` carries that exact sentence, and the watcher's `No test matches|Žádný test` guard could no longer recognise a Czech dotnet message, so a test run that matched nothing could look like a pass. The audited sources are UTF-8 without a BOM too, so the guards' `Get-Content -Raw` reads now ask for UTF8 explicitly. Under both 5.1.26100 and 7.7.0 the same four gates report `AI_AUTOMATION_CONTRACT_OK`, `CONTEXT_MENU_SHELL_GUARD_OK`, `THEMES_HUB_GUARD_OK` and `DESKTOP_UPDATE_GUARD_OK`, with no check relaxed.

## 17.44.0

- The scheduled-task inventory no longer costs a dispatcher round-trip per property. `TaskSchedulerComService.GetAll` resolved `Path`, `Enabled` and `Xml` through `dynamic`, so every property paid a DLR binder lookup plus an `IDispatch::GetIDsOfNames` call before the COM call itself, and a whole task definition became a managed string only to look for two trigger tags. New module `tasks` with export `spanky_get_task_inventory_utf8(enrich, cancel, buffer, capacity)` returns the entire task tree as one pass of tab-separated path, enabled, startup-trigger and command rows, calling the vtable slots directly, scanning the XML inside the BSTR the scheduler already allocated and draining each collection through `IEnumVARIANT` in 64-entry batches instead of an `Item` dispatch per task. Same process, same build: 188 of 188 rows identical in both enrich modes with zero mismatches, 1,13x faster without enrichment and 1,08x with it; in the application the 254-task poll went from a 92 ms to a 75 ms median and the enriched inventory from 172 ms to 127 ms. Any unreadable task, exceeded bound or cancellation yields no verdict, so the managed walk still publishes the complete list, and 300 consecutive enriched reads leave the working set flat.

## 17.43.0

- Enumerating a registry key no longer looks every value up twice. `StartupAndSystemServices.ReadKey` opened a base key, opened the subkey, listed the value names and then called `GetValue` per name, although `RegEnumValueW` returns name, type and data of one value in a single call. New module `reg_values` with export `spanky_read_registry_key_values_utf8(hive, view, subkey, buffer, capacity)` answers the whole key as `name\tkind\tdata` rows after one open. Measured at the boundary against the managed shape in the same process: `NT CurrentVersion` (33 values) **0,102 ms vs 0,332 ms**, `RecentDocs` (150 values) **0,470 vs 1,777 ms**, `Services\Winmgmt` **0,045 vs 0,113 ms**, all nine real keys together **1,148 vs 3,047 ms (2,65x)**, and a one-value Run key stays at parity (0,015 vs 0,017 ms). The rendered startup inventory is unchanged: `apps=28 system=54 total=82`.
- The version resource is read in one call. `spanky_get_version_info_utf8(path, buffer, capacity)` replaces `FileVersionInfo.GetVersionInfo(...)` for the three strings the UI shows (company, product, file) at its three call sites, keeping the managed reader behind it. Eight files: **2,115 ms against 3,771 ms** for the equivalent Win32 sequence (**1,78x**). Parity was proven by reading the same file with both readers in one process; an earlier disagreement turned out to be live Windows servicing replacing system binaries during the measurement, not the reader. All **6819** binaries swept across `System32`, `System32\drivers`, `SysWOW64`, dotnet and Python carried exactly one `\VarFileInfo\Translation` block, so the block-preference order cannot change these three keys on this machine.
- Two defects came from the probe, not the compiler. The MULTI_SZ terminator was stripping a real element: `PendingFileRenameOperations` stores rename *pairs* whose second member is legitimately empty for a delete-only entry, and the first encoding dropped it (**33 elements against the oracle's 34**) — elements are now kept verbatim, with only the list terminator removed. Separately, one HARDWARE-hive value declares `REG_DWORD` but enumerates as a single byte while a point lookup returns four, so an integer kind carrying a raw-byte cell **refuses a verdict** instead of zero-padding a number nobody measured. Shrinking the value-name buffer from the 16 383-character legal maximum to 512 units with growth on `ERROR_MORE_DATA` took the whole sweep from 1,95x to **2,65x**.
- Cell grammar is shared with the other snapshots: `-` absent, `~` present-but-empty, `^^ ^I ^J ^M ^Z` for caret, tab, newline, carriage return and NUL, and `x`-prefixed lowercase hex for binary kinds, disambiguated by the kind column. A partial row set is never returned, because a truncated startup list would look like the real one. Registry parity: **`ROWS checked=16 ok=16`** against `winreg` including both WOW64 views, and the kind sweep covers `REG_SZ`/`EXPAND_SZ`/`REG_NONE`/`DWORD`/`MULTI_SZ`/`QWORD` (66/9/158/65/7/1 values). Runtime ABI is now `0x000D2200` while `RuntimePolicyAbi` stays `0x000D1900`; both imports are additive, so against an older installed DLL the app behaves exactly as before.
- A latent race in `spanky_get_named_process_aggregate_utf8` is fixed: it sized the process snapshot and then refilled it once, but processes appear faster than one enumeration takes, so the fill pass demanded more bytes than the sizing pass had reported and the whole call answered **no verdict**. `BackgroundProcessSnapshotService.Capture` fails closed, so the strict release gate aborted with exit 72 under its own process churn. The fill now retries at the demanded size (four passes, 16 MB ceiling). Reproduced and measured with `cmd.exe` churn running: **183 of 400 calls returned no verdict before, 1 of 400 after**, and the aggregate now answers real rows (197–229 bytes) where the earlier probe saw none. The same probe confirmed the intended name contract — the snapshot keys are extension-less stems (`explorer`, `svchost`), which is what `RelevantProcessNames` passes.
- `spanky_try_read_ntfs_trim_state` no longer treats an absent override as unmeasurable. `NtfsDisableDeleteNotify` is an administrator **override**, not the setting itself: Microsoft documents NTFS trim as enabled by default, and the value does not exist on this machine at all (`Control\FileSystem` has 45 value names, none matching `*DeleteNotify*`). The reader answered "no verdict", so `ReadTrimState` fell back to the 24-hour machine-stable cache and, once that aged out, the state-accuracy audit failed with `storage.trim: Stav TRIM není dostupný z NativeCore` and the release gate aborted. An absent value now means **enabled** (a key that cannot be opened, a wrong type or an out-of-range number still means no verdict, and a present value always wins). Verified against the independent Microsoft tool: `fsutil behavior query DisableDeleteNotify` reports `NTFS = 0 (Allows TRIM operations to be sent to the storage device)` and the export answers `enabled=1`.
- No new UI surface, no diagnostic panel, no new test files: two modules, two exports, two bridge readers, four call sites. Nothing is written — no registry value, service, driver or power setting is modified, and every mutating path stays where it was.

## 17.42.0

- The Cleaner no longer pays two extra metadata round trips per file. `StartupAndSystemServices.DirectorySize` enumerated a tree and then called `File.GetAttributes` per entry to test for a reparse point and `new FileInfo(path).Length` to read the size — both of which `FindNextFileW` had already handed back in the directory record, and every path was materialised as a managed `string` on the way. New module `dir_walk` answers files, bytes, directories, skipped reparse points, errors and depth-limit in a single enumeration pass with an explicit stack, and the new export `spanky_get_directory_usage_utf8(root, cancel, buffer, capacity)` returns those six cells as one UTF-8 row. Product-level A/B on the same Release configuration: `--catalog-audit-smoke` **40,22 s → 2,81 s** (−93 %), and the whole full-test gate dropped from 121,68 s to 101,15 s.
- Long cache paths are the reason the walk takes the extended prefix. `\\?\` disables path parsing, which is what lets deep `%LOCALAPPDATA%` trees survive past `MAX_PATH`, so the argument is normalised first: `/` becomes `\`, trailing separators are trimmed, forward slashes and wildcards are rejected, and only a rooted path (drive or UNC) is accepted. A directory whose *root* is a reparse point reports all-zero, matching the managed traversal that refuses to follow it. Depth stops at 128 and the row is then marked `depth_limited`, which `TryGetDirectoryUsage` treats as no verdict rather than as an undercount; a cancelled walk likewise returns `-1` so the caller runs its own traversal and keeps reporting cancellation. Against `os.scandir` plus `os.stat` as an oracle the shipped binary is exact on every root checked, including `%TEMP%`: **145 479 files, 24 486 directories, 22 249,7 MB, 34 reparse points skipped**, native pass 2 398,57 ms against 269 965 managed metadata calls.
- Only the size scan changed; deletion still needs the paths. `GetSizeAsync` and `DirectorySize` take the native answer when it arrives, and `ClearVerifiedAsync` keeps `EnumerateTreeNoReparse` because it must know *which* files to delete. The managed traversal stays behind the native call as the fallback, so against an older installed DLL the Cleaner behaves exactly as before. Runtime ABI is now `0x000D2100` while `RuntimePolicyAbi` stays `0x000D1900`, and the new import degrades through `EntryPointNotFoundException`.
- No new UI surface, no diagnostic panel, no new test files: one module, one export, one bridge reader, one call site. No registry, service, driver or network state is touched, and no file is deleted that the previous build would have left alone.

## 17.41.0

- Reading the active power scheme no longer rebuilds the whole snapshot. `NativeCore.GetActivePowerSchemeName()` went through `PowerGetActiveScheme` into a `Guid`, then `PowerReadFriendlyName` twice (size, value), `LocalFree` and a `byte[]` copy — five managed transitions per overview build, which the production `OVERVIEW_SNAPSHOT_PHASE` log showed as `powerMs=3..4`. New export `spanky_get_active_power_scheme_name_utf8(buffer, capacity)` does the sizing read, the value read, the trim and the tab/newline rejection inside one native call and returns the name as one UTF-8 row, so the bridge is a single P/Invoke; the managed chain stays behind it unchanged as the fallback. Measured over the gate run the phase now reports `powerMs=1` in 32 of 34 samples.
- Per-service registry reads moved to one native call as well. `ServiceSafetyService.ReadStartType`, and the driver snapshot, Windows-owned-service and service-start readers in `AiSystemResourceManagerService.Catalog.cs`, each opened `HKLM\SYSTEM\CurrentControlSet\Services\<name>` through `Microsoft.Win32.Registry` and issued one `RegistryKey`/`RegistryValue` round trip per field, so a single classification pass cost several key opens for the same service. New export `spanky_read_service_registry_utf8(service, fields, buffer, capacity)` opens the service key once and emits one six-column row (`name`, `ImagePath`, `Type`, `Start`, `Enum\Count`, `Parameters\ServiceDll`) for the fields the caller asked for, with `Enum` and `Parameters` read as two independent subkey blocks. Over 220 services the native path measures 7,09 ms against 9,26 ms for the equivalent managed reads.
- The name argument is a validated value contract, not a trust boundary. Rejecting `-1` covers a null, empty, all-dots, trailing-space, over-255-unit or control-character name plus the Windows reserved separator and wildcard characters, so no caller can reach `RegOpenKeyExW` with a traversal or glob pattern. Two defects in the first cut were caught by an independent probe rather than by the app: a `unit <= 0x20` guard rejected 235 legal service names containing a space (`Steam Client Service`, `MSDTC Bridge 3.0.0.0`), and selecting `Enum` and `Parameters` from one `if`/`else` never read `ServiceDll`. Against `winreg` as an oracle the shipped binary now reports `PARITY checked=783 mismatch=0`.
- Presence and absence stay distinguishable, and no policy moved into native code. A cell is `-` when the value is missing, `~` when it exists but is empty, and `^`-escaped when a real value starts with a sigil, so a caller cannot read "no ImagePath" as "empty ImagePath"; numeric cells are `-` or decimal. `TryReadServiceRegistry` re-checks the row (one newline, six cells, name echoed back, an unrequested field silent and a requested one answered) and every caller accepts a native row only when the fields it needs actually answered, otherwise it falls through to the untouched managed read. Kernel-driver path admission and start-value normalization remain managed decisions. Runtime ABI is now `0x000D2000` while `RuntimePolicyAbi` stays `0x000D1900`, so against an older installed DLL both new imports raise `EntryPointNotFoundException`, degrade to `null` and take the managed path.
- No new UI surface, no diagnostic panel, no new test files: two exports, two bridge readers and five existing call sites. The four `SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`, `SUB_SLEEP STANDBYIDLE` and `SUB_SLEEP HIBERNATEIDLE` `Never` settings are untouched and the guard smoke still reports `criticalNever=4`.

## 17.40.0

- `GetGpuNameFast()` no longer enumerates every device on the machine to find one. The production `performance` log showed `OVERVIEW_SNAPSHOT_PHASE` spending 114–168 ms of its 145–176 ms total on `gpuMs`, because the GPU name came from `spanky_get_driver_inventory_utf8`, which walks all 201 present devices and reads up to ten registry properties per device just so the caller can take the first `Display` row. New export `spanky_get_device_inventory_utf8(class, buffer, capacity)` pushes the class filter down into `SetupDiGetClassDevsW`, so the filtered walk never visits the other classes and the rows it does emit are byte-identical to the unfiltered inventory (`mismatch=0` in the parity probe). Measured inside one build, so no build-to-build noise: full inventory **127,86 / 136,07 / 154,35 ms**, `Display` **2,55–4,57 ms**, `DiskDrive` **3,29–4,87 ms**. `GpuDriverService.DetectPrimaryGpuAsync` and the disk-driver map in `NativeSystemProbeService` use the same filter for the same reason.
- The filtered export is additive and fails towards the old behaviour, not towards an empty answer. Runtime ABI is now `0x000D1F00` while `RuntimePolicyAbi` stays `0x000D1900`: against an older installed `Spanky.NativeCore.dll` the new import throws `EntryPointNotFoundException`, which `RustNativeCore` catches and turns into `null`, and every caller falls back to the full inventory. Both `SetupDiClassGuidsFromNameW` guards are load-bearing — an unknown class name does **not** return an error, it succeeds with `required = 0` and leaves a zeroed GUID behind, so without the `required == 0 || guid == zeroed` check a typo in a class name would look like "this class exists and has no devices" instead of "no verdict" (`-1`). Contract answers on this machine: `NoSuchClass=-1`, `Display=158`, `DiskDrive=775`, `Bluetooth=157`, `Volume=1240`, short buffer `-159` (the required capacity).
- The `class` parameter is documented and implemented as a value contract rather than a pointer contract, because a C# `null` string never arrives as `NULL` through P/Invoke — the marshaller sends a pointer to an empty UTF-16 string, and the previous bounded-scan rejection of length `0` made "no class" unreachable and returned `-1` for what the callers legitimately use as the unfiltered form. `NULL` and empty now both mean the full inventory, and only an over-long class name (`> 63` UTF-16 units) is refused.
- Two per-device allocation patterns in the SetupAPI helpers are gone. The property reader became `property_into(set, data, property, buffer)` with one `Vec<u16>` the caller hoists out of the device loop, instead of a fresh `vec![0u16; 2048]` for every property of every device; `driver_registry_string` now issues one `RegQueryValueExW` and only re-calls to size the buffer when that first call fails, instead of always asking twice. The allocating wrapper that used to sit in front of `property_into` had no remaining callers and was deleted, because the batch ships with `cargo clippy --release --all-targets -- -D warnings` clean. The same hoisted-scratch shape was applied to `enumerate_devices()` and the Bluetooth Intel-Radio walk.
- No new UI surface, no diagnostic panel, no new test files: the change is one export, one shared parse helper in the bridge, and three existing call sites.

## 17.39.0

- Every UTF-8 snapshot read in `RustNativeCore` now takes a single native call. The `spanky_*_utf8` exports build the whole payload before they look at the caller's buffer, so the previous "ask for the size with a null buffer, allocate, read again" pattern ran the underlying enumeration twice — `emit_cim_rows` returns the size only after walking every device, service, driver or volume. `TryReadUtf8Snapshot` replaces that at all 24 snapshot sites plus `ReadCimRows`: it offers the size remembered from an earlier read, and only a payload that outgrows the guess costs a second call. The hint only ever grows, because a shrunk guess would make another consumer of the same export pay for the rerun. Measured in one build, toggling nothing but `_presentDevicesHint` and the growth line so both shapes ran in the same process: the device snapshot read went from **223,41 ms to 109,07–116,65 ms** (three runs after the change, median 114,39 ms) while the managed `Setupapi` loop it replaces stayed at 112–131 ms, so the native reader is now genuinely the cheaper answer instead of merely the more convenient one. The five registry reads behind `spanky_get_system_identity_utf8` stay probe-driven on purpose: the payload is a few hundred bytes, so a rerun would cost less than the memory the hint would pin.
- Two exports could not report a too-small buffer truthfully, which the single-pass reads above now depend on. `spanky_try_read_smbios_memory_inventory_utf8` answered `0`, i.e. exactly what an empty inventory looks like, so a short buffer would have been accepted as "this machine has no RAM records"; `spanky_get_service_dependents_status_utf8` answered `-1`, which the caller can only read as "no verdict". Both now return the required capacity as a negative value like the rest of the family, and the SMBIOS caller returns `null` rather than an empty list, so an unavailable snapshot keeps falling back to the managed enumeration. Verified against every converted export: `fixed_volume`, `physical_disk`, `network_adapter`, `process_snapshot`, `named_process_*`, `mtu_adapter`, `present_devices`, `pnp_coverage`, `driver_inventory`, `disconnected_usb_hid`, the two `read_scm_*` snapshots, `power_scheme` and `emit_cim_rows` all already reported an exact `-len`, and the ones that append a NUL report `len + 1`, so a buffer sized from the answer is never one byte short.
- The three read-only service queries reuse one process-wide SCM connect handle. `spanky_query_service_state`, `spanky_query_service_start_type` and `read_service_dependents_status_utf8` each opened and closed `OpenSCManagerW` per call, and the connect handle costs more than the query that follows it; every read still opens its own service and asks the SCM live, so nothing is cached that could go stale. A handle the SCM rejects with `ERROR_INVALID_HANDLE` is dropped and the call reconnects once, any other error stays the service's own verdict, and `spanky_change_service_start_type` deliberately keeps opening its own handle so a mutation is never issued through a shared one. Measured honestly: `rustServiceUs` for 500 `EventLog` start-type reads is 248–279 µs against 231–290 µs before, so the smoke cannot resolve the saving — `OpenServiceW` plus `QueryServiceConfigW` dominates it. The syscall is gone, the win is inside the noise, and neither number is presented as a speed-up.
- `HardwareTelemetryBridgeService.RegistrationMatchesExpected` reads the registration file once per two-second tick instead of twice. The old guard called `File.Exists` and then `File.ReadAllText`, two syscalls on a path the same process wrote, and `File.Exists` could not influence the answer: the read already covers a missing or unreadable file with the `catch` that returns `true`. A newly registered bridge still replaces this process on the next tick.
- `TryGetActivePowerScheme` stopped decoding the same UTF-8 payload twice and stopped accepting a snapshot with more than one scheme row. The export returns the active scheme name, so `Encoding.UTF8.GetString` ran once to count newlines and again to read them; it now decodes once and rejects `result.Count(static x => x.Item2) != 1` instead of trusting the first row of a malformed answer.
- Verified and deliberately **not** changed: `cim_read::net_adapter_cim_tsv` does issue three WQL queries per adapter, but they already share one `ConnectServer` and one COM apartment, the caller reads a single cached adapter through `NativeSystemProbeService`, so a bulk export would widen the ABI for an answer nobody polls. The managed `PS_MMAgent` WMI path left in place is the `Enable`/`Disable` mutation only — the state read is native since `TryGetMemoryCompressionState`. `AnalyzeFixedDrivesAsync` and `RetrimFixedDrivesAsync` already enumerate through `RustNativeCore.TryGetFixedDriveRoots`, and the managed `NativeCore.GetPresentDevices` loop stays because the perf smoke is its only caller and it is the comparison baseline. No new UI, no new diagnostic surface, no new test cases.

## 17.38.0

- `FanProfileService.Save` no longer holds `ProfileCacheGate` across the durable write. The write waits up to five seconds on the cross-process `Mutex` that coordinates the profile replace with RuntimeHost, and `Load` takes the same gate, so a fan-slider commit could freeze every profile read in the window for the length of that wait. The OS mutex is what actually serialises the replace, so the gate now covers only the three cache fields and the file write happens outside it — the invalidation still happens after the write succeeded, which is the ordering the cross-process edit-safety check depends on.
- `GpuNvapiUsageService.TryReadTemperature` retires a stale device handle instead of polling it forever. `TryRead` already dropped the native session after three consecutive refusals and let the 60 s cooldown re-probe, but the temperature path counted nothing, so a handle invalidated by a driver reload or GPU power transition kept answering `null` for the rest of the session whenever the overview poll was the only NVAPI consumer — which is precisely when the adaptive utilisation sampler is not running. A successful read now clears the shared counter as well; the recovery is bounded by the same cooldown, and the 6…149 °C plausibility band is unchanged.
- `AiSystemResourceManagerService.IsWindowsOwnedServiceEntry` no longer caches an exception as a verdict. A transient failure to read `HKLM\SYSTEM\CurrentControlSet\Services\<name>` stored `owned = false` for the whole ten-minute probe TTL, and the caller reads a negative as "not a confirmed Windows component" — it blocks the service and withholds recovery with the Czech message `není potvrzená Windows/System32 komponenta` for a component that is genuinely System32. The refusal path now returns without storing, so the next call re-reads; the admission rules themselves, including the `Parameters\ServiceDll` read-back, are untouched.
- `PowerPlanGuardService.IsExpectedGuardScriptContent` compares against two cached byte arrays. The guard script is a compile-time literal, but the check rebuilt the string, rewrote its line endings and encoded it to UTF-8 twice on every call, and `EnsureGuardScriptOnDiskMayBeRun` runs several times per `EnsureAsync` plus once per scheduled run inside the COM callback. LF and CRLF remain the only accepted encodings, a BOM, a prefix, an appended command or a changed parameter is still refused, and `GuardScriptMaxBytes` is unchanged.
- The documented ABI contract of `spanky_wmi_events_start` was wrong: it described `-2` as "a subscription is already active", while `-2` is the refusal to reach the namespace and `BUSY` is `-4`. The exported values, the C# mapping and the logging are unchanged — every non-zero value already means "nothing is running, use your own watcher" — but the comment would have sent the next investigation of a `-2` in the wrong direction.
- Measured and deliberately **not** changed: `LianLiSlInfinityService.Detect()` has no cache, but it is native-first since 17.34.0 (1.0 ms) and the watchdog cadence is `FanWatchdogLoopPolicy.PollInterval` = 15 s, so memoising the path would only make a physically unplugged controller appear present for longer. No new UI, no new diagnostic surface, no new test cases.

## 17.37.0

- The file-metadata probe behind every cached profile read now belongs to NativeCore. The new `file_meta.rs` module opens the path once with `GENERIC_READ`, `FILE_SHARE_READ | WRITE | DELETE` and `OPEN_EXISTING`, reads size, both timestamps and the physical file index from a single `GetFileInformationByHandle` and closes the handle, so `ReusableFileMetadata` no longer pays a `FileInfo` stat plus a separate open for the same answer. Measured in one process over 400 iterations of the identity-tracked path: 11 ms native against 23 ms managed and 40 B against 67 200 B allocated.
- Parity was proven side by side in one host over seven shapes — a normal file, an empty file, a non-ASCII path, a hidden file, a file held open by another process with `FileShare.None`, a missing path and a directory — and every reported field matched exactly, tick for tick: `FILEMETA_MISMATCH=0`. A refused open is deliberately not an existence verdict, so the locked file answers stage `-1` with `ERROR_SHARING_VIOLATION` and the directory `-1` with `ERROR_ACCESS_DENIED`; both fall through to the unchanged managed stat, which is what previously decided they were present.
- Raised the native runtime policy ABI to `0x000D1E00` for the added `spanky_get_file_metadata` export; an older DLL is refused rather than silently downgraded, and the managed probe stays compiled in as the fallback.
- The output tail of `UnelevatedProcessRunner` no longer re-reads the whole log on every 180 ms poll. The previous loop called `File.ReadAllText`, split the accumulated text and counted how many lines it had already emitted, so a child process printing N lines cost O(N²) bytes read and parsed. `whoami /groups` alone now reads 303 bytes where the old path read 4 580, and a longer run 80 against 541. The reader follows the growing file from its previous end through a persistent `LogTail` and emits each line once.
- A reusable `StreamReader` is not usable there, and the first attempt at this fix proved it: `ReadBlock` flushes its decoder at end-of-stream, so a UTF-8 sequence the child had not finished writing became permanent U+FFFD. The tail therefore reads raw bytes and keeps one `Decoder` for the whole run with `flush: false`, leaving an incomplete sequence inside the decoder until its rest arrives, and strips the same UTF-8 preamble `StreamReader` used to swallow. Line boundaries hold a trailing lone `\r` back until the next read decides whether it was half of a CRLF, so the emitted sequence is what one whole-file split would have produced.
- The rewrite was fuzzed rather than asserted: 24 deterministic rounds write random 1..37-byte chunks of mixed `\r\n`, `\n`, lone `\r`, Czech diacritics and a four-byte emoji, with and without a dangling carriage return, while the old and new algorithms read the two identical files concurrently. Both sides produced the same lines and the same joined text in every round, `TAIL_FUZZ_FAILURES=0` — after that same fuzz had caught the decoder corruption above at 20 failures out of 24.
- A GPU PDH provider that rejects its counter is now given a cooldown instead of permanent dismissal. `GpuPdhUsageService` disabled itself for the rest of the session on the first failed `PdhOpenQueryW`/`PdhAddEnglishCounterW`, so a counter taken away only while the display driver reloaded never came back; the same retry-after-60 s state `DiskPdhUsageService` already used applies, is cleared by `Dispose`, and the size probe now also refuses a buffer length that would truncate through `int`.
- `LianLiSlInfinityService` treated only `INVALID_HANDLE_VALUE` as a failed device-dir open. `SetupDiGetClassDevs` can also hand back `NULL`, which previously reached the interface enumerator as a usable handle, so both are now rejected.
- Removed `NativeClipboardService`. Nothing in the application called it — the live clipboard path is `ContextMenuNativeActions.CopyUnicode` — and it carried six unreachable P/Invokes plus a retry loop whose `Thread.Sleep` sat outside its own `try/finally`, so an exception between attempts leaked the clipboard open. Also dropped the unused `ForegroundProcessProbe.GetName` and the `System.Collections.Generic` import left behind by it, plus two stale comments pointing at code that no longer exists.

## 17.36.0

- Authenticode now belongs to NativeCore. The new `authenticode.rs` module loads `wintrust.dll` and `crypt32.dll` restricted to `System32`, resolves `WinVerifyTrust`, the three `WTHelper*` readers and `CertGetNameStringW` by name, and owns both verification shapes the application uses: `spanky_authenticode_verify` for the whole-chain signature check that also returns the signer display name, and `spanky_probe_file_signed` for the cheaper presence probe with `WTD_SAFER_FLAG` and no revocation check. The managed side no longer marshals `WINTRUST_DATA` or `WINTRUST_FILE_INFO` on the preferred path.
- Parity was measured side by side in one process over eight targets — `explorer.exe`, `kernel32.dll`, `wintrust.dll`, a byte-identical copy of it, a copy with one flipped byte, an unsigned text file, a missing path and this build's own executable — and every one of them answered identically: `Microsoft Windows` for the signed set, `0x80096010` (TRUST_E_BAD_DIGEST) for the tampered copy, `0x800B0003` for the file with no Authenticode provider, `0x800B0100` for the unsigned executable, and the same raw completion code in the refusal stage. `VERIFY_MISMATCH=0`. Best-of-five timings stay within measurement noise on both sides (4.43 ms managed against 4.18 ms native for `kernel32.dll`), which is expected because the cost is the OS chain and revocation work, not the interop, so no speed-up is claimed here — only the removal of the managed marshalling.
- `AuthenticodeVerifier.TryVerify` and `NativeSystemProbeService.VerifyAuthenticode` prefer the native answer and keep their existing P/Invoke implementation compiled in as the fallback. A native stage of `-1`, `-2` or `-5` means no verdict was reached, so a missing export, an absent DLL or an over-long signer name falls through to the managed check instead of turning a signed file into an unsigned one; stages `-3` and `-4` are the OS answer and carry the same Czech detail text as before.
- The signer-fragment comparison deliberately stayed managed: `StringComparison.OrdinalIgnoreCase` is what the Spotify installer check has always used, and a Rust case fold would not be the same predicate. Every user-visible string is byte-identical, and `AUTHENTICODE_NATIVE_SMOKE_OK signer=Microsoft Windows` plus the built-in refusal assertion passed in an elevated run.
- `WinVerifyTrust` rejects both structures by `cbStruct`, so the Rust layouts are pinned at compile time to 32, 80 and 16 bytes and the verification context is closed before the signer name is examined, leaving no `hWVTStateData` behind on any outcome.
- Raised the native runtime policy ABI to `0x000D1D00` for the added `spanky_authenticode_verify` and `spanky_probe_file_signed` exports; an older DLL is refused rather than silently downgraded.

## 17.35.0

- The PnP hardware-change subscription now runs in NativeCore: `spanky_wmi_events_start`, `spanky_wmi_events_stop` and `spanky_wmi_events_last_status` register one process-wide `IWbemObjectSink` implemented in Rust, so an arriving event costs one atomic counter and one callback instead of a managed `ManagementBaseObject`. Delivery was proven end to end on a query that fires on its own: in the same six-second window the native sink took 6, 7 and 6 indications where the managed watcher took 6, 6 and 6, with first indications 1–521 ms against 477–102 ms. The registration of the production query `SELECT * FROM Win32_DeviceChangeEvent` measured 4.4–45.8 ms native against 10.1–11.7 ms managed, and the probe re-subscribed after closing a live subscription, so stop and start again is exercised, not assumed.
- Measured here and the reason for the API this module calls: `ExecQueryAsync` answers `WBEM_E_INVALID_QUERY` (0x80041017) for an event query that carries a `WITHIN` interval — the very query the managed watcher registers without complaint — while `ExecNotificationQueryAsync` accepts it and keeps delivering until cancelled. That call has no terminating condition and never reports a completion status, so the port no longer waits for a provider confirmation: the acceptance of the call is the answer, and the worst case at startup is the call itself rather than a five-second wait.
- No property of an event object is read anywhere in the subscription, so no `VARIANT`, `BSTR` element or `IWbemClassObject` handle crosses the boundary, and a late indication from a WMI worker thread is made inert by an armed flag cleared before the references go. Because WMI can keep its own reference to the sink, the managed trampoline delegate is rooted for the whole process lifetime and only its handler is swapped.
- Fail-closed as everywhere else in the native layer: any value other than `0` leaves no subscription and no reference behind, `HardwareChangeMonitorService` then keeps its existing `ManagementEventWatcher`, and the refusal code plus the raw WMI status go to the existing `hardware` log so a permanent fallback is still explainable. The invalidated caches, the debounce and both Czech-visible behaviours are untouched.
- Raised the native runtime policy ABI to `0x000D1C00` for the added `spanky_wmi_events_start`, `spanky_wmi_events_stop` and `spanky_wmi_events_last_status` exports; an older DLL is refused rather than silently downgraded, and the managed watcher stays compiled in as the fallback.

## 17.34.0

- The Lian Li SL-Infinity controller is now found by NativeCore, which enumerates the HID device interfaces, opens each with metadata-only access and keeps the first path whose vendor/product pair and report sizes match. Measured on this machine the two sides return the byte-identical interface path, with 1.0 ms native against 2.0 ms managed over five rounds; `Detect()` is what the fan watchdog, tray icon and profile save all call, so this is the read they now share.
- The four-channel tachometer read is one native transaction on the handle the caller already owns: the `E0 50` feature-report query, the driver's 20 ms window and the input report with four big-endian RPM words. It measured `0,1575,1560,0` on both sides with a maximum per-channel difference of 0 (25.0 ms native against 32.2 ms managed). The native side reports which stage refused, so a driver that stops answering still produces exactly the same Czech error text as before, and no fan speed, colour or mode is written by this path.
- GPU utilization and core temperature now come from NativeCore, which loads `nvml.dll` restricted to `System32` and owns the probe cooldown, the cached device handle and the recovery that drops a handle the driver stopped answering on. Measured against the managed driver calls on this machine: 24 % and 42 °C identical on both sides, 23.9 ms native against 55.0 ms managed. A machine without the optional NVIDIA provider keeps the existing PDH reading and gets no fabricated value.
- The managed `System.Management`-free fallbacks stay compiled in for every one of these reads, so a build whose NativeCore lacks the new exports behaves exactly as it did before instead of failing.
- Raised the native runtime policy ABI to `0x000D1B00` for the added `spanky_lianli_read_fan_rpms`, `spanky_read_nvml_utilization`, `spanky_read_nvml_temperature` and `spanky_shutdown_nvml` exports, and completed the safety documentation and struct initialization of the existing HID discovery export, so an older NativeCore DLL fails closed instead of serving them.

## 17.33.0

- The advanced driver property set is read from NativeCore now, so the panel and every read-back ask the native side for the adapter's whole `MSFT_NetAdapterAdvancedPropertySettingData` table instead of issuing a managed WMI enumeration. The instance path, display name, display value, registry keyword and the three value lists arrive byte-identical: measured on this machine 28 rows on both sides with no differing cell (20 ms native against 24 ms managed). A driver that publishes no advanced properties is still reported as an empty set, and a read the provider refused is reported as a failure instead of as "the driver has nothing".
- The mutating paths now identify the adapter through the same native answer: the route-selected adapter is used only while its native link state says it is up, which is what the previous `MediaConnectState=1` CIM filter guaranteed, and its description comes from the existing NativeCore adapter snapshot. A refused or missing native answer counts as not connected, so no write runs against an adapter the application cannot see.
- Verified that the instance path NativeCore returns is the one the driver write needs: rebuilding a managed instance from it and reading it back yields the same display name and registry keyword, so the `Set-NetAdapterAdvancedProperty` transaction and its rollback are unchanged.
- The native row reader now treats the exports' own `-1` as "this read cannot be trusted" rather than as a length request, so a refused read costs one query instead of two, and the buffer is sized for the largest answer this application asks for.
- Removed the dead first-row WMI helper that only the replaced managed enumeration used.
- Raised the native runtime policy ABI to `0x000D1900` for the added `spanky_get_nic_advanced_properties_utf8` export, so an older NativeCore DLL fails closed instead of serving it.

## 17.32.0

- The four remaining NIC reads now ask NativeCore instead of `System.Management`: the link wait after an adapter restart, and the RSS, RSC and Selective Suspend capability states. All of them are pure reads, so a provider that refuses an answer is still reported as `Detection error`, a class with no row as `Unsupported`, and only a value the provider actually returns is shown as enabled or disabled.
- The three capability states come from one native row (`MediaConnectState`, `RSS`, `RSC IPv4`, `RSC IPv6`, `Selective Suspend`) that is shared for two seconds and dropped by every mutation, which is what keeps the panel cost at one round trip instead of three. The link wait uses its own single-property export because it polls every 400 ms and must not pay for the three classes it does not read.
- The disabled-binding enumeration (`ms_tcpip6` and `ms_pacer`) is native too, with the query fixed inside the module; the mutating `Enable`/`Disable` repair path is unchanged and still the only code that invokes those methods. Its read-only smoke now checks the returned rows stay inside those two components instead of comparing two managed enumerations.
- Fixed a real cost that the measurement exposed, not a regression from this batch: the two-step text readers asked for the length first, which ran the whole CIM enumeration twice. They now fill a 4 KB buffer in one call and only fall back to an exact second round when an answer really is larger. Measured in a fresh elevated process against the managed code this replaced - adapter row 45-46 ms against 40-41 ms for four queries, link-state poll 12 ms against 10 ms, disabled bindings 71 ms against 59-69 ms - with identical decoded values on both sides (`1 -2 -2 -2 2` for this machine's adapter, no disabled bindings, memory compression `1` against `True`).
- Raised the native runtime policy ABI to `0x000D1800` for the added `spanky_get_nic_link_settings_utf8`, `spanky_get_nic_media_connect_state` and `spanky_get_disabled_bindings_utf8` exports, so an older NativeCore DLL fails closed instead of serving them.

## 17.31.0

- Memory Compression is now read from NativeCore, which invokes the static `Get` method of the `PS_MMAgent` class through the raw `IWbemServices` COM API instead of `System.Management`. An envelope without the `MemoryCompression` property stays unresolved - it is never presented as disabled - and the on/off switch itself is still changed only through the existing privileged path.
- The capability probe that asks whether a CIM namespace answers also runs in NativeCore. Only the four namespaces this application uses are accepted; any other name is reported as unknown, so the probe cannot be turned into a generic CIM scan, and an unknown answer keeps the previous "not available" behaviour.
- Fixed a real defect that the port exposed: a XAML/WinRT host process already installs a COM process blanket without impersonation, so every provider call came back `WBEM_E_ACCESS_DENIED` even though the connection opened. NativeCore now sets the impersonation level on the CIM proxy itself. In this build the memory-compression audit changed from `failed=1` to `failed=0` in the same elevated smoke run; the adapter, feature and restore-point reads connect through the same helper, so they were subject to the same refusal.
- Parity was measured against `System.Management` in a fresh process: enabled state `1` against `True`, namespaces `root\cimv2`, `root\default`, `root\StandardCimv2` and `root\Microsoft\Windows\PS_MMAgent` available on both sides, and a nonexistent namespace rejected by both. Without elevation both the native and the managed read refuse the same access-denied answer.
- Raised the native runtime policy ABI to `0x000D1700` for the added `spanky_get_memory_compression_state` and `spanky_is_cim_namespace_available` exports, so an older NativeCore DLL fails closed instead of serving them.

## 17.30.0

- The disk health summary now reads the physical-disk inventory from NativeCore instead of issuing a second managed WMI query, so it reports the same model, status and capacity as the storage pages. Measured on this machine: 14 ms for the native snapshot against 120 ms for the WMI round trip, four disks in both cases.
- The Windows feature snapshot and the recent-restore-point check now read `Win32_OptionalFeature` and the `root\default` `SystemRestore` class through NativeCore's raw `IWbemServices` COM API instead of `System.Management`. Both queries are fixed inside the native module - no caller can widen them - each property that a provider refuses to hand over stays unresolved rather than being reported as disabled, and restore-point timestamps are reduced to a single UTC instant so the freshness test no longer depends on the local clock. That offset handling was checked against `ManagementDateTimeConverter` on `+060`, `+120`, `-420` and `+000` samples and agrees at second resolution, and the live restore point on this machine matched the managed ground truth byte-for-byte in its description.
- The unused managed WMI storage and feature scopes, the orphaned conversion helper and the redundant `System.Management` imports were removed. Nothing here writes to a feature, a restore point or any other Windows configuration; the restore-point creation path stays on its existing managed privileged call.
- Raised the native runtime policy ABI to `0x000D1600` for the added `spanky_get_system_restore_records_utf8` and `spanky_get_optional_feature_states_utf8` exports, so an older NativeCore DLL fails closed instead of serving them.

## 17.29.0

- Moved the optional adapter CIM enrichment (full duplex, RSS state and receive queues, RSC IPv4) out of the managed WMI helper into NativeCore, which now queries `root\StandardCimv2` through the raw `IWbemServices` COM API.
- The native read reports each property as unknown separately, so an unreadable property keeps its previous value instead of being presented as `false`; nothing is written to the adapter, its driver or the live power or network configuration.
- Raised the native runtime policy ABI to `0x000D1500` for the added `spanky_get_net_adapter_cim_utf8` export.

## 17.28.0

- Removed the BIOS readout entirely, on the user's explicit instruction: the firmware dialog no longer reads or shows BIOS vendor, version, release date or UEFI/Legacy mode, and the entry is now titled RAM / ReBAR.
- Deleted the corresponding native surface (`spanky_try_read_smbios_bios_utf8`, `spanky_try_read_firmware_type`) together with its managed wrappers; raw SMBIOS memory records are untouched.
- Raised the native runtime policy ABI to `0x000D1400`, so an older NativeCore DLL fails closed instead of serving removed exports.

## 17.27.0

- Fixed the NativeCore physical-disk inventory, which returned no rows on Windows 10.0.26300: the SetupAPI interface detail is now read without a device-info buffer, the `\\?\` path offset is validated before use, the disk handle falls back to attribute-only access when read access is denied, the model is taken from `ProductIdOffset`, and the PnP devnode is located from the parsed instance id for status read-back. Enumeration position and zero size stand in for privileged values so a non-elevated agent still reports every disk with name, bus, status and temperature.
- Storage temperature reads now go through the persistent/stale cache path instead of being overwritten from the disk snapshot, keeping repeated probes bounded.
- Removed automatic process-priority writes and their configuration UI; existing third-party ownership journals drain without leaving scheduled work.
- The overview cached-wrapper smoke measures a settled window while asserting task identity in both windows, so one-time runtime charges can no longer be mistaken for per-request allocations.

## 17.26.0

- Removed the dedicated Programs / Launchers section, its left-navigation entry, updater/detection UI and launcher-specific source paths.
- Continued the NativeCore migration across read-only system, hardware, process, service, storage and network inventory paths, preserving fail-closed behavior where specified and keeping privileged mutations separate.
- Hardened AI/runtime evidence, device inventory, and user feature-profile handling.
- Updated development and release validation workflows.

## 17.24.0

- Expanded NativeCore Windows integrations for system, process, service and hardware measurements, retaining managed fallbacks.
- Updated AI performance evidence processing and RuntimeHost native integration.

## 17.23.0

- Development cycle for the incremental NativeCore migration; release remains pending the strict verification gate.

## 17.22.0

- Opened the next development cycle after the 17.21.0 release; no user-facing changes are included yet and this section tracks the upcoming work.

## 17.21.0

- Debloater: the manual app-selection dialog now has the same text search as the Debloater page. It matches name, publisher and reason and ignores diacritics, so "media" finds "Média".
- `--debloat-dialog-filter-smoke` now also verifies search narrowing, diacritics folding and restoration of every row; removal safety paths, restore points and operation journals are unchanged.
- When a removal ends unverified, the progress dialog offers "Obnovit seznam" so the app list can be refreshed on the spot instead of closing the dialog and navigating away.

## 17.20.0

- Internal code-quality release: every source file above 800 lines was split into partials (including the installer) without changing behaviour.
- Duplicated popup chrome, AI trial bookkeeping, task-scheduler COM sessions, PDH interop, dialog close handling and tweak rollback flows now have one shared implementation; the duplication audit dropped from 105 to 6 blocks.
- Removed obsolete one-off release scripts, unused bundled voice/benchmark leftovers and 246 legacy test sources outside the compiled allowlist; the compiled test suite is unchanged.
- Project audit tooling, test projects and the graphics tooling lockfile are now tracked, so a fresh clone can run the same guards and builds.
- No changes to tray feedback, Defender behaviour, restore-point rules, the four AC `Never` power-plan values or any release gate; 116/116 CoreTests and 43/43 QualityTests pass.

## 17.19.0

- Fixed the Overview changelog verification so it checks the actual newest release notes instead of one fixed historical version; all four visible rows must now match the bundled changelog.
- No changes to tray feedback, Defender protection status, restore-point rules or any release gate.

## 17.18.0

- Hardened the tray feedback popup check: the smoke now proves the popup itself never owns the foreground window instead of comparing unrelated desktop focus changes.
- Action feedback, Defender protection status, restore-point rules and all release gates are unchanged.

## 17.17.0

- Every action result now appears as a compact dark Windows 11 tray popup in the bottom-right corner instead of the inline green/grey bar at the top of the page; it never steals focus, stays out of Alt+Tab and closes itself after a few seconds.
- Simplified the Defender page to one protection-status card (real-time, cloud, Network Protection, SmartScreen, firewall) with advanced modules and destructive actions collapsed and one Windows Security button.
- Fixed Defender safety and state bugs: disabling stops when no restore point can be created, disable and restore failures surface in the popup and refresh the page, and no extra modal is left behind after an action.
- Defender page caching now compares Tamper Protection state and read-back revision before reattaching, so status rows and actions can never show stale values.
- Kept restore-point checks, read-back verification, the four AC `Never` power-plan values and all existing release gates unchanged.

## 17.16.0

- Reworked the Debloater into one direct checklist: tick the apps you want to remove, with recommended apps preselected and a clear “Odebrat vybrané” action.
- Removed the confusing keep-first dialog and dashboard metric cards; added Recommended / All / Selected filters, search, protected-app rows, and a selection summary.
- Kept the restore-point check, advanced-package confirmation, per-app progress, and persisted keep exceptions.

## 17.15.0

- Marked animated cursor packs in green and sorted fully animated packs to the top of the inline cursor page (Glass Glow, Bibata Bee, Bibata Zebra, Rainbow Modern and Rainbow Original).
- Added a short on-page hint so animated and vivid packs are easy to find without opening any popup.
- Added five MIT cursor packs from GitHub: Vision Black, Nailong, Clawd Pixel and OpenZone Black/White; the inline library now has 22 packs.

## 17.14.0

- Moved the Bibata cursor library directly onto the Cursor page with previews and per-pack Apply buttons; the selection popup is no longer used.
- Fixed cursor application on current Windows builds by refreshing the scheme without the failing profile-write flag.
- Added the MIT-licensed Modern Inverted and animated Glass Glow cursor packs from GitHub; the curated library now has 17 packs.

## 17.13.0

- Replaced the community cursor catalog with 15 Bibata cursor packs, in-app previews and Bibata-only selection; the active Bibata scheme is preserved.
- Kept only the Chris Titus PowerShell profile integration and removed Titus AI from the UI, automatic updates and system installs.
- Removed unrelated PowerShell modules, Clink, the legacy Windows PowerShell profile and app-added profile blocks; Titus dependencies and a rollback backup are preserved.
- Preserved guarded Windows changes, rollback behavior and the four AC `Never` power-plan values.

## 17.12.0

- Unified confirmation, selection, information and progress dialogs with compact headings and shared actions.
- Removed redundant nested cards and decorative dialog layers while preserving warnings, cancellation and verification.
- Kept tray notifications opaque and reduced the pending-changes bar size.
- Preserved updater retry, cancellation and installation read-back while refining the compact update popup.

## 17.11.0

- Hardened GitHub release publishing to keep exactly the Compact installer and changelog assets.
- Updated the software updater to verify the installer through GitHub's asset SHA-256 digest.
- Preserved verified download, installation and rollback checks.

## 17.10.0

- Added verified update-popup progress milestones for download, verification and silent-installer handoff.
- Added driver installer completion read-back before reporting a successful update.
- Preserved retry, cancellation, stale-progress and popup lifecycle protections.

## 17.9.0

- Added verified update-popup progress milestones for download, verification and silent-installer handoff.
- Added driver installer completion read-back before reporting a successful update.
- Preserved retry, cancellation, stale-progress and popup lifecycle protections.

## 17.8.0

- Removed automatic game GPU priority and its runtime policy, service, UI toggle and smoke coverage.
- Preserved read-only Windows `GPU Priority` monitoring and all other guarded AI workload behavior.
- Preserved rollback protection and the four AC `Never` power-plan values.

## 17.7.0

- Fixed tray double-click activation so it opens the main application Overview through the existing single-instance handoff.
- Hardened fallback resolution of the installed main application path when the tray agent runs outside the application directory.

## 17.5.0

- Added automatic Czech or English selection from the Windows UI language when no saved language override exists.
- Preserved manual language selection and unified glass update, tray and system dialog styling.
- Fixed tray single-instance activation so the existing main window is restored and brought to the foreground.

## 17.4.0

- Refined the Overview into compact glass panels with live hardware values and charts.
- Improved shared glass surfaces, navigation visuals, popup interiors and sidebar icon clarity.
- Hardened progress-operation cleanup, cancellation and stale-result handling.
- Preserved guarded Windows changes, rollback behavior and the four AC `Never` power-plan values.

## 17.3.0

- Continued reliability, lifecycle and release validation improvements.

## 17.2.0

- Improved UI navigation, page caching, lifecycle handling and runtime smoke coverage.
- Hardened adaptive power, telemetry, AI workload and measured optimization paths with safer read-back and recovery behavior.
- Improved Fan Agent, tray popup, hardware telemetry, startup and worker reliability.
- Removed obsolete runtime, voice and legacy UI components while preserving supported features and rollback safety.
- Preserved the power-plan safety guard for the AC `Never` values.

## 17.0.0

- Updated the application major version to `17.0.0`.
- The `Glass Optimizer` name in the window title and Overview no longer displays a version number.
- Improved keyboard navigation and control activation, including verification of the actual foreground window.
- Hardened changelog validation during Overview refresh so edit history cannot overwrite released entries.
- Preserved the power-plan safety guard for the AC `Never` values.

## 16.340.0

- Fixed debounce timer lifetime when the main window closes.
- Fixed round-trip handling for the light, system and dark themes.
- Improved smoke validation for keyboard navigation and control activation.
- Updated changelog smoke validation to accept the latest released version below the current working version.
- Preserved the power-plan safety guard for the AC `Never` values.

## 16.339.0

- Increased the CPU Focus tray popup to `480×300` so complete fan and mode descriptions fit.
- Updated placement and pixel smoke validation for the new dimensions at 1×, 2× and 3× DPI.
- Preserved the Lian Li fan hardware gate for `0CF2:A102` and the unsupported-hardware fallback.

## 16.338.0

- Improved text readability in the CPU Focus tray popup.
- Increased and brightened the CPU, FAN, RPM and mode labels.
- Preserved the `0CF2:A102` hardware restriction and unsupported-hardware fallback.

## 16.337.0

- Changed the tray popup to the CPU Focus layout: no product header, dominant CPU temperature, compact fan panel and mode status.
- Shortened the fan label to fit the compact card while preserving the unsupported-hardware fallback.
- Verified tray popup rendering and the release service smoke check.

## 16.336.0

- Changed the tray popup to the CPU Focus layout with a dominant CPU temperature and compact fan card.
- Preserved the `0CF2:A102` Lian Li gate, unsupported-hardware fallback and GDI/DPI smoke coverage.

## 16.335.0

- Redesigned the tray popup with a layered Glass layout and clearer information hierarchy.
- Preserved the Lian Li `0CF2:A102` hardware gate and unsupported-hardware fallback.
- Verified GDI rendering at 1×, 2× and 3× DPI and popup resource stability.

## 16.334.0

- Added a quiet check for official GitHub releases approximately every five hours.
- Updates download only after a second SHA-256 verification and use the existing elevated installation flow.
- Added Czech / English language selection in Settings; Czech remains the default.
- Expanded English text for animation and Glass/Solid Dark theme settings.
- Preserved the Fan section restriction to the supported Lian Li `0CF2:A102` controller.
