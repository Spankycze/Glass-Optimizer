# Changelog

## 18.187.0
- Počasí nově převádí i rychlost větru na mph při přepnutí na stupně Fahrenheita (při °C zůstává km/h).
- Klávesnicové ovládání přibylo do skleněných Vlastností (Ctrl+Tab mezi záložkami), Správce úloh (Ctrl+Tab mezi kartami, šipky a Home/End v procesech), karty Napájení (šipky a klávesy 1–5) a Bluetooth baterií (F5/R pro obnovení).
- Mazlíčci si pamatují zapnutý režim Hra s kurzorem i po restartu a při zapnutých obou mazlíčcích nabízí pravé menu společné akce (Uspat/Probudit oba, Vrátit oba na lištu).

## 18.186.0
- Přihrádka Shelf nově umí rozbalit vložený archiv ZIP do nové složky, otevřít umístění vybraného souboru a ovládat celý seznam klávesnicí (šipky, Home/End, Enter, Delete a Ctrl+C pro zkopírování cesty).
- Mazlíčci na liště dostali z pravého menu režim hry s kurzorem (při nečinnosti se sami uklidní, aby šetřili procesor) a samostatné přepínání reakcí na AI zvlášť pro pejska i pro kočku.
- Lišta na vedlejších monitorech má klikací hodiny s datem (otevřou přehled a kalendář), zavírání oken prostředním klikem myši a spolehlivější překreslení při změně rozlišení nebo měřítka obrazovky.

## 18.185.0
- Panely Síť, Disky a Paměť na liště mají sjednocený vzhled v moderním Smooth stylu (dvoulinkový graf stahování i odesílání, přehlednější přehled relace, procenta obsazení u disků, volná RAM a rychlá tlačítka vedle sebe).
- V Rychlém hledání přibyly převody teplot (°C, °F, K), CSS jednotek (px/rem), rychlosti (km/h, mph, m/s), datum s číslem týdne (`dnes`, `týden`) a nové webové zkratky (`tr `, `r `, `so `, `ai `).
- Přepínač oken (Alt+Tab) nově zavírá kartu prostředním klikem myši a podporuje Home/End; historie schránky přidává rychlý pohyb Home/End a PageUp/PageDown.
- Mazlíčci na liště se při hrající hudbě jemně pohupují s plovoucí notou a když jsou kočka s pejskem blízko u sebe, otočí se k sobě a občas si zamávají.

## 18.184.0
- Kočka dostala 4 nové ručně kreslené pózy ve stejném stylu jako pejsek (hravá poklona, naklonění hlavy, mňoukání a válení na zádech), takže oba mazlíčci mají stejnou úroveň animací.
- Při najetí myší na pracujícího nebo čekajícího mazlíčka se ukáže krátká bublina se jménem AI programu a klik na tečky nebo otazník rovnou přepne na jeho okno.
- Pravý klik na mazlíčka otevře rychlé menu (pohladit, uspat/probudit, přepnout reakce na AI, přejít na AI program, vrátit na lištu, nastavení).
- Animace teček a otazníku při běžícím AI už zbytečně nezatěžují procesor v klidu a menu plochy rozpozná další formát virtuálních souborů ve schránce.

## 18.183.0
- Pejsek i kočka teď reagují na to, co dělají AI programy (OpenCode, OpenChamber, Copilot, Claude Code, Codex, Antigravity, Aider, Continue, Cline, Roo Code, DeepSeek Harness i okna Cursor, Windsurf, Zed, Ollama, LM Studio, ChatGPT a další).
- Při práci AI se nad mazlíčkem vlní tečky, při čekání na odpověď nakloní hlavu s otazníkem, po dokončení radostně oslavuje se srdíčky a při chybě se překvapeně oklepe.
- V Nastavení lišty (u kočky a pejska) přibyl přepínač Reagovat na AI programy.

## 18.182.0
- Pejsek na ploše i liště má úplně nový ručně kreslený vzhled Shiba Inu s fialovým obojkem, který stylem dokonale ladí ke kočce.
- Přibyly nové živé animace pro pejska i kočku: hravá poklona, naklonění hlavy za kurzorem, štěknutí/mňouknutí na dvojklik se zvukovými vlnkami, válení na zádech po pohlazení myší, oklepání, poskok se stínem a postupné usínání s plynulými písmenky Zzz a srdíčky.
- Překreslování mazlíčků v klidu je šetrnější, takže animace působí plynuleji a méně zatěžují procesor.

## 18.181.0
- Kaskádová podmenu na ploše i kontextové menu v Rychlém hledání teď podporují plné ovládání klávesnicí (šipky, Home, End, Enter, Esc a v podmenu i rychlý skok psaním prvního písmene).
- Ve Smooth Souborech přibyly akce Otevřít v programu…, Komprimovat do ZIP a Rozbalit zde.
- Prověřili jsme i zbývající zátěž lišty na pozadí — mimo animace zvířátek už na pozadí neběží žádná zbytečná smyčka.

## 18.180.0
- Zjednodušené a lehčí pozadí widgetů procesoru a grafiky: když jsou panely zavřené, neprobíhá žádné průběžné skenování procesů.
- Kontextové menu plochy nově podporuje klávesy Home, End a rychlý skok psaním prvního písmene.
- Ve Smooth Souborech se Vložit řídí obsahem schránky a přibylo Vložit zástupce; v Rychlém hledání přibyly rychlé akce a zkratky pro otevření složky, Terminálu, kopírování cesty a spuštění jako správce.

## 18.179.0
- Příkaz Vrátit zpět na ploše teď funguje spolehlivě jako skutečná zkratka Ctrl+Z.
- Do kontextového menu plochy přibyla položka Vložit zástupce, která vytvoří zástupce zkopírovaných souborů.
- Kaskádová podmenu na ploše drží chvíli otevřená při šikmém pohybu myší, takže se nezavírají pod rukou.

## 18.178.0
- Opraveno zašedlé tlačítko Vložit v kontextovém menu na ploše po zkopírování souborů ze správce souborů (např. RustyFiles nebo Průzkumník).
- Příkaz Vložit se teď automaticky aktivuje, kdykoli jsou ve schránce soubory, a správně provede kopírování i přesunutí s podporou zpět a přejmenování při shodě názvu.

## 18.177.0
- Panely widgetů procesoru/paměti a grafické karty na liště jsou teď každý jiný a oba v jednotném stylu lišty.
- Panel procesoru zobrazuje vytížení s grafem, teplotu, kartu paměti RAM a nejnáročnější aplikace; panel grafické karty přidává VRAM, přehled enginů a aplikace s nejvyšším využitím GPU.
- Kontextové menu na ploše je rychlejší, doplňuje chybějící Windows položky, ikony, české překlady a přesnou navigaci šipkami; přibyly oddělovače v menu oken a akce v Průzkumníku souborů (Kopírovat jako cestu, Otevřít v Terminálu).

## 18.176.0
- Okna se z lišty vracejí plynuleji a před dosednutím přirozeně zpomalí.
- Při rychlém přepínání zůstane aktivní poslední vybrané okno.

## 18.175.0
- Maximalizovaná okna se z lišty vracejí plynuleji.
- Při návratu okna méně často uvidíte krátké škubnutí nebo probliknutí pozadí.

## 18.174.0
- Při obnovení okna z lišty už animace nepřepíná zpět na předchozí aplikaci.
- Kliknutí na tlačítka a přepínače teď doprovází krátký zvuk jako v GG Coderu.

## 18.173.0
- Animace oken se teď řídí skutečnou obnovovací frekvencí monitoru.
- Při přetahování okna a zavírání nabídek na liště jsme odstranili zbytečné čekání.

## 18.172.0
- Na liště si můžete zapnout graf veřejné aktivity GitHubu a kliknutím zobrazit poslední události.
- OpenCode, OpenChamber a Copilot vás mohou upozornit na dokončení úkolu nebo čekající dotaz. Upozornění respektují režim Nerušit a soustředění.
- Přehled vytížení počítače je v češtině a připnuté ukazatele se při nečinnosti překreslují méně často.

## 18.171.0
- Při maximalizaci už neproblikne žádné okno pod animací — přechod je plynule krytý od začátku do konce.

## 18.170.0
- Animace oken jsou zpět v původním plynulém tempu FluidWinu a začínají přesně se snímkem obrazovky, bez trhání.
- Při najetí myší na okno ve Startu se už nezobrazuje celé okno přes obrazovku — zůstává jen malý náhled.

## 18.169.0
- Svižnější animace oken: minimalizace, obnova, otevírání i zavírání oken proběhnou rychleji a pohotověji.
- Plynulejší dosednutí: okna na konci animace nezůstávají viset, ale hned hladce splynou se svým místem na obrazovce.
- Animace startují bez prodlevy i po delší pauze.
- Rychlejší je i maximalizace okna a návrat z ní.

## 18.168.0
- Při rychlé obnově více oken z lišty už okna nezůstávají průhledná.
- Animace návratu okna funguje i bez vlastní lišty a lépe zvládá rychlé střídání minimalizace a obnovy.
- Při spuštění hry se zapnutou pauzou animací se zastaví i rozběhnuté efekty.

## 18.167.0
- **Nové ukazatele grafiky a procesoru na liště:** grafika ukazuje vytížení, teplotu a obsazení paměti s malým grafem průběhu; procesor má dva soustředné kruhy pro CPU a RAM. Odsazení lišty i widgetů je sjednocené.
- **Karta „This PC“ na jedno kliknutí:** klik na procesor nebo grafiku otevře tmavou zaoblenou kartu s teplotami, obsazením a třemi aplikacemi, které počítač zrovna nejvíc zatěžují. Klik znovu kartu zavře, dvojklik otevře Správce úloh.
- **Kočka a nový pejsek na ploše i liště:** černé koťátko s fialovým ocasem dostalo parťáka — shiba pejska se svítícím fialovým obojkem. Obojí můžete přetáhnout kamkoliv a zůstanou přesně na místě (i po restartu), nebo jim zapnout volný pohyb po liště. Klik zvíře potěší, ve hře se schovají.
- **Nastavení zvířátek:** v Nastavení lišty lze zvlášť zapnout nebo vypnout kočku a pejska, přepnout volný pohyb, změnit velikost zvířátek a vrátit je zpět na lištu.

## 18.165.0
- **Plynulý návrat oken z lišty na 170 Hz a rychlých monitorech:** při vylétávání okna z ikony na liště už kompozitor Windows nepadá z 170 Hz dolů kolem 50–80 snímků za sekundu. Létající okno po dobu letu přechodně neblokuje aktivní zaostření, takže kompozitor zvládá plnou obnovovací frekvenci monitoru.
- **Bez trhání na konci letu:** doznění létajícího obrazu po dosednutí probíhá přímo na grafickém kompozitoru místo opakovaných příkazů z procesu. Kurzory proužků zůstávají jemné (72 proužků) a závěr letu nemá skoky.
- **Zaostření po dosednutí u uživatele:** obnovené okno dostane klávesový focus a aktivní rám právě tehdy, když je celé na obrazovce a létající proužky zmizí — bez blikání a bez dvojitého okna i při rychlé změně směru uprostřed animace.

## 18.161.0
- **Dvě složky vedle sebe:** Soubory umí rozdělit okno na dvě nezávislé složky tlačítkem v liště nebo přetažením záložky na polovinu. Každá má vlastní cestu i posuv a zavřením její poslední záložky dostane celé okno druhá.
- **Zástupce tažením ze Startu i hledání:** aplikaci přetáhnete na plochu nebo do složky a vznikne zástupce. Když se aplikace nespustí, zkusí se druhý způsob a ukáže se důvod chyby.
- **Hledání až na 100 výsledků i přes Everything:** výsledky souborů se dají rolovat až do 100 položek ve Startu i rychlém hledání bez zvětšení okna, volitelně přes program Everything. Pozastavenou hudbu z hledání znovu přehrajete.
- **Esc zavírá jen naše panely a hledání:** Esc nepropadne do okna pod ním, takže video v celé obrazovce zůstane v celé obrazovce — pro panely, hledání, snímek i výběr barvy. Rychlé hledání přes video v celé obrazovce už neodhalí lištu.
- **Časovač a další drobnosti:** tlačítka pauzy a ukončení časovače u hodin, vlastní program místo Správce úloh, rolování prstem a plynulejší otevírání panelů. Volitelně graf stahování i odesílání, stejný styl data a času nebo mezera kolem maximalizovaných oken.

## 18.159.0
- **Ještě hezčí a spolehlivější Genie z lišty:** létající okna mají nově stejně zaoblené rohy jako ve skutečnosti místo ostrých hran a lépe drží tvar i tehdy, když se aplikace hned po otevření sama posune nebo změní velikost.
- **Hlasitost každé aplikace přímo z lišty:** kolečko myši nad ikonou aplikace na liště mění jen její hlasitost a Ctrl+klik ji ztlumí nebo zapne — přepínač i volba obráceného směru kolečka jsou v Nastavení lišty.
- **Indikátor jazyka klávesnice u hodin:** volitelná zkratka aktivního jazyka (např. CZE, ENG) vedle hodin — klik na ni přepne na další rozložení klávesnice (ve výchozím stavu vypnuto).
- **Přesnější hledání podle typu:** v rychlém hledání můžete psát app:chrome, file:bill, folder:music nebo .pdf:bill (případně samotné .pdf: pro nejnovější PDF), ve Startu funguje app: a .exe: — nové volby i nápověda filtrů jsou dohledatelné přes vyhledávání v Nastavení lišty.

## 18.158.0
- **Oprava plynulosti Genie při obnově:** okno při návratu z lišty už nevisí na místě současně s létajícím trychtýřem — do letu okna se objeví plynule až po jeho přistání.
- **Oprava začátku minimalizace:** minimalizace do ikony na liště už nemá prázdnou díru ani bliknutí zpět na místě okna a plynule navazuje na let do ikony.
- **Čistší obrat uprostřed letu:** rychlé minimalizace a obnovy za sebou plynule otáčí rozběhnutý pohyb bez poskakování na začátek.

## 18.155.0
- **Nový Genie z lišty:** okna vlétávají přímo do své ikony na liště a zpět v plné frekvenci monitoru (lehčí i na integrované grafice); platí pro minimalizaci, obnovu i otevření z lišty a při najetí na miniaturu lze ukázat celé okno.
- **Kompletní nastavení lišty:** přibylo nastavení stínu, vlastních klávesových zkratek, psaní ve složce, náhledů oken a nová záložka Domů — nová i dřívější nastavení jsou dohledatelná přes vyhledávání.
- **Chování lišty na míru:** nové volby velikosti a přibližování ikon, zvýraznění, zavírání středním tlačítkem, skrytí aplikace z lišty, řazení ikon oznámení tažením, formátu hodin i města a jednotek počasí.
- **Průzkumník a hudba:** volitelné filtrování složky při psaní, přepínání na další obrázek či video ze složky v prohlížeči, ovládání hudby z rychlého hledání a přepínání přehrávačů kolečkem.
- **Hladší vzhled a směšovač:** hladší zaoblení rohů bez schodů a tmavých okrajů, stíny nastavitelné nebo vypínatelné a tlačítko pro otevření směšovače hlasitosti v panelu zvuku.

## 18.151.0
- **Plynulejší animace oken na rychlých monitorech:** animace minimalizace, obnovy, zavírání i přetahování oken se nyní přesně synchronizují se snímky monitoru, odstranily zbytečné kopie v paměti a při přetahování už nevzniká krátký dvojitý obraz ani zamrzlý snímek při rychlém přepínání.
- **Rychlejší odezva Průzkumníku, přepínače oken a Správce úloh:** přesouvání oken Průzkumníku, Schránky, Poličky i Vlastností je výrazně lehčí, přepínač Alt+Tab přeskakuje skrytá systémová okna, otevírání souborů a odkazů ani restart služby ve Správci úloh už nebrzdí spodní lištu.
- **Vyšší stabilita a méně zátěže na pozadí:** opraveno riziko pádu v kontextovém menu plochy a při zavření Schránky, odstraněn únik paměti při zachytávání oken i únik systémových relací po pádu ochrany her a sníženo buzení procesoru na pozadí.

## 18.150.0
- **Plynulejší animace spodní lišty i na rychlých monitorech:** animace lišty, posuv aktivního okna, zvětšování připnutých ikon i posouvání Startu se nově přizpůsobují obnovovací frekvenci monitoru (až do 240 Hz) a pohyb myší je už nezahlcuje zbytečným překreslováním.
- **Okamžité otevírání panelů bez záseků:** Rychlé nastavení (zvuk, Bluetooth, Wi-Fi), Start, Nastavení lišty i přepínání oken se otevírají a reagují bez zadrhnutí na pozadí a vstupní animace panelů se spouštějí přesně po zobrazení okna.
- **Lehčí vykreslování a hladší ovládání:** mnohem rychlejší výpočet stínů a opakované využití textů šetří procesor při animacích, přesouvání Správce úloh i pohyb myší v Nastavení lišty jsou výrazně svižnější a posuvníky hlasitosti i výšky lišty reagují plynule bez prodlev.

## 18.149.0
- **Novinky Smooth Desktop 1.0.7 a 1.0.8 v liště:** v Nastavení lišty přibylo okamžité vyhledávání (Ctrl+F nebo rovnou psaním, česky bez diakritiky i anglicky), společné nastavení zaoblení rohů od kulatých po hranaté, uzamčení ostrůvků proti nechtěnému přetažení, volba pro skrytí hudby u hodin a 3 styly ikony baterie.
- **Chytřejší hodiny a vylepšená nabídka Start:** vlastní formát hodin teď rozumí i zápisu s rokem a minutami (`dd.mm.yyyy HH:mm:ss`) a ukazuje stálý náhled; složky ve Startu mají skleněný rámeček s náhledy aplikací, lze je přejmenovat i měnit pořadí připnutých aplikací a do patičky Startu lze zapnout rychlé zkratky složek.
- **Náhled mezerníkem jako na Macu a uhlazený Čas u obrazovky:** krátké klepnutí mezerníkem v Průzkumníku nechá náhled otevřený a podržení ho po puštění zavře (v Nastavení lze přepnout na Obojí, Podržet nebo Stisknout); dny v Času u obrazovky se zvýrazňují rovnoměrně ze všech stran.
- **Vyšší stabilita při snímcích obrazovky:** bezpečnější čtení schránky při pořizování snímku, kurzor šipky nad tlačítky snímku, zavření otevřených panelů před snímkem a ochrana proti cizím knihovnám ve složce.

## 18.148.0
- **Oprava občasného zablokování psaní na klávesnici:** přepínání oken přes Alt+Tab a systémové zkratky s klávesou Win už nenechávají zaseknutou klávesu Alt ani Win a zkratky lišty už nemohou při souběhu zaseknout vstup.
- **Oprava neviditelných oken po restartu agenta:** restart agenta na pozadí už nevypíná animace oken a kliknutí na minimalizované okno na spodní liště jej spolehlivě zobrazí místo zneviditelnění; dříve skryté okno se při kliknutí na lištu rovnou odkryje.
- **Čistý restart a ukončení lišty:** odstraněn pád při ukončování a restartu agenta na pozadí, takže lišta i animace oken plynule navážou bez ztráty stavu.

## 18.147.0
- **Novinky Smooth Desktop 1.0.6 v liště:** hodiny na liště umí zobrazit sekundy i vlastní formát data a času s živým náhledem v nastavení, ze seznamu Bluetooth v liště lze rovnou připojovat a odpojovat spárovaná sluchátka či reproduktory (včetně přepnutí na stereo výstup) a nabídka Start ukazuje obrázek účtu Windows.
- **Plynulejší snímky obrazovky a spolehlivější zkratky:** kliknutí na nový snímek obrazovky jej rovnou otevře v prohlížeči obrázků (tužka nadále otevírá kreslení), výběr oblasti snímku plynule sleduje kurzor rychlostí monitoru, lišta se po probuzení ze spánku spolehlivě vrátí na správnou velikost a klávesové zkratky s klávesou Win už omylem neotevírají Start.
- **Vylepšený Smooth Průzkumník a Správce úloh:** klávesa Backspace vrací zpět (Alt+šipka nahoru o úroveň výš), psaní písmen ve složce rovnou skáče na název položky (Ctrl+F hledá), vyjmuté soubory viditelně vyblednou i v ikonách, prázdné čtečky karet zůstávají skryté, vložení vyjmutých souborů do téže složky už nevyhazuje chybu, složku bez přístupu lze otevřít jako správce, velké složky zůstávají plynulé a Správce úloh vypíše grafickou kartu okamžitě.

## 18.146.0
- **Přehlednější a čistší sekce Internet / Síť:** z horního záhlaví zmizela zbytečná tlačítka pro ruční a AI ladění, předvolby **Intel / Realtek** a doporučený profil síťové karty se přesunuly hned pod přehled připojení a všechny karty i popisky mají čistší, srozumitelnější podobu.
- **Méně nepořádku a rychlejší načítání stránky:** pokročilé nástroje (MTU, test odezvy při zátěži a stav ovladače) jsou nově úhledně sbalené dole, zmizel zbytečný ilustrační diagram, prázdné štítky i duplicitní nadpisy a stav MTU se načítá až po rozbalení.

## 18.144.0
- **Oprava falešné chyby připojení po aplikaci Intel / Realtek předvolby:** po restartu síťové karty nyní Optimizer správně počká na obnovení IP adresy a internetového připojení (místo okamžitého testu hned po naskočení kabelu), takže předvolba proběhne čistě bez zbytečného návratu zpět.

## 18.143.0
- **Průběh předvoleb Intel a Realtek v okně s ukazatelem:** kliknutí na **Intel** nebo **Realtek** v sekci Internet nyní otevře skleněné okno s ukazatelem průběhu, živým popisem aktuálního kroku a výsledkem použití.
- **Čistší sekce Internet bez zbytečných ručních voleb:** ze sekce Internet zmizel přebytečný blok ručních pokročilých voleb síťové karty, takže stránka je přehlednější a načítá se rychleji.

## 18.142.0
- **Internet preset pro Intel a Realtek jedním klikem:** v sekci Internet (Výkon síťové karty) přibyla rychlá tlačítka **Intel** a **Realtek**, která bez zbytečných dialogů na jeden klik vypnou úsporné funkce aktivní síťové karty.
- **Bezpečné a chytré použití jen podporovaných voleb:** nepodporované i už správně nastavené volby se automaticky přeskočí (pokud není co měnit, síťová karta se ani nerestartuje), při změně se výsledek ověří a při případném problému se původní nastavení samo vrátí.

## 18.140.0
- **Rychlé přepnutí zvukového výstupu a více monitorů na liště:** pravý klik na ikonu zvuku na spodní liště nebo klávesová zkratka Alt+Shift+A okamžitě přepne mezi aktivními výstupy (sluchátka, DAC, monitor) s krátkým skleněným popiskem. Nově lze také zobrazit skleněnou lištu s okny a hodinami na dalších připojených monitorech (vypnutelné v Nastavení lišty → Lišta).
- **Výjimky herního režimu:** v sekci Gaming si teď můžeš snadno přidat konkrétní hry nebo aplikace, které automatický herní režim přeskočí — nepozastaví u nich stahování ani animace a neomezí procesy na pozadí.
- **Čistší ikony na Přehledu a jednotný akcent:** kolem ikon CPU, GPU, RAM, Úložiště a Sítě na Přehledu zmizely čtvercové rámečky a ledově modrý akcent je sjednocený i v oknech lišty a Správce úloh.
- **Lehčí běh na pozadí a rychlejší přepínání sekcí:** snížili jsme zátěž procesoru, paměti i zbytečné zápisy na disk při běhu na pozadí, přesunuli čtení síťové aktivity Přehledu do rychlého nativního jádra a zrychlili návrat do sekcí Blokace a Gaming.

## 18.138.0
- **Jednotný vzhled a jasný přehled změn v kartách:** karty nastavení ve všech sekcích teď mají stejné zaoblené zvýraznění při najetí myší, nepodporované volby jsou jemně ztlumené, u voleb vyžadujících restart svítí štítek Restart a rozpracované přepínače před uložením jasně označí akcentní tečka i okraj.
- **Rozpracované změny se neztratí ani po přepnutí sekce:** spodní lišta změn zůstává dostupná napříč sekcemi s přehledem dotčených sekcí, správným českým skloňováním, čitelnějším tlačítkem Použít změny a plynulým schováním. Sekce s čekajícími změnami navíc v levém menu svítí malou tečkou.
- **Čitelnější levé menu a jemný ukazatel posuvu:** skupiny v levém menu oddělují tenké linky bez rušivého scrollbaru, při přepínání klávesnicí se menu samo posune na aktivní položku a na delších stránkách se při posouvání ukáže jemný skleněný proužek, který po chvilce zmizí.
- **Pohodlnější dialogy, klávesové zkratky a sladěná lišta:** okna s potvrzením lze zavřít kliknutím mimo kartu a fokus míří rovnou na hlavní akci místo křížku, klávesa Ctrl+Enter rychle potvrdí čekající změny a výchozí motiv Černé sklo na spodní liště je barevně sladěný s hlavním oknem.

## 18.136.0
- **Přehledná Blokace bez duplicit:** místo 60 položek má sekce Blokace 23 přepínačů. Soustřeďuje overlaye, výjimky overlayů, telemetrii Windows a prohlížečů, AI v prohlížečích a updaters.
- **Konec duplicit u Recally a Copilotu:** Recall ovládá jeden přepínač pro všech 5 politik a Copilot jeden pro vypnutí i zákaz připnutí místo pěti a tří řádků. Sloučené jsou i limity diagnostických logů, AppCompat telemetrie a úlohy CEIP.
- **Každá věc tam, kam patří:** tlačítka na liště a Search Highlights jsou v UI / Exploreru, RTX Dynamic Vibrance v GPU, Game Bar na pozadí v Gamingu, reklamy, personalizace, aktivity, tipy, Bing a NVIDIA telemetrie v Soukromí a běh na pozadí v Systému.
- **Oprava ručního zapínání:** zapnutí Recall a Copilotu už nekončí hlášením o zablokování AI politikou. Automatické AI řízení má k těmto přepínačům stále zákaz.
- **Spolehlivý návrat a updaters:** sloučené přepínače fungují i na položkách zapnutých před Optimizerem a blok updaters nově zvládá i úlohy Edge a Google. Nové skupiny úloh mají srozumitelné české popisky.

## 18.130.0
- **Nová sekce Blokace vlevo:** overlaye her, telemetrie, soukromí, AI služby, návrhy Bingu a updaters jsou nově pohromadě na jednom místě. Přesunuté položky fungují se stejnými přepínači i zálohami jako dřív, jen je najdeš v sekci Blokace místo v původních sekcích.
- **Steam bez web helperu a Fossilize:** nově lze samostatně vypnout pomocný webový proces Steamu i záznam shaderů do Fossilize cache. Obě volby jsou výchozí vypnuté a po vypnutí se vrátí původní stav.
- **RTX Dynamic Vibrance a telemetrie NVIDIA:** přesunuli jsme sem i telemetrii NVIDIA a přidali vypnutí barevného filtru RTX Dynamic Vibrance v ovladači.
- **Výjimky overlayů:** v sekci Blokace si můžeš uložit seznam souborů overlayů, které se nikdy nezablokují, a kdykoliv je zase odebrat.
- **Updaters prohlížečů a Office:** jedním přepínačem lze vypnout automatické aktualizace Edge, Google a Office. Původní nastavení se při vypnutí přesně vrátí.

## 18.128.0
- **Ověření ReBAR a PCIe linku v GPU:** tlačítko „GPU: ověřit ReBAR a PCIe link“ v doporučeních podle hardwaru ukáže skutečnou velikost alokovaného grafického okna a šířku PCIe linku. Menší šířka slotu desky se nehlásí jako chyba karty a Optimizer nikdy do BIOSu nezasahuje.
- **Rychlost USB a sdílení portů:** stránka USB / HID ukáže připojená zařízení, která umí USB 3, ale běží jen v USB 2 rychlosti, a myši či přijímače sdílející portový rozbočovač se zvukovou kartou nebo diskem. Běžné 2,4GHz přijímače se nehlásí jako pomalé.
- **Cílená úspora na jednom USB řadiči:** v sekci USB / HID lze jedním klikem vypnout úsporné režimy pouze na vybraném řadiči místo plošně na všech zařízeních. Ostatní řadiče se nedotknou a druhé tlačítko vrátí přesné původní hodnoty ze zálohy.

## 18.126.0
- **Klid od herních overlayů:** v sekci Gaming lze jednotlivě blokovat overlay Steamu, Discordu, NVIDIA, AMD, RTSS a Epic Games ve hrách. Pokud daný program není nainstalovaný, volba se zobrazí jako nedostupná. Všechny nové volby jsou výchozí vypnuté a plně vratné.
- **Pomoc při stahování a spouštění her:** během hry lze dočasně pozastavit aktivní stahování aktualizací Windows, které se po hře samo obnoví. Volitelná ochrana pak po spuštění launcheru obnoví pouze ty blokace overlayů, které máte zapnuté.
- **Přesnější herní režim a seznam her:** herní režim systému pomáhá spolehlivěji poznat běžící hru. Rozpoznané hry lze také nechat automaticky přidávat do seznamu her Windows a při vypnutí se tyto přidané položky čistě odeberou.
- **Úklid záznamů Fault Tolerant Heap:** v Systémových tweacích přibyla volba pro oficiální vyčištění záznamů FTH a jeho vypnutí, která při vypnutí vrátí původní nastavení.
- **Bez zásahu do napájení a sítě:** aktivní napájecí plán AMD Ryzen Balanced ani nastavení sítě se těmito novinkami nijak nemění.

## 18.124.0
- **Cílený klid na pozadí:** nové přepínače umí omezit běh na pozadí Game Baru, Copilotu a Phone Linku bez zakázání pozadí ostatním aplikacím a bez odpojení telefonu. Položky pro chybějící aplikace se označí jako nedostupné.
- **Méně diagnostických záznamů:** lze nově vypnout pomocné záznamovače instalací a aplikací z novějších Windows 11 a záznamníky služby DiagTrack spouštěné při startu počítače.
- **Klidnější hledání a bezpečné návraty:** hledání Windows lze udržet od samovolného přidávání nových složek do indexu a vypnutí každé nové volby vrátí jen její vlastní změny.
- **Méně AI a telemetrie v prohlížečích:** lze zastavit automatické stahování velkých AI modelů v prohlížečích a vybranou telemetrii v Chromu a Edgu. Platí po restartu prohlížeče.
- **Úleva grafické paměti a úklid ve Fixeru:** volitelné ruční nastavení uvolní část rezervy grafické paměti pro hry (po restartu) a Fixer umí nově odstranit zbytky po jiných tweaker balíčcích se zálohou a návratem.

## 18.122.0
- **Spolehlivé obnovení oken z lišty i po delší době bez probliknutí:** opravena kolize při kliknutí na okno minimalizované déle než půl minuty, kdy se občas přeskočila animace vyjetí z lišty nebo okno krátce probliklo před spuštěním animace.
- **Rychlejší odezva při kliknutí na lištu:** kliknutí na minimalizovanou aplikaci v liště už nezdržuje zbytečné snímání právě aktivního okna na pozadí.

## 18.121.0
- **Konec dvojitých animací a problikávání při otevírání, obnovování i maximalizaci:** okna se už před animací krátce neobjeví a nezmizí podruhé, opožděný pohyb myši po kliknutí už nespouští druhou dodatečnou animaci a moderní okna Windows už při spuštění dvakrát neprobliknou.
- **Spolehlivé animace i po delší pauze, z tlačítka minimalizace i po dvojkliku na záhlaví:** opraveno mizení animací při kliknutí na tlačítko minimalizace přímo na okně, při dvojkliku na horní lištu okna i při obnovení okna minimalizovaného déle než půl minuty.
- **Okamžitý start animací bez pauzy při běžné práci na ploše:** animace už po půl minutě čtení nečekají na znovunačtení grafické vrstvy (ve hrách se dál okamžitě uvolňují pro nulový dopad na výkon) a maximalizace reaguje okamžitě bez chvilkového prázdného místa.

## 18.120.0
- **Konec dvojitých animací oken:** aplikace už při minimalizaci, obnovení, maximalizaci ani otevírání nespouští současně výchozí efekt Windows a vlastní GPU animaci a opožděné usazení okna už nespouští druhou animaci hned po sobě.
- **Spolehlivější spouštění animací bez přerušování:** opraveno přerušování animace při obnovování prohlížečů a moderních oken Windows, plynulé navazování animací rychle za sebou i po delším čtení jednoho okna a kliknutí do prázdného místa lišty čistě zavře otevřený panel.

## 18.119.0
- **Nová jednotná černá skleněná lišta jako výchozí vzhled:** aplikace, widgety i stavová část nově sedí v jedné souvislé průhledné černé skleněné liště bez mezery uprostřed, přičemž pravá část s widgety a hodinami zůstává vždy spolehlivě viditelná a klikatelná i po opakovaném klikání na aplikace.
- **Konec posouvání lišty při kliknutí:** odstraněno zmenšování a poskakování lišty i posouvání tlačítek při kliknutí a nahrazeno jemným světelným pulsem skla přímo na kliknutém tlačítku.
- **Spolehlivé přepínání oken i animace bez vynechávání:** opraveno vynechávání animací maximalizovaných i moderních oken Windows, přepínání oken na první klik funguje i ze systémových aplikací (Kalkulačka, Nastavení) a nově spuštěné aplikace se na liště objeví okamžitě.

## 18.116.0
- **Spolehlivé otevírání aplikací z lišty na první kliknutí:** tlačítka aplikací v liště teď reagují po celé výšce až ke spodní hraně obrazovky bez mrtvých mezer, neztrácejí kliknutí při rychlém pohybu myší z nízké lišty a spolehlivěji obnovují i přenášejí do popředí minimalizovaná nebo překrytá okna.
- **Plynulejší animace lišty bez občasných záseků:** spouštění připnutých aplikací už nezdržuje animaci lišty, průběžné kontroly na pozadí krátce ustupují běžícím animacím a časování animací lišty je plynulejší bez zvýšení spotřeby v klidu.

## 18.115.0
- **Bezpečnější a spolehlivější instalátor i odinstalace:** odinstalace při zapnuté Smooth liště nyní spolehlivě vrátí původní hlavní panel Windows a funguje i při instalaci do vlastní složky; během instalace už neproblikávají černá příkazová okna a aktualizace správně počká na ukončení běžící aplikace.
- **Šetrnější čistič dočasných souborů:** volba „Uživatelský Temp“ v čističi nyní maže jen soubory starší 24 hodin a chrání aktivní soubory běžících aplikací i shader cache; přidána podpora novější složky AMD shader cache.
- **Čistší přepínání balíčků kurzorů:** při přechodu na menší balíček kurzorů už nezůstávají zbytky ze staršího balíčku, detekce aktivního kurzoru je odolná vůči poškozeným cestám a tlačítko „POUŽÍT“ správně zobrazuje probíhající akci bez dvojitého spuštění.

## 18.114.0
- **Spolehlivější zapínání i vypínání tweaků a služeb:** opraveno vracení služeb nastavených na ruční spouštění a odstraněno zbytečné ukládání záložní hodnoty při vypínání již aktivního nastavení.
- **Spolehlivé vypnutí Audio Enhancements:** stará odpojená nebo přeinstalovaná zvuková zařízení už neblokují vrácení původních efektů na aktuálně připojených reproduktorech a mikrofonech.
- **Čistší nabídka dostupných položek bez zbytečných chyb v dávkách:** nastavení, která na daném počítači nemají odpovídající hardware nebo systémové úlohy (např. Realtek power delay či chybějící úlohy výrobců), se rovnou označí jako nepodporovaná nebo se nenabízejí, takže nemohou přerušit aplikaci ostatních změn.

## 18.113.0
- **Rychlejší první otevření Systémových tweaků:** hlavní skupina „Windows“ se zobrazí okamžitě bez zbytečných opakovaných přepočtů rozvržení a zbývající skupiny se plynule dotahují na pozadí.
- **Hladší změna velikosti okna a nižší klidová zátěž Přehledu:** zahrnuje vylepšené vykreslování grafů Přehledu i opravené přeskakování klidového grafu sítě.

## 18.112.0
- **Rychlejší a plynulejší první otevření Systémových tweaků:** velké skupiny nastavení se vykreslují postupně po malých dávkách bez chvilkového zaváhání okna při prvním kliknutí.
- **Hladší změna velikosti okna:** při tažení okraje okna se grafy Přehledu a rámeček okna zbytečně nepřekreslují u každé drobné změny a rozhraní lépe drží plynulé tempo.
- **Nižší zátěž Přehledu v klidu:** opraveno zbytečné překreslování klidového grafu sítě, když se provoz nemění.

## 18.111.0
- **Opravena tlačítka „Zrušit“ a „Použít změny“ u nevyřízených změn:** po přepnutí nastavení v Systémových tweacích (např. Audio Enhancements) i v ostatních sekcích teď spodní lišta změn i potvrzovací dialogy spolehlivě reagují na každé kliknutí myší.
- **Klidnější start aplikace a nižší vytížení v klidu:** automatické kontroly aktualizací po spuštění jsou plynuleji rozložené, takže nezatěžují první sekundy po otevření okna, a změna velikosti okna Přehledu méně přepočítává rozvržení.
- **Ještě tišší chod lišty na pozadí:** v naprostém klidu na ploše se lišta budí ještě méně často a nepřekresluje widgety kvůli zanedbatelným desetinným výkyvům při stejném procentu vytížení.

## 18.110.0
- **Klidnější běh na pozadí při běžné práci na ploše:** regulace ventilátorů a služba na pozadí v chladném klidu omezují zbytečné kontroly bez dopadu na ochranu při vyšší teplotě nebo ve hrách, a globální klávesové zkratky při běžném psaní téměř nezatěžují systém.
- **Výrazně rychlejší první otevření Systémových tweaků:** šablony a seznam nastavení se po spuštění nenápadně připraví na pozadí a velké skupiny se vykreslují postupně bez viditelného záseku okna.
- **Plynulejší otevření sekce Grafika:** kontrola běžících instalátorů ovladačů už neprobíhá při vykreslování karty na hlavním vlákně rozhraní.

## 18.109.0
- **Ještě lehčí chod lišty na pozadí:** nezměněné ostrovy lišty v klidu přeskakují zbytečné přeměřování textů i zbytečné aktualizace na pozadí; po otevření vyskakovacích panelů nebo Správce úloh zůstává odezva okamžitá.
- **Nižší vytížení grafiky a procesoru na Přehledu:** živé ukazatele a křivky na Přehledu běží ve vyváženějším tempu s lehčím vykreslováním křivek bez změny vzhledu nebo přesnosti.
- **Hladší první otevření Systémových tweaků:** první skupina nastavení se zobrazí hned a další se plynule dotahují na pozadí, takže kliknutí na sekci nezasekává odezvu okna.

## 18.108.0
- **Nižší spotřeba na pozadí i na disku:** lišta a služba na pozadí už neprohledávají každých 20 sekund nainstalované aplikace, místo toho reagují jen na skutečnou změnu ve Start Menu, a na grafikách NVIDIA čtou zatížení přímo bez těžkého systémového dotazování.
- **Rychlejší odezva lišty i méně zbytečných probuzení:** přepnutí aktivního okna se projeví okamžitě bez neustálého dotazování na pozadí, a opakovaná čtení zvuku či sítě jsou lépe vyrovnávaná.
- **Plynulejší změna velikosti okna a nižší zátěž Přehledu:** při plynulém zvětšování a zmenšování okna se grafy nepřekreslují u každého jednotlivého pixelu a nehybné křivky Přehledu zbytečně nezatěžují grafiku ani procesor.
- **Rychlejší první otevření Systémových tweaků:** seznam nastavení se připraví na pozadí po spuštění aplikace, takže první kliknutí na sekci už nezpůsobí krátké zaseknutí.

## 18.107.0
- **Hledání ve Startu jako v Smooth Desktopu:** pole hledání nahoře je teď na celou šířku panelu jako široká měkká skleněná pilula bez tvrdého rámečku, s lupou a tenkým kurzorem. Stejný vzhled má i zadávání názvu složky.
- **Složky pro připnuté aplikace ve Startu:** pravým klikem skládejte připnuté aplikace do složek a přeskládávejte je. Smazání složky nechá všechny aplikace připnuté v původním pořadí.
- **Snímky obrazovky bez zbylých čar a plynulejší výběr:** zpětné táhnutí přes počáteční bod už nenechává čáry a překresluje se jen změněné místo místo celé obrazovky.
- **Touchpad gesta, klávesa pro Nastavení a pozice Startu:** podpora klepnutí třemi prsty a přejetí na touchpadu (návod v Nastavení → Zkratky), volitelné Win+I nebo Win+Shift+I pro Nastavení lišty (výchozí vypnuté) a volitelné Start vpravo na ostrovu aplikací (výchozí vlevo).
- **Opravy zkratky a dvojkliku:** uvolnění klávesy po zkratce Windows už nemůže omylem otevřít Start a dvojklik na vybranou složku ve Smooth Souborech ji spolehlivě otevře.

## 18.106.0
- **Složky pro připnuté aplikace ve Startu:** připnuté aplikace si teď můžeš pravým klikem skládat do vlastních složek a přeskládat je mezi nimi. Kliknutím složku otevřeš (zpět tlačítkem „‹ Připnuto“ nebo Esc) a její smazání z menu nebo hlavičky nechá všechny aplikace dál připnuté v původním pořadí.
- **Snímky obrazovky bez zbylých čar a plynulejší výběr:** zpětné táhnutí výběru přes počáteční bod už nenechává na obrazovce čáry. Výběr lépe drží tempo rychlé myši a překresluje jen skutečně změněné místo místo celé obrazovky.
- **Touchpad gesta, klávesa pro Nastavení a pozice Startu:** podpora pro klepnutí třemi prsty a přejetí na touchpadu (s návodem a tlačítkem na nastavení touchpadu v Nastavení → Zkratky), volitelná zkratka pro Nastavení lišty (Win+I nebo Win+Shift+I, ve výchozím stavu vypnutá) a možnost mít Start na pravém konci ostrova aplikací (ve výchozím stavu zůstává vlevo).
- **Menší opravy v Startu a Souborech:** uvolnění klávesy po zkratce Windows už nemůže omylem otevřít Start a dvojklik na už vybranou složku ve Smooth Souborech ji spolehlivě otevře. Opraveny i drobné hrany a rohy skleněných oken.

## 18.105.0
- **Virtual Machine Platform přesunuta do Gamingu:** položka pro vypnutí platformy virtuálního stroje je teď v sekci Gaming ve skupině „Windows Gaming & Game Bar“ (hned u herního režimu a nahrávání). Má viditelný štítek Recommended a je součástí tlačítka „Použít doporučený profil“ v Gamingu — v Systémových tweaky se už nezobrazuje dvakrát.

## 18.104.0
- **Virtual Machine Platform je v Doporučených pro Systém:** položka pro vypnutí platformy virtuálního stroje má nově štítek Recommended a patří do tlačítka „Použít doporučený profil“ v Systémových tweaky. Popisek jasně upozorňuje, že se hodí pro hry, jen když nepoužíváš WSL2, emulátory nebo virtuální stroje — po změně je potřeba restart Windows.

## 18.103.0
- **Tmavší a čistší dialogy:** potvrzovací a informační okna jsou teď stejně hlubokého tmavého skla jako karty v aplikaci — bez šedého rozjasnění a modrého nádechu. I vedlejší tlačítka a tlačítko zavření mají čistý skleněný vzhled.

## 18.102.0
- **Dialogy už nepřebarvují celou aplikaci do modra:** kliknutí na Doporučený profil nebo otevření jakéhokoli potvrzovacího okna už přes celou aplikaci neroztáhne modrý nádech. Pozadí se jen jemně a neutrálně ztlumí a samotný dialog má čisté hluboké tmavé sklo bez modrošedé mlhy a bez těžkého stínu.

## 18.101.0
- **Karty úplně bez stínů:** z karet na Přehledu i ostatních ploch s sklem jsem úplně odstranil 3D stín za okraji i jejich prostorové „vystoupení“. Karty jsou teď čisté, ploché prosklené plochy s jemným okrajem a jejich vykreslení je jednodušší.

## 18.100.0
- **Teplota základní desky na Přehledu:** opravené čtení teploty základní desky u podporovaných desek Gigabyte — karta teplot teď ukazuje skutečnou hodnotu „Základní deska“ místo pomlčky a správně započítá i třetí senzor.
- **Přehlednější GPU a karty:** hodnoty na dlaždicích (jako verze ovladače nebo stav kontroly) už nejsou nepřiměřeně velké a texty v kartách a nadpisy skupin jsou sjednocené napříč sekcemi. Karty jsou kompaktnější, takže se důležitá nastavení vejdou na obrazovku bez posouvání.
- **Plynulejší běh aplikace:** karty na Přehledu už nemají každá vlastní skleněnou vrstvu — tam, kde to není potřeba, používají sdílené sklo okna, a ikony se vykreslují jednotně bez opakovaného přepočítávání.

## 18.99.0
- **Tmavé sklo místo mléčně modrého podkladu:** karty, okna a pozadí v tmavém režimu mají nové hluboké prosklené sklo ve stejném stylu jako widgety na liště. Text je ostrý a dobře čitelný i tehdy, když za oknem běží jasné video nebo světlý prohlížeč.
- **Jemnější menu vlevo:** vybraná položka má skleněnou piluli s lehkým tyrkysovým nádechem a malou tečkou vpravo. Všechny původní barevné ikony, jejich pořadí a velikosti zůstaly beze změny.
- **Čistší přepínače a tlačítka:** vypnuté přepínače, rámečky ikon v kartách a vedlejší tlačítka už nemají modrošedý nádech, ale sedí k tmavému sklu.

## 18.98.0
- **Oprava prázdných sekcí při přepínání:** při přechodu ze sekce Systémové tweaky nebo Power už nemůže zůstat obsahová plocha prázdná. Kontejner využitý znovu dostane vždy správnou viditelnost a průhlednost.
- **DLSS volba podle grafiky v nativní části programu:** rozpoznání karty NVIDIA a rozhodnutí, zda pro DLSS zvolit Preset K nebo Recommended, běží celé v Rustu a podle generace karty (RTX 20/30 Preset K, RTX 40/50 Recommended).

## 18.97.0
- **Konec duplicit v Systémových tweaky:** položky, které patří do Gaming, UI / Explorer a Soukromí, se už v Systémových tweaky znovu nezobrazují. Každé nastavení je viditelné jen ve své správné sekci.
- **Doporučený profil přímo v Gaming a Systému:** v úvodní liště obou sekcí přibyla tlačítka „Použít doporučený profil“ a „Obnovit“. Zapne jen bezpečné položky označené Recommended a tlačítko Obnovit vrátí pouze to, co zapnul tento profil — položky zapnuté ručně zůstanou nedotčené.

## 18.96.0
- **Přepínač nahrávání na pozadí patří do Gaming sekce:** nastavení „Nahrávání na pozadí (Record what happened) vypnuté“ bylo přesunuté do sekce Gaming k ostatním herním a Game Bar položkám a je součástí doporučení.
- **Čistá GPU sekce bez cizích odkazů:** v GPU / Display zůstaly jen nastavení grafiky a ovladače NVIDIA pod skupinou „NVIDIA ovladač“. Karta s jedním tlačítkem se jmenuje „Doporučený profil grafiky NVIDIA“, nastavuje výhradně profil ovladače a texty už neodkazují na konkrétní zdroj ani na jiné sekce.
- **Bez změny principu:** zápis stále probíhá přímo do ovladače NVIDIA, bez dalších nástrojů, a tlačítko Obnovit vrátí uložené původní hodnoty.

## 18.95.0
- **Doporučený profil grafiky z videa v sekci GPU:** jedním tlačítkem nastaví režim napájení karty Normální, optimalizaci anizotropních vzorků, shader cache s automatickou kompilací a výchozí velikostí, Low Latency na On (bez Ultra) a vypnuté filtry a Photo mode. Na RTX 20/30 volí Preset K, na RTX 40/50 Recommended.
- **Bez NVIDIA App i Profile Inspectoru:** vše se zapisuje přímo do profilu ovladače NVIDIA.
- **Plně vratné a per-game:** tlačítko Obnovit vrátí původní hodnoty i vlastní velikost shader cache. Resizable BAR lze zapnout jen pro zvolenou hru a vrátit na Auto.
- **Nové přepínače v GPU sekci:** každou položku lze zapnout zvlášť a je v běžném doporučení; přibyl i přepínač pro vypnutí nahrávání „Record what happened“.

## 18.94.0
- **Okna končí čistě nad lištou, ne pod ní:** opravena rezervace místa pro lištu, kvůli které maximalizované aplikace sahaly až na spodek obrazovky a jejich obsah při rolování přejížděl přes lištu.
- **Rezervace místa se sama opraví:** lišta nově průběžně hlídá vyhrazené místo a sama se znovu zaregistruje i po restartu, změně výšky lišty nebo po ukončení režimu celé obrazovky.

## 18.93.0
- **Jednotný název Glass Optimizer všude:** staré dřívější názvy se odstranily z textů aplikace, okna nastavení lišty, popisů ikon v oznamovací oblasti, titulků oken, upozornění na ploše, vlastností souborů i údaje o vydavateli v systému.
- **Nové jméno vlastního výkonového profilu a doplňkových položek:** vlastní profil napájení, položky automatického spouštění a nové body obnovení systému nyní nesou název Glass Optimizer. U profilu napájení se mění pouze jeho jméno — nastavení ani běžící režim zůstávají stejné.

## 18.92.0
- **Přesné číslo verze v okně Nastavení lišty:** okno nastavení nově ukazuje vždy skutečnou verzi programu místo pevně zapsaného textu. V této verzi jsou pohromadě všechny novinky pro snímky, náhled souborů a lištu z předchozího kroku.

## 18.91.0
- **Vlastní snímky na Win+Shift+S:** kombinace rovnou otevře náš výběr snímku bez oznámení Windows. Nahoře má tlačítka pro výběr oblasti a celou obrazovku; lze vypnout v Nastavení lišty a vrátit se tak k Windows snímkům.
- **Chytřejší náhled souborů a prohledávání složek:** ve Smooth Souborech se na mezerník zobrazí první strana PDF i vykreslená webová stránka s bílým pozadím, šipkami se náhledy rovnou přepínají a psaním přímo do složky se její obsah filtruje. Volitelně lze náhled ukázat jen po dobu držení mezerníku.
- **Pohodlnější lišta pro ikony a přetahování:** nový přepínač ukáže na liště všechny ikony oznámení místo jen připnutých. Při přetahování souboru se po chvilce nad ikonou aplikace přednese její okno a nad prázdným místem lišty plocha.
- **Vlastní mezery lišty a okamžité barvy z tapety:** mezera pod lištou a odstup oken od lišty lze nastavit zvlášť a jedním tlačítkem vrátit na výchozí hodnoty (ve výchozím stavu zůstává lišta přesně u okraje bez mezer). Po změně tapety se barva lišty obnoví hned místo čekání.

## 18.90.0
- **Přihrádka na soubory na liště:** přetáhni soubory na lištu a počkají si tam. Vytvoříš z nich ZIP, JPG, poloviční velikost nebo zástupce — originály se nikdy nezmění.
- **Nespat a Power karta:** tlačítko napájení drží počítač vzhůru na hodinu, dvě hodiny, do vypnutí nebo do deseti procent baterie bez změny plánu napájení. Umí i vypnout jen obrazovku a akce s potvrzením.
- **Prompter pro webkameru a baterie Bluetooth:** text běží rychlostí 60 až 300 slov za minutu, pro nahrávání a snímky je neviditelný a pauzuje se klávesou Ctrl + Alt + Space. Na liště přibyla i baterie Bluetooth sluchátek a myší.
- **Mini-widgety na ploše a indikace kláves:** widgety výkonu lze připnout na plochu a samy se rozmístí vedle sebe bez překrytí. Zapnout lze i odznaky kláves Caps Lock, Num Lock a Scroll Lock.
- **Plynulý posuvník výšky a lišta těsně mezi oknem a spodkem:** výšku lišty plynule nastavíš v Nastavení na posuvníku. Lišta sedí dole přímo u okraje obrazovky a maximalizované okno aplikace končí přímo těsně nad ní — bez mezery nahoře i dole a původní lišta Windows se nikdy neukáže.

## 18.76.0
- **Skleněné Vlastnosti s plnou funkcionalitou Windows (rychleji než systémové):** nové vlastní skleněné okno `SpankySmoothProperties` ve stejném skle jako lišta a Správce úloh místo šedého systémového dialogu. Taby **Obecné** (editovatelné pole Názvu se skutečným přejmenováním souboru, *Otevírá se v* s *Změnit…* přes `SHOpenWithDialog`, umístění s Otevřít, velikost i velikost na disku — u složek včetně obsahu počítaného na pozadí, datumy, atributy Pouze pro čtení / Skrytý / Archiv a Pokročilé NTFS komprese), **Podrobnosti** (skutečná metadata z Windows Property Store s českými názvy a scrollem), **Zabezpečení** (vlastník a reálná NTFS ACL oprávnění), **Kompatibilita** pro `.exe` (režim Windows 7/8/10, správce, vypnutí optimalizací, 640×480 přes HKCU AppCompatFlags) a **Zástupce** pro `.lnk` (cílový typ, cíl, parametry, klávesová zkratka a ukládaný Režim spuštění). Tlačítka v pořadí **OK / Storno / Použít**, zavření přes Esc, přesouvání za titulek.
- **Všechna pravá menu ve sklu lišty a s Windows položkami navíc:** pravé menu na ploše (položky, ikonový pruh bez useknutých textů, podmenu i plocha), ve Startu, v rychlém hledání (Alt+Space) i ve Smooth Souborech používá sklo lišty místo neprůhledných šedých výplní. Vlastnosti lze nyní otevřít z pravého menu na ploše, ze Start menu položek (doplněná položka), z rychlého hledání i z pravého menu běžící aplikace na liště (menu na liště má nově i Spustit jako správce a Vlastnosti).
- **Spolehlivé otevírání a zavírání dialogů z pravého menu:** pravé menu volá akce synchronně na STA workeru bez okamžitého zahazování shell session a u dialogů vytvořených na worker vlákně čerpá Windows zprávy po celou dobu jejich běhu.

## 18.75.0
- **Vlastnosti v našem skleněném okně s kompletní Windows funkcionalitou (a rychleji):** místo nativního šedého dialogu se po kliku na Vlastnosti (pravé menu na ploše, Start, rychlé hledání, pravé menu ikony na liště, Smooth Soubory / `Alt+Enter`) otevře skleněné okno `SpankySmoothProperties` se stejným `GlassWindow` materiálem jako lišta. Funkce na úrovni Windows Vlastností: **Obecné** (ikona a editovatelné pole Názvu s kurzorem/psaním/Ctrl+A/Ctrl+V a skutečným přejmenováním souboru přes `MoveFileExW`, Typ souboru, **Otevírá se v** s tlačítkem **Změnit…** přes `SHOpenWithDialog`, Umístění s Otevřít, Velikost i Velikost na disku — u složek včetně počtu souborů/složek počítaného na pozadí, datumy, atributy Pouze pro čtení / Skrytý / Archiv a **Pokročilé…** komprese NTFS), **Podrobnosti** (skutečné vlastnosti ze Windows Property Store přes `IPropertyStore` + lokalizované názvy i formátování `PSFormatPropertyValue` — u `.exe` verze produktu/souboru, společnost, copyright, popis, u obrázků rozměry, media metadata — se scrollem kolečkem), **Zabezpečení** (vlastník a skutečné ACL oprávnění uživatelů/skupin z NTFS), **Kompatibilita** u `.exe` (režim Windows 7/8/10, spustit jako správce, zakázat optimalizace plného režimu, 640×480 — zapisováno do HKCU AppCompatFlags po OK/Použít) a **Zástupce** u `.lnk` (cílový typ, cílové umístění, cíl, pracovní složka, parametry, klávesová zkratka a volitelný **Režim spuštění** ukládaný přes `IShellLinkW`/`IPersistFile`). Tlačítka ve standardním pořadí **OK / Storno / Použít**, přesouvání za titulek, zavření přes `Esc`.
- **Pravé menu aplikace na liště rozšířené:** `WindowMenu` u běžícího okna má nově navíc „Spustit jako správce“ a „Vlastnosti“ (otevírá naši skleněnou variantu).
- **Všechna pravá menu ve sklu lišty + chybějící položky:** pravé menu na ploše (položky, quick bar, podmenu i hlavní plocha), pravé menu položek ve Startu, v rychlém hledání (Alt+Space) i ve Smooth Souborech používá stejný průsvitný skleněný materiál a barvu jako lišta — bez šedých tmavých výplní (`solid_fallback` / `pal.card`) uvnitř oken. Pravé hledání nyní nabízí menu i na souborech a přidává „Vlastnosti“.
- **Čistý stín lišty bez ostrých rohů a dvojitých obrysů, mezery mezi ostrovy a přitisknutí ke spodku monitoru:** stín skleněných oken se už netvoří 9-grid texturou (ta se posunem posunu řezů oddělila od karty a vytvářela světlý pás tapety pod lištou a ostré L-tvarované rohy u tray), ale přímou bitmapou o přesné velikosti okna vykreslenou 1:1 beze změny měřítka — se stejným poloměrem zaoblení jako sklo karty, nulovou alfou na všech okrajích okna i uvnitř skla, těsným kontaktním stínem ihned pod kartou (efektivní dosah ~9 px) a nulovou alfou v mezeře mezi ostrůvky, takže stín jednoho ostrůvku nevniká pod sklo sousedního. Živé pozadí skla (`HostBackdropBrush`) je navíc nově zarovnané na celé okno bez dřívějšího posunu o 34 px, takže všechny ostrůvky propouštějí přesně pozadí skutečně pod sebou. Mezi plovoucími ostrovy lišty (lišta, widgety, stav/tray) je vždy minimálně 8 px mezera, aby se jejich okraje a stíny neslévaly do svislé dvojité švy (dříve hodnota mezery 0 px dala oba ostrůvky těsně na sebe). Lišta sedí přímo na spodní hraně obrazovky (`0 px` odsazení od spodku monitoru) a rezervovaná pracovní plocha pro maximalizovaná okna končí 3 px nad ní. Prázdné černé miniatury souborů se už nevykreslují jako černý čtverec, místo nich se ukáže normální ikona.
- **Smooth Glass UI napříč všemi sekcemi:** jednotné průsvitné sklo s tmavou luminosity vrstvou (čitelné i přes světlý obsah za oknem), integrovaný průhledný titulek bez odděleného pruhu, sjednocené zaoblení karet (18 px) a měkčí okraje.
- **Jednotné a přehledné řádky nastavení:** čisté 2řádkové položky bez opakujícího se textu ON/OFF vedle přepínače, jemné pill odznaky a sjednocené zaoblení ikon i hlaviček; skutečné SVG ikony v levém menu i produktové rendery hardwaru (CPU, RAM, GPU, NVMe).
- **Logické seskupení menu a konzistentní hlavičky stránek:** 21 sekcí v logickém pořadí se skupinovým oddělením, hlavička s ikonou i u sítě a Gamingu, sjednocené glass expandery na plnou šířku bez dvojitých rámečků.
- **Všech 12 témat z výběru funguje a zůstává uloženo:** Midnight Blue, Purple Accent, Cyan Tech, Red Performance i Glass motivy (Karmín, Aurora, Smaragd, Fialová) mají vlastní barvu skla a akcentů, přežijí restart a jejich výběr se nepřepíše při otevření Nastavení.
- **Průsvitné sklo karet Přehledu a barevný nádech motivu:** karty Přehledu mají lehčí průsvitné sklo místo neprůhledných černých desek (propouštějí barvu nativního skla motivu), jemné speculární odlesky a barevné motivy tónují i tělo karet v celé aplikaci.
- **Plnohodnotný motiv White / Light:** světlé matné sklo karet Přehledu i všech sekcí, tmavý čitelný text a popisky, sytější kontrastní křivky a akcenty, mřížky grafů pro světlé pozadí, světlé glass textová pole a výběrové seznamy, zaoblené karty místo holých nadpisů se čárou, sjednocené expandery bez dvojitých rámečků a světlý integrovaný titulek.
- **Čisté skleněné hlavičky sekcí a emblemy:** hlavičky sekcí jsou sjednocené průsvitné sklo bez tmavé fotografie tapety v pozadí, emblémy hlaviček se tónují podle motivu a Power karta používá čisté skleněné bleskové emblema místo rotujícího neonového kruhu.
- **Pravý klik na aplikaci ve Startu lišty a zástupce s ikonou:** kontextové menu přímo ve Start panelu (Vytvořit zástupce na plochu, Otevřít umístění souboru, Spustit jako správce, Kopírovat cestu / ID aplikace). Vytvořený zástupce na ploše má správnou ikonu z `.exe` — použije původní `.lnk` z nabídky Start, přeloží AUMID přes Shell na skutečné `.exe` a explicitně nastaví `IconLocation` na `.exe` (u UWP bez `.lnk` vygeneruje `.ico` z ikony aplikace). Kompaktní hledání ve Startu s blikajícím kurzorem a `AltGr+V` (`@`) už neotevírá Stash ani nevkládá schránku (Stash je na `Win+Shift+V`).
- **Dolaďování povrchů a barev napříč motivy:** vnitřní dlaždice a řádky mají jemný nádech aktivního akcentu místo pevně azurového odstínu (sjednocené i v červených, fialových a zelených motivech), metrické dlaždice mají tenký barevný akcentní pruh vlevo a skleněný povrch, rozbalovací „Podrobnosti AI Power Plan“ nemá plné pozadí hlavičky ani dvojitý rámeček a Nastavení zobrazuje stavové odznaky se skutečným názvem aktivního motivu místo pevného textu „VZHLED DARK GLASS“.
- **Rychlé hledání na Alt+Space ve stylu Smooth Desktop:** samostatný skleněný pruh nahoře na obrazovce (Nejlepší shoda / Aplikace / Příkazy a nástroje Windows / Soubory / Web, akcentní vybraný řádek, blikající kurzor, hledání bez ohledu na diakritiku, indexované soubory přes Windows Search s okamžitou zálohou). Umí kalkulačku i přepočty (`5,000` vs `2,5`), časovače (`timer 10`, `timer 1.5h`), webové zkratky `yt`/`gh`/`wiki` a přímé adresy, našeptává nástroje Windows i stránky Nastavení a pravý klik vytvoří zástupce s ikonou. Samotná klávesa Windows otevírá Smooth Start (zkratky jako Win+R nebo Win+L zůstávají systému).
- **Správce schránky na Win+V:** dvoupanelové skleněné okno s filtrem Vše / Obrázky / Texty / Soubory, hledáním, náhledem textu i obrázků, barevnými vzorky HEX, odkazy a soubory. Umí připínat položky (jen připnuté se ukládají na disk), mazat jednotlivé položky nebo nepřipnutou / celou historii, kreslení a vystřihování textu a obrázků do listu, přetahování položek a obrázků ven do programů a bezpečné Vložení (`Enter` vloží zpět do původního okna až po uvolnění kláves a pouze pokud cíl neběží se zvýšenými právy, `Ctrl+Enter` jen zkopíruje). Okamžité zblednutí vystřižených souborů i při zaměstnané schránce, respektování výjimek správců hesel a plná ochrana před `AltGr+V` (`@`).
- **Smooth Soubory (vlastní průzkumník):** karty, lišta nástrojů, klikací drobečková cesta, boční panel s rychlým přístupem i košem a jednotkami (kapacita načítaná na pozadí, otevření nikdy nečeká na spící disk), zobrazení dlaždic se skutečnými miniaturami nebo seznam se řazením, kopírování / vystřihování / vkládání / mazání do Koše, přejmenování i hromadné přejmenování se vzorem a živým náhledem konfliktů, vrácení zpět přes `Ctrl+Z`, prohledávání složky, přetahování souborů dovnitř i ven, ZIP archivy otevírané jako složky a náhled souboru na mezerník (obrázky, PSD, text, audio/video). Zkratka `Win+E` a otevírání složek ze Startu a hledání otevírají Smooth Soubory (vypínatelné v nastavení).
- **Přepínač oken Alt+Tab se živými náhledy:** skleněná mřížka s živými DWM snímky oken, prvotní výběr na předchozím okně, přepínání `Alt+Tab` / `Alt+Shift+Tab` i šipkami, filtrování psaním, skok číslicemi `1–9`, zavření okna klávesou `Delete` bez mezery a vycentrovaným posledním řádkem; minimalizované okna ukazují ikonu s odznakem.
- **Pilulka snímku obrazovky a lupa na kapátko:** dlaždice Snímek v rychlém nastavení otevře výběr oblasti s křížkem a rozměry (Enter = celá pracovní plocha, Esc = zrušit). Snímek se zkopíruje do schránky, zobrazí se v plovoucí skleněné pilulce nad lištou (po najetí myši se rozbalí náhled, jde přetáhnout do chatu nebo složky, otevřít k úpravě a po chvíli sám zmizí) a zůstane i v historii schránky. Stejná pilulka se objeví i po systémovém `Win+Shift+S`, a to jen jednou. Kapátko je nyní skutečná lupa zvětšující okolní body s hex kódem barvy (klik zkopíruje, Esc zruší).
- **Rozšířený Správce úloh (7 stránek) a další zkratky:** Správce úloh dostal výkon s kartami pro CPU, paměť, každý disk, síťové adaptéry i GPU a velkým 60s grafem, Historii aplikací (CPU a čtení/zápis i po ukončení procesu), Uživatele (reálné relace s ochranou aktuální relace před odpojením), Pravidla (trvalá priorita a EcoQoS pro konkrétní programy, která přetrvají restart a chrání kritické procesy) a ovládání služeb Start/Stop/Restart s ochranou systémových služeb. Přibyly globální zkratky `Ctrl+Shift+Esc`, `Win+N` (oznámení), `Win+Ctrl+V` (hlasitost aplikací), `Ctrl+Esc` a `Win+B` (klávesnicové procházení ikonami oznamovací oblasti šipkami, spouštění Enterem a menu přes Shift+F10 bez krádeže fokusu). Automatická aktualizace lišty z GitHubu záměrně přidána není — lišta zůstává součástí Optimizeru a jeho instalátoru.
- **Nastavení lišty ve stylu Smooth Desktop a čistší panely:** nové skleněné okno nastavení s levým panelem kategorií (Obecné, Vzhled, Lišta, Start a hledání, Zkratky, Soukromí, Počasí a účty, O systému), přepínači, segmenty a scrollem se sjednoceným nádechem motivu. Start má lehce čistší dlaždice s přesně centrovanými ikonami, plně akcentní vybraný řádek při hledání a hledání bez diakritiky; Rychlé nastavení má sjednocené karty a dlaždice (Snímek a Pipeta mají nové skutečné funkce, nově i Přístupnost); domácí panel doladil médiovou kartu, segmentované taby a řádky událostí s barevným pruhem.

## 18.74.0
- **Opravené pravé menu u vybraných ikon na ploše:** když ikony označíš, menu teď správně obsahuje Vyjmout, Kopírovat, Odstranit, Přejmenovat a Vlastnosti — a u zástupců i „Otevřít umístění složky“. Dřív se místo toho ukazovalo menu pro prázdnou plochu.
- **AI limity jen za nástroje, které právě používáš:** zobrazují se už jen aktivní limity z posledního týdne; staré a nepoužívané položky zmizí a widget bez aktivních limitů se celý schová.
- **Podpora Wazi Code:** limity se čtou i z jeho vestavěného OpenCode rozhraní, takže fungují i bez samostatně nainstalovaného OpenCode.

## 18.73.0
- **Čistší aplikace:** sekce „Smooth lišta“ z levého menu a její karta v Personalizaci jsou pryč — nastavení lišty teď žije jen v liště samotné (ikona ⚙ vpravo na liště), aplikace už ho nedubluje.

## 18.72.0
- **Nastavení Smooth lišty přímo v liště:** nová ikona ⚙ na liště (a pravý klik na prázdnou lištu) otevře panel nastavení uvnitř samotné lišty — přepínače widgetů, pravého menu plochy a Správce úloh, motiv skla, písmo i velikost, mezeru, zaoblení a průhlednost lišty. Vše se mění okamžitě, bez spouštění aplikace.
- **Čistší Start panel:** řada přepínačů, která ve Start panelu přibyla v minulé verzi, je pryč.

## 18.71.0
- **Nastavení lišty přímo v liště:** ve Start panelu lišty přibyla řada „Lišta“ s rychlými přepínači (widgety, pravé menu plochy, Správce úloh) a tlačítkem „Nastavení“, které otevře aplikaci rovnou v sekci Smooth lišta.
- **Pravý klik na prázdnou lištu** nově otevře Start panel, takže se k těmto přepínačům dostanete i bez klikaní na Start.

## 18.70.0
- **Nová sekce „Smooth lišta“ v levém menu:** všechno kolem lišty pohromadě — zapnutí lišty a widgetů, jednotlivé widgety, vzhled (motiv, písmo, velikost, zaoblení), skleněný Správce úloh i nastavení pravého tlačítka plochy.
- **Vlastní seznam skrývaných položek:** do pravého menu na ploše si nově můžete sami napsat položky, které se tam nemají zobrazovat (například DC Remote); změna platí od příštího pravého kliku.

## 18.69.0
- **Čistší pravé menu na ploše:** zmizely položky vývojářských nástrojů (Git, Visual Studio, VS Code, Zed a podobné), které se do menu instalují samy a jen zabírají místo.
- Všechny ostatní položky, vaše vlastní nástroje v podmenu i české popisky zůstávají beze změny.

## 18.68.0
- **Pravé menu na ploše je teď celé česky:** i položky od nainstalovaných programů (Git, Visual Studio a další) se zobrazují česky, třeba „Otevřít Git GUI tady“, „Prohlížet složku v PicView“ nebo „Nouzový režim“.
- **Přehlednější rozbalené menu:** po kliknutí na „Zobrazit další možnosti“ jsou položky nově seřazené do skupin (nová položka, aplikace, vlastní nástroje, nastavení) a u tlačítka je vidět, kolik dalších položek se rozbalí.
- **Čistší hlavní nabídka:** zmizely duplicitní položky a zbytečná položka pro spouštění s nejvyššími právy a v kompaktní nabídce už nezabírá místo šedé nefunkční „Vložit“.
- **Nově v plném menu plochy:** rychlý přístup na „Správce úloh“ a do „Nastavení“.

## 18.67.0
- **Zcela bezchybné zachycení pravého kliku na ploše bez problikávání Windows menu:** přepsáno na dedikované čisté zachycení pravého kliku přímo na ploše (původní Windows 11 menu už vůbec nevzniká, takže se nikdy nepřekrývá ani při opakovaném rychlém klikání).
- **Kompletní položky jako ve standardním Windows pravém kliku:** doplněno `Vložit`, `Přejmenovat`, rozšířené systémové položky a širší sada hlavních akcí jak na prázdné ploše (včetně Terminálu, Zed a NVIDIA), tak při pravém kliku na ikony a soubory na ploše (s přesným výběrem kliknuté ikony).

## 18.66.0
- **Opraveno překrývání původního Windows 11 menu přes Smooth menu plochy:** původní kontextové menu Windows 11 se nyní spolehlivě zavře ihned při zachycení prvního pravého kliku a Smooth skleněné menu se zobrazí vždy v popředí s aktivním ovládáním z klávesnice.

## 18.65.0
- **Smooth menu plochy nyní zachytává i první pravý klik na Windows 11:** opraveno rozpoznávání moderního systémového menu Windows 11, takže už na první pravý klik na plochu se otevírá rovnou Smooth skleněné menu.
- **Plně funkční vlastní kaskádová podmenu:** podmenu jako *Systémové nástroje*, *Terminál a PowerShell*, *Safe Mode*, *CPU Idle* či *NVIDIA Container* se už nezobrazují jako prázdné pole — zobrazují všechny své položky, ikony i akce.
- **Světlejší skleněný vzhled ve stylu Správce úloh:** zjemněno tmavé podbarvení, přidán jemný skleněný vnitřní podklad a záhlaví, takže kontextové menu ladí se skleněným Správcem úloh a není příliš černé.

## 18.64.0
- **Nové Smooth skleněné kontextové menu plochy (100 % Rust):** pravý klik na prázdnou plochu i na ikony na ploše nyní otevírá tmavé skleněné menu ladící se Smooth lištou — bez zásahu do Průzkumníka ani registru Windows.
- **Obě úrovně menu i všechna kaskádová podmenu:** první klik zobrazí přehledné kompaktní menu (u ikon s horní lištou rychlých akcí Vyjmout, Kopírovat, Přejmenovat, Odstranit a Vlastnosti) a tlačítko „Zobrazit další možnosti“ plynule rozbalí všechny reálné systémové i doinstalované položky, ikony a podmenu.
- **Plné ovládání v Nastavení a nouzová zkratka:** přepínač pro zapnutí/vypnutí Smooth menu plochy i volba „Rovnou plné menu“ (na 1. klik); kombinace `Ctrl + Shift + pravý klik` kdykoli otevře původní Windows menu.

## 18.63.0
- **Opraveno zamrzání plochy po kliknutí na Smooth lištu:** zachycení myši se nyní aktivuje až při skutečném přetahování položky (ne při běžném kliku) a vždy se bezpečně uvolní při puštění tlačítka, opuštění lišty, zrušení režimu i skrytí okna.
- **Ochrana proti zamrznutí Průzkumníka (Exploreru) při přeposílání zpráv traye:** zrušen neomezený timeout při komunikaci se systémovou lištou Windows a doplněna ochrana proti zpětnému zacyklení zpráv.

## 18.62.0
- **Další zlehčení grafů Přehledu:** snížena náročnost vykreslování hlavního grafu CPU při zachování hladké křivky a síťový graf se už zbytečně nepřestavuje, když se rychlost sítě vůbec nemění.
- **Bezpečnější a rychlejší vyhledávání ve Startu:** kalkulačka ve Startu nově bezpečně omezuje hluboce vnořené závorky i přetékající mocniny, a psaní do Startu provádí méně alokací při rozpoznávání webových adres a barev.
- **Ochrana paměti při čtení telemetrie a logování:** přidán horní limit velikosti při načítání souboru hardwarové telemetrie a odstraněno zbytečné kopírování řádků při zápisu do logu.

## 18.61.0
- **Další snížení zátěže CPU na stránce Přehled:** živé křivky grafů se nyní překreslují v 2s rytmu (čísla a ukazatele zůstávají živé každou sekundu), grafy GPU a Disku jen při skutečně nových 4s datech a síťový graf se v klidu při nulovém provozu zbytečně nepřestavuje.
- **Okamžité uvolňování paměti náhledového okna v trayi:** po schování náhledu ventilátorů se ihned uvolní jeho grafický buffer a motiv se nečte z disku při každém překreslení.
- **Čistší práce s pamětí a lokálními soubory na pozadí:** doplněny limity velikosti při načítání Steam knihoven a lokální cache počasí, aktuální označení verze u dotazů na počasí a rychlejší rozpoznávání barev ve Schránce bez alokací.

## 18.60.0
- **Opraveny úniky zdrojů při vypínání a běhu Smooth lišty:** vlákno ovládání médií se nyní při vypnutí lišty čistě ukončí a odregistruje systémové události, a opraven vzácný únik GDI handle při převodu ikon oken a traye.
- **Rychlejší vykreslování textů i ikon a méně zbytečných překreslení traye:** převod ikon nově vyžaduje polovinu systémových volání a jednu paměťovou alokaci, krátké texty na liště se kreslí bez alokací na haldě a aplikace s opakovanou aktualizací stejné tray ikony už zbytečně nepřekreslují pravou lištu.
- **Šetrnější k SSD a paměti na pozadí:** ukládání Času u obrazovky probíhá jednou za 5 minut místo každou minutu (při ukončení se vždy uloží hned) a čtení lokálních AI limitů nově chrání paměť limitem velikosti souborů.

## 18.59.0
- **Znatelně úspornější a svižnější Smooth lišta:** překreslování nyní vynechává zbytečné přeměřování textů na nezměněných ostrovech i překreslování prázdného grafu procesoru v klidu; po zavření karet procesoru/paměti nebo vypnutí grafiky se uvolňuje paměť i systémové zdroje.
- **Rychlejší Start vyhledávání a lehčí Správce úloh:** odstraněny tisíce zbytečných alokací při psaní do Startu, zrychleno načítání a řazení procesů i ikon ve Správci úloh a doplněny limity velikosti ikonových cache u GPU, Času u obrazovky i Správce úloh.
- **Další drobné opravy spolehlivosti:** opraveno opakované načítání chybějících ikon v Času u obrazovky, doplněna ochrana detekce celé obrazovky pro okno Správce úloh a test odezvy sítě nově sdílí připojení místo vytváření nového při každém spuštění.

## 18.58.0
- **Bezpečnější práce se schránkou a čistší ukončování pozadí:** čtení schránky nově respektuje skutečnou velikost bloku v paměti a při neúspěšném zápisu se paměť vždy uvolní; pomocné vlákno načítání ikon Startu se při vypnutí čistě ukončí a průběžně omezuje velikost cache.
- **Klidnější běh skrytého traye na pozadí:** snížena frekvence údržbového časovače zachytávání tray ikon z 2 s na 5 s včetně jeho čistého uvolnění při zavření.

## 18.57.0
- **Čistší přepínání panelů Smooth lišty a spolehlivější přetahování oken:** přímé přepnutí mezi Startem, Rychlými nastaveními, Home a widgety nyní ihned resetuje otevřené podstránky a editory a okamžitě uvolňuje grafickou paměť skrytých panelů, tooltipů i náhledů oken.
- **Plynulejší přetahování tlačítek na liště:** přetahování oken po Smooth liště nově drží zachycení myši, takže odskok tlačítka po puštění funguje spolehlivě i při sjetí kurzoru mimo lištu.

## 18.56.0
- **Opraveny chyby v animacích Smooth lišty a oken:** klouzající zvýraznění aktivního okna reaguje okamžitě bez 200ms prodlevy, přerušené animace už nenechávají panely posunuté ani zmenšené, odlesk při zavírání ihned zmizí a animace minimalizace/otevření oken už nepřekrývají ostrov se systémovými widgety.
- **Nižší spotřeba CPU a paměti v klidu i v sekci Power Plan:** nahrazeny nekonečné animace na stránce Power Plan jednorázovým úvodním efektem, zrušena zbytečná 125Hz probuzení při čekání na náhledy oken a skrytý tray, a uvolňuje se grafická plocha ihned po zavření náhledu okna.

## 18.55.0
- **Zásadní snížení zátěže procesoru při otevřeném Přehledu:** zrušena nepřetržitá 240Hz animace posuvu na všech 6 živých grafech Přehledu a nahrazena čistým plynulým 1s vykreslováním hladkých neonových křivek (úvodní efekt vykreslení zůstal zachován).

## 18.54.0
- **Nižší zátěž procesoru na stránce Přehled:** zjednodušeno vykreslování živých neonových grafů na polovinu vrstev bez změny vzhledu, vynecháno zbytečné překreslování skrytých pomocných křivek a plynulé posouvání grafů se nyní automaticky pozastaví při přepnutí na jinou sekci nebo do pozadí.
- **Opraveny úniky paměti a vláken na pozadí:** ukončování hudebního vizualizéru při vypnutí Smooth lišty nyní čistě uvolní své vlákno, odstraněn únik objektů síťového grafu při obnovení Přehledu a sjednoceno bezpečné atomické ukládání pro počasí, čas u obrazovky, AI limity i rozvržení lišty.
- **Čistší chování počasí po restartu lišty:** opraven zbytečný dvojitý dotaz na předpověď po opětovném zapnutí Smooth lišty a sníženo periodické probouzení služby počasí na pozadí.

## 18.53.0
- **Zásadní snížení diskových operací a CPU špiček na pozadí:** omezeno zbytečné 5sekundové pročítání logů AI nástrojů na chytré čtení jen konce souboru s 45s intervalem a cache podle času změny, plus okamžité uvolnění paměti po zavření skleněného Správce úloh.
- **Opraveny nalezené chyby spolehlivosti:** atomické ukládání motivu lišty, úkolů a kalendáře proti poškození při náhlém vypnutí, spolehlivější předání fokusu skleněnému Správci úloh po `Ctrl+Alt+Del` i Startu po `Alt+Mezerník`, a přepínání na Schránku přes `Ctrl+Alt+V` bez nechtěného zavření Home panelu.

## 18.52.0
- **Vypínač skleněného Správce úloh přímo v Nastavení:** nahrazování `Ctrl+Alt+Del` / `Ctrl+Shift+Esc` lze nově kdykoli zapnout či vypnout na 1 klik bez restartu.
- **Rychlé Smooth klávesové zkratky a ovládání:** `Alt+Mezerník` ihned otevře Start vyhledávání, `Ctrl+Alt+V` otevře historii schránky, pravý klik na systémové widgety otevře Správce úloh na záložce Výkon a ve Správci úloh funguje `F5` (obnovit) i `Del` (ukončit vybraný proces).
- **Další snížení zátěže paměti a CPU na pozadí:** odstraněny zbytečné alokace při sledování oken a duplicitní kopie ikon v paměti, zrychleno uvolňování paměti po zavření Správce úloh a omezeny zbytečné periodické dotazy na zvuk a disky.

## 18.51.0
- **Skleněný Správce úloh se nyní otevírá i přes `Ctrl+Alt+Del` a `Ctrl+Shift+Esc`:** spuštění Správce úloh ze zabezpečené obrazovky Windows, klávesovou zkratkou `Ctrl+Shift+Esc` i z nabídky Start automaticky otevře nový skleněný Správce úloh bez zásahu do systémového registru Windows.
- **Klasický Správce úloh zůstává vždy dostupný na 1 klik:** tlačítko „Klasický“ v horní liště skleněného Správce úloh kdykoli otevře původní Windows Správce úloh, a při vypnutí Smooth lišty se chování okamžitě vrátí zpět.

## 18.50.0
- **Vrácen čistý Smooth vzhled lišty bez rozsekaných pilulek:** widgety na pravé straně (CPU, RAM, Disk a další) jsou zpět sjednocené v jediné čisté černé liště bez zbytečných mezer, s čistými prstenci bez přebytečných popisků a bez prázdného kolečka; zmizely i široké pilulky u hodin a bílý proužek na tmavém skle.
- **Nový skleněný Správce úloh (Sheen) přímo v Rustu:** plnohodnotný skleněný Správce úloh se záložkami **Procesy** (seskupení aplikací, vyhledávání, ukončení úlohy, Eco režim, priorita), **Výkon** (živé grafy CPU, RAM, GPU, sítě a disků), **Po spuštění** a **Služby**.
- **Rychlé otevření odkudkoli a nulová zátěž při zavření:** skleněný Správce úloh otevřete z karet CPU/RAM/GPU nebo vyhledáním „Správce úloh“ ve Startu; po zavření okamžitě uvolní paměť i CPU.

## 18.49.0
- **Nový plovoucí widget Grafika (GPU):** zobrazuje živé vytížení grafické karty s grafem na liště a po kliknutí detailní kartu s názvem GPU, zaplněním video paměti (VRAM), aktivními enginy (3D, video dekódování/kódování) a žebříčkem aplikací s největším využitím grafiky (lze kdykoli zapnout/vypnout v Nastavení).
- **Skleněný lesk Sheen reagující na kurzor:** všechny ostrovy a panely mají nově jemný světelný odlesk na horní i spodní hraně, diskrétní světlo plynule sledující kurzor po skle a jemný šikmý odlesk při otevření panelu.
- **Rychlé otevření Správce úloh a čistší stíny:** stín pod lištou a panely už neztmavuje samotné průhledné sklo a z karet CPU, RAM i GPU lze jedním kliknutím otevřít Správce úloh.

## 18.48.0
- **Chytřejší vyhledávání ve Startu bez nutnosti psát háčky a čárky:** Start nově najde aplikace i podle zkratek (`vsc` → Visual Studio Code), překlepů (`dscrd` → Discord) nebo bez diakritiky (`nastaveni` → Nastavení) a přesnou shodu vždy řadí nahoru.
- **Rychlé webové zkratky a hledání souborů přímo ve Startu:** napište `yt`, `gh`, `wiki`, `maps`, `so` nebo `crates` následované dotazem pro okamžité otevření vyhledávání, a Start nově vyhledává i nejnovější soubory z Plochy, Stažených souborů a Dokumentů.
- **Upozornění na blížící se událost z kalendáře vedle hodin:** 30 minut před naplánovanou událostí z kalendáře v Home se vedle hodin objeví kompaktní pilulka s odpočtem minut.
- **Nižší spotřeba paměti po spuštění:** po dokončení počátečního načtení na pozadí aplikace šetrně uvolní nepotřebnou pracovní paměť.

## 18.47.0
- **Opraveno občasné zamrzání a sekání lišty i panelů:** odstraněno zbytečné zahlcování Windows animací při pohybu myší nad otevřenými panely a náhledy.
- **Okamžité otevírání Rychlých nastavení a plynulý posuvník jasu:** čtení i změna jasu monitoru nově probíhají na pozadí bez blokování rozhraní a seznam Bluetooth zařízení se neptá systému při každém otevření.
- **Klidnější běh na pozadí:** omezeno zbytečně časté spouštění pomocných nástrojů pro načítání AI limitů z 90 s na 5 minut (tlačítko ručního obnovení funguje okamžitě).

## 18.46.0
- **Chytrá pilulka pro jednorázové 2FA kódy přímo na liště:** po zkopírování zprávy s ověřovacím kódem se vedle hodin zobrazí kompaktní pilulka s odděleným kódem (např. `482 913`) — jedním kliknutím zkopírujete čistá čísla bez okolního textu.
- **Spouštění časovače a Soustředění přímo ze Start vyhledávání:** stačí do Startu napsat např. `timer 10`, `časovač 5` nebo `focus 25` a Enterem hned spustíte odpočet na liště.
- **Obal alba v náhledu minimalizovaného přehrávače a 5pruhový hudební ekvalizér:** po najetí myší na minimalizovaný hudební přehrávač se místo prázdné ikony zobrazí barevná karta s obalem alba a hudební pilulka na liště nově ukazuje 5pruhový ekvalizér v barvě alba.
- **Pohodlnější ztlumení v Rychlých nastaveních:** kliknutím přímo na ikonu reproduktoru v posuvníku hlasitosti zvuk hned ztlumíte nebo zapnete bez stažení hlasitosti na nulu.

## 18.45.0
- **Svižnější pružinové animace, světelný efekt kliknutí a jemné zvětšování ikon:** všechna otevírání, zavírání i stisky ostrovů mají nově rychlou přirozenou pružinu, kliknutí šíří jemný světelný kruh a připnuté ikony na liště pod kurzorem plynule povyrostou a při spuštění poskočí.
- **Živá hudební pilulka v barvě alba a ikony aplikací v Času u obrazovky:** při přehrávání hudby se vedle hodin zobrazí kompaktní pilulka tónovaná podle přebalu alba s ovládáním pravým klikem a widget Čas u obrazovky ukazuje přímo 3 ikony nejpoužívanějších aplikací dne.
- **Vyhledávání Steam her, Nastavení Windows a rychlé menu Napájení:** ve Startu jedním stiskem spustíte Steam hry i hlavní sekce Nastavení Windows a pravý klik na logo Start otevře rovnou volby napájení.
- **Posuvník jasu monitoru a chytřejší Schránka:** v Rychlých nastaveních se na podporovaných monitorech nad hlasitostí automaticky objeví velký posuvník jasu a uložené barvy či odkazy v Schránce mají vlastní náhled.

## 18.44.0
- **Plynulé klouzání aktivního zvýraznění po liště:** při přepínání mezi otevřenými okny se podsvícená pilulka i spodní barevný proužek plynule přesunou z předchozího okna na nové.
- **Pružinové vynoření živých náhledů oken a popisků:** živý náhled okna i plovoucí ukazatel hlasitosti a popisky ikon se nyní otevírají plynulou GPU animací.
- **Plynulé posuvné přechody uvnitř panelů a při přetahování widgetů:** přepínání podstránek v Rychlých nastaveních (Zvuk, Wi-Fi, Bluetooth, Tray), záložek v Home i přehazování pořadí widgetů má jemný posuvný efekt.
- **Kaskádové vyjetí lišty zdola:** při spuštění i po návratu z videa nebo hry na celou obrazovku všechny skleněné ostrovy plynule vyjedou od spodního okraje.

## 18.43.0
- **Indikátor připnutých oken a hrající hudby přímo na liště:** okna připnutá „Vždy navrchu“ mají na svém tlačítku jemnou značku špendlíku a při přehrávání hudby či videa se vedle hodin zobrazuje drobný barevný ekvalizér.
- **Okamžité ztlumení zvuku středním kliknutím na pravou lištu:** kliknutím kolečkem myši na pravou část lišty zvuk hned ztlumíte nebo zapnete s jemným skleněným potvrzením.
- **Skutečný název připojeného Bluetooth zařízení na kartě v Rychlých nastaveních:** dlaždice Bluetooth ukazuje přímo název připojených sluchátek či zařízení (nebo počet spárovaných).
- **Oprava zbytečného načítání ikon oken na pozadí:** okna bez vlastní ikony si nově správně pamatují náhradní ikonu v paměti místo jejího opakovaného načítání z disku.

## 18.42.0
- **Oznámení a zvuk po doběhnutí časovače / Soustředění:** po vypršení časovače nebo režimu Soustředění se nyní nad hodinami zobrazí skleněné upozornění s jemným zvukovým signálem (v režimu Nerušit zůstane potichu) a dlaždice Soustředění se automaticky vypne.
- **Odstranění duplicitních aplikací ve Startu:** aplikace, které byly ve Windows evidovány vícekrát, se ve Start menu a vyhledávání nyní zobrazují čistě jen jednou.
- **Opraveno přepínání zvuku u hudebního vizualizéru a delší položky ve Schránce:** ekvalizér v Home panelu se při přepnutí mezi sluchátky a reproduktory sám přepojí na aktivní výstup a Schránka nově bez problémů ukládá i dlouhé odkazy či příkazy (až 1 024 znaků).
- **Spolehlivější přetahování ostrovů a `Ctrl+V` / `Ctrl+Backspace` i v editoru AI limitů:** přerušení přetahování oknem jiného programu už nikdy nezanechá zaseknuté tlačítko nebo posuvník.

## 18.41.0
- **Opraveno ruční obnovení počasí:** tlačítko obnovení v panelu Počasí nyní skutečně okamžitě načte čerstvou předpověď místo čekání na další automatický interval.
- **Spolehlivější ukazatel hlasitosti kolečkem a indikátor režimu Nerušit:** skleněný ukazatel hlasitosti při scrollování kolečkem nad lištou už nezmizí při drobném pohybu myši; zapnutý režim Nerušit potlačí vyskakovací popisky a zobrazí drobnou ikonku na liště.
- **Kompaktní okno Start při výpočtech a podpora `Ctrl+V` / `Ctrl+Backspace`:** při zadání výpočtu, převodu jednotek nebo barvy má okno Start přesně padnoucí velikost bez zbytečného prázdného místa, a ve vyhledávání i v Home panelu funguje vkládání ze schránky (`Ctrl+V`) i rychlé smazání (`Ctrl+Backspace`).
- **Oprava obnovení widgetů při změně rozlišení a plynulejší Start menu:** všechny widgety se po změně rozlišení monitoru nebo návratu ze hry správně překreslí a scrollování seznamu aplikací ve Startu už zbytečně nekopíruje data v paměti.

## 18.40.0
- **Převodník jednotek a webové vyhledávání ve Startu:** napište např. `1024 mb to gb`, `32 f to c`, `100 km to mi`, `2560x1440` nebo webovou adresu (`github.com`) a Start okamžitě nabídne výsledek ke zkopírování či otevření v prohlížeči.
- **Okamžité přepínání motivu skla přímo v Rychlých nastaveních:** ve spodní liště Rychlých nastavení přibylo 5 barevných teček (Auto, Fialová, Tyrkysová, Jantarová, Světlé) pro změnu barvy celé lišty jedním kliknutím bez otevírání aplikace.
- **Pohodlnější práce s okny a připnutými ikonami:** v pravém kliku na otevřené okno lze nově otevřít umístění souboru, pravý klik na připnutou ikonu na liště ji spustí jako správce a střední klik na živý náhled okno zavře.
- **Další snížení systémových volání na pozadí:** detekce celé obrazovky už zbytečně neotevírá procesy oken, která nezabírají celou obrazovku, a kontrola skryté systémové lišty probíhá úsporněji.

## 18.39.0
- **Kalkulačka a náhled barev přímo ve Start vyhledávání:** napište výpočet (např. `2560/16` nebo `50% * 360`) či barvu (`#9B8CFF`) a výsledek se okamžitě zobrazí s možností zkopírování jedním stiskem Enteru nebo kliknutím.
- **Spárovaná Bluetooth zařízení v Rychlých nastaveních:** šipka u karty Bluetooth nově otevře přehled připojených a spárovaných zařízení.
- **„Vždy navrchu“ a „Nové okno“ v pravém kliku na liště + ukazatel hlasitosti kolečkem:** každé okno na liště lze připnout nad ostatní nebo spustit v novém okně; otáčením kolečka myši nad pravou částí lišty se nyní zobrazuje jemný skleněný ukazatel aktuální hlasitosti, a dlaždice Soustředění přímo spouští 25minutový časovač.
- **Ještě úspornější chod na pozadí:** lišta nově vynechává měření sítě a disků u skrytých widgetů a nekopíruje tray ikony, když se nic nemění.

## 18.38.0
- **Nový widget Čas u obrazovky:** zobrazuje váš aktivní čas u počítače (automaticky přeskakuje nečinnost) s denním přepínáním, týdenním grafem a přehledem nejpoužívanějších aplikací za posledních 30 dní — vše čistě lokálně v počítači, lze samostatně skrýt v nastavení.
- **Hladší grafy s barevným přechodem:** živý graf procesoru i sítě má plynulou zakřivenou linii s jemným barevným podsvícením ve stylu Smooth.
- **Přehled okolních Wi-Fi sítí a stav baterie v Rychlých nastaveních:** kliknutím na šipku u Wi-Fi zobrazíte okolní sítě se silou signálu, a na noteboocích karta Napájení automaticky ukazuje stav a nabíjení baterie.
- **Další snížení spotřeby paměti a práce na pozadí:** optimalizované čtení zvuku a sítě, méně přednačtených ikon při startu a uvolnění nepotřebné startovní paměti po spuštění lišty.

## 18.37.0
- **Okamžité a stabilní zobrazení tray přehledu při najetí na ikonu:** přehled Glass Optimizeru (i dalších aplikací) se nyní otevře hned po najetí na jakoukoliv část ikony bez nutnosti hledat přesné místo a neproblikává.
- **Nový widget živé rychlosti sítě (`↓ / ↑`) a vlastní zadávání časovače v Home:** na lištu přibyl přetahovatelný ostrov aktuální rychlosti stahování a odesílání s přehledem relace (lze samostatně skrýt v nastavení) a v Home panelu lze z klávesnice zadat libovolný časovač (např. `10m`, `1h 30`, `90s`).
- **Hloubková optimalizace spotřeby procesoru a paměti Smooth lišty:** každý ostrov se překresluje jen při skutečné změně svých dat, zavřené panely uvolňují grafickou paměť, vlákna na pozadí spí bez zbytečného probouzení a výrazně klesla klidová zátěž procesoru i RAM.

## 18.36.0
- **Opraveno zobrazování vyskakovacího přehledu po najetí na tray ikonu:** při najetí myší na ikonu Glass Optimizeru (i dalších aplikací) v tray nabídce nebo připnutou na liště se nyní spolehlivě otevře její detailní přehled přímo nad ikonou.
- **Tray přehled Glass Optimizeru přepracován do stylu Smooth:** karta s teplotou a ventilátory má hluboké obsidiánově černé pozadí, měkké 16px zaoblení karet, jemný skleněný lem a stejné moderní písmo jako zbytek Smooth lišty.
- **Sytě černé sklo místo šedého nádechu:** tmavé sklo na celé liště i v panelech je nyní laděné čistě do černa bez šedého závoje (výchozí sytost 62 %, posuvník průhlednosti v nastavení funguje dál).

## 18.35.0
- **Ostřejší a výraznější písmo na Smooth liště i v panelech:** zvýšen kontrast vykreslování na průhledném skle, posílena čitelnost běžného i aktivního textu a pro větší nadpisy a hodiny se automaticky používá optická varianta `Segoe UI Variable Display`.
- **Výběr písma přímo v nastavení aplikace:** v sekci **Smooth lišta** přibyl okamžitý přepínač písma (**Smooth (Segoe Variable)**, **Segoe UI**, **Bahnschrift**, **Verdana**, **Consolas**) bez nutnosti restartu.

## 18.34.0
- **Automatické skrytí lišty, widgetů i tray ikon při videu a hrách na celou obrazovku:** při přepnutí Netflixu, YouTube nebo her na celou obrazovku celá plovoucí lišta okamžitě zmizí a po návratu z celé obrazovky se hned vrátí zpět.
- **Skutečné ovládání médií v Home panelu s obalem alba a živým ekvalizérem:** panel médií nyní zobrazuje reálný název skladby, interpreta, zaoblený obal alba s ladícím barevným podsvícením, klikací posuvník času, přepínání mezi více přehrávači a živý 5pásmový hudební vizualizér při přehrávání.
- **Ovládání přehrávání přímo v náhledu okna na liště:** po najetí myší na otevřený přehrávač (např. Spotify, prohlížeč s videem nebo Netflix) lze přehrávání pozastavit či přeskočit přímo z plovoucího náhledu.
- **Skrývání jednotlivých widgetů v nastavení + automatické zobrazení AI widgetu:** v sekci Smooth lišty lze kromě hlavního vypínače samostatně zapínat či skrývat každý widget zvlášť (**Procesor**, **Paměť**, **AI limity**, **Disky**) — skryté ostrovy okamžitě zmizí a uvolní místo pro lištu aplikací. Widget **AI limity** se navíc zobrazí pouze tehdy, pokud je v počítači nalezen podporovaný vývojářský AI nástroj.

## 18.33.0
- **Směšovač hlasitosti a přepínání výstupu zvuku v Rychlých nastaveních:** přímo vedle posuvníku hlasitosti přibylo rozbalovací tlačítko pro hlasitost a ztlumení jednotlivých aplikací, a na kartě Zvuk lze jedním kliknutím přepínat sluchátka i reproduktory.
- **Živé náhledy oken při najetí myší na lištu:** najetím na otevřené okno na liště se nad ním zobrazí živý skleněný náhled obsahu okna s rychlým zavřením křížkem.
- **Připínání ikon na pozadí přímo na lištu a indikátor mikrofonu i kamery:** v Rychlých nastaveních lze vybrat, které ikony z oznamovací oblasti mají být vidět přímo vedle hodin, a lišta zobrazuje i aktivní mikrofon nebo webkameru včetně názvu aplikace.
- **Události v kalendáři, připínání ve Schránce a zřetelné prstence AI limitů:** pod kalendářem v Home panelu lze rychle přidávat a mazat denní události s tečkami u dní, položky ve Schránce jdou připnout proti smazání, ve Startu funguje spuštění jako správce (`Ctrl+Enter`) a kroužky AI limitů na liště jsou jasně čitelné.

## 18.32.0
- **Plynulé 60–120 FPS Start menu a nulové záseky celé Smooth lišty:** načítání ikon Start menu, připnutých aplikací, tapety i AI limitů běží plně na pozadí, vykreslování nově kešuje bitmapy a štětce bez zbytečných alokací, lišta okamžitě reaguje na pohyb myši i kolečko a Start menu má plynulý hladký scroll.
- **Opravdová průhlednost rozmazaného skla + živý posuvník sytosti:** výchozí sklo na liště i v panelech je nyní výrazně průhlednější (~38 % místo ~77 %) se živějším rozmazáním pozadí a v sekci **Glass Taskbar** přibyl posuvník **Sytost skla (průhlednost)** (`15–95 %`).

## 18.31.0
- **Původní rozvržení lišty se Smooth vzhledem skla:** aplikace zůstávají ukotvené vlevo a widgety s hodinami a ikonami vpravo přesně tak, jak jste zvyklí — při zachování nového hlubokého kouřového skla, čistého aktivního okna i tenkých AI prstenců.

## 18.30.0
- **Věrný vzhled Smooth lišty přesně podle vzoru:** ostrovy jsou nyní seskupené dole uprostřed s plovoucím odstupem od spodního okraje, bez prázdné mezery mezi levou a pravou stranou (při zachování celých názvů u všech otevřených oken i přetahování widgetů a ikon).
- **Hluboké kouřové sklo s jemným bílým lemem a stínem:** odstraněn vybledlý šedofialový přechod i výrazné rámečky aktivního okna — aktivní okno zvýrazňuje čistá akcentní čárka dole a jemný podklad.
- **Elegantní kroužky AI limitů a čistší lišta u hodin:** prstence AI ukazují zbývající kapacitu stejně jako ve Smooth (místo plného červeného terče) a skryté ikony `+` už nemají rušivé tmavé kolečko.

## 18.29.0
- **Skutečné živé AI limity přímo z oficiálních účtů bez nutnosti cokoliv nastavovat:** widget AI limitů nyní na pozadí automaticky načítá skutečná procenta čerpání i přesné časy resetu pro **Google Antigravity** (Gemini i Claude + GPT, 5h i týdenní kvóta) a **OpenCode Go** (5h, týdenní i měsíční limit), plus lokální Codex, Claude a T3 Code.
- **Okamžité obnovení a přehlednější karty:** živá data jsou označena štítkem `LIVE`, tlačítko obnovení v horní liště okamžitě spustí nové načtení a do panelu se pohodlně vejdou všechny aktivní limity najednou.

## 18.28.0
- **AI limity se zjišťují samy:** OpenCode Go (utracené dolary za 5 hodin a týden, ve výchozím nastavení odvozené z \$30 měsíčně — jedním klikem na `$/m` se dá změnit) a Google Antigravity se načítají automaticky z toho, co aplikace ukládají na tomto PC; Codex, Claude a T3 Code také. Nic se neposílá na internet.
- **Nabídka přidání limitu ukazuje jen služby podle nainstalovaných aplikací** a přidá se jedním kliknutím; opravená tlačítka v panelu AI limitů (obnovit, přidat, psaní vlastního názvu s Enter).
- **Hustší a čitelnější sklo na liště:** lišta už není skoro průhledná, má výraznější okraj a jemný světelný přechod nahoře, takže na tmavé tapetě nepůsobí prázdně.

## 18.27.0
- **Vlastní správa AI limitů přímo v panelu:** jedním kliknutím si nyní přidáš limity pro **OpenCode Go, ChatGPT, Google Antigravity, Claude, Codex, Gemini, Cursor** i libovolnou další službu vlastním názvem, zvolíš resetovací cyklus (`3 h` / `5 h` / `24 h` / `7 d` / `30 d`), kliknutím na pruh nebo tlačítky `-5/+5/↺` upravíš čerpání a první 3 limity se živě zobrazují v soustředných prstencích na liště.
- **Přetahování a přizpůsobení pořadí v tray liště i u widgetů:** každou položku v pravé liště (počasí, síť, hlasitost, skryté ikony `+`, hodiny i tlačítko plochy) i samostatné widget ostrovy (CPU, RAM, AI, Disk) lze chytit myší a libovolně přesunout doleva či doprava; pořadí se automaticky ukládá a v Rychlých nastaveních přibylo tlačítko pro návrat na výchozí rozložení.

## 18.26.0
- **4 samostatné skleněné ostrovy pro widgety přesně jako ve Smooth:** procesor se živým grafem, paměť RAM s prstencem a ikonou uvnitř, kulatý widget AI limitů se 3 soustřednými prstenci (čte lokální data Codex/Claude) a disk s volným místem — každý ostrov se při najetí myší plynule nadzdvihne, plynule animuje změny a po kliknutí otevře detailní kartu s top procesy nebo přehledem limitů.
- **Štíhlejší lišta a lépe usazené písmo bez zbytečných mezer:** velikost písma, ikon i prstenců se nyní proporčně přizpůsobuje výšce lišty (nově od 28 px), písmo na průhledném skle je ostřejší s tabulárními číslicemi a zmizela přebytečná prázdná místa nad textem, pod ním i kolem krátkých názvů oken.

## 18.25.0
- **100 % spolehlivé animace oken po kliku na Smooth liště:** minimalizace, obnova i zavření okna z lišty nyní vždy plynule spustí animaci i po delší době nebo rychlém pohybu myší.
- **Kompaktnější lišta a nové systémové ostrovy podle Smooth:** zúženy zbytečné okraje lišty i pravého panelu u hodin (plné názvy otevřených oken zůstávají zachovány), přibyl živý ostrov se sparkline grafem procesoru, prstencem paměti RAM, volným místem disků a detailními kartami po kliknutí.
- **Živé nastavení velikosti a stylu + odstranění starého taskbaru:** starý taskbar s injekcí do Průzkumníka byl kompletně odstraněn; všechny posuvníky (velikost lišty, mezera, zaoblení, lem, motiv podle tapety i zapnutí widgetů) nyní živě ovládají přímo Smooth lištu.
- **Nové ovládání na liště i v panelech:** přidáno přetahování pořadí otevřených oken myší, zavření prostředním klikem, pravoklikové menu okna, tlačítko Zobrazit plochu vpravo, nabídka napájení (Spánek / Restart / Vypnout), kapátko barvy v Rychlých nastaveních a třetí záložka Oznámení v Home panelu.

## 18.24.0
- **Pevné pořadí oken na Smooth liště:** kliknutí na libovolné okno už ho neposouvá na začátek lišty — všechna otevřená okna zůstávají na svém místě a nová se přidávají na konec.
- **Spolehlivé plynulé animace oken (FluidWin) se Smooth lištou:** minimalizace i obnovování oken kliknutím přímo na Smooth liště nyní vždy zachytí čerstvý snímek okna a plynule spustí Genie animaci bez ohledu na dobu nečinnosti.
- **Nový Smooth Home panel po kliknutí na hodiny a automatická barva z tapety:** kliknutí na datum a čas otevře skleněný Home panel s ovládáním médií, Focus časovačem s kruhovým odpočtem, rychlými úkoly, historií schránky a českým kalendářem; motiv Klasické se navíc dokáže automaticky sladit s barvou vaší tapety.

## 18.23.0
- **Skutečné průhledné rozmazané sklo na Smooth liště i v panelech:** zapnut živý systémový blur pod všemi plovoucími ostrovy a okny nabídky Start, Rychlých nastavení i Počasí, takže barvy plochy i oken za sklem přirozeně prosvítají.
- **Okna už nelezou do lišty ani k ikonám u hodin:** Smooth lišta si nově správně rezervuje prostor na spodním okraji obrazovky a při změně šířky pravého panelu automaticky zkracuje šířku tlačítek, aby se ostrovy nikdy nepřekrývaly.
- **Připnuté programy jako kompaktní ikony a plynulejší animace:** připnuté programy na liště zobrazují čistou ikonu s jemným popiskem při najetí myší, zatímco otevřená okna si vždy zachovávají svůj celý název; přidány pružné animace otevírání, zavírání i stisku a výrazně nižší zátěž procesoru při pohybu myši.

## 18.22.0
- **Nová nabídka Start přesně ve stylu Smooth:** široký skleněný panel s 6sloupcovou mřížkou velkých ikon pro Připnuté i Všechny aplikace, plynulým posouváním kolečkem myši, čistými nedávnými soubory a dvousloupcovým vyhledáváním s kartou detailu aplikace.
- **Přepracovaná Rychlá nastavení:** 2×2 široké karty s kulatými odznaky a popisky, silný kapslový posuvník hlasitosti, 8 rychlých dlaždic (včetně živého přepínání Tmavý / Světlý motiv) a 8sloupcová mřížka skrytých ikon na pozadí.
- **Rozšířený panel Počasí a jemnější skleněné pilulky:** doplněna hodinová předpověď s pravděpodobností srážek a barevné teplotní pruhy u 5denní předpovědi, plovoucí lišta má plně zakulacené kapsle a jemnější stín s prostupující tapetou.

## 18.21.0
- **Opraveno mizení Smooth lišty při najetí myší:** odstraněna chyba, která mohla při pohybu kurzoru nad plovoucí lištou ukončit její vykreslování a nechat ji zmizet.
- **Okamžité zobrazení počasí na liště:** jakmile se na pozadí stáhne aktuální počasí, ikona a teplota se na pravém ostrově zobrazí ihned bez čekání.
- **Čistší spolupráce s ostatními efekty hlavního panelu:** ostatní moduly hlavního panelu už nezasahují do skrytého zachytávače ikon Smooth lišty.

## 18.20.0
- **Smooth lišta se skutečným rozmazaným sklem, připnutými programy a počasím:** plovoucí lišta nyní vykresluje pravé rozmazané sklo s jemným stínem a ostrým písmem přesně podle návrhu, zobrazuje vaše připnuté programy z hlavního panelu, živé počasí s předpovědí, indikátor mikrofonu, síť, funkční posuvník hlasitosti i skutečné skryté ikony na pozadí.
- **Chytřejší nabídka Start a plynulé otevírání panelů:** nabídka Start zobrazuje skutečné ikony vašich připnutých a nedávných aplikací a umožňuje v nich rovnou psaním vyhledávat; všechny plovoucí panely se plynule vysouvají a zavírají kliknutím mimo.
- **Opravené animace oken při zapnuté Smooth liště:** minimalizace a obnovování oken (Genie) i ostatní efekty oken nyní fungují spolehlivě i se Smooth lištou a okna dolétají přesně do svého tlačítka na liště.

## 18.19.0
- **Nová plovoucí Smooth lišta:** přímo v kartě Glass Taskbar přibyl přepínač pro plovoucí skleněné ostrovy přesně podle návrhu — 4-bodová ikona Start (mění barvu podle motivu a při otevření se otočí o 90°), vlastní Start menu, Rychlá nastavení, jednořádkové hodiny a plné názvy u všech ikon otevřených oken. Při vypnutí se okamžitě vrátí původní hlavní panel Windows.

## 18.18.0
- **Nové motivy Glass Taskbaru ve stylu Smooth:** přímo v nastavení Glass Taskbaru lze živě přepínat mezi 5 vzhledy skla — Klasické, Fialová, Tyrkysová, Jantarová a Světlé sklo. Mění se odstín pilulek, světelného lemu i dlaždice Start bez nutnosti restartu Průzkumníka, přičemž plné názvy u ikon na hlavním panelu zůstávají vždy zachovány.

## 18.17.0
- **Odstraněna funkce Snap a výběr rozložení:** přepínač i celá logika přichytávání oken a nabídky rozložení byly kompletně odstraněny z aplikace i ze služby na pozadí. Ostatní efekty oken (otevírání, zavírání, genie, zoom, gelatina, přepínání virtuálních ploch a Vždy navrchu) zůstávají zachovány.

## 18.16.0
- **Spolehlivé načítání sekcí na první kliknutí v levém menu:** opravena chyba při přepínání mezi sekcemi (zejména mezi Systémovými tweaky a Power Planem), která mohla zobrazit prázdnou stránku, a doplněna pojistka proti pohlcení kliknutí myší při posouvání levého menu.
- **Okamžité zobrazení sekce Gaming:** přepnutí do nové sekce Gaming nyní vykreslí přepínače ihned bez čekání na čtení stavu na pozadí.

## 18.15.0
- **Nová samostatná sekce Gaming v levém menu:** všechna herní nastavení jsou nyní přehledně na jednom místě s vlastní ikonou gamepadu a okamžitým zapínáním a vypínáním bez nutnosti restartu.
- **Plné ovládání automatického herního režimu:** každý ze 4 prvků herního režimu (přibrzdění procesoru na pozadí, uvolnění paměti RAM, snížení priority SSD/disku a pozastavení animací oken během hry) i hlavní vypínač lze nyní libovolně zapnout nebo vypnout přímo v aplikaci.
- **Všechny Windows herní volby pohromadě:** v sekci Gaming najdete také Windows Herní režim (Game Mode), vypnutí Game DVR a App Capture, tichý Game Bar i vypnutí nechtěného otevírání Game Baru tlačítkem na ovladači.

## 18.14.0
- **Kompletní odstranění neúčinných, škodlivých a zdvojených voleb:** z aplikace zmizelo 7 přebytečných nastavení — vypínání úsporného plánování procesů Windows 11, periodická záloha registru zbytečně zatěžující SSD, pevně nastavená modrá barva neaktivních oken, relikt složky 3D objekty z Windows 10 a trojice duplicitních přepínačů (razítka NTFS, sběr psaní a promo lišta Průzkumníka).
- **Chytřejší AI optimalizace bez falešných pokusů na pozadí:** AI už nespouští zbytečné testy na zastavených starých ovladačích ani na nenaplánovaných úlohách bez budoucího běhu, u služeb předem kontroluje jejich skutečnou spotřebu paměti a procesoru a po opakovaných neúspěšných pokusech položku spolehlivě vyřadí.
- **Úspornější služba na pozadí s o 93 % méně dotazy na napájení Windows:** adaptivní řízení napájení si nově pamatuje aktuální schéma a nastavení mezi pravidelnými 30sekundovými kontrolami místo opakovaného dotazování při každém taktu.

## 18.13.0
- **Odstraněna nefunkční a zastaralá nastavení pro Windows 11:** z katalogu zmizely zastaralé volby bez reálného účinku na Windows 11 (starý limit mezipaměti ikon a nefunkční přepínač ikon u hodin z Windows 10, kde už máme funkční verzi pro Windows 11).
- **Bezpečnější a úspornější Doporučený profil pro SSD i hry:** výchozí doporučení už zbytečně nezapíná periodické ukládání kopií registru na SSD (výchozí Windows 11 šetří zápisy), nemění kosmetickou barvu neaktivních oken a nezdvojuje nastavení sběru psaní; vypnutí úsporného plánování procesů je nově označeno jako pokročilé s varováním, že oslabuje herní režim.
- **Chytřejší AI na pozadí bez zbytečných pokusů:** automatická AI už nezkouší vypínat drobné diagnostické služby Windows, které zabírají jen minimum paměti a u kterých nemohla přinést měřitelný zisk.

## 18.12.0
- **Čistý herní režim jen s ověřeným přínosem:** na základě přímého měření na Windows 11 byl odstraněn externí zásah do systémového časovače z pozadí, který ostatním hrám nepomáhal a mohl zvyšovat kolísání odezvy; v herním režimu zůstávají jen prokazatelně přínosné úpravy procesoru, paměti RAM a přístupu na SSD.

## 18.11.0
- **Až 3,4× rychlejší čištění cache herních launcherů, shaderů a Temp souborů:** mazání dočasných souborů i mezipamětí Steamu, Epic Games, Battle.net, Discordu a grafických shaderů nově běží vícevláknově a jedním průchodem, takže dokončí velký úklid ve zlomku původního času.
- **Více než 3× rychlejší komprese a dekomprese složek a her:** úspora místa na disku pomocí NTFS komprese nově využívá více jader procesoru najednou, takže velké složky zpracuje téměř o 70 % rychleji.
- **Plynulejší hry díky přesnějšímu systémovému časovači v herním režimu:** při spuštění hry aplikace nově automaticky zpřesní systémový časovač Windows na 0,5 ms pro stabilnější snímkovou frekvenci a po ukončení hry ho okamžitě vrátí zpět, aby v klidu šetřil energii; zároveň přibrzdí i další pozadové procesy herních klientů a Windows 11.

## 18.10.0
- **Plný 4osý herní režim pro plynulejší hry bez záseků:** při spuštění hry aplikace nově kromě procesoru a paměti RAM sníží neaktivním prohlížečům, stahování (torrenty), cloudovým synchronizacím, indexování i aktualizacím také prioritu přístupu na disk a prioritu stránek v paměti; po ukončení hry nebo přepnutí do okna vše okamžitě vrátí zpět.
- **Ještě menší spotřeba paměti RAM na pozadí:** služba animací oken nově v klidu i při hraní automaticky uvolňuje dočasné snímací buffery a staré snímky aktivního okna, čímž dál výrazně snižuje trvalou spotřebu paměti.
- **Výrazně rychlejší vymazání protokolů událostí Windows:** čištění protokolů událostí nově zpracovává více kanálů souběžně místo po jednom, takže dokončí úklid ve zlomku původního času.

## 18.9.0
- **Skutečně nízká spotřeba RAM a grafické paměti při běžném používání PC:** opraveno zbytečné probouzení grafických animací při klikání do maximalizovaných oken, přepínání záložek v prohlížeči nebo přejetí myši přes roh okna; grafická paměť i vlákna se uvolňují už po 12–15 sekundách klidu.
- **Rychlejší probuzení animací bez zbytečné knihovny na pozadí:** grafické efekty oken jsou předem připravené, takže služba na pozadí nenačítá 4,5 MB systémový kompilátor a reaguje svižněji bez prvotního zaváhání.
- **Silnější automatický herní režim s uvolněním RAM:** při spuštění hry aplikace jednorázově a šetrně uvolní nepoužívanou operační paměť těžkých prohlížečů a pomocných procesů na pozadí (bez zavření jediné záložky) a přibrzdí i další pozadové procesy Windows 11, jako jsou Widgety, Copilot nebo Propojení s telefonem.
- **Nulová režie animací během hraní:** při aktivní hře se úplně přeskakuje pořizování náhledů oken i kontroly tlačítek v rozích obrazovky, aby nic nerušilo plynulost hry.

## 18.8.0
- **Výrazně nižší spotřeba paměti RAM a grafické paměti na pozadí:** služba animací oken uvolňuje grafickou paměť i snímky oken už po 30 sekundách klidu (místo 5 minut), hlídá přísný paměťový limit náhledů a používá úspornější grafický buffer.
- **Automatický herní režim pro plynulejší hry:** při spuštění hry aplikace okamžitě uvolní vlastní grafickou a operační paměť a po dobu hraní šetrně přibrzdí neaktivní prohlížeče, cloudové synchronizace, indexování a aktualizace na pozadí (bez ovlivnění zvuku, hlasové komunikace nebo nahrávání); po ukončení hry vše ihned vrátí zpět.
- **Chytřejší uvolňování paměti aplikace a šetření SSD:** po minimalizaci okna aplikace sama uvolní nepoužívanou paměť a automatický úklid s menší rotací logů udržuje diagnostické soubory pod 12 MB s minimem zápisů na disk.
- **Konec zbytečného opakování neúspěšných AI pokusů:** automatická optimalizace na pozadí dlouhodobě odkládá položky, které opakovaně nepřinesly měřitelný přínos.

## 18.7.0
- **Více než 2× rychlejší rozpoznání systému a úspornější čtení paměti:** načítání údajů o Windows a procesoru je **2,3× rychlejší**, kontrola nastavení paměti a stránkovacího souboru o **12–18 % rychlejší** a kontrola stavu NVIDIA telemetrie o **11 % rychlejší**.
- **Až 3× rychlejší kontrola zdraví systému a napájecích schémat s výrazně menší zátěží paměti:** dokončen přechod všech přehledů služeb, ovladačů, aplikací, naplánovaných úloh, událostí a logů na zpracování bez zbytečného kopírování dat (**−41 % až −100 % paměťových alokací**).
- **Šetrnější čtení nastavení na pozadí:** služba na pozadí i systémové kontroly otevírají systémová nastavení s minimálními oprávněními a menší režií při pravidelných kontrolách.

## 18.6.0
- **Až o 98 % méně zátěže paměti při čtení systému a procesů:** zpracování seznamů běžících procesů, hardwaru, ovladačů a služeb pracuje bez zbytečného kopírování dat, takže je až **2,4× rychlejší** a výrazně šetří paměť při průběžném sledování.
- **Mnohonásobně rychlejší profily napájení a rozpoznání hardwaru:** příprava profilů napájení je až **7,8× rychlejší**, detekce procesoru **2,5× rychlejší** a čtení informací o základní desce a pamětech RAM o **33 % rychlejší**.
- **Úspornější GPU animace a svižnější načítání nainstalovaných aplikací:** vykreslování animací oken má menší režii při každém snímku a načítání detailů nainstalovaných aplikací i schémat napájení je rychlejší.

## 18.5.0
- **2× rychlejší kontrola stavu systému a odpojených zařízení:** přehled zdraví služeb, ovladačů a hardwaru je **2× rychlejší**, vyhledávání odpojených USB/HID a dalších zařízení až o **27 % rychlejší** a kontrola napájení USB zařízení o **25 % rychlejší**.
- **Svižnější kontrola sítě, PowerShellu a aktualizací:** načítání vlastností síťového adaptéru, modulů PowerShellu, kontextového menu i chyb Windows Update je o **26–30 % rychlejší**.
- **Efektivnější GPU animace oken:** plynulé přibližování, zvětšování a přetahování oken potřebuje až **8× méně vykreslovacích volání grafické karty** a šetří výpočty při každém snímku.

## 18.4.0
- **Až 3× rychlejší přehled běžících procesů a služeb:** zjišťování nejvíce zatěžujících procesů je více než **3× rychlejší**, načítání automaticky spouštěných služeb téměř **2× rychlejší** a kompletní přehled služeb, ovladačů a zařízení je až o **30 % rychlejší**.
- **Plynulejší zachytávání oken při animacích:** opakované snímání oken ve Full HD je o více než **20 % rychlejší** s nižší zátěží paměti při minimalizaci, maximalizaci i přichytávání oken.
- **Okamžité vykreslování informačního okna u hodin:** plovoucí karta s teplotou procesoru a otáčkami ventilátorů se vykresluje **8× až 10× rychleji** při 100 % i 150 % měřítku obrazovky.

## 18.3.0
- **Plynulejší animace oken při minimalizaci a obnově:** vyhledání cílové ikony na hlavním panelu Windows 11 je téměř o **40 % rychlejší**, takže animace reagují svižněji.
- **Rychlejší analýza úložiště a čištění dočasných souborů:** počítání velikosti velkých složek je až o **31 % rychlejší** a náhled čištění dočasných souborů je rychlejší o více než **12 %**.
- **Svižnější kontrola nastavení Windows:** čtení systémových voleb, registru a událostí systému probíhá až o **38 % rychleji** s nižší spotřebou paměti.

## 18.2.0
- **Výrazně rychlejší načítání ovladačů a hardwarových zařízení:** seznam ovladačů se načítá více než dvakrát rychleji při prvním otevření a při dalším obnovení až **10× až 17× rychleji**.
- **Svižnější kontrola stavu systému:** rychlejší zjišťování přehledu služeb, ovladačů a připojených zařízení a nižší spotřeba paměti při průběžném sledování procesů na pozadí.

## 18.1.0
- **Rychlejší načítání služeb, ovladačů a procesů:** zrychleno zjišťování stavu služeb Windows téměř na polovinu času, svižnější čtení ovladačů, běžících procesů i vytížení grafické karty.
- **Nižší nároky na paměť na pozadí:** služba na pozadí pracuje úsporněji bez zbytečného kopírování dat v paměti.
- **Důkladnější úklid starých dat:** aplikace po spuštění automaticky vyčistí i zbývající staré záložní kopie stažených zdrojů a uvolní další místo na disku.

## 18.0.0
- **Přehlednější changelog pro lidi:** přehled novinek v aplikaci i na GitHubu je nově krátký a srozumitelný bez technického žargonu.
- **Doladěný Dark Glass vzhled a spolehlivé menu:** opraveno občasné nenačtení sekce po kliknutí v levém menu, sjednocené barevné motivy napříč aplikací a nové klávesové zkratky (`Ctrl+Tab`, `Alt+←/→`).
- **Nové bezpečné volby pro Windows 11 a AI:** přidáno 18 nových nastavení ze Sophia Script, Zoicware, Win11Debloat, WinUtil a Winhance (včetně volby „Paint bez AI“) a opravené stahování RemoveWindowsAI.
- **Nižší nároky a šetrnější k SSD:** méně zápisů na disk v klidu, nižší spotřeba paměti i procesoru a automatický úklid starých souborů.

## 17.585.0
- **Rychlejší načítání a plynulejší reakce:** aplikace spotřebovává méně paměti při kontrole stavu nastavení a při přepínání sekcí.
- **Automatický úklid starých dat:** po spuštění se automaticky vyčistí staré nepotřebné zálohy stažených zdrojů a uvolní se místo na disku.

## 17.584.0
- **Nižší nároky na pozadí:** služba na pozadí a AI optimalizace pracují s menší zátěží paměti i procesoru.
- **Plynulejší přepínání sekcí:** rychlejší vykreslování seznamů nastavení v sekcích Systém a Soukromí a čistší vzhled rozhraní.

## 17.583.0
- **7 nových voleb pro Windows 11:** přepínání na poslední aktivní okno z hlavního panelu, procenta baterie v liště (24H2+), skrytí seznamu „Všechny aplikace“ ve Startu, vypnutí Windows Spotlight na ploše, vypnutí rozmazání přihlášení, vždy viditelné posuvníky a zákaz automatického šifrování BitLocker.
- **Lepší přístupnost rozhraní:** doplněné popisky pro přepínače kontextového menu, karty kurzorů, efekty Lian Li a stavové notifikace.

## 17.582.0
- **Aktualizované nástroje proti AI ve Windows a nové volby:** opraveno stahování nástroje RemoveWindowsAI, přidána volba „Paint bez AI (moderní)“ a 11 nových bezpečných nastavení pro soukromí, AI funkce a Windows 11 (ze Sophia Script a Zoicware).
- **Spolehlivější kontroly novinek a ikona v liště:** šetrnější ověřování aktualizací na GitHubu bez zbytečných chyb při překročení limitu a okamžitá obnova ikony ventilátorů po restartu Průzkumníka.

## 17.581.0
- **Oprava ukládání nastavení a textů:** opravena chyba při aplikování vybraných systémových úprav s právy správce a vyčištěny překlepy v textech sekce Aktivita na pozadí.
- **Šetrnější k SSD a automatický úklid:** AI optimalizace zapisuje na disk v klidu výrazně méně často a po aktualizaci se automaticky mažou staré soubory skleněného hlavního panelu.

## 17.580.0
- **Méně zápisů na SSD v klidu:** optimalizace na pozadí ukládá průběžná data úsporněji a hromadně, čímž šetří disk.
- **Čistší a svižnější notifikace:** plynulejší vykreslování desktopových oznámení a sjednocené posuvníky pro vzhled hlavního panelu.

## 17.579.0
- **Spolehlivější načítání všech sekcí:** rozšířena ochrana proti prázdnému zobrazení na všechny zbývající stránky v levém menu.
- **Plynulejší animace a doladěný Dark Glass vzhled:** sjednocený tmavý skleněný styl posuvníků, lišt průběhu, kontextových nabídek a zavíracích tlačítek dialogů.

## 17.578.0
- **Oprava klikání v levém menu:** odstraněn problém, kdy se sekce po kliknutí občas nenačetla a bylo nutné kliknout znovu.

## 17.577.0
- **Jednotný Dark Glass vzhled v celé aplikaci:** doladěna textová pole, nápovědy, rozbalovací nabídky, záložky podsekcí, karty nastavení i výběr barevných motivů.

## 17.576.0
- **Doladěné barevné motivy a efekty:** všechny motivy (Dark Glass, Karmín, Aurora, Smaragd, Fialová) se jednotně propisují do levého menu, řádků nastavení i zvýraznění tlačítek.
- **Pohodlnější ovládání:** vylepšená lišta „Nevyřízené změny“, jednotný vzhled vyskakovacích oken a nové klávesové zkratky pro přepínání sekcí (`Ctrl+Tab` a `Alt+←/→`).

## 17.575.0
- **Stabilnější výška skleněného hlavního panelu:** pravá oblast s hodinami a ikonami drží vždy přesnou výšku hlavní lišty i po změně měřítka nebo velikosti panelu.
- **Rychlejší stahování kurzorů a opravy:** svižnější instalace balíčků kurzorů z internetu a drobné opravy stability v nástroji pro omezení telemetrie NVIDIA.

## 17.574.0
- **Všechny kurzory online z internetu:** instalátor je menší a v sekci Kurzory jsou dostupné všechny komunitní balíčky na jedno kliknutí bez omezení.

## 17.573.0
- **Rychlejší a lehčí jádro aplikace:** vybrané systémové funkce (zvuková vylepšení, síťová detekce a měření odezvy) byly převedeny do nativního kódu pro menší spotřebu paměti a rychlejší reakce.

## 17.572.0
- **NVIDIA Telemetry Reducer (NVTR):** do sekce Grafika přibyla možnost bezpečně omezit telemetrii NVIDIA ovladače jedním kliknutím, včetně plné zálohy a snadného vrácení zpět.

## 17.571.0
- **Oprava skleněného hlavního panelu:** vyřešen problém, kdy se pravá část lišty s hodinami občas zmenšila oproti hlavnímu panelu.

## 17.570.0
- **Rychlejší vypínání a nižší zátěž:** aplikace i služba na pozadí se ukončují okamžitě bez čekání, čtení teploty a vytížení grafické karty NVIDIA je úspornější a kontrola souborů rychlejší.

## 17.569.0
- **Plynulejší animace oken bez záseků:** vylepšeno vykreslování animací oken, odstraněno občasné zasekávání a zajištěna plynulost i při vyšší zátěži počítače.

## 17.568.0
- **Optimalizace výkonu:** snížena spotřeba procesoru a paměti při vykreslování okna v systémové liště a sledování běžících procesů.
  - **`SpankyhoOptimizer` C# (`src/SpankyhoOptimizer`):**
    - `App.Cli.Pipeline.Smokes.cs`: oprava úniku `Process` handlů v `RunProcessTimeoutSmokeAsync` / `RunProcessCancelSmokeAsync` přes `CountOtherOptimizerProcesses()` s `ProcessSnapshotCleanup.DisposeAll`.
    - `GpuNvapiUsageService.Phases.cs`: nulování `list` bufferu bez 512B heap alokace (`Marshal.WriteIntPtr`) a nulování `list`/`listBytes` po `Marshal.FreeHGlobal`.
    - `RustNativeCore.Probes.SystemProbes.cs`: `TryReadServiceRegistryString` používá `ArrayPool<char>.Shared` místo 64 KB `new char[32768]` alokace na každé volání.
    - `RustNativeCore` (`Probes.Phases`, `Probes.SystemProbes`, `ProcessSnapshots`, `ProcessSnapshots.Phases3`, `Probes.PowerTasks.*`): důsledné nulování ukazatelů a kapacity po `Marshal.FreeHGlobal`.

## 17.567.0
- **Rust 1.101.0 per-function optimalizace (`#[optimize(speed)]` / `#[optimize(size)]`):**
  - **`Spanky.RuntimeHost`:** 14× `#[optimize(speed)]` na hot-path funkcích animací/pixelů/sítě (`genio_gpu/mod.rs`: `griglia`, `disegna`, `carica_foto_in`, `allargata_maglia`; `renderer.rs`: `draw_motion_frame`, `jelly_integrate`, `jelly_meshes`; `surface.rs`: `sample_stats`, `crop_snapshot`; `snap_ui.rs`: `advance_preview`, `advance_picker`, `draw_preview`, `draw_picker`, `draw_proposals`) a 14× `#[optimize(size)]` na studených CLI/report/setup cestách (`adaptive_power/audit/{report,cli}.rs`, `adaptive_power/epp/tuner/report.rs`, `startup_registration.rs`, `background_update.rs`).
  - **`Spanky.NativeCore`:** 6× `#[optimize(speed)]` na hot scoring/sampling cestách (`ai_decision/{engine,phases}.rs`, `ai_candidates/accumulator.rs`, `adaptive_process_load/part1.rs`) a 2× `#[optimize(size)]` na studených formátovacích cestách (`modernizer_services.rs`, `bcd_store/part2.rs`).
  - Bez `#![feature(...)]`, `edition = "2021"`, `Cargo.lock` i FFI ABI zachovány; `RuntimeHost` 210/210, `NativeCore` 922/922, 0 varování.

## 17.566.0
- **Kompletní audit, opravy bugů a optimalizace napříč celou aplikací (`Spanky.RuntimeHost`, `Spanky.NativeCore`, `SpankyhoOptimizer`) + modernizace na Rust 1.101.0:**
  - **`Spanky.RuntimeHost` (bugfixy, alokace a Rust 1.101.0):**
    - `taskbar_glass.rs`: reset `applied_gaps`/`applied_radii`/`applied_borders` při vypnutí skla, zachování `attached=true` při aktivní výšce, okamžitá aplikace změny slideru výšky, kontrola délky cílového souboru před čtením DLL.
    - `background_update.rs`: `CancellationToken::sleep` místo 5s pollingu a 2s `thread::sleep`, zero-alloc `is_official_installer_url`, `saturating_add` u `MAX_RESPONSE_BYTES`.
    - `settings_watch.rs`: ošetření `WAIT_FAILED` z `WaitForSingleObject` (označení watcheru jako broken místo smyčky do deadline).
    - `ai_system_win32.rs`: `eq_ignore_ascii_case("svchost")` a přeskočení 64 KB bufferu + `ExpandEnvironmentStringsW`, pokud vstup neobsahuje `%`.
    - `fan_profile.rs`, `tray/core.rs`, `process_runner/stream.rs`: in-place normalizace bez deep clone, méně alokací `String` a odstranění zbytečného `POLL_INTERVAL` limitu.
    - Modernizace na Rust 1.101.0: `std::sync::LazyLock` / `const Mutex::new(None)`, overflow-safe `i32::midpoint`, `#[expect(clippy::too_many_arguments, reason = "...")]`.
  - **`Spanky.NativeCore` (FFI bezpečnost, přetečení a Rust 1.101.0):**
    - `ai_cpu_denied.rs`: přidána chybějící kontrola `!access_denied.is_aligned()` a nahrazení dočasného `Vec<i32>` za zero-alloc `self.denied.retain(...)`.
    - `ai_candidates/cache.rs`: `saturating_sub` místo `wrapping_sub` v `spanky_ui_page_cache_capacity`.
    - `ai_decision`, `ai_maintenance`, `ai_power`: fail-closed `checked_sub` místo nekontrolovaného odčítání `i64` časových razítek napříč FFI hranicí.
    - `scm_query`: odstranění per-row `state.to_string()` heap alokací pomocí `std::fmt::write`.
    - Modernizace na Rust 1.101.0: `std::sync::LazyLock` v 6 modulech (`dism_features`, `net_adapters/dns`, `wmi_events`, `nvml`, `shell_text`, `authenticode/api`).
  - **`SpankyhoOptimizer` C# (`src/SpankyhoOptimizer`):**
    - `RegistryBackupStore`: oprava úniku `RegistryKey` (`using (root)` na větvi `!value.Existed`).
    - `HardwareTelemetryBridgeService`: oprava úniku `Mutex` handle při timeoutu, zrušení nebo výjimce.
    - `ProcessRunner` a `GTweakMaintenanceService`: přidány `icacls.exe`/`takeown.exe` do `TrustedWindowsTools` a plné `System32` cesty pro `takeown.exe`, `icacls.exe`, `cmd.exe`.
    - `RustNativeCore.Probes.PowerTasks`: nahrazení `encoded.ToArray()` za `ArrayPool<byte>.Shared` (`try/finally`) a nulování ukazatelů (`rows = 0; names = 0`) po `Marshal.FreeHGlobal`.

## 17.565.0
- **Další optimalizace hot-paths v `window_animation` (`hook/mod.rs`, `surface.rs`, `genio_gpu/mod.rs`, `renderer.rs`):**
  - `reuse_aff_press_hit`: opakované `WM_NCHITTEST` dotazy na stejný klik (`pt`, `hwnd`, `<= 50 ms`) nově znovupoužívají už zjištěný `AffPress.hit` z `record_aff_press_hit`.
  - `capture_raw` a `crop_snapshot`: odstraněn redundantní vnitřní `GetDC(0)`/`ReleaseDC(0, dc)` při `BitBlt`; `crop_snapshot` přebírá `Vec<u32>` hodnotou a při plném rámu (`vr == wr`) vrací buffer bez kopie i alokace.
  - `genio_gpu`: odstraněna redundantní volání `ctx.Flush()` před `sc.Present(1, ...)`; `carica_foto_in` používá `clear`/`reserve`/`extend` bez zbytečného nulování scratch bufferu před přepisem pixelů.
  - `JellyGrid`: převod ze 4 heap `Vec<f64>` na inline pole `[f64; GEL_N]` a kešování koeficientů pružin (`rig`, `sm`, `colla`) podle `(w_px, h_px, u0, v0)`.
  - `play_job` / `play_jelly`: deduplikace `LatestJobOp::HiddenAlpha(alpha)` při nezměněném osmibitovém `alpha`.

## 17.564.0
- **Optimalizace paměti, eliminace per-frame alokací a oprava `photo_slot` v `genio_gpu/api.rs`:**
  - `genio_release_photo()` a `affianca_clear_photos()` nově skutečně uvolňují kapacitu scratch bufferů (`upload_scratch`, `jelly_scratch`, `photos`) místo ponechání ~14 MB v RAM až do `IDLE_TEARDOWN`.
  - Přidána `resolve_affianca_shape`, která kontroluje `img.ready()` (nevykreslí prázdné `Immagine::default()` mezery ani neplatné sloty).
  - `affianca_end()` používá stack buffer pro běžné framy (`<= 48` prvků, 0 heap alokací na frame) a při prázdném výsledku po filtraci volá `overlay.svuota()`, aby na obrazovce nezůstal předchozí frame.

## 17.563.0
- **Optimalizace a opravy 7 bugů ve FluidWin 1.6.3 / `window_animation` (`snap.rs`, `hook/affianca.rs`, `snap_ui.rs`):**
  - **15ms hook timer po timeoutu/zániku `arrival` (`hook/affianca.rs`):** při `!window_alive(hwnd)` nebo vypršení `1500 ms` se nastaví `keep = false`, takže `aff_proposals` nezůstane trvale aktivní na 66 Hz.
  - **Plynulý 120ms fade-out `proposals` (`snap_ui.rs`):** `advance_proposals_closing` drží `dirty = true; busy = true` do konce animace (místo 1s spánku vlákna na prvním framu).
  - **Cold init a D3D11 device-lost upload textur (`snap_ui.rs`):** textury `proposals` se nahrávají až po `ready == true` přes `upload_proposals_photos` a při `affianca_is_lost()` se `photos_uploaded` resetuje pro bezpečný re-upload.
  - **Rychlejší náhledy bez dvojího `PrintWindow` a bez zčernání WinUI/Acrylic (`hook/affianca.rs`):** `build_proposal_cards` preferuje čerstvou cache (`<30 s` + shoda rozměru ±8 px), pak rychlý `capture_photo_screen` a teprve jako fallback jednou `capture_photo_direct` (jen pokud `!prefers_screen_capture_only`).
  - **Zavření `aff_proposals` při startu dragu a bez duplicitního `PickerHide` (`hook/affianca.rs`):** `aff_drag_begin` volá `aff_proposals_dismiss("drag")`; `aff_cancel_visuals` posílá `PickerHide` nejvýše jednou.
  - **Ostré neroztažené texty a kontrast ve světlém motivu (`snap.rs`, `snap_ui.rs`):** `text_bitmap` bere `dark: bool` (bílá pro tmavý, `#161B26` pro světlý motiv), používá statickou konstantu `SEGOE_UI_WIDE` bez alokace a hlídá rozsah `1..=4096`; `draw_proposals` kreslí nadpis i vycentrované titulky bez horizontální deformace.

## 17.562.0
- **Oprava lagu systému z periodického foreground refreshe (`window_animation/surface.rs`, `mod.rs`, `hook/mod.rs`):**
  - `FOREGROUND_REFRESH_INTERVAL` a `HOOK_TIMER_FOREGROUND_REFRESH_MS` zvýšeny z `1 s` na `15 s`.
  - Přidána `capture_window_screen_checked` (pouze `BitBlt` ze screen DC s validací identity před i po, nikdy nepadá do `PrintWindow`) a `is_fullscreen_on_monitor`.
  - Periodický refresh (`CaptureKind::PeriodicForeground`) běží jen po skutečném uživatelském vstupu (`last_user_input_at > captured_at`), nikdy při nečinnosti ani ve fullscreenu, nepřepíná USER timer na `50 ms`, nevolá `disable_native_transitions`, a při `None` neprovádí 4× retry bouři.
  - V nečinnosti a ve fullscreenu se periodický hook timer úplně vypne (`kill_hook_timer`).

## 17.561.0
- **FluidWin 1.6.3 náhledy dokončeny – textové titulky karet a nadpis panelu nabídky (`window_animation/snap.rs`, `mod.rs`, `win32.rs`, `hook/affianca.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `snap_ui.rs`):**
  - `snap::window_title` čte titulek okna přes `GetWindowTextW` a `snap::text_bitmap` rasterizuje bílý text přes GDI `DrawTextW` (Segoe UI, ellipsis) do premultiplied BGRA s průhledností. `ProposalCard` nese bitmapu `title` a panel `heading` („Vyberte okno pro tento prostor“).
  - `genio_gpu` dostal `affianca_set_alpha_photo` / `affianca_alpha_photo` (textury se zachovanou alfou, shader `vivo`); `snap_ui` kreslí nadpis panelu, titulky pod náhledy a `proposal_slots` rezervuje horních 34 dp pro nadpis. Nabídka zbývajících buněk je tak vizuálně dorovnaná FluidWin 1.6.3 (náhledy včetně minimalizovaných oken + názvy oken).
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 203 passed / 1 ignored; `NO_TEMP_IN_SRC`; strict release gate, instalace ani GitHub release 17.561.0 zatím neproběhly.

## 17.560.0
- **FluidWin 1.6.3 doplnění (navazuje na 28. kolo) – layout picker při tažení, doplnění zbytku obrazovky a náhledy minimalizovaných oken (`window_animation/snap.rs`, `snap_ui.rs`, `mod.rs`, `hook/affianca.rs`, `hook/mod.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `win32.rs`):**
  - **Drag-time layout picker:** tažení okna na horní okraj a pobyt 250 ms otevře layout picker pod kurzorem (`AFF_DRAG picker_open`); najetí na buňku přepne preview na buňku (`AFF_DRAG layout=...`) a rozsvítí ji, opuštění picker zavře a release aplikuje vybranou buňku (`AFF_SNAP source=drag_layout`); rychlý release bez výběru maximalizuje jako dříve. `AffDrag` nese `drag_picker`, `drag_picker_hover` a `drag_cell`; Esc, fyzické tlačítko a zrušení dragu picker schovají.
  - **Fill remaining space:** po snapu do neplné zóny (`remaining_cells`) se po 420 ms nabídnou zbývající buňky stejného layoutu jako skleněný panel s mřížkou karet a náhledy oken (`proposal_slots`, `AFF_PROPOSALS show`). Klik na kartu vloží okno do další buňky (`AFF_PROPOSALS choose`) a nabídka pokračuje pro další volnou buňku; obsazené buňky se přeskočí, Esc/klik jinam/změna popředí/neplatné uspořádání nabídku zruší. Overlay dostal textury karet (`affianca_clear_photos`, `affianca_set_photo`, `affianca_photo`).
  - **Minimized previews:** minimalizovaná okna v nabídce používají poslední fotografii z cache `photos` (z naší genie minimalizace) a po kliknutí se obnoví a dorovnají snapem do buňky (`AFF_PROPOSALS choose minimized=true` → arrival). Karty zobrazují náhledy bez textových titulků.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 203 passed / 1 ignored; `NO_TEMP_IN_SRC`; strict release gate, instalace ani GitHub release 17.560.0 zatím neproběhly.

## 17.559.0
- **Audit animací (30. kolo) – snap_ui desktop invalidace bez falešného re-init/draw (`window_animation/snap_ui.rs`):**
  - Aktivní preview/picker větev po zjištění `!affianca_on_current_desktop()` vyčistí `preview`, `picker` a `shared_input.set_picker_y_off(0)`, případně vypne overlay, a ihned `continue` s `busy=false`, `begin_backoff=false`. V témže průchodu už neproběhne `affianca_init` ani `affianca_begin(below)` se starým offsetem z předchozího desktopu, takže se po přepnutí virtuálního desktopu neobjeví prázdný overlay nad starým cílem.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 203 passed / 1 ignored; `NO_TEMP_IN_SRC`; strict release gate, instalace ani GitHub release 17.559.0 zatím neproběhly.

## 17.558.0
- **Audit animací (29. kolo) – ABA revalidace hidden_map, desktop discard/cloaked job guard, picker/preview desktop cleanup a snap fallback supersede (`window_animation/surface.rs`, `renderer.rs`, `snap_ui.rs`, `hook/affianca.rs`):**
  - **Surface/Concurrency:** `is_hidden_by_engine` revaliduje property i čistí stale záznam pod per-HWND `HiddenOpGuard` (`begin_hidden_op`) s opětovným čtením `hidden_map` i property; brání ABA (reveal + znovu-skrytí se stejným `pack_hidden`), kdy by starý čtenář smazal nový záznam a pending reveal a okno zůstalo skryté.
  - **Renderer/Desktop:** `DesktopFade` vyčistí `deferred` přes `discard_deferred_jobs` (`aff_handoff_clear` + `release_window_job_locked(..., Some(hwnd))`, obnova skrytého okna) a `pending_refreshes`; dispatch jobu navíc odmítne DWM-cloaked okno (jiný virtuální desktop) s uvolněním jobu a obnovou hidden stavu, takže se staré animace nespustí na novém desktopu.
  - **Snap UI:** aktivní preview/picker větev před shutdown/re-init zjistí `!affianca_on_current_desktop()` a vyčistí `preview`, `picker` i `set_picker_y_off(0)`, takže se starý picker/preview po re-init na novém desktopu nevykreslí.
  - **Hook/Affianca:** `aff_execute_move_only` nejdřív `supersede_window_job(hwnd)`, pak `aff_handoff_clear(hwnd)` a `reveal_window(hwnd)`, takže fallback nenechá běžící/čekaný job dál kreslit nebo znovu skrýt už přesunuté okno.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 203 passed / 1 ignored; `NO_TEMP_IN_SRC`; strict release gate, instalace ani GitHub release 17.558.0 zatím neproběhly.

## 17.557.0
- **Audit animací (28. kolo) – souběh reveal/alpha vs supersede, heap buffer Win32 titlebar dotazu, FluidWin 1.6.3 shared-edge snap, cloak cleanup picker/drag a minimize supersede (`window_animation/surface.rs`, `mod.rs`, `renderer.rs`, `snap.rs`, `hook/mod.rs`, `hook/affianca.rs`, `snap_ui.rs`):**
  - **Concurrency/Surface/Mod/Renderer:** cross-process Win32 akce reveal/hide/alpha už nedrží `latest_job_map` mutex; nový per-window `HiddenOpGuard` (`begin_hidden_op`, 250 ms timeout, fail-open s pending reveal) serializuje reveal/alpha s hide. Pořadí acquire guard → krátce zkontrolovat `if_window_job_latest`/map → uvolnit mapu → provést akci pod guardem (`mark_pending_reveal`, `reveal_window_op`, `set_hidden_alpha_op`, `release_window_job_locked`), takže supersedovaný job nemůže odkryt nebo změnit alpha novější animace.
  - **Win32 titlebar (`snap.rs`):** `SendMessageTimeoutW(WM_GETTITLEBARINFOEX)` používá ukazatel na heap `Box<TitleBarInfoEx>`, nikdy na stack; při timeoutu se buffer záměrně `mem::forget` (cíl může později zapsat přes `lParam`) a HWND se na 750 ms přidá do timeout cooldown mapy (`TITLEBAR_INFO_TIMEOUT_MS=40`); `titlebar_max_button` a `point_on_titlebar_button` sdílejí helper `query_titlebar_info`.
  - **FluidWin 1.6.3 shared-edge snap (`hook/mod.rs`, `hook/affianca.rs`, `snap_ui.rs`):** přeneseny jen relevantní opravy chování (bez fill remaining space, minimized thumbnail previews a drag-time layout pickeru): shared-edge band + `common`, `AffDrag` dwell, `AffPress`/`HTBORDER`/outside visible/titlebar 56·scale hittest, `aff_drag_begin` press fallback (<3 s, `AFF_DRAG press_fallback ...`), `aff_drag_poll` 180 ms dwell, `aff_drag_end` Esc/physické tlačítko cancel (`AFF_SNAP cancelled ...`), `PreviewHide` vs `PreviewHideImmediate`; test `shared_edge_band_reports_common_only_inside_lateral_edge`.
  - **State-machine (A) SHOW během skryté animace (`hook/mod.rs`):** `on_window_shown` v obou non-fresh větvích (`!effect_enabled("open")` i `!fresh_create`) po `supersede_window_job` volá `aff_handoff_clear` a `reveal_window(hwnd)`, takže skryté okno (Close/Open/Restore/Zoom/Snap job nebo reveal potlačený `RevealGuard`/`AFF_HANDOFF_HWND`) po re-show nezůstane neviditelné a `hidden_map`/property se vyčistí.
  - **State-machine (B) cloak / virtuální desktop (`hook/mod.rs`, `hook/affianca.rs`, `snap_ui.rs`):** `on_window_cloaked(true)` a cloak větev `on_location_change` volají `aff_forget_window(hwnd)`; `aff_drag_poll`/`aff_picker_tick` kontrolují `is_cloaked(hwnd)`; `snap_ui` při `!affianca_on_current_desktop()` po `affianca_shutdown` vyčistí `preview`/`picker` a `set_picker_y_off(0)`, takže staré animace se nevykreslí na novém desktopu.
  - **State-machine (C) minimize end supersede (`hook/mod.rs`):** `on_minimize_end` volá `supersede_window_job(hwnd)` hned po guardech `is_window_iconic`/`restore_handled`, takže pokryje ranou větev i failure cesty před původním voláním (žádný `rect`, selhání capture, `taskbar_target` None) a starý MinimizeGenie nemůže dál kreslit duchovní minimalizaci.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 203 passed / 1 ignored; `NO_TEMP_IN_SRC`; strict release gate, instalace ani GitHub release 17.557.0 zatím neproběhly.

## 17.556.0
- **Audit animací (26. kolo) – timer cadence bez downgrade, TTL/minimizing handoff, PrintWindow post-check a begin_drag fallback (`window_animation/mod.rs`, `hook/mod.rs`, `hook/affianca.rs`, `surface.rs`):**
  - **Hook/Affianca:** `ensure_hook_timer` zajistí timer nejvýše `interval_ms` (nezpomalí rychlejší 15ms Affianca drag poll, zkrátí pomalejší idle/foreground timer); event-driven volání (`schedule_capture`, retry refresh, hidden zoom guard, pending open, `zoom_refresh`, `pending_snap`, hover) už během LOCATIONCHANGE neresetují 15ms timer na 50ms. `on_minimize_end` filtruje `photos` přes `PHOTO_TTL`; `minimizing` handoff se čistí při návratu okna, foreground změně a early return větvích `on_minimize_start`; gate vyžaduje čerstvou `minimizing` fotku. `begin_drag` při odmítnutí živého capture během aktivního move loopu použije čerstvou mouse-down fotku se stejným rozměrem a posune její `rect` na aktuální visible rect.
  - **Surface:** `capture_printwindow_now` po `PrintWindow` ověří viditelnost/iconic stav a shodu `window_rect`/`visible_rect` s hodnotami před snímkem; při pohybu okna snímek odmítne.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 13/13 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, periodický foreground refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, `Ctrl+Win+T` topmost toggle + restore, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu; dragy použily bezpečný mouse-down fallback) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.556.0 zatím neproběhly.

## 17.555.0
- **Audit animací (25. kolo) – serializace native transitions, preserved partial transient key-upy a okamžitá geometrie cache při stretch_main zoomu (`window_animation/surface.rs`, `input_queue.rs`, `hook/mod.rs`):**
  - **Surface:** `disable_native_transitions` a `clear_native_transitions` drží `disabled_transitions_set` mutex přes celou property/DWM aktualizaci (žádný race, kdy restore odstraní marker mezi `SetPropW` a `DwmSetWindowAttribute`); `clear_native_transitions` už nekončí větví `tracked_in_mem && !has_prop` bez resetu DWM atributu, reset zkusí vždy a při chybě ponechá entry i property pro retry.
  - **Input:** po částečném `SendInput` (`sent_usize > 0`) se zbytek dávky vždy zařadí jako `preserve_on_block=true` bez ohledu na shutdown/generation/block pruning, takže syntetické Win/Ctrl key-downy nezůstanou bez key-upů.
  - **Hook/Affianca:** `launch_zoom_like` ukládá photo do `photos`/`foreground` i při `stretch_main` (s cílovým `to_rect`), takže cache geometrie odpovídá cíli hned během Zoom/Snap animace; post-animační capture pixely nahradí čerstvým snímkem.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 13/13 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, periodický foreground refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, `Ctrl+Win+T` topmost toggle + restore, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.555.0 zatím neproběhly.

## 17.554.0
- **Audit animací (24. kolo) – async topmost restore, responsiveness probe u full snap move, geometrická post-kontrola screen capture a minimize/FOREGROUND handoff (`window_animation/renderer.rs`, `hook/affianca.rs`, `hook/mod.rs`, `surface.rs`, `mod.rs`):**
  - **Renderer/Hook:** `toggle_topmost` a `restore_topmost_windows` používají `SWP_ASYNCWINDOWPOS` (zavěšené topmost okno nezablokuje hook ani shutdown); `move_window_to_monitor_center` před synchronním `SetWindowPos` ověří `window_responds_timeout(hwnd, 40)` a u zavěšeného okna vrátí (pořadí před `SC_MAXIMIZE` zůstává); `window_responds_timeout` je `pub(super)` a importovaný v `mod.rs`.
  - **Surface:** `capture_screen_inner` po `BitBlt` znovu ověří viditelnost/iconic a shodu `visible_rect(hwnd)` s původní geometrií; při pohybu okna během capture fotku odmítne.
  - **Hook/Affianca:** při změně foreground rootu se předchozí `foreground` fotka přesune do `minimizing`, pokud je okno už iconic/neviditelné; `on_minimize_start` gate povolí čerstvou `minimizing` fotku (TTL filtrovaná), takže foreground minimize se spustí i když `EVENT_SYSTEM_FOREGROUND` dorazí před `MINIMIZESTART`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 13/13 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, periodický foreground refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, `Ctrl+Win+T` topmost toggle + restore, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.554.0 zatím neproběhly.

## 17.553.0
- **Audit animací (23. kolo) – Open FOREGROUND fallback, stale foreground gate, thirds zóny, TTL close fotky, AffSender alive, zoom old_alpha/UV, GPU cooldown, topmost restore a preserved/pending reveal (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `snap.rs`, `renderer.rs`, `genio_gpu/api.rs`, `snap_ui.rs`, `surface.rs`, `input_queue.rs`, `mod.rs`):**
  - **Hook/Affianca:** `on_window_shown` zachová `recent_created` pro čerstvé ne-iconic okno bez stylů při SHOW (FOREGROUND Open fallback); stará `foreground` fotka se při změně foreground rootu vyčistí; nové zóny `LeftTwoThirds`/`LeftThird`/`MiddleThird`/`RightThird` pokrývají picker layouty 2/3+1/3 a 3 sloupce (Win+Down unsnap, Win+Left/Right cyklus); `best_close_photo` a minimize kandidáti respektují `PHOTO_TTL`; `AffSender.alive` + `AffAliveGuard` ukončí `aff_show_picker` wait při mrtvém rendereru.
  - **Renderer/GPU:** `zoom_old_alpha` podle progresu `p` místo času `t`; starý zoom layer při zmenšování mapuje plné UV 0..1; GPU init během cooldownu se u jobu zkusí okamžitě (žádné skryté okno 1 s) s fail-open fallbackem; `restore_topmost_windows` obnoví topmost i minimalizovaným oknům.
  - **Surface/Input:** preserved `enqueue` obejde blocked in-flight a při plné frontě evictuje non-preserved dávku; `has_pending_reveals` zkracuje idle wait rendereru na 100 ms.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 12/12 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, periodický foreground refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.553.0 zatím neproběhly.

## 17.552.0
- **Audit animací (22. kolo) – periodický foreground refresh, tray re-show supersede, picker exit_y_off, aff_show_picker fallback, GPU init cooldown, preview/open křivky a surface capture guards (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `mod.rs`, `snap_ui.rs`, `renderer.rs`, `genie.rs`, `surface.rs`, `win32.rs`):**
  - **Hook/Affianca:** periodický foreground refresh přes capture worker (1 s timer jen s kandidátním foreground oknem, mimo skrytí/drag/animace) pro čerstvé Minimize/Close snímky; `on_window_shown` rejection/non-fresh větve volají `supersede_window_job` (žádný ghost Close po tray re-show); `PickerHide` zachová `exit_y_off` a closing interpoluje plynule (žádný skok při druhém zavření); `aff_show_picker` mouse fallback po cold-start wait přepočítá button z čerstvého rectu a ověří `HTMAXBUTTON`.
  - **Renderer/GPU:** GPU init cooldown respektován (prewarm se nekonzumuje před vypršením, idle wait na zbývající cooldown, job/DesktopFade se během cooldownu odloží místo zahození); Preview `exit_k` spojitý při revive/re-hide; `open_grow` plynule vytlumí spring vlnu k 1.0 (žádný ~2px skok).
  - **Surface:** screen capture odmítne semi-transparentní layered cíl; kontrola pokrytí používá sjednocení monitorů přes `EnumDisplayMonitors`; okluze respektuje `GetWindowRgnBox` (NULLREGION skip, region offset).
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 12/12 (malé okno, periodický foreground refresh, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.552.0 zatím neproběhly.

## 17.551.0
- **Audit animací (21. kolo) – COM TLS cleanup, picker y_off hit-test, reveal timeout, hide rollback, zoom drag guard, cloak ghost Close, overlay failure, zoom radius/fade a Jelly size guard (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `mod.rs`, `renderer.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `surface.rs`, `snap_ui.rs`, `win32.rs`):**
  - **Hook/Affianca:** `ComMtaGuard` před `CoUninitialize` uvolní thread-local `IVirtualDesktopManager`; renderer publikuje `picker_y_off` do `SharedInputState` a hook podle něj posouvá hit-test i click-swallow rect (konzistentní reopen/closing), `update_picker_rect` nevzkřísí zavřený rect; `zoom_changed` během drženého tlačítka/`moving`/`app_dragging` nespustí Zoom animaci; nový `EVENT_OBJECT_CLOAKED`/`UNCLOAKED` hook a `TrackedWindow.cloaked` brání ghost Close po zničení okna na jiném desktopu.
  - **Renderer/GPU:** `mostra(true)` při fyzicky viditelném overlayi po selhání přesunu vrací `false`; `stretch_main` rádius používá aktuální cage `larg_base/alt_base`; stará Zoom vrstva má `fadeTexEdge` fade od hrany staré textury přes `sfumaBordo`; Jelly ramp/fade mají size guard proti změně velikosti okna.
  - **Surface:** `reveal_window` timeout vždy plánuje pending reveal (orphan se uklidí při retry bez `hidden_map`); `hide_window` rollback používá `restore_hidden_state` a při jeho selhání drží recovery property + `hidden_map` + pending reveal. Plus 3 triviální clippy linty pro Rust 1.101 v nesouvisejících souborech.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování (Rust 1.101.0), `cargo test --locked --lib` 202 passed / 1 ignored; live QA 11/11 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.551.0 zatím neproběhly.

## 17.550.0
- **Audit animací (20. kolo) – stale win_down, bounded photos, HWND reuse reset, child WinEvent hover, blocked picker fallback, COM MTA rendererů, picker y_off, identity post-check, WGC chyby a bounded start queue (`window_animation/hook/mod.rs`, `renderer.rs`, `snap_ui.rs`, `genio_gpu/mod.rs`, `genio_gpu/viva.rs`, `surface.rs`, `mod.rs`):**
  - **Hook/Affianca:** keyboard hook vyčistí stale `win_down`/`masked`/`taken_vks` podle fyzického stavu Win kláves (Win+L/UAC už nespustí Win+šipku); `photos` je bounded i při všech iconic položkách (non-iconic first, pak nejstarší iconic); `on_window_created` dělá kompletní per-HWND lifetime reset před early returny včetně `forget_window`; child LOCATIONCHANGE/SHOW neinvalidují hover cache a LOCATIONCHANGE child okna se ignoruje před cross-process dotazy; blokovaný `input_queue` fallback zavře picker (`PICKER_CLOSE`/Escape `PICKER_ESCAPE` se spolknutým keydown/keyup).
  - **Renderer/GPU:** `ComMtaGuard` inicializuje COM MTA na draw i affianca renderer vlákně (VDM overlay reinit funguje před prvním WinRT voláním); `PickerShow` během closing zachová `y_off` (žádný skok); `copy_latest` rozlišuje prázdný pool od reálné COM chyby a vrací `Fallito` (živé video nezamrzne); WGC start fronta je bounded (8), pruneuje zrušené joby a worker je přeskakuje.
  - **Surface:** `reveal_window` nezakládá osiřelý `pending_reveals` záznam a čistí ho při chybějícím `hidden_map`; PrintWindow výsledek se zahodí při změně epochy/živosti během capture a identity se ověřuje před i po screen capture.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA 11/11 (malé okno, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal refresh, WGC static keepalive `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.550.0 zatím neproběhly.

## 17.549.0
- **Audit animací (19. kolo) – WGC static keepalive, bounded PrintWindow identity a input queue generation (`window_animation/genio_gpu/mod.rs`, `surface.rs`, `input_queue.rs`):**
  - **Renderer/GPU:** `live_aggiorna` po prvním WGC framu (`live_pronta`) nezruší live capture při `Esito::Vuoto` – prázdný frame pool je normální stav statického obsahu (WGC je change-driven); 1s timeout zůstává jen před prvním framem, takže Jelly drag se statickým obsahem >1s zůstává `JELLY_LIVE state=2` místo `state=-1` fallbacku.
  - **Surface:** `window_identity` alokuje čerstvý nenulový token pro capture požadavek, checked capture cesty ověřují read-only `current_window_identity` a `forget_window` záznam odstraní (bounded mapa, žádný leak); stale požadavek na znovupoužitý HWND nemůže zachytit ani zablokovat nové okno.
  - **Input:** `QueueState`/`QueuedBatch` mají `generation` inkrementovanou při každém startu enginu; worker nezařadí zpět non-preserved partial/retry dávku ze staré generace ani po rychlém stop/restart, preserved key-release kompenzace zůstává.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA 11/11 (malé okno bez layered/alpha1/NoNativeTransitions, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal foreground refresh, WGC static keepalive >1.3s `state=2` + `stateMinus1=0`, preview revive 2×, full snap `zone=Full` + okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.549.0 zatím neproběhly.

## 17.548.0
- **Audit animací (18. kolo) – false Open gate, full snap suppress, CAPTURESTART close guard, RestoreGenie failure cleanup, Jelly ramp alpha, mostra(false) fallback, picker clamp, PrintWindow identity, hidden op timeout, input shutdown a marker recovery wake (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `genio_gpu/mod.rs`, `snap_ui.rs`, `surface.rs`, `input_queue.rs`, `snap.rs`):**
  - **Hook/Affianca:** `on_window_shown` vyžaduje čerstvý CREATE marker (`fresh_create`) bez ohledu na `tracked` (žádný falešný Open pozdního SHOW); full snap potlačí LOCATIONCHANGE pro oba zoom stavy (`None`), takže mezikrok `zoomed=false` po přesunu na střed monitoru nepřepíše Snap chybným Zoomem; `capture_pointer_down` rozlišuje `from_capture_start`, `on_capture_start` řeší jen levé tlačítko a nemaže existující `pending_close`; `on_minimize_end` nastaví `suppress_location_for` až po úspěšném `hide_window` a failure větve obnoví nativní přechody.
  - **Renderer/GPU:** Jelly ramp volá `jelly_refresh_overlay()` před `set_hidden_alpha()` (při Retry/skrytém overlayi nezvyšuje alpha okna); `mostra(false)` má fallback `ShowWindow(SW_HIDE)` + `IsWindowVisible`; `advance_picker` clampuje zavírací `y_off` až po dělení `(elapsed / 0.14).clamp(0.0, 1.0)`.
  - **Surface/Snap/Input:** PrintWindow per-HWND identity token bumpnutý vždy v `forget_window`, identity v `CaptureRequest` a checked capture cesty zahodí stale požadavek na znovupoužitý HWND (žádné trvalé zablokování nového okna); `epochs` se uklidí při 0 aktivních capture. `begin_hidden_op` má 250 ms timeout a vrací `Option<HiddenOpGuard>` (fail-open hide/set_alpha, pending reveal, best-effort forget), takže zaseknuté cross-process Win32 volání nezamkne renderer/hook. `input_queue` má `shutdown` příznak z `flush` (reset v `start`): po shutdownu se nezařazují non-preserved partial/retry dávky, preserved key-release kompenzace zůstává. `apply_takeover` vrací skutečnou změnu `TAKEOVER_ACTIVE != was` po marker recovery failure a `MarkerStato::Illeggibile` během aktivního takeoveru nezpůsobí flap Snapu.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA 10/10 (malé okno bez layered/alpha1/NoNativeTransitions, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal foreground refresh, preview revive 2×, full snap `zone=Full` + maximalizované okno `-8,-8,2568,1400` + `wrongZoom=0`, double zoom, Win+Right snap, minimize/taskbar restore, picker show + Escape repeat + reopen, Snap true + marker odstraněn + `restored arrange=1` + čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, `NO_TEMP_IN_SRC`, task `Running`; strict release gate, instalace ani GitHub release 17.548.0 zatím neproběhly.

## 17.547.0
- **Audit animací (17. kolo) – overlay desktop reinit, GPU fallback reveal, multi-monitor taskbar/full snap, preview terminál, open gate, picker anchor, PrintWindow epoch a hidden op lock (`window_animation/renderer.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `snap_ui.rs`, `hook/mod.rs`, `hook/affianca.rs`, `snap.rs`, `surface.rs`, `input_queue.rs`, `mod.rs`):**
  - **Renderer/GPU:** `play_job` po selhání `genio_begin` nepresentuje skrytý swapchain; `mostra` při `perso` skryje starý overlay a `mostra`/`mostra_aff`/`nascondi_aff` mají `SW_HIDE` fallback se skutečnou viditelností; warm Genio/Affianca overlay se při přepnutí virtuálního desktopu přes `IVirtualDesktopManager` zničí a znovu vytvoří na aktuálním desktopu (včetně `DesktopFade`); preview terminální frame se vždy vykreslí a revive navazuje scale křivkou; `PickerShow` během closing recykluje animaci s plynulou alphou a `y_off=0`; overlay se vkládá za nejspodnější topmost primární/sekundární taskbar; neúspěšný prewarm init se zkusí až 3× po 1 s i během aktivity; GPU fallback vždy odhalí Jelly okno.
  - **Hook/Surface/Input:** sjednocený `open_load` gate CREATE/SHOW a `restore_native_transitions` při zrušení Open (malé okno bez vypnutých nativních přechodů); full snap přesune okno na střed cílového monitoru před `SC_MAXIMIZE`; odstraněna vadná `pending_zoom` recovery; `aff_show_picker` přepočítá anchor/button po cold-start wait; marker recovery při selhání zápisu obnoví Snap; PrintWindow timeout používá refcount aktivních capture na HWND; per-HWND `HiddenOpGuard` a `is_hidden_by_engine` mimo globální lock; oddělený `retry` condvar pro preserved backoff; `hide_window` vždy probeuje před lockem.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (malé okno bez layered/alpha1 a bez `NoNativeTransitions`, picker show + Escape repeat + reopen během closing, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal foreground refresh, double zoom `completed=true`, minimize/restore `completed=true`, preview revive 2×, full snap `zone=Full` + maximalizované okno, Win+Right snap `completed=true`, Snap po testu true + marker odstraněn, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.547.0 zatím neproběhly.

## 17.546.0
- **Audit animací (16. kolo) – truthful overlay show/hide, odd-size photo, preview/picker continuity, prewarm retry, preserved backoff, PrintWindow epoch, hide probe a foreground gate (`window_animation/renderer.rs`, `genio_gpu/mod.rs`, `snap_ui.rs`, `input_queue.rs`, `surface.rs`, `hook/mod.rs`):**
  - **Renderer/GPU:** `play_job` po selhání `genio_begin()` nepresentuje skrytý swapchain (2 ms retry do 120 ms abortu); `mostra`/`mostra_aff`/`nascondi_aff` při selhání `SetWindowPos` zkusí `ShowWindow(SW_HIDE)` a hlásí skutečnou viditelnost; `draw_scaled_photo` počítá okraje zvlášť (liché rozměry bez 1px chyby); prewarm device-lost čistí `overlay_open`/`OVERLAY_VISIBLE`; preview po oživení navazuje plynulou scale křivkou a `PickerShow` během closing recykluje `PickerAnim` včetně `y_off`; neúspěšný prewarm init se po 1 s zkusí až 3× znovu.
  - **Input/Surface/Hook:** oddělený `retry` condvar pro preserved backoff; PrintWindow timeout respektuje epochu HWND; `hide_window` vždy probeuje před `hidden_map` lockem; foreground/taskbar gate pro background minimize/restore/zoom a podmíněný update `foreground` cache; hover cache se invaliduje při každém `LOCATIONCHANGE` a `OBJECT_SHOW`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (picker show + Escape repeat + reopen během closing, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal foreground refresh, double zoom `completed=true`, minimize/restore `completed=true`, preview revive 2× bez drag snapu, Win+Right snap `completed=true`, Snap po testu true + marker odstraněn, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.546.0 zatím neproběhly.

## 17.545.0
- **Audit animací (15. kolo) – pending refresh cleanup, fenced reveal/alpha, overlay SetWindowPos, WGC race, cloaked close, Escape repeat, hidden capture retry, malé okno a taskbar side (`window_animation/renderer.rs`, `mod.rs`, `genio_gpu/mod.rs`, `genio_gpu/viva.rs`, `hook/mod.rs`, `surface.rs`, `input_queue.rs`, `snap.rs`):**
  - **Renderer/GPU:** `pending_refreshes` se prořezává 5s TTL při idle drainu a čistí při idle teardownu; `if_window_job_latest` drží map zámek přes kontrolu + reveal/`set_hidden_alpha` (žádné odkrytí supersednutého okna); `mostra`/`mostra_aff`/`nascondi_aff` respektují výsledek `SetWindowPos` a `visibile`/`pos_dirty` mění jen při úspěchu; `viva::Cattura` synchronizuje `stato=1`/`annulla stato=-1` pod `inner` lockem a ověřuje `item` přes `IAgileObject`.
  - **Hook/Surface/Input/Snap:** `on_window_destroyed` neanimuje Close pro DWM cloaked okno; držený Escape repeat po zavření pickeru se spolkne do key-up; foreground capture při skrytí (Jelly) retryuje až 90×45 ms (pokryje settle+fade, refresh po reveal); malé okno <160×100 se při SHOW neskrývá; `taskbar_target` používá side skutečného taskbaru nalezeného tlačítka a preferuje exact match vlastního monitoru; `restore_hidden_state` neprobeuje pod `hidden_map` lockem (probe v `restore_stale_proc` před lockem); `send_transient` pro desktop switch; prázdný marker (`MarkerStato::Vuoto`) se uklidí bez změny Snapu a aktivní takeover ho obnoví.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (marker start/recover, malé okno bez layered/alpha1, picker + Escape repeat bez Escape eventů, Jelly `completed=true` + `JELLY_LIVE state=2 frames=3` + post-reveal foreground refresh s novým rectem, double zoom `completed=true`, minimize/restore `completed=true`, Win+Right snap `completed=true`, Snap po testu true + marker odstraněn, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.545.0 zatím neproběhly.

## 17.544.0
- **Audit animací (14. kolo) – marker ownership cleanup, PrintWindow blokace, DPI snap, Escape/pending stavy, zoom UV/fade a Jelly live fade (`window_animation/snap.rs`, `surface.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `hook/mod.rs`, `hook/affianca.rs`, `mod.rs`, `renderer.rs`):**
  - **Snap/Marker:** `TAKEOVER_OWNED` je jediný zdroj vlastnictví (žádné odvozování z existence markeru); selhané smazání markeru nastaví jen `MARKER_CLEANUP_RETRY` a retry marker pouze uklidí bez změny Windows Snap; `restore_stale_snap` řeší `None`/`Some(true)` a selhání restore nastaví explicitní ownership.
  - **Surface/GPU:** PrintWindow blokace je trvalá do `forget_window` (žádný respawn helper vlákna po 60 s); `disabled_transitions_set` validuje recovery property při HWND reuse a `clear_native_transitions` stale záznam uklidí; `snap::is_app_window` sdílí `surface::has_app_window_style` (capture-protected/ne-hideable odmítnuty); WGC 1s stall timeout běží od `st>0` i bez prvního framu.
  - **Hook/Affianca:** Escape při otevřeném pickeru se konzumuje a zavře `reason=escape` (`escape_swallowed` drží key-up); drag ruší `pending_open` hned na začátku a `on_location_change` během pending Open neblokuje app-driven drag; `pending_close` se maže jen při skutečné změně rectu/zoomu; `aff_target_window_rect`/`aff_execute_move_only` škálují rámečky podle DPI cílového monitoru.
  - **Renderer/GPU:** shader fade ukotven k `E=texDim*estensione`, `old_fin_u/v` bez `.min(1.0)`; zoom UV z nezkontrahované klece (12% kontrakce zmenší foto místo 1:1 cropu); `JellyLiveGuard` drží WGC live přes ramp/fade a loguje/zastaví před release fotky.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker + klik `layout=0 cell=0` + snap `completed=true`; Escape `reason=escape`, `receivedWhileOpen=False`, `receivedAfterClose=True`; picker po posunu okna `reason=geometry`; Jelly `frames=163 completed=true` + `JELLY_LIVE state=2 frames=3`; minimize/restore, zoom max/restore, Win+Right snap a normální close `completed=true`; čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.544.0 zatím neproběhly.

## 17.543.0
- **Audit animací (13. kolo) – capture protection/PrintWindow timeout, taskbar/hidden validace, picker geometry, reveal race, Refresh cache a Jelly overlay (`window_animation/surface.rs`, `snap.rs`, `hook/mod.rs`, `hook/affianca.rs`, `mod.rs`, `renderer.rs`, `snap_ui.rs`):**
  - **Surface/Input/Snap:** `GetWindowDisplayAffinity != 0` okna nejsou kandidáti animací a `capture_printwindow`/`capture_window_direct` pro ně vrací `None`; PrintWindow běží na helper vlákně s 300 ms timeoutem, po timeoutu `CAPTURE_PRINTWINDOW_TIMEOUT` + 60 s blokace HWND (capture worker se nezasekne); taskbar UIA filtruje app buttony, Start/SystemTray/pinned Appid a páruje přesné `Window: 0x<hwnd>`; `hide_window`/`set_hidden_alpha`/`is_hidden_by_engine` validují recovery property proti HWND reuse; `window_alive_visible` vylučuje cloaked okna a desktop_switch používá čerstvé skryté top-level probe okno (`DesktopProbeWindow`) pro detekci i prázdných desktopů; `retry_stale_marker_ownership` při externě zapnutém Snapu marker vyčistí.
  - **Hook/Affianca/Job ownership:** picker po změně `window_rect` zavře `reason=geometry` (tick i click); pending Open během settle brání Zoom/Snap, `resolve_pending_snap` respektuje `pending_open`/suppress a `process_pending_open` čistí `pending_snap`; nový stisk maže `pending_close` a close kandidát se neukládá do foreground/photos (TTL bypass); native Open transition se vypíná jen při zapnutém Open efektu a volné kapacitě, `recent_created` se u odmítnutých SHOW uklidí; `RevealGuard/JellyGuard` používají atomický `release_window_job_locked` a hook před novým hide dělá `supersede_window_job` (žádné odkrytí nové animace starým guardem); `aff_key_zoom` při selhání hide revealne.
  - **Renderer/Affianca:** `ToRenderer::Refresh` se cachuje v `pending_refreshes` (5s TTL/max 16) a aplikuje v `play_job` pro Zoom/Snap (žádné ztracené čerstvé snímky); Jelly `JellyFrameState::Draw/Retry/Abort` nedrží/Presentuje skrytý frame při retry a `frames_drawn` roste až po úspěšném `genio_begin`; `snap_ui` po selhání `affianca_begin` použije 15ms backoff místo busy-spinu.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker `panel=732,217 422x82`, hover + klik `layout=0 cell=0` + snap `completed=true`; picker po posunu okna +70/+45 zavřen `reason=geometry` bez selectu; Jelly drag `frames=163 completed=true` + `JELLY_LIVE state=2 frames=2`; minimize/restore `completed=true` + `visible=true layered=false`; zoom max/restore `completed=true`; Win+Right `AFF_SNAP source=key` + snap; normální close `completed=true`; čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.543.0 zatím neproběhly.

## 17.542.0
- **Audit animací (12. kolo) – preserved release retry, HWND reuse job cleanup, startup restore, overlay fallback a picker/renderer timing (`window_animation/surface.rs`, `input_queue.rs`, `hook/mod.rs`, `hook/affianca.rs`, `snap.rs`, `win32.rs`, `snap_ui.rs`, `genio_gpu/mod.rs`, `renderer.rs`, `mod.rs`):**
  - **Surface/Input:** `send_preserved` po `SendInput == 0` znovu zařadí dávku s omezeným backoffem (4–64 ms) a nikdy nezahodí kompenzační release; `hide_window` znovu přečte exstyle/layering/alpha až po probe a pod zámkem; selhaný startup `restore_stale_proc` se zaeviduje do `hidden_map`/`pending_reveals` a `retry_pending_reveals` ho zkusí znovu (renderer i controller loop); `reveal_window` ověří `IsWindow` a recovery property před obnovou (HWND reuse nezdědí starý stav).
  - **Hook/Affianca/Snap:** `on_window_created` superseduje starý Close/jiný job při reuse HWND; `latest_job_map` počítá živé joby, `supersede_window_job` tvoří tombstone jen při existujícím jobu a každý ukončený/zahozený/odmítnutý job uvolní count (žádný únik); hover cache se invaliduje při `LOCATIONCHANGE` i pro `aff_hover.hwnd == None`; `begin_drag` čistí `hidden_zoom_guard` až před zařazením Jelly jobu; `aff_key_zoom` maže `suppress_location`; `aff_key_arrow` hledá sousední monitor přes `EnumDisplayMonitors`; `on_location_change` nepřepíše pending capture jiného foreground okna; `marker_stato` rozlišuje `NotFound` a ruší `STALE_MARKER_RETRY`; LL picker hook spolkne wheel/X tlačítka.
  - **Renderer/GPU/Affianca:** otevírací picker zůstává `busy` dokud `k < 1`; picker lights ignorují idle mezeru (`busy=false` první frame `dt=0.001`); `PreviewAnim.t_prev` se resetuje při změně cíle/`PreviewHide`; zavírání pickeru používá `u² * 8 * d` (žádný skok při zavření během otevírání); `mostra_aff` při selhání skryje overlay přes `nascondi_aff` a `snap_ui` při selhání `affianca_begin` zavolá `affianca_hide`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker `keyboard=true`, hover + klik `layout=0 cell=0` + `snap completed=true`; druhý picker Esc `reason=escape`; preview Left zrušený bez drag snapu + `visible=true layered=false`; Jelly drag `completed=true` + `JELLY_LIVE state=2 frames=2`; minimize/restore, zoom max/restore, Win+Right `AFF_SNAP source=key zone=Right` + snap, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.542.0 zatím neproběhly.

## 17.541.0
- **Audit animací (11. kolo) – pending reveal retry, partial SendInput, marker recovery, Jelly per-frame overlay a capture race (`window_animation/surface.rs`, `input_queue.rs`, `snap.rs`, `renderer.rs`, `snap_ui.rs`, `genio_gpu/api.rs`, `hook/mod.rs`, `hook/affianca.rs`):**
  - **Surface/Input/Snap:** selhaný `reveal_window` jde do `pending_reveals` s periodickým `retry_pending_reveals` v renderer loopu; částečný `SendInput` requeueuje zbývající eventy včetně release kompenzace; screen capture znovu kontroluje overlay flagy před/po `BitBlt`; marker se při aktivním takeoveru po zmizení obnoví; `clear_marker` řeší `NotFound` bez vytvoření souboru.
  - **Renderer/GPU:** `play_jelly` volá `genio_begin` každý frame s 120 ms retry; `RevealGuard` respektuje `aff_handoff_active`; prewarm řeší idle device-lost; `affianca_sync_screen` failure vynutí okamžitý redraw; `snap_ui` busy&&ready nespí 15 ms před Present(1).
  - **Hook/Affianca:** capture worker nemutuje HWND (validace generace před `disable_native_transitions`); `taken_vks` zachová fyzicky držené klávesy při novém Win-down; `aff_show_picker` po ready wait znovu ověří `aff_active`/Esc; `request_foreground_capture` u skrytého okna bounded retry; fallback LL hook resetuje press stav při změně viditelnosti pickeru a stray button-up nespustí klik.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (Jelly drag `frames=126 completed=true`, cold Win+Z picker 218 ms, klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true`, zoom max/restore `completed=true`, Win+Z → Win+Right `reason=keyboard_move` + snap Center `completed=true`, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.541.0 zatím neproběhly.

## 17.540.0
- **Audit animací (10. kolo) – swap raw input, kompenzační klávesy, picker ready/closing, hidden probe a DPI close (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `snap_ui.rs`, `snap.rs`, `genio_gpu/mod.rs`, `surface.rs`, `input_queue.rs`):**
  - **Hook/Affianca:** Raw Input respektuje `SM_SWAPBUTTON` pro primární tlačítka; `on_minimize_end` při selhání ponechá cached fotku a uklidí `restore_handled`; `KbdState` drží množinu pohlcených VK (žádné přepsání při dvou držených Win+šipkách ani nespárovaný key-up); `on_window_shown` čistí stale `recent_created` při vypnutém Open / plné frontě; Win+Up/Down zoom se nespolkne při vypnutém Zoom efektu; selhání `affianca_begin` vyčistí `visible`/`AFF_OVERLAY_VISIBLE` a retryuje; `aff_picker_tick` zavře picker při ztrátě ready rendereru.
  - **Surface/Input/Prewarm:** `restore_hidden_state` ověřuje responzivitu před `SetWindowLongPtrW` a drží mapu pro retry, `reveal_window` probe mimo `hidden_map` mutex; `send_preserved` chrání release dávky (Win up, desktop shortcut) při pozdním `SendInput`/flushi; `AffSender::prewarm` nuluje `ready` před wake a renderer publikuje ověřený stav.
  - **Renderer/GPU:** picker closing navazuje na aktuální otevření (`exit_e`/`exit_alpha`), preview škáluje spojitě z `exit_k`; DPI Close zničeného okna z rectu fotky (`rect_scale`); `OVERLAY_VISIBLE` před `genio_begin`, `mostra`/`mostra_aff` při selhání geometrie skryjí overlay nebo drží `pos_dirty` retry.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (Jelly drag `frames=141 completed=true` + `JELLY_LIVE state=2 frames=2`, cold Win+Z picker 210 ms + rychlý Esc, picker klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true` + `visible=true layered=false`, zoom max/restore `completed=true`, Win+Z → Win+Right `reason=keyboard_move` + snap Center `completed=true`, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.540.0 zatím neproběhly.

## 17.539.0
- **Audit animací (9. kolo) – swap tlačítek, hover cache, WGC fallback, overlay retry a taskbar clamp (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `snap_ui.rs`, `genio_gpu/mod.rs`, `genio_gpu/api.rs`, `genio_gpu/viva.rs`, `surface.rs`, `snap.rs`, `window_animation/mod.rs`):**
  - **Hook/Affianca:** `on_minimize_end` při vypnutém Genie/non-candidátu zachová `tracked` jako obnovené (žádný falešný Open); `aff_invalidate_hover` invaliduje hover cache při foregroundu/změně geometrie; `retry_stale_marker_ownership` obnoví vlastnictví markeru po uvolnění zámku (retry se neztratí při přechodném `read_arranging() == None`); `pending_zoom`/`pending_snap` se čistí jen pro shodný HWND.
  - **Renderer/GPU:** `left_button_down` a inicializace raw stavu používají `physical_left_down` (swap primárního tlačítka); `affianca_sync_screen` při `!visibile` vynutí redraw; `genio_begin`/`mostra` vrací bool, `play_job` zobrazuje overlay každý frame a po 120 ms skrytí animaci přeruší, `set_overlay_visible` sleduje skutečné zobrazení; každá chyba `Present` nastaví `perso`; zaseknutý/chybový WGC stream shodí `live_pronta` (photo fallback), spawn WGC workeru se po selhání zkusí znovu; `JELLY_LIVE` loguje stav před stopem; Genio/zoom rádius se škáluje DPI.
  - **Surface/Snap:** primární taskbar fallback i při AppBar-zmenšené work area bez taskbar okna; `edge_rect` clamp na kladný pruh při mezeře <12 px; `hide_window` nedrží `hidden_map` přes 90 ms `window_responds`; marker retry zachován při přechodném SPI `None`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (Jelly drag `frames=142 completed=true` + `JELLY_LIVE state=2 frames=8`, cold Win+Z picker 211 ms + klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true` + `visible=true layered=false`, zoom max/restore `completed=true`, Win+Z → Win+Right `reason=keyboard_move` + snap Center `completed=true`, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.539.0 neproběhly.

## 17.538.0
- **Audit animací (5. kolo) – device lost, pending Open, picker, taskbar a skrytá okna (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `genio_gpu/api.rs`, `genio_gpu/mod.rs`, `genie.rs`, `surface.rs`, `snap_ui.rs`):**
  - **Pending Open:** okna zobrazená na pozadí (`SW_SHOWNOACTIVATE`), minimalizovaná, cloaked nebo non-candidate se uvolní po 160/220 ms místo ~0,9 s skrytá; `taskbar_target` se volá před `hide_window`.
  - **Device lost:** animační smyčky `play_job`/`play_jelly`/`play_desktop_fade` kontrolují levný `genio_render_lost()`, uvolní fotku a přes guard obnoví skryté okno místo busy-spinu.
  - **Skrytá/ghost okna:** neúspěšný `push()` vždy obnoví alpha (i Jelly s `reveal: None`); stale `OBJECT_HIDE` se ignoruje před mutací stavu; hide bez close fotky uklidí cache a zavolá `reveal_window`; restore bez `MINIMIZEEND` má reveal guard i v suppressed větvi; Jelly čekající na pohyb odhalí dříve skryté okno; screen-only close použije čerstvou/cached screen fotku se shodným rectem.
  - **Snap/picker:** při vypnutém Snap efektu se nezakládá `pending_snap` a `resolve_pending_snap` ho respektuje; Win+šipky během pickeru ho zavřou (`reason=keyboard_move`); picker vyžaduje živý Affianca renderer a rollbackne při selhání odeslání.
  - **Genie/taskbar:** `dal_canonico` opravuje zrcadlení Genie mesh na levém vertikálním taskbaru; `open_grow(1.0)` je přesně 1.0; taskbar UIA preferuje monitor okna, chrání krátké titulky, rozpozná auto-hide/side a fallbackuje na primární monitor bez taskbaru; vertikální `button_mouth` škáluje rozumně; `genio_release_photo` odpojí SRV před uvolněním textur.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (zoom/snap/picker klik, Win+Z → Win+Right zavře picker a snap Center, background reveal, minimalizované zničení bez Close, normální Close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.538.0 neproběhly.
- **Audit animací (6. kolo) – cold picker handshake, capture hranice, hidden recovery a taskbar (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `snap_ui.rs`, `surface.rs`, `snap.rs`):**
  - **Cold picker:** `AffSender.ready` flag a čekání `aff_show_picker` až 600 ms na inicializaci Affianca rendereru (s abortem na Esc/deaktivaci); cold Win+Z už nedrží neviditelný click-swallow picker a picker `presented` flag zahodí Show+Hide před prvním framem.
  - **Pending Open / hide:** `cancel_pending_open_for_job` (bez `reveal_window`) v Zoom/Snap handoffu; capture-failure větev `process_pending_open` má 220 ms age cap.
  - **Close fotky/stav:** `fresh_foreground_photo` kontroluje rect; `best_close_photo` bere novější z foreground/photos; `zoom_refresh`/`hidden_zoom_guard` se čistí při close/hide/dragu; obnova LOCATIONCHANGE hooku rekonciluje i foreground.
  - **Native transitions:** `on_window_created` vypíná DWM přechody jen pro `is_open_candidate` (owned dialogy zůstávají nativní).
  - **Surface/snap/taskbar:** screen capture odmítne částečně mimoobrazovkové okno, PrintWindow crop používá rect zmrazený před capture, hidden recovery property se zapisuje před změnou stylu, `restore_hidden_state` vrací úspěch a při selhání retryuje, `apply_takeover(true)` znovu ověří `SPI_GETWINARRANGING`; taskbar vlastní monitor má přednost před cizí exact shodou, compact label ≥3 znaky a efektivní edge monitor.
  - **Renderer:** Jelly pre-wait zavře starý overlay frame, drží `OVERLAY_VISIBLE=false` a odhalí okno; po `genio_begin` overlay/flag obnoví.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker za 238 ms + klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true` a okno po restore viditelné bez layered, zoom max/restore i normální Close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.538.0 neproběhly.
- **Audit animací (7. kolo) – ready prewarm, pending Open, marker recovery, taskbar a renderer (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `snap_ui.rs`, `renderer.rs`, `genio_gpu/api.rs`, `genio_gpu/mod.rs`, `surface.rs`, `snap.rs`):**
  - **Stale Open / prewarm:** `on_window_shown` ověřuje TTL `recent_created` (stale CREATE nespustí falešný Open); explicitní prewarm se nezahodí v 1s cooldownu a `aff_show_picker` po přímém prewarmu čeká na `AffSender::ready` (max 600 ms, abort Esc/deaktivace).
  - **Pending Open / zoom refresh:** Zoom/Snap handoff ruší pending Open ještě před fallback větvemi (i při vypnutém efektu) a `aff_execute_move_only` revealne; expiry `hidden_zoom_guard` čistí pending Open + reveal; `on_minimize_start/end` čistí `zoom_refresh` jen shodný HWND; `on_move_end` plánuje settle capture před `aff_drag_end`; `begin_mouse_activity` rekonciluje tracked i foreground při stisknutém tlačítku.
  - **Snap marker/takeover:** `apply_takeover` při selhání vrací `was` a čistí `TAKEOVER_OWNED`; zamčený marker se neutralizuje na `"0"`, `restore_stale_snap` ho ignoruje a retry příznaky zůstávají (žádné falešné zapnutí Snap).
  - **Taskbar:** taskbary se řadí podle efektivního `edge_monitor` a preferovaný fallback přebije fallback z cizího taskbaru.
  - **Renderer/GPU:** busy-aware timeout `affianca` smyčky (žádné 66 Hz buzení u settled pickeru/preview); `play_job` abortuje při selhání `hide_window`; `mostra_aff` vrací úspěch včetně `perso`/`SetWindowPos` a `affianca_begin/sync` ho propagují; nehrané joby (bez GPU/stop/superseded) volají `finish_window_job` (žádný únik `latest_job_map`).
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker za 223 ms + klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true` + `visible=true layered=false`, zoom max/restore `completed=true`, Win+Z → Win+Right `reason=keyboard_move` + snap Center `completed=true`, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.538.0 neproběhly.
- **Audit animací (8. kolo) – stale ready/WGC, marker a DWM transitions, overlay Z-order, picker a ikonické fotky (`window_animation/snap_ui.rs`, `genio_gpu/viva.rs`, `genio_gpu/api.rs`, `genio_gpu/mod.rs`, `renderer.rs`, `snap.rs`, `surface.rs`, `hook/mod.rs`, `hook/affianca.rs`, `win32.rs`):**
  - **Stale ready / WGC:** prewarm v idle kontroluje `affianca_is_lost()` a při ztrátě zařízení provede shutdown + re-init před ready; `copy_latest` vrací `Esito`, před `Recreate` zavře frame a selhání/nekompatibilní rozměry ukončí capture s resetem `live_pronta` (photo fallback); Jelly čeká na asynchronní WGC start před skrytím okna (max 180 ms).
  - **Snap marker / DWM transitions / taskbar:** tri-state marker (Attivo/Neutralizzato/Illeggibile) nikdy nemění Snap u prázdného/nečitelného markeru; marker DWM transitions se zapisuje před atributem a neúspěšný restore drží property i set pro retry; orientace taskbaru preferuje skutečný taskbar před AppBar/work-area okrajem.
  - **Overlay / capture race:** `mostra` nastaví `visibile` až po úspěšném `SetWindowPos` (topmost fallback, geometry retry); `mostra_aff` při selhání Z-order neukládá stav a retryuje; `AFF_OVERLAY_VISIBLE` se nastaví před `affianca_begin`.
  - **Picker / input / drag / fotky:** picker zavírá i prostřední tlačítko mimo panel; LL hook řeší right/middle down/up a reset stavů; selhání `WH_KEYBOARD_LL` shodí `picker_hook_ready`; nový stisk v caption strip maže `suppress_location` (rychlý druhý drag po snapu); `store_photo` chrání fotky ikonických oken před TTL/MAX_PHOTOS.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (cold Win+Z picker 236 ms + klik layout=0 cell=0 + snap `completed=true`, minimize/restore `completed=true` + `visible=true layered=false`, Jelly drag `frames=140 completed=true` s WGC live `frames=2`, zoom max/restore `completed=true`, Win+Z → Win+Right `reason=keyboard_move` + snap Center `completed=true`, normální close `completed=true`, čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate, instalace ani GitHub release 17.538.0 neproběhly.

## 17.537.0
- **Kompletně odstraněn DWM Optimizer (`WinCompositorGuard`/`CompositorGuard`) ze zdrojového kódu:**
  - Smazána implementace `native/Spanky.RuntimeHost/src/compositor_guard.rs`, celá složka `compositor_guard/` a nástroj `devtools/check-wincompositorguard-upstream.ps1`; odstraněno napojení v Rust runtime (fan agent, tray model/okno, paths, config) i v C# UI (navigace, katalog, hero/status, AI runtime, resource manager a DWM badge/ikona v tray popupu).
  - Zachovány `AI Smoothness` (`native/Spanky.RuntimeHost/src/smoothness*`, `AiSystemSmoothnessGuardService`) a nesouvisející WinUI `Compositor`/DWM zaoblené rohy.
  - Žádný zbývající kód nezapisuje `Win32PrioritySeparation`; hodnota v registru byla vrácena na výchozí Windows 11 `2` (`0x02`) a zůstává na Windows default.
  - Ověřeno: `cargo test --lib` 202 passed / 1 ignored, `cargo check --lib` bez varování; `dotnet build` Debug win-x64 OK (0 chyb). Strict release gate ani instalace 17.537.0 neproběhly; ověřený a nainstalovaný release zůstává 17.536.0.
- **Oprava opakovaných minimize/restore animací a občasně chybějícího Open (`native/Spanky.RuntimeHost/src/window_animation/hook/mod.rs`, `window_animation/mod.rs`):**
  - Příčina: dedup `MINIMIZE_DEDUP_MS=350 ms` / `RESTORE_DEDUP_MS=450 ms` propadl u zpožděných duplicitních WinEventů, takže se `MinimizeGenie`/`RestoreGenie` spustily znovu nad již minimalizovaným/obnoveným oknem (vizuálně „několikrát minimalizuje“); spurious `MINIMIZEEND` při minimalizaci rušil `tracked` a skrytí. Při `LOCATIONCHANGE` před `OBJECT_SHOW` mohl předčasný `tracked` záznam zahodit Open animaci nového okna.
  - Změny: časové TTL mapy nahrazeny cyklovými `HashSet` značkami `minimize_handled`/`restore_handled` s kontrolou `is_window_iconic` (stale `MINIMIZESTART` po restore a spurious `MINIMIZEEND` během minimalizace se ignorují, dokud restore nedoběhne), čištění značek při přechodech/close/destroy/novém create (reuse HWND). Open nového okna povolen přes `recent_created`, pokud `LOCATIONCHANGE` předběhl `OBJECT_SHOW`; `recent_created` se čistí při zrušení/terminálním selhání pending Open.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (WinForms, Chrome, UWP Kalkulačka, Nastavení, skutečné kliky/klávesy, Win+Left/Right/Up/Down, picker, Jelly drag) potvrdila právě jednu animaci na akci a přeskočení zpožděných duplicitních MINIMIZESTART/MINIMIZEEND; dočasná instrumentace odstraněna, task obnoven `Running`. Strict release gate ani instalace 17.537.0 neproběhly.
- **Hloubkový audit animací (2. kolo) – deadlock, input queue, overlay geometrie, job handoff a screen-only cache (`window_animation/genio_gpu/viva.rs`, `input_queue.rs`, `genio_gpu/mod.rs`, `renderer.rs`, `hook/mod.rs`, `hook/affianca.rs`):**
  - `viva.rs`: `Cattura::avvia` už nevolá `fallita()` pod drženým `inner` mutexem (re-entrantní deadlock při zrušení startu WGC zachycení krátkého Jelly dragu).
  - `input_queue.rs`: `flush` po timeoutu vyčistí zbývající frontu, takže po vypnutí enginu neodejdou opožděné syntetické vstupy.
  - `genio_gpu/mod.rs`: viditelný `Affianca`/`Genio` overlay se po změně rozlišení/origin přesune `SetWindowPos` na novou geometrii (dřív jen swapchain).
  - `renderer.rs` / `push`: `RevealGuard` čistí `latest_job_map` i pro joby bez `reveal`; neúspěšný `push` drží seq jako tombstone; `AFF_HANDOFF_HWND` se čistí při startu každého jobu i při nahrazení odloženého Snapu jiným jobem (Jelly už nezůstane skryté).
  - `hook/mod.rs` / `affianca.rs`: screen-only okna po Zoomu/Open dostanou post-animační capture a Snap přes picker/preview použije screen/cached fotku místo zčernalého PrintWindow; Snap/detach suppression používá očekávaný zoom stav (rychlý Zoom do 900 ms není spolknut); LOCATIONCHANGE restore rekonciluje všechna tracked okna; `hidden_zoom_guard` je per-HWND mapa; picker po Esc neopakovaně nevyskočí bez pohybu myši.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA potvrdila snap→rychlý Win+Up jako `zoom_maximize`, správný maximized rect v `QA_PHOTO` u Nastavení po maximalizaci, 6 krátkých Jelly dragů bez deadlocku a picker Esc bez reopen do pohybu myši; dočasná instrumentace odstraněna, task `Running`; strict release gate ani instalace 17.537.0 neproběhly.
- **Hloubkový audit animací (3. kolo) – zoom UV, capture race, okluze a picker (`genio_gpu/api.rs`, `snap_ui.rs`, `surface.rs`, `hook/mod.rs`, `hook/affianca.rs`):**
  - Zoom crop-to-fit: `genio_draw_zoom` znovu aplikuje UV cover mapování (`usaU/usaV`, `finU/finV`, `sfumaX/Y`, `raggio/raggioY`, alpha scaling old fotky) podle referenčního FluidWin výpočtu; non-stretch zoom tím nezkresluje cílový screenshot při startu a old vrstva se neroztahuje přes rostoucí mesh.
  - Capture race: `capture_window` nemá PrintWindow fallback pro screen-only okna; `on_location_change` plánuje refresh až po kontrole `suppressed`, `cancel_refresh_for` ruší pending i in-flight capture při startu animace/dragu, hidden capture se odkládá do odkrytí a kontrola okluze používá `visible_rect` (DWM stín sousedního okna už neblokuje screen capture).
  - Picker/overlay: otevírací picker už neposouvá vizuál mimo hit-test (slide jen při zavírání), `AffSender` je unbounded (nezahazuje Show/Hide/PreviewHide), aktivní overlay periodicky synchronizuje screen metriky přes `affianca_sync_screen`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (zoom max/restore, Win+Left snap, picker hover + klik layout=0 cell=0) měla všechny `snap`/`zoom`/`close` joby `completed=true`; dočasná instrumentace odstraněna, task `Running`; strict release gate ani instalace 17.537.0 neproběhly.
- **Hloubkový audit animací (4. kolo) – shutdown COM crash, picker, ghost animace, capture a Jelly/taskbar (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `renderer.rs`, `mod.rs`, `surface.rs`, `snap.rs`, `genio_gpu/api.rs`, `genio_gpu/viva.rs`):**
  - **Shutdown COM crash:** `desktop_loop` držel `IVirtualDesktopManager` až po `CoUninitialize()`; ukončení enginu padalo na `STATUS_ACCESS_VIOLATION`. Interface se nyní uvolní před `CoUninitialize`; engine se ukončuje čistě.
  - **Zoom:** `genio_draw_zoom` už nepřeskakuje hlavní vrstvu při `old_alpha >= 0.998` (`only_old`), takže při maximalizaci/roztažení staré fotky neprosvítá průhledný podklad.
  - **Ghost animace:** zničené minimalizované okno už nespustí Close animaci z pre-minimize fotky (`iconic` tracking i při vypnutém Genie); zrušené/zavřené okno bez Close jobu dostane supersede tombstone a nedohrává starou animaci.
  - **Open na pozadí:** okno zobrazené bez aktivace (`SW_SHOWNOACTIVATE`) se po 160 ms uvolní místo ~0,9 s neviditelnosti.
  - **Picker / foreground:** picker používá stejný anchor monitor pro geometrii i snap, Win+Z fallback míří na maximalizační tlačítko (`[W-92s, W-46s]`), změna foregroundu picker zavře a Win+Z pro nové okno otevře nový picker (místo spolknutí); overlay se zobrazí až po instalaci picker mouse hooku, raw fallback řeší zmeškaný hook a blokovaný `SendInput` picker zavře.
  - **Capture/Jelly/overlay/taskbar:** `capture_pointer_down` nemá PrintWindow fallback pro screen-only okna; `DesktopFade` přeruší běžící animaci i Jelly drag a po panice uklidí overlay; Jelly dt floor 1/1000 místo 1/240 (360/480 Hz); prázdné Affianca `shapes` vykreslí čistý průhledný frame místo starého pickeru; `WM_INPUT` jde do `DefWindowProc` kvůli cleanupu; `viva` spawn failure spadne na cached photo; `genio_stop_live` nastaví state -1; `restore_stale_snap` při `None` marker nemaže; taskbar UIA páruje i vertikální taskbar a fallback míří na primary monitor; restore bez `MINIMIZEEND` má 250 ms reveal guard.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib -- -D warnings` 0 varování, `cargo test --locked --lib` 202 passed / 1 ignored; live QA (zoom max/restore, snap, picker hover + klik layout=0 cell=0, background `SW_SHOWNOACTIVATE` okno viditelné bez layered bitu do 650 ms, minimalizované zničené okno bez Close animace, picker zavřený při změně foregroundu, Win+Z na novém okně otevřel picker, normální Close `completed=true`, opakované čisté ukončení enginu) prošla; dočasná instrumentace odstraněna, task `Running`; strict release gate ani instalace 17.537.0 neproběhly.

## 17.536.0
- **Oprava vzhledu modálních dialogů – tmavé čitelné Dark Glass pozadí místo světlého washed-out popupu (`MainWindow.StyledDialogs.cs`):**
  - `DialogModalCardBrush()` dříve používal `AcrylicBrush` s bílým `TintColor` a `TintOpacity=0`, `TintLuminosityOpacity=0`, `FallbackColor=white alpha 64`. Na tomto Windows se karta vykreslila jako světlý šedomodrý popup, na kterém bílý text a žlutý warning text ztrácely kontrast (screenshoty potvrzení změn a chybového dialogu „Některé změny se nepodařilo potvrdit“).
  - Nově se používá tmavý `ActiveGlassTheme.SurfaceTint` s `TintOpacity=0.78`, `TintLuminosityOpacity=0.22` a čitelným tmavým `FallbackColor` alpha 240, který se uplatní, když není dostupné živé acrylic. Stejnou kartu používají všechna potvrzovací, informační, progress i chybová modální okna.
  - Přidán sdílený kontrakt `IsReadableDarkDialogAcrylic` ověřovaný v `ValidateDialogLayoutSmoke` i `VerifyGlassSemanticSurfaceContractPhase`; `ui-holistic-audit.ps1` nově vyžaduje tmavý tint (`TintOpacity >= 0.60`, `TintLuminosityOpacity <= 0.45`) a fallback alpha >= 224 pro modal dialog, ostatní acrylic fallbacky zůstávají limitované alpha <= 112.
  - Ověřeno lokálním vizuálním náhledem `--exostenza-ui-smoke --keep-open --tweak-confirm-preview` v aktivním acrylic režimu i v simulovaném fallback režimu (tmavý `SolidColorBrush` alpha 240): dialog „Potvrdit změny“ má tmavé glass pozadí, čitelný bílý text i stav `VYP` a ladí se schváleným Dark Glass UI. Plný strict release gate 17.536.0 prošel (`EXIT=0`, `RELEASE_OK total=132,72s`, `UI_HOLISTIC_AUDIT_OK files=620 ... acrylicMaxAlpha=112 dialogFallbackMinAlpha=224`, `RELEASE_UI_SMOKE_BUNDLE_OK`, `RELEASE_FULL_SMOKE_OK`, `RUNTIME_SMOKE_OK`, `RELEASE_MANIFEST_OK`) a SHA-ověřený Desktop instalátor byl nainstalován (`INSTALL_EXIT=0`, HKLM i Program Files `17.536.0`).

## 17.535.0
- **Oprava Audio Enhancements na Windows, kde FxProperties povoluje jen `SetValue`, ne plný `KEY_WRITE` (`AudioEnhancementsTweakService*.cs`):**
  - Potvrzení změn na screenshotu selhávalo v `PreflightWriteAccessPhase` přes `Registry.LocalMachine.OpenSubKey(path, writable: true)`, protože .NET tím žádá plný `KEY_WRITE` (včetně `CreateSubKey/Delete`), i když ACL audio `FxProperties` klíče dává `QueryValues, SetValue` (Administrators/Users). Windows pak hlásil `SecurityException` a hlášku „Windows zablokoval přístup k chráněnému nastavení zařízení“.
  - Přidán `MinimalAudioRegistryAccess` s nativním `RegOpenKeyExW` access maskou `KEY_QUERY_VALUE | KEY_SET_VALUE | KEY_WOW64_64KEY`, `RegQueryValueExW`, `RegSetValueExW`, `RegDeleteValueW` a `RegCloseKey` v `using/Dispose`. Použit pro preflight, apply i restore; zachovává kontrolu konfliktu na stejném handle, DWORD validaci, rollback journal i chybové hlášky/bezpečnostní pravidla.
  - Read-only ověření na tomto systému: `OpenSubKey(writable:true)` na `Render\{0b12bc97-...}\FxProperties` a `Capture\{df79dab4-...}\FxProperties` vrací „Requested registry access is not allowed“, zatímco `RegOpenKeyExW` s `KEY_SET_VALUE | KEY_WOW64_64KEY` i `KEY_QUERY_VALUE | KEY_SET_VALUE | KEY_WOW64_64KEY` vrací `ERROR_SUCCESS` (bez zápisu). Živý registr nebyl měněn.
  - Ověřeno: `dotnet publish` Release win-x64 OK; plný strict release gate a smoke testy.

## 17.534.0
- **Bezplatná ochrana vlastních managed assembly přes Obfuscar 3.0.5 (MIT) v konzervativním režimu (`build-release.ps1`, `tools/Protect-ReleaseAssemblies.ps1`, `tools/Obfuscar`):**
  - Obfuscar 3.0.5 (MIT, aktivně udržovaný, vendorovaný v `tools/Obfuscar`) je zapojen jako release stage `assembly-protection` pro vlastní managed assembly `SpankyhoOptimizer.dll` a `SpankyhoOptimizer.Core.dll`. Režim: `HideStrings=true`, `OptimizeMethods=true`, `SuppressIldasm=true`, `AnalyzeXaml=true`; symbol renaming je záměrně vypnutý, protože WinUI XAML bindings a `System.Text.Json` record konstruktory závisí na jménech metadat (rename varianta v testu rozbila JSON deserializaci).
  - Build-release si drží čistý snapshot managed výstupů (`.cache/app-protect-clean`), protected cache (`.cache/app-protect-out` + stamp z hashe skriptu, nástroje a čistých DLL) a do payload fingerprintu zahrnuje hash skutečně zabalených protected DLL. Cizí DLL, nativní Rust/C++ binárky ani XAML se neobfuskují.
  - **Lokální měření:** Obfuscar string-only režim ~9,5-10,1 s; `SpankyhoOptimizer.dll` 3 095 040 → 3 399 680 B (+304 640 B), `SpankyhoOptimizer.Core.dll` 5 566 464 → 6 084 096 B (+517 632 B); dočasný build s chráněnými DLL naběhl na Overview za 405 ms. ConfuserEx 1.6.0 je na .NET 11/WinUI nepoužitelný (selhává resolving WinRT/.NET 11 závislostí); BLA vynecháno.
  - Ověřeno: lokální `Protect-ReleaseAssemblies.ps1` `PROTECTED_ASSEMBLY_OK` pro obě DLL, `RELEASE_ASSEMBLY_PROTECTION_TOOL_OK elapsedMs=10076`; plný strict release gate ověří chráněný build, installer i všechny smoke testy.

## 17.533.0
- **UI prewarm prvního sekčního hero + Debloat controls po prvním renderu (`MainWindow.ServicePrewarm.cs`, `MainWindow.Phases.cs`, `MainWindow.Debloat*.cs`):**
  - Měření studené navigace: `POWER_UI_PHASE mode=rebuild totalMs=27-29` s `POWER_BREAKDOWN heroMs=22-23 aiCallMs=3-4`; `DEBLOAT_UI_PHASE totalMs=31-38` (po 17.532). První volání `BuildModernSectionHero` / WinUI control factories na UI vlákně stálo ~20+ ms.
  - Po 900 ms na Overview (pouze normální launch, smoke běhy přeskakují) se v 7 Low-priority krocích předhřeje ikona, dashboard card, hero (uloží se jako `_prewarmedDebloatLoadingHero` pro okamžité použití při načítání Debloatu), Debloat DataTemplate, ItemsRepeater/StackLayout, TextBox a button factories. Každý krok je samostatný dispatcher turn (naměřeno 0-14 ms, celkem 20-40 ms), takže nevzniká jeden dlouhý startup hitch; při opuštění Overview se další kroky zruší.
  - **Lokální měření s dočasným nav hookem (odstraněn):** po prewarmu `DEBLOAT_UI_PHASE totalMs=21` (RowsMs 1, listMs 18) místo 31-38 ms a `POWER_UI_PHASE totalMs=6` místo 27-29 ms. Finální lokální build potvrdil `DEBLOAT_UI_PREWARM_OK stages=7 totalMs=39`; cache se čistí při invalidaci Debloat page/theme.
- **First-frame + frame p95/p99 instrumentace rendereru (`native/Spanky.RuntimeHost/src/window_animation/renderer.rs`, `window_animation/mod.rs`, `hook/mod.rs`, `hook/affianca.rs`, `logging.rs`):**
  - `Job` nese `queued_at` z hook `push`; renderer měří `firstFrameMs` od zařazení jobu po první prezentovaný frame a intervaly mezi framy pro všechny window motiony včetně Jelly. Při dokončení (i při interrupted dropu s již nakresleným framem) loguje pod performance modulem `WINDOW_FRAME_STATS motion=... frames=... firstFrameMs=... p50Ms=... p95Ms=... p99Ms=... maxMs=... completed=...` (nearest-rank percentily).
  - Instrumentace je aktivní jen při zapnutém runtime performance logování (`--perf`, `--perf-*`, `--trace`, smoke nebo `SPANKY_PERF_LOG=1`); v normálním provozu jen bool check bez alokace vzorků. Přidán `logging::performance_enabled()`.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` **215 passed / 1 ignored** (testy percentilů, disabled cesty, labelů a formátu `WINDOW_FRAME_STATS`).

## 17.532.0
- **Debloater: kulturní řazení aplikací mimo WinUI vlákno (`Services/InstalledAppService.Snapshot.cs`, `Services/InstalledAppService.Snapshot.Part02.cs`, `MainWindow.Debloat.cs`):**
  - Reálné launch měření instalované 17.531.0 (`--perf-run --open-section=debloat`, 3 běhy): `DEBLOAT_UI_PHASE state.RowsMs=13-16 listMs=29-38 totalMs=44-54 state.Apps=77`. Dočasný rozpad: `DEBLOAT_ROWS_BUILD sortMs=10-18 ms`, druhý a třetí sort ve stejném procesu 0 ms -> první použití LINQ `OrderBy` + `StringComparer.CurrentCultureIgnoreCase` (JIT/static init) blokovalo UI; samotná konstrukce 77 `DebloatRowViewModel` trvala jen ~2 ms. Shell 21-33 ms (template 4-6, repeater 4-8, search 4-11, button 4 ms), layout 11-12 ms.
  - `InstalledAppService` nyní publikuje display summary už seřazené stejným stabilním `OrderBy(DisplayName, StringComparer.CurrentCultureIgnoreCase)` na background scan/hydration cestách (`PublishCache`, `TryGetDisplaySnapshot`, `TryGetFreshSnapshot`, `AwaitDetailFlightAsSummaryAsync`); `MainWindow.GetDebloatRows` už na WinUI vlákně neřadí, jen mapuje na `DebloatRowViewModel`.
  - **Výsledek (lokální Release publish, 3 běhy):** `DEBLOAT_UI_PHASE totalMs=32/31/38`, `state.RowsMs=2`, `listMs=29/27/34` (proti 44-54 ms a RowsMs 13-16 ms). Pořadí aplikací zůstává stejné; `--debloat-cache-smoke` `EXIT=0` (`DEBLOAT_DISPLAY_HYDRATION_SMOKE_OK firstPaintMemory=true`).
  - Ověřeno: `dotnet publish` Release win-x64 OK, lokální launch perf log a debloat cache smoke; Rust beze změny.

## 17.531.0
- **UI profilace startu aplikace + odstranění duplicitního WinRT zápisu `ExtendsContentIntoTitleBar` (`MainWindow.OverviewDashboard.Gauge.Part02.Phases.cs`, `MainWindow.Part02.Phases.cs`):**
  - Reálné launch měření instalované 17.530.0 (`--perf-run --open-section=overview`, 3 běhy): `TITLEBAR_CUSTOM_THEME_APPLY colorsChanged=True extended=True totalMs=123-156 ms`, `TITLEBAR_ACTIVATE_SYNC extendMs=9-12 ms totalMs=15-20 ms`. Do perf-logu přidán rozpad: `setupMs` ~1 ms, `extendMs` 76-179 ms (první WinRT `ExtendsContentIntoTitleBar=true`), `colorsMs` 18-30 ms, `shapeMs` 1-6 ms.
  - `ActivateCustomTitleBarNowPhase` už znovu nezapisuje `ExtendsContentIntoTitleBar=true`, když už je aktivní (`wasExtended=True`); duplicitní WinRT zápis stál 9-17 ms UI vlákna. Po změně `TITLEBAR_ACTIVATE_SYNC extendMs=0`, `totalMs=5-7 ms` (lokální Release publish, 4 běhy).
  - Vyzkoušené a vrácené varianty: předaktivní extension (`preMs=104-154 ms`, `WINDOW_READY_MS` 445-593 ms místo ~300-375 ms) i per-property getter guard (všech 12 barev se lišilo, navíc ~10 ms režie) nebyly přínosem.
  - Profilace dalších fází: `MAINWINDOW_CTOR 77-244 ms` (shell 44-61 ms, configure 16-28 ms), `OVERVIEW_UI_PHASE 12-17 ms` (snapshotKickoff 7-10 ms, forget 2-5 ms), navigace `debloat 54 ms`, `power 24 ms`; bez dalšího bezpečného hotspotu v tomto kroku.
  - Ověřeno: `dotnet publish` Release win-x64 OK, lokální launch perf log; Rust beze změny (211 passed / 1 ignored z 17.530.0).

## 17.530.0
- **Async/off-hook capture periodických fotek přes vlastní vlákno `spanky-window-capture` (`window_animation/hook/mod.rs`, `window_animation/mod.rs`, `hook/affianca.rs`):**
  - Periodický refresh fotek popředí (`capture_window` = screen capture / PrintWindow fallback) i zoom refresh (`capture_window_direct` = PrintWindow) už neběží synchronně na WinEvent hook vlákně. Hook vlákno jen zařadí `CaptureRequest` (sync channel kapacity 4) a výsledek převezme přes `WM_APP_CAPTURE_DONE`; worker pošle `CaptureResponse` a teprve pak probudí hook vlákno, takže odpověď je vždy připravená.
  - Přidány `foreground_generation` / `zoom_generation` a `cancel_pending_refresh()`: pokud mezitím dorazí Zoom / Close / Minimize / Open / Destroy / Affianca snap, starý in-flight výsledek se zahodí a nemůže přepsat foreground cache předtranzitní fotkou. Foreground refresh se navíc aplikuje na `foreground` jen když je okno stále skutečný foreground root (`foreground_root_is`); jinak se fotka jen uloží do cache.
  - Při selhání spawnu worker vlákna zůstává synchronní fallback (`capture_now`). Worker dostává `stop` flag, při shutdownu se kanál zavře a vlákno se joinuje; `pending_active` drží aktivní timer i po dobu in-flight capture.
  - **Měření (dočasný testovací benchmark, medián 5 iterací, foreground Firefox 2568×1411, dva běhy):** screen capture **39,01 / 36,59 ms**, PrintWindow **40,03 / 39,97 ms**; synchronní capture blokuje probuzení message/hook vlákna **44,85 / 39,96 ms**, kdežto async worker nechá hook-like vlákno probudit se za **0,19 / 0,22 ms** při dokončení capture za 44,40 / 49,56 ms. Dočasný benchmark modul byl z kódu odstraněn.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.529.0
- **Prewarm i pro Affianca snap overlay + dřívější titlebar hover prewarm (`window_animation/snap_ui.rs`, `hook/mod.rs`, `hook/affianca.rs`):**
  - Měření opakovaného studeného startu Genio GPU ve stejném procesu: první init 362,21 ms, po teardownu další **195,95 ms / 161,06 ms**, teardown ~27-28 ms. Samotný prewarm při kliku proto stále nechával ~150 ms čekání; nyní se `prewarm_renderer()` volá už při vstupu kurzoru do titlebar/maximize zóny (`aff_check_hover_max`) a je throttlovaný na 1s, takže se ~160 ms inicializace překryje s pohybem kurzoru před klikem.
  - `AffSender` dostal atomický `prewarm` flag + wake; `spanky-window-affianca` renderer inicializuje svůj D3D11/DirectComposition overlay už při titlebar hoveru, `aff_drag_begin`, `aff_stacca_press` a `aff_picker_from_keyboard`, takže snap preview i layout picker po 30s idle nečekají na studený start.
  - Benchmark capture foreground okna (1459×796): screen capture ~11,7-15,9 ms, PrintWindow ~16,4-18,9 ms — zůstává synchronní kvůli přesné pre-transition fotce; tato část zůstává jako další možný prostor.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.528.0
- **Prewarm rendereru před animací — eliminace ~290 ms studené GPU inicializace z prvního snímku (`window_animation/renderer.rs`, `window_animation/hook/mod.rs`):**
  - Release benchmark `genio_gpu::genio_init` / `genio_shutdown` v tomto prostředí naměřil **289,85 ms** studený start D3D11/DirectComposition a **30,38 ms** teardown; po 30s klidovém teardownu tak první animace dříve čekala na inicializaci až ~290 ms před prvním snímkem.
  - `RendererTx` nově nese atomický `prewarm` flag + wake; renderer v klidu na jeho základě inicializuje GPU dřív, ještě než dorazí samotný `Job`. Prewarm se volá při potvrzeném titlebar/close kliku (`capture_pointer_down`), při `launch_zoom_like`, `begin_drag`, minimize start/end, open kandidátu a jako pojistka v `HookState::push`. Inicializace GPU se tak překryje s capture / čekáním na klik a první snímek animace nečeká na studený start.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.527.0
- **Raw Input místo trvalého globálního WH_MOUSE_LL + picker-only low-level hook (`window_animation/hook/mod.rs`, `renderer.rs`, `window_animation/mod.rs`, `win32.rs`):**
  - Běžný pohyb a tlačítka myši se nově čtou přes `RegisterRawInputDevices(RIDEV_INPUTSINK)` na skrytém okně vstupního vlákna (`WM_INPUT` / `GetRawInputData`). Z normální vstupní cesty tak zmizel synchronní globální `WH_MOUSE_LL` callback, který Windows volá pro každý pohyb myši.
  - `WH_MOUSE_LL` se instaluje už jen dočasně, když je vidět Affianca snap picker (kvůli spolknutí kliknutí do pickeru / kliknutí mimo picker); po zavření pickeru se ihned odhlašuje. `set_picker_rect` posílá vstupnímu vláknu `WM_APP_PICKER_MOUSE_HOOK`; Raw Input mezitím řeší pohyb (hover/LOCATIONCHANGE suspend), levé tlačítko (pre-capture `WM_APP_MOUSE_DOWN` a `WM_APP_MOUSE_UP` pro app drag) a ignoruje klik uvnitř pickeru.
  - Zachován fallback: pokud by se Raw Input registrace nepodařila, vstupní vlákno zaloguje `RAW_MOUSE_INPUT_UNAVAILABLE fallback=WH_MOUSE_LL` a vrátí se k původnímu trvalému low-level mouse hooku.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.526.0
- **Timer resolution už nikdy neměníme — Windows zůstává vždy na výchozím nastavení (`Spanky.RuntimeHost`, Compositor Guard, UI):**
  - Z Compositor Guardu kompletně odstraněna dynamická správa timer resolution: `TimerResolutionGuard`, `DESIRED_TIMER_100NS`, `TIMER_RELEASE_HOLDOFF_MS`, `should_release_timer`, `GuardConfig.enable_dynamic_timer_res`, blok 5e v `StabilityEngine::step`, uvolňování při restore a `TickMetrics.timer_res_active`.
  - `DynamicApis` už vůbec nenačítá ani nevolá `NtQueryTimerResolution` / `NtSetTimerResolution`; RuntimeHost tedy nemůže měnit systémové timer resolution. Stavový JSON dál obsahuje `"TimerResActive":false` kvůli zpětné kompatibilitě, UI badge „Timer 0.5 ms / Timer Idle“ i jeho bod v AI Smoothness skóre byly odstraněny.
  - Protože s výchozím timer resolution by `thread::sleep(2 ms)` mohlo spát až ~15,6 ms, přidán `HighResolutionWait` / `sleep_precise` nad `CreateWaitableTimerExW(CREATE_WAITABLE_TIMER_HIGH_RESOLUTION)` — jde o per-timer přesnost bez změny systémového timer resolution. Použito pro čekání na desktop switch, hold desktop fade a pre-drag polling Jelly.
  - **Mikrooptimalizace vstupního hooku:** low-level mouse hook si stav levého tlačítka udržuje atomicky z `WM_LBUTTONDOWN` / `WM_LBUTTONUP`; na každém `WM_MOUSEMOVE` už nevolá `GetAsyncKeyState` (dříve ~0,014 µs/event).
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.525.0
- **Dočasné pozastavení LOCATIONCHANGE hooku při čistém pohybu myši (`window_animation/hook/mod.rs`, `hook/affianca.rs`, `window_animation/renderer.rs`, `window_animation/mod.rs`):**
  - Windows posílají globální `EVENT_OBJECT_LOCATIONCHANGE` callback i pro každý pohyb kurzoru (`OBJID_CURSOR = -9`, `hwnd = 0`), i když je RuntimeHost hned zahazuje; při aktivním pohybu myši to byly stovky callbacků/s. Per-process ani per-thread filtr tyto eventy neodstraní, proto hook thread nyní globální `LOCATIONCHANGE` hook dočasně odhlašuje pouze během pohybu kurzoru bez stisknutého levého tlačítka.
  - Low-level mouse hook sleduje pohyb atomickým `mouse_activity_active` + `mouse_move_seq` a pošle jediné `WM_APP_MOUSE_ACTIVITY`; hook thread vede pohyb 120ms aktivitním timerem, po 120ms bez pohybu hook obnoví a jednou porovná sledované geometrie (`reconcile_tracked_geometry`).
  - Stisk levého tlačítka nebo klávesy hook okamžitě obnoví, podrží 180ms (`location_hook_hold_until`) a zavolá `reconcile_foreground_geometry`, takže maximize/zoom/snap/drag animace klikem, tažením i klávesnicí zůstávají zachované; po skončení pohybu se hook vrací a programové změny geometrie se doanimují. Hover polling je sjednocený s pohybovou aktivitou (120ms aktivitní kadence, 60ms dwell), klidový timer zůstává vypnutý.
  - **Syntetický benchmark před změnou (instalovaná 17.524.0, PID 14448):** 2000× `SetCursorPos` v 2ms rozestupu (4,05s pohybu, 4,55s okno) → `spanky-window-hook` **31,2 ms**, proces RuntimeHost 46,9 ms. Stejný benchmark bude změřen po instalaci.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored (rozšířen test `shared_input_state_tracks_picker_rect_and_drag_flag` o mouse-activity gate a stav location hooku).

## 17.524.0
- **Event-driven hover polling v Rust WinEvent hooku (`window_animation/hook/affianca.rs`, `window_animation/hook/mod.rs`, `window_animation/renderer.rs`, `window_animation/win32.rs`):**
  - Odstraněn trvalý 200ms klidový timer ve vlákně `spanky-window-hook` při aktivním snap takeover (dříve 300 probuzení/minutu i bez pohybu myši). Low-level mouse hook nyní na první `WM_MOUSEMOVE` pohybové epizody přes atomický příznak `hover_poll_active` pošle jediné `WM_APP_AFF_WAKE`; hook thread pak 60ms timerem sleduje pohyb / 450ms dwell nad maximize tlačítkem a po zastavení kurzoru timer zruší a příznak vyčistí (včetně re-read ochrany proti race).
  - `aff_forget_window` po zrušení cache kurzoru znovu krátce aktivuje hover poll, takže nové okno pod nehybným kurzorem se stále vyhodnotí. Chování snap pickeru, drag preview a klávesových zkratek zůstává stejné.
  - **Měření před změnou (instalovaná 17.523.0, klidový 60s per-thread odběr):** `spanky-window-hook` **109,4 ms/60 s** (0,18 % jednoho jádra); separátní 20s WinEvent counter v klidu zachytil jen 8 callbacků, takže většinu tvořil právě 200ms timer (300 ticků/min × ~0,36 ms).
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored (rozšířen test `shared_input_state_tracks_picker_rect_and_drag_flag` o atomický hover-poll gate).

## 17.523.0
- **Optimalizace Rust WinEvent hooku při pohybu oken (`window_animation/surface.rs`, `window_animation/hook/mod.rs`, `window_animation/mod.rs`):**
  - `TrackedWindow` nově nese `candidate_valid_until` (TTL 2 s): `EVENT_OBJECT_LOCATIONCHANGE` pro již ověřené kandidátské okno přeskočí drahý `is_candidate` průchod (IsWindow, GetAncestor, PID, styly, class name, layered atributy, visible/iconic, window rect, DWM cloaked) a po 2 s ho znovu ověří. Během tažení/animace okna (stovky LOCATIONCHANGE/s) to odstraní většinu Win32 volání.
  - Nový `is_location_candidate` (volaný až po kontrole iconic/cloaked) odstraní duplicitní `IsIconic`/`is_cloaked`; `on_location_change` už nevolá `IsIconic` dvakrát.
  - `class_name` už nealokuje `String` na každý `is_candidate`: nahrazeno stack-based case-insensitive `class_name_is_any` (64× u16 buffer) pro excluded class, CEF overlay, taskbar a WinUI/Tauri kontroly; `has_app_window_style` znovu nepoužívá `GetWindowLongPtrW(GWL_EXSTYLE)` v `is_hideable` (využije už načtený ex_style).
  - **Syntetický benchmark před změnou (17.522.0, 4000× SetWindowPos na testovací okno za 1,21 s):** RuntimeHost 156,2 ms CPU, z toho `spanky-window-hook` **125,0 ms** (~31 µs/event), `spanky-window-draw` 15,6 ms, `spanky-window-input-hooks` 15,6 ms. Stejný storm bude po instalaci znovu změřen.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.522.0
- **Dávka odlehčení RuntimeHostu (Compositor Guard, TaskbarGlass, health snapshoty, mouse hook):**
  - **Compositor Guard v klidu (`compositor_guard.rs`):** `IDLE_TICK_INTERVAL` zvýšen z 5 s na **15 s**; plný `NtQuerySystemInformation` snapshot se v klidu dělá ~10× méně často než každý 1,5s takt hlavní smyčky. Při hře nebo CPU load ≥ 20 % se okamžitě vrací 1s kadence, tray toggle vynutí okamžitý tick.
  - **TaskbarGlass (`taskbar_glass.rs`):** zdravě připojený taskbar už neskenuje `find_taskbars()` při každém 5s probuzení, ale jen každé druhé (~10 s); mrtvá cache / nenapojený shell / restart settle spustí scan okamžitě na nejbližším probuzení, takže Explorer restart je detekován do 5 s.
  - **Efemérní health snapshoty (`ai_system_types/storage.rs`, `smoothness.rs`, `smoothness/sample.rs`, `smoothness/service.rs`):** `ai-system-runtime-health.json` a `ai-system-smoothness.json` nově používají rychlý atomický `write_bytes_atomic_ephemeral` (bez `sync_data`; čtenáři stále vidí jen kompletní soubor) místo durable `ReplaceFileW` cesty, stejně jako ostatní stavové JSONy.
  - **Mouse hook (`window_animation/hook/mod.rs`):** `WM_LBUTTONDOWN` čte `picker_rect()` jednou místo dvou mutex locků na klik.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.521.0
- **Odlehčení periodického pollingu TaskbarGlass (`native/Spanky.RuntimeHost/src/taskbar_glass.rs`):**
  - Zdravě připojený TaskbarGlass už nebudí své vlákno každé 2 s; zavedena konstanta `IDLE_REFRESH_MS = 5000` (5s klidový refresh). Změny nastavení stále budí `SettingsDirWatcher` okamžitě, během restart settle nebo chybějícího attached zůstává rychlý `POLL_INTERVAL` 250 ms. Při každém probuzení proběhne kontrola živých cache a enumerace taskbarů, takže nové monitory i Explorer restart jsou detekovány do 5 s (dříve 4 s).
  - Profil před změnou (17.520.0, aktivní desktop, 30 s): `spanky-taskbar-glass` 125,0 ms/30 s při 15 probuzeních (8 účtovaných kvant); po změně ~2,5× méně probuzení.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.520.0
- **Odlehčení low-level input hooků při pohybu myši (`native/Spanky.RuntimeHost/src/window_animation/input_queue.rs`, `window_animation/hook/mod.rs`):**
  - `mouse_hook_proc` už nevolá `input_queue::is_blocked()` na každý `WM_MOUSEMOVE` ani jiný ne-buttonový event; blokaci kontroluje až uvnitř větve pro tlačítka (`WM_LBUTTONDOWN`/`WM_LBUTTONUP`/`WM_RBUTTONDOWN`/`WM_MBUTTONDOWN`), ostatní eventy jdou rovnou do `CallNextHookEx`. Chování při zaseknutém `SendInput` zůstává stejné.
  - `input_queue::is_blocked()` získal bezlockou rychlou cestu přes `AtomicBool IN_FLIGHT_ACTIVE` (true jen po dobu skutečného `SendInput` v sender workeru); mutex se bere jen když je batch skutečně in-flight.
  - Ověřeno: `cargo check --locked --lib` OK, `cargo clippy --locked --lib` 0 varování, `cargo test --locked --lib` 211 passed / 1 ignored.

## 17.519.0
- **Rychlejší atomický zápis efemérních stavových souborů (`native/Spanky.RuntimeHost/src/atomic_file.rs`):**
  - `write_bytes_atomic_ephemeral` (fan-agent-health.json každých ~5 s, fan-agent-heartbeat.txt každých 10 s, adaptive-power-runtime.json, compositor-guard-status.json, background-update state) nově zapíše temp soubor a atomicky ho přejmenuje jedním `MoveFileExW(MOVEFILE_REPLACE_EXISTING)` bez write-through místo transakčního `ReplaceFileW`; čtenáři stále vidí jen kompletní soubor. Durable `write_bytes_atomic` zůstává beze změny (`sync_data` + `ReplaceFileW`).
  - Release benchmark `write_bytes_atomic_ephemeral` (720 B, 300 iterací): **1 298,6 µs → 381,0 µs** na zápis (−70,7 %); durable větev beze změny.
  - Přidán test `ephemeral_and_durable_writes_replace_content_without_temp_leftovers`; `cargo test --locked --lib` 211 passed / 1 ignored, `cargo clippy --locked --lib` 0 varování.

## 17.518.0
- **Odlehčení Compositor Guardu v klidu (`native/Spanky.RuntimeHost/src/compositor_guard.rs`, `fan_agent/runtime.rs`, `fan_agent/runtime_tray.rs`):**
  - `CompositorGuardService::tick` nově rozlišuje aktivní zátěž (`game_active` nebo CPU load ≥ 20 %) s 1s intervalem a klidový stav s 5s intervalem (`IDLE_TICK_INTERVAL`). V klidu se tak plný proces/thread snapshot (`NtQuerySystemInformation`) neprovádí každý 1,5s takt hlavní smyčky, ale jen zhruba každých 6s; všechny ochrany (DWM priorita, affinity, IO/memory priorita, Minimized Eco, timer resolution, auto-pause, DWM heal) zůstávají aktivní a při hře nebo vyšším vytížení se kadence vrací na 1s. Přepnutí v tray okamžitě vynutí tick.
  - **Diagnóza před změnou (nainstalovaný 17.517.0, Ryzen 7 3700X):** 300s per-thread odběr: hlavní vlákno agenta 984,4 ms (0,327 % jednoho jádra), taskbar-glass 234,4 ms (0,078 %), celkem 1 452 ms (0,483 % jednoho jádra); release benchmark `NtScanner::snapshot_filtered_into` na živém systému (182 procesů) 1 338 µs.
  - Ověřeno: `cargo test --locked --lib` 210 passed / 1 ignored, `cargo clippy --locked --lib` 0 varování.

## 17.517.0
- **Interní refaktor Rust modulů bez změny chování:**
  - `Spanky.RuntimeHost`: `window_animation` rozděleno na `mod.rs` + `renderer.rs` + `hook/mod.rs` + `hook/affianca.rs`; `genio_gpu` na `genio_gpu/{mod,viva,api}.rs`; `compositor_guard/engine` na `engine/{mod,tunings}.rs`.
  - `Spanky.Installer`: `ui.rs` rozděleno na `ui/{mod,anim,paint}.rs`.
  - Ověřeno: `cargo check`/`cargo clippy` 0 varování v obou cratech, `cargo test --locked --lib` RuntimeHost 209 passed / 1 ignored, Installer 12 passed. Audit zbývajících C# P/Invoke potvrdil jen legitimní UI/GDI/tray/smoke vrstvu bez migrace do NativeCore.
- **Živé měření RuntimeHostu 17.516.0 (Ryzen 7 3700X, 14 logických jader):** klid 10 min = 0,81 % jednoho jádra (p95 3,08 %, max 25,92 %), pracovní sada 56,6 → 56,3 MB (peak 119,3 MB), handles 682 → 668; 14× minimize/restore vlastního okna (28 Fluid animací) = 2,30 % jednoho jádra (p95 11,84 %, max 22,51 %), pracovní sada 56,2 → 50,1 MB, handles 668 → 677.

## 17.516.0
- **Oprava mazání v USB / HID Cleaneru:** nativní `spanky_remove_disconnected_usb_hid_device` už na phantom devnodech nevolá `CM_Get_DevNode_Status` (vrací `CR_INVALID_REFERENCE` 13, takže každé zařízení skončilo jako `failed`); po čerstvém ověření, že instance není mezi připojenými a je mezi odpojenými, rovnou volá `CM_Uninstall_DevNode`. `GhostUsbService` nyní loguje i detaily chyb (`USB_HID_CLEANER_ERRORS`). Ověřeno živě na 3700X: nativní export vrátil `1` a odstranil odpojený devnode, read-only inventura klesla ze 47 na 45 položek.

## 17.515.0
- **Kompletní rework USB / HID Cleaneru (NativeCore, Worker, UI):**
  - **Oprava inventury:** cleaner už nečte jen třídu `USB` přes `pnputil`; nový nativní export `spanky_get_disconnected_usb_hid_rows_utf8` (ABI `0x000D9500`) vrací všechny odpojené USB i HID devnodes včetně třídy, názvu zařízení, výrobce a problem kódu, seřazené a s ošetřenými tabulátory/novými řádky. Fallback `pnputil /enum-devices /disconnected` filtruje obě sběrnice a neparsuje lokalizované popisky.
  - **Oprava odebrání:** UI už nepoužívá `pnputil /remove-device` přes `PrivilegedProcessRunner` (jedno UAC a jeden proces na zařízení); worker akce `disconnected-usb-hid-remove` nyní bezpečně odebírá dávku přes nativní `CM_Uninstall_DevNode` v jednom elevovaném workeru. Před každým během znovu ověří čerstvý seznam připojených i odpojených zařízení, přeskočí mezitím připojená zařízení, po odebrání ověří read-back a vrací odděleně odebrané / přeskočené / chybné položky s důvody. Chybějící `await` v dispatchi worker akce opraveno.
  - **Nové UI (Dark Glass bez změny stylu):** karty zařízení s odznakem USB/HID, názvem, výrobcem a instance ID; souhrn počtů USB/HID; potvrzení s jasným upozorněním, že připojená zařízení se neodeberou; průběh s možností zrušení, korektní výsledkový feedback (ověřeno / částečně / chyba) a detail chyb; obnova stránky a invalidace cache po každém pokusu. Persistentní cache zvýšena na `ghost-usb-v2` s JSONIgnore vypočtenými vlastnostmi.
  - **Ověřeno:** NativeCore `cargo test --lib` 922/922 (včetně nových testů filtru USB/HID prefixu a bezpečného formátování řádků), ABI test `0x000D9500`, živá read-only inventura na 3700X vrátila 47 odpojených USB/HID položek s názvy a výrobci; Debug build aplikace 0 chyb. Live odebrání nebylo při vývoji spuštěno (destruktivní akce pouze na výslovné potvrzení uživatele v UI).

## 17.514.0
- **Úplné vyřazení `System.Management` (WMI) z C# kódu a přechod zbývajících Win32 cest čistě na `Spanky.NativeCore`:**
  - Poslední čtení identity NIC vlastnosti (`MSFT_NetAdapterAdvancedPropertySettingData`) přesunuto do Rustu (`spanky_cim_read_nic_property_identity` v `cim_mutations.rs`), odstraněn mrtvý `GetMemoryCompressionScope`, starý `ManagementEventWatcher` fallback v `HardwareChangeMonitorService`, 61 nepoužitých `using System.Management;` i přímé `PackageReference` v `SpankyhoOptimizer.csproj` a `SpankyhoOptimizer.Core.csproj`.
  - Odstraněno ~1 350 řádků duplicitních C# Win32 `DllImport` fallbacků (`GpuNvmlUsageService`, `GpuPdhUsageService`, `DiskPdhUsageService`, `PdhNative`, `GTweakMemoryPurgeService`, `MemoryPressureService`, `CursorThemeService`, `CursorCommunityPackService`, `LianLiSlInfinityService`, `ContextMenuNativeActions`, `ReusableFileMetadata`, `UnelevatedProcessRunner`, `NativeTitleBarService`, `NativeSystemProbeService`), které už obsluhuje `Spanky.NativeCore.dll`.
- **Nový nativní Rust detektor zamčených souborů (`native/Spanky.NativeCore/src/file_locks.rs`):**
  - Přímá integrace Windows Restart Manager (`rstrtmgr.dll` z `System32`, RAII `RmEndSession`) pro bezpečné zjištění procesů držících zamčený soubor (`RustNativeCore.TryListFileLockingProcesses`).
- **10 nových bezpečných, 100 % vratných tweaků z auditu `Optimizer.exe` (`OptimizerExtraCatalog.cs`):**
  - **Systém:** periodická záloha registru (`RegBack`), vypnutí NTFS razítek posledního přístupu, UTC hardwarové hodiny pro dual-boot, odemčení zablokovaných systémových nástrojů (`TaskMgr` / `RegEdit` / `CMD` / `ControlPanel` / `Run`).
  - **Soukromí:** vypnutí Windows Ink Workspace, vypnutí sběru dat psaní a personalizace rukopisu, omezení telemetrie Microsoft Office a Visual Studio.
  - **Rozhraní:** vypnutí nálepek na ploše Windows 11, zobrazení všech ikon v oznamovací oblasti, skrytí „Přetypovat do zařízení“ z kontextového menu.

## 17.513.0
- **Další polish nativního Rust instalátoru (`native/Spanky.Installer/src/ui.rs`):**
  - **Plynulé 60 FPS mikro-animace (0 % CPU v klidu):** fade-in okna při startu, hladké klouzání a barevná interpolace skleněných přepínačů, plynulý doběh progress baru s animovaným světelným shimmerem a dýchající aurou loga (se zelenou aurou po dokončení).
  - **Plná Windows interakce a přístupnost:** `TrackMouseEvent`/`WM_MOUSELEAVE` (hover nikdy nevisí po opuštění okna), `WM_LBUTTONUP` + `SetCapture` s vizuálním stiskem (+1 px), klávesnicová navigace (`Tab`/`Shift+Tab` s focus ringem, `Enter`, `Space`, `Esc`), dynamické přepočítání při `WM_DPICHANGED` a živý ukazatel průběhu na hlavním panelu Windows (`ITaskbarList3`).
  - **Čistší typografie a sklo:** automatické zkracování dlouhých cest s výpustkou (`…`) u tlačítka `Změnit` a jemnější horní skleněný odlesk na 23px okraji okna.

## 17.512.0
- **Skutečná per-pixel průhlednost a 23px zaoblené rohy v nativním Rust instalátoru (`native/Spanky.Installer/src/ui.rs`):**
  - Přechod z neprůhledného `ID2D1HwndRenderTarget` na `WS_EX_LAYERED` + `ID2D1DCRenderTarget` (32bit premultiplied BGRA DIB) + `UpdateLayeredWindow(ULW_ALPHA)` s antialiasovanou 23px zaoblenou maskou (`CreateRoundedRectangleGeometry` + `PushLayer`) — přesně podle chování `AllowsTransparency="True"` původního `ModernInstaller.xaml` (`~72%` obsidian-glass průhlednost nad plochou i okny za instalátorem).

## 17.511.0
- **Věrné sjednocení nativního Rust instalátoru (`native/Spanky.Installer/src/ui.rs`) se schváleným Dark Obsidian Glass designem (`ModernInstaller.xaml`):**
  - Přidán plný Windows 11 DWM Acrylic blur (`DwmExtendFrameIntoClientArea(-1)` + `SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND, 0x14ED880B)` + `D2D1_ALPHA_MODE_PREMULTIPLIED`) a per-monitor DPI škálování.
  - Rozvržení přesně sladěno 1:1 s `ModernInstaller.xaml`: minimální hlavička `Glass Optimizer Setup`, centrovaný `70×70` squircle podstavec loga + `Připraveno k instalaci`, centrovaná `476px` frosted karta s vektorovými ikonami (složka, monitor, play), pilulkou `Změnit` a gradientními přepínači, centrované CTA `Nainstalovat` + `Zrušit` + patička, celoplošná průběhová obrazovka s `44px` procenty a 3krokovým stepperem (`1. Příprava` → `2. Instalace` → `3. Hotovo`) a obsidian chybový overlay.
- **Spolehlivost registrace a prvního spuštění v `native/Spanky.Installer/src/registration.rs`:**
  - `uninstall.ps1` se zapisuje s UTF-8 BOM + CRLF (funguje bezchybně jak v PowerShellu 7, tak ve vestavěném `WindowsPowerShell\v1.0\powershell.exe`).
  - `provision_hardware_bridge` přidává 1 krátký retry (`1,5 s`) při přechodném `exit=42` po prvním zápisu nového `SpankyhoOptimizer.RuntimeHost.exe`.

## 17.510.0
- **Čistý nativní Rust instalátor (`native/Spanky.Installer` → `Glass_Optimizer_Setup_Compact.exe`):**
  - Kompletní náhrada WPF/.NET instalátoru čistým nativním Rust EXE bez závislosti na `.NET 11 Desktop Runtime` (spustí se okamžitě i na čistých Windows a sám bezpečně stáhne, SHA-512 ověří a doinstaluje `.NET 11 Runtime` i `WebView2` pro hlavní aplikaci).
  - Nativní Dark Obsidian Glass rozhraní v Direct2D/DirectWrite + DWM (`712×486` se škálováním pro menší displeje, duální aura, squircle logo, caption kapsle, frosted karta nastavení s nativním COM `IFileOpenDialog`, gradientní přepínače, fázová pilulka, 8px progress bar, 3krokový stepper, chybový overlay i `UpdatePopupWindow` pro `--update-from`).
  - Streamovací Zstd + TAR extrakce se všemi bezpečnostními guardy (`SPANKY_ZSTD_V1`, zákaz symlinků/reparse pointů, atomické `CREATE_NEW`), transakční staging + destination-bound backup/rollback, COM `IShellLinkW` zástupci, `HKLM` Uninstall registrace, ACL hardening `ProgramData` a tamper-ověřitelný `SPANKY_PAYLOAD_TAIL_V1` footer.
- **Nativní Rust release nástroje (`native/Spanky.ReleaseTool`):**
  - Sloučení `PayloadPacker` (multithreaded `libzstd` + deterministický TAR) a `UpdateSigner` (Windows CNG `BCrypt*` RSA-3072 PSS-SHA256) + `embed-payload` do jediné nativní Rust CLI binárky zapojené do `build-release.ps1` a `build-installer-compact.ps1`.
- **Přesun kontroly aktualizací na pozadí do `Spanky.RuntimeHost` (`background_update.rs`):**
  - Periodická kontrola GitHub releasů běží nativně přes WinHTTP v již běžícím `Spanky.RuntimeHost` a automaticky odstraňuje starý `.NET` záznam `GlassOptimizerBackgroundUpdate` z `HKCU\Run` (konec zbytečného cold startu `.NET` při přihlášení do Windows).
- **Převod zbývajících WMI mutací a JobObject cleanupu do `Spanky.NativeCore` (`system_restore.rs`, `cim_mutations.rs`, `process_job.rs`) + úklid C# P/Invoke fallbacků:**
  - Nativní `SRSetRestorePointW` (`srclient.dll`), přímé COM `IWbemServices` mutace pro `PS_MMAgent`, `MSFT_NetAdapterBindingSettingData` (včetně read-backu a rollbacku) a `Win32_ComputerSystem.AutomaticManagedPagefile`, a Win32 `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE` pro `ProcessRunner` i `ElevatedWorkerProcessService`.
  - Odstranění duplicitních ručních Win32 P/Invoke fallbacků z `AuthenticodeVerifier` a `AiOptionalPrinterUsageProbe`.

## 17.509.0
- **Oprava občasně vynechané Fluid animace při minimalizaci oken (`window_animation/mod.rs`):**
  - Odstraněn závod mezi `EVENT_OBJECT_LOCATIONCHANGE` a `EVENT_SYSTEM_MINIMIZESTART` – `on_location_change` dříve při rychlém přepnutí `IsIconic(hwnd)` nastavil `entry.iconic = true` ještě před doručením `MINIMIZESTART`, takže `on_minimize_start` animaci chybně přeskočil jako duplicitní. Deduplikace `MINIMIZESTART` nově používá samostatnou mapu `last_minimize_at` (`350 ms`) oddělenou od OS příznaku `tracked.iconic` a při přepnutí popředí si `capture_now` uchovává snímek i pro právě skryté okno.
- **Modernější Dark Glass instalátor (`installer/ModernInstaller.xaml`, `InstallerWindow.*.cs`):**
  - Přepracovaný vizuál v hlubším obsidian-glass stylu s jemnou duální aurou, 1px skleněným lemem, vyvýšeným squircle podstavcem ikony, hlavičkou s ikonou aplikace a vlastními kapslemi pro minimalizaci/zavření (červený hover na zavření).
  - Nastavení (`Umístění aplikace`, `Zástupce na ploše`, `Spustit po instalaci`) sdruženo do společné frosted-glass karty s vektorovými ikonami, hover odezvou řádků, pilulkovým tlačítkem `Změnit` a gradientními přepínači; hlavní CTA `Nainstalovat` má gradient, jemný lesk a záři.
  - Průběh instalace (`EfficiencyCard`) nově zobrazuje fázovou pilulku (`PŘÍPRAVA` / `INSTALACE` / `HOTOVO`), zářící 8px progress bar, živý 3krokový indikátor (`1. Příprava` → `2. Instalace` → `3. Hotovo`) a plynulý crossfade mezi stavy.
  - Chybový sheet (`ErrorOverlay`/`ErrorCard`) rozmazává pozadí (`Gaussian BlurEffect`), přidává výstražnou ikonu, přehledný rámeček shrnutí a opravuje oříznutý popisek tlačítka `Zkusit znovu` (šířka `119 → 144 px`).

## 17.508.0
- **Kompletní přepis GPU overlaye Fluid animací do čistého Rustu (`genio_gpu.rs`):**
  - Celý C++ renderer `spanky_genio.cpp` byl nahrazen čistým Rustem (`native/Spanky.RuntimeHost/src/window_animation/genio_gpu.rs`) nad již používanou crate `windows 0.62.2` (D3D11, DXGI, DirectComposition, HLSL `OnceLock` bytecode cache, `NonRudeHWND`, zero-copy WGC `viva` s `Arc`/`Mutex`, zero-alloc per-frame stack pole a znovupoužitelné scratch buffery s uvolněním při 30s idle teardownu); odstraněna závislost na `clang-cl`/`lld-link` z `build.rs` pro Fluid animace.
- **Oprava všech chyb způsobujících dvojité animace a probliknutí u Fluid animací (`window_animation`):**
  - **Konec závodu s nativní DWM animací:** zachycení `EVENT_OBJECT_CREATE` potlačuje nativní Windows přechody (`DWMWA_TRANSITIONS_FORCEDISABLED`) ještě před `ShowWindow`; paměťová sada `disabled_transitions_set` zaručuje rychlou kontrolu a bezpečný úklid i napříč procesy.
  - **Konec dvojité expozice a švu při zoom/maximalizaci:** `genio_draw_zoom` mapuje starý i nový snímek na celou deformační klec (`UV 0..1`) s jednotným poloměrem rohů v pixelech obrazovky; `zoom_old_alpha` drží čistý původní snímek do `t = 0,55` a plynule přechází na nový v intervalu `0,55..0,90`; `launch_zoom_like` a `aff_key_zoom` skrývají okno ještě před pomalým zachycením snímku či `SC_MAXIMIZE`/`SC_RESTORE` (konec skoku okna před letem); pro WinUI/akryl (`prefers_screen_capture_only`) se už nespouští degradující `PrintWindow` refresh.
  - **Konec dvojitého spouštění animací:** `on_location_change` už nemaže minimalizovaná ani `cloaked` okna z `tracked`, `EVENT_SYSTEM_FOREGROUND` spouští `Open` jen pro nově vytvořená okna (`recent_created`), `MINIMIZESTART`/`MINIMIZEEND` mají deduplikaci (`450 ms`), per-window `suppress_location` chrání po open/restore/zoom/snap, odstraněn duplicitní `SC_RESTORE` při dvojkliku na titulkovou lištu maximalizovaného okna, drag-to-top používá plynulý `Motion::Snap` místo zpětné 110ms anticipace a potvrzený snap okamžitě skrývá preview (`AffCmd::PreviewHideImmediate`).
  - **Plynulý renderer a Jelly tah bez zdvojení:** deduplikace odložených jobů na `hwnd`, žádné zahazování `DesktopFade`, plynulá návaznost bez 1-framového bliknutí overlaye, kontrola `window_job_superseded` před vykreslením/odkrytím, skrytí skutečného okna po 1. vykresleném framu Jelly (místo 3 framů dvojitého okna), sledování cíle i při doběhu Jelly, zkrácený reveal crossfade bez 305ms dvojitého stínu a vyčištění swapchainu přes `svuota()` při `alpha <= 0,002` i po změně rozlišení.

## 17.507.0
- **Oprava problikávání ikony oznámení (zvonečku) v trayi při maximalizaci/minimalizaci okna:**
  - Celoobrazovkové transparentní DirectComposition overlaye (`SpankyMotion.Genio` a `SpankyMotion.Affianca`) v `spanky_genio.cpp` nově nastavují vlastnost okna `NonRudeHWND` (s úklidem v `chiudi()`), takže Windows 11 `RudeWindowManager` / Focus Assist je už nedetekuje jako fullscreen aplikaci a při minimalizaci, maximalizaci, otevření, zavření či snapování oken neproblikává ikona zvonečku Nerušit v trayi.
- **Další optimalizace `RuntimeHost` a `TaskbarGlass`:**
  - **GPU/CPU overlay rendering (`spanky_genio.cpp`):** jednorázová cache HLSL shader bytecode (žádná opakovaná `D3DCompile` po 30s idle teardownu), zero-alloc per-frame kreslení přes stack pole (`disegna`, `draw_zoom`), znovupoužitelné scratch buffery (`gUploadScratch`, `gJellyScratch`) s uvolněním v idle teardownu.
  - **`TaskbarGlass` (`taskbar_glass_hook.cpp`, `taskbar_glass.rs`):** samostatný příznak `fillDirty` obnovuje při maximalizaci/minimalizaci jen `BackgroundFill` bez zbytečného přegenerování `Stroke`/layoutu; `find_taskbars()` převedeno z O(N) `EnumWindows` na O(počet monitorů) `FindWindowExW`; idle interval prodloužen na `2000 ms` s 0ms událostní reakcí přes `SettingsDirWatcher`.
  - **`window_animation` / `lianli_hid` / `fan_agent`:** delší idle interval `controller_loop` (`2000 ms`), atomický `MARKER_MAY_EXIST` bez periodického `is_file()` v `snap.rs`, bezalokační `Arc<[u16]>` HID path cache, jednorázové čtení `HIDP_CAPS` a cachovaná `PathBuf` profilu ventilátorů.

## 17.506.0
- **Eliminace zbytečných diskových čtení `RuntimeHost` v klidu:**
  - `taskbar_glass` a `window_animation` nově sdílejí asynchronní `SettingsDirWatcher` nad `ReadDirectoryChangesW` s filtrem přesných jmen souborů v RAM, 50/150ms debounce slučováním a metadata cache (`(modified, len)`). Periodické zápisy podadresáře `FanAgent\` už nespouštějí opakované čtení konfiguračních souborů v `%LOCALAPPDATA%\SpankyhoOptimizer`.

## 17.505.0
- **Kompletní audit chyb, paměťové bezpečnosti a idle výkonu (Rust + C++ + C# + instalátor):**
  - **Výrazné snížení idle zátěže `RuntimeHost` (RAM, vlákna, SSD I/O, časovač):** oba D3D11/DirectComposition overlaye (`SpankyMotion.Genio` a `SpankyMotion.Affianca`) se nově inicializují až při animaci a po 30 s klidu se uvolní; cache snímků oken snížena na max. 8 s 60s TTL; 250ms/260ms polling souborů nahrazen událostním `FindFirstChangeNotificationW` + atomickou cache (0 diskového I/O v klidu i v `WH_KEYBOARD_LL`); efemérní status/heartbeat JSONy už nevolají `FlushFileBuffers` každých 5–10 s; HID cesta Lian Li je cachována; práh 0.5 ms systémového časovače v `CompositorGuard` je normalizován počtem logických jader, takže neběží zbytečně v klidu.
  - **Opravy stability a bezpečnosti v `explorer.exe` a `RuntimeHost`:** odstraněn UAF/race v `Tap::SetSite`, doplněny top-level `try/catch` guardy, thread-safe 256 KB strop pro `SpankyTaskbarGlassHook.log` a PID guard v `OnHostExited`; `AddRef`/`Release` na `ID3D11Device*` ve sdílené WGC frontě a oprava záporného `D3D11_BOX` v `spanky_genio.cpp`; odstraněn shutdown deadlock v `ForegroundHook`, re-entrancy aliasing UB v `WM_TRAY_SHUTDOWN` a opravena rotace logů (`optimizer.1.log`); 0 varování Clippy v obou Rust cratech.
  - **FFI bezpečnost a opravy v `Spanky.NativeCore`:** zarovnané `Vec<u32>`/`Vec<u64>` buffery (`ver_info`, `scm_query`, `net_adapters`, `cpu_topology`, `authenticode`), `ManuallyDrop<BSTR>` + `SAFEARRAY` RAII guard, `Arc<ScmConnect>`, ochrana před smyčkou `ERROR_MORE_DATA` v registru, oprava KiB kapacity SMBIOS DIMM, uvolnění `nvml.dll` v `shutdown()`, `catch_unwind` na FFI hranicích a bezalokační `clean_field()` + přímé binární agregace procesů.
  - **Opravy v C# a instalátoru:** opraven unmanaged `CoTaskMemAlloc` leak u `WinVerifyTrust`, nefunkční in-memory cache v `TcpGlobalStateService`, trvale zaseknutý `WindowsBuildRevalidationService` (`Pending: true`), únik `RegistryKey` při výjimce, lost-wakeup v `LogService`, neomezené `WaitForExit()` v `NativeNicTuningService`, plné cesty v `System32`/`Windows` pro elevovaný odinstalátor a kontextové menu a `InvariantCulture` v telemetrii a parsování.

## 17.504.0
- **Oprava zamrzání vstupu, `RuntimeHost` overlay oken a `TaskbarGlass` hover flyoutů:**
  - **Responzivní overlay okna (`SpankyMotion.Genio`, `SpankyMotion.Affianca`):** oba DirectComposition renderer thready nově čekají přes `MsgWaitForMultipleObjects` (`QS_ALLINPUT`) a pumpují Win32 zprávy (`PeekMessageW`/`DispatchMessageW`), takže už nikdy nezůstávají ve stavu `IsHungAppWindow=True`, nevznikají DWM `Ghost` okna a neblokují `HWND_BROADCAST`.
  - **Izolace globálních `WH_MOUSE_LL` / `WH_KEYBOARD_LL` hooků:** nízkoúrovňové hooky myši a klávesnice běží na vlastním ultra-lehkém vlákně (`spanky-window-input-hooks`) odděleně od `SetWinEventHook`, cross-process UI Automation proti `explorer.exe` a `PrintWindow`; před `PrintWindow` (40 ms) i UIA dotazem na taskbar (35 ms) se nově ověřuje odezva okna.
  - **`TaskbarGlass` hook (`taskbar_glass_hook.cpp`):** vyloučeno nechtěné zachytávání náhledových flyoutů (`HoverFlyoutBackgroundControl` / `Taskbar.FlyoutFrame`) a zastavení předchozího hover `Storyboard`u před spuštěním nového na tlačítku Start i v tray pilulce.

## 17.503.0
- **Oprava opakovaného `kMsgReapply` a leaku hover handlerů v `TaskbarGlass` hooku:**
  - `taskbar_glass_hook.cpp` nově hlídá, zda se styl (`radius`, `border`, `height`) skutečně změnil, takže aktualizace hodin a ikon v trayi už znovu nevytvářejí brushe ani nepřepisují layout/styly.
  - Opraven leak `PointerEntered`/`PointerExited` handlerů a `ScaleTransform` na tlačítku Start (přidán `hoverAttached` guard a řádný detach + obnova `RenderTransform`/`RenderTransformOrigin` a `VerticalAlignment`).
  - `EnsureTrayDivider`/`RemoveTrayDivider` chráněny přes `g_applying` a `SizeChanged` callback se během vlastních změn nebo vypnutého efektu ignoruje.

## 17.502.0
- **2 nové bezpečné Windows 11 26H2 tweaky (z `Raphire/Win11Debloat`):**
  - **Skrýt jméno a fotku ve Start menu** (`ui.start.hideuser`, `HideUserInformation=1`, build 26200+ / 25H2/26H2) — nahradí jméno a profilovou fotku generickou ikonou; po kliknutí se detaily účtu dál zobrazí.
  - **Vypnout přednačítání Průzkumníka** (`ui.explorer.nopreload`, `ShouldPrelaunchFileExplorer=0`) — zakáže přednačítání File Exploreru na pozadí.

## 17.501.0
- **Kompaktní a sjednocené velikosti karet napříč všemi sekcemi aplikace:**
  - **Klasické tweak karty** (`GPU`, `Úložiště`, `Síť`, `USB`, `UI`, `Explorer`, `Audio`, `Hry`): odstraněna pevná výška `MinHeight 68`, zmenšena ikona (`38 → 30`), odsazení (`14,11 → 11,6`), mezery (`6 → 4`), texty omezeny na 1 řádek s ellipsis (plný detail zůstává v tooltipu).
  - **Sdílené kontejnery, `ActionCard`, dlaždice, `Themes`, `Defender`, `AI` i `Glass Taskbar`:** utaženo odsazení i poloměry rohů na jednotný kompaktní Dark Glass vzhled (bez nafouklých mezer a přerostlých ikon `50×50` / `MinHeight 86`).

## 17.500.0
- **Oprava chybějící tray ikony po restartu Exploreru:**
  - Přidán `ChangeWindowMessageFilterEx(..., TaskbarCreated, MSGFLT_ALLOW, null)` v Rust `RuntimeHost` i záložním C# `FanTrayIconService`, takže elevovaný agent dostává `TaskbarCreated` z neelevovaného `explorer.exe` i přes UIPI a ikonu okamžitě obnoví.
- **Automatická obnova Glass Taskbaru po restartu Exploreru:**
  - `taskbar_glass.rs` detekuje změnu PID Exploreru, vyčistí starou cache a po ~2 s znovu aplikuje průhledné pilulky (`fill`, `gap`, `radius`, `border`) na všech monitorech bez nutnosti ručního přepínání.

## 17.499.0
- **Taskbar Glass `v33` — živá intenzita světelného lemu pilulky:**
  - Do karty **Glass Taskbar** přidán posuvník **Intenzita lemu pilulky** (`0–100 %`, výchozí `100 %`, rychlé volby `0 / 35 / 65 / 100 %`, ukládání do `taskbar-border.txt`, `kMsgSetBorder`). Při `0 %` se rámeček obou pilulek úplně skryje; změna se aplikuje živě bez restartu Exploreru.
- **Výkonnostní a bezpečnostní úklidy `AdaptivePower` / ManniX:**
  - Přidána hot-path cache tabulek profilu v C# (`TryGetProfileRows`), která odstraňuje opakované FFI parsování a alokace.
  - Zpřísněna validace nezáporných hodnot a provenance znaků v C# i Rust parseru tabulek.
  - Sjednocen fallback `ResolveExpectedProfileTargets` s `ResolveProfileTargets(RuntimeMode.Balanced)`.
  - Sanitizován CLI audit refusal log (`sanitize_log_field`) proti řídicím znakům.

## 17.498.0
- **Taskbar Glass `v32` — zaoblení pilulky, symetrický pravý tray padding a `FileVersion`:**
  - Do karty **Glass Taskbar** přidán živý posuvník **Zaoblení pilulky** (`0–28 px`, výchozí `22 px`, presety `0 / 8 / 14 / 22 / 28 px`) ukládaný do `taskbar-radius.txt` (`kMsgSetRadius`, `WM_APP + 8`).
  - Symetričtější vnitřní odsazení pravé tray kapsle (`Padding 12,0,16,0` při zaoblení ≥ 14 px) pro čistý odstup hodin a zvonku oznámení od zakulacení.
  - Do `SpankyhoOptimizer.TaskbarGlass.dll` vložen `VERSIONINFO` (`FileVersion`/`ProductVersion`) přímo z `build.rs`.
- **Sloučení jedno-položkových skupin v `Systémové tweaky` a hover efekt:**
  - 24 jedno-položkových kategorií sloučeno do logických celků (`Zabezpečení & obnova`, `Boot, napájení & odezva`, `Hardware & zařízení`, `Audio & vstup`) — výrazně kratší a přehlednější stránka bez ztráty jediného přepínače.
  - Přidán lehký zaoblený `PointerEntered`/`PointerExited` hover efekt na virtualizovaných řádcích (`ItemsRepeater.ElementPrepared`/`ElementClearing`, bez alokací a bez zásahu do `CardBackground` vazby).
- **Kompaktnější šablony `Po spuštění` a `Plánovač úloh` (`App.xaml`):**
  - Zmenšeno odsazení z `12,16` na `12,9`, utažen `Spacing` i `ToggleSwitch` (`46×28`) a texty omezeny na 1 řádek s ellipsis.
- **Synchronizace veřejného `README.md` na GitHubu** pro `v17.498.0`.

## 17.497.0
- **Kompaktní a vyvážené karty v sekci `Systémové tweaky` / `Soukromí` (oprava obřích dvojitých karet a prázdných mezer):**
  - Odstraněno dvojité ohraničení (`TweakVirtualRowTemplate` uvnitř `CreateVirtualGroupExpander`): vnitřní řádky jsou nyní ploché a kompaktní (`BorderThickness 0`, `Padding 4,5`, bez `MinHeight 64`, popis na 1 řádek s ellipsis, plný detail v tooltipu).
  - Zmenšena vnější skupinová karta (`CornerRadius 14`, `Padding 14,6,14,7`, utažený header `Margin 0,0,0,2`, `Padding 2,2,2,4`) při zachování typografického kontraktu `UiGroupTitleSize`/`UiRowTitleSize`/`UiDescriptionSize`.
  - Opraveno nevyvážené řazení do 2 sloupců (`AttachVirtualGroup` počítal počet skupin místo jejich výšky): přidáno stabilní LPT vyvažování podle `počet řádků + režie karty`, takže oba sloupce končí přibližně stejně vysoko bez obřího prázdného prostoru pod `Obnova systému`.
- **Synchronizace fallback šablony `TweakVirtualRowTemplate` (`UiResourceService.cs`)** s `App.xaml` a **úklid `STATE.md`**.

## 17.496.0
- **Nastavitelná šířka mezery mezi taskbarem a trayem (Taskbar Glass v31):**
  - Do karty **Glass Taskbar** přidán živý posuvník **Mezera mezi taskbarem a trayem** (`0–80 px`, výchozí `14 px`, rychlé volby `0 / 8 / 14 / 24 / 40 px`). Změna se projeví okamžitě bez restartu Exploreru a ukládá se do `taskbar-gap.txt`.
- **Kompaktní jednotné karty v sekci `Systémové tweaky` (`TweakVirtualRowTemplate`):**
  - Opraveny obří roztažené karty: převedeny na jednotné zaoblené Dark Glass karty (`CornerRadius 10`, `BorderThickness 1`, `Margin 6 px`, `MinHeight 64`), omezený titulek (1 řádek), popis (2 řádky) i sloučený kompaktní stavový řádek (`Status` + `Meta` na 1 řádek s ellipsis, celý text v tooltipu).

## 17.495.0
- **Taskbar Glass v30 — skutečné oddělení taskbaru a pravé tray pilulky (bez blikající tečky):**
  - Odstraněna blikající zelená tečka u traye.
  - Pravý `SystemTrayFrameGrid` je nyní stylovaný jako **samostatná zaoblená dark-glass kapsle** (`CornerRadius 22`, specular lem, plynulý hover zoom `1.025×`) a hlavní levý taskbar (`BackgroundFill`) končí před ní s **reálnou průhlednou mezerou (`+14 px`) na tapetu**, dynamicky synchronizovanou při změně šířky traye. Celé názvy programů zůstávají zachovány.

## 17.494.0
- **Taskbar Glass v29 — varianta D (True Pill Labeled + Status Dot + hover animace):**
  - Hlavní taskbar přepnut na plně zakulacenou pilulku (`RadiusX/Y = 22`, `Margin{10, 1, 10, 4}`, jemný cyan→emerald lem) při plném zachování textových popisků programů.
  - Pravá tray část dostala zaoblenou dark-glass kapsli s pulzující neonově zelenou stavovou tečkou (`#00E676`) a plynulými GPU-akcelerovanými hover animacemi na tlačítku Start (`CornerRadius 18`, zoom `1.07×`) i tray panelu (`1.03×`).

## 17.493.0
- **Syté barevné animace a rework sekce `Systémové tweaky`:**
  - Všechny animované emblemy, shimmer progress bar a akcentové pruhy převedeny z vybledlých neutrálních barev na syté 2-barevné gradienty podle sekce (Power cyan→emerald, GPU violet→magenta, Defender emerald→teal, Storage blue→cyan, Network indigo→cyan, AI violet→cyan, System cyan→violet, Debloat/Startup amber→coral).
  - Sjednocena sekce `Systémové tweaky`: zaoblené karty s jednotnými rozestupy, pevná šířka sloupce `ON`/`OFF` (přesné zarovnání přepínačů), smaragdové zvýraznění `ON`, jednotná výška a omezení dlouhých popisů na 2 řádky, gradientový akcent u nadpisů skupin.

## 17.492.0
- **Sjednocený vizuální a animační upgrade všech sekcí + čistý Gaming Power Plan:**
  - Všechny sekce nově sdílí kompaktní Dark Glass hlavičkovou kartu s animovaným vektorovým emblemem (pulzující halo, rotující segmentovaný kruh, ikona podle sekce), svislý akcentový pruh u podnadpisů (`BuildFlatSectionHeader`) a plynulé GPU-akcelerované zobrazení karet (`BuildDashboardCard`).
  - V sekci `Gaming Power Plan` odstraněna sekce `Pokročilé volby` a přidán animovaný Power Core emblem, světelný shimmer efekt přes progress bar a minimalistické vektorové ikony u `PROFIL`, `ODCHYLKY` a `CPU ŘÍZENÍ`. Logika napájecího plánu a `PowerPlanGuardService` beze změny.

## 17.491.0
- **Rework sekce Gaming Power Plan a odstranění `Recommended detaily (34)`:**
  - Odstraněn zbytečný seznam 34 doporučených/adaptivních karet i rozbalovací blok *Adaptive CPU V3 — rozšířené volby*; HW-aware profil zůstává plně automatický na pozadí.
  - Přehled `Gaming Power Plan` přepracován na kompaktní automatickou řídicí kartu v Dark Glass stylu (stavový bod, pilulka `AUTO`/`K OPRAVĚ`/`JINÝ PLÁN`, integrovaný progress bar, 3sloupcový proužek `PROFIL`/`ODCHYLKY`/`CPU ŘÍZENÍ`, stručné `Živé řízení`, patička s `Auto-ověření` a akčními tlačítky).
  - Zbývající `Pokročilé volby` sjednoceny do kompaktních zaoblených karet. Logika napájecího plánu a `PowerPlanGuardService` beze změny.

## 17.490.0
- **Audit power leverů odolný proti aktivnímu desktopu:** audit nyní měří vlastní fixní fixed-work workload (workload identita nezávislá na měnícím se popředí; explicitní foreground game gate zůstává). Přechodné okenní/noise/preflight/thermal/comparison blockery ukončí jen danou páku jako `inconclusive`, místo aby zastavily celý audit; tvrdý stop zůstává pro ruční zásah, změnu plánu, ztrátu lease, cancel, hru na popředí, nečitelnost a selhání obnovy. Tím je živý audit použitelný i při běžné práci s PC.
- **Ověřeno na Ryzen 7 3700X (Balanced baseline):** kompletní audit všech 57 řádků proběhl; žádná páka nedosáhla `verified`. Kandidáti zůstávají na baseline (žádné ManniX hodnoty se na Zen2/3 automaticky nezapnuly); výsledky byly `no_gain` / `regression` / `inconclusive` (aktivní PC) a bundle bez průkazného přínosu. Reporty jsou v `artifacts\power-lever-audit-3700x-balanced-17.490.0.json` a `artifacts\power-lever-audit-3700x-inconclusive-retry-17.490.0.json`.

## 17.489.0
- **Adaptivní per-CPU ManniX power profily (NativeCore, RuntimeHost, C# fallback):**
  - NativeCore: ABI `0x000D9400`, fail-closed klasifikace CPU tříd, kompletní katalog 57 GUIDů, AC-only ManniX tabulky pro všechny třídy a režimy s provenance (`mannix_ac`, `spanky_fallback`, `guardrail`, `clamped_hold_window`), hold-window clampem 40–100 ms, Idle invarianty a capability gate pro C1/heterogenní páky; bez DC hodnot. Zen2/3 zůstává na baseline a ManniX hodnoty jsou auditní kandidáti; ostatní třídy staticky přebírají ManniX AC hodnoty; IntelWin11 Balanced využívá `Intel Core Balanced LowPower v1` z Win10 složky.
  - Režimová politika: 3 po sobě jdoucí performance voty, fallback prahy 55/75 %, interaktivní gain 2 až od 80 %, urgentní jen hra/`WL_GAME` (i během balanced recovery dwellu), demand ≥ 85 % nebo ≥ 100 W při ≥ 50 % loadu; `Unknown` se chová jako `Balanced`, konzervativní práh 68 % a výstupní hystereze zůstávají.
  - RuntimeHost: fail-closed načtení profilu (stará/chybějící NativeCore = legacy bez ManniX), plný writer a self-heal v ownership transakci s rollbackem a respektováním ručních zásahů; EPP runtime 26/20/12 včetně `epp_c1` na Intel hybrid; EPP tuner beze změny. Opt-in audit engine A/B/A (steady/wake/burst, 6 vzorků/5 s, limit 6 min) s `ExperimentLease` + `AuditLease`, obnovou baseline, zastavením při ručním zásahu/hře/změně plánu, atomickým JSON reportem a CLI `--power-lever-audit` vyžadujícím `--confirm-live-mutation`; Session 0 odmítá kódem 2.
  - C# fallback: `RustNativeCore.PowerProfile` čte sdílenou NativeCore tabulku pro svou podmnožinu (EPP, Boost + 14 `BasePowerSettings`), nové Rust-only páky nezapisuje ani nerevertuje; `PowerPlanStateService` používá cíle včetně `DecPolicy`/`DecThreshold`; EPP tuner nezměněn.
  - Ověřeno: NativeCore 911/911, RuntimeHost 199/199 (1 ignored), CoreTests 116/116, QualityTests 43/43; živý power plán nebyl měněn, živý audit nebyl spuštěn.

## 17.488.0
- **Kompletní rework tray hover popupu (`Spanky.RuntimeHost`):**
  - Čisté 100 % neprůhledné černé pozadí `#0B0C0F` (neutrální rámeček `#2A2D35`, bez modrého nádechu i dvojitého rámování).
  - Nové přehledné rozložení: horní sub-karty (`TEPLOTA CPU` se svislým pruhem a horizontálním teploměrem `30–95 °C` + `VENTILÁTORY · RPM` s mini RPM bary), střední kompaktní čipy (`REŽIM`, `AI`).
  - Odstraněn text „V pořádku“ ze spodní lišty (zobrazují se jen případná varování, chyby nebo aktivita).
  - Statickou tečku u DWM nahradila **animovaná vektorová ikona dvou překrývajících se oken s rotujícím obloukem** (běží jen při otevřeném popupu přes 20 FPS timer s minimální invalidací) + pravý stavový pill badge (`AKTIVNÍ` / `PAUZA` / `VYPNUTO`).

## 17.487.0
- **Čistý neprůhledný Win 11 Dark tray popup bez dvojitého rámování:**
  - `native/Spanky.RuntimeHost/src/tray/` a `FanTrayIconService.Popup.cs`: `TRAY_GLASS_OPACITY = 255` (100 % neprůhledné jako Exostenza popup), odstraněn druhý vnitřní `pad = 6` / `sdf_round_rect` rámeček (zůstává jediný nativní DWM rámeček `#304662` se zaoblenými rohy), odstraněn šum (`grain`) a rozmazané `add_radial_glow` halo čtverce kolem lišty a teček.

## 17.486.0
- **Upgrade WinUI 3, Windows App SDK a .NET 11 stabilních balíčků:**
  - `Microsoft.WindowsAppSDK.WinUI` `2.3.6 → 2.7.2` a `Microsoft.WindowsAppSDK.Runtime` `2.5.1 → 2.7.2` (odstraněn nesoulad verzí; přináší opravy `ScrollBar` `DefaultStyleOptimizations` first-chance výjimek, multi-monitor / composition engine korupce, `ItemsView` scroll pádu a `TextBox`/`RichEditBox` teardown access violation).
  - `Microsoft.Web.WebView2` `1.0.4258.31 → 1.0.4402.50`.
  - `System.Management`, `System.ServiceProcess.ServiceController`, `System.Diagnostics.EventLog`, `System.Security.Cryptography.ProtectedData`: přechod ze starých `11.0.0-rc.1.26425.128` na finální stabilní **`11.0.1`**.
  - `Microsoft.Windows.SDK.BuildTools` `10.0.28000.2705 → 10.0.28000.3231`, `Microsoft.Windows.SDK.BuildTools.MSIX` `1.7.261008100 → 1.7.261201100`, `BlackSharp.Core` `1.2.2 → 1.3.3`.

## 17.485.0
- **Sjednocení všech popupů do stylu Win 11 Dark (Exostenza):**
  - `native/Spanky.RuntimeHost/src/tray/` a `src/SpankyhoOptimizer/Services/FanTrayIconService.Popup*.cs`: sjednoceny na přesnou Win 11 Dark paletu používanou v `DesktopUpdateNotificationWindow` (Exostenza) a `DesktopStatusNotificationWindow` — root `#12161D`, karta `#1C222C`, border `#304662`, 1 px sheen `#3E5C80`, sub-karta `#142030`, texty `#F4F9FC` / `#C6CEDA` / `#A8BDD6`, sémantická zelená `#6CCB7C` / jantarová `#F0BE5A` / červená `#FB8285`, `TRAY_GLASS_OPACITY = 242`.
- **Audit WinUtil / upstream oprav:**
  - Prověřeny nejnovější commity v `ChrisTitusTech/winutil` (`714dec6f13`, 105 commitů ahead): `PeriodInNanoSeconds` `QWord` fix se nás netýká; classic context menu máme již transakčně (`ContextMenuService.cs`, `GTweakPortCatalog.ClassicMenuTransaction.cs`).

## 17.484.0
- **Tray hover popup — kouřové černé sklo:**
  - `native/Spanky.RuntimeHost/src/tray/`: upraveno z příliš průhledného skla (`alpha = 200` ≈ 78 %) na **hluboké kouřové černé sklo (`TRAY_GLASS_OPACITY = 230` ≈ 90 %)** s jemným matným horním odleskem, neutrálním okrajem `rgb(78, 78, 86)` a čistým vysokým kontrastem textu i nad světlým pozadím.

## 17.483.0
- **Oprava tray hover popupu (Rust `SpankyhoOptimizer.RuntimeHost.exe`):**
  - Živou tray ikonu i hover popup vykresluje `Spanky.RuntimeHost` (`native/Spanky.RuntimeHost/src/tray/`), který stále používal modrou `DefaultBlue` paletu, modré záře a tečkovanou mřížku.
  - Přepnuto pro všechna témata na **čisté průhledné černé sklo** (`TRAY_GLASS_OPACITY = 200` ≈ 78 %, neutrální pozadí/rámeček/dělicí linky, bez modrého nádechu a bez dot-matrix mřížky; stavová tečka a `DWM OPTIMIZER` zachovávají sémantickou zelenou/jantarovou/červenou).

## 17.482.0
- **Průhledný černý glass tray popup a aktualizace v tray agentu:**
  - `FanTrayIconService.Popup.cs`, `.Part02.cs`, `.Part03.Part02.Phases.cs`: odstraněno modré pozadí i rámečky hover popupu; nahrazeno neutrálním průhledným černým sklem (`TrayGlassOpacity = 206` ≈ 81 %, neutrální specular linka, DWM border i `DWM OPTIMIZER · VYPNUTO` badge).
  - `FanProfileService.Core.Phases.cs` a `.Phases4.Phases.cs`: neblokující `PollTrayUpdateStatus` v `--fan-agent` zobrazuje `· Update <verze>` přímo v tray hover popupu i při zavřeném hlavním okně (bez zvuku; zvuk `update-ready.mp3` hraje jen při běžícím hlavním okně).

## 17.481.0
- **Polish a optimalizace výkonu — 0 varování buildu (13 souborů):**
  - `MainWindow.Shell.cs`, `MainWindow.BlackUi.cs`, `MainWindow.Regression.Phases.cs`, `MainWindow.ThemesPageCache.Phases2.cs`: odstraněno všech 6 varování Release buildu (`2× CS0414`, `4× CA2016`) a předán skutečný `CancellationToken` do `ServiceCatalogService.GetAsync` / `TaskSchedulerService.GetBasicAsync`.
  - `ChrisTitusIntegrationService.cs`: `MaxBy(File.GetLastWriteTimeUtc)` místo `OrderByDescending(...).FirstOrDefault()`.
  - `AppUpdateService.Download.cs` a `WorkerClientService.cs`: bezalokační value tuple `(Path, LastWriteUtc)` místo pole `new FileInfo(...)` při čištění starých souborů.
  - `WorkerHealthService.cs`: `PersistFailures()` čte `Stats` přímo bez mezialokace a řazení přes `Snapshot()`.
  - `native/Spanky.RuntimeHost`: zero-alloc `eq_ignore_ascii_case` v `ai_system_win32.rs` a `ai_system/evidence.rs`, `starts_with_ascii_ci` v `logging.rs`, posunutí `lower_name` alokace až za `wanted` filtr v `compositor_guard/scanner.rs` a znovupoužitý `key_buf` v `ai_system/discovery.rs`.

## 17.480.0
- **Tray notifikace a zvuk při dostupné aktualizaci (pouze při běžící aplikaci):**
  - `MainWindow.UpdateNotifications.cs`: při nalezení nové verze zobrazí kromě horní pill lišty i neaktivující glass popup `DesktopStatusNotificationWindow` nad trayem (deduplikováno jednou za verzi za běh aplikace).
  - `Assets\Sounds\update-ready.mp3` (`34 315` B, z GG Coderu) + `PlayUpdateReadySound()` přes `Windows.Media.Playback.MediaPlayer` (`MediaPlayerAudioCategory.Alerts`, hlasitost `0.85`, automatický `Dispose`).

## 17.479.0
- **Menší instalátor — on-demand komunitní kurzory (22 balíčků):**
  - `SpankyhoOptimizer.csproj`: vyčleněny komunitní balíčky `Assets\Tools\CursorsCommunity\` (`35,32 MB` raw / `15,20 MB` ZIP) z instalátoru.
  - `CursorCommunityPackService.Download.cs` a `CursorCommunityPackService.cs`: bezpečné stahování z GitHub prerelease assetu `cursors-v1` (`CursorsCommunity.zip`, SHA-256 `9E86CCC0729CA8D80A827D7CA0D356626833F4F96AAAF7DA543B06C6545A98B3`) s limitem velikosti (`32 MB`), ochranou proti zip-slip/absolutním cestám a uložením do `%LOCALAPPDATA%\SpankyhoOptimizer\Cursors\Community`.
  - `MainWindow.CursorCommunityPopup*.cs`: při chybějících lokálních balíčcích zobrazí tlačítko **„Stáhnout 22 balíčků kurzorů (~15 MB)“** a po stažení je ihned zobrazí i pro další offline použití.
  - `tools/Publish-GitHubRelease.ps1`: zachovává tagy `cursors-*` při čištění starších releasů.
  - GitHub `main`: odstraněn duplicitní starý `Glass_Optimizer_Setup_Compact.exe` z rootu větve (`c9656151`).

## 17.478.0
- **Celková výkonnostní dávka — C# + Rust (19 souborů):**
  - `PersistentHardwareCacheService.cs`, `UserScopedCacheService.cs` (`TryRead` a `BackdateForSmoke`), `UserFeatureProfileService.Migration.Phases.cs`: streamované `File.OpenRead` + `JsonSerializer.Deserialize` / `JsonNode.Parse` bez mezialokace UTF-16 řetězce z `File.ReadAllText`.
  - `PowerShellSyntaxService.cs` a `ObservedJsonSnapshotCache.cs`: při UTF-16/UTF-32 BOM se dekóduje přímo z bajtů již načtených v paměti (`MemoryStream` + `StreamReader`) bez druhého čtení souboru z disku.
  - `OperationJournalService.cs`, `PowerShellCenterService.Modules.cs`, `App.Lifecycle.Phases.cs`: nahrazeny alokující `.Split(...)` / `.Replace("\r", "")` za bezalokační `ReadOnlySpan<char>` průchod (`IndexOfAny`/`LastIndexOfAny`/`IndexOf`).
  - `LogTailService.cs` a `GTweakMaintenanceService.cs`: sdílené `static readonly` pole `LineSeparators` místo alokace `new[]` při každém volání.
  - `MainWindow.DebloatActions.cs`: streamované `File.ReadLines` místo `File.ReadAllLines`.
  - `SystemInfoService.Part02.cs`: přímé bezalokační smyčky `MostCommonClock` / `MostCommonMemoryType` místo `GroupBy().OrderByDescending().ThenByDescending()`.
  - `AiSystemResourceManagerService.Catalog.cs` a `.Part02.Phases3.cs`: sdílený zero-alloc `HasRelativeDotSegment(ReadOnlySpan<char>, bool)` místo `.Split('\\').Any(...)`.
  - `PowerPlanGuardService.Part02.Phases.cs` a `.Phases3.cs`: přímé `for` smyčky místo `parts.Skip(1).Any(...)`.
  - `native/Spanky.RuntimeHost/src/adaptive_power/ownership/journal.rs`: `ownership_key` využívá stack buffer `PowerGuid::format_stack` a `String::with_capacity` bez mezialokace `to_string().to_ascii_lowercase()`.
  - `native/Spanky.RuntimeHost/src/window_animation/surface.rs`: vynesení `uia.CreateTrueCondition()` mimo smyčku panelů a znovupoužití jediného bufferu `lower` s ASCII fast-pathem napříč UIA tlačítky taskbaru.
  - `native/Spanky.NativeCore/src/appx_inventory/part1.rs`: `.replace('/', "\\")` pouze pokud cesta skutečně obsahuje `/`.

## 17.477.0
- **Kompletní dávka `MaxBy`, bezalokačního `ReadOnlySpan<char>`, streamovaného I/O a `CultureInfo.InvariantCulture` (20 souborů):**
  - `MtuOptimizerService.cs`, `WindowsModernizerService.Part02.Part02.Part02.Phases.cs`, `WindowsModernizerService.Part03.cs`, `GpuDriverService.Part02.Part02.Phases.cs`, `GpuDriverService.Part03.cs`: `MaxBy` (včetně `File.GetLastWriteTimeUtc` bez alokace `FileInfo`) místo plného řazení přes `OrderByDescending(...).FirstOrDefault()`.
  - `NetworkDiagnosticsService.Phases.cs`: `Cache.MinBy(x => x.Value.At).Key` místo `OrderBy(...).First().Key`.
  - `MainWindow.AiSystemRuntime.Phases.cs`, `MainWindow.DebloatActions.Phases.cs`, `MainWindow.TopUpdaterBar.Part02.cs`, `PowerShellCenterService.Status.cs`: bezalokační `IndexOf` / `IndexOfAny` + `ReadOnlySpan<char>` místo `.Split(...)[0]` / `.Split(...).FirstOrDefault()`.
  - `AppUpdateService.cs`: streamované `File.OpenRead` + `JsonSerializer.DeserializeAsync` pro lokální `file://` manifesty.
  - `PowerShellSyntaxService.cs`: `File.ReadAllBytesAsync` místo `File.ReadAllTextAsync` + `Encoding.UTF8.GetBytes` (eliminace až 8 MB UTF-16 mezialokace při validaci PS skriptu do 4 MB; zachována podpora UTF-8/16/32 BOM).
  - `CrashFingerprintService.cs`: vynechání zbytečného `OrderByDescending().Take(50)` a `.ToArray()` při ≤ 50 záznamech.
  - `SystemStateSnapshotService.cs`, `AdvancedCenterService.Phases.cs`, `AdvancedCenterService.Part02.cs`, `GpuDriverService.Part02.cs`, `AdaptivePowerRuntimeService.TickWorkingSet.Phases.cs`, `MainWindow.PerformanceSmoke.cs`, `MainWindow.SectionState.Phases.cs`: explicitní `CultureInfo.InvariantCulture` u `ToString("o"/"O"/"F1"/"0.#"/"0"/"X8"/"yyyyMMdd-HHmmss")`.

## 17.476.0
- **Znovupoužití `HttpClient`, async JSON streaming a odstranění zbytečných `Split`/Rust alokací (14 souborů):**
  - `AppUpdateService.GithubWeb.cs`: sdílený `static readonly HttpClient NoRedirectClient` s `PooledConnectionLifetime = 2 min` místo zakládání nového `SocketsHttpHandler` + `HttpClient` při každé kontrole aktualizací.
  - `AdaptivePowerRuntimeService.Runtime.cs` (sync i async), `AiOptionalTaskOptimizationService.Phases.cs`, `AiSecurityHardeningService.Phases.cs`, `MtuOptimizerService.cs` / `.Part02.cs` / `.Part02.Part02.cs`, `RegistryBackupStore.cs` a `TweakBatchHistoryService.Part02.Part02.Phases.cs`: streamované `File.OpenRead` + `JsonSerializer.Deserialize(Async)` bez mezialokace UTF-16 řetězce z `File.ReadAllText(Async)`.
  - `RuntimeVersionInfo.cs`, `ArchiveSafetyService.Phases2.cs` a `CrashFingerprintService.cs`: nahrazeny alokující `.Split(...)[0]` / `.Split(...).FirstOrDefault()` za `IndexOf` / `ReadOnlySpan<char>`.
  - `native/Spanky.NativeCore/src/disk_probe.rs` (`disk_instance_id`): sloučení `.to_uppercase().replace('#', "\\")` do jediného průchodu přes `String::with_capacity`.

## 17.475.0
- **Další streamované I/O a omezení paměti u fallback cest:**
  - `OperationJournalService.cs` (`ReadTailForTrimAsync`): nahrazeno `File.ReadAllLinesAsync(...).TakeLast(TrimKeepLines)` omezenou frontou `Queue<string>(TrimKeepLines)` přes `StreamReader.ReadLineAsync` (paměť O(TrimKeepLines) místo celého ≥4 MB souboru).
  - `GpuDriverService.Part02.Phases.cs` (`ReconcilePendingExostenzaAsyncPhase`): čtení jen prvních 2 řádků přes `StreamReader.ReadLineAsync` místo `File.ReadAllLinesAsync`.
  - `SectionFailureService.cs`, `GTweakToolsetService.cs`, `ShellHealthService.cs`: streamované parsování JSON přes `File.OpenRead` bez mezialokace UTF-16 řetězce z `File.ReadAllText`.

## 17.474.0
- **Cílené optimalizace I/O, JSON čtení a správy Glass Taskbar cache:**
  - `MainWindow.DebloatActions.cs` (`LoadDebloatKeepStore`) a `WindowsDefaultGuardService.Policy.Journal.Phases.cs`: převedeny poslední dvě použití `File.ReadAllLines` na streamované `File.ReadLines` bez alokace celého `string[]`.
  - 14 služeb v `src/SpankyhoOptimizer/Services/` (mimo jiné `AdaptivePowerEppTuner`, `AiSystemResourceManagerService`, `SelfHealingJsonService`, `SafePresetProfileService`, `WinUtilServicePolicy`, `AiProcessPriorityRetirement`, `AiWindowsSearch*`, `AiUnused*`, `UpstreamSourceUpdateService`, `WindowsDefaultGuardService`, `WindowsModernizerService`): streamované čtení JSON přes `File.OpenRead` + `JsonSerializer.Deserialize<T>(stream)` bez mezialokace UTF-16 řetězce z `File.ReadAllText`.
  - `taskbar_glass.rs`: přidaný úklid neplatných záznamů v `ctl_cache` (`ctl_cache.retain(|_, (_, ctl)| IsWindow(*ctl) != 0)`) při restartu Exploreru nebo odpojení sekundárního monitoru a přesnější reset příznaku `attached`.

## 17.473.0
- **Cílené optimalizace alokací a parsování (Rust + C#):**
  - `storage_volumes.rs` (`rooted_extended_path`): redukce ze 4 heap `String` alokací na 1 (normalizace `/` → `\\` a trim koncových separátorů probíhá přímo v `u16` bufferu před převodem na UTF-8).
  - `CursorCommunityPackService.ReadIni`: streamované `File.ReadLines` + `ReadOnlySpan<char>` bez alokace celého `string[]` a mezivýsledků pro komentáře/prázdné řádky.
  - `GpuDriverService.TryGetPendingExostenzaVersion`: čtení pouze prvních 2 řádků přes `StreamReader` místo `File.ReadAllLines` + explicitní `CultureInfo.InvariantCulture` v `DateTime.TryParse`.

## 17.472.0
- **Úklid Glass Taskbar helperu (v28):** Odebrán experimentální kód pro `StartMenuExperienceHost.exe` a `SearchHost.exe` (Windows 11 blokuje načtení `WH_CALLWNDPROC` hook DLL do těchto chráněných UWP/AppContainer procesů) včetně dočasného `Border` logování a zbytečného `EnumWindows` dotazování. Zachován čistý, spolehlivý průhledný Glass Taskbar (`explorer.exe`) se zaoblenými rohy (`RadiusX/Y = 12`, `Margin{6, 0, 6, 2}`) a neutrálním bílým specular lemem (`StrokeThickness(1.0)`).

## 17.471.0
- **Podpora `SearchHost.exe` pro tmavé skleněné Start menu / Hledat (helper v27):** Na základě živé diagnostiky Windows 11 přidán cíl `SearchHost.exe` vedle `StartMenuExperienceHost.exe` (společný styl tmavého kouřového skla s bílým specular lemem `1 px` a `CornerRadius(12)`) a jednorázové diagnostické logování prvních 25 kandidátů `Border`.

## 17.470.0
- **Tmavé skleněné Start menu (helper v26):** Podpora sdíleného helperu rozšířena na proces `StartMenuExperienceHost.exe`. Hlavní panel nabídky Start dostává tmavé neutrální kouřové sklo (~73–81 % krytí pro dobrou čitelnost), zaoblené rohy (`12 px`) a jemný neutrální bílý specular lem (`1 px`) ve stejném stylu jako spodní lišta Glass Taskbar. Při vypnutí se všechny původní hodnoty čistě obnoví.

## 17.469.0
- **Průhledný neutrální Glass Taskbar (helper v25):** Odstraněno smaragdově-tyrkysové zabarvení z `17.468.0`. Spodní lišta zůstává čirá a průhledná bez jakéhokoli barevného nádechu, se zaobleným tvarem (`RadiusX/Y = 12`, `Margin{6, 0, 6, 2}`) a jemným neutrálním bílým skleněným lemem kolem horní hrany i zaoblených rohů (`StrokeThickness(1.0)`).

## 17.468.0
- **Nový vzhled Glass Taskbaru (helper v24):** Spodní lišta má nově zaoblený pill/dock tvar (`RadiusX/Y = 12`, okraje `Margin{6, 0, 6, 2}`), průsvitnou smaragdově-tyrkysovou frosted výplň a souvislý světlý skleněný lem kolem horní hrany i zaoblených rohů (`StrokeThickness(1.0)`). Původní vodorovná linka `BackgroundStroke` se při aktivním skle skryje a při vypnutí se všechny původní hodnoty čistě obnoví.

## 17.467.0
- **Odstranění mrtvého kódu a úklid projektu:** Odstraněny nepoužívané soubory, osamocené Rust moduly (`bufferbloat_stats.rs`, `journal_snapshot_read.rs`, `json_quarantine.rs`, `log_rotation.rs`, `launcher_names`, `winget.rs`), nevyužité FFI exporty a jejich C# obálky (včetně zastaralých částí PowerShell/winget a cloud nahrávání) i dočasné vývojové zbytky.
- **Vstupy animací a taskbar helper v23:** Sériová FIFO fronta syntetických vstupů s fail-open limitem 350 ms, kešování `Ctl.v23` v helperu bez synchronního dotazování Exploreru a koalescovaná aktualizace XAML prvků.

## 17.466.0
- **Oprava zamrzání Glass Taskbaru a vstupu:** Všechny syntetické vstupy animačního enginu nyní procházejí jedinou sériovou frontou (podle FluidWin 1.6.2 `invio.h`) místo přímého `SendInput` z low-level hooků a dalších vláken. Při zaseknutém odesílání (nad 350 ms) hooky okamžitě propustí vstup Windows a fronta zahodí zastaralé položky, takže nezablokují klávesnici ani myš. Taskbar helper v23 navíc přestal každých 250 ms synchronně dotazovat vlákno Exploreru a XAML změny odkládá mimo callbacky vizuálního stromu; starý helper v22 se v běžícím Exploreru nahradí novou třídou bez restartu.
- **FluidWin 1.6.2 v animacích oken:** Deformovaná gelatina má nově vyhlazené šikmé hrany na jeden pixel (antialias okrajů mřížky), okna vyloučená z pořizování obrazovky (`WDA_EXCLUDEFROMCAPTURE`) se nefotí ze scény a průhledné nebo NVIDIA overlay okna už nutně nepřepínají na pomalou cestu přes `PrintWindow`. Zbývající části FluidWin 1.6.2 (dock/Win+D, overview, multi-GPU povrchy, updater) nejsou součástí animačního enginu Optimizeru.

## 17.465.0
- **Obnova animací po výpadku grafického zařízení:** Hlavní renderer i Affianca ověřují stav D3D11 a DirectComposition a při ztrátě zařízení obnoví prostředky. Hlavní renderer kontroluje zařízení také po čekání na první událost; Affianca obnovuje i stav viditelnosti.
- **Odstraněn NVIDIA Telemetry Reducer:** Odebrána celá karta z GPU / Display, všech deset úloh, engine, obnova změn, kontrola aktualizací NVTR a přibalená licence.

## 17.464.0
- **Odstraněno zbarvování taskbaru podle aplikace:** Glass Taskbar už nemění barvu podle aktivní aplikace — přepínač „Barva podle aktivní aplikace“ byl z Personalizace odstraněn, stejně jako `TaskbarTintSettingsService`, `taskbar_tint.rs` a veškeré tintování a animace barev v helperu. Glass Taskbar zůstává jako neutrální průhledné sklo s plynulou výškou 32–64 px; při vypnutí nebo bez helperu zůstane panel ve výchozím vzhledu bez jakéhokoli barevného akcentu. Helper v22 (protokol/class v22).

## 17.463.0
- **Barva taskbaru skutečně podle ikony aplikace:** Opraven výběr barvy z ikony aktivní aplikace — dominantní barevný odstín se nyní hledá podle plochy v 15° hue sektorech, takže fragmentace RGB bucketů už nevybírá menšinovou barvu (např. modrou místo dominantní žluté u Chrome nebo červenou místo oranžové u Firefoxu). Šedé a téměř šedé ikony (např. černo-bílý OpenCode) se už nenormalizují na vymyšlený zlatý/olivový odstín; taskbar u nich zůstane neutrální. Zkouší se ikona okna, třídy, ikona EXE (`ExtractIconExW`) i malé ikony a byl odstraněn hash fallback, který aplikacím bez použitelné barvy přiřazoval náhodné odstíny. Helper v21 (protokol/class v21) navíc zviditelnil tint v taskbar skle — barevné stop gradientu mají vyšší alfa a míchají víc barvy aplikace, takže barva z ikony je čitelná i na tmavém skle; neutrální sklo bez tintu zůstává stejné.

## 17.462.0
- **Lepší barvení taskbaru podle aplikace:** Barva se mezi aplikacemi plynule prolíná (~220 ms fade/color transition) místo skokového přepnutí, paleta z ikony je živější a vyváženější, reakce na přepnutí okna je rychlejší (250 ms) a při otevřeném Start menu, flyoutech taskbaru nebo Alt+Tab zůstává barva stabilní místo problikávání neutrálního skla. Tint je výraznější ve skle, horním lemu, Start dlaždici i oddělovači.

## 17.461.0
- **Změna výšky taskbaru už nikdy nemění rozložení ikon:** Systémová lišta (tray) přepínala při výšce přesně 32 px do kompaktního režimu (užší tlačítka, kratší hodiny). Helper nyní v tomto jediném případě měří tray s odstupem +1 px, takže rozložení startu, připnutých/spuštěných aplikací, tray ikon, hodin i tlačítka Zobrazit plochu zůstává stejné jako při výchozích 48 px pro všechny výšky 32–64 px. Ikony se nemenší ani nepřesouvají.

## 17.460.0
- **Stabilnější taskbar (oprava zamrznutí):** Helper nyní instaluje window subclass jen jednou (dřív se při každé změně výšky přidával další), pracovní plochu mění bez synchronního `SHAppBarMessage` a změny výšky dostává asynchronně přes `PostMessage` se slučováním v helperu — rychlé tažení posuvníkem tak nezaplaví UI vlákno Exploreru a taskbar nezamrzne. Obnova při ukončení hosta zůstává.
- **UI polish celé aplikace:** Sdílený glass gradient karet (jemně tmavší horní/spodní tón v rámci limitu průhlednosti), výraznější vnitřní plochy, tmavé skleněné ComboBoxy a akcentní slidery napříč všemi sekcemi a jednotné odsazení workspace karet.

## 17.459.0
- **UI polish Personalizace:** Ovládání výšky taskbaru má nový vzhled — hodnotový pill ukazatel, akcentní slider, jemné odsazení a rychlé preset čipy 32 / 40 / 48 / 56 / 64 px se zvýrazněnou výchozí hodnotou 48 px; kliknutí na čip výšku okamžitě živě přepne. Sjednoceno odsazení karty animací.

## 17.458.0
- **Plynulá výška taskbaru bez změny ikon:** Posuvník **Velikost taskbaru** nyní mění výšku hlavního panelu plynule od 32 do 64 px (výchozí 48 px) a živě už během tažení, bez restartu. Ikony zůstávají ve výchozí velikosti — mění se jen výška panelu a pracovní plocha, ne nativní velikost ikon. Starší kompaktní režim se automaticky převede zpět na výchozí layout.

## 17.457.0
- **Živé nastavení velikosti taskbaru:** Přepínač „Kompaktní taskbar“ vystřídal posuvník **Velikost taskbaru** v Personalizaci → Glass Taskbar. Přetažením mezi kompaktní (32 px) a výchozí (48 px) se hlavní panel změní okamžitě, bez restartu. Windows 11 26H2 nabízí tyto dvě nativní velikosti; na starších verzích se po změně restartuje Explorer.

## 17.456.0
- **Kompaktní taskbar:** V Personalizaci → Glass Taskbar přibyl přepínač „Kompaktní taskbar“ — zmenší hlavní panel a ikony na kompaktnější výšku. Windows 11 26H2 změnu aplikuje okamžitě nativním nastavením `TaskbarSize`, na starších verzích použije `TaskbarSi` s restartem Exploreru. Vypnutím se obnoví předchozí velikost.

## 17.455.0
- **Taskbar v barvě aktivní aplikace:** V Personalizaci přibyl přepínač „Barva podle aktivní aplikace“ — Glass Taskbar i samotný panel se jemně zabarví podle ikony aplikace v popředí, při přepnutí aplikace se barva změní a po vypnutí se okamžitě vrátí výchozí vzhled.
- **Jednotné Dark Glass popupy:** Aktualizační popup instalátoru i oba desktopové popupy v aplikaci mají stejnou paletu, sklo, logo, zaoblení a průběh; popup nově zobrazuje i verzi a popis aktualizace.
- **Spolehlivější hlášení nových verzí:** Když GitHub API odmítne dotaz (limit 60 dotazů za hodinu), aplikace už nepoužije starou uloženou verzi a nehlásí falešně, že je aktuální. Novou verzi i kontrolní součet instalátoru si bezpečně přečte z veřejné stránky vydání na GitHubu a stejně jako dřív ji ověří před instalací.

## 17.454.0
- **Animace oken fungují ve všech aplikacích:** Otevření, zavření, genie, zoom, snap a gelatina nově běží i v oknech WinUI 3 (Glass Optimizer), Tauri (RAM Guard), v bezrámečkových aplikacích a v konzolových oknech. Průhledné sklo a akryl při animaci nečerná, minimalizace míří přesně na ikonu na hlavním panelu (i v české Windows 11) a zavření se přehraje i po minimalizaci a obnově okna.

## 17.453.0
- **NVIDIA Telemetry Reducer v GPU / Display:** Karta NVTR je aktualizovaná na upstream v0.0.3 (výchozí zapnutí čištění pluginů v režimu DisableLoad) a při návštěvě GPU / Display na pozadí ověřuje novinky na GitHubu. Když vyjde novější verze než vestavěná, karta nabídne stažení nebo otevření vydání; bez nové verze zůstává vzhled karty beze změny.

## 17.452.0
- **Živé průhledné pozadí při pohybu okna:** Okna s průhledným sklem (Glass Optimizer i RAM Guard) už při tažení, minimalizaci ani maximalizaci nezečernají — zůstává živé průhledné pozadí, které se hýbe spolu s oknem, bez pevného snímku.

## 17.451.0
- **Oprava černého pozadí při tažení:** Při přetahování okna Glass Optimizeru už nezečerná průhledné sklo — gelatina okna zachová skutečný vzhled pozadí.

## 17.450.0
- **Čistší sekce:** Z horní části všech sekcí zmizely velké nadpisy a podtitulky, takže obsah začíná hned pod titulkem aplikace.
- **Konec DNS Benchmarku:** DNS Benchmark byl z aplikace zcela odstraněn.

## 17.449.0
- **NVIDIA Telemetry Reducer v GPU / Display:** Do sekce GPU / Display přibyla karta pro snížení telemetrie a logování NVIDIA App a ovladače — všech 10 úloh podle NVTR (Exostenza & m_h_w, MIT), volba rozsahu po/před instalací, režim čištění pluginů, vytvoření bodu obnovení, restart NVIDIA služeb a vrácení všech změn ze zálohy.

## 17.448.0
- **Plynulé přepínání virtuálních ploch (Ctrl+Win+←/→):** Další funkce podle FluidWin — obraz se při přepnutí virtuální plochy plynule setmí, plocha se přepne a nová se znovu rozsvítí. V Personalizaci jde samostatně vypnout jako ostatní efekty.

## 17.444.0
- **Přehlednější navigace:** Glass se přesunul do Personalizace — Glass Taskbar a animace oken jsou na jednom místě a šest efektů je přehledně rozdělených do mřížky s krátkými popisy. Sekce Nové Funkce byla zrušena.
- **DWM Optimizer vlevo:** DWM Optimizer má vlastní sekci v levém menu se stavem a ovládáním ochrany kompozitoru. Changelog po aktualizaci najdeš nově v Nastavení.
- **Vždy navrchu (Ctrl+Win+T):** Další funkce podle FluidWin — zkratka přepne aktivní okno na Vždy navrchu; po vypnutí hlavního vypínače animací se okno mezi ostatní vrátí.

## 17.443.0
- **Přehlednější changelog:** Historie změn je nově omezená jen na posledních 10 vydání, aby zůstala krátká a přehledná. Starší verze zůstávají dostupné ve starších GitHub release.
