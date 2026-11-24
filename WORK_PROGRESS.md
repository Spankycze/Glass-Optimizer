## 17.124.0 - 24. 11. 2026, Dávka 121 uzavřena: AI maintenance scheduling nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:17 +01:
  Source `17.124.0`, VerifiedRelease `17.123.0`, Installed `17.123.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený Compact na desktopu je `17.123.0`, SHA
  `29866CA8D49022A34F48D14ABA6CA2BB5BD6461C04310C46155330657D1F145D`.
- Source `17.124.0` je automatický bump po úspěšném strict release, ne nový build.

### Co dávka 121 změnila

- `native/Spanky.NativeCore/src/ai_maintenance_scheduling.rs` přebírá čisté
  rozhodování aktivní observace, kadence čtení, scope podmínky a rotace cyklu.
- ABI `0x000D5100`, crate `13.41.0`; pět exportů bez Stavu a bez systémového I/O.
  Cadence používá jediný aligned `i64` out pointer; neplatný pointer vrací `0`.
- C# `AiMaintenanceSchedulingPolicy` je native-first s kompletním managed
  fallbackem. České statusy, `TimeSpan` mapování, `Kinds` a kolekční journalové
  metody zůstávají v C#.
- XAML, `MainWindow*`, hardwarové I/O, vzhled a nastavení Windows se neměnily.

### Ověření

- Differential probe: 37 741 porovnání, 0 rozdílů; 9 boundary, 45 raw guardů,
  tři fallback cesty. Zahrnuty `NaN`/infinity, CPU prahy, `TimeSpan` hranice,
  `int.MinValue`/`MaxValue`, záporné offsety a wrapping cyklus.
- Benchmark: 6,218 ms managed vs 20,161 ms native (3,24× pomalejší);
  40 B vs 40 B. Port je architektonický, žádné zrychlení se netvrdí.
- `rustfmt`, `cargo check`, Clippy `--lib -- -D warnings`, native build,
  `build-fast.ps1`, CoreTests 116/116 a QualityTests 43/43 prošly.
- Content commit `5b747b0`; strict release `17.123.0` má `RELEASE_OK` a
  checkpoint `outcome=OK`, `builtVersion=17.123.0`, `sourceVersion=17.124.0`.
- Instalace SHA-ověřeného Compactu vrátila exit `0`; transakce se committed
  24. 11. 2026 22:14:40 lokálně. EXE/RuntimeHost/Core i HKLM jsou `17.123.0(.0)`.
- NativeCore má 847 360 B a SHA
  `B68A838E311FA15A33F79EBA37ABCAECF34125E014C73FF1FE99CDF8F7F0149C`.
- Aktuální UI state SHA je
  `3EDE7A5A0AE915E0518CD5B36485754B755873DFF3DD1CBA75F26F27FBECE2FF`,
  motiv `Dark`; before-hash nebyl zachycen, takže A/B neměnnost se netvrdí.

### Další kroky

1. Uzavřít release metadata, handoff a record commit; ověřit čistý strom.
2. Pokračovat dalším čistým managed jádrem bez I/O. Debloater zůstává poslední;
   DNS a bufferblot zůstávají mimo cyklus.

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
