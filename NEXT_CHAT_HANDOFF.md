# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 06:08 +01:
  Source `17.139.0`, VerifiedRelease `17.138.0`, Installed `17.138.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `A08A97A439ED8EE6DDE4D95437A84C4BEB08AA9DC054233DC4C3421DBC3012FD`.
- Dávka 136 je uzavřená content commitem `46df1a1` a strict release checkpointem
  `outcome=OK`, `builtVersion=17.138.0`, `sourceVersion=17.139.0`.
- Instalace provedla commit transakce do Program Files a smazala její backup.
  EXE/RuntimeHost/Core i HKLM potvrzují `17.138.0`; NativeCore hash sedí.
  Explicitní exit kód instalátoru ani finální `INSTALL OK` však nejsou dostupné
  (`wrapperExit=1`). Instalátor už neběží a post-install RuntimeHosts odpovídají.
  Nehlásit `INSTALL_EXIT=0`; stejný instalátor bez nové příčiny znovu nespouštět.

## Co je hotovo

- Redukce adaptive process load je v Rust NativeCore
  (`adaptive_process_load.rs`) za ABI `0x000D6000`, crate `13.56.0`.
  Raw mode-8 snapshot zůstává v unmanaged bufferu; do managed paměti se kopíruje
  jen kompaktní `APLS1` summary se sedmi allowlist targety a retained maskou.
- Rust zachovává pořadí CPU součtu, `.NET` whitespace a `OrdinalIgnoreCase`,
  nečitelná/overflow CPU jako unknown, counter reset, duplicate PID i duplicate
  instance chování včetně EpicGamesLauncher side effectu. Thread total se
  saturuje, nullable CPU percent zůstává nullable a working-set target se při
  více instancích neručí. Starší ABI ponechává managed fallback.
- Differential probe porovnala 4 152 process-load vstupů, 329 živých procesů
  a 5 860 scalar counter scénářů bez rozdílů. Při 3 000 kolech nad 384 řádky
  klesl raw-boundary čas z 831,925 ms na 391,053 ms (2,13×) a alokace
  z 309 528 064 B na 14 568 064 B (přibližně 95,3 %).
- Explicitní cancellation kontrola je před working-set čtením i těsně před
  commitem historie. `rustfmt`, check/Clippy, 3 cílené Rust testy, native build,
  .NET buildy, CoreTests 116/116 a QualityTests 43/43 prošly.
- Nasazené EXE/RuntimeHost/Core mají FileVersion `17.138.0.0` a ProductVersion
  s commitem `46df1a1`. EXE SHA
  `E57DE35EC696DA1D3DB0ADF5611189D834716A8229EE3D6274123C1663D845BE`;
  RuntimeHost `DE41056E20DED326ECBC43C26582BFB5F15A362C1075E03636F5A6691D19EB90`;
  Core `F80F963F4F289692C66CCDEFC9D6E8F0BCAD57439A8C05BCB22DFDC7FD1FD34D`.
  NativeCore má 888 832 B, SHA
  `8236F87CEDECFCC3E82C65706C6A3C63A1A790C73256CE69750E1B84C5614A96`.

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
