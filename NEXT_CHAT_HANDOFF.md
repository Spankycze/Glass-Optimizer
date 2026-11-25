# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:53 +01:
  Source `17.147.0`, VerifiedRelease `17.146.0`, Installed `17.146.0.0`.
- Content commit `d72190a`; `17.146.0` je vydáno a nainstalováno. Source má
  jen automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.62.0`, ABI `0x000D6600`:
  `spanky_get_adaptive_process_load_summary_binary` během stejné mode-8
  enumerace posílá řádky přímo do `AdaptiveProcessLoadAccumulator`.
- Produkce nevytváří textový snapshot ani jej znovu neparsuje. Raw snapshot
  a starý reducer zůstávají pro managed fallback a probe; sdílené jsou pořadí,
  effective names, counters, targety, retained maska a prepare/commit lifecycle.
- C# používá direct export se dvěma sizing attempts, grow-only hintem a strict
  `APL2` dekodérem. Managed fallback, buffer bounds a `catch_unwind` zůstávají.
- Probe: 4 096 scénářů, `diffs=0`; boundaries, stale guard i fallback prošly.
  Živé 96průchodové A/B: legacy `1 141,90 ms`, direct `939,16 ms`; odstraněný
  textový payload `1 155 240 B`. Nejde o zrychlení celé aplikace.
- Rust `3/3`, forced build se smokes, exporty `468/468`, CoreTests `116/116`,
  QualityTests `43/43`. Strict gate `RELEASE_OK` za `129,96 s`, end-to-end
  `160,55 s`; readonly Core `24/24`, Quality `43/43` i release smokes prošly.
- Compact installer SHA
  `C2820E9CE2DDCC024F17CF96845823E37A1560F25D79005F6F09C44756A157A0`.
- Read-back: EXE/Core/RuntimeHost `17.146.0.0`, HKLM `17.146.0`, NativeCore SHA
  `CB96E1D81599EE2F9AB40726FDFF8E95BA33F32A70CD18C511974CA21EA5E619`,
  runtime ABI `0x000D6600`.

## Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; změnu doložit stávajícím probe,
   cílenými testy, scopovaným commitem a strict release.

## Známé neblokující odchylky

- API compatibility gate hlásí předchozí baseline drift `54`; baseline ani
  strict gate nebyly měněny. Globální formatter hlásí nezměněné soubory;
  cílené formátování změněných Rust souborů prošlo.
- Strict gate zaznamenal varování smoke timingu `software-updater`
  (`11 173 ms` proti limitu `9 210 ms`); `RELEASE_OK` i perf history prošly.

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
