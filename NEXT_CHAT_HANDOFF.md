# Next chat handoff

## Živý stav (24. 11. 2026, ověřeno `get-live-project-state.ps1 -AsJson` po instalaci)

- Source `17.97.0`, VerifiedRelease `17.96.0`, Installed `17.96.0.0`.
- Instalátor: `C:\Users\spnka\Desktop\Glass_Optimizer_Setup_Compact.exe`,
  46,97 MB, SHA256 `412C997AA80188A66C56FBFDB8C6AC4269C73F0027FE263EB71C1C6C804C8224`,
  HKLM `DisplayVersion=17.96.0`, EXE i RuntimeHost `17.96.0.0`.
- Nativní jádro: `Spanky.NativeCore.dll` SHA256
  `49A329B595CE4CB7DE87DAF2A70C4FE5262B3F18528B8DD41BCECDEC80ED0D1B`, 733 184 B
  (shodné v Program Files, ve `src/SpankyhoOptimizer/Native` i v committu),
  crate `13.16.0`, Runtime ABI `0x000D3800`, `RuntimePolicyAbi` `0x000D1900`.
- Dávka 94 commit `cdce16d`; do commitu jsem nezařadil buildové artefakty
  (`CURRENT_STATE.md`, `RESUME.md`, `.ai-state/*`), ty patří record commitu.
- Brána 132,89 s (`RELEASE_OK`), CoreTests 116/116, QualityTests 43/43,
  Rust 62/62, clippy čistý, `--drift-watchdog-smoke` exit 0.

## Co dávka 94 udělala

- Opravena skutečná chyba v poradci: rádek `NTFS 8.3 names` bral číslici
  „volume state is: N“ a popsal ji škálou politiky, takže na C: (svazek 0,
  politika 1) tvrdil „Enabled on all volumes“, kde `fsutil` z obou dovozuje
  `DISABLED`. Nyní se čte kotvená souhrnná věta
  `Based on the above settings, 8dot3 name creation is …`; kotva je nutná,
  týž základ se objevuje i v obou závorkách. Bez věty (`Error 5`, zkrácený
  výstup) je výsledek `Nezjištěno`.
- Proč to zůstává proces, je změřeno: elevated probe našel v `MountedDevices`
  jen hodnoty – pod `\DosDevices\C:` (i D:, E:, V:) žádný podklíč, kde by stav
  svazku bydlal; politika `NtfsDisable8dot3NameCreation` je v
  `Control\Filesystem` jedna pro celý systém. Teplé čtení 12 ms, studené 344 ms.
- Dvě pravidla pro číslice (stav svazku, `8dot3name`) z jádra odebrána, protože
  po opravené větě neměla volající – nevyužívaný export nenechávám. ABI
  `0x000D3800` beze změny, protože starý volající dostane `-1` a zůstane u
  vlastního vzoru. Crate `13.16.0`, `SSD_TRIM_PARSER_SMOKE_OK … eight=verdict-only …`.
- Parita po zkrácení sondy: 815 888 srovnání, 0 rozdílů, 36 102 odmlčení (0 v
  ASCII), `retiredRules=2 stillAnswering=0`.

## Další krok (v pořadí, bez nového rozhodnutí)

1. Kandidáti, co zůstávají managed, jsou uzavřeni pravidlem z dávky 93 (textové
   pravidlo nad stringem v paměti neurychluje): `DnsResolverCatalogService.ParseUpstreamSource`,
   `GTweakLocalScriptService` sken `https?://…`, `debloat-repair-log.txt`.
   Otevřít se smí jen ten, u čeho sonda prokáže, že nahrazuje spuštění procesu.
   Inventura 175 launchů už žádné „proces na položku" nenašla.
2. `drivers` a `repair-scan`: než zůstanou ve zděděném toku, potřebují
   v-process náhradu tvrdého zabití child procesu (45 s resp. 2 min).
3. Debloater zůstává na deployment API a je poslední; reálný čas otevření
   a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
4. Cyklus: změna → cílená sonda na `src/.../Native/Spanky.NativeCore.dll` pod
   `pwsh` 7 → blok CHANGELOG **před** bránou → scopový commit →
   `build-release.ps1` pod `pwsh` 7 → `--silent-install` přes UAC → EXE/DLL/HKLM
   → `get-live-project-state.ps1 -AsJson` → řádek 1 WORK_PROGRESS na nové
   Source číslo → record commit.

## Neměnit

- Čtyři AC hodnoty `Never` (`SUB_DISK DISKIDLE`, `SUB_VIDEO VIDEOIDLE`,
  `SUB_SLEEP STANDBYIDLE`, `SUB_SLEEP HIBERNATEIDLE`) v
  `PerformanceProfilesService` i ve čtyřech `call :ensure`
  `PowerPlanGuardService.BuildGuardScript`; živý power plán nedotknout.
- Žádná diagnostická novinka v UI; žádná nová testová souborová rozšíření
  (CoreTools 9 zdrojů / 116 testů = 24 v bráně + 92 cíleně, Quality 43 zvlášť).
- `PrivilegedActions`, `ServiceSafetyService`, `TaskSafetyService`,
  `IsProtectedPackageName` a ochranné read-back zůstávají managed.
- Žádné živé zásahy do NIC/DNS/registru/driverů/služeb, žádná RAM optimalizace.
- XAML a `MainWindow*` code-behind (vzhled) neměnit; shell zůstává WinUI 3.
