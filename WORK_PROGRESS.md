## 17.138.0 - 25. 11. 2026, Dávka 135 vydána a nasazena: adaptive historie CPU procesů sloučena s native snapshotem

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 04:43 +01:
  Source `17.138.0`, VerifiedRelease `17.137.0`, Installed `17.137.0.0`.
- Content commity dávky jsou `93c3b4a` a `58bce47`; strict release má checkpoint
  `outcome=OK`, `builtVersion=17.137.0`, `sourceVersion=17.138.0`.
- Ověřený Compact má SHA
  `2E401960A2F9F6C46AD8FBA4885771AD9E444BAE6D9B54A288D8A79174094F55`.

### Co bylo dokončeno

- Adaptive historie CPU procesů je sloučena s native process snapshotem za ABI
  `0x000D5F00`, crate `13.55.0`. Jeden enumeration pass resolvuje jméno,
  předchozí CPU ticks a bezpečné reuse jména; C# už nevede druhou slovníkovou
  historii ani její lookup/swap. Starší ABI používá původní managed fallback.
- Režim `8` zachovává system-wide thread enumeration režimu `3`. Reuse se ruší
  při neporovnatelném okně, periodickém refresh, foreground PID, nečitelném nebo
  klesajícím CPU counteru. Explicitní reset a fail-closed snapshot/commit čistí
  historii; retained maska má přesnou délku i při zmenšeném snapshotu.
- Differential probe porovnala 35 580 scalar scénářů a 5 176 řádků živé historie
  bez rozdílů. Při 48 průchodech nad 334 procesy klesly adaptive alokace
  z 9 681 880 B na 2 097 064 B (přibližně 78 %); čas 2 099,557 ms proti
  2 089,759 ms je v rozsahu šumu, takže se netvrdí zrychlení.
- `rustfmt`, check/Clippy, 6 cílených Rust testů, native build, .NET buildy,
  CoreTests 116/116 a QualityTests 43/43 prošly. Strict release trval 131,34 s.

### Nasazení

- Compact `17.137.0` nainstalován `--silent-install` přes běžné UAC, exit `0`.
- EXE, RuntimeHost i Core mají FileVersion `17.137.0.0`; HKLM hlásí `17.137.0`.
- EXE SHA `528E31688BDD25672F55928BCB123F23BA10E6BB8F18F631749351AC2470FFCB`.
- RuntimeHost SHA `0C4EDB000325235C0E7C04709BE0C94D051D91B0A0D3FEAE9286E8C6C3BD7262`.
- Core SHA `F00139630D8662521CCB703ADE94562D106A29B971635F9D443B887EDC6CA932`.
- NativeCore má 855 552 B, SHA
  `A5E30C2C2D99BAADDA02737504051345FA218DEB04352A67241C1EDA77F45ACE`.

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
