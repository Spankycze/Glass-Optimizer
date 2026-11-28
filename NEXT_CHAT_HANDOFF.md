# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 15:58 +01:
  Source `17.156.0`, VerifiedRelease `17.155.0`, Installed `17.155.0.0`
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`). Větev `publish/17.2.0-production`,
  push/PR nebyly provedeny.

## Co se stalo (RuntimeHost → Rust: hotovo a nasazeno)

- Strict release `17.155.0` prošla kompletně (`RELEASE_OK total=160,77 s`,
  všechny smoky UI/service/full + instalátor OK). Setup na ploše,
  SHA-256 `3C6AE807…A7975F`, 47,75 MB. Verze zdroje povýšena na `17.156.0`.
- Instalace dle stálého povolení (`--silent-install`, UAC): Program Files GUI
  i host `17.155.0.0`; host je Rust exe (1 978 368 B), spravované soubory
  hosta (`.dll`, `.deps.json`, `.runtimeconfig.json`) z instalace zmizely;
  HKLM uninstall `Glass Optimizer 17.155.0`.
- Instalátor exit `42`: `ProvisionHardwareBridge` nedostal do 8 s čerstvou
  telemetrii — bridge úloha na stroji neexistovala už před instalací; není
  to regrese převodu, jen explicitně hlášený předchozí stav.
- Živý host: Rust PID 12776 (21 MB WS), heartbeat/health čerstvé, režim
  `Observation (no Spanky plan)` — živý plán se nedotýká. Starý C# host
  (PID 24812) tímto nahrazen; požadavek uživatele ukončit běžící runtime
  splněn instalací.

## Klíčové změny zdroje (lokalizace pro budoucí úpravy)

- `native/Spanky.RuntimeHost/build.rs` vkládá `VERSIONINFO` jako binární
  `.res` bez `rc.exe`; `.res` začíná prázdným zdrojem typu 0, RT_VERSION jako
  ord, `wValueLength` počítá znaky včetně nuly. Verze z `SPANKY_VERSION`
  (jediný zdroj `Directory.Build.props`), fallback `Cargo.toml`.
- `build-runtime-host.ps1`: `-Version`, `-OutputDir`, `-TargetDir` — cargo
  píše do `$TargetDir\<profile>`, exe se kopíruje do `-OutputDir`.
- `build-release.ps1`: host publish mimo `if($appChanged)` — nezávislá cache
  `runtime-host-publish`, klíč = Rust zdroje + props + bajty
  `Spanky.NativeCore.dll`. C# projekt `src/SpankyhoOptimizer.RuntimeHost`
  odstraněn; guards ve `dev-cycle.ps1` odpovídají novému kontraktu.

## Další krok

- Nic horkého. Případný push/PR až po výslovném požadavku. Nová práce
  vychází ze zdroje `17.156.0`.
- Incident živého plánu: `EPP 12 → 20`, `core-park-min 25 → 100` čeká na
  rozhodnutí uživatele; bez povolení neobnovovat.

## Neměnit

- Čtyři AC `Never`, živý power plán, registry/služby/NIC/DNS/MTU/RSS/TCP,
  firewall, drivery, browsery ani RAM cleanup. Žádné nové diagnostiky v UI.
- CoreTests 9 zdrojů/116 testů; QualityTests 43. Žádné destruktivní Git
  operace.
