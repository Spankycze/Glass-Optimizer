## 17.134.0 - 25. 11. 2026, Dávka 131 uzavřená: NIC A/B verdikt nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 01:42 +01:
  Source `17.134.0`, VerifiedRelease `17.133.0`, Installed `17.133.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `CC8C83EDFE2C6377E245F0D49C3129A95FE8118FE1749FB0875271833A4F2A6E`.
- Content commit dávky je `8d41509`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.133.0`, `sourceVersion=17.134.0`.

### Co bylo dokončeno

- `nic_ab.rs` přebírá avg/jitter/loss baseline a trial a vrací oba score,
  požadovaný zisk a finální verdict. ABI `0x000D5B00`, crate `13.51.0`,
  32bajtový `repr(C)` výstup, pointer guard a `catch_unwind`.
- Jeden native-first export nahrazuje dvě stejné C# implementace pro advanced
  NIC toggles a interrupt affinity. Score, 3% gain s dolní hranicí 0,5,
  loss veto, `NaN`, infinity, signed zero a pořadí aritmetiky zůstávají stejné.
- C# má přesný managed fallback pro starší ABI, chybějící export a nedostupný
  NativeCore. Síťová měření, mutace, restart adaptérů, rollback a read-back
  zůstávají managed; XAML a vzhled se neměnily.
- Differential probe: 50 021 scénářů, 600 268 porovnání, 0 rozdílů,
  21 hraničních vstupů, tři raw guardy a tři fallback cesty.
- `rustfmt`, `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings`,
  native build, Debug build, CoreTests 116/116 a QualityTests 43/43 prošly.

### Nasazení

- Strict release `17.133.0` prošel za `116,17 s`; Compact nainstalován
  `--silent-install` přes UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.133.0.0`; HKLM hlásí `17.133.0`.
- EXE SHA `37B971E1ED9C0ED1332246A904350F9F59BF6737D54207E4943D287B49BC488A`.
- RuntimeHost SHA `691F7C20D7590C65ED697B90150CB18DBB7419910EFBBCA08C0A797B3732AE97`.
- Core SHA `7E1857C739D93DB2BF38FD5EB8569BB211A206EC021A12B5BE9580DC0A946238`.
- NativeCore má 854 016 B, SHA
  `F78D565640688CE695036A71561648B24D12ABA8EFA60D50B03DD5711A1DE024`.
- Nainstalovaná probe potvrdila ABI `0x000D5B00` a 144 268/144 268 paritu.

### Další krok

- Vybrat další skutečné computation/state-machine jádro. Před portem znovu
  ověřit callers, vstupy/výstupy, absenci duplikátu, parity contract a přínos.
- Implementovat native-first s kompletním managed fallbackem a differential
  probe; používat stávající cílené testy, žádné nové testovací soubory.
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
