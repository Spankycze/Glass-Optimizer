<p align="center">
  <img src="screenshots/hero-banner.svg" alt="Glass Optimizer — Dark Glass ovládací centrum pro Windows 11" width="100%" />
</p>

<p align="center">
  <a href="#cestina"><strong>🇨🇿 Čeština</strong></a> ·
  <a href="#english"><strong>🇬🇧 English</strong></a>
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest">
    <img src="https://img.shields.io/github/v/release/Spankycze/Glass-Optimizer?label=verze&style=for-the-badge&color=10b981" alt="Aktuální ověřená verze" />
  </a>
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases">
    <img src="https://img.shields.io/github/downloads/Spankycze/Glass-Optimizer/total?label=sta%C5%BEen%C3%AD&style=for-the-badge&color=2563eb" alt="Počet stažení" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2011-x64-0ea5e9?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/WinUI%203-.NET%2011-6366f1?style=for-the-badge" alt="WinUI 3 a .NET 11" />
  <img src="https://img.shields.io/badge/Rust%201.101-100%25%20Smooth%20%26%20Core-f97316?style=for-the-badge&logo=rust&logoColor=white" alt="Rust 1.101 Smooth & NativeCore" />
  <a href="CHANGELOG.md">
    <img src="https://img.shields.io/badge/CHANGELOG-historie-334155?style=for-the-badge" alt="Historie změn" />
  </a>
</p>

<p align="center">
  <strong>Glass Optimizer</strong> spojuje 100&nbsp;% Rust <strong>Smooth skleněnou lištu</strong>, plovoucí systémové widgety, skleněné kontextové menu plochy, skleněného Správce úloh, plynulé GPU animace oken, herní režim, chlazení i lokální AI automatizaci do jedné rychlé <em>Dark Glass</em> aplikace pro Windows 11.
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~36,5 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Hlavní novinky ve v18.187.0

- **Jednotky větru v počasí, klávesnice ve všech kartách a společné akce mazlíčků (`18.187.0`):** při přepnutí počasí na `°F` se vítr automaticky převádí na `mph` (`°C` zůstává v `km/h`); přibylo ovládání klávesnicí ve skleněných Vlastnostech (`Ctrl+Tab`), Správci úloh (`Ctrl+Tab`, `↑`/`↓`, `Home`/`End`), kartě Napájení (`↑`/`↓`, `1`–`5`) a Bluetooth baterii (`F5`/`R`); mazlíčci si pamatují režim Hra s kurzorem i po restartu a při obou zapnutých mazlíčcích nabízí pravé menu společné uspání/probuzení a návrat na lištu.

- **Rozšířená přihrádka Shelf, hra mazlíčků s kurzorem a vylepšená vedlejší lišta (`18.186.0`):** Shelf přidává tlačítka Umístění a Rozbalit (ZIP do nové složky) i plné ovládání klávesnicí (`↑`/`↓`, `Home`/`End`, `Enter`, `Delete`, `Ctrl+C`); mazlíčci dostali v pravém menu režim Hra s kurzorem (s úsporným klidem při nečinnosti) a samostatný přepínač AI reakcí zvlášť pro pejska a pro kočku; lišta na vedlejších monitorech má klikací hodiny s datem, zavírání oken středním klikem a lepší odezvu při změně DPI/rozlišení.

- **Sjednocené panely Síť/Disky/Paměť, převody, rychlejší přepínač i schránka a hudební mazlíčci (`18.185.0`):** panel sítě má dvoulinkový graf i 2sloupcový přehled relace, disky mají barevný údaj obsazení a dvě akční tlačítka, paměť ukazuje i volnou RAM; Rychlé hledání přidává převody teplot, `px`/`rem`, rychlosti, `dnes`/`týden` a zkratky `tr `, `r `, `so `, `ai `; Alt+Tab zavírá okna středním klikem + `Home`/`End`; schránka podporuje `Home`/`End`/`PageUp`/`PageDown`; mazlíčci se pohupují do hudby s notou `♪` a navzájem se zdraví.

- **Vylepšená kočka, rychlé menu, bublina AI a nižší zátěž (`18.184.0`):** kočka dostala 4 nové pózy ve stejném stylu jako pejsek, oba mazlíčci ukazují při najetí krátkou bublinu s názvem pracujícího/čekajícího AI programu (klik na `•••`/`?` přepne přímo na jeho okno), pravý klik otevře rychlé akční menu a výrazně klesla zátěž procesoru při aktivní AI animaci.

- **Mazlíčci reagují na AI programy (`18.183.0`):** pejsek i kočka zobrazují stav AI nástrojů (OpenCode, OpenChamber, Copilot, Claude Code, Codex, Antigravity, Aider, Cursor, Windsurf, Zed, Ollama, LM Studio, ChatGPT a další) — při práci `•••`, při čekání na odpověď naklonění hlavy s `?`, po dokončení oslava a při chybě oklepání. Lze vypnout v Nastavení lišty.

- **Nový Shiba Inu pejsek a bohatší animace mazlíčků (`18.182.0`):** pejsek na liště i ploše má úplně nový ručně kreslený vzhled ladící ke kočce (včetně 4 nových póz), oba mazlíčci reagují na přiblížení kurzoru, pohlazení i dvojklik (srdíčka, zvukové vlnky, jiskřičky a plynulá `Zzz`), a překreslování v klidu je šetrnější k procesoru.

- **Ovládání podmenu klávesnicí a nové akce ve Smooth Souborech (`18.181.0`):** kaskádová podmenu na ploše i kontextové menu v Rychlém hledání podporují šipky, `Home`, `End`, `Enter`, `Esc` a v podmenu i rychlý skok psaním prvního písmene; ve Smooth Souborech přibyly akce **Otevřít v programu…**, **Komprimovat do ZIP** a **Rozbalit zde**.

- **Lehčí běh na pozadí, klávesy v kontextovém menu a vylepšené Soubory i Rychlé hledání (`18.180.0`):** widgety procesoru a grafiky už při zavřených panelech neskenují procesy (naměřený pokles klidového CPU hlavního procesu lišty o **53 %**), kontextové menu plochy nově podporuje `Home`, `End` a skok psaním prvního písmene, ve Smooth Souborech se `Vložit` řídí schránkou a přibylo `Vložit zástupce`, a v Rychlém hledání přibyly akce a zkratky `Ctrl+Shift+C/E/T/Enter`.
- **Samostatné Smooth panely CPU/RAM a GPU a vylepšené kontextové menu (`18.177.0`–`18.179.0`):** widget procesoru a grafické karty na liště má každý vlastní přehledný panel v jednotném stylu lišty (CPU s grafem, teplotou, kartou paměti RAM a top aplikacemi; GPU s VRAM, enginy a top aplikacemi). Kontextové menu plochy opravuje a aktivuje tlačítko **Vložit** pro soubory zkopírované ze správců souborů (včetně RustyFiles i Průzkumníka), přidává **Vložit zástupce**, spolehlivé **Vrátit zpět** (`Ctrl+Z`), plynulejší kaskádová podmenu při šikmém pohybu myší, přesnější navigaci šipkami a české překlady; přibyly oddělovače v menu oken a akce v Průzkumníku souborů (Kopírovat jako cestu, Otevřít v Terminálu).
- **Svižnější animace podle frekvence monitoru a upozornění agentů (`18.169.0`–`18.176.0`):** animace minimalizace, obnovy i maximalizace oken se řídí skutečnou obnovovací frekvencí monitoru bez problikávání a záseků; přibyl graf veřejné aktivity GitHubu na liště, upozornění pro OpenCode/OpenChamber/Copilot a krátký zvuk při kliknutí na tlačítka.

- **Nový ukazatel grafiky a procesoru, karta This PC a zvířátka na ploše (`18.167.0`):** grafika na liště ukazuje vytížení, teplotu a paměť s grafem průběhu, procesor dva kruhy pro CPU a RAM; jedno kliknutí otevře přehlednou kartu „This PC“ s nejvíc zatěžujícími aplikacemi a dvojklik spustí Správce úloh. Na liště i ploše může žít černá kočka s fialovým ocasem a nový shiba pejsek se svítícím obojkem — obě můžete přetáhnout kamkoliv a zůstanou na místě i po restartu, s nastavením velikosti, volného pohybu a samostatných přepínačů v Nastavení lišty.
- **Plynulé animace oken na 170 Hz monitorech (`18.165.0`):** návrat okna z lišty už na rychlých monitorech neskrápne na nízký snímkový počet — kompozitor drží plnou obnovovací frekvenci od začátku letu až po hladký závěr, a zaostření předává oknu právě po dosednutí.

- **Smooth Desktop 1.0.10–1.0.13 novinky pro Smooth lištu a Soubory (`18.161.0`, 100 % Rust):** dvě složky vedle sebe v jednom okně Souborů (tlačítkem v liště okna nebo přetažením záložky na levou či pravou stranu, každá s vlastní cestou a posuvem); přetažení aplikace ze Startu nebo z výsledků hledání na plochu či do složky pro vytvoření zástupce; výsledky souborů až na 100 položek k rolování bez zvětšení Startu i rychlého hledání, volitelné okamžité hledání přes běžící program Everything a přehrání pozastavené hudby z hledání; Esc zavře panel lišty, rychlé hledání, snímek obrazovky nebo výběr barvy bez propadnutí do aplikace pod ním (video v celé obrazovce zůstane v celé obrazovce) a rychlé hledání přes video v celé obrazovce neodhalí lištu; tlačítka pauzy a ukončení časovače přímo u hodin, vlastní program místo Správce úloh (ve výchozím stavu prázdné = skleněný), druhý pokus a srozumitelný důvod chyby při nespuštění aplikace, posouvání seznamů prstem, rychlejší otevírání panelů počasí a vykonu přímo z kliknutého místa nad lištou a volitelné nové volby vzhledu (graf stahování i odesílání, stejný styl data a času, mezera kolem maximalizovaných oken — ve výchozím stavu vypnuté a dohledatelné přes vyhledávání v Nastavení lišty).
- **Genie s jemným zaoblením a nové ovládání lišty (`18.159.0`, 100 % Rust):** oficiálně vylepšený Genie ze Smooth Desktopu 1.0.10 s kruhově zaoblenými rohy letících oken a plynulým sledováním změny okna hned po otevření; hlasitost každé aplikace kolečkem myši nad její ikonou na liště a ztlumení přes Ctrl+klik (s volitelným obrácením směru kolečka); volitelná zkratka jazyka klávesnice u hodin (CZE, ENG…) s přepnutím na klik; typové filtry hledání (`app:`, `file:`, `folder:`, `.pdf:` i `.pdf:` pro nejnovější PDF) a všechny nové volby dohledatelné přes vyhledávání v Nastavení lišty.
- **Plynulé animace nového Genie (`18.158.0`):** opravené blikání na začátku minimalizace a duplicitní zobrazení okna při jeho návratu z lišty — okna nyní plynule vlétávají do ikony na liště a čistě z ní vylétají zpět, včetně hladkého otáčení směru uprostřed letu.
- **Nový Genie ze Smooth Desktopu 1.0.9 (`18.155.0`, 100 % Rust):** okna při minimalizaci a obnově vlétávají přímo do své ikony na liště a zpět v plné frekvenci monitoru — animaci pohání přímo kompozitor Windows, takže je plynulá i na integrované grafice a téměř nezatěžuje procesor. Platí pro minimalizaci, obnovu i otevření z lišty, zvládne okamžitě otočit směr uprostřed letu a při najetí na miniaturu umí ukázat celé okno (Peek).
- **Kompletní nastavení lišty se záložkou Domů a vyhledáváním (`18.155.0`):** Nastavení lišty má novou 9. záložku **Domů** a rychlé vyhledávání (česky i bez diakritiky, anglicky), které najde nová i všechna dřívější nastavení z Smooth Desktopu — stín a zaoblení rohů, vlastní klávesové zkratky s nahráváním, psaní ve složce, náhledy oken, velikost a přibližování ikon, zvýraznění aktivního okna, zavírání středním tlačítkem, skrytí aplikace z lišty, řazení ikon oznámení tažením, formát hodin, město i jednotky počasí a délku soustředění.
- **Průzkumník, hudba, hladší sklo a směšovač (`18.155.0`):** volitelné filtrování složky při psaní ve Smooth Souborech, přepínání na další obrázek či video ze složky v prohlížeči, ovládání hudby z rychlého hledání a přepínání přehrávačů kolečkem myši, hladší zaoblení rohů bez schodů a tmavých okrajů, nastavitelné nebo vypínatelné stíny a tlačítko **Směšovač** pro otevření směšovače hlasitosti v panelu zvuku.
- **Plynulé animace a okamžitější panely až do 240 Hz (`18.150.0`–`18.151.0`):** animace lišty, ikon i oken se synchronizují s obnovovací frekvencí monitoru a při přetahování oken už nevzniká dvojitý obraz; Rychlé nastavení, Start, Nastavení lišty i přepínání oken se otevírají bez záseků na pozadí a výrazně klesla klidová zátěž procesoru.
- **Novinky Smooth Desktop 1.0.7 a 1.0.8 (`18.149.0`):** vyhledávání v Nastavení lišty, společná škála zaoblení rohů, uzamčení ostrovů proti přetažení, 3 styly ikony baterie, vlastní formát hodin se živým náhledem, skleněné přejmenovatelné složky ve Startu s náhledy a rychlé zkratky složek v patičce Startu, náhled mezerníkem jako na Macu (Obojí / Podržet / Stisknout) a bezpečnější snímky obrazovky.
- **Opravy klávesnice a skrytých oken (`18.148.0`):** zkratky s klávesou Win a přepínání přes Alt+Tab už nenechávají zaseknutou klávesu Alt ani Win, restart agenta na pozadí nevypíná animace a kliknutí na lištu spolehlivě odkryje každé skryté okno.
- **Smooth Desktop 1.0.6 parity pro Smooth lištu, Průzkumník a Správce úloh (`18.147.0`, 100 % Rust):** hodiny na liště s volitelnými sekundami a vlastním formátem data i času (včetně živého náhledu v Nastavení → Obecné a stabilní šířky ostrova), přímé připojování/odpojování spárovaných Bluetooth sluchátek a reproduktorů z panelu Rychlého nastavení s přepnutím na stereo profil, profilový obrázek účtu Windows v patičce Startu, kliknutí na nový snímek obrazovky otevírající prohlížeč obrázků (tužka otevírá kreslení v Malování) + DComp výběr oblasti snímku rychlostí monitoru, návrat velikosti lišty po probuzení ze spánku, bezpečnější Win zkratky bez nechtěného Startu, vylepšený Smooth Průzkumník (Backspace zpět / Alt+Nahoru výš, skok psaním na název včetně české diakritiky, vyblednutí vyjmutých ikon, skrytí prázdných čteček karet, tiché vložení vyjmutých souborů do téže složky, otevření nepřístupné složky jako správce, O(1) cache pro desetitisíce souborů) a okamžité vypsání grafické karty ve Správci úloh.
- **Čistší a přehlednější sekce Internet / Síť (`18.146.0`):** ze záhlaví zmizela zbytečná tlačítka ručního a AI ladění, předvolby **Intel / Realtek** a doporučený profil síťové karty jsou hned pod stavem připojení, dlaždice mají jednotný Dark Glass vzhled bez prázdných štítků a pokročilé nástroje (MTU, test odezvy při zátěži, ovladač) jsou úhledně sbalené dole s líným načítáním.
- **Spolehlivé dokončení Intel / Realtek předvoleb po restartu síťové karty (`18.144.0`):** po restartu adaptéru Optimizer počká na plné obnovení IP adresy a konektivity (s ověřením více serverů), takže Realtek i Intel předvolby se aplikují čistě bez falešného rollbacku.
- **Průběh Intel / Realtek předvoleb s ukazatelem a čistší sekce Internet (`18.143.0`):** kliknutí na **Intel** nebo **Realtek** v sekci Internet otevře přehledné skleněné okno s progressbarem, živými kroky a výsledkem použití; zbytečný blok ručních pokročilých voleb síťové karty ze stránky zmizel pro rychlejší načtení a větší přehlednost.
- **Internet preset pro Intel a Realtek na jeden klik (`18.142.0`):** v sekci Internet (Výkon síťové karty) přibyla rychlá tlačítka **Intel** a **Realtek**, která bez zbytečných potvrzovacích oken jedním klikem vypnou úsporné funkce aktivní síťové karty, přeskočí nepodporované i už nastavené položky (bez zbytečného restartu adaptéru) a každou změnu ověří s automatickým návratem při chybě.
- **Přepínání zvuku na 1 klik/zkratku, multi-monitor Smooth lišta a herní výjimky (`18.140.0`):** pravý klik na ikonu hlasitosti ve Smooth liště nebo globální zkratka `Alt+Shift+A` přepne aktivní zvukový výstup (např. DAC/sluchátka ↔ monitor) se skleněným popiskem; nově lze zapnout skleněnou lištu s okny a hodinami i na dalších monitorech (s nulovou režií na 1 monitoru); v Gaming sekci přibyl seznam per-game výjimek pro automatický herní režim; z ikon CPU/GPU/RAM/Úložiště/Sítě na Přehledu zmizely čtvercové rámečky; 6. vlna optimalizací přesunula síťové čtení Přehledu do Rustu, zrychlila návrat do Blokace a Gamingu a dál snížila klidovou zátěž CPU i SSD zápisy na pozadí.
- **Vizuální polish Dark Glass UI, globální lišta změn a ergonomie dialogů (`18.138.0`):** sjednocené zaoblené zvýraznění virtualizovaných i klasických karet, jemné ztlumení nepodporovaných voleb, štítek `Restart`, tečka čekajících změn v kartách i levém menu, lišta rozpracovaných změn přetrvávající napříč sekcemi se správným českým skloňováním a `Ctrl+Enter`, tenké oddělovače skupin v levém menu bez rušivého scrollbaru, zavírání dialogů klikem mimo kartu a sladěný ledově modrý akcent `#60C8F8` u motivu *Černé sklo*.
- **Blokace pročištěná a bez duplicit (`18.136.0`):** sekce Blokace má nyní 23 přepínačů místo 60 položek (s českými popisky skupin úloh) a drží se blokování — overlaye, výjimky overlayů, telemetrie Windows a prohlížečů, AI v prohlížečích a updaters. Překrývající se řádky jsou sloučené: Recall ovládá jeden přepínač pro všech 5 politik (místo pěti řádků), Copilot jeden pro vypnutí i zákaz připnutí a vedle toho má Blokace tři jasné přepínače AI v prohlížečích (Chrome, Edge, Brave) a jeden sloučený přepínač telemetrických úloh CEIP a SQM.
- **Správné sekce, oprava ručního zapínání a spolehlivý návrat stavu (`18.136.0`):** tlačítka Widgets, Chat a Copilot na liště i Search Highlights jsou v UI / Exploreru, widgety na zamykací obrazovce u přihlášení, RTX Dynamic Vibrance v GPU / Display, Game Bar na pozadí v Gamingu, reklamy a personalizace, historie aktivit, tipy, Bing a NVIDIA telemetrie v Soukromí a běh aplikací na pozadí v Systémových tweacích. Opravena chyba, kdy ruční zapnutí Recall a Copilotu hlásilo blokaci AI politikou; sloučené přepínače fungují i na položkách zapnutých před Optimizerem a blok updaterů zvládá vedle služeb i úlohy Edge a Google.
- **Nová sekce Blokace — původní rozšíření (`18.130.0`):** v levém menu přibyla sekce Blokace, do které jsme přesunuli související přepínače z Gamingu, Soukromí, AI Debloateru, Systému a UI a doplnili chybějící volby — Steam web helper, Steam Fossilize, RTX Dynamic Vibrance, seznam výjimek overlayů a souhrnné vypnutí updaterů prohlížečů a Office. Vše zůstává výchozí vypnuté a vratné se zálohami.
- **Ověření ReBAR a PCIe linku a chytřejší USB porty (`18.128.0`):** nová kontrola v GPU / Display změří skutečnou velikost alokovaného grafického okna a porovná PCIe link s možnostmi slotu; stránka USB / HID upozorní na zařízení USB 3 běžící na rychlosti USB 2 a na myši sdílející port s náročnějšími zařízeními a nabídne opravu úspor jen pro konkrétní USB řadič s přesným návratem ze zálohy.
- **Herní overlay na volné noze, pozastavení stahování Windows při hře a herní seznam (`18.126.0`):** v Gaming sekci lze odděleně blokovat overlay Steamu, Discordu, NVIDIA, AMD, RTSS a Epic Games ve hrách, volitelně pozastavit aktivní stahování Windows Update během hry, nechat obnovit zapnuté blokace po startu launcheru a přidávat rozpoznané hry do seznamu her Windows; v Systémových tweacích je nové vyčištění záznamů FTH. Vše nové je výchozí vypnuté a vrací původní stav.
- **Nové volby pro soukromí, klid na pozadí a grafickou paměť (`18.124.0`):** cílené omezení pozadí pro Game Bar, Copilot a Phone Link bez dopadu na ostatní aplikace, vypnutí novějších diagnostických záznamů a startovních loggerů DiagTrack, zákaz stahování AI modelů a telemetrie v prohlížečích, ruční úleva systémové rezervy grafické paměti a kontrola zbytků jiných tweakerů ve Fixeru.
- **Jednotná černá skleněná lišta, bezposunová animace kliku a spolehlivé čisté animace oken (`18.119.0` – `18.122.0`):** výchozí vzhled lišty nově tvoří jedna souvislá průhledná černá skleněná pilule bez mezery mezi aplikacemi, widgety a stavovou částí (přepínatelná zpět na ostrovy); kliknutí na tlačítko už lištu neposouvá, ale přehraje čistý světelný skleněný puls; odstraněno problikávání a dvojité animace při otevírání, obnovování i maximalizaci, opraveno vynechávání animací z tlačítka minimalizace, po dvojkliku na záhlaví okna i při obnovování z lišty po delší době v klidu, a zajištěno spolehlivé přepínání na první klik včetně systémových aplikací Windows.
- **Otevírání aplikací z lišty na první klik a plynulejší animace (`18.116.0`):** tlačítka aplikací ve Smooth liště reagují až po samý spodní okraj obrazovky bez mrtvých mezer a neztrácejí rychlé kliknutí na nízké liště, minimalizovaná i překrytá okna se spolehlivě dostanou do popředí na první pokus a spouštění připnutých aplikací ani periodické kontroly na pozadí už nezasekávají animace lišty.
- **Spolehlivější instalátor, šetrnější čistič a čistší kurzory (`18.115.0`):** odinstalace při zapnuté Smooth liště spolehlivě obnoví nativní hlavní panel Windows a funguje i pro vlastní instalační složku, během instalace neproblikávají konzolová okna a aktualizace čeká na zavření staré instance; čistič „Uživatelský Temp“ chrání aktivní soubory mladší 24 hodin i shader cache (včetně nové cesty AMD `DxcCache`); přepnutí na menší balíček kurzorů čistí zbylé role z předchozího balíčku bez dvojitého kliknutí.
- **Kompletní revize a spolehlivé propisování všech tweaků (`18.114.0`):** opraveno vracení služeb nastavených na ruční spouštění, spolehlivé vypínání Audio Enhancements i při existenci dříve odpojených zvukových zařízení, čisté označování nepodporovaných hardwarových tweaků bez přerušení ostatních změn v dávce a filtrování skupin plánovaných úloh podle reálné přítomnosti v systému.
- **Spolehlivé potvrzování i rušení změn napříč celou aplikací (`18.111.0`):** opravena spodní lišta nevyřízených změn („Zrušit“ / „Použít změny“) i modální dialogy — odstraněn 3D posun, který ve Windows bránil kliknutí myší na tlačítka v Systémových tweacích a dalších sekcích.
- **Pět vln optimalizace výkonu a plynulosti (`18.108.0` – `18.113.0`, beze ztráty jediné funkce či vzhledu):**
  - **Výrazně lehčí běh 24/7 na pozadí:** služba na pozadí a Smooth lišta snížily klidovou zátěž CPU (až **−92 %** v čistém klidu), spotřebu paměti RAM (**−34 % až −62 %**), systémové I/O operace (**−79 % až −80 %**), čtení disku (**−51 % až −74 %**), počet handle/GDI objektů i VRAM (**0 MiB** v klidu). Zátěž NVIDIA GPU pro lištu se čte přímo bez těžkého systémového dotazování, změny ve Start Menu se hlídají přes události systému, nezměněné ostrovy lišty přeskakují přeměřování textů, regulace ventilátorů v chladném klidu šetří probuzení při zachování okamžité tepelné ochrany a globální klávesové zkratky při běžném psaní téměř nezatěžují systém.
  - **Plynulejší rozhraní a rychlejší přepínání sekcí:** klidová zátěž na Přehledu klesla o **−69 %** na hlavním UI vlákně, **−60 % až −78 %** u DWM kompozice a **−63 %** na GPU (včetně opraveného přeskakování klidového grafu sítě), přesun okna zatěžuje grafiku o **−88 % až −97 %** a CPU o **−56 % až −78 %** méně, změna velikosti okna spotřebuje o **−26 % až −35 %** méně CPU a o **−23 % až −32 %** méně GPU s přeskočením nezměněných grafů a ořezů, teplý start zrychlil o **−12 % až −19 %** a první klik sekcí je výrazně plynulejší (včetně okamžitého zobrazení hlavní skupiny „Windows“ v Systémových tweacích).
- **Z předchozí v18.107.0:**
- **Smooth Desktop 1.0.3–1.0.5 parity pro Smooth lištu (100 % Rust):** velké pole hledání ve Startu na celou šířku na přesnou piluli jako v originálním Smooth Desktopu, vlastní složky pro připnuté aplikace ve Startu (pravý klik → „+ Nová složka…“, přeskládávání i mazání složky s ponecháním aplikací připnutých v původním pořadí), výběr snímků obrazovky bez zbylých čar při táhnutí zpět a s překreslováním jen změněného místa, podpora gest touchpadu (3-finger klepnutí / Win+S pro Start, přejetí Ctrl+Alt+Tab pro sticky přepínač oken a návod v Nastavení → Zkratky), volitelné `Win+I` / `Win+Shift+I` pro Nastavení lišty (výchozí vypnuto), volitelné umístění Startu na pravý konec ostrova aplikací (výchozí vlevo) a spolehlivý dvojklik na vybranou složku ve Smooth Souborech. Bez nahrazování Exploreru (`Permanent mode` se záměrně nepřebírá).
- **Z předchozí v18.105.0 a novější řady:**

- **Dark Glass materiál karet a okna podle widgetů lišty:** místo mléčně modrého podkladu mají karty i celé okno hluboké tmavé prosklené sklo — ostrý bílý text i přes jasné video za oknem, jemný tenký okraj a ploché plochy bez 3D stínů. Levé menu si ponechává všechny původní barevné SVG ikony; vybraná položka má jemnou skleněnou piluli s tyrkysovým nádechem a malou tečkou vpravo.
- **Doporučený profil grafiky NVIDIA přímo do ovladače (bez NVIDIA App i Profile Inspectoru):** karta „Doporučený profil grafiky NVIDIA“ v sekci GPU / Display a 7 samostatných přepínačů ve skupině „NVIDIA ovladač“ nastaví režim napájení Normální, optimalizaci anizotropních vzorků, shader cache s automatickou kompilací a výchozí velikostí, Low Latency Mode na On (nikdy Ultra), vypnuté filtry a Photo mode a model DLSS podle generace karty (RTX 20/30 → Preset K, RTX 40/50 → Recommended). Zápis i výběr modelu běží v Rustu přímo přes NVAPI DRS, původní hodnoty se před zápisem uloží a tlačítkem „Obnovit původní nastavení“ se vrátí. Resizable BAR lze nastavit zvlášť pro konkrétní hru.
- **Doporučený profil přímo v Gamingu a Systému:** tlačítka „Použít doporučený profil“ a „Obnovit“ zapnou bezpečné položky Recommended a tlačítkem Obnovit se vrátí jen to, co profil zapnul — ručně zapnuté položky zůstanou. Každý tweak je jen v jedné správné sekci bez duplicit: „Nahrávání na pozadí“ (Record what happened) i „Virtual Machine Platform vypnuté“ jsou v Gamingu, Game DVR v Gamingu, ochrany jádra a BitLocker prevence v Systému a blokace driverů z Windows Update ve Windows Update.
- **Dialogy bez přebarvení aplikace do modra:** potvrzovací a informační okna i jejich podklad používají neutrální hluboké tmavé sklo — otevření dialogu už nikdy neroztáhne modrý nádech přes celé okno.
- **Vlastní snímky Win+Shift+S, náhledy PDF/HTML a pohodlnější lišta:** kombinace Win+Shift+S rovnou otevře náš výběr snímku bez oznámení Windows (jde vypnout). Ve Smooth Souborech zobrazí mezerník první stranu PDF i webovou stránku s bílým pozadím a psaní přímo do složky její obsah filtruje. Nový přepínač ukáže všechny ikony oznámení, přetahování souboru na lištu po chvilce přednese okno aplikace nebo plochu, mezera pod lištou a odstup oken od lišty jdou nastavit zvlášť a barvy z tapety se po změně tapety přepnou okamžitě.
- **Přesné teploty, opravy sekční a svižnost:** teplota základní desky se nově správně čte z čipu ITE IT8688E přes Rust bridge, takže Přehled ukazuje skutečnou teplotu desky místo pomlčky (3/3 senzory). Opraveno občasné prázdné zobrazení obsahu po přepnutí ze Systému nebo Power (kontejner využitý znovu dostane správnou průhlednost). Hodnoty na dlaždicích GPU a nadpisy skupin mají sjednocenou velikost a kompaktnější karty, Přehled používá méně vlastních skleněných vrstev (6 místo 10) a ikony se rastrovují jednotně bez opakovaného přepočítávání. Maximalizovaná okna čistě končí nad Smooth lištou a jejich obsah ji nikdy nepřejíždí.

### Další funkce, které zůstávají zachované

- **Smooth lišta (100 % Rust, bez DLL injekce do Exploreru):** plovoucí skleněné ostrovy s otočnou ikonou Start, připnutými programy jako ikonami, plnými názvy oken a živými DWM náhledy, moderním Start vyhledáváním (aplikace, soubory, kalkulačka, převody, barvy), panelem Home (kalendář, schránka, časovač, ovládání médií s živým vizualizérem), živým počasím, Rychlými nastaveními a skrytým trayem s přetahováním ikon. Plně nastavitelné téma (včetně automatického z tapety), písmo, výška, mezera, zaoblení, lem i průhlednost.
- **Plovoucí systémové widgety & AI limity:** modulární skleněné widgety vedle hodin — **CPU**, **GPU**, **RAM**, **Disky**, **Síť (↓/↑)**, **Čas u obrazovky** (lokální 30denní přehled) a **AI limity** (automatické načítání kvót nainstalovaných AI/dev nástrojů i vlastní plány). Každý widget lze v nastavení jednotlivě skrýt nebo přeskládat přetažením.
- **Smooth skleněné kontextové menu plochy (100 % Rust):** pravý klik na prázdnou plochu i na ikony na ploše otevírá matné skleněné menu ladící se Smooth lištou a Správcem úloh — bez problikávání Windows menu a bez DLL injekce. Podporuje 2 úrovně jako Windows 11 (*kompaktní + „Zobrazit další možnosti“*) i volbu *Rovnou plné menu*, horní lištu rychlých akcí na ikonách (*Vyjmout, Kopírovat, Přejmenovat, Odstranit, Vlastnosti*) a všechna reálná kaskádová podmenu. Kombinace `Ctrl + Shift + pravý klik` kdykoli otevře nativní Windows menu.
- **Skleněný Správce úloh (Sheen Dark Glass):** nativní skleněné okno v Rustu pro `Ctrl+Alt+Del` / `Ctrl+Shift+Esc` bez zásahu do systémového registru — procesy (s Eco režimem, prioritou a ukončením), živý výkon CPU/RAM/GPU/sítě/disků, aplikace po spuštění a služby. Kdykoli lze jedním přepínačem vypnout.
- **Zásadní snížení spotřeby CPU, RAM a zápisů na SSD:** optimalizace živých grafů snížila zátěž procesoru na stránce Přehled **5,8× (−82,8 %)**, stránka Power Plan má **0 % CPU** v klidu, samotná Smooth lišta na pozadí využívá jen ~**0,02 % celého CPU**, ukládání Času u obrazovky šetří **80 % zápisů na SSD** a všechny zavřené panely okamžitě uvolňují grafickou paměť.
- **Všechny funkce jedním přepínačem:** Smooth lištu, widgety, Správce úloh, kontextové menu plochy, animace oken i všechny 4 osy automatického herního režimu lze kdykoli čistě vypnout bez restartu.

---

## 🖼️ Ukázky rozhraní

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Přehled v Dark Glass rozhraní" width="96%" />
</p>

<p align="center">
  <img src="screenshots/gpu-nvidia-profile.png" alt="Glass Optimizer — Doporučený profil grafiky NVIDIA v Dark Glass" width="96%" />
</p>

<table>
  <tr>
    <td width="52%" align="center" valign="middle">
      <img src="screenshots/tray-popup-dark.png" alt="Obsidian tray hover popup" width="100%" /><br/>
      <sub><strong>Obsidian tray popup</strong> — čistě černé pozadí, teploměr CPU a RPM bary</sub>
    </td>
    <td width="48%" align="center" valign="middle">
      <img src="screenshots/glass-optimizer-fans.png" alt="Správa ventilátorů Lian Li UNI FAN SL-Infinity" width="100%" /><br/>
      <sub><strong>Ventilátory &amp; Direct HID</strong> — podpora Lian Li UNI FAN SL-Infinity a lokální AI predikce</sub>
    </td>
  </tr>
</table>

---

## ⚙️ Přehled funkcí

| Oblast | Popis |
|---|---|
| **Smooth Shell (100 % Rust)** | Plovoucí skleněná lišta, Start Spotlight, Home panel, počasí, Rychlá nastavení, skrytý tray, 7 modulárních systémových widgetů vč. AI limitů, **Nastavení lišty s 9 záložkami a vyhledáváním**, **skleněné kontextové menu plochy** (včetně kaskádových podmenu a ikon na ploše) a **skleněný Správce úloh**. |
| **Animace oken a nový Genie** | Genie ze Smooth Desktopu 1.0.9 běžící přímo v kompozitoru Windows (minimalizace přímo do ikony na Smooth liště a zpět v plné frekvenci monitoru, okamžitý obrat uprostřed letu, náhled celého okna) plus plynulé GPU animace otevírání, zavírání, zoomu, gelatiny, drag-time layout picker a přepínání virtuálních ploch s automatickým uvolňováním VRAM v klidu i při hraní. |
| **Přehled & Systém** | Živý přehled CPU, GPU, RAM, disků, sítě a teplot včetně **teploty základní desky**; ověřené systémové tweaky bez placeb, **tlačítko Doporučený profil a Obnovit v Systému i Gamingu**, soukromí, Explorer/UI a personalizace. |
| **Automatický herní režim** | Samostatná sekce Gaming se 4 vratnými osami (CPU + EcoQoS, RAM priorita + jednorázový trim, SSD/Disk I/O priorita a pozastavení animací) + ovládání Game Mode / Game DVR / Game Bar, vypnutí „Record what happened“ a „Virtual Machine Platform“ s varováním pro WSL2/VM. |
| **Dynamický Power Plan** | Adaptivní správa napájení s trvalou ochranou všech **4× AC `Never`** časovačů (disk, displej, spánek, hibernace) bez přepisování uživatelské volby. |
| **Obsidian Tray & Chlazení** | Čistě černý tray hover popup s kontrolou aktualizací na pozadí a přímým HID ovládáním **Lian Li UNI FAN SL-Infinity**. |
| **GPU, úložiště & síť** | Správa GPU/displeje, **Doporučený profil grafiky NVIDIA přímo do ovladače přes NVAPI DRS v Rustu** (bez NVIDIA App i Profile Inspectoru, se zálohou původních hodnot, per-game ReBAR a modelem DLSS dle řady RTX), vestavěný **NVIDIA Telemetry Reducer (NVTR)** s undo zálohou, paralelní čištění cache a NTFS komprese, NVMe/disky, USB/HID, síťové nástroje (vč. testu bufferbloatu), Windows Update, Po spuštění a **Spotify / Spicetify**. |
| **Knihovna kurzorů** | **22 balíčků kurzorů** s živým náhledem a stažením z internetu na vyžádání (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Read-back stavu Defenderu s bodem obnovy, opravy Windows a bezpečný Debloater s podporou **Windows 11 26H2**. |

---

## 🧩 Architektura (100 % lokální)

<p align="center">
  <img src="screenshots/architecture-dark.svg" alt="Lokální architektura Glass Optimizeru" width="100%" />
</p>

---

## 🛡️ Bezpečnost a ověření

- **Bez DLL injekce do Exploreru:** Smooth lišta, kontextové menu plochy i skleněný Správce úloh běží 100 % out-of-process v čistém Rustu — vypnutím se okamžitě vrátí původní prostředí Windows.
- **Read-back a WAL rollback:** Změny ověřují výsledek zpětným čtením; rizikové zásahy vyžadují bod obnovy.
- **Konzervativní lokální AI:** Bez cloudu, pouze nad allowlistem a s automatickým vrácením při regresi.
- **Ochrana napájení:** Trvale chrání všechny 4 časovače AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).
- **Striktní release brána:** Každé vydání prochází Rust + C# testy, UI/service/leak smoke testy a má **SHA-256 kontrolní součet**.

---

## 📦 Stažení a odkazy

- 👉 **[Stáhnout nejnovější verzi (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**
- 📋 Kompletní historie změn: **[`CHANGELOG.md`](CHANGELOG.md)**

---

<a id="english"></a>

<p align="center">
  <a href="#cestina"><strong>🇨🇿 Čeština</strong></a> ·
  <a href="#english"><strong>🇬🇧 English</strong></a>
</p>

# 🇬🇧 Glass Optimizer

<p align="center">
  <strong>Glass Optimizer</strong> combines a 100&nbsp;% Rust <strong>Smooth floating glass shell</strong>, modular system &amp; AI-quota widgets, glass desktop context menu, glass Task Manager, GPU window animations, Gaming Boost, fan control and local AI automation in one fast <em>Dark Glass</em> app for Windows 11.
</p>

## ✨ Highlights in v18.187.0

- **Weather wind units, card keyboard shortcuts & group pet actions (`18.187.0`):** switching Weather to `°F` now converts wind speed to `mph` (`km/h` for `°C`); keyboard navigation added to Glass Properties (`Ctrl+Tab`), Task Manager (`Ctrl+Tab`, `↑`/`↓`, `Home`/`End`), Power card (`↑`/`↓`, `1`–`5`), and Bluetooth battery (`F5`/`R`); pets remember Cursor Play mode across restarts and offer joint actions (Sleep/Wake both, Return both to bar) when both are enabled.

- **Richer Shelf tray, pet cursor play & polished secondary-monitor bars (`18.186.0`):** Shelf adds Reveal and Unzip (into a non-colliding sibling folder) plus full keyboard navigation (`↑`/`↓`, `Home`/`End`, `Enter`, `Delete`, `Ctrl+C`); pets gain a Cursor Play mode in their right-click menu (calming down when idle) and independent per-pet AI reaction toggles; secondary-monitor bars add clickable clock/date, middle-click window close, and DPI-change redraw handling.

- **Unified Network/Disk/Memory popups, new conversions, faster switcher & clipboard, musical pets (`18.185.0`):** Network adds dual download/upload sparklines and a two-column session card, Disks show % usage badges and side-by-side actions, Memory displays free RAM; Quick Search adds temperature, `px`/`rem`, speed, `today`/`week`, and `tr `/`r `/`so `/`ai ` shortcuts; Alt+Tab closes windows on middle-click plus `Home`/`End`; Clipboard adds `Home`/`End`/`PageUp`/`PageDown`; pets sway gently to playing music (`♪`) and greet each other when nearby.

- **Matching cat poses, AI hover bubble, quick menu & lower CPU (`18.184.0`):** the cat gets 4 new hand-drawn poses matching the Shiba puppy, hovering over a pet during AI activity shows a compact single-line status bubble (clicking `•••`/`?` focuses that AI window), right-clicking opens a quick Dark Glass action menu, and idle AI badge redraw CPU is significantly reduced.

- **Pets react to AI tools (`18.183.0`):** both pets reflect AI activity across OpenCode, OpenChamber, Copilot, Claude Code, Codex, Antigravity, Aider, Cursor, Windsurf, Zed, Ollama, LM Studio, ChatGPT and more — working dots (`•••`), head tilt with `?` when waiting for input, celebration on completion, and shake on failure (with a toggle in Bar Settings).

- **New hand-drawn Shiba Inu puppy & richer pet animations (`18.182.0`):** the desktop/bar puppy now features a completely new Shiba Inu art set matching the cat (plus 4 new poses); both pets react to cursor proximity, petting, and double-clicks (hearts, sound waves, sparkles, smooth `Zzz`), with lighter idle CPU redrawing.

- **Keyboard navigation in submenus and new Smooth Files actions (`18.181.0`):** cascading desktop submenus and the Quick Search context menu now support arrow keys, `Home`, `End`, `Enter`, `Esc`, and first-letter jump in submenus; Smooth Files adds **Open with…**, **Compress to ZIP**, and **Extract here**.

- **Lighter idle background, menu keyboard shortcuts, and upgraded Files & Quick Search (`18.180.0`):** CPU/GPU taskbar widgets no longer scan processes while closed (measured **−53%** idle CPU on the main bar process), the desktop context menu adds `Home`, `End`, and first-letter jump, Smooth Files gates `Paste` on clipboard contents and adds `Paste shortcut`, and Quick Search adds right-click actions plus `Ctrl+Shift+C/E/T/Enter`.
- **Distinct Smooth CPU/RAM & GPU popups and upgraded context menus (`18.177.0`–`18.179.0`):** CPU and GPU taskbar widgets now open separate Smooth-styled popups (CPU with sparkline, temperature, RAM card and top apps; GPU with VRAM, engines and top apps). The desktop context menu fixes and enables **Paste** for files copied from file managers (including RustyFiles and Explorer), adds **Paste shortcut**, reliable **Undo** (`Ctrl+Z`), a grace delay so cascading submenus stay open during diagonal mouse movement, keyboard navigation fixes, and Czech labels, plus window-menu separators and Smooth Files actions (Copy as path, Open in Terminal).
- **Refresh-rate-matched window animations and agent notifications (`18.169.0`–`18.176.0`):** minimize, restore and maximize animations follow the monitor's actual refresh rate without flicker or stalls; adds an optional GitHub activity graph on the bar, OpenCode/OpenChamber/Copilot notifications, and crisp click feedback sounds.

- **Refreshed GPU & CPU taskbar widgets, This PC card and desktop pets (`18.167.0`):** GPU shows load, temperature and VRAM with a small sparkline, CPU shows CPU/RAM double rings; a single click opens the clean "This PC" card with the busiest apps and a double-click opens Task Manager. A little black cat with a violet tail and a new Shiba puppy with a glowing violet collar can live on the bar or anywhere on your desktop — drag to place them and they stay right where you put them (even after restart), with settings for size, free-roaming, individual on/off toggles and reset-to-bar in Bar Settings.
- **Buttery-smooth window animations on 170 Hz monitors (`18.165.0`):** restoring a window from the taskbar no longer drops the Windows compositor from 170 Hz down to 50–80 fps — full refresh rate is held from takeoff to a smooth landing, and keyboard focus is handed to the window right after it lands.

- **Smooth Desktop 1.0.10–1.0.13 features for the Smooth bar & Files (`18.161.0`, 100% Rust):** two folders side by side in one Smooth Files window (toolbar split button or dragging a tab to the left/right half, each pane with its own path and scroll); drag an app from Start or search results to the desktop or into a folder to create a shortcut; file results in Start and quick search hold up to 100 items in a scrollable list without resizing Start, with optional instant search via the running Everything app and resuming paused music from search; Esc closes a bar panel, quick search, screenshot or color picker without leaking into the app underneath (a fullscreen video stays fullscreen), and quick search over fullscreen content no longer reveals the bar; pause/end timer buttons right beside the clock, a custom Task Manager path (empty by default = built-in glass manager), second-attempt app launch with a clear failure reason, finger touch scrolling in lists, faster tile-origin popups opening right above what you clicked, plus optional download/upload graph, matching date/time style, and maximized-window edge gap toggles (all new look toggles are off by default and searchable in Bar Settings).
- **Round-corner Genie and new taskbar controls (`18.159.0`, 100% Rust):** officially refined Genie from Smooth Desktop 1.0.10 with rounded window corners in flight and smooth tracking of windows that move or resize right after launch; per-app volume by scrolling over its taskbar icon and Ctrl+click mute (plus optional wheel reversal); optional keyboard-layout tag beside the clock (CZE, ENG…) that switches layout on click; typed search filters (`app:`, `file:`, `folder:`, `.pdf:` and `.pdf:` for newest PDFs), with all new options discoverable via Bar Settings search.
- **Smoother new Genie animations (`18.158.0`):** fixed the startup flash on minimize and the duplicate-window ghost during restore from the taskbar — windows now glide smoothly into their bar icon and back out of it with clean mid-flight turnarounds.
- **New Genie from Smooth Desktop 1.0.9 (`18.155.0`, 100% Rust):** windows glide straight into their taskbar icon and back at your monitor's full refresh rate — the animation runs inside the Windows compositor itself, so it stays smooth even on integrated graphics with near-zero CPU cost. It covers minimizing, restoring and launching from the bar, reverses direction instantly mid-flight, and can preview the full window (Peek) on thumbnail hover.
- **Complete bar settings with a new Home tab and search (`18.155.0`):** Bar Settings adds a 9th **Home** tab and fast search (Czech with or without diacritics, and English) covering all new and earlier Smooth Desktop settings — shadow and corner radius, custom keyboard shortcuts with recording, folder type-ahead filtering, window previews, icon sizing and magnification, active-window highlight, middle-click close, hiding specific apps from the bar, drag-to-reorder tray icons, clock format, weather city and units, and focus session length.
- **Explorer, media, smoother glass & mixer (`18.155.0`):** optional typing-to-filter in Smooth Files, jumping to the next image or video from the same folder in your picture viewer, media controls from quick search, scroll-wheel player switching, smoother rounded corners without stair-stepping or dark rims, adjustable or disableable shadows, and a **Mixer** button in the volume panel that opens the Windows volume mixer.
- **Smoother animations and snappier popups up to 240 Hz (`18.150.0`–`18.151.0`):** bar, icon and window animations sync to the monitor refresh rate with no double-image when dragging windows; Quick Settings, Start, Bar Settings and the window switcher open without background stalls, with significantly lower idle CPU usage.
- **Smooth Desktop 1.0.7 & 1.0.8 features (`18.149.0`):** Bar Settings search, unified corner-roundness scale, island layout lock, 3 battery icon styles, custom clock format with live preview, glass renameable Start folders with app previews and footer folder shortcuts, Mac-like spacebar Quick Look (Both / Hold / Press) and safer screenshot handling.
- **Keyboard & hidden-window fixes (`18.148.0`):** Win shortcuts and Alt+Tab no longer leave Alt or Win stuck, restarting the background agent keeps window animations running, and clicking a taskbar button reliably reveals any hidden window.
- **Smooth Desktop 1.0.6 parity for the Smooth bar, Explorer & Task Manager (`18.147.0`, 100% Rust):** optional taskbar clock seconds and T-Clock-style custom date/time format with live preview in Settings → General and jitter-free island width, direct Bluetooth headphones/speaker connect & disconnect from Quick Settings with stereo A2DP switching, Windows account picture in Start footer, clicking a new screenshot opens the default image viewer while the pencil still opens drawing (Paint) plus monitor-rate DirectComposition region selection, reliable bar size restoration after sleep, safer Win shortcuts with atomic `0xE8` Win-release masking, Smooth Explorer upgrades (Backspace back / Alt+Up parent, letter type-ahead jump with Czech diacritics folding, faded cut icons, hidden empty card readers, silent same-folder cut-paste, open-as-admin on access denied, O(1) visible-row cache for tens of thousands of files), and immediate GPU adapter listing with late-driver counter retry in Task Manager.
- **Cleaner, simplified Internet / Network section (`18.146.0`):** removed redundant AI/manual tuning header buttons, moved **Intel / Realtek** presets and the recommended NIC profile directly beneath live connection tiles, unified Dark Glass tile styling without empty badges, and collapsed secondary tools (MTU, Bufferbloat test, NIC driver) into sleek expandable cards with lazy MTU status loading.
- **Reliable post-restart connectivity verification for Intel / Realtek presets (`18.144.0`):** after restarting the network adapter, Optimizer now waits for DHCP/IPv4 routing and internet connectivity to settle across multiple probes instead of failing immediately on Layer-1 link-up, eliminating false rollbacks.
- **Progress popup for Intel / Realtek presets & cleaner Internet page (`18.143.0`):** clicking **Intel** or **Realtek** in the Internet section now opens a Dark Glass popup with a live progress bar, step status, and outcome summary; the redundant manual Advanced NIC options block has been removed for a cleaner, faster Internet page.
- **One-click Intel & Realtek internet presets (`18.142.0`):** the Internet section (Network Card Performance) now includes dedicated **Intel** and **Realtek** one-click preset buttons that disable NIC power-saving features without dialog clutter, skip unsupported or already-configured options (avoiding unnecessary adapter restarts), and verify every write with automatic rollback on failure.
- **One-click/hotkey audio switching, multi-monitor Smooth bar, per-game Gaming Boost exclusions & Wave-6 optimizations (`18.140.0`):** right-clicking the volume icon on the Smooth bar or pressing `Alt+Shift+A` cycles active Windows audio output devices with a brief Glass OSD; optional sleek secondary glass taskbars now support multi-monitor setups (with zero overhead on single-monitor systems); Gaming adds a per-game `.exe` exclusions list; Overview hardware icons drop their square frames for a cleaner look; and Wave-6 optimizations move Overview network metering to native Rust, cache Blocker/Gaming pages, and further cut background CPU and SSD writes.
- **Dark Glass UI polish, cross-section pending bar & dialog ergonomics (`18.138.0`):** unified rounded card hover across virtualized and classic rows, dimmed unsupported toggles, `Restart` pill, dirty indicator dots in cards and sidebar, cross-section pending-changes bar with Czech pluralization and `Ctrl+Enter`, clean sidebar group dividers without a distracting scrollbar, click-outside dialog dismissal, and aligned glacial blue `#60C8F8` accent in the default *Obsidian Glass* bar theme.
- **Blocker section decluttered with zero duplicates (`18.136.0`):** the Blokace (Blocker) sidebar page now has 23 toggles instead of 60 items and focuses on blocking — overlays, overlay exclusions, Windows and browser telemetry, browser AI, and automatic updaters. Overlapping rows are merged: one Recall switch controls all 5 policies (instead of five rows), one Copilot switch covers both disabling and pinning, plus three clear browser AI switches (Chrome, Edge, Brave) and one merged CEIP/SQM telemetry task switch.
- **Proper sections, manual-toggle fix and reliable OFF restore (`18.136.0`):** taskbar buttons (Widgets, Chat, Copilot) and Search Highlights are in UI / Explorer, lock-screen widgets under Sign-in, RTX Dynamic Vibrance in GPU / Display, Game Bar background in Gaming, ads/personalization, activity history, suggestions, Bing and NVIDIA telemetry in Privacy, and background app execution in System tweaks. Fixed manual toggling of Recall/Copilot failing with an AI automatic-mutation error; merged switches also work on settings enabled before Optimizer ran, and the updater blocker now covers Edge and Google scheduled update tasks alongside services.
- **Original Blocker section additions (`18.130.0`):** a new left-sidebar Blocker section gathers the related toggles moved from Gaming, Privacy, AI Debloater, System and UI, plus the missing ones — Steam Web Helper, Steam Fossilize, RTX Dynamic Vibrance, an overlay exclusions list, and a combined browser/Office updater switch. Everything stays off by default and reversible with backups.
- **Real BAR/PCIe verification and smarter USB ports (`18.128.0`):** a new GPU / Display check measures the actual allocated Resizable BAR window size and compares PCIe link width against both card and slot capabilities; the USB / HID page flags USB 3-capable devices running at USB 2 speeds and input devices sharing a hub branch with high-bandwidth hardware, and offers a one-click, backup-verified power-savings fix for an individual USB controller.
- **Selective overlay blocking, pause Windows downloads while gaming, and Windows Game List (`18.126.0`):** individually block the Steam, Discord, NVIDIA, AMD, RTSS, and Epic Games overlays in games, optionally pause active Windows Update background downloads during gameplay, auto-restore only enabled overlay blocks when a launcher starts, and add detected games to the Windows Game List; plus a Fault Tolerant Heap cleanup toggle in System tweaks. Every new option is off by default and reversible.
- **More privacy, background control and graphics memory options (`18.124.0`):** targeted background limits for Game Bar, Copilot and Phone Link without affecting other apps, controls for newer Windows diagnostic recorders and DiagTrack startup loggers, blocking browser AI model downloads and telemetry, manual graphics memory reserve relief, and a tweak-pack leftover check in Fixer.
- **Unified Smoked-Black Glass bar, stationary click pulse, reliable single-burst GPU animations & 1st-click UWP switching (`18.119.0` – `18.122.0`):** the new default layout merges apps, widgets, and status into one seamless translucent obsidian-black glass bar with zero gap (kernel-owned Z-order keeps widgets/status permanently above the bar; switchable back to separate islands anytime); clicking taskbar items no longer shrinks or shifts the bar and instead plays a stationary Dark Glass light pulse + sheen; eliminated double-animation flashes across restore, open, and maximize/zoom, fixed missed animations on window caption minimize clicks, titlebar double-clicks, and restoring windows from the Smooth bar after >30 s minimized, removed redundant foreground captures and 30 s cold GPU re-init stalls during desktop use (still instant 0 s release while gaming), and guaranteed 1st-click switching even from UWP apps.
- **First-click app switching & stutter-free Smooth bar animations (`18.116.0`):** taskbar buttons now honor full-height Fitts's Law hit targets flush to the bottom screen edge with zero inter-button gaps, keep mouse capture during fast thin-bar clicks, reliably restore and foreground minimized/occluded windows on the first click, launch pinned apps off the UI thread, and use high-resolution pacing with deferred background polling during active animations.
- **Safer installer/uninstaller, 24h-guarded temp cleaner & cleaner cursor switching (`18.115.0`):** uninstalling while Smooth bar is active now cleanly restores the native Windows taskbar and works for custom install folders, GUI installs no longer flash console windows and interactive updates wait for the previous app PID; Cleaner's User Temp category now respects the 24-hour active-file & shader-cache guard (and adds modern AMD `DxcCache`); switching to smaller cursor packs atomically clears omitted roles with a single clean click handler.
- **Full tweak reliability & verification audit (`18.114.0`):** fixed reverting Manual-target Windows services, prevented stale unplugged audio endpoints from rolling back active devices when turning Audio Enhancements off, prevented OFF actions from overwriting original DWORD backups, marked unsupported hardware tweaks (such as absent Realtek HDA power settings) up front so they never abort other tweaks in a batch, and filtered task groups to tasks actually present on the system.
- **Reliable Apply / Cancel bar & modal dialogs across all sections (`18.111.0`):** fixed a WinUI 3 hit-testing issue where non-zero 3D Z translation blocked mouse clicks on the bottom pending-changes bar ("Zrušit" / "Použít změny") and modal dialogs in System tweaks and other sections.
- **Five waves of performance & smoothness optimizations (`18.108.0` – `18.113.0`, keeping every feature, setting & Dark Glass visual intact):**
  - **Much lighter 24/7 background footprint:** RuntimeHost and the Smooth bar cut settled idle CPU (up to **−92%**), idle RAM (**−34% to −62%**), system I/O operations (**−79% to −80%**), disk reads (**−51% to −74%**), handles, GDI objects and idle VRAM (**0 MiB**). NVIDIA GPU utilization for the bar reads directly via NVML without heavy PDH wildcards, Start Menu changes use OS filesystem notifications instead of 20-second scans, clean bar islands skip DirectWrite text re-measurement, cool non-gaming fan polling relaxes while preserving 1s thermal protection, and global keyboard hooks skip redundant checks during normal typing.
  - **Smoother UI & faster section switching:** Overview idle load dropped **−69%** on the UI thread, **−60% to −78%** on DWM composition and **−63%** on GPU (including steady-state network sparkline skipping), window drag uses **−88% to −97%** less GPU and **−56% to −78%** less CPU, live window resize uses **−26% to −35%** less CPU and **−23% to −32%** less GPU with unchanged-chart/clip skipping, warm startup is **−12% to −19%** faster, and System tweaks now render the featured "Windows" group immediately on first paint.
- **Retained from v18.107.0:**
- **Smooth Desktop 1.0.3–1.0.5 parity for the Smooth bar (100% Rust):** a full-width Start search bar matching Smooth's wide pill style (604×48 px, radius 19, tonal glass fill, thin accent caret), folders for pinned Start apps (right-click → "+ Nová složka…", reorder between folders, and deleting a folder keeps its apps pinned in their original order), screenshot selection without leftover drag lines and with dirty-region-only repaints, touchpad gestures (3-finger tap / injected Win+S for Start, Ctrl+Alt+Tab sticky window switcher swipes, with guidance in Settings → Zkratky), optional `Win+I` / `Win+Shift+I` shortcut for Smooth settings (off by default), optional Start button placement at the right end of the app island (Left stays default), and reliable double-click on already-selected folders in Smooth Files. Explorer is never replaced (`Permanent mode` is intentionally not adopted).
- **Retained from v18.105.0 and earlier releases:**

- **True Dark Glass material matching taskbar widgets:** cards and the main window now use deep smoked glass instead of milky blue acrylic — crisp white text even over bright videos, thin subtle rims and flat surfaces with zero drop shadows. The left sidebar keeps every original colorful SVG icon and shows a clean glass selection pill with a small dot on the right.
- **Native NVIDIA graphics profile straight into the driver (no NVIDIA App, no Profile Inspector):** the "Doporučený profil grafiky NVIDIA" card in GPU / Display plus 7 standalone toggles under "NVIDIA ovladač" set Optimal power mode, anisotropic sample optimization, shader cache with automatic compilation and driver-default size, Low Latency Mode On (never Ultra), disabled filters & Photo mode, and the right DLSS model per GPU generation (RTX 20/30 → Preset K, RTX 40/50 → Recommended). All writes and model selection run in Rust via NVAPI DRS; original values are backed up and restored with one click. Resizable BAR can be configured per game.
- **Section Recommended profiles & zero duplicates:** "Použít doporučený profil" and "Obnovit" in both Gaming and System enable only Recommended items and revert strictly what that profile turned on. Every tweak lives in exactly one right section — "Record what happened" and "Virtual Machine Platform" are in Gaming, Game DVR in Gaming, HVCI/BitLocker prevention in System and driver-update blocking in Windows Update.
- **Clean dark-glass dialogs with no blue tint:** dialogs and their backdrop use neutral dark glass, so opening a dialog never washes the whole app blue.
- **Custom Win+Shift+S capture, PDF/HTML previews & smoother taskbar:** Win+Shift+S opens our own snipping picker without the Windows notification popup (can be disabled). Smooth Files previews PDF and HTML on Spacebar and filters folders as you type. Toggle all tray icons, hover-drag files to bring windows or desktop forward, independent bottom gap and window offset, and instant wallpaper accent updates.
- **Accurate motherboard temps, navigation fix & faster WinUI:** motherboard temperature is now read from the ITE IT8688E SuperIO chip via the Rust bridge (real reading instead of a dash, 3/3 sensors). Fixed occasional blank sections after switching from System or Power. Unified compact typography in GPU tiles and section headers, fewer nested native acrylic surfaces on Overview (6 instead of 10), deterministic icon rasterization, and maximized windows cleanly sitting above the Smooth bar.

### Core features retained

- **Smooth Floating Glass Shell (100% Rust, zero Explorer DLL injection):** floating frosted-glass islands with rotating Start mark, icon-only pinned apps, full window labels with live DWM hover previews, Start Spotlight search (apps, files, calculator, conversions, colors), Home hub (calendar, clipboard stash, countdown timer, live SMTC media player & audio spectrum), live weather, Quick Settings, and drag-reorderable system tray. Fully customizable wallpaper-adaptive or preset themes, font, height, gap, corner radius, rim and translucency.
- **Floating System & AI Quota Widgets:** modular glass widgets beside the clock — **CPU**, **GPU**, **RAM**, **Disks**, **Network (↓/↑)**, **Screen Time** (local 30-day history), and **AI Limits** (auto-detected local AI/dev tool quotas + custom plans). Every widget can be toggled individually or reordered by dragging.
- **Smooth Glass Desktop Context Menu (100% Rust):** right-clicking empty desktop space or desktop icons opens a frosted Sheen glass menu matching Smooth & Task Manager — with zero Explorer popup flash and zero DLL injection. Supports both Win11-style 2-tier mode (*Compact + "Show more options"*) and straight-to-full mode, a top quick-action icon strip on desktop files (*Cut, Copy, Rename, Delete, Properties*), and all real cascading submenus (`Ctrl+Shift+Right-Click` opens native Windows menu anytime).
- **Glass Task Manager (Sheen Dark Glass):** native Rust glass replacement for `Ctrl+Alt+Del` / `Ctrl+Shift+Esc` without touching system registry keys — processes (with Eco mode, priority & terminate), live CPU/RAM/GPU/network/disk performance, startup apps and services, toggleable in Settings.
- **Deep CPU, RAM & SSD optimization:** live Overview charts now use **5.8× less CPU (−82.8%)**, Power Plan idles at **0% CPU**, the Smooth shell idles at ~**0.02% total CPU**, Screen Time writes **80% less to SSD**, and closed popups/previews immediately release GPU surfaces.
- **Every feature independently toggleable:** Smooth bar, individual widgets, Glass Task Manager, Smooth desktop context menu, window animations and all 4 Gaming Boost axes can be toggled cleanly without restarting.

## 🖼️ Interface preview

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Overview in Dark Glass UI" width="96%" />
</p>

<p align="center">
  <img src="screenshots/gpu-nvidia-profile.png" alt="Glass Optimizer — NVIDIA graphics profile card in Dark Glass" width="96%" />
</p>

<table>
  <tr>
    <td width="52%" align="center" valign="middle">
      <img src="screenshots/tray-popup-dark.png" alt="Obsidian tray hover popup" width="100%" /><br/>
      <sub><strong>Obsidian tray popup</strong> — pure black background, CPU bar and RPM bars</sub>
    </td>
    <td width="48%" align="center" valign="middle">
      <img src="screenshots/glass-optimizer-fans.png" alt="Lian Li UNI FAN SL-Infinity fan control" width="100%" /><br/>
      <sub><strong>Fans &amp; Direct HID</strong> — Lian Li UNI FAN SL-Infinity control &amp; local AI prediction</sub>
    </td>
  </tr>
</table>

## ⚙️ Key features

| Area | Description |
|---|---|
| **Smooth Shell (100% Rust)** | Floating frosted-glass taskbar, Start Spotlight, Home hub, weather, Quick Settings, hidden tray, 7 modular system/AI widgets, **Bar Settings with 9 tabs and search**, **Smooth glass desktop context menu** (including cascading submenus & desktop icons) and **Glass Task Manager**. |
| **Window Animations & New Genie** | Smooth Desktop 1.0.9 Genie running in the Windows compositor (straight into the Smooth taskbar icon and back at full monitor refresh rate, instant mid-flight turn-around, full-window Peek) plus smooth GPU open, close, zoom, jelly, drag-time layout picker and virtual desktop transitions with automatic idle/gaming VRAM release. |
| **Overview & System** | Live CPU, GPU, RAM, disks, network and temperature dashboard including **motherboard temperature**; audited placebo-free Windows 11 tweaks, **Recommended profile & Restore buttons in System and Gaming**, privacy, Explorer/UI and personalization. |
| **Automatic Gaming Boost** | Dedicated Gaming sidebar section with 4 reversible axes (CPU + EcoQoS, Memory Priority + one-shot RAM trim, SSD/Disk I/O priority, pausing window animations) plus Game Mode / Game DVR / Game Bar, background recording and Virtual Machine Platform toggles. |
| **Dynamic Power Plan** | Adaptive power management with permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Obsidian Tray & Cooling** | Pure black tray hover popup with background update checks and direct HID control for **Lian Li UNI FAN SL-Infinity**. |
| **GPU, Storage & Network** | GPU/display tools, **native NVIDIA driver profile via Rust NVAPI DRS** (no NVIDIA App or Profile Inspector required, backed up and reversible, per-game Resizable BAR and generation-aware DLSS model), built-in **NVIDIA Telemetry Reducer (NVTR)** with undo backup, multi-threaded cache cleanup & NTFS compression, NVMe/drives, USB/HID, network tools (including bufferbloat test), Windows Update, Startup and **Spotify / Spicetify**. |
| **Cursor Library** | **22 cursor packages** with live preview and on-demand download (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Defender status read-back with restore point, Windows repairs and a safe Debloater with **Windows 11 26H2** support. |

## 🧩 Architecture (100 % local)

<p align="center">
  <img src="screenshots/architecture-dark.svg" alt="Glass Optimizer 100% Local Architecture" width="100%" />
</p>

## 🛡️ Security & verification

- **Zero Explorer DLL injection:** Smooth shell, desktop context menu and glass Task Manager run 100% out-of-process in pure Rust — disabling them immediately restores native Windows UI.
- **Read-back & WAL rollback:** changes are verified by reading back the result; risky changes require a restore point.
- **Conservative local AI:** no cloud, allowlist-only, with automatic rollback on regression.
- **Power protection:** permanently protects all 4 AC `Never` timers (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).
- **Strict release gate:** every release passes Rust + C# tests, UI/service/leak smoke tests and ships with a **SHA-256 checksum**.

## 📦 Download & links

- 👉 **[Download the latest version (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**
- 📋 Full changelog: **[`CHANGELOG.md`](CHANGELOG.md)**
