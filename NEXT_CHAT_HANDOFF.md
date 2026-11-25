# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 22:45 +01:
  Source `17.149.0`, VerifiedRelease `17.148.0`, Installed `17.148.0.0`.
- Content commit `a3db701`; `17.148.0` je vydáno a nainstalováno. Source má
  pouze automatický bump po strict gate.

## Co je hotovo

- NativeCore crate `13.64.0`, ABI `0x000D6800`: typované `INetFwPolicy2` COM
  čte aktivní profil a Domain/Private/Public enabled masku.
- Firewall write zapisuje všechny tři profily native-first, ověřuje read-back
  všech tří a při chybě ponechá `netsh`. Dynamické COM zůstává read fallback.
- Cache TTL, persistent cache, UI a označení vysokého rizika jsou beze změny.
- A/B 60 párů: `0` rozdílů, medián `2,13 vs 2,17 ms`, alokace `0 vs 776 B`;
  teplé čtení se nehlásí jako zrychlené. Žádný live firewall write neproběhl.
- Strict `RELEASE_OK` za `134,70 s`; installer SHA `DDD7138F…22C6FC`.
- Read-back EXE/Core/RuntimeHost `17.148.0.0`, HKLM `17.148.0`, NativeCore SHA
  `1AF48111…89DAE`, runtime ABI `0x000D6800`; read `active=4 enabledMask=0`.

## Další krok

1. Vybrat další měřitelný NativeCore kandidáta z aktuálních produkčních hot path.
2. Zachovat managed fallback a parity contract; ověřit stávajícím probe a cílenými
   testy, pak scopovaný commit, strict release, instalace a read-back.

## Neměnit

- Čtyři AC `Never` v apply/read-back/UI i čtyři `call :ensure` guard skriptu.
- Žádné živé změny firewallu, NIC, DNS, MTU, RSS, TCP, registry, driverů,
  služeb, power plánu ani browser profilů; žádný RAM cleanup.
- UI/XAML/vzhled/hlas beze změny; žádné diagnostické panely či nové metriky.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
