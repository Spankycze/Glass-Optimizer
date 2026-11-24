# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 20:05:
  Source `17.119.0`, VerifiedRelease `17.118.0`, Installed `17.118.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 116 je vydaná a nainstalovaná jako 17.118.0. Content commit `b6cad07`,
  strict brána `RELEASE_OK total=132,31s`, installer SHA
  `DC26ADCB9481AD500CEC83C6791D47BF48D2F9EED3992BBA0764F0D4BD835F40`.
- EXE, RuntimeHost i Core jsou `17.118.0.0`, HKLM `17.118.0`; NativeCore DLL
  844 288 B, SHA `05BAEC8971D407949C1F51BA7498D65551A614095FE6DBCFF7B6DEA284DA4E9F`.
  Na desktopu je jeden Compact.
- První řádek WORK_PROGRESS je `17.119.0`; Quality test ho čte, ne CHANGELOG.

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
- Debug build, Clippy bez varování, CoreTests 116/116, QualityTests 43/43
  a strict release gate prošly. XAML, `MainWindow*`, hardwarové I/O a vzhled
  se neměnily.

## Další krok

1. Record commit dávky 116 se vytvoří s tímto záznamem; trvalé poučení je
   uložené v project auto-memory.
2. Pokračovat dalším čistým managed jádrem; Debloater zůstává poslední.
3. DNS a bufferbloat zůstávají mimo cyklus.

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
