# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 26. 11. 2026 00:42 +01:
  Source `17.153.0`, VerifiedRelease `17.152.0`, Installed `17.152.0.0`.
- Content commit `b23ecf4`; `17.153.0` ještě není vydané ani nainstalované.

## Co je hotovo

- Inventář sedmi PowerShell modulů používá přímo `PSModulePath` při standardní
  instalaci PowerShell 7; procesní `pwsh` fallback zůstává pro ostatní prostředí.
- A/B parita `0` rozdílů; medián `3,11 ms` versus `518,19 ms`, p90 `12,00 ms`
  versus `526,04 ms`, alokace `58 384 → 43 736 B`.
- CoreTests `116/116`, QualityTests `43/43` a hlavní build prošly.
- První strict pokus selhal na zastaralém prvním bloku CHANGELOGu; ten je opravený.

## Další krok

1. Zopakovat celý strict release pro `17.153.0`; nespouštět instalaci bez
   `RELEASE_OK`, ověřeného checkpointu a SHA.
2. Provést SHA-ověřenou instalaci, read-back EXE/HOST/HKLM a release record.
3. Aktualizovat finální verze, SHA a měření v tomto handoffu, WORK_PROGRESS a CHANGELOGu.

## Neměnit

- Čtyři AC `Never` v apply/read-back/UI i čtyři `call :ensure` guard skriptu.
- Žádné live změny registry, služeb, firewallu, NIC, DNS, MTU, RSS, TCP, driverů,
  power plánu ani browser profilů; žádný RAM cleanup.
- UI/XAML/vzhled/hlas beze změny; žádné diagnostické panely či nové metriky.
- CoreTests 9 zdrojů/116 testů a QualityTests 43; žádný test bloat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovaným
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
