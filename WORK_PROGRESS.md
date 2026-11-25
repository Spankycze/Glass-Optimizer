## 17.149.0 - 25. 11. 2026, po vydání native-first Windows Firewall

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 22:45 +01:
  Source `17.149.0`, VerifiedRelease `17.148.0`, Installed `17.148.0.0`.
- Content commit `a3db701`; release `17.148.0` je vydaná a nainstalovaná.
  Source obsahuje jen automatický bump po strict gate, ne novou funkční dávku.

### Co bylo dokončeno

- NativeCore crate `13.64.0`, ABI `0x000D6800`, nový modul `firewall.rs`:
  typované `INetFwPolicy2` COM čte aktivní masku a všechny tři enabled stavy.
- Firewall write zapisuje Domain/Private/Public native-first, ověřuje read-back
  všech tří a při chybě ponechá `netsh`. Dynamické COM zůstává read fallback.
- Cache TTL, persistent cache, UI a označení vysokého rizika jsou beze změny.

### Ověření a nasazení

- Release-service smoke: `0` rozdílů native/managed; `netsh` read-only potvrdil
  všechny profily OFF. A/B 60 párů: medián `2,13 vs 2,17 ms`, alokace
  `0 vs 776 B`; teplé čtení se nehlásí jako zrychlené.
- Žádný live firewall write neproběhl. Rust `186/186`, C# build, smokes,
  CoreTests `116/116` a QualityTests `43/43` prošly.
- Strict gate `RELEASE_OK` za `134,70 s`, end-to-end `162,29 s`; readonly Core
  `24/24`, Quality `43/43` a release smokes prošly. Installer SHA
  `DDD7138FE4AE52ED608F8BCC4A02ECC368795F69EB30EBFA9F32C8B07422C6FC`.
- Read-back: EXE/Core/RuntimeHost `17.148.0.0`, HKLM `17.148.0`, NativeCore SHA
  `1AF481111EB9542D3F95F1C9CB88630C6500CD5C66DB04F630F92E11E5589DAE`,
  runtime ABI `0x000D6800`; read `active=4 enabledMask=0`.

### Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

### Neměnit

- Čtyři AC `Never` v apply/read-back/UI i guard skriptu; živý power plán nedlábit.
- Žádné živé změny firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  služeb ani browser profilů. Žádný RAM cleanup a žádné diagnostické UI.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
