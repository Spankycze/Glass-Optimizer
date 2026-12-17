# Changelog

## 17.432.0
- **Nová sekce Glass s vypínači jednotlivých efektů + oprava spolehlivosti maximalizace/restore animací (`src/SpankyhoOptimizer/MainWindow.Glass.cs`, `Services/GlassEffectsSettingsService.cs`, `MainWindow.Shell.cs`, `MainWindow.ShellHelpers*.cs`, `Services/CatalogService.cs`, `MainWindow.NewFeatures.cs`, `native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Sekce Glass v levém menu:** nová stránka `glass` (katalog, sidebar ikona a barva, hero, karty) obsahuje Glass Taskbar a Animace oken (FluidWin) s hlavním vypínačem a samostatnými přepínači pro každý efekt. Každý řádek má vlastní popis, co přesně dělá a stavový text:
    - **Glass Taskbar** — průhledné sklo Edge-to-Edge Liquid Shelf (existující `taskbar-glass.txt`).
    - **Otevírání oken** — pružinová apertura 8 % → 100 % (450 ms) nebo reverzní genie z ikony taskbaru + 150 ms odhalení / 120 ms fade.
    - **Zavírání oken** — 3 % nadseknutí, zmenšení na 86 % a rozplynutí za 300 ms.
    - **Minimalizace a obnova (genie)** — genie do/z ikony taskbaru (500/450 ms).
    - **Maximalizace a obnova (zoom)** — zoom cage 240 ms max / 130 ms restore + 100 ms fade.
    - **Snap animace (layouty, Win+šipky)** — 300 ms křivka `1 − cos(π/2·t)` + 100 ms fade.
    - **Gelatina při tažení okna** — elastická 14×11 mřížka s pružinami a stínem.
    Každý efekt se ukládá atomicky do `%LOCALAPPDATA%\SpankyhoOptimizer\glass-effect-<key>.txt` (`open`, `close`, `genie`, `zoom`, `snap`, `jelly`; chybějící soubor = zapnuto kvůli zpětné kompatibilitě) službou `GlassEffectsSettingsService` s read-back verifikací. RuntimeHost čte vypínače za běhu: vypnutý `open` neruší otevírání, `close` nezobrazí close fotku, `genie` vypne minimalizaci/obnovu (a při vypnutí během skrytého okna ho `reveal_window` vrátí), `zoom`/`snap` přeskočí hide+overlay a nechá nativní změnu, `jelly` vypne gelatinu (tažení jen aktualizuje `moving` proti snap animaci). Karty Glass Taskbar a Animace oken byly z Nové Funkce přesunuty do Glass (v Nové Funkci zůstal odkaz s popisem); toggle rows po úspěchu obnoví stránku i pro `_section == "glass"`.
  - **Spolehlivost maximalizace/restore (časté vynechání animace):** `LOCATIONCHANGE` mohl dorazit dřív než se přepnul `IsZoomed` (nebo naopak), takže původní kód buď spustil Snap místo Zoomu, nebo nastavil `pending_zoom` a čekal na další event, který už nepřišel. Nyní se změna velikosti bez změny zoom stavu odloží o 50 ms (`PendingSnap` s `from`, `to`, `prev_zoomed`, `due`); při ticku se přečte aktuální `IsZoomed` a rect: pokud se zoom stav mezitím přepnul, přehraje se **Zoom** z původního `from` rectu (i když už přišel jen jeden event se stejnými rozměry), jinak se přehraje **Snap** (jen pokud efekt `snap` zapnutý). Při `zoom_changed` se použije `pending_snap.from`, případně `find_old_photo_rect` (stará fotka z foreground/photos s jiným rozměrem/pozicí); `pending_snap`/`pending_zoom` se čistí při destroy/hide/minimize/MOVESIZESTART. Tím je maximalizace a restore spolehlivá při dvojkliku na titulbar, tlačítku i Win+šipkách bez závislosti na pořadí eventů.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; `dotnet build SpankyhoOptimizer.csproj -c Debug -p:Platform=x64 --no-restore` 0 chyb; živé ověření maximalizace/restore, gelatiny, snapu a přepínačů Glass efektů po instalaci.
## 17.431.0
- **Animace oken — gelatina při tažení a FluidWin animace snap placementu (`native/Spanky.RuntimeHost/src/window_animation/{mod,win32}.rs`, `native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`):**
  - **Gelatina (jelly drag):** hook nově sleduje `EVENT_SYSTEM_MOVESIZESTART`/`MOVESIZEEND`. Při tažení okna (kurzor uvnitř viditelného rectu, ne maximalizované) se po prvním skutečném posunu okna schová skutečná window (`WS_EX_LAYERED`, alpha 1) a přes GPU overlay se kreslí před-tažná fotka na 14×11 elastické mřížce se stejnou fyzikou jako FluidWin (pevný bod pod kurzorem, měkké pružiny 300–1800 vzdáleností od kurzoru, 4 substepy, clamp 80 px, „colla“ okolí kurzoru). Přes něj se kreslí FluidWin stínový prstenec 80 px se shaderovým `ombra`/`alza` (stín se při zvednutí rozostří a ztmavne). Po puštění tlačítka mřížka doskívá na finální rect (timeout 2,5 s), pak se skutečné okno vrátí pod fotkou za 150 ms (`GENIE_FADE_WINDOW`) a fotka zmizí za 100 ms. Klik bez pohybu ani změna velikosti (resize) gelatinu nespustí a okno se vůbec neschová. Guard při chybě/stopu vždy uvolní fotku, overlay i layered stav okna. C++ `disegna` má zvětšený vertex buffer (1024 vertexů), aby se stínová mřížka 16×13 vešla do jednoho Map/Draw batche.
  - **Snap animace:** `LOCATIONCHANGE`, který změní velikost okna bez změny zoom stavu (Windows Snap Layouts, Win+šipky, přichycení k okraji) a není součástí aktivního tažení, se nyní animuje FluidWin snap křivkou `1 - cos(π/2 · t)` po dobu 300 ms (`Motion::Snap`) přes stejnou zoomovou mřížku 12×9 s uniformním crop-to-fit a stínem, následuje okamžité odhalení okna a 100 ms fade fotky. Využívá se stará fotka z foreground cache, pokud odpovídá předchozímu rectu; bez ní se neanimuje. Nativní Windows Snap Layouts zůstávají dostupné (neměníme registry ani systémové SPI).
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; živé testy gelatiny (tažení myší), snapu (Win+Left/Right / native snap) a regresní testy open/min/restore/max/close/Glass Taskbaru po instalaci.
## 17.430.0
- **Animace oken — přesné sladění s FluidWin 1.6.1 (otevírání, zoom, z-order genie) (`native/Spanky.RuntimeHost/src/window_animation/{genie,mod,surface,win32}.rs`, `native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`):**
  - **Otevírání oken podle FluidWin:** původní 300ms „open bounce“ (86 % → 103 % → 100 %, odvozený z close křivky) byl nahrazen skutečnou FluidWin aperturou. Okno otevřené mimo taskbar roste ze středu pružinovou křivkou `scale = 0.08 + 0.92 * (1 - exp(-7x) * cos(5.4x))` s fade-in prvních 40 % času po dobu 450 ms. Okno otevřené kliknutím na tlačítko na taskbaru (kurzor v okamžiku `EVENT_OBJECT_SHOW` nad `Shell_TrayWnd`/`Shell_SecondaryTrayWnd` + UIA cíl) se rozvine reverzním genie z ikony 450 ms. Po obou stylech následuje FluidWin odhalení: rampa skutečného okna 150 ms, 35 ms DWM rezerva a rozplynutí fotky 120 ms (celkem ~755 ms).
  - **Zoom podle FluidWin:** po 240 ms maximalizace (110 ms příprava s 12% stažením + 130 ms let) / 130 ms restore se skutečné okno okamžitě ukáže v cílové velikosti pod neprůhlednou fotkou; fotka pak mizí 100 ms (`DISSOLVENZA_MINI * 2`) smoothstepem. Odstraněna dřívější zbytečná 60ms rampa alpha okna (dříve zoom trval 432/319 ms místo 340/230 ms).
  - **Z-order jako FluidWin:** GPU overlay už není vždy nad vším — při zobrazení se vloží za `Shell_TrayWnd` (při absenci okna fallback `HWND_TOPMOST`), takže genie vjíždí za tlačítka/ikonu taskbaru místo kreslení přes panel.
  - **Bez dvojí animace:** `on_minimize_end` ruší případný čekající `pending_open`, aby restore z minimalizace nespustil ještě aperturu.
  - **Ověřeno proti FluidWin 1.6.1:** zdroj FluidWin (`genio.h`, `fluidwin.cpp`) a Craft Anything triage (`FluidWin.exe` 1.6.1, SHA-256 `8da39e0d901207e0716a6ac47cbfb50253f8fe27c5887afdb5fe72bd1227ce94`) potvrdily shodu křivek genie (`griglia`, `curvaGenio`), restore (`curvaRipristino`, `1 - morbido((p-0.92)/0.08)`), close (`passoChiusure`) a zoom (`passoZoomMolla`); nově odpovídá i apertura (`elementoCrescita`), fade timing a z-order. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.
## 17.429.0
- **Hloubková oprava animací oken a Glass Taskbaru — stabilita, úniky a Start dlaždice (`native/Spanky.RuntimeHost/src/window_animation/{mod,surface,win32}.rs`, `native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`, `native/Spanky.RuntimeHost/src/taskbar_glass.rs`, `native/Spanky.RuntimeHost/cpp/taskbar_glass_hook.cpp`, `native/Spanky.RuntimeHost/src/main.rs`):**
  - **Animace oken — zaniklé/ukryté okno už nezanechá rozbitý stav:** `EVENT_OBJECT_DESTROY` je oddělené od `EVENT_OBJECT_HIDE`. Při zničení okna (i minimalizovaného/skrytého) se uklidí `tracked`, fotky, čekající operace a záznam v `hidden_map` bez zásahu do už zaniklého HWND, takže po recyklaci HWND nové okno nezdědí cizí `WS_EX_LAYERED`/alpha. Zavření okna s čekajícím close kandidátem (včetně hide-to-tray) dál přehraje close animaci.
  - **Plná fronta rendereru už nenechá okno neviditelné:** když je queue plná/odpojená a job s `reveal: Some(hwnd)` se zahodí, okno se okamžitě vrátí přes `reveal_window` místo aby zůstalo s alpha 1 do restartu enginu.
  - **Průhledná okna a okraje:** `set_hidden_alpha` už u již průhledného okna nepřekročí jeho původní alpha; při změně geometrie (maximalizace/restore/snap) se zruší případný close kandidát z custom tlačítka v pravém horním rohu.
  - **DPI a multi-monitor:** RuntimeHost si před vytvořením overlaye nastaví Per-Monitor V2 DPI awareness, takže Win32/GDI, UIA rect taskbar tlačítka i DirectComposition overlay používají fyzické pixely i při škálování 125/150/200 %.
  - **Čistší ukončení:** RuntimeHost při návratu z `run_mode` vždy zruší token a spojí animační i taskbar vlákna (i chybová cesta), takže se okna a taskbar vždy obnoví.
  - **GPU overlay (`spanky_genio.cpp`):** každá neúspěšná inicializace (bez HW D3D, RDP, chyba shaderu/swapchainu) uvolní okno, device, swapchain i DComp přes `chiudi()` — opakované jednosekundové retry už neleakují HWND a COM objekty. Přidáno uvolnění error blobů, kontrola HRESULT shaderů/layoutu/SetContent a první neviditelný frame open bounce se prezentuje (vsync pacing místo spinningu).
  - **Glass Taskbar — oprava Start dlaždice:** původní ukládání `ReadLocalValue` IReference a jeho předání zpět do `SetValue` při obnově házelo `E_NOINTERFACE (0x80004002)` a přerušilo restore (Start dlaždice mohla zůstat s vlastním borderem/zaoblením). Nyní se ukládají typované hodnoty (`Brush`, `Thickness`, `CornerRadius`), obnova je po jednotlivých vlastnostech s vlastním ošetřením chyb a rozpozná i vlastní hodnoty zanechané starším helperem (při upgradu je místo uložení jako baseline vyčistí na výchozí šablonu). Log už neobsahuje `start tile failed`.
  - **Glass Taskbar — oprava obnovy BackgroundFill/BackgroundStroke po vypnutí:** vlastní zápis `FillProperty` může XAML doručit property callback až po resetu `g_applying`; `OnFillChanged` pak uložil náš glass gradient/rim jako „původní“ baseline a po vypnutí se obnovil zpět glass fill místo stock panelu (taskbar zůstal průhledný i při `taskbar-glass=0`). `IsOwnFillBrush` nyní rozpozná vlastní 4stopý glass gradient i 5stopý rim, vlastní callback ignoruje (stejně `OnStartBackgroundChanged` ignoruje vlastní 2stopý Start gradient) a `ApplyOne` při obnově rozpozná vlastní/polluted `t.saved` a použije `ClearValue` na stock šablonu (self-heal i po upgradu ze staršího helperu). Živě ověřeno testem v4t: proto 4 / tracked 4, SET_TRANSPARENT i SET_ORIGINAL bez chyb v logu, po restore `fill=null` a pixely přesně shodné se stock baseline (`1500,26` on (38,51,48) → off (10,25,22) = stock (10,25,22), `1500,40` (14,24,26) → (7,18,20) = stock, `1700,40` (15,44,45) → (8,38,40) = stock).
  - **Glass Taskbar — scoped restore a protokol v4:** helper používá `Inject.v4`/`Ctl.v4` (lze ho načíst do běžícího Exploreru bez restartu), `restore_own` vrací jen námi aplikované fill/accenty (neshazuje accent jiné aplikace, když je naše funkce vypnutá), živé ctl/taskbar handles se drží i při přechodném selhání dotazu, startovní cleanup běží jen když existuje náš helper control a `send_fill` ověřuje protokolovou odpověď; při selhání načtení helperu se modul uvolní (`FreeLibrary`).
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; živý test Start dlaždice (protokol v3t) i fill/rim restore (v4t) v běžícím Exploreru bez jediné chyby v logu (dříve `80004002`), tray divider aktivní.
## 17.426.0
- **Oprava animací — obří fan-shaped artefakty s tapetou/ikonami místo okna (Chrome, Rusty Files, DirectComposition) (`native/Spanky.RuntimeHost/src/window_animation/surface.rs`, `win32.rs`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`):**
  - **Příčina:** 17.425 u oken s `WS_EX_NOREDIRECTIONBITMAP` přeskočila `PrintWindow` a použila přímý `BitBlt` ze obrazovky. Když okno nebylo právě viditelně vykreslené (restore z minimalizace, první frame okna nebo překrytí), sejmul se desktop (tapeta + ikony) a genie/open animace pak kreslila obří fan-shaped tapetu místo okna — přesně artefakt z videa.
  - **Oprava:** `capture_window` znovu zkouší nejdřív `PrintWindow(PW_RENDERFULLCONTENT)` pro všechna okna; živý test PrintWindow: Chrome `460/460`, Rusty Files / Zed `400/441`, OpenCode `399/441` non-black vzorků. `BitBlt` ze obrazovky zůstává jen jako fallback při černém PrintWindow. Retry capture, UIA genie cíl do ikony a open bounce z 17.425 zůstávají.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Karta Animace oken upravena na „PrintWindow + fallback + retry“.

## 17.425.0
- **Animace oken — genie do skutečného tlačítka taskbaru, open bounce a robustnost pro Rusty Files / DirectComposition (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`, `surface.rs`, `genie.rs`, `win32.rs`, `Cargo.toml`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`, `README.md`):**
  - **Genie do ikony aplikace:** `taskbar_target` nyní přes UI Automation (`IUIAutomation`, COM inicializované na hook vlákně) najde skutečné tlačítko okna na `Shell_TrayWnd`/Shell_SecondaryTrayWnd podle názvu okna a spočítá „mouth“ kolem ikony (22/48 px od levého okraje tlačítka). Minimalizace/obnova už nemíří do prázdného středu taskbaru, ale do ikony s popiskem (ověřeno: Rusty Files → `RAM Guard - rustyfiles`, rect `1042,1392,1217x48`). Fallback zůstává střed taskbaru.
  - **Open bounce (FluidWin):** hook `EVENT_OBJECT_SHOW` + `Motion::Open` přehraje otevření nového okna jako jemné zvětšení z 86 % s 3% překmitem a prolnutím (opačná křivka `close_frame`), 300 ms. Capture po 70 ms s retry až 6×60 ms, takže se chytí i pomalu kreslená GPU okna; aplikuje se jen na foreground kandidáty, ignoruje maximalizovaná/iconic okna a restore z minimalizace.
  - **Rusty Files / GPU okna:** `capture_window` přeskočí `PrintWindow` u oken s `WS_EX_NOREDIRECTIONBITMAP` (GPUI/Zed `Zed::Window`) a rovnou použije `BitBlt` z obrazovky; `capture_now` má retry při černém/prázdném snímku; zoom refresh pro DirectComposition okna po 3 neúspěších ukončí (žádná zaseknutá aktivní timer smyčka).
  - **Ověřeno:** živý debug engine s Rusty Files: open bounce overlay 487 ms, minimalizace 515 ms, obnova 789 ms, maximalizace 427 ms, obnova z max 313 ms, zavření 300 ms; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Karta Animace oken a README aktualizovány.

## 17.424.0
- **Glass Taskbar — finální směr C: Edge-to-Edge Liquid Shelf (`native/Spanky.RuntimeHost/cpp/taskbar_glass_hook.cpp`, `native/Spanky.RuntimeHost/src/taskbar_glass.rs`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`, `README.md`):**
  - **Sklo přes XAML:** helper protokolu v2 (`Ctl.v2`/`Inject.v2`) kreslí do `BackgroundFill` vertikální glass gradient (jemný bílý lesk nahoře → čiré sklo → lehký tmavý spodní nádech), `BackgroundStroke` dostává jemný světelný horní lem, Start (`LaunchListButton` → `BackgroundElement`) skleněnou dlaždici s 1px okrajem a zaoblením 10 px a `SystemTrayFrameGrid` tenkou vertikální linku před trayem. Window accent je v režimu se sklem plně čirý (color 0, flags 2), takže tapeta a okna jsou vidět bez šedého zákalu; při nedostupném helperu zůstává fallback accent tón.
  - **Bezpečná obnova:** při vypnutí/ukončení/pádu hostu se vrátí původní Fill/Stroke, Start dlaždice i odstraní oddělovač tray; bez registru, služeb či restartu Exploreru. Nové prvky se aplikují i při rekonstrukci XAML (Explorer restart / theme change) přes `OnElementAdded`; `BackgroundElement` Startu má property callback proti přepsání visual state.
  - **Ověřeno:** živý test v2 helperu na nainstalované 17.423.0 (dočasně vypnutý starý host): Start dlaždice, horní lem (řádek y0 ~105–140), jemný gradient, aktivní pill a oddělovač tray viditelné; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Karta Nové funkce a README aktualizovány na směr C.

## 17.423.0
- **Glass Taskbar — skutečně průhledné clear sklo místo tlumeného akrylu (`native/Spanky.RuntimeHost/src/taskbar_glass.rs`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`, `README.md`):**
  - **Příčina, proč to vypadalo pořád neprůhledně:** předchozí `AcrylicBrush` s `BackgroundSource=Backdrop` a břidlicovým tónem `0x55405060` (alpha 85) v kombinaci s `TintOpacity`/`TintLuminosityOpacity` přes tmavý obsah splýval do ploché tmavé lišty; tapeta pod panelem nebyla zřetelně vidět.
  - **Nový režim:** helper nyní dostává `CB_FILL_TRANSPARENT` (`BackgroundFill` i `BackgroundStroke` plně průhledné) a RuntimeHost aplikuje clear accent `ACCENT_ENABLE_TRANSPARENTGRADIENT` s flags 2 a jen velmi jemným tónem — tmavý motiv `RGBA(64,80,96)` alpha 48 (`0x30605040`), světlý `RGBA(242,246,252)` alpha 36. Tapeta i obsah oken jsou pod taskbarem čisté a zřetelně vidět; jemný nádech drží čitelnost ikon. Fallback accent zůstává jen pro případ nedostupného helperu.
  - **Ověřeno:** na živém taskbaru (přes Firefox) clear režim ukazuje lesní tapetu pod panelem čistě (`px100=17,32,37 px900=4,8,9 px1700=19,49,49 px2300=6,28,39` pro alpha 0; s jemným tónem `px100=26,41,48 px900=15,21,25 px1700=27,55,58 px2300=17,38,50`); `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Karta v Nové funkce a README aktualizovány na průhledné clear sklo.

## 17.422.0
- **Glass Taskbar — skutečné průhledné acrylic sklo přes XAML Diagnostics (`native/Spanky.RuntimeHost/src/taskbar_glass.rs`, `native/Spanky.RuntimeHost/cpp/taskbar_glass_hook.cpp`, `build.rs`, `build-runtime-host.ps1`, `build-release.ps1`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`):**
  - **Příčina, proč byl panel jen podbarvený:** Windows 11 kreslí pozadí taskbaru vlastní XAML výplní v Exploreru; samotný window accent přes ni jen mírně prosvítal a na tmavé tapetě vypadal téměř neprůhledně.
  - **Řešení:** přibyl malý pomocný modul `SpankyhoOptimizer.TaskbarGlass.dll` (adaptace MIT `ClearBarHook` od vozalica, zachované copyright/licenční ujednání v `cpp/CLEARBAR_LICENSE.txt`). RuntimeHost ho načte přes thread-local `WH_CALLWNDPROC` hook na taskbar vlákně a XAML Diagnostics (`InitializeXamlDiagnosticsEx`), najde `Taskbar.TaskbarBackground` → `BackgroundFill`/`BackgroundStroke` a nahradí výplň `Backdrop` `AcrylicBrush`; po dobu override potlačí vlastní accent Exploreru na `Shell_TrayWnd`/`Shell_SecondaryTrayWnd`.
  - **Vzhled:** tmavý motiv používá jemně tónované břidlicové sklo `RGBA(64,80,96)` s alpha 85 (hex `55405060`), světlý motiv ledové sklo `RGBA(242,246,252)` s alpha 85. Tapeta i obsah oken taskbarem reálně prosvítají s jemným rozostřením. Pokud helper nelze načíst, RuntimeHost se vrátí k původnímu accent tónu.
  - **Bezpečná obnova a updaty:** po vypnutí přepínače, ukončení hostu i při pádu hostu (watchdog v DLL sleduje PID hostu) se vrátí původní XAML brush a Explorer znovu aplikuje stock vzhled; žádný zápis do registru, změna služeb ani restart Exploreru. DLL se buildí s RuntimeHostem a do Exploreru se načítá z obsahově adresované kopie v `%LOCALAPPDATA%\SpankyhoOptimizer\taskbar-glass-<hash>.dll`, takže aktualizace Optimizeru neblokuje již namapovaný soubor.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; živý test Rust controlleru: na modrém pozadí taskbar pixel `47,47,47` → `45,82,120` → po vypnutí přesně `47,47,47`; na tmavé tapetě `34,34,34` → `30,41,47` / `34,57,64` / `27,42,51` → po vypnutí `34,34,34`. Karta v Nové Funkce aktualizována na skutečné průhledné acrylic sklo.

## 17.421.0
- **Glass Taskbar — kouřový glass tón místo mléčného akrylu (`native/Spanky.RuntimeHost/src/taskbar_glass.rs`, `src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`):**
  - **Příčina mléčného vzhledu:** tmavý tón používal `ACCENT_ENABLE_ACRYLICBLURBEHIND` (state 4, flags 2) s příliš světlými kanály, které přes šedou XAML výplň taskbaru přidávaly mléčný šedomodrý zákal.
  - **Nový tón:** přepnuto na `ACCENT_ENABLE_TRANSPARENTGRADIENT` (state 2, flags 0), který není tak frostovaný a více propouští pozadí. Tmavý motiv používá tmavý kouřový navy tón `RGBA(10, 22, 40)` s alpha 150, světlý motiv jemný ledový `RGBA(220, 234, 250)` s alpha 136. Text karty v Nové funkce upraven na „Kouřové sklo“ / tmavý podbarvený glass tón.
  - **Ověřeno:** na modrém pozadí taskbaru pixel `45,45,45` → `33,51,70` (předchozí akryl `37,49,63`); na tmavé ploše `32,32,32` → `28,34,42`, po vypnutí přesně zpět `32,32,32`; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Oprava timer leaku z 17.420 zůstává zachována.

## 17.420.0
- **Kritická oprava: únik USER timerů v engine animací oken způsoboval přeplnění kvóty Window Manageru, vysoké CPU RuntimeHostu a nefunkční tray (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Příčina:** adaptivní hook timer volal opakovaně `SetTimer(0, 1, interval, 0)` s pevným ID. Na thread timeru se volání s pevným ID nereusovalo jako náhrada, ale vytvářelo stále nové timery; jejich zprávy `WM_TIMER` pak znovu volaly `arm_hook_timer` a počet timerů/USER objektů explodoval až k systémovému limitu 10 000. RuntimeHost kvůli tomu trvale žrál jedno jádro (9–16 %) a při kliknutí na tray hlásil `os error 1158` („proces použil celý příděl popisovačů pro objekty Window Manageru“) — tray hover popup, kontextové menu ani otevření aplikace nefungovaly.
  - **Oprava:** timer se nyní spravuje přes thread-local `(skutečné vrácené ID, interval)`. Při změně intervalu (50 ms aktivní / 200 ms idle) se starý timer nejdřív `KillTimer` a nový se vytvoří jako thread timer `SetTimer(0, 0, interval, 0)`; opakované nastavení stejného intervalu je no-op a při ukončení vlákna se timer uklidí přes `kill_hook_timer`.
  - **Ověřeno:** motion_probe 2,5 s + 2,5 s klidu: USER objekty **13 → 13** a CPU delta **0 ms** (před opravou 1051 → 10000 USER a trvalé vytížení); animace dál fungují (debug GPU: 516 / 789 / 427 / 314 ms); `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169. Po instalaci ověřen nízký počet USER objektů RuntimeHostu, CPU v klidu a obnovený tray/app.

## 17.419.0
- **Nové Funkce — Glass Taskbar: průhledný akrylátový glass efekt na výchozí hlavní panel Windows (`src/SpankyhoOptimizer/MainWindow.NewFeatures.cs`, `src/SpankyhoOptimizer/Services/TaskbarGlassSettingsService.cs`, `native/Spanky.RuntimeHost/src/taskbar_glass.rs`):**
  - **Karta v sekci Nové Funkce:** nový přepínač **Glass panel úloh (taskbar)** s popisem, stavem ZAPNUTO/VYPNUTO a okamžitým přepnutím; nastavení se ukládá atomicky a ověřuje read-backem do `%LOCALAPPDATA%\SpankyhoOptimizer\taskbar-glass.txt`. Funguje bez restartu Optimizeru i výchozího panelu.
  - **RuntimeHost služba `taskbar_glass`:** každých 400 ms čte nastavení a na `Shell_TrayWnd` + všech `Shell_SecondaryTrayWnd` (primární i vedlejší monitory) aplikuje `WCA_ACCENT_POLICY` s `ACCENT_ENABLE_ACRYLICBLURBEHIND` (flags 2). Tmavý motiv dostane hluboký modro-břidlicový glass (`ARGB AA402616`), světlý motiv mléčný frosted glass (`ARGB A5FAF0E8`) podle `SystemUsesLightTheme`; při změně motivu se tón přepne. Export `SetWindowCompositionAttribute` se načítá dynamicky přes `GetProcAddress`.
  - **Bezpečný a vratný zásah:** žádný zápis do registru, restart Exploreru ani injektáž do procesů — pouze composiční atribut okna panelu. Po vypnutí přepínače, zrušení nebo ukončení hostu se accent okamžitě vrátí na výchozí (`ACCENT_DISABLED`), při startu hostu se navíc uklidí případný zbytek po předchozím pádu. `main.rs` oba background thready při korektním ukončení joinuje.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; na živém taskbaru aplikace glass tón změnila pixely panelu a po vypnutí se panel vrátil do výchozího vzhledu (pixelová kontrola před/po). Po instalaci bude ověřen živý přepínač a návrat panelu.

## 17.418.0
- **Animace oken — samouzdravovací engine, GPU init retry a větší fronta jobů (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **GPU init retry místo trvalého výpadku:** když `spanky_genio_init()` na začátku selže, renderer už nezůstane navždy bez overlay; každou 1 s se inicializace D3D11/DirectComposition zopakuje. Než je GPU připravené, okna z jobů se jen korektně vrátí viditelná (`reveal_window`) bez zaseknutí.
  - **Watchdog obou vláken:** controller každých 260 ms kontroluje `is_finished()` hook i renderer vlákna; pokud některé skončí (panic nebo selhání message pumpu), Engine se uvolní včetně úklidu skrytých oken a transition marks a okamžitě se spustí nový, místo aby animace zůstaly potichu vypnuté.
  - **Větší fronta:** kanál `ToRenderer` zvětšen z 8 na 64 položek, takže rychlé dávky minimalizací/zoomů (Show desktop, rychlé přepínání oken) neshazují nové animace při `try_send` Full.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169; živý GPU test po instalaci ověří všechny 4 přechody, zavření a stavy oken.

## 17.417.0
- **Animace oken — robustnost proti občasnému vynechání animace (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Foreground event už nepřepisuje stav okna:** `EVENT_SYSTEM_FOREGROUND` nově jen doplní dosud nesledované okno (`ensure_tracked`), takže předchozí rect/zoom stav zůstane pro následný `LOCATIONCHANGE`. Řeší občasné chybějící zoom animace při maximalizaci/obnově, kdy foreground event dorazil dřív než resize event a starý stav smazal.
  - **Pending zoom přes více eventů:** pokud se změna zoom stavu a finální změna rectu rozdělí do více `LOCATIONCHANGE` eventů, engine si 800 ms pamatuje výchozí rect i směr (`PendingZoom`) a zoom spustí až s prvním změněným rectem; po spotřebování/vypršení se stav uklidí.
  - **Custom titulky aplikací (Electron/Chromium):** klik v pravém horním rohu (240×72 px) s hit testem `HTCLIENT` také pořídí fotku a připraví zavírací animaci (TTL 2000 ms); standardní tlačítka se dál řídí přes `HTCLOSE`/`HTCAPTION`/`HTMINBUTTON`/`HTMAXBUTTON`, takže max/min se nepřehlásí jako zavření.
  - **Minimize vs. hide:** `on_window_closed` ignoruje `EVENT_OBJECT_HIDE`, dokud je okno ikonické (`IsIconic`), takže skrytí při minimalizaci nespustí zavírací animaci; pending close se navíc čistí při minimalizaci i při novém zoomu.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 514 ms, obnova 791 ms, maximalizace 425 ms, obnova z maximalizace 318 ms; zavření 301 ms (okno zavřeno, overlay zmizel); během animace `layered=True alpha=1 flags=2`, finální `layered=False`. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.416.0
- **Animace oken — zavírání oken ve stylu FluidWin a oprava capture hooku (`native/Spanky.RuntimeHost/src/window_animation/*`, `native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`):**
  - **Zavírání oken:** po kliku na tlačítko Zavřít (`HTCLOSE` + `EVENT_SYSTEM_CAPTURESTART`) se předem pořídí čerstvá fotka okna; při následném `EVENT_OBJECT_DESTROY`/`EVENT_OBJECT_HIDE` do 1,6 s se přes GPU overlay přehraje FluidWin zavření — prvních 25 % času zvětšení na 103 %, pak zmenšení na 86 % s kubickým útlumem a rozpuštěním (`close_frame`), zaoblené rohy a nový `spanky_genio_draw_photo`. Neznámé destroy/hide eventy pending fotku nespotřebují (kontrola hwnd před odebráním). Po dobu 300 ms je okno již zavřené, takže animace nic neskrývá a nemůže blokovat okno.
  - **Oprava konstant capture hooku:** `EVENT_SYSTEM_CAPTURESTART/END` byly chybně `0x10/0x11` (= DIALOGSTART/END); opraveno na `0x08/0x09`, takže předchozí pre-capture na klik na titulek/minimalizaci/maximalizaci/obnovu skutečně funguje.
  - **Ověřeno (debug GPU RuntimeHost):** zavírací animace měřena 302 ms (cíl 300 ms), okno zavřeno, overlay zmizel; všechny 4 přechody 514/791/425/316 ms, během animace `layered=True alpha=1 flags=2`, finální `layered=False`. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.415.0
- **Animace oken — druhé kolo optimalizací: neprůhledný shader bez alfa fixupu, dávkové GPU mřížky a méně syscallů (`native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`, `native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Fotky jsou v shaderu neprůhledné:** pixel shader vrací `float4(c.rgb * a, a)` místo násobení `c.a`; capture pak kopíruje raw BGRA rovnou (`copy_from_slice` / `to_vec`) bez per-pixel OR alfy a GPU uploaduje přímo bez dalšího průchodu.
  - **Dávkové mapování GPU mřížek:** všechny řádkové stripy mesh elementu se zapíšou jedním `Map/Unmap` (max 320 vertexů) a nakreslí přes `Draw(count, startVertex)`; počet Map/Unmap na mesh klesl z 8–10 na 1 (zoom, stará fotka, stín).
  - **Bez zbytečných cross-process syscallů:** po opravě `LWA_ALPHA` v 17.413.0 už není potřeba každosnímkově znovu nastavovat alfu skrytého okna; odstraněno z pohybové smyčky (alfa se nastaví při skrytí a během odhalení), screenshoty zůstávají bez dvojího okna.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 512 ms, obnova 790 ms, maximalizace 428 ms, obnova z maximalizace 315 ms; frame screenshoty max/resmin čisté (jediná animovaná fotka, žádný černý blok), po animaci `layered=False`, overlay uklizen. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.414.0
- **Animace oken — optimalizace zachytávání, GPU uploadu a časovače (`native/Spanky.RuntimeHost/src/window_animation/*`, `native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`):**
  - **Zachytávání bez meziobrazovkového copy:** `capture_window_mode` čte přímo z DIB bufferu, ořezává rovnou do výsledného vektorového snímku a současně doplňuje neprůhlednou alfu (`0xFF`); zmizel plný celoobrazovkový buffer a druhá kopie při každém snímku.
  - **GPU upload bez zbytečné alokace:** `caricaFotoIn` už nekopíruje celý snímek do `std::vector` kvůli alfe (Rust ji dodává hotovou), při stejných rozměrech znovu používá existující texturu a SRV a jen aktualizuje obsah + mipmapy; živé překreslení zoomu tak nealokuje novou plnotexturovou pamět.
  - **Dedup živých snímků a úsporný timer:** zoom refresh porovnává 48×27 signaturu snímku, při dvou shodných zachycených snímcích přestane; zruší i nadbytečný `LOCATION_SETTLE` capture pro stejné okno. Hook timer jede 50 ms jen při aktivním čekajícím snímku/zoom refreshi, v klidu 200 ms (5 probuzení/s místo 20/s), s pevným ID 1 a čistým `KillTimer`.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 514 ms, obnova 791 ms, maximalizace 426 ms, obnova z maximalizace 317 ms; okno během animace `layered=True alpha=1 flags=2`, po animaci `layered=False`, overlay uklizen; screenshoty max_190/max_290/resmin_090/resmin_240 bez černého bloku (`blackRatio=0`/0.01 jen okolní tmavé pozadí). `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.413.0
- **Animace oken — skutečné skrytí okna pod overlayem, živé překreslení fotky zoomu a čisté přechody (`native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Oprava záměny konstant `LWA_ALPHA` / `LWA_COLORKEY` (`win32.rs`):** dříve se nastavoval color-key místo alpha, takže skutečné okno zůstávalo pod overlayem viditelné (u maximalizace/obnovy se objevovalo druhé okno). Nyní se okno skutečně zprůhlední (`LWA_ALPHA = 0x2`) a po animaci spolehlivě vrátí.
  - **Odolnost proti resetu alfy:** během pohybu se alfa skrytého okna každý snímek znovu potvrdí (`set_hidden_alpha(..., 1)`), takže aplikace jako WinForms, které po změně stylu nebo obnovení alfu přepíšou, nezobrazí okno pod fotkou.
  - **Živé překreslení fotky zoomu:** hook vlákno po maximalizaci/obnově 3× překreslí snímek okna (za 40 ms a dále po 65 ms, jen `PrintWindow` bez fallbacku na plochu), pošle ho rendereru a ten vymění texturu za běhu animace; řeší černý/nedokreslený nový snímek těsně po změně velikosti. Ostatní animace se řadí do `VecDeque`, takže se neztratí.
  - **Ověřeno frame-by-frame screenshoty (debug GPU):** maximalizace bez černého bloku i bez druhého okna, restore z minimalizace s jedinou genie fotkou, finální okno viditelné (`layered=False`), overlay uklizen; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.412.0
- **Animace oken — potlačení nativních DWM přechodů a spolehlivější stará fotka zoomu (`native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Bez dvojích animací:** sledovaná okna dostávají po dobu běhu enginu `DWMWA_TRANSITIONS_FORCEDISABLED` (jako FluidWin `spegniTransizioniNative`), takže nativní minimalizace/maximalizace/obnova nesoupeří s GPU genie/zoom overlayem. Příznak je označen vlastní window property a při vypnutí animací, ukončení enginu i při dalším startu po pádu se spolehlivě vrátí (`restore_stale_native_transitions`); ověřeno i ručním úklidem dvou oken po násilně ukončeném debug probe.
  - **Starší fotka zoomu i při odlišném DWM rámu:** párování staré fotky pro křížové prolnutí toleruje rozdíl hran do 16 px (maximalizovaný vs. normální DWM frame bounds) a jako fallback použije nejnovější fotografii stejného okna, takže crossfade nezmizí kvůli několika pixelům.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 514 ms, obnova 791 ms, maximalizace 422 ms, obnova z maximalizace 317 ms; okno po každé animaci vráceno viditelné (`layered=False`), overlay uklizen, `window-motion=1`. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.411.0
- **Animace oken — FluidWin 1.6.1 zoom v praxi: pružinová příprava, nezkreslené fotky a přesné odhalení (`native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`, `native/Spanky.RuntimeHost/src/window_animation/genie.rs`, `native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Přesné časy a křivky FluidWin 1.6.1:** maximalizace nejprve 110 ms připravuje stažení fotky až o 12 % a poté 130 ms cestuje smoothstepem; obnova z maximalizace cestuje přímo 130 ms bez přípravy (dříve 320 ms cubic).
  - **Zoom bez natahování fotek:** GPU 12×9 mřížka převzala FluidWin princip uniformního měřítka (cover) s oříznutím do rostoucího/menšího se okna místo natahování celé fotky; stará fotka zůstává věrná své původní velikosti, u okrajů měkce odchází (64px edge fade) a zůstává dominantní po většinu letu s rozpuštěním k příletu; stínový prstenec 80 px se stahuje spolu s fotkou.
  - **Přesné odhalení okna:** genie obnova podle FluidWin 1.6.1 — skutečné okno zesílí 150 ms pod neprůhlednou fotkou, následuje 35 ms rezerva pro DWM a 120 ms rozplynutí fotky; zoom si nechává rychlé odhalení 60 ms + 100 ms.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 515 ms, obnova 789 ms (450 ms genie + 150 + 35 + 120 ms odhalení), maximalizace 427 ms (240 ms let + 160 ms odhalení), obnova z maximalizace 314 ms (130 ms let + 160 ms odhalení); okno vráceno viditelné (`layered=False`), overlay uklizen. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 169/169.

## 17.410.0
- **Animace oken — FluidWin polish: čerstvá fotka před minimalizací, křížové prolnutí zoomu a plynulé odhalení okna (`native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`, `native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Pre-capture jako FluidWin:** hook `EVENT_SYSTEM_CAPTURESTART/END` + `WM_NCHITTEST` ověří klik na titulek nebo tlačítka minimalizace/maximalizace/obnovy a ještě před akcí Windows pořídí čerstvou fotku okna; minimalizace vybírá nejnovější snímek podle času pořízení, takže animace neukazuje starý obsah.
  - **Zoom s křížovým prolnutím:** GPU overlay má druhý texture slot; maximalizace/obnova plynule přecházejí starou fotkou (mizí během prvních ~65 % pohybu) přes novou živou fotku na cílové měřítko.
  - **Plynulé odhalení okna:** po dokončení se skutečné okno pod neprůhlednou finální fotkou rychle zesílí (60 ms) a následně se fotka přes něj rozplyne (100 ms), místo tvrdého střihu.
  - **Ověřeno (debug GPU RuntimeHost):** minimalizace 513 ms, obnova 643 ms (450 ms genie + 160 ms odhalení), maximalizace 506 ms, obnova z maximalizace 507 ms; okno vždy skryté během animace a po ní vrácené viditelné (`layered=False`), overlay uklizen. `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 168/168.

## 17.409.0
- **Animace oken — GPU renderer převzatý z FluidWin (MIT) místo softwarového rasteru (`native/Spanky.RuntimeHost/cpp/spanky_genio.cpp`, `native/Spanky.RuntimeHost/build.rs`, `native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Ověření zdroje:** místní `FluidWin.exe` i aktuální GitHub release `v1.6.1` mají shodný SHA-256 `8DA39E0D901207E0716A6AC47CBFB50253F8FE27C5887AFDB5FE72BD1227CE94`; přes Craft Anything (`triage`, `native-functions-list`, `native-strings-find`) byly ověřeny symboly `genio`/`gpu`/`DwmRegisterThumbnail`/`Windows.UI.Composition` a převzata MIT část `genio.h` (Copyright (c) 2026 Clooudy, uvedeno v hlavičce).
  - **D3D11 + DirectComposition overlay:** vlastní plnohodnotný GPU overlay (swapchain s premultiplied alpha, 160řádková genie mřížka, lineární/mipmap filtrování, zaoblené rohy, měkký stín, vsync `Present(1,0)`) — žádný CPU raster ani `UpdateLayeredWindow`; overlay je mimo animaci skrytý 1×1 mimo obrazovku.
  - **Skrytí skutečného okna a fotky:** během animace se okno dočasně nastaví na `WS_EX_LAYERED` + `LWA_ALPHA=1` (stejná technika jako FluidWin, včetně obnovy původního stylu/alfa a window property pro crash recovery při dalším startu RuntimeHostu); fotka okna se uloží při minimalizaci a použije při obnově, maximalizace/obnova používají živý snímek a po skončení se okno spolehlivě vrátí viditelné. Snímek se ořezává na `DWMWA_EXTENDED_FRAME_BOUNDS`.
  - **Cíl animace:** genie ústí doprostřed hlavního panelu (výchozí chování FluidWin bez vlastního docku) místo středu okna.
  - **Ověřeno:** GPU overlay běží, skrytí/obnova okna fungují; měřené trvání v nainstalované 17.409.0: minimalizace 515 ms (cíl 500 ms), obnova 464 ms (cíl 450 ms), maximalizace 337 ms, obnova z maximalizace 333 ms, okno po každé animaci vráceno viditelné (`layered=False`); `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 168/168.

## 17.408.0
- **Animace oken — výrazná optimalizace softwarového rasteru pro plynulé FPS (`native/Spanky.RuntimeHost/src/window_animation/genie.rs`):**
  - **Příčina trhaných animací:** rasterizér procházel celé bounding okno overlay včetně prázdných ploch a pro každý pixel znovu počítal `canonico`/`smoothstep`/`sample`/`premultiplied`; genie minimalizace velkého okna (~2580×1412 overlay) vycházela jen ~39 FPS a při zátěži systému ještě méně.
  - **Optimalizace:** `draw_genie` pro spodní/horní taskbar počítá řádkové parametry a rozsah `xl..xr` jednou na řádek, pixely mimo skutečný tvar genie vůbec nezpracuje, vnitřní pixely kopíruje přímo bez alpha premultiply a zdrojové x počítá DDA krokem místo dělení na každý pixel; `draw_zoom` kreslí jen aktuální aktivní obdélník a vnitřní pixely bez premultiply; otočené taskbary vlevo/vpravo mají původní korektní fallback.
  - **Ověřeno:** `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 168/168; živý test všech 4 přechodů animací po instalaci.

## 17.407.0
- **Animace oken — odstraněn závod při zachycení popředí po změně hooku (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - Po zrušení periodického timeru se snímek popředí plánoval na `EVENT_SYSTEM_FOREGROUND` + 140 ms. Pokud v okamžiku splnění `GetForegroundWindow()` ještě vracel přechodný předchozí HWND, naplánovaný snímek se zahodil a genie minimalizace se nespustila; nyní se snímek pořídí přímo pro HWND z eventu (po ověření `is_candidate`), takže minimalizace funguje spolehlivě i při rychlém přepnutí popředí.
  - **Ověřeno:** živý test všech 4 přechodů animací na debug RuntimeHostu prošel; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 168/168.

## 17.406.0
- **Animace oken — odstraněno periodické snímání popředí způsobující záseky videa a UI (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Příčina lagu:** periodický timer každých ~1,1 s volal `PrintWindow` na okno v popředí; u přehrávaného videa 1465×944 trvalo jedno volání ~19,4 ms, takže video/UI pravidelně zadrhávalo.
  - **Oprava:** snímek popředí se pořizuje jen jednorázově po změně popředí (nový dedikovaný hook `EVENT_SYSTEM_FOREGROUND`, settle 140 ms) a po dokončení přesunu/změny velikosti okna (debounce 260 ms); během přehrávání videa nebo nečinnosti v popředí se žádné periodické snímání nekoná.
  - **Sdílená cache:** snímky jsou sdílené přes `Arc<Snapshot>`; po obnově nebo zoomu se cache aktualizuje bez dalšího snímání a genie minimalizace zůstává funkční.
  - **Ověřeno:** živý test všech 4 přechodů animací na debug RuntimeHostu prošel; `cargo check --locked`, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo test --locked --lib` 168/168.

## 17.405.0
- **Animace oken — finální oprava časování timeru a minimalizační cache (`native/Spanky.RuntimeHost/src/window_animation/mod.rs`):**
  - **Maximalizace a obnova už nejsou přebité timerem:** průběžný timer snímku popředí aktualizuje jen cache snímku, mapu `tracked` řídí výhradně WinEvent hook; maximalizační i restore zoom tak spolehlivě dostanou předchozí normal/maximized rect.
  - **Bezpečná minimalizace při změně popředí:** pokud se popředí změní dřív, než dorazí zpožděný `EVENT_SYSTEM_MINIMIZESTART`, snímek minimalizovaného okna se dočasně uchová v `minimizing`, takže genie minimalizace se neztratí.
  - **Ověřeno:** živý test potvrdil overlay pro všechny čtyři přechody (minimalizace, obnova z minimalizovaného stavu, maximalizace, obnova z maximalizovaného stavu) a jejich následné uklizení; `Spanky.RuntimeHost` 168/168 testů, `cargo clippy --locked --lib -- -D warnings` 0 warningů, `cargo check --locked` OK.

## 17.404.0
- **Animace oken (Fluid / Genie) — živě ověřené opravy (`native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Minimalizace pozdního WinEventu:** out-of-context `EVENT_SYSTEM_MINIMIZESTART` dorazí až po minimalizaci okna (je již ikonické a mimo obrazovku). Engine nově průběžně ukládá snímek popředí (timer + `EVENT_SYSTEM_FOREGROUND`), takže genie minimalizace startuje ze skutečného předchozího snímku a rectu okna.
  - **Konec cross-process cloakingu:** `DWMWA_CLOAK` vrací pro cizí okna `E_ACCESSDENIED`, proto bylo cloaking odstraněno; maximalizace, obnova i návrat z minimalizovaného stavu nyní opravdu vykreslí overlay (zoom/genie) a po skončení overlay vždy zmizí.
  - **Cílový bod taskbaru:** `taskbar_target` počítá monitor z rectu okna přes `MonitorFromRect`, takže funguje i pro právě minimalizované okno.
  - **Ověřeno:** živý test s reálným oknem potvrdil overlay pro minimalizaci, obnovu z minimalizovaného stavu, maximalizaci i obnovu z maximalizovaného stavu; `cargo clippy --locked --lib -- -D warnings` 0 warningů, `Spanky.RuntimeHost` 168/168 testů.

## 17.403.0
- **Sekce „Nové Funkce“ v levém menu + animace oken + přesun DWM Optimizenu + changelog po aktualizaci (`MainWindow.NewFeatures.cs`, `MainWindow.UpdateChangelog.cs`, `native/Spanky.RuntimeHost/src/window_animation/*`):**
  - **Animace oken (Fluid / Genie):** nová systémová funkce inspirovaná FluidWin (MIT) — minimalizované okno se ohne a vcucne do hlavního panelu, maximalizace, obnova a návrat z minimalizovaného stavu jsou plynulé místo okamžitého skoku. Běží na pozadí v `Spanky.RuntimeHost` jako out-of-context WinEvent hook + průhledný click-through layered overlay (PrintWindow snapshot, genie křivka, softwarový raster, bez injektáže do aplikací). Přepínač `ZAP/VYP` ukládá stav atomicky do `%LOCALAPPDATA%\SpankyhoOptimizer\window-motion.txt`, RuntimeHost ho aplikuje do ~0,3 s na všechna běžná okna; při vypnutí nebo ukončení se overlay okamžitě uklidí.
  - **Nová sekce „Nové Funkce“ v levém menu:** karty s popisem, co každá funkce dělá — Animace oken (Fluid), DWM Optimizer (WinCompositorGuard & AI Smoothness) a Changelog po aktualizaci. DWM Optimizer byl přesunut ze stránky AI System Runtime sem (stejný přepínač, živý stav, subsystem pills i ukládání konfigurace zůstávají zachované).
  - **Changelog po aktualizaci:** po přechodu na novou verzi (např. z GitHub updatu) se při startu uprostřed aplikace jednou zobrazí Dark Glass dialog „Co je nového“ s vyčištěným changelogem aktuální verze; detekce využívá předchozí verzi z crash-loop guardu, takže fresh install nic neotravuje a rollback se nezobrazuje. V sekci Nové Funkce je i tlačítko pro ruční zobrazení changelogu verze.
  - **Ověření:** `cargo clippy --locked --lib -- -D warnings` 0 warningů, `Spanky.RuntimeHost` 168/168 testů, `dotnet build` 0 warningů/0 chyb.

## 17.402.0
- **Tray hover popup sjednocen do jednoho tónu na všech stranách (`native/Spanky.RuntimeHost/src/tray/visuals/paint.rs`, `native/Spanky.RuntimeHost/src/tray/tests.rs`):**
  - **Žádný dvojbarevný spád nahoře/dole:** základní tón se symetricky zvedá jen k horizontálnímu středu a stejně ztmavuje nahoře i dole; světla jsou zrcadlově symetrická (středový wash, stejné levé/pravé boční světlo, středový bloom) místo výrazného horního a dolního rozdílu.
  - **Symetrický glass lem:** jemný rim na všech čtyřech stranách ve stejném odstínu motivu místo výrazného horního odlesku a nestejných stran.
  - **DWM indikátor v barvě motivu:** aktivní/pozastavený/vypnutý stav už nepoužívá kontrastní cyan/amber/růžovou, ale světlejší a tmavší odstíny aktuálního motivu (tečka i štítek).
  - **Regrese:** v `crimson_backdrop_renders_obsidian_crimson_glow_safely` přibyl test shody horního a spodního pásu (±4 na kanál).

## 17.401.0
- **Tray hover popup — hlubší Dark Glass v jednom odstínu motivu (`native/Spanky.RuntimeHost/src/tray/visuals/paint.rs`):**
  - **Vrstvený glass efekt:** jemná elipsovitá vinětace ztmaví rohy a dodá kartě hloubku; přes horní okraj je široký vnitřní odlesk (26 px wash v barvě `ember_peak`) a ostrý 1,8 px specular rim v barvě motivu; oba svislé okraje mají tlumené rim světlo slábnoucí směrem dolů.
  - **Neonový akcentní pruh a LED tečky:** pruh u CPU přešel na válcový glint napříč šířkou (světlý střed, tmavší kraje, nejsilnější nahoře); stavová i DWM tečka mají malý specular highlight uvnitř glow.
  - **Čistší textura:** HUD mřížka je jemnější (`0,05–0,21` místo `0,06–0,26`), deterministické jemné zrno (`±0,9` jasu) rozbíjí pásmování tmavého gradientu.

## 17.400.0
- **Tray hover popup sjednocen do jednoho barevného odstínu motivu (`native/Spanky.RuntimeHost/src/tray/visuals/paint.rs`, `native/Spanky.RuntimeHost/src/tray/tests.rs`):**
  - **Jeden vertikální gradient místo diagonálního:** pozadí přešlo z diagonálního přechodu `bg_top -> bg_mid -> bg_bot` (levá a pravá strana měly jiný barevný spád) na čistě vertikální průběh podle `ny`, takže levá i pravá polovina karty sdílejí přesně stejný základní tón.
  - **Jedna odstínová rodina světel:** místo dvou kontrastních barevných glow (primary vlevo nahoře + secondary vpravo dole) jsou nyní čtyři jemná světla stejného odstínu motivu (široký horní wash, dva tlumené rohy, jemný ember vrchol). `secondary_glow` motivů Crimson/Aurora/Emerald/Violet změněno na tmavší odstín stejné barvy (dříve oranžová/fialová/cyan/růžová); stavy Error a Warning používají vlastní stejnooborové odstíny.
  - Test `crimson_backdrop_renders_obsidian_crimson_glow_safely` nově ověřuje i pravý dolní pixel (modrá složka > zelená, tedy žádný oranžový druhý odstín).

## 17.399.0
- **Nativní 60/120/144/240 Hz World-Space GPU scroll + 6-vrstvý Gaussian Neon Bloom pro všech 6 grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.GaugeRefs.cs`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`, `MainWindow.OverviewDashboard.LiveMetrics.Phases.Phases.cs`, `MainWindow.OverviewReferenceMeters.*`, `MainWindow.OverviewDashboard.Layout.Part02.cs`):**
  - **World-Space Continuous GPU Scroll (`300 s` bez jediného resetu `Translation.X`):** všech 6 neonových vrstev každého grafu žije v jednom světovém `Canvas` kontejneru (`waveLayer`), který klouže na DWM Compositoru při nativní frekvenci monitoru (60–240 Hz, ~0 % CPU). Stávající body si při každém novém vzorku zachovávají totožné světové souřadnice `worldX`, nový bod se jen dopíše za pravý okraj klipu — 0 % poskakování, 0 % 20Hz judderu.
  - **6-vrstvý Gaussian-falloff Neon Bloom:** plynulý exponenciální rozptyl světla od ostrého téměř bílého jádra (`+195` RGB) přes těsný neonový glow (`3,6`/`2,8 px`) a 3 soustředné měkké bloom aury (`7 -> 13 -> 22 px` na hlavním, `5 -> 9,5 -> 15 px` na spodních) + 4-stopová mlhová gradientní výplň pod křivkou.

## 17.398.0
- **3-vrstvý neon bloom efekt + plynulý 20 FPS osciloskopický tok všech 6 grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.SegmentedChart.cs`, `MainWindow.OverviewDashboard.GaugeRefs.cs`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`, `MainWindow.OverviewReferenceMeters.*`, `MainWindow.OverviewDashboard.Layout.Part02.cs`):**
  - **Odstraněno veškeré poskakování (`Translation.X` vs XAML desynchronizace):** nahrazeno přímým 20 FPS (`50 ms` `DispatcherTimer`, aktivní jen v živém Přehledu) sub-pixelovým posuvem po společné časové ose `DateTime.UtcNow` s `1,35 s` overscan bufferem — všech 6 grafů (Výkon systému, CPU, RAM, GPU, Úložiště, Síť) nyní teče v dokonalé synchronizaci bez jediného záškubu.
  - **3-vrstvý neon bloom efekt podle referenčního videa:** široký vnější neonový halo bloom (`StrokeThickness = 16` / `11,5` s `PenLineCap.Round`), střední sytý neonový glow (`7,5` / `5,5`), zářivě světlé bílo-akcentní jádro (`+135` RGB) a výraznější gradientní výplň pod křivkou.

## 17.397.0
- **Odstranění poskakování spodních 5 grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.GaugeRefs.cs`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`, `MainWindow.OverviewReferenceMeters.Render.cs`, `MainWindow.OverviewReferenceMeters.Part02.cs`):**
  - **Pravý okraj přímo na hraně klipu (`clipWidth`):** odstraněna 4px/2px mezera před pravým okrajem klipu, ve které dříve najednou vyskakoval nový segment; křivky CPU, RAM, GPU, Úložiště i Sítě nyní plynule vjíždějí zpoza pravé hrany stejně jako hlavní graf Výkon systému.
  - **Skrytí poskakující `EndDot` v živém UI + měřený `dt`:** tečka na konci křivky je v živém UI skryta (`Opacity = 0`, smoke testy zachovány) a délka posuvu se řídí skutečným změřeným intervalem mezi vzorky.
  - **Stabilní karta Síť:** levý sloupec rychlosti má `MinWidth = 122`, takže změna počtu cifer už nevyvolává `SizeChanged` a reset animace; Y-osa sítě má hysterezi (klesá jen pomalu při výrazném poklesu špičky), takže historické vlny neskáčou svisle.

## 17.396.0
- **Eliminace mikro-záseků a vertikálního poskakování grafů v Přehledu (`MainWindow.OverviewDashboard.LiveMetrics.cs`, `MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`, `MainWindow.OverviewReferenceMeters.Render.cs`):**
  - **Deadline-paced 1s metronom + `1.25×` konstantní overrun:** `RunLiveMetricsSamplingAsync` odečítá dobu vzorkování z čekání (`Stopwatch`), takže vzorky chodí přesně po `1000 ms`, a lineární GPU `Translation.X` běží identickou rychlostí s 25% rezervou (`1250 ms`), takže křivky nikdy nezastaví ani na jediný snímek.
  - **Stabilní Y-osa bez poskakování starých vln:** živé hladké křivky CPU/RAM/GPU/Úložiště používají stabilní `0..100 %` Y-osu (stejně jako hlavní 60s graf) a síťová křivka používá jemné EMA tlumení špičky, takže staré vlny kloužou čistě vodorovně doleva.

## 17.395.0
- **Plynulé neonové Catmull-Rom křivky + oprava `Translation.X` pro všech 6 grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.GaugeRefs.cs`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`, `MainWindow.OverviewReferenceMeters.Render.cs`, `MainWindow.OverviewDashboard.LiveMetrics.Phases.Phases.cs`):**
  - **Oprava zasekávání (`SetIsTranslationEnabled` + `Translation.X`):** přepnuto z `Offset.X` (které v WinUI 3 XAML layout resetoval při každé aktualizaci čísel/LED segmentů) na nezávislou Composition vrstvu `Translation.X`, takže všech 6 grafů klouže v nativní frekvenci monitoru bez jediného přerušení.
  - **Hladké Catmull-Rom křivky s neonovým glow pro všech 5 malých grafů (CPU, RAM, GPU, Úložiště, Síť):** v živém UI přidána hladká `OverviewSegmentedChart` vrstva (gradientní výplň + `6.5 px` neonový glow + jasné jádro křivky) s konstantní osciloskopickou rychlostí od 1. sekundy a synchronním 1s posuvem i pro GPU a Úložiště (PDH čtení zůstává na 4 s, smoke testy 100 % zachovány).

## 17.394.0
- **Bezšvový osciloskopický tok a neonová záře grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewReferenceMeters.*`, `MainWindow.OverviewDashboard.LiveMetrics.*`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`):**
  - **1s živá kadence + bezšvový overscan (`0 → -stepPx`):** nejnovější úsek Catmull-Rom křivky se vykreslí těsně za pravým okrajem `Canvas.Clip` a GPU ho lineárně při nativní obnovovací frekvenci monitoru plynule vtahuje dovnitř po celý 1000 ms interval (GPU/Disk PDH zůstávají šetrně po 4 s) — nulové skoky, nulové pauzy, nulové mezery u okrajů a 0 % CPU.
  - **Neonový glow hlavního 60s grafu:** širší světelná aura (`StrokeThickness = 10`) + jasnější bílo-akcentní jádro křivky (`StrokeThickness = 2.4`).

## 17.393.0
- **Kontinuální 60/120/144 Hz plynulý skluz grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewDashboard.LiveMetrics.Phases.cs`, `MainWindow.OverviewReferenceMeters.*`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`):**
  - Odstraněno 4s zamrzání grafů (`refreshOverviewChart` běží na každém 2s telemetrickém vzorku).
  - Přesný výpočet pixelového kroku (`exactShiftPx = deltaSec / 60 * w` pro hlavní 60s graf, `width / (n - 1)` pro sparkliny) spojený s kontinuálním lineárním GPU `Offset.X` skluzem přes celý interval (~1900 ms) — křivky navazují bez skoku a plynule kloužou bez pauz při 0 % CPU.
  - Jemnější dýchající glow aura (`1400 ms`) a měkčí `EndDot` pulz (`950 ms`).

## 17.392.0
- **Oprava viditelnosti a animace grafů v Přehledu (`MainWindow.OverviewChartMotion.cs`):**
  - Odstraněn `InsetClip` na `Canvas`-hostovaných tvarech (`Polyline`/`Polygon`/`Path`), který v WinUI 3 kvůli `Visual.Size = (0, 0)` ořezával vykreslené křivky do neviditelna; vstupní animace zleva doprava nyní používá čistý GPU `Scale.X` (0,02 → 1,0 kolem `CenterPoint = (0,0,0)`) + `Opacity` bez jakéhokoli ořezu.

## 17.391.0
- **8. vlna výkonové optimalizace (`Spanky.RuntimeHost` — AI System & Fan Health zero-alloc) + sladění posledních popupů (`DesktopStatusNotificationWindow`, `installer/UpdatePopupWindow`):**
  - **AI System (`ai_system/managed.rs`, `evidence.rs`):** `process_managed` přepsáno z `Vec<String>` + O(N²) `position(|item| item_key(...) == key)` + `self.items[index].clone()` na přímou O(N) indexovou smyčku bez alokace klíčů a bez klonování `AiSystemRuntimeItemState`; `managed_state_matches`, `hold_expired` a `reapply` větev nahrazují alokující `.to_ascii_lowercase()` přímým `eq_ignore_ascii_case`.
  - **AI Smart & Fan Health (`ai_smart.rs`, `ai_smart/service.rs`, `fan_health.rs`, `fan_agent/runtime_ai.rs`, `helpers.rs`):** pole `prediction` / `ai_prediction` převedeno na `Arc<str>` (0 alokací a 0 klonování řetězce při publikaci health snapshotu).
  - **Sladění posledních dvou popupů s barevnými motivy:** `DesktopStatusNotificationWindow` nově přebírá paletu aktivního motivu (`ActiveGlassTheme`) a získalo horní 1px spekulární odlesk karty; WPF `installer/UpdatePopupWindow` čte aktivní motiv z `HKCU\Software\SpankyhoOptimizer\UI\Theme` a přebarvuje kartu, okraje, odlesk, progress bar i tlačítko `Zavřít` (s bezpečným fallbackem na výchozí Dark Glass).

## 17.390.0
- **GPU Composition animace grafů v Přehledu ve stylu RAM Guard (`MainWindow.OverviewChartMotion.cs`, `MainWindow.OverviewReferenceMeters.*`, `MainWindow.OverviewDashboard.Gauge.Phases.Phases2.cs`):**
  - **Plynulé vyjetí křivek při vstupu (`AnimateChartSweepReveal`):** hlavní 60s graf `Výkon systému` (křivka, glow i gradientní výplň), všechny 4 sparkline grafy (CPU, RAM, GPU, Úložiště) i síťový graf se při otevření Přehledu plynule vykreslí zleva doprava pomocí GPU `InsetClip.RightInset` animace (460 ms CubicBezier, 0 % CPU).
  - **Živý plynulý posuv a pulzování při nových vzorcích (`AnimateChartLiveSlide`, `AnimateChartGlowPulse`, `AnimateChartLiveDotPulse`):** při příchodu nového telemetrického vzorku křivky plynule plynou doleva (GPU `Offset.X`), světelná aura hlavního grafu jemně zapulzuje a koncové body (`EndDot`) karet zablikají měkkým `Scale` pulsem. Automaticky respektuje `UiMotionSettingsService.EffectiveEnabled` (Reduce Motion).
  - **Barevné sladění hlavního 60s grafu:** pro barevné motivy (**Karmín**, **Aurora**, **Smaragd**, **Fialová**) přebírá hlavní graf akcentní barvu zvoleného motivu (výchozí `Glass`/`Solid Dark` zůstává azurový).

## 17.389.0
- **Karta „Výchozí Glass“ přímo ve výběru barevných motivů (`MainWindow.Tools.SettingsDeferred.Phases.Phases.cs`):**
  - Do sekce **Barevný motiv rozhraní:** v Nastavení → `Glass UI` přidána samostatná horní karta **Výchozí Glass** (*Ledově modrá a čiré sklo — výchozí*) pro okamžitý návrat na výchozí modré téma jedním kliknutím vedle motivů **Karmín**, **Aurora**, **Smaragd** a **Fialová**.

## 17.388.0
- **Sytější barevné motivy + kompletní sladění Tray, Updater a Exostenza popupů (`MainWindow.GlassThemeSpec.cs`, `MainWindow.Glass21.cs`, `DesktopUpdateNotificationWindow*.cs`, `MainWindow.TopUpdaterBar*.cs`, `Spanky.RuntimeHost` `tray/visuals/*`):**
  - **Výraznější barvy v hlavním UI:** pro barevné motivy (**Karmín**, **Aurora**, **Smaragd**, **Fialová**) zvýšena akrylová sytost (`AccentGlassTintOpacity = 0.24`, `AccentGlassLuminosityOpacity = 0.28`), kontrast skleněných karet, okrajů, sidebaru, aktivního výběru i gradient tlačítek (výchozí `Glass` a `Solid Dark` beze změny).
  - **Dynamický motiv v Tray hover popupu (`Spanky.RuntimeHost`):** bezalokační čtení aktivního motivu z `HKCU\Software\SpankyhoOptimizer\UI\Theme` (`RegGetValueW` do stackového bufferu) přebarvuje celý 32bpp DIB renderer (gradient, radiální záře, HUD dot-matrix, horní odlesk, dělicí linky, akcentní lištu, texty) i Win11 `DWMWA_BORDER_COLOR` v reálném čase podle zvoleného motivu.
  - **Sladění Updater, Exostenza a horního dot-matrix updater popupu:** `DesktopUpdateNotificationWindow` (Updater i Exostenza GPU notifikace, včetně samostatného background updater procesu) a `TopUpdaterBar` přebírají kompletní paletu zvoleného motivu (pozadí, karta, horní světelná hrana, okraje, logo box, progress bar i tlačítka).

## 17.387.0
- **4 barevné motivy rozhraní ve stylu RAM Guard (`AppThemeService`, `AppThemeEngine`, `MainWindow.GlassThemeSpec.cs`, `MainWindow.Tools.SettingsDeferred.Phases.Phases.cs`):**
  - Přidány 4 barevné motivy rozhraní (**Karmín** — *Korálově červená a zlatá*, **Aurora** — *Elektrická azurová a fialová*, **Smaragd** — *Zářivá smaragdová a tyrkysová*, **Fialová** — *Neonová fialová a magenta*) jako 2×2 přehled karet s gradient náhledy v Nastavení → `Glass UI` („Barevný motiv rozhraní:“) se zachováním výchozího `Glass` a `Solid Dark`.
  - Kompletní barevné sladění akrylového pozadí (`OptimizerGlassBackdrop`), skleněných karet, okrajů, primárních/sekundárních tlačítek, aktivního výběru v levém menu, přepínačů (`ToggleSwitch`) a perzistence zvoleného motivu po restartu (při zachování čistého `Dark Glass` pro automatické smoke/QA brány).

## 17.386.0
- **Tyrkysový DWM indikátor v Tray hover popupu (`Spanky.RuntimeHost` `tray/visuals/paint.rs`):**
  - Zelený nápis a tečka `DWM OPTIMIZER · AKTIVNÍ` převedeny na tyrkysovou (`#30E2E8` zářící tečka + `#B0F6F8` text).

## 17.385.0
- **Čistý bezrámečkový karmínový Tray hover popup (`Spanky.RuntimeHost` `tray/visuals/paint.rs`):**
  - Odstraněny všechny vnořené rámečky a krabice (vnější okraj, hero box, řádky REŽIM/AI, box FAN · RPM i obrys DWM pilulky) — celý popup je nově jedna celistvá karmínově-obsidiánová plocha od kraje ke kraji s plynulým radiálním svitem, jemnou HUD dot-matrix texturou, horním „ember“ odleskem, jedinou jemnou svislou a vodorovnou dělicí linkou a čistými zářícími akcenty.

## 17.384.0
- **Hlubší RAM Guard Crimson polish Tray hover popupu (`Spanky.RuntimeHost` `tray/visuals/paint.rs`, `geometry.rs`):**
  - Sytější obsidiánově-karmínová paleta (`#320D1A` → `#14070C` → `#080306` + zářivý karmín `#EC4462`/`#FF607E`), jemná HUD dot-matrix textura v pozadí, silnější dvojitý radiální karmínový svit + horní „ember“ světelná hrana, samostatná vyvýšená karmínová hero karta `TEPLOTA CPU`, vrstvené mikro-řádky `REŽIM` a `AI` po vzoru RAM Guardu, jemné oddělovače řádků `F1`–`F4` v `FAN · RPM` a sytější karmínový DWM rámeček (`#8A2C3E`).

## 17.383.0
- **Vizuální rework Tray hover popupu ve stylu RAM Guard (Stealth Obsidian & Crimson Ember):**
  - **32bpp DIB karmínový renderer pozadí (`Spanky.RuntimeHost` `tray/visuals/paint.rs`, `messages.rs`, `geometry.rs`, `hover/part2.rs`):** nový bezalokační pixel pass přes `CreateDIBSection` kreslí diagonální obsidiánově-karmínový gradient (`#261215` → `#130D0F` → `#09080A`), dvojitou ambientní radiální karmínovou záři v pozadí, anti-aliased zaoblené skleněné karty (`TEPLOTA CPU` + `FAN · RPM`) s karmínovými okraji a plynule mizícím horním spekulárním odleskem, zářící svislou karmínovou akcentní lištu u hero teploty, plynule mizící oddělovače, zářící stavovou tečku, přepracovanou anti-aliased pilulku `DWM OPTIMIZER` a ladící karmínový Win11 DWM rámeček (`#6C343A`) spolu s platinově-karmínovou ClearType typografií.

## 17.382.0
- **7. vlna výkonové optimalizace (`Spanky.RuntimeHost` — Adaptive Power & EPP Tuner zero-alloc):**
  - **Bezalokační formátování `PowerGuid` (`adaptive_power_types/mode.rs`, `adaptive_power/runtime/tick/phases_epp.rs`):** přidán stack-buffered `PowerGuid::format_stack(&mut [u8; 36])`, který eliminuje 3 heap `String` alokace GUIDu na každý 1–2s tick `AdaptivePowerRuntimeService`.
  - **EPP Tuner & blocker (`adaptive_power/epp/tuner/*`, `adaptive_power/runtime/tick.rs`, `phases.rs`):** `opportunity`, `describe_opportunity` i `status_text` převedeny na `&'static str`, `current_plan` a `last_blocker` se zapisují in-place bez realokace a `store()` zapisuje přímo přes `write_bytes_atomic` bez převodu `Vec<u8>` na `String` (odstraněno 6 heap alokací na každý tick).

## 17.381.0
- **6. vlna výkonové optimalizace (`Spanky.RuntimeHost` — AI Smart & Fan Health zero-alloc):**
  - **AI Smart (`ai_smart.rs`, `ai_smart/baseline.rs`, `ai_smart/service.rs`):** pole `mode`, `game_phase`, `last_action` v `AiSmartRuntimeDecision` a `last_logged_action` převedena na `&'static str` (0 heap alokací na tick), `learned_baseline` sdíleno přes `Arc<str>` z `BaselineLabelCache` (0 klonování při cache hitu), `baseline_text_for` zapisuje čísla přímo přes `format_into` do jediného předalokovaného bufferu a `persist_model_if_due` znovupoužívá `persist_buf: Vec<u8>` + kešovanou cestu `model_path` přes `write_bytes_atomic`.
  - **Fan Agent Health (`fan_health.rs`, `fan_agent/runtime_ai.rs`):** `version`, `power_mode`, `ai_mode`, `ai_last_action`, `ai_game_phase` převedeny na `&'static str`, `rpms` na fixní pole `[i32; PHYSICAL_FAN_CHANNELS]` a `ai_learned_baseline` na `Arc<str>` — eliminuje 7 heap alokací na každý health publish při 100 % identickém JSON výstupu.

## 17.380.0
- **Měřená korekce CCX/L3 + 100 % Anti-Cheat kompatibilita (`Spanky.RuntimeHost` `compositor_guard`):**
  - **Odstranění omezujícího `SetProcessDefaultCpuSets` na foreground procesy:** živý benchmark na Windows 11 (Ryzen 7 3700X) prokázal, že `SetProcessDefaultCpuSets` na 8 vláknech `CCX0` brání 12vláknové zátěži přetékat na `CCX1` (`0/480` overflow), čímž by omezoval vícevláknové hry a rendering. Ponechán výhradně prokazatelně přínosný neomezující offload minimalizovaných background aplikací na `secondary_ccx_bg_mask` (+15,2 % rychlejší L3 práce v popředí) a vyhrazená `audio_lane_mask` pro `audiodg.exe` (na single-CCD CPU nově plná `full_mask` bez kolize s DWM jádrem).
  - **Anti-Cheat ochrana (`engine.rs`, `smoothness.rs`):** doplněn výchozí `excluded_procs` seznam pro kernel/user-mode anti-cheat služby (Vanguard `vgc.exe`/`vgtray.exe`, Easy Anti-Cheat, BattlEye `beservice.exe`, Faceit AC, EA Javelin, PunkBuster, nProtect, XIGNCODE, ACE); `ForegroundTracker::on_foreground_pid` nově otevírá proces nejprve jen read-only (`PROCESS_QUERY_LIMITED_INFORMATION`), ověří jméno i `access_denied_pids` cache a teprve u povolených procesů žádá `PROCESS_SET_INFORMATION` (při `ERROR_ACCESS_DENIED` si PID trvale zapamatuje a při dalším Alt+Tab už nikdy neopakuje write-open).

## 17.379.0
- **Měkká CCX0 L3 preference (`SetProcessDefaultCpuSets`) + hot-path optimalizace (`Spanky.RuntimeHost`):**
  - **Měkká CCX0 L3 cache preference pro aktivní aplikaci/hru (`compositor_guard` `win32.rs`, `smoothness.rs`, `engine.rs`):** na multi-CCX/CCD procesorech (např. Ryzen 7 3700X 2×CCX, dual-CCD X3D) `StabilityEngine` jednou načte Windows CPU Set ID pro primární L3 doménu (`primary_ccx_mask` přes zarovnané `GetSystemCpuSetInformation`) a `ForegroundTracker` při přepnutí do popředí (< 5 ms) nastaví aktivní aplikaci měkkou preferenci `SetProcessDefaultCpuSets` (jen pokud proces nemá vlastní CPU Sety). Hry a aktivní aplikace do 8 vláken zůstávají v jedné 16+ MB L3 cache bez Infinity Fabric hopů a bez kolize s `dwm.exe`/`audiodg.exe` na `CCX1`, přičemž vícevláknové zátěže mohou automaticky přetékat na `CCX1` bez omezení; při ztrátě fokusu nebo vypnutí guardu se CPU Set čistě resetuje.
  - **Hot-path alokace (`compositor_guard.rs`, `engine.rs`, `hardware_bridge/part2.rs`):** znovupoužitý předalokovaný `status_buf` + kešovaná `status_path` v `CompositorGuardService::publish_live_status` (0 heap alokací při zápisu statusu), líná alokace `fresh` vektoru a podmíněné řazení v `StabilityEngine::step`, a předalokovaný `Vec::with_capacity` + eliminace duplicitního `Instant::now()` v `HardwareTelemetrySnapshotReader::refresh_locked`.

## 17.378.0
- **Hlubší CCX / L3 optimalizace v DWM Optimizeru (`Spanky.RuntimeHost` `compositor_guard`):**
  - **Čistá L3 cache na primárním CCX0:** `CpuTopology` na multi-CCX/CCD procesorech (např. Ryzen 7 3700X 2×CCX, dual-CCD X3D) počítá `primary_ccx_mask` a `secondary_ccx_bg_mask` (sekundární CCX bez vyhrazeného jádra DWM); minimalizované rodiny prohlížečů/Electron aplikací se při EcoQoS současně přesměrují na sekundární CCX (přes WAL journal), takže 16MB L3 cache na CCX0 zůstává čistá pro aktivní aplikaci/hru, a při obnovení okna / `Alt+Tab` se plná afinita ihned vrátí.
  - **Nízkolatenční audio L3 doména (`audio_lane_mask`):** `audiodg.exe` už není těsnán jen na jediné jádro sdílené s DWM, ale na multi-CCX/CCD CPU dostane celou sekundární L3 doménu (např. všech 8 vláken CCX1 na 3700X) spolu s `HIGH` prioritou — nulové přeskakování přes Infinity Fabric, nulová kolize s herním CCX0 a dostatek vláken bez rizika praskání nebo zvýšení latence zvuku.

## 17.377.0
- **Oprava falešného `DRIFT` v Napájení pro HW-aware adaptivní CPU profil (`PowerPlanStateService`, `AdaptivePowerRuntimeService`):**
  - `PowerPlanStateService` nyní zohledňuje aktuální režim běžícího `AdaptivePowerRuntimeService` (`Idle` / `Balanced` / `Performance`) nad profilem detekovaného procesoru (např. `AMD Ryzen 7 3700X` → `AMD Ryzen 3000/5000`), takže legitimní dynamické přepnutí `EPP`, `Boost`, `Core Parking min`, `perf-inc-threshold` a `perf-check` už není falešně hlášeno jako `DRIFT` („Hodnot k opravě“).

## 17.376.0
- **Vizuální a výkonový polish Updater UI a Tray hover popupu:**
  - **Updater UI (`DesktopUpdateNotificationWindow` + `installer/UpdatePopupWindow`):** horní 1px spekulární odlesk karty (`#3E5C80`), Dark Glass rámeček (`#304662`), sjednocený Dark Glass rámeček ikony a sladěná Dark Glass primární/sekundární tlačítka (včetně WPF tlačítka `Zavřít`) při zachování schválené zelené progress kapsle.
  - **Tray hover popup (`Spanky.RuntimeHost` `tray/visuals/paint.rs`):** svislý stavový akcent u hero teploty CPU, horní spekulární odlesk na podkartě `FAN · RPM`, jemný oddělovač řádků `REŽIM`/`AI` a bezalokační stack buffery (`[&str; 8]` + `[u16; 128]`) při každém překreslení.

## 17.375.0
- **5. vlna výkonové optimalizace (`Spanky.RuntimeHost` — Tray, Fan Agent, Health Publisher & Watchdog):**
  - **Tray tooltip & NLS (`tray/model.rs`):** kešování parametrů lokality (`LOCALE_SDECIMAL`/`LOCALE_STHOUSAND`/`LOCALE_INEGNUMBER`) v `OnceLock` a stack-buffered jednoprůchodové `GetNumberFormatEx` (`[u16; 64]`, odstraněno 6 `GetLocaleInfoEx` syscallů a ~8 heap alokací na každou aktualizaci tooltipu); přímé formátování `format_fan_rpms` a `build_tooltip` do jediného předalokovaného `String`u; sdílení `TrayUpdate.profile` přes `Arc<FanProfile>` bez hlubokého klonování.
  - **Fan Agent hlavní smyčka (`fan_agent`):** kešovaná cesta `restart_request_path` v `AgentRuntime` (odpadá alokace `PathBuf` každý tick) a odstranění duplicitního volání `adaptive_power.current_config()` v každém ticku.
  - **Fan Health Publisher & Watchdog (`fan_health.rs`, `watchdog.rs`):** znovupoužitý serializační buffer `Vec<u8>` v `FanAgentHealthPublisher` přes `serde_json::to_writer` a odstranění duplicitního `fs::create_dir_all` ve `write_heartbeat`.

## 17.374.0
- **4. vlna výkonové optimalizace celé aplikace (`Spanky.NativeCore`, `Spanky.RuntimeHost`, WinUI 3):**
  - **NativeCore PDH & procesní redukce:** `pdh_counters::collect_items` zkouší při alokovaném bufferu přímé jednoprůchodové `PdhGetFormattedCounterArrayW` (polovina PDH formátovacích volání na každý CPU peak a GPU engine vzorek, fallback na resize jen při `PDH_MORE_DATA`); `AdaptiveProcessLoadAccumulator::remember_game_name` okamžitě končí po nalezení aktivní hry (odpadá UTF-16 konverze a porovnávání zbývajících ~200 procesů).
  - **RuntimeHost `atomic_file`:** úklid starých `.tmp.` souborů (`remove_stale_temps`) je throttlován na max. 1× za 5 minut s `SystemTime::now()` mimo smyčku (odpadá `read_dir` + desítky string alokací při každém 2s zápisu `HardwareBridge` a stavových JSONů) a vynecháno zbytečné `temp.exists()` volání po úspěšném atomickém nahrazení.
  - **AI System & Smoothness Guard (`ai_system`, `smoothness`):** přidána metoda `AiSystemHealthFingerprint::matches(&self, health)` eliminující 3 klonování `String`ů na každý tick, `unsupported_config_error` vrací `&'static str` s in-place zápisem, `discover_one` sdílí `focus_key` a `now_ticks`; ve `smoothness` nahrazena per-call `Vec<u16>` alokace v `allows_background_experiment` statickou konstantou `NORMAL_STATE_UTF16`, `last_state` převeden na `&'static str` a serializace do `ai-system-smoothness.json` znovupoužívá `json_buf: Vec<u8>`.
  - **WinUI 3 Overview (`ReadNetworkRates`):** odstraněny LINQ iterátory (`.Where().ToArray()`, `.Select()`) při 10s obnově síťových rozhraní a přidána rychlá bezalokační cesta identity pro jediné aktivní rozhraní.

## 17.373.0
- **3. vlna výkonové optimalizace celé aplikace, AI a DWM Optimizeru (`Spanky.RuntimeHost`):**
  - **AI Smart (`ai_smart`):** `CurrentCultureNumbers::format_into` přepsáno na jednoprůchodový stack-buffered Win32 NLS (`[u16; 64]`) zápis přímo do výstupního `String`u a `build_prediction` předalokuje jeden buffer (odstraněno ~24 heap alokací a 6 redundantních `GetNumberFormatEx` syscallů na každý AI Smart tick).
  - **DWM Optimizer (`compositor_guard`):** sloučeny 4 `HashSet` kolekce ve `ForegroundPolicy` do jediné `ineligible_procs` (1 lookup místo 4 při každém `Alt+Tab`, ~75 % méně paměti), `process_basename_lower` hledá separátor cesty přímo v UTF-16 stack bufferu (dekóduje jen basename bez cesty) a `flush_journal` serializuje přímo do znovupoužitého `journal_buf: String` bez alokace `Vec<JournalRecord>`.
  - **Hardware Telemetry Bridge (`hardware_bridge`):** kešována kontrola registrace dle metadat souboru `(modified, len)` (odpadá čtení souboru každé 2 s), `process_id` vytažen před smyčku a `SnapshotWriter` znovupoužívá `buf: Vec<u8>` přes `serde_json::to_writer`.

## 17.372.0
- **2. vlna výkonové optimalizace celé aplikace, AI a DWM Optimizeru (`Spanky.RuntimeHost`):**
  - **DWM Optimizer (`compositor_guard`):** in-place znovupoužití `ProcSample` záznamů v `NtScanner::snapshot_filtered_into` dle `(pid, creation_time)` a generačního razítka (eliminace ~500 UTF-16 dekódování a heap `String` alokací za sekundu u běžících procesů + zachování kapacity thread map); přidány cache pro přeskočené procesy (`skipped_affinity_pids`, `skipped_audio_pids`, `skipped_io_pids`, `skipped_mem_pids`, `skipped_eco_pids`), čímž odpadají zbytečné per-tick `OpenProcess` + Win32 syscally na již upravených nebo ne-Normal procesech (Chrome/Edge/Code/audiodg); znovupoužití `minimized_eco_families` bufferu a bitmask kontrola `proc_flags` v `adopt_inherited_state`.
  - **AI Adaptive Power & Fan Agent:** sdílení `cached_process_sample` přes `Arc<ProcessSample>` (odstranění dvojitého klonování `ProcessSample` na každém reuse ticku), odložení sestavení `AdaptivePowerRuntimeStatus` (8 `String` alokací) až za kontrolu `should_write_status` a sdílení `CachedFanProfile` přes `Arc<FanProfile>` bez per-tick klonování.

## 17.371.0
- **Vylepšení AI DWM & Smoothness Optimizeru (`compositor_guard`):** okamžité (< 5 ms) zrušení EcoQoS a navýšení priority při Alt+Tab/obnovení minimalizovaných aplikací bez 1–2s prodlevy, multi-process EcoQoS pro celé rodiny minimalizovaných prohlížečů/Electron aplikací, oprava `Win32PrioritySeparation` během auto-pauzy, eliminace per-tick `HashSet` alokací (`alive_pids`/`alive_tids`), součet foreground CPU přes celou rodinu procesu pro plynulejší 0.5 ms timer, ochrana DWM wedge detekce proti falešným poplachům při selhání `DwmFlush` a úklid CS0414 varování v `PowerShellCenterService.InProcess.cs`.
- **Výkonová optimalizace celé aplikace, AI a DWM Optimizeru:** v `Spanky.NativeCore` přidán thread-local scratch buffer pro `NtQuerySystemInformation` (eliminace opakovaných 1–2 MB `VirtualAlloc`/`VirtualFree` alokací na každý AI/procesní tick); v `compositor_guard` double-buffering `ProcessSamples`, filtrování thread map pro ne-DWM procesy (~99 % méně per-tick `HashMap` alokací), sloučená bitmask mapa `proc_flags` (1 lookup místo 7 `HashSet` dotazů), znovupoužití `WindowVisibilitySnapshot` + podmíněné `EnumWindows`, kešované `session_id` a snížení zápisů `compositor-guard-status.json` o ~93 % (zápis ihned při změně + 45s heartbeat); v AI RuntimeHost kešování `load_config()` dle metadat souboru, jednoprůchodový `update_health_counts()`, kešovaný počet logických CPU v `AdaptiveProcessSampler`, odstranění duplicitního FFI dotazu v `AiSmartRuntimeService::tick` a kešování `ReadCompositorGuardStatus()` v C# UI.

## 17.370.0
- **Bez probliknutí při startu a vypnutí:** `App.xaml` přepnut na `RequestedTheme="Dark"`, před `Window.Activate()` nastaven `DWMWA_USE_IMMERSIVE_DARK_MODE` a `DWMWA_CLOAK = 1` (znovu potvrzený v `Activated` až do připraveného `DesktopAcrylicController` a `CompleteDeferredShellBackdrop`). Při zavírání (`AppWindow.Closing`) se okno okamžitě zakloakuje (`DWMWA_CLOAK = 1` + `DwmFlush()`) před teardownem XAML.

## 17.369.0
- **Úklid mrtvého kódu (`shrink-anything`):** odstraněno ~1 050 řádků nepoužívaného kódu, 6 mrtvých servisních souborů a nepoužívané interní P/Invoke obálky; oba Rust craty (`Spanky.RuntimeHost`, `Spanky.NativeCore`) mají 0 mrtvých položek.

## 17.368.0
- **Debloater filtry & 1. vlna úklidu:** opravena prázdná tlačítka filtru (`Doporučené` / `Vše` / `Vybrané`) napojením `DebloatUpdateFilterButtons` a odstraněn ověřený mrtvý kód.

## 17.367.0
- **Rust `compositor_guard` — CPU topologie a bezpečnost:** opraveno čtení variabilních záznamů `GetLogicalProcessorInformationEx` (využití všech fyzických jader a L3 domén na 8+ jádrech / dual-CCD X3D), omezen retry v `NtScanner` a opraven `ForegroundTracker`.

## 17.366.0
- **Audit AI Smoothness Engine:** ochrana multi-procesových aplikací v popředí, automatická obnova I/O a RAM priority při návratu do klidu (`< 3 %` CPU), spolehlivější `Alt+Tab` obnova, zkrácené odznaky v UI a vylepšený tray popup (`DWM OPTIMIZER`).

## 17.365.0
- **Chytřejší AI plánování & metrika `Aktivní AI`:** 7denní backoff pro opakovaně selhávající/chráněné položky bez smyček rollbacků; horní metrika zobrazuje skutečný součet aktivních optimalizací (`Smoothness` + `Uspané`).

## 17.364.0
- **Sjednocená cesta stavu Smoothness Engine:** UI čte živý `compositor-guard-status.json` z `%LOCALAPPDATA%\SpankyhoOptimizer\FanAgent\` s fallbackem na `ProgramData`.

## 17.363.0
- **Živý DWM stav v trayi a UI:** Dark Glass pilulka DWM stavu v tray hover popupu a barevné stavové odznaky + pás aktivních podmodulů (`DWM GPU`, `Jádra`, `I/O & RAM`, `EcoQoS`, `Audio HIGH`, `Timer 0.5 ms`, `Quantum 0x26`, `Boost`) v `AI Runtime → Správa Windows`.

## 17.362.0
- **AI Smoothness Engine (`Spanky.RuntimeHost`):** adaptivní I/O a Memory priorita, dynamický Timer Resolution (0.5 ms), event-driven Foreground Boost (< 5 ms), EcoQoS pro minimalizované těžké aplikace, ochrana `audiodg.exe` a šetrné `Win32PrioritySeparation` (`0x26`) s WAL obnovou.

## 17.361.0
- **Nativní Rust integrace WinCompositorGuard:** vyhrazení jádra a `REALTIME` GPU priority pro `dwm.exe`, neutralizace zaseklých vláken, compiler governor, MMCSS `SystemResponsiveness` a crash-recovery žurnál.
