## 17.72.0 - 22. 11. 2026, Dávka 65 vydána a nasazena jako 17.71.0

- Vydání 17.71.0: brána `RELEASE_OK 138,35 s`, kompakt 46,94 MB
  SHA `616BB39877B0C6207EF1EC474E29A79DAF79BBFFB32DA196E2559F4F62B7CE78`,
  `--silent-install` přes UAC s EXIT=0, EXE `17.71.0.0`. CoreTests 24/24 plus
  92/92 power-plan regresí cíleně, QualityTests 43/43. Zdroj po bráně 17.72.0.
- Poprvé po několika cyklech se změnilo nativní jádro:
  `Spanky.NativeCore.dll` je `461371CCD93686865EABFCBE6FA2DE14C4FC78817F35025FE5DE8607E55C3CDA`
  o 670 208 B proti dosavadnímu `01CB60C5…0126`. Z crates odešel jediný export
  bez volajícího, `spanky_try_read_process_cpu_time`; číslo ABI se nemění,
  C# ho nikdy neimportoval.
- Sken mrtvých exportů musí pokrýt i dynamické vázání:
  `spanky_runtime_host_should_run_in_session` se bere přes
  `NativeLibrary.TryGetExport` v `RuntimeHostNativeSessionPolicy.cs:33`, takže
  čistý výčet `[DllImport]` dal dva falešné nálezy.
- Audity bez nálezu: 42 akcí switch odpovídá `HandledActions` a žádná mutace
  nechybí v `PrivilegedActions` (`repair-scan` je inventura); 266 trojic
  `catch` vypínajících jádro sahá jen nad třemi chybami zavedení; 70 volání
  házejících nativních metod bez lokálního `catch` je kryto o úroveň výš
  (navigace `MainWindow.Navigation.cs:129`, agent smyčka
  `FanProfileService.Core.cs:360`, `AdaptivePowerEppTuner.cs:117`).
- Zůstává bez změny: `WindowsModernizerService.Part03.cs:209` staví
  `schtasks /TR` a jeho chování nelze doložit bez živého zásahu do Task
  Scheduleru, který je zakázán. Read strana portu je vyčerpaná; další kvantace
  se měří exit kódem nebo `Stopwatch` ve sondě, ne stěhováním dispatch.
