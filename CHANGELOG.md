# Changelog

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
## 17.442.0
- **Přehlednější historie změn:** Všechny poznámky k vydání jsou teď kratší a psané lidsky — bez technických detailů a interních názvů. Rychleji zjistíš, co každá verze přinesla.
## 17.441.0
- **Přichytávání oken podle FluidWin:** Okna se po přetažení k okraji obrazovky plynule usadí na místo — nahoru maximalizují, do stran na půlku, do rohů na čtvrtinu. Během tažení ukazuje skleněná předzvěst cílovou zónu.
- **Výběr rozložení:** Klávesa Win+Z nebo chvilka s kurzorem nad tlačítkem maximalizace otevře nabídku rozložení: dvě půlky, 2/3 + 1/3, tři sloupce nebo čtyři čtvrtiny. Kliknutím se okno do vybrané části přesune.
- **Klávesy a maximalizovaná lišta:** Win+←/→ přepíná půlky, čtvrtiny, střed a sousední monitor, Win+↑/↓ maximalizuje a vrací okno. Tažením nebo dvojklikem na lištu maximalizovaného okna ho vrátíš.
- **Bezpečné převzetí Snapu:** Po dobu běhu se dočasně vypne nativní Snap Windows a po vypnutí efektu nebo ukončení se spolehlivě vrátí. Okna spuštěná jako správce zůstávají na Windows.

