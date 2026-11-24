# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 20:36:
  Source `17.120.0`, VerifiedRelease `17.119.0`, Installed `17.119.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 117 je vydaná a nainstalovaná jako 17.119.0; content commit `9be39cc`,
  record commit je tento záznam. Na desktopu je jeden Compact.
- Strict gate vrátil `RELEASE_OK` za 127,88 s; installer SHA
  `6D0EF89549A02DA8729BE6753854401E85061DB82C07909A2F0EB5298A2991F0`.
- Poslední checkpoint je `kind=release`, built `17.119.0`, source `17.120.0`.
  Nainstalovaná NativeCore DLL má 845 312 B a SHA
  `54E733BCC5F985AB415DF6071D89D1671D20768CCC3C4E747A7C6D7A2171919F`.
  První řádek WORK_PROGRESS je `17.120.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 117 udělala

- `ai_driver_automation.rs` přenesla deterministické bezpečnostní rozhodování
  `AiDriverAutomationPolicy` do Rustu. ABI `0x000D4D00`, crate `13.37.0`,
  devět scalar exportů bez pointerů a bez `unsafe`.
- Zachovány jsou fail-closed pořadí guardů, 24hodinové držení, zpětný timestamp,
  10minutová observation hranice, `DateTimeKind.Utc`, clamp 30–60 minut
  a přesné české/technické texty důvodů v C#.
- C# zůstává native-first s funkčním managed fallbackem. Chybná raw data,
  staré ABI, chybějící export i nedostupná knihovna bezpečně spadnou do fallbacku.
- Probe: 4 096 scénářů, 36 906 porovnání, 0 rozdílů; 42 boundary, 9 raw guards,
  3 fallbacky. Benchmark 30,895 ms managed vs 47,506 ms native (1,54× pomalejší),
  obě cesty 40 B; žádné zrychlení se netvrdí.
- Rust check/Clippy/build, build-fast, CoreTests 116/116, QualityTests 43/43
  a Release build Core/WinUI/RuntimeHost/installeru prošly. XAML, `MainWindow*`,
  hardwarové I/O a vzhled se neměnily.
- Strict release i instalace jsou hotové: EXE/RuntimeHost/Core `17.119.0.0`,
  HKLM `17.119.0`, installer exit `0`.

## Další krok

1. Vytvořit record commit s aktualizovaným WORK_PROGRESS, handoffem a resume stavem.
2. Pokračovat dalším čistým managed jádrem bez I/O; Debloater zůstává poslední.
   DNS a bufferbloat zůstávají mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled. Žádné UI redesign,
  diagnostické panely, nové metriky ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech (24 v bráně + 92 cíleně),
  QualityTests 43. Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
- Brána maže `artifacts/`; logovat mimo. `Start-Process -Verb RunAs` pouštět přes
  `powershell.exe`; bez `-WindowStyle Hidden`, aby token zůstal elevated.
