# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 02:22 +01:
  Source `17.136.0`, VerifiedRelease `17.135.0`, Installed `17.135.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `6DAA252C69487C193BCE18C7432917B4CFB1E0BC0BBA3932925FCF285C559B8C`.
- Dávka 133 je uzavřená content commitem `6d15acc`, strict release
  `outcome=OK` pro `17.135.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- `IsSampleGapResetRequired`, `RecoveryAllowsExperiment` a
  `RecoveryRemainingSeconds` jsou v `ai_smoothness.rs` za ABI `0x000D5D00`,
  crate `13.53.0`. Tři scalar exporty nemají pointery ani `unsafe`; FFI používá
  `catch_unwind` a neplatný raw výsledek vrací `-1` do managed fallbacku.
- Rust zachovává tři poklidové vzorky, `DateTime.MinValue` sentinel, budoucnost,
  `TimeSpan` hranice, `Math.Ceiling` i saturaci kladného konečného přetečení
  `double -> int` na `int.MaxValue`. Sampling, PDH, JSON, texty, XAML a vzhled
  zůstávají beze změny.
- Probe: 77 138 pressure scénářů / 462 834 porovnání a 21 772 recovery
  scénářů / 174 150 porovnání, celkem 636 984 bez rozdílů. Zahrnuto je
  27 138 hraničních vstupů, 10 raw guardů a tři fallback cesty; stejný výsledek
  potvrdila i nainstalovaná DLL.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. Strict release trval `118,21 s`.
- Nasazené EXE/RuntimeHost/Core mají FileVersion `17.135.0.0`, HKLM `17.135.0`.
  EXE SHA `CB7D5C92D99ACAE0CC715961CD964671F09CE017DBC2F428D0F8263A0EDAB678`;
  RuntimeHost `9709D513C2DF926037ADE76F8BFF383DEFBEE968845D3D30864A4B69DB047FDA`;
  Core `E39D3BF11412A5ED36AD5BEDA1AF68FD775138B3702853C4B2F2EEA6874CCECF`.
  NativeCore má 854 528 B, SHA
  `165FC9FE0C4BD75E6E6E537EEDCF535A556ABF0E910D124B6721C8C881B1F576`.

## Další krok

1. Auditovat další čistý numerický/state-machine řez v AI Performance Engine;
   nejprve ověřit callers, vstupy/výstupy, duplicitu v NativeCore a měřitelný
   přínos. Textová pravidla nad drženým stringem neportovat jen pro čas.
2. Implementovat nejmenší kompletní native-first řez s přesným managed
   fallbackem a rozšířit stávající differential probe; žádné nové testovací
   soubory ani rozšiřování fixního 116testového allowlistu.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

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
