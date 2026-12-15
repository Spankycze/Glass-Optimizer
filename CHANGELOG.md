# Changelog

## 17.370.0
- **Bez probliknutí při startu a vypnutí:** `App.xaml` přepnut na `RequestedTheme="Dark"`, před `Window.Activate()` nastaven `DWMWA_USE_IMMERSIVE_DARK_MODE` a `DWMWA_CLOAK = 1` (znovu potvrzený v `Activated` až do připraveného `DesktopAcrylicController` a `CompleteDeferredShellBackdrop`). Při zavírání (`AppWindow.Closing`) se okno okamžitě zakloakuje (`DWMWA_CLOAK = 1` + `DwmFlush()`) před teardownem XAML.

## 17.369.0
- **Úklid mrtvého kódu (`shrink-anything`):** odstraněno ~1 050 řádků nepoužívaného kódu, 6 mrtvých servisních souborů a nepoužívané interní P/Invoke obálky; oba Rust craty (`Spanky.RuntimeHost`, `Spanky.NativeCore`) mají 0 mrtvých položek.

## 17.368.0
- **Debloater filtry & 1. vlna úklidu:** opravena prázdná tlačítka filtru (`Doporučené` / `Vše` / `Vybrané`) napojením `DebloatUpdateFilterButtons` a odstraněn ověřený mrtvý kód.

## 17.367.0
- **Rust `compositor_guard` — CPU topologie a bezpečnost:** opraveno čtení variabilních záznamů `GetLogicalProcessorInformationEx` (využití všech fyzických jader a L3 domén na 8+ jádrech / dual-CCD X3D), omezen retry v `NtScanner` a opraven `ForegroundTracker`.

## 17.366.0
- **Audit AI Smoothness Engine:** ochrana multi-procesových aplikací v popředí, automatická obnova I/O a RAM priority při návratu do klidu (`< 3 %` CPU), spolehlivější `Alt+Tab` obnova, zkrácené odznaky v UI a vylepšený tray popup (`DWM OPTIMIZER`).

## 17.365.0
- **Chytřejší AI plánování & metrika `Aktivní AI`:** 7denní backoff pro opakovaně selhávající/chráněné položky bez smyček rollbacků; horní metrika zobrazuje skutečný součet aktivních optimalizací (`Smoothness` + `Uspané`).

## 17.364.0
- **Sjednocená cesta stavu Smoothness Engine:** UI čte živý `compositor-guard-status.json` z `%LOCALAPPDATA%\SpankyhoOptimizer\FanAgent\` s fallbackem na `ProgramData`.

## 17.363.0
- **Živý DWM stav v trayi a UI:** Dark Glass pilulka DWM stavu v tray hover popupu a barevné stavové odznaky + pás aktivních podmodulů (`DWM GPU`, `Jádra`, `I/O & RAM`, `EcoQoS`, `Audio HIGH`, `Timer 0.5 ms`, `Quantum 0x26`, `Boost`) v `AI Runtime → Správa Windows`.

## 17.362.0
- **AI Smoothness Engine (`Spanky.RuntimeHost`):** adaptivní I/O a Memory priorita, dynamický Timer Resolution (0.5 ms), event-driven Foreground Boost (< 5 ms), EcoQoS pro minimalizované těžké aplikace, ochrana `audiodg.exe` a šetrné `Win32PrioritySeparation` (`0x26`) s WAL obnovou.

## 17.361.0
- **Nativní Rust integrace WinCompositorGuard:** vyhrazení jádra a `REALTIME` GPU priority pro `dwm.exe`, neutralizace zaseklých vláken, compiler governor, MMCSS `SystemResponsiveness` a crash-recovery žurnál.
