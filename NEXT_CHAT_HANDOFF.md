# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 22:35 +01:
  Source `17.148.0`, VerifiedRelease `17.147.0`, Installed `17.147.0.0`.
- `17.147.0` je vydáno a nainstalováno; `17.148.0` je rozpracovaná dávka.

## Co je hotovo

- NativeCore crate `13.64.0`, ABI `0x000D6800`: typované `INetFwPolicy2` COM
  čte aktivní profil a Domain/Private/Public enabled masku.
- Firewall write zapisuje všechny tři profily native-first, ověřuje read-back
  všech tří a při chybě ponechá `netsh`. Dynamické COM zůstává read fallback.
- Cache TTL, persistent cache, UI a označení vysokého rizika jsou beze změny.
- Release-service smoke: `0` rozdílů native/managed; `netsh` read-only potvrdil
  všechny profily OFF. A/B 60 párů: medián `2,13 vs 2,17 ms`, alokace
  `0 vs 776 B`; teplé čtení se nehlásí jako zrychlené.
- Žádný live firewall write neproběhl. Rust `186/186`, C# build, smokes,
  CoreTests `116/116` a QualityTests `43/43` prošly.

## Další krok

1. Scopovaný content commit po kontrole diff a dirty sady.
2. Strict build-release pro `17.148.0`, kontrola `RELEASE_OK` a checkpointu.
3. SHA-ověřená Compact instalace, read-back EXE/Core/Host/HKLM/DLL a release record.

## Neměnit

- Čtyři AC `Never` v apply/read-back/UI i čtyři `call :ensure` guard skriptu.
- Žádné live změny firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  služeb, power plánu ani browser profilů; žádný RAM cleanup.
- UI/XAML/vzhled/hlas beze změny; žádné diagnostické panely či nové metriky.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
