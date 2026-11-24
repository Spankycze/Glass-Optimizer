# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 18:59:
  Source `17.116.0`, VerifiedRelease `17.115.0`, Installed `17.115.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Dávka 113 je uzavřená record commitem `41e4be6`; release `17.115.0` je nasazený.
- Dávka 114 je hotová v kódu a ověřená, ale ještě nevydaná a nenainstalovaná.

## Co dávka 114 udělala

- `activity_process_ranking.rs` přenesla finální stabilní top-30 výběr procesů
  do Rustu. ABI `0x000D4A00`, crate `13.34.0`, kandidát 16 B (`Mb`/`Id`), výstup
  jsou indexy; jména a working-set čtení zůstávají ve stávajících vrstvách.
- Produkce je native-first bez mezi pole `ActivityProcessEntry`; původní
  `TopCollector` zůstává funkčním fallbackem. XAML a `MainWindow*` se neměnily.
- Parita zachovává maximum 30, sestupné MB, stabilní tie-breaker podle indexu,
  ignorování `Id == 0` beze ztráty indexu, signed 64bitové vstupy i zaokrouhlení MB.
- Probe: 4 096 scénářů, 513 305 řádků, 0 rozdílů; 6 boundary, 8 raw guards,
  2 fallbacky a deterministický cache/single-flight smoke.
- Produkční 30řádkový `Capture`: 89,703 ms managed vs 32,520 ms native (2,76×),
  alokace 37 600 040 vs 27 840 040 B (26 % méně).
- Debug build, Rust Clippy, CoreTests 116/116 a QualityTests 43/43 prošly.
- Zdrojová DLL SHA `8E1D219644BBD949ACDB96F815CB253E3DAE9ADE0C2AD695D677D99CF93B6E4E`,
  840 704 B.

## Další krok

1. Vytvořit scopový content commit dávky 114.
2. Spustit `pwsh -NoProfile -File build-release.ps1`; logovat mimo `artifacts/`
   a rozhodovat podle `RELEASE_OK` plus `.ai-state/LAST_RELEASE_CHECKPOINT.json`.
3. Nainstalovat SHA-ověřený Compact installer `--silent-install` přes UAC,
   ověřit EXE/RuntimeHost/DLL/HKLM a live gate, pak vytvořit record commit.
4. Po bumpu nastavit první řádek `WORK_PROGRESS.md` na `17.117.0`, uložit project
   paměť a pokračovat dalším čistým managed jádrem. Debloater zůstává poslední.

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
