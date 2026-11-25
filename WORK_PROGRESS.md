## 17.133.0 - 25. 11. 2026, Dávka 130 uzavřená: redukce síťové latence nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 01:31 +01:
  Source `17.133.0`, VerifiedRelease `17.132.0`, Installed `17.132.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `011B871A02AC0ED391B2C58EA572A2EBCFE7A59F864BF0680211ECA005AE17B8`.
- Content commit dávky je `dad453a`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.132.0`, `sourceVersion=17.133.0`.

### Co bylo dokončeno

- `network_latency.rs` přebírá už měřená RTT, jejich počet a počet odeslaných
  paketů a vrací min/average/max/jitter/loss. ABI `0x000D5A00`, crate `13.50.0`,
  40bajtový `repr(C)` výstup, pointer guards a `catch_unwind`.
- Rust zachovává původní .NET semantiku: prázdný výsledek, jitter `0` u jednoho
  vzorku, `NaN` u min/max, znaménko nuly i sčítání v původním pořadí.
- C# je native-first s přesným managed fallbackem. Ping, cache, semafory,
  intervaly, cancelace a veškeré síťové I/O zůstávají managed.
- Differential probe: 50 019 scénářů, 750 305 porovnání, 0 rozdílů,
  19 hraničních vstupů, 12 raw guardů, sedm wrapper guardů a tři fallback cesty.
  Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.
  XAML, `MainWindow*`, vzhled a čtyři AC `Never` se neměnily.

### Nasazení

- Strict release `17.132.0` prošel za `118,90 s`; Compact nainstalován
  `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.132.0.0`; HKLM hlásí `17.132.0`.
- EXE SHA `3BAFA74A27AE830E1658E578248D1ECB8DAD8BC4BEC8B1F1861C035496DE91F3`.
- RuntimeHost SHA `178270BE61DFE75FE49B1F9A904B265E28C4130197F51EDF05B89E4C4A5DA78E`.
- Core SHA `8539B3C44F9B742DDB497B31F2ACA38426738BCDC97AAD2AC1BCF6286AB736DB`.
- NativeCore má 853 504 B, SHA
  `A5B7BA92FF69E19F57DBF52043909A2C652B72DCD96986101701A2E91B42C595`;
  nainstalovaná probe potvrdila ABI `0x000D5A00` a 180 305/180 305 paritu.

### Další krok

- Nejprve ověřit NIC A/B score a verdict v
  `MainWindow.PowerNetwork.NicAdvanced.cs` jako čisté numerické jádro;
  mutace, restart adaptéru, rollback a read-back musí zůstat managed.
- Před každým kandidátem znovu ověřit callers, parity contract, absenci duplikátu
  a přínos portu. Text nad drženým stringem neportovat jen pro čas.
- Debloater zůstává poslední; DNS a bufferblot zůstávají mimo cyklus.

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
