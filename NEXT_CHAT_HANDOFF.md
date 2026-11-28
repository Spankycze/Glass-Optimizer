# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno po instalaci 28. 11. 2026 večer: Source `17.164.0` (auto-bump),
  VerifiedRelease/Installed `17.163.0.0` (`VERIFIED_CHECKPOINT_DESKTOP_HASH`).
  Větev `publish/17.2.0-production`, push/PR neprovedeny.

## Stav: hlášené problémy uživatele (tray) vyřešeny a ověřeny na živém systému

- **Tray hover popup se zavírá po odjetí myši** — kořen: Rust host měl
  `NIN_POPUPOPEN/NIN_POPUPCLOSE` = 0x0404/0x0405, ale shell (shellapi.h) posílá
  `WM_USER + 6 / + 7` (0x0406/0x0407). C# servis měl hodnoty správně.
  Ověřeno smoke testem na instalovaném 17.163.0: 0x0406 → popup visible,
  0x0407 → `FAN_HOVER_HIDE_OK=True`. Vizuální potvrzení uživatelem pending.
- **Teplota CPU v trayi funguje**: bridge (SYSTEM, `--hardware-telemetry-bridge`)
  běží a píše fresh snapshot (age 0–2 s, `CpuTempC≈56 °C` přes PawnIO); agent
  `Healthy=True, CpuTempC=56.4, AiMode=Performance` (bylo `SensorFallback`).
- **Provisioning exit 0** (`ready=True ms=387`) — freshness telemetrie přešla
  na OS mtime souborů (`SnapshotReadCache.LastWriteUtc` / Rust reader
  `write_utc`), protože **host procesy pozorují SystemTime s per-process
  posunem** (měřeno: konstantní offset ≈ 16h37–41m, koreluje s uptime
  v okamžiku startu procesu; příčina neznámá, freshness na ní již nezávisí).

## Opravný řetěz 17.156→17.163 (lokální commity, bez push; detail ve WORK_PROGRESS.md)

1. 17.156: host = Windows GUI subsystém (konzolové okno zmizelo, PE=2).
2. 17.157: provisioning do `Program.Main` před WinUI (12 s timeout); verdict
   tri-state; gate/provision logy do modulu `setup`.
3. 17.158: PawnIO moduly v payloadu; HRESULT size-probe fix.
4. 17.159: `full_path` NUL terminátor (GetFullPathNameW četl za bufferem →
   stamp s odpadem → most se lákal na první iteraci); cesta bridge dat bez
   mezery zarovnána s managed čtečkou.
5. 17.160–17.162: lifecycle diagnostika → setup; mtime freshness (C# i Rust).
6. 17.163: NIN konstanty podle SDK (0x0406/0x0407).

## Další krok

- Vizuální potvrzení uživatelem: popup se zavírá po odjetí myši.
- Push/PR jen po výslovném požadavku. Nová práce vychází ze zdroje `17.164.0`.

## Zadání pro dalšího agenta: expanze Rustu (cíl uživatele 28. 11.)

**Cíl od uživatele:** zachovat vzhled aplikace (WinUI/XAML vrstva — nedotýkat
se, žádný redesign) a přenést **co nejvíc logiky do Rustu**.

**Stav pokrytí:** RuntimeHost 26 447 řádků Rust (100 % — spravovaný host smazán),
NativeCore 39 760 řádků Rust, 203 C# souborů volá NativeCore. Zbývá ~82 000
řádků C# (WinUI UI + orchestration služeb). Pravidlo vrstev: co renderuje nebo
reaguje na klik = C#/WinUI; co počítá, skenuje, čte registry/senzory nebo běží
na pozadí = Rust.

**Úkol — audit hot path (jen čtení, pak dávky):**
1. Projít `src/SpankyhoOptimizer` (245 služeb) přes `PROJECT_INDEX.json`,
   `atlas-map.md`, `smart-context.ps1` — identifikovat cesty běžící opakovaně
   na pozadí (inventurní skeny, poll smyčky, registry/WMI dotazy), kde parsing
   a rozhodování zůstává v managed kódu.
2. Změřit frekvenci a náklady (existující perf logging; žádné tvrzení bez
   měření).
3. Vydat prioritní seznam kandidátů s odhadem přínosu. Dávky implementovat po
   vzoru předchozích: TSV dvoufázové ABI (žádné `(null,0)` sondy), parity testy
   přes existující suity, ABI audit `artifacts/.cache/abi-audit.ps1`,
   Runtime ABI ověřovat z nainstalované DLL.

**Kandidátní oblasti (rychlý průzkum 28. 11.):**
- Inventurní skeny (task/service inventory, startup, firewall) — TSV ABI
  částečně existuje, parsing/rozhodování zůstává v C#.
- Registry skeny/batch — infrastruktura v NativeCore, logika částečně C#.
- AI Performance Engine orchestrace — `ai_system.rs`/`ai_smart.rs` v hostu už
  jsou; zbytek orchestrace v C#.

**Pravidla dávek:** měřený přínos na dávku (nic bez měření), reverzibilní
změny, paritní testy existujícími suitami (CoreTests 116, QualityTests 43 —
nerozšiřovat, žádné nové test soubory), mutující cesty NativeCore-only
fail-closed, pouhá čtení smějí mít managed fallback, žádný UI zásah, živý plán
a čtyři AC `Never` nedotčeny. Hlubší poučení z migrace: Obsidian
`AI Memory\Projects\Spankyho Optimizer\MEMORY.md` (Rust migrace + WMI/COM
sekce), historie dávek ve `WORK_PROGRESS.md`.

## Neměnit

- Čtyři AC `Never`, živý power plán (EPP 12, CoreMin 25 — obnoveno po
  schválení), registry/služby/NIC/DNS/MTU/RSS/TCP, firewall, drivery,
  browsery ani RAM cleanup. Žádné nové diagnostiky v UI (bridge lifecycle
  logy jsou interní evidence v `setup.log`, ne UI).
- CoreTests 9 zdrojů/116 testů; QualityTests 43. Žádné destruktivní Git
  operace.
- Devtools `test-fan-tray-hover.ps1` není v release bráně — chyby NIN
  konstant nezachytí; při změně tray kontraktu spustit manuálně.
