## 17.155.0 - 27. 11. 2026, power profile + AI + build fingerprint reuse

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 27. 11. 2026 18:06 +01:
  Source `17.155.0`, VerifiedRelease `17.154.0`, Installed `17.154.0.0`.
- Práce je zachovaná lokálními commity `7d75565` až `d0b2d2e`; poslední build
  commity `751eb26`, `6c95b3d` a `d0b2d2e` uzavírají XAML scan, fingerprint hashing
  a deduplikaci Full Smoke.
- Push, PR, release ani instalace nebyly provedeny.

### Incident živého power plánu

- Omylem spuštěný mutating `--power-profile-smoke` (14:55) skončil exit `31`
  na read-backu `perf-dec-policy`; zápis do aktivního plánu už proběhl.
- Potvrzeny změny `EPP 12 → 20` a `core-park-min 25 → 100`; `perf-dec-policy`
  zůstal `0`. Čtyři AC timeouty zůstaly `Never` (`0`).
- Bez výslovného povolení živý plán nebyl obnoven a dále jej neměnit.

### Změny ve zdroji

- Power apply drží rollback původních AC hodnot existujícího plánu, obnovuje je
  v opačném pořadí a ověřuje read-back. Jedno řízené opakování cílového zápisu,
  pak rollback; nepotvrzená oprava už nevrátí falešný úspěch.
- Desktop `CoreMin=100`, notebook `10`, `PERFDECPOL=1`, EPP/thresholds/boost a
  čtyři AC `Never`. Apply, UI, guard i runtime self-heal používají stejné hodnoty.
- Synchronní aktivace čeká na read-back místo pevné 450 ms; aliases se resolvují
  jednou, AWAYMODE má GUID a latency hints jsou ověřované. Souhrn je `Rocket / Single`.
- Nouzová hranice 90 °C je odstraněná; thermal guard parita `1260/1260`.
- AI `BuildPrediction` skládá text bez mezilehlých stringů. Quiet-window buffery
  používají `ArrayPool`; workload forecast invaliduje cache při změně modelu.
- Native hot read cesty, managed fallbacky, ABI gate, UI úklid a API retirement
  záznamy jsou v předchozích commitech; UI/XAML/vzhled se neměnily.
- `build-state.ps1` v rámci build procesu sdílí source snapshot a obsahové hashé;
  XAML reuse kontrola neprochází `bin/obj`.
- XAML reuse už nehledá zbytečně `SpankyhoOptimizer.dll` v `intermediatexaml`;
  funkce je `20,44 → 16,36 ms`, verdikt zůstává stejný.
- WinUI XAML výstupy se obnovují ze stampu jen po ověření vstupů i výstupů; jinak
  běží původní XAML passes. `build-speed-audit.ps1` potvrdil binární shodu.
- `Get-SpankyHashForFiles` nahrazuje pipeline a mezilehlé pole jedním
  `StringBuilderem`; statické `SHA256.HashData` a `Convert.ToHexString` zachovávají
  přesný formát i pořadí `Sort-Object FullName`.
- Full Smoke slučuje dvě cache kontroly do jednoho readonly bundle a zbylé krytí
  ponechává uvnitř stávajícího Full Smoke; dedup guard hlídá všechny odstraněné body.
  Změna `build-test.ps1` nebo `build-state.ps1` invaliduje test cache.

### Měření

- Studený fingerprint blok `616,19 → 419,56 ms` (~`-31,9 %`); XAML reuse kontrola
  `165,45 → 34,31 ms`. Všechny fingerprint hashe jsou byte-stejně stejné.
  Jde o režii build skriptu, ne o celkovou rychlost aplikace.
- A/B celého `Get-SpankyFingerprint`: medián `114,91 → 80,21 ms` (`1,433×`),
  alokace `22 435 680 → 21 522 976 B` (`-4,1 %`), `FingerprintEqual=true`.
- Build speed audit: cache hit `491,6 ms`, reuse `4 653,9 ms`, běžný build
  `18 778,8 ms` (`75,2 %` úspory), `binaryEqual=true`.
- Readonly dvojice cache smoke: `1 944,4 → 1 596,4 ms` (`1,218×`); nejde o celý
  Full Smoke.
- AI prediction parita `420/420` v `cs-CZ` i `en-US`; A/B `0,9417×`,
  alokace `344 → 240 B` (`-30,2 %`).
- Power post-activation read-back `452,5–454,4 → 0,0607–0,0744 ms`; jde pouze
  o read-back, ne o celý power profil.
- Quiet queue-add 300 000× `43 200 104 → 104 B`; rychlostní zisk se netvrdí.
- Forecast `GetStatistics` 300 000× `44,63 → 3,18 ms` (~14×), stejný výsledek;
  izolovaný mikrobenchmark, ne celá aplikace.
- Žádný zisk CPU/RAM/FPS/spotřeby ani teploty se netvrdí.

### Ověření

- `build-test.ps1 -ForceTests`: startup `3,63 s`, section `4,57 s`,
  tests total `8,41 s`.
- CoreTests `116/116`; QualityTests `43/43`; žádné nové testovací soubory/případy.
- Readonly smokes exit `0`; forecast smoke potvrdil `cacheInvalidates=true`.
- Resource-cache bundle exit `0`; dedup guard `FULL_SMOKE_DEDUP_GUARD_OK`.
- `cargo check` úspěšný; Debug installer build `0` chyb a `0` upozornění.
- Debug/Release NativeCore shodné, `874 496 B`:
  `56A3AF831E20D7F5A7826354B85D69E6A695789DE7DE0E9233179DA4616CD3D6`.
- Instalovaný NativeCore `17.154.0` je odlišný, `864 768 B`:
  `FDAE7822C024D3270801210E8A93831E5370B1D93D5B5C0A14BC37C2DDDDF473`.
- Scoped whitespace check s `cr-at-eol` prošel; žádné privátní klíče ani běžné secrets.

### Další krok

- Žádné další mutating smokes. Nejprve rozhodnutí uživatele k obnově živého EPP/CoreMin;
  potom pouze source-only analýza a další malá měřitelná optimalizace.
- Po dokumentačním commitu ověřit čistý tree; nic netlačit ani neinstalovat.

### Neměnit

- Čtyři AC `Never`, živý power plán, registry/služby/NIC/DNS/MTU/RSS/TCP, firewall,
  drivery, browsery ani RAM cleanup.
- UI/XAML/vzhled/hlas; žádné nové diagnostiky ani test bloat.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádné destruktivní Git operace.
