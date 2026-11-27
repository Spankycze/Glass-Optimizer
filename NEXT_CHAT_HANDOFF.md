# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 27. 11. 2026 16:49 +01:
  Source `17.155.0`, VerifiedRelease `17.154.0`, Installed `17.154.0.0`.
- Práce je zachovaná v lokálních commitech `7d75565` až `1e057a7`; poslední build
  commit `1e057a7` přidává ověřený XAML output reuse.
- Push, PR, release ani instalace nebyly provedeny.

## Incident živého power plánu

- Omylem byl spuštěn mutating `--power-profile-smoke` (14:55), nikoli readonly probe.
  Skončil exit `31` na read-backu `perf-dec-policy`; zápis do aktivního plánu už proběhl.
- Oproti dřívějšímu read-only snapshotu jsou potvrzeny změny `EPP 12 → 20` a
  `core-park-min 25 → 100`. `perf-dec-policy` zůstal `0`; kompletní původní stav
  všech ostatních položek není doložený. Čtyři AC timeouty zůstaly `Never` (`0`).
- Aktivní GUID je stále `0edf4e96-2df5-46e6-843d-aca5b93e0861`.
- Bez výslovného povolení nebyl živý plán obnoven a dále jej neměnit.

## Hotovo ve zdroji

- Apply před zápisem do existujícího plánu drží původní AC hodnoty; při selhání
  je obnovuje v opačném pořadí a ověřuje read-backem. První nesoulad jednou
  zopakuje cílový zápis a aktivaci; neúspěšný rollback už nevrací falešný úspěch.
- Desktop `CoreMin=100`, notebook `10`; `PERFDECPOL=1`, EPP/thresholds/boost a čtyři
  AC `Never` zůstávají. Apply, UI, guard i runtime self-heal používají stejné hodnoty.
- Nouzová teplotní hranice 90 °C byla kompletně odstraněna; native parity `1260/1260`.
- AI `BuildPrediction`: parita `420/420` v `cs-CZ` i `en-US`, A/B `0,9417×`,
  alokace `344 → 240 B` (`-30,2 %`).
- Quiet-window append/epoch buffery jsou poolované; forecast statistics se
  invalidují při změně modelu. Queue, UTC, native a fallback pravidla zůstávají.
- NativeCore hot read cesty, managed fallbacky, ABI gate, UI úklid a retirement
  záznamy jsou zachované v předchozích commitech.
- `build-state.ps1` nyní v rámci jednoho build procesu sdílí snapshot zdrojů a
  obsahové hashé; XAML reuse kontrola neprochází `bin/obj`.
- WinUI XAML výstupy se obnovují ze stampu jen po ověření vstupů i výstupů; jinak
  běží původní XAML passes. `build-speed-audit.ps1` potvrdil binární shodu.

## Měření

- Studený fingerprint blok: `616,19 → 419,56 ms` (~`-31,9 %`).
- XAML reuse kontrola: `165,45 → 34,31 ms`; všechny fingerprint výstupy zůstaly
  byte-stejné. Jde o režii build skriptu, ne o celkovou rychlost aplikace.
- Build speed audit: cache hit `527,9 ms`, reuse `4 443,6 ms`, běžný build
  `17 383 ms` (`74,4 %` úspory), `binaryEqual=true`.
- Quiet queue-add 300 000×: `43 200 104 → 104 B`; žádný tvrzený rychlostní zisk.
- Forecast `GetStatistics` 300 000×: `44,63 → 3,18 ms` (~14×), stejný výsledek;
  izolovaný mikrobenchmark, ne celá aplikace.

## Ověření

- `build-fast.ps1`: cache-hit; `build-test.ps1 -ForceTests`: startup `3,65 s`,
  section `4,1 s`, tests total `8,09 s`.
- CoreTests `116/116`; QualityTests `43/43`.
- `cargo check` úspěšný; Debug installer build `0` chyb a `0` upozornění.
- Debug/Release NativeCore shodné, `874 496 B`:
  `56A3AF831E20D7F5A7826354B85D69E6A695789DE7DE0E9233179DA4616CD3D6`.
- Instalovaný NativeCore `17.154.0` je odlišný, `864 768 B`:
  `FDAE7822C024D3270801210E8A93831E5370B1D93D5B5C0A14BC37C2DDDDF473`.
- Žádný nový testovací soubor/případ; scoped whitespace check s `cr-at-eol` prošel.

## Další krok

- Žádné další mutating smokes. Nejprve rozhodnutí uživatele k obnově živého EPP/CoreMin;
  potom pouze source-only analýza, cílené diffy a další malá měřitelná optimalizace.
- Po tomto dokumentačním commitu má být tree čistý; nic netlačit ani neinstalovat.

## Neměnit

- Čtyři AC `Never`, živý power plán, registry/služby/NIC/DNS/MTU/RSS/TCP, firewall,
  drivery, browsery ani RAM cleanup.
- UI/XAML/vzhled/hlas; žádné nové diagnostiky ani test bloat.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádné destruktivní Git operace.
