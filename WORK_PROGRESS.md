## 17.143.0 - 25. 11. 2026, vydáno a nasazeno 17.142.0

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 17:17 +01:
  Source `17.143.0`, VerifiedRelease `17.142.0`, Installed `17.142.0.0`.
- Content commit `cce992c`; strict gate `RELEASE_OK` za `131,54 s`, checkpoint
  `builtVersion=17.142.0`, `sourceVersion=17.143.0`.
- Compact SHA `315E5916F553B993C4215963EEFC2316FC4B35BF3D97B493E575A8033B1CE353`;
  instalace `--silent-install` skončila `exit=0`. EXE/RuntimeHost/Core mají
  `17.142.0.0`, HKLM `17.142.0`; NativeCore je `891 392 B` a SHA
  `BA33F3A12C191A818CD09682AEF28878703D7B1A7B48008C6B7701064E6141C9`.

### Co bylo dokončeno

- `WindowsModernizerService.ReadSnapshot` používá jeden adapter read i jeden
  service state. Native adapter snapshot je native-first; prázdný výsledek,
  shodné maximální rychlosti, starší ABI nebo chyba zachovávají managed fallback.
- Nový `modernizer_services.rs` za ABI `0x000D6200`, crate `13.58.0`, provádí
  jeden `RegEnumKeyExW` průchod a otevírá pouze relevantní service keys.
  Výstup má pět verdictů; ne-ASCII jména a nepodporovaný `Start` způsobují
  celkový fallback. Root handle se zavírá i při časném fallbacku.
- Odstraněny mrtvé `CountVendorServicesPresent/Tuned` a no-arg
  `HasRssOverrides`; `ReadSnapshot` už nevolá stejné enumerace dvakrát.

### Měření a parita

- Původní `ReadSnapshot`: median `27,9179 ms`, `184 413,4 B`/volání.
- Finální samostatné běhy: `4,6348 ms` / `28 891,4 B` a `4,3487 ms` /
  `28 784,3 B`, tedy `6,02–6,42×` a přibližně o `84,4 %` méně alokací.
- Služební střídané A/B po posledních opravách: `1,14–1,29×`; alokace
  přibližně `48 184 B → 1 600 B` na volání.
- Všech 13 polí snapshotu i vynucený managed fallback: `ServicesEqual=true`,
  `SnapshotEqual=true`.

### Validace

- `cargo check` i `cargo clippy --lib -- -D warnings` prošly bez výstupu;
  `rustfmt` byl aplikován. Filtrovaný Rust test neměl matching cases
  (`0 passed`, `186 filtered out`); runtime parity probe pokrýla skutečný export.
- Forced `build-test.ps1 -Force` prošel: NativeCore 891 392 B, SHA
  `BA33F3A12C191A818CD09682AEF28878703D7B1A7B48008C6B7701064E6141C9`,
  startup smoke, section smoke a quick testy. Pět `NU1510` jsou preexistující.
- Strict gate potvrdil readonly CoreTests 24/24 a QualityTests 43/43; pevný
  CoreTests allowlist byl separátně ověřen 116/116 (24 + 92), staré 3 372 testy neběžely.

### Další krok

1. Pokračovat další měřenou dávkou kompletní optimalizace: auditovat skutečné
   produkční hot pathy, duplicity a NativeCore kandidáty; odmítnutí podložit
   měřením obou implementací.
2. Implementovat nejmenší bezpečnou úplnou opravu s parity a managed fallbackem,
   scoped commit, strict release, SHA-ověřená instalace a record commit.
3. Debloater až nakonec; DNS a bufferblot zůstávají mimo cyklus.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb či
  browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43. Staré 3 372
  testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
