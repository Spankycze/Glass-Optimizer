# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 08:04 +01:
  Source `17.141.0`, VerifiedRelease `17.140.0`, Installed `17.140.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact má SHA
  `02FBFECA20494CCEECBBCCC77F57506277836A29E869FC91630CAA591908A268`.
- Dávka je uzavřená content commitem `4d37607` a strict checkpointem
  `outcome=OK`, `builtVersion=17.140.0`, `sourceVersion=17.141.0`.
- Instalace proběhla běžnou UAC cestou a skutečně skončila `installerExit=0`.
  EXE/RuntimeHost/Core mají FileVersion `17.140.0.0`, HKLM hlásí `17.140.0`.
  Installer nemá Authenticode podpis; ověřen byl SHA ze strict checkpointu.

## Co je hotovo

- `AiThirdPartyIdleAutomationService` už nečte, neparsuje a nezaloguje stejný
  deterministicky neplatný owner journal minutu po minutě. Drží samostatný
  rejection stamp existence, délky a času zápisu; změna souboru znovu pustí
  původní leased validaci.
- Cache se týká jen chyb obsahu (`InvalidDataException`, `JsonException`,
  `DecoderFallbackException`). Transientní I/O a chyby zápisu zachovávají
  minutový retry. Explicitní obnova journal vždy reloaduje. Poslední validovaný
  journal, missing-file fail-closed pravidla a ownership guard zůstávají beze změny.
- Před opravou: 72 stejných chyb za 71 minut, `journalMaxMs` až 31,956 ms,
  83–99 % nejhoršího ticku. Po nasazení: jediná inicializační chyba v
  `08:03:41.536`, během dalších 150s nulové opakování při neměnném journalu.
- Debug build, full smoke, CoreTests 116/116, QualityTests 43/43 a strict
  release gate prošly. UI, XAML, vzhled, power plán a Windows se neměnily.
- EXE SHA `4876D49C4199243C9884507101BFED89E18BF444A7B9140D8FC2F363736CDE53`;
  RuntimeHost `6A2A263384BD25B8B087D51AFECDFE67354D270001F0486E49ED31E4FB4F823E`;
  Core `D265F4F8D57172D16F659898A6920FF3AC72B7F4FF033207329CD1198190BF9F`.
  NativeCore má 886 272 B, SHA
  `2019898979ED37C34B8B96293A3CBA2BB88E14C9B78A1E79E9DA7FA7301A27CC`.

## Další krok

1. Auditovat další měřený hot path kompletní optimalizace; ověřit callers,
   vstupy/výstupy, duplicitu v NativeCore a skutečný přínos. Odmítnutí musí
   stát na měření obou implementací; textová pravidla nad drženým stringem
   neportovat jen pro čas.
2. Task Scheduler inventory je už native-first, cache 5/30 minut a single-flight.
   Produkce skenuje přibližně každých 30 minut za 75–79 ms; bez dalšího důkazu
   nezvyšovat TTL na úkor freshness.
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
