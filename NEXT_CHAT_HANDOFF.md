# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 09:21 +01:
  Source `17.142.0`, VerifiedRelease `17.141.0`, Installed `17.141.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Content commit `aa1f2c4`; strict checkpoint má `outcome=OK`,
  `builtVersion=17.141.0`, `sourceVersion=17.142.0`. Gate trval 123,46 s.
- Ověřený Compact má SHA
  `92F08DCD0169C9A32AC4C50E2503B895E64EE4760AAF1D5749E34E52C60436B9`.
- Instalace proběhla běžnou UAC cestou a skončila `installerExit=0`.
  EXE/RuntimeHost/Core mají FileVersion `17.141.0.0`, HKLM hlásí `17.141.0`.
  Installer nemá Authenticode podpis; ověřen byl SHA ze strict checkpointu.

## Co je hotovo

- Native process snapshot režimů `3` a `8` už nepotřebuje druhý Toolhelp
  průchod pro počty vláken. `SYSTEM_PROCESS_INFORMATION` dodává
  `NumberOfThreads` spolu s working setem v jediném
  `NtQuerySystemInformation` snapshotu. Původní per-process a Toolhelp fallback
  zůstávají jako záložní cesta při selhání systémového snapshotu.
- Finální A/B, 40 průchodů: mode `3` `38,113 → 11,164 ms` (`3,41×`), mode `8`
  `38,181 → 10,232 ms` (`3,73×`). Režimy `6/7` vracejí nulový thread count.
  Mode-`3` parity probe měla 9 330/9 330 shodných řádků; přechodné rozdíly
  mode `8` se při opakovaném čtení stejného PID vyrovnaly.
- ABI `0x000D6100`, C# wrappery, UI, XAML, vzhled, power plán a Windows se
  neměnily. `cargo check`, clippy, cílené Rust testy 9/9, full smoke,
  CoreTests 116/116 a QualityTests 43/43 prošly.
- Nainstalovaná NativeCore DLL má 886 784 B a SHA
  `49F4FF624AC32C4C0D8831D33EC7FB1758052D522D4E0C6371ACB154AF88E24E`;
  shoduje se s `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll`.

## Další krok

1. Auditovat další měřený hot path kompletní optimalizace; ověřit callers,
   vstupy/výstupy, duplicitu v NativeCore a skutečný přínos. Odmítnutí musí
   stát na měření obou implementací; textová pravidla nad drženým stringem
   neportovat jen pro čas.
2. Po změně Rust zdroje používat u `build-test.ps1` existující `-Force`; běžný
   cache v tomto cyklu nepoznal změnu native source a vrátil `CACHE_HIT`.
3. Implementovat nejmenší bezpečnou úplnou opravu s parity a managed fallbackem.
   Žádné nové testovací soubory ani rozšiřování fixního 116testového allowlistu.
4. Scoped commit, strict release, SHA-ověřená instalace a record commit.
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
