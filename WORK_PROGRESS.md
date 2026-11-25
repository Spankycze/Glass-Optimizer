## 17.146.0 - 25. 11. 2026, přímá native APL2 enumerace

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:39 +01:
  Source `17.146.0`, VerifiedRelease `17.145.0`, Installed `17.145.0.0`.
- Poslední vydání je `17.145.0` (`aae97b9`, record `9da78ab`), runtime ABI
  `0x000D6500`. Nová dávka ještě není vydaná ani nainstalovaná.

### Co bylo dokončeno

- NativeCore crate `13.62.0`, ABI `0x000D6600`: nový export
  `spanky_get_adaptive_process_load_summary_binary` během stejné mode-8
  enumerace posílá řádky přímo do `AdaptiveProcessLoadAccumulator`.
- Produkce tím odstranila cestu textový snapshot → parser → reducer → `APL2`.
  Raw snapshot a reducer zůstávají pro fallback/probe; obě cesty sdílejí
  accumulator, effective-name logiku, retained masku a prepare/commit lifecycle.
- C# volá direct export se dvěma sizing attempts, grow-only hintem a strict
  `APL2` dekodérem. Managed fallback, buffer bounds a `catch_unwind` zůstávají.

### Ověření

- Probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent a
  4 152 load summary, `diffs=0`; direct boundaries, stale guard i fallback prošly.
- Živé 96průchodové A/B: legacy `1 141,90 ms`, direct `939,16 ms`; odstraněný
  textový payload `1 155 240 B`. Nejde o tvrzení o zrychlení celé aplikace.
- Rust `3/3`, cílené rustfmt/Clippy, `build-test.ps1 -Force` se smokes,
  exporty `468/468`, CoreTests `116/116` a QualityTests `43/43` prošly.
- API compatibility gate hlásí předchozí baseline drift `54`; baseline neměněn.

### Další krok

1. Scopovaný content commit, strict release gate pro `17.146.0`, kontrola hashe
   Compact installeru, autorizovaná instalace a read-back EXE/Core/RuntimeHost,
   HKLM, NativeCore SHA a ABI `0x000D6600`.
2. Po úspěšném gate Source automaticky postupuje na `17.147.0`; vytvořit release
   record a přepsat řádek 1 tohoto souboru na aktuální Source.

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
