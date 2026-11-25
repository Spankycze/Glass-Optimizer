## 17.140.0 - 25. 11. 2026, cílené SCM čtení vydáno a nasazeno

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 07:22 +01:
  Source `17.140.0`, VerifiedRelease `17.139.0`, Installed `17.139.0.0`.
- Content commit je `d2c9c23`; strict checkpoint má `outcome=OK`,
  `builtVersion=17.139.0`, `sourceVersion=17.140.0`.
- Ověřený Compact má SHA
  `67B5B4EE26BBF12640EF6CC3007E8400C017545C700142674762AFD159C66829`.

### Co bylo dokončeno

- Panel čtyř doporučených služeb už neenumeruje celé SCM. Nový Rust export
  `spanky_query_service_config` za ABI `0x000D6100`, crate `13.57.0`, čte
  přímo konfiguraci `CscService`, `DiagTrack`, `MapsBroker` a `StorSvc`.
- Chybějící služba `1060` se přeskočí; jiná chyba zůstává fail-closed. Starý
  full snapshot a jeho C# plumbing byly odstraněny. UI/XAML a power plán se
  neměnily; žádná služba se nemění.
- Čtyři A/B smokes potvrdily shodu s plným katalogem. Cílené čtení kleslo
  z 64,8–97,4 ms na 0,95–1,30 ms a current-thread alokace z 736 328 B na
  18 400 B.
- `cargo check`, 9 cílených Rust testů, Clippy, native build, .NET build,
  CoreTests 116/116, QualityTests 43/43 a service-targets-read-smoke prošly.

### Nasazení

- Instalátor skutečně skončil `installerExit=0`. Není Authenticode podepsaný;
  přijetí stálo na SHA ze strict checkpointu. Dočasný wrapper byl odstraněn.
- EXE/RuntimeHost/Core mají FileVersion `17.139.0.0`; HKLM hlásí `17.139.0`.
- EXE SHA `32305CDA99906DAAFEFB07523F06F69EC8D38F5F5DB50A1807B878F83E311423`.
- RuntimeHost SHA `F18D1B3939F5912C484818D53E309B7E5781583BA67731E677C723537CA37FDD`.
- Core SHA `95B127029014E56D38AEC41DAD53C2E187630B59A9FD29A6F72D67617243DA95`.
- NativeCore má 886 272 B, SHA
  `2019898979ED37C34B8B96293A3CBA2BB88E14C9B78A1E79E9DA7FA7301A27CC`.

### Další krok

- Pokračovat v kompletní optimalizaci dalším měřeným hot path; nejprve
  ověřit callers, vstupy/výstupy, duplicitu v NativeCore a reálný přínos.
  Odmítnutý kandidát musí mít naměřené obě implementace.
- Implementovat nejmenší bezpečnou úplnou opravu, ověřit parity a stávající
  cílené testy, pak scoped commit, strict release, instalace a record commit.
  Debloater až nakonec; DNS a bufferblot mimo cyklus.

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
