# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 19:59:
  Source `17.118.0`, VerifiedRelease `17.117.0`, Installed `17.117.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 116 je implementovaná a ověřená, ale ještě nevydaná a nenainstalovaná.
- Zdrojová NativeCore DLL: 844 288 B, SHA
  `05BAEC8971D407949C1F51BA7498D65551A614095FE6DBCFF7B6DEA284DA4E9F`.
- První řádek WORK_PROGRESS je `17.118.0`; Quality test ho čte, ne CHANGELOG.

## Co dávka 116 udělala

- `ai_workload_stabilizer.rs` přenesla stav `AiWorkloadStabilizer` do Rustu.
  ABI `0x000D4C00`, crate `13.36.0`, handle + 24bajtový snapshot.
- C# zůstává native-first s funkčním managed fallbackem a po každém úspěšném
  native kroku zrcadlí všechny stavové pole, včetně kandidáta a timestampu.
- Parita drží okamžitý `Game`, dva hlasy pro odchod a `Background`/`Interactive`,
  tři pro `Idle`, distinct CPU timestamp, rollback o minutu a `ResetEvidence`.
- Probe: 2 048 scénářů × 96 kroků, 376 731 porovnání,
  786 508 stavových polí, 0 rozdílů; 16 boundary, 12 raw guards, 3 fallbacky.
- Release benchmark: 6,393 ms managed vs 11,600 ms native (1,81× pomalejší),
  obě cesty 0 B; žádné zrychlení se netvrdí.
- Debug build, Clippy bez varování, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, hardwarové I/O a vzhled se neměnily.

## Další krok

1. Vytvořit scopový obsahový commit dávky 116 po kontrole dirty sady.
2. Spustit strict `build-release.ps1` pod `pwsh` 7; logovat mimo `artifacts/`
   a ověřit `RELEASE_OK` i `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
3. Nainstalovat ověřený Compact `--silent-install` přes běžné UAC, zkontrolovat
   EXE/RuntimeHost/Core/DLL/HKLM a po automatickém bumpu vytvořit record commit.
4. Pokračovat dalším čistým managed jádrem; Debloater zůstává poslední.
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
