# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:28:
  Source `17.117.0`, VerifiedRelease `17.116.0`, Installed `17.116.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 115 je hotová v pracovním stromu, ale ještě není vydaná ani nainstalovaná.
  Poslední ověřený installer je `17.116.0`, SHA
  `C87A06FCE89AF89D6C26A48E60F7ACDC7943E32B2B16C76265F1B148C2C9B9B1`.
- První řádek WORK_PROGRESS je `17.117.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 115 udělala

- `observation_policies.rs` přenesla sedm časových/observation politik a čtyři
  Overview redukce do Rustu. ABI `0x000D4B00`, crate `13.35.0`, 11 exportů.
- Pět C# policy je native-first s managed fallbackem. XAML, `MainWindow*`,
  hardwarové I/O a vzhled zůstávají beze změny.
- Parita drží default/rollback, 8/20/16 s hranice, `DateTimeKind.Utc`,
  teplotní `+2 s`/`-2 s`, `NaN`/nekonečno, CPU výběr, RPM `1..6000`
  a ties-to-even. `false`/`null` je platný verdikt, `-1` fallback.
- Probe: 4 096 scénářů, 49 183 porovnání, 0 rozdílů; 31 boundary, 9 raw guards,
  3 fallbacky. Benchmark: 25,812 ms managed vs 31,252 ms native (1,21× pomalejší),
  obě cesty 40 B; žádné zrychlení se netvrdí.
- Debug build, Clippy bez varování, CoreTests 116/116 a QualityTests 43/43 prošly.

## Další krok

1. Zkontrolovat dirty sadu a diffs, vytvořit scopový content commit dávky 115.
2. `build-release.ps1` pod `pwsh` 7; rozhoduje `RELEASE_OK` a checkpoint, ne
   pouhý exit kód roury. Po úspěchu Source `17.118.0` a heading sjednotit.
3. SHA-ověřený Compact `--silent-install` přes běžné UAC; ověřit exit,
   EXE/RuntimeHost/Core/DLL/HKLM, pak live gate a record commit.
4. Po uzavření pokračovat dalším čistým managed jádrem. Debloater zůstává poslední;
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
