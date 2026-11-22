## 17.71.0 - 22. 11. 2026, Dávka 64 vydána a nasazena jako 17.70.0
- Vydání 17.70.0: brána RELEASE_OK 128,72 s (end-to-end 154,47 s), kompakt
  46,94 MB SHA `7E804847ED6DE002ECCBCADBCDA2CC48F950FCC0A2E143C93D3526D276F88AB9`
  shodný u artifactu i desktop kopie, `--silent-install` přes UAC s EXIT=0.
  EXE 17.70.0.0, `Spanky.NativeCore.dll` stále
  `01CB60C5DEC703068FF11EA57DC1ABDB8EC67C576E46479234C9810CA7860126` (Rust bez
  změny). CoreTests 24/24 v bráně plus 92/92 power-plan regresí cíleně,
  QualityTests 43/43. Zdroj po bráně 17.71.0.
- Průlom cyklu: working tree nesl 322 sledovaných a 12 nových souborů cizí
  rozepsané práce. Uložena třími lokálními commity bez zahození obsahu a bez
  push (`f4616af` src, `df25af5` nástroje, `83aa5b2` metadata), poté 0 dirty.
  Diff neobsahoval tajné údaje, 4 soubory byly jen EOL šum a křivka čtyř
  hodnot `Never` zůstala nedotčená. Tím padla výhrada „nesahat na cizí
  soubory“ - další dávky můžou pokrývat i worker protokol a AI služby.
- Dávka 64: `disconnected-usb-hid-remove` chyběl v
  `WorkerPrivilegePolicy.PrivilegedActions`, takže by worker mažel zařízení
  přes `SetupDiRemoveDevice` bez elevace a jen selhal na přístupu. Port
  `UiPageCacheBudgetPolicy.SelectEvictions` navíc volal
  `RequireRuntimePolicy()` (hází) a přišel o managed výběr, ač se evikce
  pouští přímo v navigaci (`MainWindow.Lifecycle.cs:62`, `:221`) bez
  `try/catch` - nedostupné jádro by shodilo aplikaci. Nativní cesta zůstává
  první, při nedostupnosti se vrací obnovený managed výběr.
- Důkaz evikcí: 40 000 náhodných inventur (až 25 položek, velikostně odlišná
  a prázdná jména, shodná časová razítka, chybějící aktuální i cílová sekce)
  dalo 0 rozdílů. Na 200 000 volání je nativní cesta 688 ms proti 179 ms
  managed, tedy 3,44 proti 0,90 mikrosekundě - port tenhle heuristický výběr
  neurychluje, drží se sjednocením přístupu, ne výkonem.
- Zamítnuto měřením, ne odhadem: naivní escapování v `PowerShellRunner.cs:18`
  a `SpicetifyService.cs:508` nemůže nastat, protože cesta musí končit `.ps1`
  a název tématu je jméno adresáře. `schtasks /TR` v
  `PowerPlanGuardService.cs:75` se nemění - střeží čtyři hodnoty `Never` a
  jeho chování nelze ověřit bez živého zásahu do Task Scheduleru.
- Zůstává: read strana portu je vyčerpaná (GTweak point-read 0,90x,
  registrační zápis 6,7 mikrosekundy proti 1 550 mikrosekundám za durabilní
  zápis souboru, 190 ms sidebaru tvoří WinUI prvky). Další kvantace se měří
  exit kódem nebo `Stopwatch` ve sondě, ne stěhováním dispatch.
