## 17.142.0 - 25. 11. 2026, jeden native snapshot pro working set i vlákna vydáno a nasazeno

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 09:21 +01:
  Source `17.142.0`, VerifiedRelease `17.141.0`, Installed `17.141.0.0`.
- Content commit je `aa1f2c4`; strict checkpoint má `outcome=OK`,
  `builtVersion=17.141.0`, `sourceVersion=17.142.0`. Gate trval 123,46 s.
- Ověřený Compact má SHA
  `92F08DCD0169C9A32AC4C50E2503B895E64EE4760AAF1D5749E34E52C60436B9`
  a instalace skončila `installerExit=0` běžnou UAC cestou.

### Co bylo dokončeno

- Režimy `3` a `8` native process snapshotu používaly working set z
  `NtQuerySystemInformation(SystemProcessInformation)`, ale počty vláken získaly
  druhým průchodem `CreateToolhelp32Snapshot(TH32CS_SNAPTHREAD)`.
- `SYSTEM_PROCESS_INFORMATION` už obsahuje `NumberOfThreads`; normální cesta teď
  čte working set i počet vláken z jediného systémového snapshotu. Původní
  per-process a Toolhelp fallback zůstávají jako záložní cesta při selhání
  systémového snapshotu. ABI `0x000D6100` ani formát řádků se neměnily.
- Finální A/B nad přesně načtenými DLL a 40 průchodech: mode `3`
  `38,113 → 11,164 ms` (`3,41×`), mode `8` `38,181 → 10,232 ms` (`3,73×`).
  Režimy `6/7` nadále vracejí nulový thread count. Dřívější parity probe měla
  9 330/9 330 shodných mode-`3` řádků; přechodné rozdíly mode `8` se při
  opakovaném čtení stejného PID vyrovnaly.

### Validace a nasazení

- `cargo check`, `cargo clippy -D warnings`, cílený `rustfmt --check` a cílené
  Rust testy 9/9 prošly. Full smoke, CoreTests 116/116 a QualityTests 43/43
  prošly na finálním forced rebuildu.
- EXE/RuntimeHost/Core mají FileVersion `17.141.0.0`; HKLM hlásí `17.141.0`.
- EXE SHA `6E6605F5FF71C5BF42B09829DC8A0606AD36634749C986A3B96294C3BC02517A`.
- RuntimeHost SHA
  `DE5020D173A7BC5F6C556B3D79E8BC5D2D3860CBA52432D49DBB87163386D8F4`.
- Core SHA
  `758797C4C160F84C63DB2B31F9969B2D6A460769FA88C677BCAD4B1BFC2BED2F`.
- NativeCore má 886 784 B a SHA
  `49F4FF624AC32C4C0D8831D33EC7FB1758052D522D4E0C6371ACB154AF88E24E`;
  nainstalovaná kopie je shodná s `src/SpankyhoOptimizer/Native`.

### Další krok

- Pokračovat dalším měřeným hot pathem; nejprve ověřit callers, vstupy/výstupy,
  duplicitu v NativeCore a skutečný přínos. Odmítnutí musí stát na měření obou
  implementací; textová pravidla nad drženým stringem neportovat jen pro čas.
- Po změně Rust zdroje používat u `build-test.ps1` existující `-Force`; běžný
  test cache v tomto cyklu nepoznal změnu native source a vrátil cache hit.
- Implementovat nejmenší bezpečnou úplnou opravu, ověřit parity a stávající
  cílené testy, pak scoped commit, strict release, SHA-ověřená instalace a
  record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb či
  browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43. Staré 3 372
  testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
