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
  <img src="https://img.shields.io/badge/Rust-NativeCore-f97316?style=for-the-badge&logo=rust&logoColor=white" alt="Rust NativeCore" />
  <a href="CHANGELOG.md">
    <img src="https://img.shields.io/badge/CHANGELOG-historie-334155?style=for-the-badge" alt="Historie změn" />
  </a>
</p>

<p align="center">
  <strong>Glass Optimizer</strong> spojuje systémové nástroje Windows 11, adaptivní správu napájení, chlazení i 100&nbsp;% lokální AI automatizaci do jedné rychlé <em>Dark Glass</em> aplikace.
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~33,7 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Novinky ve v17.502

- **2 nové bezpečné Windows 11 26H2 tweaky (z `Win11Debloat`):** `Skrýt jméno a fotku ve Start menu` (`HideUserInformation=1`, 25H2/26H2) a `Vypnout přednačítání Průzkumníka` (`ShouldPrelaunchFileExplorer=0`).
- **Kompaktní sjednocené karty napříč všemi sekcemi:** utaženo odsazení, výšky i poloměry rohů na klasických tweak kartách (bez `MinHeight 68`), sdílených kontejnerech, `ActionCard`, dlaždicích, `Themes`, `Defender`, `AI Master` i vnořených kartách `Glass Taskbar`.
- **Spolehlivá obnova tray ikony i Glass Taskbaru po restartu Exploreru:** přidán UIPI filtr `ChangeWindowMessageFilterEx(TaskbarCreated, MSGFLT_ALLOW)` v elevovaném Rust `RuntimeHost` i záložním C# `FanTrayIconService` + automatické znovupřipojení obou pilulek při změně PID Exploreru.
- **Glass Taskbar `v33` (dělené pilulky + živé posuvníky vč. intenzity lemu):** hlavní taskbar s celými popisky programů a pravá tray kapsle jsou odděleny **skutečnou průhlednou mezerou na tapetu** bez blikající tečky, s hover animacemi a živými posuvníky **výšky** (`32–64 px`), **šířky mezery** (`0–80 px`, výchozí `14 px`) **zaoblení pilulky** (`0–28 px`, výchozí `22 px`) i **intenzity lemu** (`0–100 %`, výchozí `100 %`).
- **Rework `Gaming Power Plan` a syté animace napříč sekcemi:** odstraněny přebytečné sekce `Recommended detaily` a `Pokročilé volby`, jednotná automatická řídicí karta s animovaným **Power Core** emblemem a shimmer barem; sjednocené Dark Glass hlavičky s 2-barevnými gradienty podle sekce.
- **Kompaktní a vyvážené `Systémové tweaky`, `Po spuštění` a `Plánovač úloh`:** odstraněno dvojité ohraničení karet, sloučeny jedno-položkové skupiny (`Zabezpečení & obnova`, `Boot, napájení & odezva`, `Hardware & zařízení`, `Audio & vstup`), přidáno vážené LPT vyvážení do 2 sloupců bez prázdných míst a lehký hover efekt na řádcích.

---

## 🖼️ Ukázky rozhraní

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Přehled v Dark Glass rozhraní" width="96%" />
</p>

<table>
  <tr>
    <td width="52%" align="center" valign="middle">
      <img src="screenshots/tray-popup-dark.png" alt="Nový Obsidian tray hover popup s animovanou DWM ikonou" width="100%" /><br/>
      <sub><strong>Nový Obsidian tray popup (v17.488)</strong> — čistě černé pozadí, teploměr CPU, RPM bary a animovaná DWM ikona</sub>
    </td>
    <td width="48%" align="center" valign="middle">
      <img src="screenshots/glass-optimizer-fans.png" alt="Správa ventilátorů Lian Li UNI FAN SL-Infinity" width="100%" /><br/>
      <sub><strong>Ventilátory &amp; Direct HID</strong> — podpora Lian Li UNI FAN SL-Infinity a lokální AI predikce</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="screenshots/taskbar-glass-v33.png" alt="Glass Taskbar v33 — oddělené pilulky se zachovanými popisky programů" width="96%" /><br/>
  <sub><strong>Glass Taskbar v33 (v17.499)</strong> — oddělený taskbar a tray kapsle s živým nastavením výšky, mezery, zaoblení i intenzity lemu</sub>
</p>

---

## ⚙️ Hlavní funkce

| Oblast | Popis |
|---|---|
| **Přehled & Systém** | Živý přehled CPU, RAM, sítě a teplot; seskupené systémové tweaky, soukromí, Explorer/UI a personalizace. |
| **Dynamický Power Plan** | Vyladěný plán *Spankyho Performance* s dynamickým EPP, core parkingem a trvalou ochranou **4× AC `Never`** (disk, displej, spánek, hibernace). |
| **Personalizace & Glass** | Glass Taskbar `v33` (dělené pilulky se zachováním popisků, živá výška `32–64 px`, mezera `0–80 px`, zaoblení `0–28 px`, lem `0–100 %`), animace oken ve stylu FluidWin (otevírání, zavírání, genie, snap, přepínání ploch `Ctrl+Win+←/→`), tapety, témata, kurzory a PowerShell. |
| **DWM Optimizer** | Lokální Rust `RuntimeHost` — `WinCompositorGuard` a AI Smoothness: priorita aktivního okna, adaptivní I/O/RAM, Foreground Boost, EcoQoS, 0,5 ms časovač a A/B/A ověřování s automatickým rollbackem. |
| **Obsidian Tray & Chlazení** | Čistě černý tray hover popup s animovanou DWM ikonou, kontrolou aktualizací na pozadí a přímým HID ovládáním **Lian Li UNI FAN SL-Infinity**. |
| **GPU, úložiště & síť** | Správa GPU/displeje, NVMe/disků, USB/HID, síťových nástrojů, Windows Update, Po spuštění a **Spotify / Spicetify**. |
| **Knihovna kurzorů** | **22 balíčků kurzorů** s živým náhledem a stažením na vyžádání (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Read-back stavu Defenderu s bodem obnovy, opravy Windows a bezpečný Debloater. |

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
  <strong>Glass Optimizer</strong> combines Windows 11 system tools, adaptive power management, fan control and 100&nbsp;% local AI automation in a fast <em>Dark Glass</em> application.
</p>

## ✨ What's new in v17.502

- **2 new safe Windows 11 26H2 tweaks (from `Win11Debloat`):** `Hide user name and picture in Start menu` (`HideUserInformation=1`, 25H2/26H2) and `Disable File Explorer preloading` (`ShouldPrelaunchFileExplorer=0`).
- **Compact unified cards across all sections:** tightened padding, heights, and radii on classic tweak cards (removed `MinHeight 68`), shared surfaces, `ActionCard`, tiles, `Themes`, `Defender`, `AI Master`, and nested `Glass Taskbar` slider rows.
- **Reliable tray icon & Glass Taskbar recovery after Explorer restarts:** added `ChangeWindowMessageFilterEx(TaskbarCreated, MSGFLT_ALLOW)` across UIPI in both elevated Rust `RuntimeHost` and C# `FanTrayIconService`, plus automatic dual-pill re-apply when Explorer PID changes.
- **Glass Taskbar `v33` (split pills + live border slider):** labeled main taskbar and detached right tray capsule separated by a **real transparent wallpaper gap** (no blinking dot), with hover animations and live sliders for **height** (`32–64 px`), **gap width** (`0–80 px`, default `14 px`), **pill corner radius** (`0–28 px`, default `22 px`), and **border intensity** (`0–100 %`, default `100 %`).
- **Reworked `Gaming Power Plan` & vivid section animations:** removed redundant `Recommended detaily` and `Pokročilé volby` blocks in favor of a unified automatic control card with an animated **Power Core** emblem and shimmer progress bar; consistent Dark Glass section headers with 2-color per-section gradients across all pages.
- **Compact balanced `System Tweaks`, `Startup` & `Task Scheduler`:** eliminated double nested card borders, merged single-item tweak groups (`Zabezpečení & obnova`, `Boot, napájení & odezva`, `Hardware & zařízení`, `Audio & vstup`), added weighted LPT 2-column balancing with zero dead voids, and added lightweight hover highlighting on rows.

## 🖼️ Interface preview

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Overview in Dark Glass UI" width="96%" />
</p>

<table>
  <tr>
    <td width="52%" align="center" valign="middle">
      <img src="screenshots/tray-popup-dark.png" alt="Obsidian tray hover popup with animated DWM icon" width="100%" /><br/>
      <sub><strong>Obsidian tray popup (v17.488)</strong> — pure black background, CPU bar, RPM bars &amp; animated DWM icon</sub>
    </td>
    <td width="48%" align="center" valign="middle">
      <img src="screenshots/glass-optimizer-fans.png" alt="Lian Li UNI FAN SL-Infinity fan control" width="100%" /><br/>
      <sub><strong>Fans &amp; Direct HID</strong> — Lian Li UNI FAN SL-Infinity control &amp; local AI prediction</sub>
    </td>
  </tr>
</table>

<p align="center">
  <img src="screenshots/taskbar-glass-v33.png" alt="Glass Taskbar v33 — split pills preserving full program labels" width="96%" /><br/>
  <sub><strong>Glass Taskbar v33 (v17.499)</strong> — detached taskbar &amp; tray pills with live height, gap, radius, and border sliders</sub>
</p>

## ⚙️ Key features

| Area | Description |
|---|---|
| **Overview & System** | Live CPU, RAM, network and temperature overview; grouped system tweaks, privacy, Explorer/UI and personalization. |
| **Dynamic Power Plan** | Tuned *Spanky's Performance* plan with dynamic EPP, core parking and permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Personalization & Glass** | Glass Taskbar `v33` (split pills with full labels, live height `32–64 px`, gap `0–80 px`, corner radius `0–28 px`, border `0–100 %`), FluidWin-style window animations (open, close, genie, snap, `Ctrl+Win+←/→` virtual desktops), wallpapers, themes, cursors and PowerShell. |
| **DWM Optimizer** | Local Rust `RuntimeHost` — `WinCompositorGuard` and AI Smoothness: active-window priority, adaptive I/O/RAM, Foreground Boost, EcoQoS, 0.5 ms timer and A/B/A verification with automatic rollback. |
| **Obsidian Tray & Cooling** | Pure black tray hover popup with animated DWM icon, background update checks and direct HID control for **Lian Li UNI FAN SL-Infinity**. |
| **GPU, storage & network** | GPU/display management, NVMe/drives, USB/HID, network tools, Windows Update, Startup and **Spotify / Spicetify**. |
| **Cursor library** | **22 cursor packages** with live preview and on-demand download (`cursors-v1`). |
| **Defender, Fixer & Debloater** | Defender status read-back with restore point, Windows repairs and a safe Debloater. |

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
