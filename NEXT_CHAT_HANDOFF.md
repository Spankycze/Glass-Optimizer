# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 14:50 +01:
  Source `17.155.0`, VerifiedRelease `17.154.0`, Installed `17.154.0.0`,
  `SourceHasUnreleasedChanges=true`.
- Větev `publish/17.2.0-production`. Dva lokální scoped commity uložily Rust RuntimeHost,
  build skript, opravy NativeCore a všechny zbývající tracked změny.
- Push, PR, strict release ani instalace nebyly provedeny. Release část
  RuntimeHostu stále používá C#; Rust binárka zatím není nasazena.

## Incident živého power plánu

- Předchozí mutating smoke skončil exit `31` na read-backu `perf-dec-policy`;
  zápis do aktivního plánu už proběhl.
- Potvrzeny `EPP 12 → 20` a `core-park-min 25 → 100`; `perf-dec-policy` zůstal `0`.
  Čtyři AC timeouty zůstávají `Never` (`0`). Bez výslovného povolení plán neobnovovat.

## Hotovo ve zdroji

- `native/Spanky.RuntimeHost/src/adaptive_power/` obsahuje orchestracji
  `AdaptivePowerRuntimeService` napojenou do `FanAgent`: process sampler, CPU/workload
  stabilizaci, EPP tuner, ownership journal, read-back, rollback a status.
- Ownership zapisuje původní hodnotu před mutaci, ověřuje read-back a při chybě
  vrací předchozí stav; manuální override zachovává. Načtené GUID klíče se
  normalizují case-insensitive a duplicitní klíče selžou zavřeně.
- `native/Spanky.NativeCore/src/process_cpu_history.rs` porovnává creation FILETIME
  společně s PID a názvem. Po reuse PID nebo při chybějící identitě je CPU okno
  nekomparabilní, takže se nespojí starý baseline s novým procesem.
- Revizní oprava potvrzuje změnu režimu i při již shodných EPP/boost hodnotách.
  Vypršení 60s čekání na souborový zámek vrací `TimedOut`, nikoli busy-loop.
- `build-runtime-host.ps1` sestavuje Cargo target
  `SpankyhoOptimizer_RuntimeHost` a kopíruje jej jako
  `SpankyhoOptimizer.RuntimeHost.exe` pro Debug i Release.
- Druhý lokální commit uložil AI summary reuse, power-plan read-back a health
  publisher. Kandidát `17.155.0` `E4D770EE…` je zastaralý.

## Ověření

- Cílený `rustfmt`, scoped whitespace a `cargo check --all-targets`: prošly.
- NativeCore `cargo clippy --all-targets`: exit `0`, bez varování.
- RuntimeHost `cargo clippy --all-targets`: exit `0`; 33 stávajících varování jsou
  mimo adaptive-power vrstvu, `native::power` a `sync`.
- NativeCore cílené testy historie: `6 passed; 0 failed; 169 filtered out`.
  Počet testů se nezvýšil; upravený existující test ověřuje i creation identity.
- RuntimeHost `cargo test --lib`: `0 passed; 0 failed`. RuntimeHost nemá testy,
  takže tento příkaz není testovací evidencí; žádné nové testy ani cases nebyly přidány.
- `build-test.ps1 -Force`: Debug build měl `0` chyb a `6` stávajících varování;
  startup a section smokes prošly. `CoreTests` `116/116`; `QualityTests` `43/43`.
- NativeCore Debug/Release build: `4,21 s` / `23,35 s`. RuntimeHost Debug/Release:
  `4,30 s` / `40,12 s`.
- Readonly sondy `--startup-probe-csharp` a `--startup-probe` prošly `4/4`
  proti Debug i Release s nově postaveným NativeCore v příslušném target profilu.
- Debug RuntimeHost SHA-256 `DE26527A3EE3F60FC9A154C3C22574DA0EFFC50D0D96199C93D8ACA81C4DE507`;
  Release `E00F5AABFC12B46271AB2DD22465ED68055376E603A36B20BFCF99A23AC514ED`.
  Cargo i zkopírované exe mají v každém režimu shodný hash.
- Celý `cargo fmt --all --check` zůstává nečistý kvůli dřívějším formátovacím
  rozdílům mimo cílené soubory.

## Další krok

- Před případným nasazením explicitně rozhodnout o přepnutí release RuntimeHostu
  a provést strict release gate. Rust runtime nebyl spuštěn proti živému systému.
- Žádné další mutating smokes. Obnova živého EPP/CoreMin vyžaduje výslovné povolení.

## Neměnit

- Čtyři AC `Never`, živý power plán, registry/služby/NIC/DNS/MTU/RSS/TCP, firewall,
  drivery, browsery ani RAM cleanup.
- UI/XAML/vzhled/hlas; žádné nové diagnostiky. CoreTests zůstává 9 zdrojů/116 testů
  a QualityTests 43; žádné destruktivní Git operace.
