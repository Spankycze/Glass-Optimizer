## 17.137.0 - 25. 11. 2026, Dávka 134 vydána a nasazena: historie CPU procesů nativně

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 03:41 +01:
  Source `17.137.0`, VerifiedRelease `17.136.0`, Installed `17.136.0.0`.
- Content commit dávky je `19d1d92`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.136.0`, `sourceVersion=17.137.0`.
- Ověřený Compact má SHA
  `6D851F1A517F87622C764B6A40D99D873F889B9FD06546D79A274F411EF5CBD9`.

### Co bylo dokončeno

- Historie CPU procesů se připravuje během stejného native process snapshot
  průchodu za ABI `0x000D5E00`, crate `13.54.0`. Explicitní opaque handle,
  dvoufázový prepare/commit a retained maska zachovávají jen řádky, které
  aplikace skutečně zpracovala; starší ABI používá původní managed slovník.
- Rust zachovává PID reuse ochranu přes jméno s `.NET OrdinalIgnoreCase`,
  pořadí duplicate PID, nečitelné CPU řádky, clamp na `long.MaxValue` i
  fail-closed chování při zrušení, stale generation nebo chybné délce masky.
  FFI má null/alignment guardy a `catch_unwind`; UI, XAML a vzhled se neměnily.
- Původní probe: 26 364 scalar scenarios a 2 592 řádků živých snapshotů bez
  rozdílů. Nasazená probe potvrdila ABI `0x000D5E00`, `diffs=0` a 2 620
  porovnáních historie. Při 100 průchodech nad 340 procesy klesly alokace
  z 21 512 840 B na 4 342 440 B (přibližně 80 %); čas 1 577,946 ms proti
  1 568,243 ms je v rozsahu šumu, takže se netvrdí zrychlení.
- `rustfmt`, check/Clippy, 4 cílené Rust testy, native build, Debug build,
  CoreTests 116/116 a QualityTests 43/43 prošly. Strict release má ověřený
  `outcome=OK`; finální exit instalace je `0`.

### Nasazení

- Compact `17.136.0` nainstalován `--silent-install` přes běžné UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.136.0.0`; HKLM hlásí `17.136.0`.
- EXE SHA `79B514B75415EB1ECCDE4353027661030943F43E289026AAEC4F55F59027853C`.
- RuntimeHost SHA `026487E1397F24175F0FD977B751CAD2E2F826E8682667D2A4E81412DE55DEC2`.
- Core SHA `5499F409262C15178602B9050A05438A336DF1365F370648A90A0E1204AF891A`.
- NativeCore má 854 528 B, SHA
  `31B8C0B5A573E76D8F1BE1EE7C97BCDB8F99F601BFEEB5249391752FE4DF2BA7`.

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
