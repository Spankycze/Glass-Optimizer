# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 07:22 +01:
  Source `17.140.0`, VerifiedRelease `17.139.0`, Installed `17.139.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact má SHA
  `67B5B4EE26BBF12640EF6CC3007E8400C017545C700142674762AFD159C66829`.
- Dávka je uzavřená content commitem `d2c9c23` a strict checkpointem
  `outcome=OK`, `builtVersion=17.139.0`, `sourceVersion=17.140.0`.
- Instalace proběhla běžnou UAC cestou a skutečně skončila `installerExit=0`.
  EXE/RuntimeHost/Core mají FileVersion `17.139.0.0`, HKLM hlásí `17.139.0`.
  Installer nemá Authenticode podpis; ověřen byl SHA ze strict checkpointu.

## Co je hotovo

- `ServiceCatalogService.ReadRecommendedStartTypes()` čte čtyři cíle přímo
  novým Rust exportem `spanky_query_service_config`, ABI `0x000D6100`,
  crate `13.57.0`. Dosavadní full SCM enumeration s dvěma config dotazy na
  každou službu byla odstraněna.
- Chybějící `CscService` (`1060`) se přeskočí; jiná chyba vrací prázdný
  fail-closed výsledek. Filtrace `0x10/0x20`, start type a chování panelu zůstaly.
- Čtyři A/B smokes: shoda s plným katalogem, 64,8–97,4 → 0,95–1,30 ms,
  736 328 → 18 400 B current-thread alokací.
- `cargo check`, 9 cílených Rust testů, Clippy, native/.NET build,
  CoreTests 116/116, QualityTests 43/43 a service-targets-read-smoke prošly.
- EXE SHA `32305CDA99906DAAFEFB07523F06F69EC8D38F5F5DB50A1807B878F83E311423`;
  RuntimeHost `F18D1B3939F5912C484818D53E309B7E5781583BA67731E677C723537CA37FDD`;
  Core `95B127029014E56D38AEC41DAD53C2E187630B59A9FD29A6F72D67617243DA95`.
  NativeCore má 886 272 B, SHA
  `2019898979ED37C34B8B96293A3CBA2BB88E14C9B78A1E79E9DA7FA7301A27CC`.

## Další krok

1. Auditovat další měřený hot path kompletní optimalizace; ověřit callers,
   vstupy/výstupy, duplicitu v NativeCore a skutečný přínos. Odmítnutí musí
   stát na měření obou implementací; textová pravidla nad drženým stringem
   neportovat jen pro čas.
2. Implementovat nejmenší bezpečnou úplnou opravu s parity a managed fallbackem.
   Žádné nové testovací soubory ani rozšiřování fixního 116testového allowlistu.
3. Scoped commit, strict release, SHA-ověřená instalace a record commit.
   Debloater až nakonec; DNS a bufferblot mimo cyklus.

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
