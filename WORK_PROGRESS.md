## 17.148.0 - 25. 11. 2026, native-first Windows Firewall

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 22:35 +01:
  Source `17.148.0`, VerifiedRelease `17.147.0`, Installed `17.147.0.0`.
- Předchozí release `17.147.0` je vydaná a nainstalovaná. Aktuální dávka je
  rozpracovaná; Source `17.148.0` zatím není nové ověřené vydání.

### Hotová implementace

- NativeCore crate `13.64.0`, ABI `0x000D6800`, nový modul `firewall.rs`:
  typované `INetFwPolicy2` COM čte aktivní masku a všechny tři enabled stavy.
- Export `spanky_set_firewall_all_profiles` zapisuje Domain/Private/Public
  a čte všechny tři zpět. C# používá native-first, zachovává `netsh` fallback
  a invaliduje cache i při neúplném zápisu.
- `FirewallStateService` zachovává TTL, persistent cache a UI chování.
  Stávající release-service smoke nyní porovnává native a dynamické COM.
- UI, XAML, vzhled, hlas, power plán a nastavení Windows se neměnily.

### Ověření

- Release-service smoke: exit `0`; `active=4`, `enabledMask=0`, parita
  native/managed. Pouze čtení `netsh` potvrdilo Domain/Private/Public OFF.
- A/B čtení: 60 střídavých párů, `0` rozdílů; teplý medián `2,13 ms` native
  versus `2,17 ms` dynamic COM, alokace `0 B` versus `776 B`. Žádné tvrzení
  o zrychlení teplého čtení. `netsh show` medián `42,15 ms` je jen čtení.
- Žádný live zápis firewallu neproběhl. Rust `186/186`, cargo check/Clippy,
  cílený rustfmt, C# build, CoreTests `116/116` a QualityTests `43/43` prošly.
- Debug DLL SHA `1AF481111EB9542D3F95F1C9CB88630C6500CD5C66DB04F630F92E11E5589DAE`.

### Další krok

1. Zkontrolovat diff a vytvořit scopovaný content commit.
2. Spustit strict build-release, ověřit `RELEASE_OK` a checkpoint.
3. Nainstalovat SHA-ověřený Compact installer, provést read-back a release record.

### Neměnit

- Čtyři AC `Never` v apply/read-back/UI i guard skriptu; živý power plán nedlábit.
- Žádné živé změny firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  služeb ani browser profilů. Žádný RAM cleanup a žádné diagnostické UI.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage znovu zkontrolovat dirty sadu a `git diff --numstat`.
