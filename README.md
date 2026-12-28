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
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~35,0 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Hlavní novinky ve v18.67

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
| **Smooth Shell (100 % Rust)** | Plovoucí skleněná lišta, Start Spotlight, Home panel, počasí, Rychlá nastavení, skrytý tray, 7 modulárních systémových widgetů vč. AI limitů, **skleněné kontextové menu plochy** (včetně kaskádových podmenu a ikon na ploše) a **skleněný Správce úloh**. |
| **Animace oken (FluidWin GPU)** | Plynulé GPU animace otevírání, zavírání, genie (minimalizace přímo do tlačítka na Smooth liště), zoom, gelatina, drag-time layout picker a přepínání virtuálních ploch s automatickým uvolňováním VRAM v klidu i při hraní. |
| **Přehled & Systém** | Živý přehled CPU, GPU, RAM, disků, sítě a teplot; ověřené systémové tweaky bez placeb, soukromí, Explorer/UI a personalizace. |
| **Automatický herní režim** | Samostatná sekce Gaming se 4 vratnými osami (CPU + EcoQoS, RAM priorita + jednorázový trim, SSD/Disk I/O priorita a pozastavení animací) + ovládání Game Mode / Game DVR / Game Bar. |
| **Dynamický Power Plan** | Adaptivní správa napájení s trvalou ochranou všech **4× AC `Never`** časovačů (disk, displej, spánek, hibernace) bez přepisování uživatelské volby. |
| **Obsidian Tray & Chlazení** | Čistě černý tray hover popup s kontrolou aktualizací na pozadí a přímým HID ovládáním **Lian Li UNI FAN SL-Infinity**. |
| **GPU, úložiště & síť** | Správa GPU/displeje, vestavěný **NVIDIA Telemetry Reducer (NVTR)** s undo zálohou, paralelní čištění cache a NTFS komprese, NVMe/disky, USB/HID, síťové nástroje (vč. testu bufferbloatu), Windows Update, Po spuštění a **Spotify / Spicetify**. |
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

## ✨ Highlights in v18.67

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
| **Smooth Shell (100% Rust)** | Floating frosted-glass taskbar, Start Spotlight, Home hub, weather, Quick Settings, hidden tray, 7 modular system/AI widgets, **Smooth glass desktop context menu** (including cascading submenus & desktop icons) and **Glass Task Manager**. |
| **Window Animations (FluidWin GPU)** | Smooth GPU open, close, genie (minimizes straight into Smooth taskbar buttons), zoom, jelly drag, drag-time layout picker and virtual desktop transitions with automatic idle/gaming VRAM release. |
| **Overview & System** | Live CPU, GPU, RAM, disks, network and temperature dashboard; audited placebo-free Windows 11 system tweaks, privacy, Explorer/UI and personalization. |
| **Automatic Gaming Boost** | Dedicated Gaming sidebar section with 4 reversible axes (CPU + EcoQoS, Memory Priority + one-shot RAM trim, SSD/Disk I/O priority, pausing window animations) plus Game Mode / Game DVR / Game Bar controls. |
| **Dynamic Power Plan** | Adaptive power management with permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Obsidian Tray & Cooling** | Pure black tray hover popup with background update checks and direct HID control for **Lian Li UNI FAN SL-Infinity**. |
| **GPU, Storage & Network** | GPU/display tools, built-in **NVIDIA Telemetry Reducer (NVTR)** with undo backup, multi-threaded cache cleanup & NTFS compression, NVMe/drives, USB/HID, network tools (including bufferbloat test), Windows Update, Startup and **Spotify / Spicetify**. |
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
