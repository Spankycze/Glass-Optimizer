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
