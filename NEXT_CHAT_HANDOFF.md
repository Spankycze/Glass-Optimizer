# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 20:10 +01:
  Source `17.146.0`, VerifiedRelease `17.145.0`, Installed `17.145.0.0`.
- APL2 content commit je `aae97b9`. Strict gate skončil `RELEASE_OK`
  (`121,73 s`, end-to-end `150,69 s`). Compact installer SHA:
  `8523E801CD1CAD828A45CBF98BCE27A9E932747FCF0622A818E196E1F1417949`.
- Nainstalované EXE/Core/RuntimeHost jsou `17.145.0.0`, HKLM `17.145.0`.
  NativeCore SHA `70E27A300B348A9946F8751725D85E8F4DC46AF71010FAA7A2BC972AEC23C7AA`,
  runtime ABI `0x000D6500`.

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
  CoreTests `116/116` a QualityTests `43/43` prošly. Release je nainstalovaný
  a read-back EXE/Core/RuntimeHost/HKLM/hash/ABI je ověřený.

## Další krok

1. Vybrat další měřitelnou NativeCore dávku; nejbližší kandidát je přímá
   native APLS enumerace/redukce, která odstraní i raw snapshot UTF-8 round-trip.
2. Před změnou zachovat managed fallback a parity contract; změnu doložit
   existujícím probe, cílenými testy, scopovaným commitem a strict gate.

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
