## 17.136.0 - 25. 11. 2026, Dávka 133 uzavřená: AI smoothness recovery nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 02:22 +01:
  Source `17.136.0`, VerifiedRelease `17.135.0`, Installed `17.135.0.0`.
- Content commit dávky je `6d15acc`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.135.0`, `sourceVersion=17.136.0`.
- Ověřený Compact má SHA
  `6DAA252C69487C193BCE18C7432917B4CFB1E0BC0BBA3932925FCF285C559B8C`.

### Co bylo dokončeno

- `IsSampleGapResetRequired`, `RecoveryAllowsExperiment` a
  `RecoveryRemainingSeconds` delegují do `AiSmoothnessRecoveryPolicy`.
  Rust modul `ai_smoothness.rs` používá ABI `0x000D5D00`, crate `13.53.0`,
  tři scalar exporty bez pointerů a `unsafe`; FFI je chráněn `catch_unwind`.
- Zachována přesná ticks aritmetika, tři poklidové vzorky, `DateTime.MinValue`
  sentinel, budoucnost, `TimeSpan` hranice, `Math.Ceiling` a saturace kladného
  konečného přetečení `double -> int` na `int.MaxValue`. Neplatné raw výpočty
  vrací `-1`; C# přepne na původní managed rozhodnutí.
- Sampling, PDH, recovery state transitions, JSON, české texty, XAML a vzhled
  zůstávají beze změny.
- Differential probe: 77 138 pressure scénářů / 462 834 porovnání a 21 772
  recovery scénářů / 174 150 porovnání, celkem 636 984 bez rozdílů.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.

### Nasazení

- Strict release `17.135.0` prošel za `118,21 s`; Compact nainstalován
  `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.135.0.0`; HKLM hlásí `17.135.0`.
- EXE SHA `CB7D5C92D99ACAE0CC715961CD964671F09CE017DBC2F428D0F8263A0EDAB678`.
- RuntimeHost SHA `9709D513C2DF926037ADE76F8BFF383DEFBEE968845D3D30864A4B69DB047FDA`.
- Core SHA `E39D3BF11412A5ED36AD5BEDA1AF68FD775138B3702853C4B2F2EEA6874CCECF`.
- NativeCore má 854 528 B, SHA
  `165FC9FE0C4BD75E6E6E537EEDCF535A556ABF0E910D124B6721C8C881B1F576`.
- Nainstalovaná probe potvrdila ABI `0x000D5D00`, 636 984 porovnání a 0 rozdílů.

### Další krok

- Auditovat další čistý numerický/state-machine řez v AI Performance Engine;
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
