# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 odpoledne:
  Source `17.156.0`, VerifiedRelease/Installed `17.155.0`. Větev
  `publish/17.2.0-production`, push/PR neprovedeny.

## Co se stalo po nasazení 17.155.0 (Rust host)

- **Konzolové okno:** Rust host byl console subsystém → prázdné černé okno v
  uživatelské relaci. Oprava: `#![windows_subsystem = "windows"]` v `main.rs`;
  PE subsystem=2 ověřeno, sondy exit 0.
- **Instalátor exit 42 (ProvisionHardwareBridge):** kořen = zpracování v
  `App.OnLaunched` (po WinUI startu) + 12s timeout instalátoru; studený
  post-install start se k větvi nedostal. Důkaz: přímé spuštění na
  nainstalované 17.155.0 → 42 za 9 s, nula logů (neelevované spuštění → brána
  `elevated && validHost` tiše fail-closed). Oprava: provisioning přesunut do
  `Program.Main` před WinUI (vzor `--background-update`), mrtvá větev v
  `App.cs` odstraněna.
- **Živý plán obnoven** po výslovném povolení uživatele: `EPP AC 20 → 12`
  (setacvalueindex + setactive + read-back), `core-park-min` už zpět na 25,
  čtyři AC timeouty ověřeny `0` (Never). Incident plánu uzavřen.
- Live gate 17.155: GUI i host 17.155.0.0 v Program Files, HKLM uninstall OK,
  živý Rust host (PID 12776) zdravý.

## Ověření

- `build-test.ps1 -Force` po opravách: 0 chyb, smoky OK, checkpoint
  `test-quick` 17.156.0 (exit 0). RuntimeHost Debug build OK.
- Sondy `--startup-probe`/`--startup-probe-csharp` na GUI-subsystem buildu
  exit 0; verze exe 17.156.0.0 (VERSIONINFO z props).

## Další krok

- Strict release 17.156.0 + instalace dle stálého povolení. Po instalaci
  ověřit: exit 0 instalátoru (provisioning projde), bridge úloha vytvořená,
  žádné konzolové okno (PE subsystem u instalovaného exe).
- Push/PR jen po výslovném požadavku.

## Neměnit

- Čtyři AC `Never`, živý power plán (hodnoty nyní OPRAVENY: EPP 12,
  CoreMin 25), registry/služby/NIC/DNS/MTU/RSS/TCP, firewall, drivery,
  browsery ani RAM cleanup. Žádné nové diagnostiky v UI.
- CoreTests 9 zdrojů/116 testů; QualityTests 43. Žádné destruktivní Git
  operace.
