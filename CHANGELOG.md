# Changelog

## 17.442.0
- **Přehlednější historie změn:** Všechny poznámky k vydání jsou teď kratší a psané lidsky — bez technických detailů a interních názvů. Rychleji zjistíš, co každá verze přinesla.
## 17.441.0
- **Přichytávání oken podle FluidWin:** Okna se po přetažení k okraji obrazovky plynule usadí na místo — nahoru maximalizují, do stran na půlku, do rohů na čtvrtinu. Během tažení ukazuje skleněná předzvěst cílovou zónu.
- **Výběr rozložení:** Klávesa Win+Z nebo chvilka s kurzorem nad tlačítkem maximalizace otevře nabídku rozložení: dvě půlky, 2/3 + 1/3, tři sloupce nebo čtyři čtvrtiny. Kliknutím se okno do vybrané části přesune.
- **Klávesy a maximalizovaná lišta:** Win+←/→ přepíná půlky, čtvrtiny, střed a sousední monitor, Win+↑/↓ maximalizuje a vrací okno. Tažením nebo dvojklikem na lištu maximalizovaného okna ho vrátíš.
- **Bezpečné převzetí Snapu:** Po dobu běhu se dočasně vypne nativní Snap Windows a po vypnutí efektu nebo ukončení se spolehlivě vrátí. Okna spuštěná jako správce zůstávají na Windows.
## 17.440.0
- **Otevírání oken podle FluidWin:** Nové okno se hned zprůhlední, takže při startu neproblikne nevykreslené okno, a plynule se rozvine ze středu (nebo z ikony na hlavním panelu).
## 17.439.0
- **Gelatina bez výjimek:** Při tažení okna se používá živý obsah pro všechna vhodná okna stejně jako ve FluidWin.
## 17.438.0
- **Plynulejší gelatina:** Živý obsah se snímá během tažení i usazování a okno se skryje až po prvních snímcích, takže nic neproblikne.
## 17.437.0
- **Oprava animací a návrat gelatiny:** Animace jsou znovu vidět, deformované okno je celé zakryté a živý obsah se používá u běžných oken.
## 17.436.0
- **Živá gelatina při tažení:** Okno se vlní s živým obsahem včetně akrylu a průhlednosti a overlay už neovlivňuje snímání obrazovky.
## 17.435.0
- **Spolehlivější animace oken:** Snímky se ověřují, nevykreslené okno se neanimuje a maximalizace, obnova, minimalizace ani snap se nevynechávají.
## 17.433.0
- **Úspornější engine animací:** V klidu spotřebovává méně prostředků a rychleji reaguje na změny.
## 17.432.0
- **Přehled nastavení Glass:** Hlavní vypínač animací oken a samostatné přepínače pro otevření, zavření, genie, zoom, snap a gelatinu.
- **Spolehlivější maximalizace a obnova:** Opraveno občasné vynechání animace při častém maximalizování a obnovování oken.
## 17.431.0
- **Doladění animací:** Vylepšená gelatina při tažení a plynulejší snap.
## 17.430.0
- **Animace podle FluidWin:** Vyladěné otevírání i zoom oken, správné vrstvení overlaye a žádné dvojité animace.
## 17.429.0
- **Stabilnější animace a Glass Taskbar:** Opravy úniků a pádů při animacích, správné zobrazení na monitorech s různým škálováním a oprava Start dlaždice i obnovy vzhledu panelu.
## 17.426.0
- **Oprava artefaktů animací:** Opraveny rozbité obrazce u Chrome a dalších oken s vlastním vykreslováním.
## 17.425.0
- **Genie do správné ikony:** Minimalizované okno míří do skutečného tlačítka aplikace na hlavním panelu. Vylepšené otevírání oken a podpora oken s vlastním GPU vykreslováním.
## 17.424.0
- **Glass Taskbar — finální vzhled:** Průhledný panel od kraje ke kraji s jemným skleněným leskem, čistou Start dlaždicí a bezpečnou obnovou vzhledu po vypnutí.
## 17.423.0
- **Glass Taskbar — skutečně průhledné sklo:** Panel už není jen podbarvený, ale čistě propouští tapetu a obsah oken.
## 17.422.0
- **Glass Taskbar přes XAML:** Průhledné sklo panelu je konečně opravdu vidět i na tmavé tapetě, včetně bezpečné obnovy po vypnutí nebo pádu.
## 17.421.0
- **Přirozenější tón Glass Taskbaru:** Místo mléčného zákalu má panel jemný kouřový nádech.
## 17.420.0
- **Důležitá oprava timerů:** Opraven únik timerů, který časem zahltil systém, zvyšoval vytížení CPU a mohl rozbít tray.
## 17.419.0
- **Novinka Glass Taskbar:** Volitelný průhledný akrylový vzhled hlavního panelu Windows s okamžitým zapnutím a bezpečným návratem do původního stavu.
## 17.418.0
- **Odolnější animace:** Engine se sám zotaví z výpadku GPU, hlídá obě svá vlákna a zvládne i rychlé dávky animací.
## 17.417.0
- **Méně vynechaných animací:** Spolehlivější maximalizace, obnova i zavírání oken včetně aplikací s vlastní lištou (Chrome, Electron) a rychlých změn stavu oken.
## 17.416.0
- **Zavírání oken podle FluidWin:** Při zavření se okno jemně nadsekne, zmenší a rozplyne. Opraveno zachytávání kliknutí pro přípravu animací.
## 17.415.0
- **Rychlejší animace:** Obrazovka se překresluje efektivněji, snímky se nekopírují zbytečně a okna se plynuleji pohybují.
## 17.414.0
- **Méně práce na pozadí:** Efektivnější zachytávání a nahrávání snímků do GPU a méně zbytečných aktualizací během zoomu.
## 17.413.0
- **Oprava skrytí okna při animaci:** Skutečné okno už neprosvítá pod animovanou fotkou a obnova po maximalizaci je čistší.
## 17.412.0
- **Žádné dvojité animace:** Nativní animace Windows jsou během našich animací vypnuté a zoom spolehlivěji najde původní okno.
## 17.411.0
- **Zoom přesně podle FluidWin:** Přesnější časy a křivky maximalizace i obnovy, fotky se už natahováním nedeformují a okno se plynule odhalí.
## 17.410.0
- **Plynulejší zoom:** Okno se před animací stihne vyfotit včas, stará a nová fotka se prolínají a návrat okna je plynulý.
## 17.409.0
- **Nové GPU vykreslování animací:** Animace oken místo softwarového kreslení využívají GPU, takže jsou plynulejší a mají měkké stíny i zaoblené rohy.
## 17.408.0
- **Odstranění trhání animací:** Rychlejší vykreslování přineslo plynulý pohyb oken.
## 17.407.0
- **Oprava závodu při snímání okna:** Animace se už nespouštějí se špatnou nebo chybějící fotkou.
## 17.406.0
- **Konec záseků při přehrávání videa:** Engine už pravidelně nesnímá okno v popředí, takže video a aplikace nezadrhávají.
## 17.405.0
- **Spolehlivější maximalizace a obnova:** Animace už nepřepisuje průběžné snímání a minimalizace se neztratí ani při rychlé změně okna.
## 17.404.0
- **Živě ověřené opravy animací:** Minimalizace, obnova i maximalizace fungují spolehlivě u skutečných oken.
## 17.403.0
- **Nová sekce Nové funkce:** Přehled animací oken, DWM Optimizéru a nového dialogu „Co je nového“ po aktualizaci.
## 17.402.0
- **Vyváženější Tray popup:** Jednotný barevný tón a souměrné sklo napříč celým popupem.
## 17.401.0
- **Hlubší sklo v Tray popupu:** Jemnější vrstvy, čistší textura a výraznější neonové detaily.
## 17.400.0
- **Tray popup v jednom barevném tónu:** Jednolitý gradient a sladěná světla bez dvoubarevného přechodu.
## 17.399.0
- **Plynulé grafy v Přehledu:** Grafy běží plynule na všech obnovovacích frekvencích a mají bohatší neonovou záři.
## 17.398.0
- **Grafy bez poskakování:** Odstraněno cukání křivek a přidán jemný třívrstvý neonový efekt.
## 17.397.0
- **Klidnější grafy v Přehledu:** Křivky i karta Síť se už neposouvají skokově při nových datech.
## 17.396.0
- **Stabilnější živé grafy:** Rovnoměrnější aktualizace a klidnější osa bez poskakování starých vln.
## 17.395.0
- **Hladké křivky v Přehledu:** Plynulé neonové grafy bez zamrzání při změnách čísel.
## 17.394.0
- **Plynulejší běh grafů:** Bezšvový posun křivek a výraznější neonová záře hlavního grafu.
## 17.393.0
- **Oprava zamrzání grafů:** Grafy v Přehledu už nezamrzají na několik sekund a plynule plynou.
## 17.392.0
- **Oprava neviditelných grafů:** Křivky v Přehledu se znovu správně zobrazují a animují.
## 17.391.0
- **Rychlejší AI a Fan Health:** Méně alokací v horkých cestách a sladění posledních popupů s barvami motivu.
## 17.390.0
- **Vstupní animace grafů:** Křivky v Přehledu se plynule vykreslí při otevření a sladí se s barevným motivem.
## 17.389.0
- **Rychlý návrat k výchozímu vzhledu:** Do výběru motivů přibyla karta Výchozí Glass.
## 17.388.0
- **Výraznější barvy motivů:** Sytější barevné motivy se promítají i do Tray popupu, Updateru a oznámení.
## 17.387.0
- **Čtyři nové barevné motivy:** Karmín, Aurora, Smaragd a Fialová sladí pozadí, karty, tlačítka i přepínače.
## 17.386.0
- **Tyrkysový indikátor DWM:** Tray popup lépe sladí stav DWM s aktuálním vzhledem.
## 17.385.0
- **Čistší Tray popup:** Odstraněny zbytečné rámečky a popup působí jako jedna ucelená plocha.
## 17.384.0
- **Výraznější karmínový Tray popup:** Hlubší barvy a jemnější detaily.
## 17.383.0
- **Nový vzhled Tray popupu:** Kompletní vizuální předělání ve stylu tmavého obsidiánu a karmínu.
## 17.382.0
- **Úspornější Adaptive Power a EPP:** Méně alokací a plynulejší běh na pozadí.
## 17.381.0
- **Úspornější AI Smart a Fan Health:** Snížené zatížení při sledování ventilátorů a AI rozhodování.
## 17.380.0
- **Lepší výkon her bez zásahu anti-cheatu:** Vyladěná práce s CPU cache a bezpečné chování vůči hrám.
## 17.379.0
- **Chytřejší využití L3 cache:** Aktivní hra nebo aplikace dostane přednostně bližší cache a běh je úspornější.
## 17.378.0
- **Vyladění CPU cache:** Čistší L3 cache pro hlavní výkon a nízkolatenční audio.
## 17.377.0
- **Přesnější řízení napájení:** Power plán správně reaguje na aktuální režim adaptivního napájení.
## 17.376.0
- **Ladnější Updater a Tray:** Vizuální i výkonnostní vylepšení oken aktualizací a tray popupu.
## 17.375.0
- **Odlehčení Tray a sledování ventilátorů:** Pátá vlna výkonových optimalizací na pozadí.
## 17.374.0
- **Rychlejší aplikace jako celek:** Čtvrtá vlna optimalizací pro běh, ovládání i Přehled.
## 17.373.0
- **Výkonnější AI a DWM Optimizer:** Třetí vlna optimalizací na pozadí.
## 17.372.0
- **Plynulejší běh na pozadí:** Druhá vlna optimalizací DWM Optimizeru, AI a ventilátorů.
## 17.371.0
- **Vylepšený AI DWM a Smoothness Optimizer:** Vyšší výkon a přesnější plynulost systému.
## 17.370.0
- **Bez probliknutí při startu a vypnutí:** Plynulejší spuštění i ukončení aplikace.
## 17.369.0
- **Úklid kódu:** Odstraněny nepoužívané části pro čistší a lehčí aplikaci.
## 17.368.0
- **Lepší filtry Debloatu:** Vylepšené filtrování a úklid kódu.
## 17.367.0
- **Bezpečnější DWM Optimizer:** Správné rozpoznání CPU topologie a bezpečný běh.
## 17.366.0
- **Audit AI Smoothness Engine:** Kontrola stability a přesnosti plynulého běhu.
## 17.365.0
- **Chytřejší AI plánování:** Nová metrika Aktivní AI a lepší rozhodování.
## 17.364.0
- **Jednodušší stav Smoothness Engine:** Jednotná cesta pro řízení plynulosti.
## 17.363.0
- **Živý stav DWM:** Přehledněji vidíte, co DWM Optimizer právě dělá.
## 17.362.0
- **AI Smoothness Engine:** Automatické ladění plynulosti systému na pozadí.
## 17.361.0
- **Nativní WinCompositorGuard:** Modernější a spolehlivější správa vykreslování oken.