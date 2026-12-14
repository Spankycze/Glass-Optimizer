# Spankyho Optimizer — aktuální stav

Sloučený stavový dokument. Kompletní historie verzí je v `CHANGELOG.md`.

## Živý stav

- **Live 14. 12. 2026 10:13:** Vydána a nainstalována verze **`17.357.0`** (zdroj **`17.358.0`**). Motion & Dark Glass interakční polish: `AnimateSidebarLiquidGlide` čistí běžící kompozitní animace při rychlém přepínání, aktualizuje `CornerRadius` podle motivu a používá plynulejší 3-bodovou křivku průhlednosti a vyvážený spring (`0.78/0.68`, `42/40 ms`); `AnimateDialogIn` a `AnimateDialogOutPhase` opraveny na centrovaný `CenterPoint` s fallbackem `440×240` a doplněny o symetrický vertikální lift/slide (`Translation 10→0 / 0→6 px`); zjemněny spring parametry `AnimateLiquidPillEntrance` (se stopem předchozích animací) a `AnimateLiquidToggleLens` (`1.055×0.96`, `dampingRatio 0.68`); v `App.xaml` doplněny Dark Glass `FocusVisualPrimaryBrush`/`FocusVisualSecondaryBrush`.
  - **Brána a instalace:** `RELEASE_OK total=121,60s`, `RELEASE_END_TO_END elapsed=186,49s`, instalátor `D86C8B405608023EE18F3CC054A1B931D77C1873ACBCC96D079FF2E914D0C537` (`45,18 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.357.0.0`, HKLM `17.357.0`.

- **Live 14. 12. 2026 09:59:** Vydána a nainstalována verze **`17.356.0`** (zdroj **`17.357.0`**). Dark Glass UI polish a plné ověření celé testovací matice: v `App.xaml` odstraněna pod-limitní písma `<10.5` (`StartupRowTemplateV209`, `TaskRowTemplateV136`, `TweakVirtualRowTemplate`: `8.5`–`10.2` → `10.5`–`11`), zvýšen kontrast sekundárních popisků na tmavém skle (`Opacity` `0.55–0.68` → `0.72–0.82`), vylepšeno odsazení a `AutomationProperties` u delete tlačítka; v `MainWindow.MaterialButtons.cs` sdílená statická `FontFamily` bez per-button alokace, zřetelný translucentní hover u primary tlačítek (`BluePrimaryHoverSurface`), průsvitné disabled sklo (`GlassDisabledSurface`/`GlassDisabledEdge`) a `UseSystemFocusVisuals = true`; `ui-holistic-audit.ps1` rozšířen o kontrolu `minFont=10.5` i pro `App.xaml`. Plné sady `CoreTests` (`116/116`), `Spanky.NativeCore` (`917/917`), `Spanky.RuntimeHost` (`154/154`) a `cargo clippy --all-targets` (`0` warningů).
  - **Brána a instalace:** `RELEASE_OK total=120,01s`, `RELEASE_END_TO_END elapsed=184,27s`, instalátor `E8F372F67A3AA268E287DD54E1FC3ADBDFBD8B3EE8B9D191777741557FCE6034` (`45,19 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.356.0.0`, HKLM `17.356.0`.

- **Live 14. 12. 2026 09:51:** Vydána a nainstalována verze **`17.355.0`** (zdroj **`17.356.0`**). Odstraněno všech 5 Clippy varování v `native/Spanky.RuntimeHost` (`EppTickContext` + `EppTickState` v `phases_epp.rs`/`tick.rs`, čisté atributy/doc komentáře v `epp/functions/part1.rs` a `tray/hover/part1.rs` — oba Rust craty `0` warningů pod `cargo clippy -- -D warnings`, `Spanky.RuntimeHost` testy `154/154`); `DnsProfileService.RunReadbackGuardSmokeAsync` převedeno na čistý `async/await` bez 2× `.GetAwaiter().GetResult()`, v `SourceArchitectureTests` odebrán `DnsProfileService.Part02.Phases.Phases.cs` ze stropů `GetAwaiter/GetResult` (8 → 7 souborů, 17 → 15 výskytů).
  - **Brána a instalace:** `RELEASE_OK total=117,81s`, `RELEASE_END_TO_END elapsed=177,12s`, instalátor `3A0C7712661FFE18F5233FACD5969784614704871F2104C39EA3C6CBA194D4C4` (`45,19 MB`), `INSTALL_EXIT=0`, EXE/DLL/Core/RuntimeHost `17.355.0.0`, HKLM `17.355.0`.

## WORK_PROGRESS

### 17.358.0 — po kompletním polishu kódu, UI a animací (17.353.0–17.357.0)
- **Aktuální stav:** Zdroj na `17.358.0`, ověřený release `17.357.0` nainstalován (`INSTALL_EXIT=0`, `17.357.0.0`, HKLM `17.357.0`).
- **Provedeno v `17.357.0`:**
  - Kompozitní animace (`MainWindow.Motion.Phases.cs`, `MainWindow.Motion.Part02.cs`, `MainWindow.Motion.Part02.Phases.cs`): plynulé zastavení předchozích animací u sidebaru a pillu, oprava `CornerRadius` při změně motivu, centrovaný `CenterPoint` + vertikální spring lift/slide u dialogů, zjemněný haptický impuls toggle přepínačů.
  - `App.xaml`: Dark Glass focus ring (`FocusVisualPrimaryBrush` / `FocusVisualSecondaryBrush`).
- **Otevřeno:** připraveno pro další zadání uživatele.
