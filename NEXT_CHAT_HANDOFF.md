# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 03:41 +01:
  Source `17.137.0`, VerifiedRelease `17.136.0`, Installed `17.136.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `6D851F1A517F87622C764B6A40D99D873F889B9FD06546D79A274F411EF5CBD9`.
- Dávka 134 je uzavřená content commitem `19d1d92`, strict release
  `outcome=OK` pro `17.136.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Historie CPU procesů je v `process_cpu_history.rs` za ABI `0x000D5E00`,
  crate `13.54.0`. Native snapshot ji připravuje během stejného enumeration
  průchodu; explicitní handle, dvoufázový prepare/commit a retained maska
  zachovávají jen skutečně zpracované řádky. Starší ABI používá managed slovník.
- Rust drží `.NET OrdinalIgnoreCase` jména, duplicate PID, nečitelné CPU,
  clamp na `long.MaxValue`, null/alignment guardy a `catch_unwind`. Při zrušení,
  stale generation nebo chybné délce masky se historie fail-closed nemění.
- Původní probe porovnala 26 364 scalar scénářů a 2 592 řádků živých snapshotů
  bez rozdílů. Nasazená probe potvrdila ABI `0x000D5E00`, `diffs=0` a 2 620
  porovnání historie. Alokace klesly přibližně o 80 %; čas je v rozsahu šumu,
  takže se netvrdí zrychlení.
- `rustfmt`, check/Clippy, 4 cílené Rust testy, native build, Debug build,
  CoreTests 116/116 a QualityTests 43/43 prošly. Strict release má `outcome=OK`.
- Nasazené EXE/RuntimeHost/Core mají FileVersion `17.136.0.0`, HKLM `17.136.0`.
  EXE SHA `79B514B75415EB1ECCDE4353027661030943F43E289026AAEC4F55F59027853C`;
  RuntimeHost `026487E1397F24175F0FD977B751CAD2E2F826E8682667D2A4E81412DE55DEC2`;
  Core `5499F409262C15178602B9050A05438A336DF1365F370648A90A0E1204AF891A`.
  NativeCore má 854 528 B, SHA
  `31B8C0B5A573E76D8F1BE1EE7C97BCDB8F99F601BFEEB5249391752FE4DF2BA7`.

## Další krok

1. Auditovat další čistý numerický/state-machine řez v AI Performance Engine;
   nejprve ověřit callers, vstupy/výstupy, duplicitu v NativeCore a měřitelný
   přínos. Textová pravidla nad drženým stringem neportovat jen pro čas.
2. Implementovat nejmenší kompletní native-first řez s přesným managed
   fallbackem a rozšířit stávající differential probe; žádné nové testovací
   soubory ani rozšiřování fixního 116testového allowlistu.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
