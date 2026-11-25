## 17.147.0 - 25. 11. 2026, po vydání přímé APL2 enumerace

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:53 +01:
  Source `17.147.0`, VerifiedRelease `17.146.0`, Installed `17.146.0.0`.
- Content commit `d72190a`; release `17.146.0` je vydaný a nainstalovaný.
  Source obsahuje jen automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.62.0`, ABI `0x000D6600`:
  `spanky_get_adaptive_process_load_summary_binary` posílá řádky stejné mode-8
  enumerace přímo do `AdaptiveProcessLoadAccumulator` a ten zapisuje `APL2`.
- Produkce odstranila textový snapshot → parser → reducer. Raw snapshot a starý
  reducer zůstávají pro managed fallback/probe; pořadí, effective names, counters,
  targety, retained maska a prepare/commit lifecycle jsou sdílené.
- C# používá direct export se dvěma sizing attempts, grow-only hintem a strict
  `APL2` dekodérem. Managed fallback, buffer bounds a `catch_unwind` zůstávají.

### Ověření a nasazení

- Probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent a
  4 152 load summary, `diffs=0`; boundaries, stale guard i fallback prošly.
- Živé 96průchodové A/B: legacy `1 141,90 ms`, direct `939,16 ms`; odstraněný
  textový payload `1 155 240 B`. Nejde o tvrzení o zrychlení celé aplikace.
- Rust `3/3`, cílené rustfmt/Clippy, forced build se smokes, exporty `468/468`,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict gate `RELEASE_OK` za `129,96 s`, end-to-end `160,55 s`; 24/24 readonly
  Core a 43/43 Quality v bráně, full/UI/service smokes prošly.
- Compact installer SHA
  `C2820E9CE2DDCC024F17CF96845823E37A1560F25D79005F6F09C44756A157A0`.
- Read-back: EXE/Core/RuntimeHost `17.146.0.0`, HKLM `17.146.0`, NativeCore SHA
  `CB96E1D81599EE2F9AB40726FDFF8E95BA33F32A70CD18C511974CA21EA5E619`,
  runtime ABI `0x000D6600`.

### Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

### Známé neblokující odchylky

- API compatibility gate hlásí předchozí baseline drift `54`; baseline neměněn.
- Strict gate zaznamenal jedno varování smoke timingu `software-updater`
  (`11 173 ms` proti limitu `9 210 ms`), ale `RELEASE_OK` i perf history prošly.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML, vzhled ani hlas neměnit. Žádné diagnostické panely, nové metriky
  ani duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb
  či browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
