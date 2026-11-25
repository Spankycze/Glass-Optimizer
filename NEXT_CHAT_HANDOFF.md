# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:39 +01:
  Source `17.146.0`, VerifiedRelease `17.145.0`, Installed `17.145.0.0`.
- Poslední vydání je `17.145.0` (`aae97b9`, record `9da78ab`), runtime ABI
  `0x000D6500`. Nová dávka `17.146.0` ještě není vydaná ani nainstalovaná.

## Co je hotovo

- NativeCore crate `13.62.0`, ABI `0x000D6600`:
  `spanky_get_adaptive_process_load_summary_binary` během stejné mode-8
  enumerace posílá řádky přímo do `AdaptiveProcessLoadAccumulator`.
- Produkce nevytváří textový snapshot ani jej znovu neparsuje. Raw snapshot
  a starý reducer zůstávají pro managed fallback a probe; sdílené jsou pořadí,
  effective names, counters, targety, retained maska a prepare/commit lifecycle.
- C# používá direct export se dvěma sizing attempts, grow-only hintem a strict
  `APL2` dekodérem. Managed fallback, buffer bounds a `catch_unwind` zůstávají.
- Probe: 4 096 scénářů, 5 860 counter, 7 624 coverage, 22 096 percent a
  4 152 load summary, `diffs=0`; boundaries, stale guard i fallback prošly.
- Živé 96průchodové A/B: legacy `1 141,90 ms`, direct `939,16 ms`; odstraněný
  textový payload `1 155 240 B`. Nejde o tvrzení o zrychlení celé aplikace.
- Rust `3/3`, cílené rustfmt/Clippy, forced build se smokes, exporty `468/468`,
  CoreTests `116/116` a QualityTests `43/43` prošly.

## Další krok

1. Zkontrolovat dokumentační diff, EOL a aktuální dirty sadu; vytvořit scopovaný
   content commit pro `17.146.0`.
2. Spustit strict gate, zkontrolovat SHA Compact installeru, provést autorizovanou
   instalaci a read-back EXE/Core/RuntimeHost/HKLM/NativeCore SHA/ABI `0x000D6600`.
3. Po automatickém bumpu Source na `17.147.0` vytvořit release record a změnit
   řádek 1 `WORK_PROGRESS.md` na `17.147.0`.

## Známé neblokující odchylky

- API compatibility gate hlásí předchozí baseline drift `54`; baseline ani
  strict gate nebyly měněny. Globální formatter hlásí nezměněné soubory;
  cílené formátování změněných Rust souborů prošlo.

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
