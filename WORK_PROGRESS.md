## 17.106.0 - 24. 11. 2026, Dávka 103 (vydáno jako 17.105.0): Tři tabulky tierů, nad kterými rozhoduje zásah, odpovídá jádro

- Předpony cest úloh (`TaskSafetyService`, 7 kritických + 7 podmíněných), jména
  služeb (`ServiceSafetyService`, 25 + 20) včetně přípony instance jednoho
  uživatele (`CDPUserSvc_f4a2`) a sekce automatického enginu
  (`AiAutomaticMutationGuard`, 4 sekce + skupina Explorer + předpona `ai.`)
  odpovídá `safety_tiers.rs` čtyřmi exporty
  `spanky_task_path_safety_level`, `spanky_service_name_safety_level`,
  `spanky_ai_tweak_section_is_manual`, `spanky_ai_tweak_id_is_owned`. Čísla
  úrovní jsou shodná s `TaskSafetyLevel` i `ServiceSafetyLevel`, volající jen
  přetypuje; `-1` zůstává „žádný verdikt". Crate `13.24.0`, ABI `0x000D4000`.
  Důvod: omyl ve svolující straně vypne servicing úlohu, zastaví kritickou
  službu nebo pustí engine do teritoria člověka.
- Parita 540 verdiktů, 0 rozdílů oproti pravidlům přesně tak, jak stála před
  portem: 159 cest (67/65/27 kritická/podmíněná/volná), 172 jmen služeb
  (78/69/25), 94 dvojic sekce × skupina (62/32) a 15 identifikátorů (3/12);
  498 vzalo jádro, 7 padlo na čtecí strop. Diff tabulek: 65 položek přijalo
  jádro všech 65 a z 3 476 jednonáhradkových mutací ani jednu. Hranice:
  null pointer `-1`, vnitřní nula odmítnuta 4/4 a produkce stejná 4/4, na
  hranici 1 048 575 odpověď přišla, o znak dál už ne. Sonda
  `devtools/probe-safety-tiers-native.ps1`.
- Poprvé jádro nad U+007F neodmítá, ale odpovídá, a stojí to na změřeném
  předpokladu: sweep 65 408 BMP jednotek proti 26 ASCII jehlám vlastních
  tabulek dal `ascii_fold_would_mislead=0`. Jediná jednotka s ASCII
  invariantním velkým písmenem je dlouhé s (`017F->S`) – proto se porovnává
  jen okénko celé ASCII. Korekce davky 102: `fold_unit` z Rustu skládá i
  tečkované i, .NET `ToUpperInvariant` ne.
- Zůstalo managed s důvodem: české důvody přiřazené k tieru, brána
  `build >= 26100` a rozbalení `TweakDefinition` - to nejsou textová pravidla.
  Neportují se čištění jmen souborů přes `Path.GetInvalidFileNameChars()` ani
  `LooksLikeDirectDownload` nad `Uri`; obojí je gramatika runtime, ne tabulka.
  Měření (20 vstupů × 200): 0,83 µs managed proti 1,84 µs jádrem - port
  nezrychluje, přináší pokrytí a jedinou fail-closed hranici.
- Vydáno: obsahový commit `c6120cd`, brána `RELEASE_OK total=128,54s`
  (`17.105.0 -> 17.106.0`), instalátor SHA
  `97F3548AEA85298D60D1D2B1E2C9BB80D9D97BBDF55DEBEA074497427124FFD8` (46,99 MB),
  EXE i RuntimeHost `17.105.0.0`, HKLM `17.105.0`, DLL
  `844E1BB8…CD199D9D` / 785 920 B (shodná s `NATIVE_BUILD_OK` i working tree),
  24+43 v bráně, CoreTests 116/116. Vzhled ani UI se nezměnily.


## Dávky 72-102 (17.76.0-17.104.0) – zkráceně

Detaily, čítače a nástrahy jsou v CHANGELOGu a ve sdílené poznámce AI Memory.

- 102-101 / 17.104.0 (`a6b6910`, record `b61a280`) a 17.103.0 (`13f2c3a`):
  tabulky jmen, nad kterými rozhoduje mazání (`protected_names.rs`, 9 + 5 + 2
  jmen; parita 396 verdiktů, 16/16 členů přijato, z 167 mutací ani jedna), a
  šest strážných pravidel před rozbalením, zásahem nebo stažením
  (`entry_guard.rs`, `name_rules.rs`, `release_guard.rs`; 439 verdiktů).
  `IsNullOrWhiteSpace` / `IsPathRooted` / `Split('.')[0]` zůstávají gramatika
  .NET runtime. Crate 13.22.0-13.23.0, ABI `0x000D3E00`-`0x000D3F00`.
  Nad U+007F tu jádro ještě odmítalo.
- 100-99 / 17.102.0 (`8e1f680`) a 17.101.0: klasifikační seznamy
  (`worker_actions.rs`, `critical_service.rs`; 583 verdiktů) a rozhodovací
  tabulka Default Guardu (`default_guard.rs`, matice 4 356) jsou data v
  jádře. Nástraha: `IsCriticalService` nad U+007F volí větev s
  `ToLowerInvariant`, která rozloží U+212A jinak než ignore-case.
  Crate 13.21.0, ABI `0x000D3D00`.
- 98-97 / 17.100.0 (`a2a57f7`, record `72e8687`) a 17.99.0 (`789ffe9`): brána
  privileged spouštění rozhoduje v `privileged_gate.rs` (86/86), katalog
  upstream resolverů v `dns_upstream.rs` (0 rozdílů nad dokumentem 62 188 B);
  `Uri.TryCreate` ořízne okraje, bere `\\` jako `/` a prázdný port = výchozí.
  Nález mimo port: reset na DHCP (`source=dhcp`) schválená smlouva zamítá –
  čeká na rozhodnutí zadavatele.
- 94-96 / 17.94.0-17.98.0: rádek `NTFS 8.3 names` lhal – teď čte kotvenou
  souhrnnou větu; inventura ovladačů v procesu (SetupAPI 110-160 ms);
  revalidace schéma přešla z `powercfg` (20,2 ms) na `PowerGetActiveScheme`
  (0,101 ms); `defrag /A` zamítnuto: na 26300 chybí `defragapi.dll`.
- 91-93 / 17.93.0-17.95.0: třináct otázek nad textem nástroje, tři kodeky v
  `clixml.rs`, hranice slova v `word_class_table.rs` (oracle `[regex]'\b='`;
  `U+200C`/`U+200D` se liší oproti `\w`). 2 822 019 srovnání, 0 rozdílů = nic
  se nezrychlilo. Zákon: pravidlo nad stringem v paměti nezrychlí, jen tam,
  kde nahradí launch procesu. Crate 13.13.0-13.21.0.
- 72-90 / 17.76.0-17.92.0: rozbalení `DisplayName`, cílový dotaz na identitu
  balíčku, `powercfg /aliases`, `compact`, `wevtutil cl`, kodér tabulky
  `winget upgrade`; úklid diagnostiky (45 markerů, 147,4 MB), bílé bliknutí
  při otevírání/zavírání (`hbrBackground` třídy `Win32Window`), read kandidáti
  uzavřeni měřením, DF test bez `ping.exe`, memoizace `DebloatSearch.Normalize`,
  IPv4 zápis MTU, seed Core v bráně, `PlanLogos` bez dvojího WinRT čtení,
  kořen balíčku z `PackageRootFolder`.

## Still open

- „Proces na položku" zbývá už jen `defrag /A` (zamítnuto měřením). Inventura
  175 launchů je jinak fallbacky a mutacemi; read strana workeru je proměřená.
- Zbylé nástroje jsou produkt nebo brána: `winget` (struktura jen v COM API),
  `dism`/`sfc`/`takeown`/`icacls`/`fsutil`/`netsh` servicing,
  `pnputil`/`bcdedit` privilegovaný zásah, `tar -tf` samo, `whoami /groups`
  ověření tokenu, `GTweakLocalScriptService` spouští skripty uživatele.
  U privilegovaných startů, Default Guardu, klasifikačních seznamů, šesti
  strážných textových pravidel, tabulek jmen pro mazání a tabulek tierů pro
  zásah už rozhoduje jádro; samo spuštění a zápis zůstávají, registry mutace
  na trvanlivém zápisu.
- Další krok: ověřování argumentů privilegovaného spouštěče. Zavřeno bez portu
  s důvodem: `SanitizeFileName` (`Path.GetInvalidFileNameChars()`),
  `LooksLikeDirectDownload` (`Uri`) – gramatika runtime, ne tabulka; stejně tak
  HTTP produktová cesta (`GTweakToolsetService` sken staženého HTML).
  Zákon z dávek 93, 98-103: portuje se jen launch procesu nahradit nebo
  fail-closed hranice.
- IPv4 zápis MTU funguje; skutečná změna hodnoty na živém rozhraní s rollbackem
  spuštěná nebyla (důkaz je idempotentní zápis).
- Debloater zůstává na deployment API a je poslední; reálný čas otevření
  a vizuální potvrzení bliknutí z 17.77.0/17.78.0 dluží uživatel.
- Pokrytí (ne rychlost), přeříkáno po davce 103: C# 163 273 ř. (`src/**/*.cs`
  bez `obj`/`bin`), z toho `MainWindow*.cs` 46 976 = vzhled a `Services/`
  108 531; Rust 30 570 ř. v 50 souborech a 375 `#[no_mangle]` exportů
  (371 z davky 102 + 4 nové, všech 375 jmen jedinečných).
- Předexistující, cizí, nezasahoval jsem: „Invalid AI app OWNER journal" 91x,
  `CrashDumpService` bez retenčního okna. Žádná nová diagnostická UI.
