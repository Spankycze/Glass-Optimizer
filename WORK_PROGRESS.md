## 17.156.0 - 28. 11. 2026, oprava okna hosta a bridge provisioning

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 28. 11. 2026 odpoledne:
  Source `17.156.0`, VerifiedRelease `17.155.0` (nainstalováno), instalátor
  17.155.0 vrátil exit 42 (provisioning), oprava ve zdroji.
- Větev `publish/17.2.0-production`; push/PR neprovedeny.

### Poslední změny

- `main.rs`: `#![windows_subsystem = "windows"]` — Rust host (console
  subsystém z 17.155.0) blikal prázdným konzolovým oknem v uživatelské relaci.
  PE hlavička ověřena (subsystem=2), sondy exit 0.
- `Program.cs`: `--provision-hardware-bridge` přesunut do `Main` před WinUI
  start (vzor `--background-update`); instalátor dává 12 s a studený post-install
  start se k původní větvi v `App.OnLaunched` nedostal → exit 42 a žádná bridge
  úloha. Mrtvá větev v `App.cs` odstraněna.
- Živý plán obnoven po výslovném povolení uživatele: `EPP AC 20 → 12`
  (powercfg setacvalueindex + setactive + read-back z registru);
  `core-park-min` už byl zpět na 25; čtyři AC timeouty ověřeny `0` (Never).

### Ověření

- Diagnostika provisioning: spuštění `--provision-hardware-bridge` na
  nainstalované 17.155.0 vrátilo 42 za 9 s bez jediného logu (neelevované
  spuštění → brána `elevated && validHost` tiše zarazila — správně fail-closed);
  kořen instalátoru = 12s timeout před WinUI větví.
- `build-test.ps1 -Force`: 0 chyb / 6 stávajících varování, startup smoke 3,81 s,
  section smoke 6,08 s, testy 10,04 s, checkpoint `test-quick` 17.156.0 (exit 0).
- RuntimeHost Debug build OK (`build-runtime-host.ps1 -Debug`).

### Otevřené body

- Strict release 17.156.0 + instalace: ověřit exit 0 instalátoru (provisioning
  má tentokrát projít) a absenci konzolového okna.
- Push/PR neprovedeny. Incident plánu tímto uzavřen (hodnoty obnoveny,
  read-back ověřen).
