## 17.155.0 - 28. 11. 2026, Rust RuntimeHost adaptive-power orchestrace

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 14:50 +01:
  Source `17.155.0`, VerifiedRelease `17.154.0`, Installed `17.154.0.0`,
  `SourceHasUnreleasedChanges=true`.
- Větev `publish/17.2.0-production`. Lokální scoped commit uložil Rust RuntimeHost,
  `build-runtime-host.ps1` a opravy `process_cpu_history.rs` / `lib.rs` v NativeCore.
- Push, PR, release ani instalace nebyly provedeny; všechny tracked změny jsou uložené lokálně.

### Poslední změny

- `adaptive_power/runtime.rs`: napojení adaptive runtime do FanAgent ticku,
  foreground PID se načte jednou, workload/CPU evidence, EPP přechody, base-heal,
  status a cancellation. Režim se commituje i bez potřebné mutace, pokud jsou
  aktuální hodnoty potvrzené.
- `adaptive_power/ownership.rs`: baseline před zápisem, read-back, rollback a
  manuální override. Klíče journalu se normalizují na lowercase GUID; kolize
  různým case selže jako InvalidData.
- `adaptive_power/sampler.rs`, `epp.rs`, `profile.rs`: process/working-set
  sampler, EPP tuner a profil CPU; odstraněny pouze ověřeně nepoužívané položky.
- `adaptive_power_types.rs`, `native/power.rs`: sdílené status/ownership typy,
  FFI wrappers a sjednocený `AiWorkloadClass`. UTF-16 buffery a načítání symbolů
  používají nulové terminátory.
- `native/Spanky.NativeCore/src/process_cpu_history.rs`: creation FILETIME je
  součástí identity procesu; chybějící nebo změněná identity zruší komparabilitu.
- `native/Spanky.NativeCore/src/lib.rs`: creation time se načítá z GetProcessTimes
  a předává do historie pro režimy 7 i 8.
- `sync.rs`: po 60s čekání na souborový zámek vrací `io::ErrorKind::TimedOut`.
- `build-runtime-host.ps1`: Debug/Release build Cargo binárky
  `SpankyhoOptimizer_RuntimeHost` a kopie jako `SpankyhoOptimizer.RuntimeHost.exe`.
- Druhý lokální commit uložil AI summary reuse, power-plan read-back a health
  publisher; tyto změny nebyly dále upravovány.

### Ověření

- Cílený `rustfmt`, scoped whitespace a oba `cargo check --all-targets`: prošly.
- NativeCore clippy: exit `0`, bez varování. RuntimeHost clippy: exit `0`,
  33 stávajících varování mimo adaptive-power, `native::power` a `sync`.
- NativeCore focused history testy: `6/6`, 169 filtered; bez přírůstku počtu testů.
- RuntimeHost `cargo test --lib`: `0/0`; nemá testy a žádné nebyly přidány.
- `build-test.ps1 -Force`: Debug build `0` chyb / `6` stávajících varování;
  startup a section smokes prošly. `CoreTests` `116/116`; `QualityTests` `43/43`.
- NativeCore Debug/Release build: `4,21 s` / `23,35 s`; RuntimeHost
  `4,30 s` / `40,12 s`.
- Readonly C# i native sondy: Debug `2/2`, Release `2/2`, všechny exit `0`,
  proti nově postavenému NativeCore v odpovídajícím target profilu.
- Debug RuntimeHost SHA-256 `DE26527A3EE3F60FC9A154C3C22574DA0EFFC50D0D96199C93D8ACA81C4DE507`;
  Release `E00F5AABFC12B46271AB2DD22465ED68055376E603A36B20BFCF99A23AC514ED`.
  Cargo i zkopírované exe mají shodný hash.
- Rust runtime nebyl spuštěn proti živému systému. Žádné mutating smokes, live
  změny, restarty, release, instalace ani zálohy.

### Otevřené body

- RuntimeHost nemá vlastní testovací evidenci; release stále běží C# `17.154.0`.
- Před nasazením je nutné rozhodnutí o přepnutí release a strict release gate.
- Incident živého plánu zůstává otevřený: `EPP 12 → 20`, `core-park-min 25 → 100`;
  čtyři AC timeouty jsou `Never`. Bez výslovného povolení plán neobnovit.
