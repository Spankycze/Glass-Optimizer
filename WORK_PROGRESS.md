## 17.139.0 - 25. 11. 2026, Dávka 136 vydána a nasazena: adaptive process load reducer v NativeCore

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 06:08 +01:
  Source `17.139.0`, VerifiedRelease `17.138.0`, Installed `17.138.0.0`.
- Content commit dávky je `46df1a1`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.138.0`, `sourceVersion=17.139.0`.
- Ověřený Compact má SHA
  `A08A97A439ED8EE6DDE4D95437A84C4BEB08AA9DC054233DC4C3421DBC3012FD`.

### Co bylo dokončeno

- Raw adaptive mode-8 process snapshot redukuje Rust NativeCore za ABI
  `0x000D6000`, crate `13.56.0`. C# drží raw payload v unmanaged bufferu a do
  managed paměti kopíruje jen kompaktní `APLS1` summary a retained masku.
- Reducer zachovává CPU pořadí součtu, `.NET` whitespace/OrdinalIgnoreCase,
  unknown nečitelná CPU, counter reset, duplicate PID, duplicate instance a
  EpicGamesLauncher working-set side effect. Starší ABI má managed fallback.
- Cancellation se kontroluje před working-set čtením i bezprostředně před
  commitem historie; částečná historie se nesdílí.
- Probe: 4 152 process-load vstupů, 329 živých procesů a 5 860 counter scénářů,
  0 rozdílů. A/B nad 384 řádky a 3 000 kolech: 831,925 → 391,053 ms (2,13×),
  309 528 064 → 14 568 064 B (přibližně 95,3 % méně alokací).
- `rustfmt`, check/Clippy, 3 cílené Rust testy, native build, .NET buildy,
  CoreTests 116/116 a QualityTests 43/43 prošly. UI a XAML se neměnily.

### Nasazení

- Program Files transakce je commitnutá, EXE/RuntimeHost/Core mají FileVersion
  `17.138.0.0`, HKLM hlásí `17.138.0`, NativeCore SHA sedí se strict buildem.
- EXE SHA `E57DE35EC696DA1D3DB0ADF5611189D834716A8229EE3D6274123C1663D845BE`.
- RuntimeHost SHA `DE41056E20DED326ECBC43C26582BFB5F15A362C1075E03636F5A6691D19EB90`.
- Core SHA `F80F963F4F289692C66CCDEFC9D6E8F0BCAD57439A8C05BCB22DFDC7FD1FD34D`.
- NativeCore má 888 832 B, SHA
  `8236F87CEDECFCC3E82C65706C6A3C63A1A790C73256CE69750E1B84C5614A96`.
- Explicitní exit kód instalátoru a finální `INSTALL OK` chybě; wrapper hlásil
  `wrapperExit=1`. Instalátor už neběží. Verze je nasazená a ověřená binárkami,
  ale plný `INSTALL_EXIT=0` se nesmí tvrdit ani instalace bez nové příčiny opakovat.

### Další krok

- Auditovat další čistý numerický/state-machine řez AI Performance Engine;
  ověřit callers, vstupy/výstupy, duplicitu v NativeCore a měřitelný přínos.
  Textová pravidla nad drženým stringem neportovat jen pro čas.
- Implementovat nejmenší kompletní native-first řez s managed fallbackem a
  differential probe; žádné nové testovací soubory ani rozšiřování 116 testů.
- Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
  a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- Žádné živé změny NIC, DNS, registry, driverů, služeb ani browser profilů;
  žádný RAM cleanup. Nainstalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
