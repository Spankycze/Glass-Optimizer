## 17.141.0 - 25. 11. 2026, opakované čtení neplatného AI journalu vydáno a nasazeno

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 08:04 +01:
  Source `17.141.0`, VerifiedRelease `17.140.0`, Installed `17.140.0.0`.
- Content commit je `4d37607`; strict checkpoint má `outcome=OK`,
  `builtVersion=17.140.0`, `sourceVersion=17.141.0`.
- Ověřený Compact má SHA
  `02FBFECA20494CCEECBBCCC77F57506277836A29E869FC91630CAA591908A268`.

### Co bylo dokončeno

- Legacy owner `epic` v journalu není v aktuálním allowlistu, takže journal
  zůstává fail-closed odmítnutý. Dosud se stejný neplatný obsah minutu po minutě
  znovu četl pod lease, parsoval a zapisoval stack trace do logu.
- RuntimeHost teď drží samostatný metadata stamp deterministicky odmítnutého
  journalu. Při minutovém retry změní existenci, délku nebo `LastWriteTimeUtc`;
  jen pak proběhne původní leased validace. Stamp platného journalu, ownership
  a write-conflict guard zůstávají oddělené.
- Cache se týká jen `InvalidDataException`, `JsonException` a
  `DecoderFallbackException`. Přechodné I/O chyby a chyby zápisu ponechávají
  dosavadní minutový retry. Explicitní uživatelská obnova journal vždy načte
  znovu. Allowlist, journal, UI, XAML, power plán a Windows se neměnily.
- Před opravou produkční logy měly 72 stejných chyb za 71 minut;
  `journalMaxMs` dosahoval 31,956 ms a tvořil 83–99 % nejhoršího ticku.
- Debug build, full smoke, CoreTests 116/116 a QualityTests 43/43 prošly.
  Strict release gate v17.140.0 skončil `outcome=OK`.

### Nasazení a produkční ověření

- SHA-ověřený instalátor skutečně skončil `installerExit=0` běžnou UAC cestou.
  Není Authenticode podepsaný; přijetí stálo na SHA ze strict checkpointu.
- EXE/RuntimeHost/Core mají FileVersion `17.140.0.0`; HKLM hlásí `17.140.0`.
- EXE SHA `4876D49C4199243C9884507101BFED89E18BF444A7B9140D8FC2F363736CDE53`.
- RuntimeHost SHA `6A2A263384BD25B8B087D51AFECDFE67354D270001F0486E49ED31E4FB4F823E`.
- Core SHA `D265F4F8D57172D16F659898A6920FF3AC72B7F4FF033207329CD1198190BF9F`.
- NativeCore má 886 272 B, SHA
  `2019898979ED37C34B8B96293A3CBA2BB88E14C9B78A1E79E9DA7FA7301A27CC`.
- Po startu nového hosta byla jediná inicializační chyba v `08:03:41.536`.
  Během dalších 150s při neměnném journalu nepřibyl žádný výskyt; celkový
  počet zůstal 1513. Tím je opakované I/O/JSON/logování v produkci potlačeno.

### Další krok

- Pokračovat v kompletní optimalizaci dalším měřeným hot path; nejprve
  ověřit callers, vstupy/výstupy, duplicitu v NativeCore a reálný přínos.
  Odmítnutý kandidát musí mít naměřené obě implementace.
- Periodické Task Scheduler skeny jsou už cacheované a single-flight; při
  ~30minutním rytmu představují pouze několik sekund CPU za den, takže bez
  měření není důvod zhoršovat freshness.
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
