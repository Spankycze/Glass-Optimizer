# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 01:31 +01:
  Source `17.133.0`, VerifiedRelease `17.132.0`, Installed `17.132.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `011B871A02AC0ED391B2C58EA572A2EBCFE7A59F864BF0680211ECA005AE17B8`.
- Dávka 130 je uzavřená content commitem `dad453a`, strict release
  `outcome=OK` pro `17.132.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- Redukce ping latence je v `network_latency.rs`: min/average/max/jitter/loss
  z už měřených RTT a početů. ABI `0x000D5A00`, crate `13.50.0`, 40bajtový
  `repr(C)` výstup, pointer guards a `catch_unwind`; C# má managed fallback.
- Zachována je .NET semantika `NaN`, signed zero, prázdného výsledku i jitter `0`
  u jednoho vzorku. Ping, cache, semafory, časování a síťové I/O zůstávají managed.
- Probe: 50 019 scénářů, 750 305 porovnání, 0 rozdílů, 19 hraničních vstupů,
  12 raw guardů, sedm wrapper guardů a tři fallback cesty.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. Strict release trval `118,90 s`.
- Nasazené EXE/RuntimeHost/Core mají `17.132.0.0`, HKLM `17.132.0`.
  EXE SHA `3BAFA74A27AE830E1658E578248D1ECB8DAD8BC4BEC8B1F1861C035496DE91F3`;
  RuntimeHost `178270BE61DFE75FE49B1F9A904B265E28C4130197F51EDF05B89E4C4A5DA78E`;
  Core `8539B3C44F9B742DDB497B31F2ACA38426738BCDC97AAD2AC1BCF6286AB736DB`.
  NativeCore má 853 504 B, SHA
  `A5B7BA92FF69E19F57DBF52043909A2C652B72DCD96986101701A2E91B42C595`;
  nainstalovaná probe potvrdila ABI `0x000D5A00` a 180 305/180 305 paritu.

## Další krok

1. Vybrat další skutečné computation/state-machine jádro. První kandidát je
   NIC A/B score/verdict v `MainWindow.PowerNetwork.NicAdvanced.cs`; nejprve
   ověřit callers, paritu, absenci duplikátu a přínos.
2. Implementovat native-first s kompletním managed fallbackem a differential
   probe; používat stávající cílené testy, žádné nové testovací soubory.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a veškerý `MainWindow*` code-behind = vzhled. Žádné UI redesign,
  diagnostické panely, nové metriky ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
