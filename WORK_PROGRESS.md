## 17.76.0 - 22. 11. 2026, Dávka 71: náprava dávky 70, snapshot jmen procesů se nevrací (vydáno jako 17.75.0)

- Dávka 70 byla zapojená na základě měření se čtyřmi jmény
  (14,90 → 6,92 ms = 2,15×), ale žádná z deseti definic
  `BackgroundActivity` nemá víc než dvě. Nové měření na stejném DLL
  (`7473440E…21C5`, 9 kol, zahřátá velikostní hinta, minimum, parita PID
  vždy 0 rozdílů): dvě běžící jména `explorer+RuntimeBroker`
  **5,43 vs 6,76 ms**, `taskhostw+dllhost` **5,42 vs 6,69 ms**,
  `explorer+csrss` **5,85 vs 6,81 ms** ⇒ **0,80–0,86×**, tedy ztráta.
  Čtyři jména **12,36 vs 7,02 ms** (1,76×) a `svchost+explorer` s 83 PIDy
  **6,54 vs 6,27 ms** (1,04×) zrychlují, jenže to není výrobní tvar.
  Úspora allokací (**16 272 → 856 B**) ztrátu času nenahradí.
- Druhá ztráta je v samotném ABI: když žádný požadovaný proces neběží,
  export vrátí jediný byte `\n`, velikostní dotaz na něj je `-1` a to je
  zároveň sentinel „žádný verdikt“ ⇒ wrapper spadne na managed cestu a akce
  by zaplatila snapshot i následný průchod tabulkou procesů.
- Návrat je obsahový: `BackgroundActivityService.cs` obnovený z blobu
  `8df1a5e~1` (28/81 řádků zpět), pryč jsou `StopOneProcess`,
  `StopOneProcessById` i krytí `ArgumentException` pro PID zmizený mezi
  snapshotem a `GetProcessById`. `dotnet build -c Release --no-incremental`
  = 0 chyb, 46,41 s. Export `spanky_get_named_process_ids_utf8` zůstává
  zapojený jen na dříve ověřených místech.
- Vydáno a nainstalováno jako `17.75.0`: brána 143,84 s, instalátor SHA
  `9523D5298425E70F4BA3DC63323FE99EB8A614C3D355100D905DC81DF07936D9`,
  46,93 MB, exit 0, EXE `17.75.0.0`, HKLM `17.75.0`, Source `17.76.0`.
  Nativní DLL `7473440E3440109625776EF82E3848EF6D8C5893E28CF8B593E60D1341DF21C5`,
  667 648 B, crate `13.9.0`, ABI `0x000D2F00` – bez změny (brána hlásí
  `NATIVE_CACHE_HIT`). Předchozí překlop z `32575C10…ACA3A6` na tutéž
  velikost způsobilo, že po experimentu dávky 68 byla cache miss a
  `build-native.ps1 -StrictHash` rebuildnul podle SHA zdrojů, ne bajtů.
- Poučení: (1) množinu vstupů pro A/B musím brát z výrobní tabulky definic,
  ne ze sondy – sonda se čtyřmi jmény tvrdila dvojnásobek tam, kde výrobní
  dvojice dělá 0,8×. (2) `build-release.ps1` smí běžet jen pod `pwsh` 7;
  pod `powershell.exe` 5.1 spadne na `Verify-OptimizerReleaseArtifactManifest.ps1`,
  který používá `[Convert]::FromHexString` (74 řádků logu, žádný instalátor).

## Still open

- Read strana portu je vyčerpaná z obou stran (dávka 68 dotazem na zdroj,
  dávka 69 z produkčních časů) a dávka 71 totéž pro davkové procesové
  lookupy: výrobní množiny jmen jsou moc malé na to, aby snapshot zaplatil
  sám sebe. Mimo GTweak/Debloater, který až úplně nakonec, nezůstává wait na
  port.
- Další smysl má jen uživatelsky zadaný cíl (UI oprava, mutace, Debloater).
