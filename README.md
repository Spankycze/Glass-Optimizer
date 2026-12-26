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
  <img src="https://img.shields.io/badge/WinUI%203-.NET%2011.0.1-6366f1?style=for-the-badge" alt="WinUI 3 a .NET 11.0.1" />
  <img src="https://img.shields.io/badge/Rust%201.101-NativeCore-f97316?style=for-the-badge&logo=rust&logoColor=white" alt="Rust 1.101 NativeCore" />
  <a href="CHANGELOG.md">
    <img src="https://img.shields.io/badge/CHANGELOG-historie-334155?style=for-the-badge" alt="Historie změn" />
  </a>
</p>

<p align="center">
  <strong>Glass Optimizer</strong> spojuje systémové nástroje Windows 11, adaptivní správu napájení, plynulé GPU animace oken, chlazení i 100&nbsp;% lokální AI automatizaci do jedné rychlé <em>Dark Glass</em> aplikace.
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~34,4 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Novinky ve v18.16

- **Spolehlivé načítání všech sekcí na první kliknutí:** opravena chyba při přepínání mezi sekcemi (např. Systémové tweaky ↔ Power Plan), která mohla zanechat prázdnou plochu, a přidána ochrana proti pohlcení kliknutí myší v posouvatelném levém menu; sekce Gaming se nyní vykresluje okamžitě.
- **Samostatná sekce Gaming v levém menu:** všechny herní funkce mají vlastní sekci s ikonou gamepadu — můžete zde jedním kliknutím bez restartu zapínat a vypínat celý automatický herní režim i každou z jeho 4 částí (procesor + EcoQoS, paměť RAM, prioritu SSD/disku a pozastavení animací oken) společně s Game Mode, Game DVR, App Capture a Game Barem.
- **Kompletní odstranění zbytečných a zdvojených nastavení:** z katalogu zmizelo 7 přebytečných nebo na Windows 11 nevhodných voleb (vypínání úsporného plánování procesů, periodická záloha registru na SSD, pevná barva neaktivních oken, relikt 3D objekty z Windows 10 a trojice duplikátů).
- **Chytřejší AI na pozadí bez placebo pokusů a o 93 % méně dotazů na napájení:** AI vyřadila neúčinné testy zastavených starých ovladačů i nenaplánovaných úloh, předem kontroluje skutečnou spotřebu RAM/CPU služeb a adaptivní napájení si pamatuje aktuální schéma mezi 30s kontrolami.
- **Hloubkový audit optimalizací proti výchozímu Windows 11:** odstraněna zastaralá placeba bez účinku na Windows 11 a v Doporučeném profilu zůstávají jen prokazatelně bezpečné a přínosné volby.
- **Herní režim očištěný na měřený přínos:** odstraněno externí nastavování systémového časovače z pozadí (na výchozím Windows 11 nepomáhalo cizím herním procesům); zachovány a živě ověřeny všechny 4 účinné osy (CPU + EcoQoS, priorita RAM + jednorázový trim, priorita přístupu na SSD a okamžité uvolnění GPU overlayů) i širší seznam pozadových pomocníků herních klientů a Windows 11.
- **Až 3,4× rychlejší čištění cache herních launcherů, shaderů a dočasných souborů:** paralelní vícevláknové mazání jedním průchodem zkracuje čištění mezipamětí Steamu, Epic Games, Battle.net, Discordu, grafických shaderů i uživatelského Temp o **59–70 %**.
- **Až 3,2× rychlejší NTFS komprese a dekomprese složek a her:** paralelní zpracování na více jádrech zrychluje kompresi i dekompresi velkých složek o **63–69 %** při plné bezpečnosti proti odkazům a symlinkům.
- **Plný 4osý automatický herní režim (CPU + EcoQoS + RAM + disk I/O):** při spuštění hry se neaktivním prohlížečům, torrentům, cloudovým synchronizacím, indexování a aktualizacím nově vratně sníží také priorita přístupu na SSD/disk a priorita stránek v paměti (vedle jednorázového uvolnění RAM), aby nic nerušilo načítání textur ve hře.
- **Ještě menší 24/7 paměť na pozadí a mnohonásobně rychlejší čištění protokolů událostí:** služba animací oken v klidu i při hraní automaticky uvolňuje i dočasné snímací buffery a staré snímky aktivního okna; mazání protokolů událostí Windows nově běží paralelně ve více vláknech.
- **Skutečně nízká spotřeba RAM a VRAM i během běžné práce s PC:** opraveno zbytečné probouzení grafických animací při klikání do maximalizovaných oken, na záložky prohlížeče nebo při přejetí přes roh okna; předpřipravené grafické efekty navíc úplně odbouraly načítání 4,5 MB systémového kompilátoru a zkrátily uvolnění grafické paměti na 12–15 s klidu.
- **Silnější automatický herní režim s uvolněním RAM a nulovou režií animací:** při spuštění hry se jednorázově šetrně uvolní fyzická paměť těžkých prohlížečů a pomocných procesů na pozadí (bez zavírání záložek), přibrzdí se i další pozadové procesy Windows 11 (Widgety, Copilot, Propojení s telefonem) a služba animací zcela vynechá snímání oken i kontroly rohů obrazovky.
- **Výrazně nižší spotřeba RAM a VRAM na pozadí:** služba animací oken uvolňuje grafickou paměť, vlákna i snímky oken v klidu i při hraní, drží pevný paměťový limit náhledů a používá úspornější grafický buffer.
- **Automatický herní režim:** při spuštění hry okamžitě uvolní vlastní grafickou i operační paměť a po dobu hraní vratně přibrzdí neaktivní prohlížeče, cloudové synchronizace, indexování a aktualizace na pozadí (bez ovlivnění zvuku či hlasové komunikace).
- **Uvolnění paměti při minimalizaci a šetření SSD:** minimalizované okno aplikace samo vrací nepoužívanou paměť systému, automatický úklid drží diagnostické logy pod 12 MB a AI optimalizace už neopakuje položky bez měřitelného přínosu.
- **2,3× rychlejší rozpoznání systému a až 100 % úspora paměti napříč přehledy:** čtení údajů o Windows a procesoru je **2,3× rychlejší**, stav paměti a stránkování o **12–18 % rychlejší**, kontrola NVIDIA telemetrie o **11 % rychlejší** a bezkopírové zpracování všech zbývajících přehledů (služby, ovladače, aplikace, úlohy, události, logy, napájecí schémata) je až **3× rychlejší** s o **41–100 % méně paměťovými alokacemi**.
- **Až o 98 % menší zátěž paměti a až 7,8× rychlejší profily napájení i detekce hardwaru:** bezkopírové zpracování přehledů procesů, ovladačů, služeb a hardwaru šetří **66–98 % paměťových alokací** a běží až **2,4× rychleji**, příprava profilů napájení je až **7,8× rychlejší**, detekce procesoru **2,5× rychlejší**, čtení desky/RAM o **33 % rychlejší** a GPU animace oken pracují s ještě nižší režií na snímek.
- **2× rychlejší kontrola zdraví systému, rychlejší síť, PowerShell i GPU animace:** souhrnná kontrola služeb, ovladačů a hardwaru je **2× rychlejší**, kontrola modulů PowerShellu, síťových adaptérů a chyb Windows Update o **30 % rychlejší**, vyhledávání odpojených USB/HID zařízení a úspory napájení o **22–27 % rychlejší** a GPU animace oken pracují s až **8× menším počtem vykreslovacích volání**.
- **Až 3× rychlejší přehled procesů, 2× rychlejší služby a 8×–10× rychlejší tray karta:** sledování nejnáročnějších procesů je až **3,25× rychlejší**, načítání automatických služeb **1,82× rychlejší**, přehled služeb/zařízení/ovladačů o **15–30 % rychlejší**, zachytávání Full HD oken pro animace o **22 % rychlejší** a vykreslení Obsidian karty u hodin **8,4× až 10,4× rychlejší**.
- **Svižnější animace oken, analýza úložiště i čtení nastavení:** vyhledání ikony na hlavním panelu při minimalizaci/obnově je o **39 % rychlejší**, počítání velkých složek až o **31 % rychlejší**, náhled čištění temp souborů o **12,5 % rychlejší** a hromadné čtení nastavení systému až o **38,5 % rychlejší**.
- **Až 10×–17× rychlejší načítání ovladačů a hardwarových zařízení:** seznam ovladačů se načítá **2,4× rychleji** při prvním otevření a až **10,7× rychleji** při obnovení; seznam zařízení až **17,3× rychleji**, spolu s rychlejší kontrolou stavu služeb a nižší spotřebou paměti na pozadí.
- **Rychlejší načítání služeb, procesů a důkladnější úklid:** zjišťování stavu služeb Windows je až **1,93× rychlejší**, svižnější čtení běžících procesů i vytížení grafické karty a automatický úklid starých záložních kopií (**−15,5 MB**).

- **Doladěný Dark Glass a spolehlivá navigace:** opraveno občasné nenačtení sekce po kliknutí v levém menu, barevné motivy (Dark Glass, Karmín, Aurora, Smaragd, Fialová) se jednotně propisují do celé aplikace a přibyly klávesové zkratky `Ctrl+Tab` a `Alt+←/→`.
- **Nové bezpečné volby pro Windows 11 a AI:** přidáno 18 nových nastavení ze Sophia Script, Zoicware, Win11Debloat, WinUtil a Winhance (včetně volby „Paint bez AI“), opravené stahování RemoveWindowsAI a vestavěný **NVIDIA Telemetry Reducer (NVTR)** s jednoklikovou zálohou a vrácením.
- **Šetrnější k SSD, paměti i procesoru:** AI optimalizace na pozadí zapisuje výrazně méně často, spotřebovává méně paměti a automaticky uklízí staré soubory.
- **Všechny kurzory online a stabilnější TaskbarGlass:** menší instalátor bez přibalených kurzorů (všechny balíčky se stahují z internetu na jedno kliknutí) a přesná výška pravé tray lišty při každé velikosti panelu.

---

## 🖼️ Ukázky rozhraní

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Přehled v Dark Glass rozhraní" width="96%" />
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

## ⚙️ Hlavní funkce

| Oblast | Popis |
|---|---|
| **Přehled & Systém** | Živý přehled CPU, RAM, sítě a teplot; seskupené systémové tweaky, soukromí, Explorer/UI a personalizace. |
| **Dynamický Power Plan** | Vyladěný plán *Spankyho Performance* s dynamickým EPP, core parkingem a trvalou ochranou **4× AC `Never`** (disk, displej, spánek, hibernace). |
| **Personalizace & Glass** | **TaskbarGlass v35** (výška 32–64 px, intenzita okraje, přesná výška tray lišty, auto-obnova po restartu Exploreru), GPU animace oken ve stylu FluidWin 1.6.3 (otevírání, zavírání, genie, jelly drag, drag-time layout picker, doplnění zbytku obrazovky s náhledy, `Ctrl+Win+←/→`), tapety, témata, kurzory a PowerShell. |
| **Obsidian Tray & Chlazení** | Čistě černý tray hover popup s kontrolou aktualizací na pozadí a přímým HID ovládáním **Lian Li UNI FAN SL-Infinity**. |
| **GPU, úložiště & síť** | Správa GPU/displeje, vestavěný **NVIDIA Telemetry Reducer (NVTR)** s undo zálohou, NVMe/disky, USB/HID, síťové nástroje, Windows Update, Po spuštění a **Spotify / Spicetify**. |
| **Knihovna kurzorů** | **22 balíčků kurzorů** s živým náhledem a stažením na vyžádání (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Read-back stavu Defenderu s bodem obnovy, opravy Windows a bezpečný Debloater s podporou **Windows 11 26H2**. |

---

## 🧩 Architektura (100 % lokální)

<p align="center">
  <img src="screenshots/architecture-dark.svg" alt="Lokální architektura Glass Optimizeru" width="100%" />
</p>

---

## 🛡️ Bezpečnost a ověření

- **Read-back a WAL rollback:** Změny ověřují výsledek zpětným čtením; rizikové zásahy vyžadují bod obnovy.
- **Konzervativní lokální AI:** Bez cloudu, pouze nad allowlistem a s automatickým vrácením při regresi.
- **Ochrana napájení:** Trvale chrání všechny 4 časovače AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).
- **Striktní release brána:** Každé vydání prochází Rust + C# testy, UI/service/leak smoke testy a má **SHA-256 kontrolní součet**.

---

## 📦 Stažení a odkazy

- 👉 **[Stáhnout nejnovější verzi (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**
- 📋 Přehled všech změn: **[`CHANGELOG.md`](CHANGELOG.md)**

---

<a id="english"></a>

<p align="center">
  <a href="#cestina"><strong>🇨🇿 Čeština</strong></a> ·
  <a href="#english"><strong>🇬🇧 English</strong></a>
</p>

# 🇬🇧 Glass Optimizer

<p align="center">
  <strong>Glass Optimizer</strong> combines Windows 11 system tools, adaptive power management, smooth GPU window animations, fan control and 100&nbsp;% local AI automation in a fast <em>Dark Glass</em> application.
</p>

## ✨ What's new in v18.16

- **Reliable first-click section loading:** fixed a host park/reuse bug that could leave a blank page when switching directly between cached sections (such as System ↔ Power Plan), added a mouse pointer-release fallback so the scrollable left sidebar never swallows clicks, and made the Gaming section render immediately.
- **Dedicated Gaming section in the left sidebar:** all gaming features now have their own sidebar section with a custom gamepad icon — toggle the automatic Gaming Boost master switch and each of its 4 verified axes (CPU + EcoQoS, RAM trim & priority, SSD/Disk I/O priority, and pausing window animations) live without restarting, alongside Windows Game Mode, Game DVR, App Capture, and Game Bar controls.
- **Complete removal of non-beneficial and duplicate tweaks:** permanently removed 7 redundant or counterproductive Windows 11 entries (disabling Power Throttling/EcoQoS, periodic SSD-writing registry backups, hardcoded inactive titlebar blue, Windows 10 3D Objects, and 3 duplicate switches).
- **Smarter background AI with zero placebo trials and 93% fewer power queries:** retired online A/B/A trials on stopped legacy drivers and unscheduled tasks, added live per-service RAM/CPU footprint gating before stopping services, and cached steady-state Windows power scheme/EPP/boost reads between 30-second verifications.
- **Full tweak & AI audit against Windows 11 defaults:** removed legacy Windows 7/10 no-op tweaks so only verified, genuinely useful options remain.
- **Gaming Boost trimmed to proven, measured wins only:** removed external background system-timer mutation after live Windows 11 measurements showed per-process timer isolation gave zero cross-process benefit and higher jitter; kept and live-verified all 4 effective axes (CPU + EcoQoS, Memory Priority + one-shot RAM trim, Disk I/O Priority, and immediate GPU overlay release) plus the expanded launcher/Windows 11 helper allowlist.
- **Up to 3.4× faster launcher cache, shader cache & Temp cleanup:** multi-threaded single-pass native deletion cuts cleanup times for Steam, Epic Games, Battle.net, Discord, GPU shader caches and user Temp by **59–70%**.
- **Up to 3.2× faster NTFS folder & game compression/decompression:** parallel multi-core NTFS compression sweeps process large folders **63–69% faster** while preserving full reparse-point safety.
- **Full 4-axis automatic Gaming Boost (CPU + EcoQoS + Memory Priority + Disk I/O Priority):** while gaming, inactive browsers, torrent clients, cloud sync, search indexers and updaters now also reversibly receive very-low disk I/O and memory page priority alongside one-shot RAM trimming so nothing stalls NVMe/SSD game asset streaming.
- **Even leaner 24/7 background RAM & parallel Event Log cleanup:** the window-animation service now also releases temporary capture buffers and stale foreground snapshots when idle or gaming, and Windows Event Log clearing now runs concurrently across multiple channels instead of serially.
- **Truly low background RAM & VRAM during everyday desktop use:** fixed needless GPU overlay wakeups when clicking inside maximized windows, switching browser tabs, or sweeping the cursor across a window corner; precompiled window-motion shaders eliminate loading a 4.5 MB system compiler DLL and cut idle GPU teardown to 12–15 seconds.
- **Stronger automatic Gaming Boost with safe RAM trim & zero animation overhead:** launching a game now performs a one-shot soft working-set trim on heavy background browsers and web helpers (without closing a single tab), extends reversible Efficiency Mode to Windows 11 Widgets/Copilot/Phone Link hosts, and skips window captures and corner hover checks while gaming.
- **Significantly lower background RAM & VRAM usage:** the window-animation service releases its GPU device, driver threads and window snapshots when idle or gaming, enforces a strict snapshot memory budget and uses a leaner swapchain.
- **Automatic Gaming Boost:** when a game starts, background GPU/RAM resources are freed immediately and inactive background hogs (browsers, cloud sync, search indexing, updaters) are reversibly placed into Efficiency Mode + Below Normal priority while preserving voice, audio and capture apps, then automatically restored on exit.
- **Minimized window memory trim & SSD-friendly logs:** minimizing the app releases unused off-screen caches and resident memory, automatic log pruning keeps diagnostics under 12 MB, and background AI optimization retires chronically non-beneficial rollback loops.
- **2.3× faster system identification and up to 100% fewer allocations across all snapshots:** reading Windows & CPU identity is **2.3× faster**, memory/pagefile checks are **12–18% faster**, NVIDIA telemetry probes are **11% faster**, and completing zero-copy parsing across every remaining snapshot (services, drivers, apps, tasks, event logs, log tails, power schemes) runs up to **3× faster** with **41–100% fewer memory allocations**.
- **Up to 98% fewer memory allocations and up to 7.8× faster power profiles & hardware detection:** zero-copy parsing of running processes, drivers, services, and hardware cuts memory allocations by **66–98%** and runs up to **2.4× faster**, power profile tables load up to **7.8× faster**, CPU topology detection is **2.5× faster**, motherboard/RAM detection is **33% faster**, and GPU window animations carry even lower per-frame overhead.
- **2× faster system health checks, faster network/PowerShell probes & leaner GPU animations:** system service/driver/hardware health checks are **2× faster**, PowerShell module, network adapter and Windows Update error checks are **30% faster**, disconnected USB/HID and USB power scans are **22–27% faster**, and GPU window animations use up to **8× fewer draw calls** per frame.
- **Up to 3× faster process tracking, 1.8× faster services & 8×–10× faster tray card:** top-memory process tracking is up to **3.25× faster**, auto-start service scanning is **1.82× faster**, services/devices/drivers load **15–30% faster**, Full HD window capture for animations is **22% faster**, and the Obsidian tray card renders **8.4× to 10.4× faster**.
- **Snappier window animations, storage analysis & settings detection:** taskbar icon lookup during minimize/restore is **39% faster**, large-directory size scans are up to **31% faster**, temporary-file preview is **12.5% faster**, and batched registry/settings reads are up to **38.5% faster**.
- **Up to 10×–17× faster driver & hardware device loading:** driver inventory loads **2.4× faster** cold and up to **10.7× faster** warm, device inventory up to **17.3× faster**, alongside faster system health checks and lower background memory overhead.
- **Faster services, process probes & deeper cleanup:** Windows service inspection is up to **1.93× faster**, with faster running-process and GPU utilization polling plus automatic legacy cache cleanup (**−15.5 MB**).

- **Polished Dark Glass & reliable navigation:** fixed occasional skipped clicks in the left sidebar, unified all Glass themes across every control, and added `Ctrl+Tab` and `Alt+←/→` keyboard navigation.
- **New safe Windows 11 & AI options:** 18 new reversible tweaks from Sophia Script, Zoicware, Win11Debloat, WinUtil, and Winhance (including modern Paint without AI), fixed RemoveWindowsAI download, and built-in **NVIDIA Telemetry Reducer (NVTR)** with full backup and one-click undo.
- **Lower SSD, RAM & CPU footprint:** background AI optimization writes far less often while idle, uses less memory, and automatically cleans up obsolete cache files.
- **Online-only cursors & rock-solid TaskbarGlass:** smaller installer with all community cursor packs downloaded on demand, plus exact system tray height alignment at every taskbar size.

## 🖼️ Interface preview

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Overview in Dark Glass UI" width="96%" />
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
| **Overview & System** | Live CPU, RAM, network and temperature overview; grouped system tweaks, privacy, Explorer/UI and personalization. |
| **Dynamic Power Plan** | Tuned *Spanky's Performance* plan with dynamic EPP, core parking and permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Personalization & Glass** | **TaskbarGlass v35** (32–64 px height, border intensity, exact tray height alignment, auto-restore after Explorer restart), FluidWin 1.6.3-style GPU window animations (open, close, genie, jelly drag, drag-time layout picker, fill remaining space with previews, `Ctrl+Win+←/→`), wallpapers, themes, cursors and PowerShell. |
| **Obsidian Tray & Cooling** | Pure black tray hover popup with background update checks and direct HID control for **Lian Li UNI FAN SL-Infinity**. |
| **GPU, storage & network** | GPU/display management, built-in **NVIDIA Telemetry Reducer (NVTR)** with undo backup, NVMe/drives, USB/HID, network tools, Windows Update, Startup and **Spotify / Spicetify**. |
| **Cursor library** | **22 cursor packages** with live preview and on-demand download (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Defender status read-back with restore point, Windows repairs and a safe Debloater with **Windows 11 26H2** support. |

## 🧩 Architecture (100 % local)

<p align="center">
  <img src="screenshots/architecture-dark.svg" alt="Glass Optimizer 100% Local Architecture" width="100%" />
</p>

## 🛡️ Security & verification

- **Read-back & WAL rollback:** changes are verified by reading back the result; risky changes require a restore point.
- **Conservative local AI:** no cloud, allowlist-only, with automatic rollback on regression.
- **Power protection:** permanently protects all 4 AC `Never` timers (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).
- **Strict release gate:** every release passes Rust + C# tests, UI/service/leak smoke tests and ships with a **SHA-256 checksum**.

## 📦 Download & links

- 👉 **[Download the latest version (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**
- 📋 Full changelog: **[`CHANGELOG.md`](CHANGELOG.md)**
