## 17.135.0 - 25. 11. 2026, Dávka 132 uzavřená: AI smoothness klasifikace nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 02:04 +01:
  Source `17.135.0`, VerifiedRelease `17.134.0`, Installed `17.134.0.0`.
- Content commit dávky je `900665e`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.134.0`, `sourceVersion=17.135.0`.
- Ověřený Compact má SHA
  `E85A622458EDC998F62BC7CC02421E51F6E855571CFE70B1D86E72141770CDA9`.

### Co bylo dokončeno

- `AiSystemSmoothnessGuardService.Evaluate` a `ValidDiskLatencyPressure`
  delegují do společné native-first politiky. Rust modul `ai_smoothness.rs`
  používá ABI `0x000D5C00`, crate `13.52.0`, dva scalar exporty bez pointerů
  a `unsafe`; každý FFI vstup je chráněn `catch_unwind`.
- Zachována přesná precedence stavů, nullable absence, `NaN`/infinity,
  signed zero, hranice a požadavek tří konzistentních vzorků. Neplatné raw
  flagy vrací `-1`; C# v takovém případě přepne na managed fallback.
- Starší ABI, chybějící export a nedostupná knihovna ponechávají původní
  managed rozhodnutí. Telemetrie, recovery, JSON, české texty, XAML a vzhled
  zůstávají beze změny.
- Differential probe: 77 138 scénářů, 462 834 porovnání, 0 rozdílů,
  27 138 hraničních vstupů, 10 raw guardů a tři fallback cesty.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.

### Nasazení

- Strict release `17.134.0` prošel za `118,94 s`; Compact nainstalován
  `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.134.0.0`; HKLM hlásí `17.134.0`.
- EXE SHA `192D715124E5996AFAC7E38B90F5F21D8B5F197C71502308A60F6D86EEB67EA7`.
- RuntimeHost SHA `A318A72507EC65471C46B9F0476BB4537266C311B078950C0C67ADDD160DF2F0`.
- Core SHA `2C2BC595B65C5A195CF1DCF04FAF5DA441326DD5673883C30397FA84A35298A1`.
- NativeCore má 854 528 B, SHA
  `13D9C5814D4533BDA0BC1E22C20B1AF9380B0A21C8646456937ED0685B476F21`.
- Nainstalovaná probe potvrdila ABI `0x000D5C00`, 77 138 scénářů,
  462 834 porovnání a 0 rozdílů.

### Další krok

- Auditovat `IsSampleGapResetRequired`, `RecoveryAllowsExperiment` a
  `RecoveryRemainingSeconds`; ověřit callers, DateTime/tick kontrakt,
  absenci duplikátu a skutečný přínos převodu do NativeCore.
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
