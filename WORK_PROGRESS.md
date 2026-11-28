## 17.156.0 - 28. 11. 2026, RuntimeHost → Rust: release i instalace ověřeny

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 15:58 +01:
  Source `17.156.0` (po automatickém bumpu), VerifiedRelease `17.155.0`
  (`VERIFIED_CHECKPOINT_DESKTOP_HASH`), Installed `17.155.0.0`.
- Větev `publish/17.2.0-production`; push/PR nebyly provedeny.

### Poslední změny (dokončení převodu release na Rust hosta)

- `native/Spanky.RuntimeHost/build.rs`: vkládá `VERSIONINFO` jako binární
  `.res` bez `rc.exe` (hlavička `.res` začíná prázdným zdrojem typu 0, pak
  RT_VERSION ord; `wValueLength` počítá znaky včetně nuly). Verze z
  `SPANKY_VERSION`, fallback `Cargo.toml`; `paths.rs` čte `SPANKY_HOST_VERSION`.
- `build-runtime-host.ps1`: `-Version`, `-OutputDir`, `-TargetDir` (izolovaný
  `CARGO_TARGET_DIR`; cargo píše do `$TargetDir\<profile>`, cílový adresář si
  vytváří). Verze hosta má jediný zdroj `Directory.Build.props`.
- `build-release.ps1`: host publish přepsán na cargo build; artefakt je jen
  `SpankyhoOptimizer.RuntimeHost.exe`; cache (`runtime-host-publish`) je
  nezávislá na GUI publish, klíč = Rust zdroje + props + bajty
  `Spanky.NativeCore.dll`; blok mimo `if($appChanged)`. C# projekt hosta
  odstraněn; guards ve `dev-cycle.ps1` sladěny; `size-regression.ps1` bez
  mrtvé položky.

### Ověření

- Clippy RuntimeHost exit 0 (bez nových varování); cílený rustfmt čistý.
- Release/Debug hosta s verzí 17.155.0; readonly sondy `--startup-probe`
  i `--startup-probe-csharp` exit 0 v obou režimech.
- `dev-cycle -Mode SelfTest` exit 0; `build-test.ps1 -Force` exit 0 (Debug
  build 0 chyb, startup+section smoky OK, testy 8,91 s).
- Strict `build-release.ps1` exit 0, `RELEASE_OK total=160,77 s`, smoky
  UI/service/full i instalátor OK; `RUNTIME_HOST_VERSION_GUARD_OK 17.155.0`.
  Setup `Glass_Optimizer_Setup_Compact.exe` 47,75 MB,
  SHA-256 `3C6AE807…A7975F`, publikován na ploše; `VERSION_BUMP_OK → 17.156.0`.
  Dvě NEFATÁLNÍ perf varování (runtime-host-publish 26,6 s = první izolovaný
  cargo build; app-publish 51,1 s) zaznamenána v perf historii.
- Instalace dle stálého povolení: SHA ověřena, `--silent-install` přes UAC,
  exit `42` = instalace proběhla, ale `ProvisionHardwareBridge` nedostal do
  8 s čerstvou telemetrii bridge úlohy — ta na stroji neexistovala už před
  instalací (předchozí stav, ne regrese převodu). Program Files: GUI i host
  `17.155.0.0`, host exe 1 978 368 B, spravované soubory hosta (dll/deps/
  runtimeconfig) z instalace zmizely; HKLM uninstall `Glass Optimizer
  17.155.0`; hash hosta v PF odpovídá release cache.
- Živý Rust host: jediný PID 12776 (21 MB WS oproti C# ~34 MB), heartbeat
  1–4 s, `adaptive-power-runtime.json` čerstvý, režim `Observation (no Spanky
  plan)` — živý plán se nedotýká. Starý C# host (PID 24812) nahrazen.

### Otevřené body

- Incident živého plánu otevřený: `EPP 12 → 20`, `core-park-min 25 → 100`,
  čtyři AC timeouty `Never`. Bez výslovného povolení neobnovovat.
- Push/PR na GitHub neprovedeny.
