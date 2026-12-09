# Spankyho Optimizer — projektová pravidla

- Komunikuj česky; kód, identifikátory, cesty a příkazy v původním znění. Globální pravidla (AI Memory, Rust workflow, uv, skills) platí z uživatelské konfigurace; zde jsou jen pravidla specifická pro tento projekt. <!-- devcore-policy-lock -->
- Jediný aktivní stavový dokument je `STATE.md` (`## Živý stav` + `## WORK_PROGRESS` začínající `### <source version>` pro release preflight). Nezakládej zpět sloučené status soubory; zastaralé pasáže přepisuj, nehromaď historii.

## Živá verze (POVINNÉ před tvrzením o verzi/stavu)
- Kanonický zdroj je `V:\ChatGPT Projects\Spankyho Optimizer` (stará cesta na `C:\Users\spnka\Desktop\...` je neplatná).
- Vždy spusť `pwsh -NoProfile -File 'V:\ChatGPT Projects\Spankyho Optimizer\get-live-project-state.ps1' -AsJson`. `SourceVersion`, `VerifiedReleaseVersion` a `InstalledVersion` jsou tři odlišné skutečnosti; nikdy neuváděj historickou hodnotu jako aktuální.

## Pevné zákazy uživatele
- **Žádné diagnostické novinky v UI:** nepřidávej ani nenabízej diagnostické panely, metrické ani informační bloky. Zachovej schválený Dark Glass UI, rozměry, typografii a akryl. **Debloater až úplně nakonec.**
- **Žádné živé testy Appx balíčků:** nikdy neodebírej ani neregistruj aplikace (`Get-AppxPackage`/`Add-AppxPackage`/`winget`/UI Debloater) kvůli testování; ověřuj jen čtením a existujícími testy.
- **Zachovej 4× AC `Never` časovače:** bez výslovného pokynu neměň `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`, `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v `PerformanceProfilesService` ani `PowerPlanGuardService`. Bez pokynu neměň živý Windows power plán, NIC/DNS/Green Ethernet, registr, služby ani prohlížeče.
- **Zákaz test bloatu:** zachovej `tools/CoreTests/CoreTests.csproj` na pevném allowlistu 9 souborů (116 testů); nepřidávej nové testovací soubory ani zbytečné kombinatorické cases. `QualityTests` (43) běží zvlášť. 255+ untracked CoreTests souborů nemaž.
- **Bez záloh, bez destruktivního Gitu:** nevytvářej záložní archivy; zachovej `node_modules`, NuGet/bin/obj a rozpracované změny (žádné `git reset`/`checkout`/`stash`).

## Inženýrské zásady (C# / Rust / instalátor)
- Elevované nástroje (`powershell.exe`, `explorer.exe`, `schtasks.exe`, `icacls.exe`, `shutdown.exe`) spouštěj plnou cestou v `System32`/`Windows` a vždy uvolňuj `Process` přes `using`.
- Každý `Marshal.AllocHGlobal`, `GCHandle(..., Pinned)` i `RegistryKey` v `try/finally` nebo `using`; po `FreeHGlobal` nuluj ukazatel i kapacitu.
- V Rustu nikdy nedereferencuj nezarovnaný `Vec<u8>` jako `u16`/`u32`/Win32 strukturu (zarovnaný `Vec<u16>`/`u32`/`u64`, `.is_aligned()`, `as_chunks::<2>()`); při `FindFirstFileW`/`FindNextFileW` nepřeskakuj první položku.
- Parsování ISO-8601, manifestů a CLI výstupů vždy s `CultureInfo.InvariantCulture`.
- Automatické AI úpravy musí být konzervativní, vratné, auditovatelné a měřené (soft `K32EmptyWorkingSet` na pozadí je povolen; RAM Guard je oddělený projekt).
- Rust fast loop (`native/Spanky.NativeCore`): `cargo fast-check`, `cargo fast-test -E '...'`, `cargo fast-link` (nikdy jako náhrada release brány). Python spouštěj přes `py -3.14`.

## Release a instalace (stojící schválení)
- Nikdy neobcházej striktní `build-release.ps1` bránu. Ponech jen nejnovější ověřený Compact Desktop instalátor.
- Každý nově ověřený striktní release vždy nainstaluj přes SHA-ověřený `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe --silent-install` (běžné UAC) a ověř exit kód, verze DLL/RuntimeHost v Program Files, HKLM uninstall verzi a `get-live-project-state.ps1 -AsJson`.
- Nainstalovaný Optimizer a RuntimeHost lze spouštět/profilovat pro živé měření a po měření opět zavřít.

## Sdílená paměť
- Projekt: `Spankyho Optimizer` (`%USERPROFILE%\Documents\AI Memory\Projects\Spankyho Optimizer\MEMORY.md`, max. 4 KB). Na startu `Get-AIMemoryContext.ps1 -Query <úkol> -ProjectName "Spankyho Optimizer"`, po trvalé změně `Save-AIMemory.ps1 -Read` → `Commit-AIMemory.ps1`.

<!-- SELECTIVE-QUALITY-DESIGN-SKILLS-20261209 -->
For `deslop`, `better-*`, `codebase-design`, `improve-codebase-architecture` and `thermo-nuclear-code-quality-review`, follow the selective quality/design routing in the user home `AGENTS.md` only if not already loaded. Never auto-run deep reviews or duplicate skill workflows.
<!-- /SELECTIVE-QUALITY-DESIGN-SKILLS-20261209 -->
