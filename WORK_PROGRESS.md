## 17.123.0 - 24. 11. 2026, Dávka 121: AI maintenance scheduling nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 24. 11. 2026 22:08 +01:
  Source `17.123.0`, VerifiedRelease `17.122.0`, Installed `17.122.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Poslední ověřený desktopový Compact je `17.122.0`, SHA
  `4D9AACEE900BC7098996F54B4389F3BD5B429C8AAC2CD092AC626A5A5BABB22C`.
- Zdroj `17.123.0` zatím není vydán ani nasazen.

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
- Specializovaní review agenti nebyli dostupní (`sonnet` unavailable);
  revizi provedl hlavní agent nad skutečným diffem.

### Další kroky

1. Vytvořit scoped content commit.
2. Před releasem znovu spustit live gate, pak strict release `17.123.0`.
3. Nainstalovat SHA-ověřený Compact `--silent-install` přes běžné UAC a ověřit
   EXE/RuntimeHost/Core/NativeCore/HKLM. Potom vytvořit record commit.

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
