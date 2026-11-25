# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:04 +01:
  Source `17.145.0`, VerifiedRelease `17.144.0`, Installed `17.144.0.0`.
- Předchozí release record je `f0cf457`; nové APL2 ABI `0x000D6500` zatím
  nejsou nasazené.

## Co je hotovo

- `APLS1` text summary je nahrazené binárním `APL2` v NativeCore crate `13.61.0`.
  Rust zapisuje little-endian data; C# používá strict decoder s kontrolou
  magic, flagů, délek, sedmi targetů, PID/instance, UTF-8 a trailing dat.
- Raw mode-8 snapshot zůstává v unmanaged bufferu. Sizing, ochrana bufferu,
  managed fallback, `catch_unwind` a redukční algoritmus zůstávají beze změny.
- Probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent a
  4 152 load summary, `diffs=0`. Fixní 384řádkové A/B: summary `361 → 333 B`,
  celé managed/native alokace `309 528 064 → 2 664 064 B` za 3 000 kol.
  Čas není v rozptylu prokázaný jako zlepšení.
- Rust `3/3`, cílené rustfmt/Clippy, forced build se smokes, exporty `467/467`,
  CoreTests `116/116` a QualityTests `43/43` prošly.

## Další krok

1. Po kontrole diffu vytvořit scoped content commit APL2.
2. Spustit strict gate `17.145.0`, SHA-ověřená Compact instalace a read-back
   EXE/Core/RuntimeHost/HKLM, NativeCore hash a runtime ABI `0x000D6500`.
3. Aktualizovat changelog/handoff podle live gate a vytvořit release record commit.

## Známé neblokující odchylky

- API compatibility gate hlásí předchozí baseline drift `54`; baseline ani
  strict gate nebyly měněny.
- Globální `cargo fmt --check` hlásí nezměněné soubory; změněný reducer
  prošel cíleným `rustfmt --check`.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML, vzhled ani hlas neměnit. Žádné diagnostické panely, nové metriky
  ani duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
