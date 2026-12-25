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
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~34,6 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Novinky ve v17.569

- **Plynulé GPU animace oken bez micro-stutteru (FluidWin 1.6.3 parita):** DirectComposition swapchain s **triple bufferingem (`BufferCount: 3` + `FLIP_DISCARD`)**, prodloužený `IDLE_TEARDOWN` na 5 min bez 30s cold-recreate záseků (scratch buffery se dál uvolňují ihned po animaci) a zvýšené priority animačních a vstupních vláken (0&nbsp;% CPU v klidu).
- **Drag-time layout picker & doplnění zbytku obrazovky:** tažením okna k hornímu okraji se po 250 ms otevře výběr rozložení; po snapu se nabídne skleněný panel s živými náhledy oken (včetně minimalizovaných) a titulky pro doplnění zbývajících zón, plus shared-edge snap a 30 kol bezpečnostních a state-machine auditů.
- **TaskbarGlass v33 & odolnost vůči restartu Exploreru:** posuvník intenzity okraje, výška lišty (32–64 px), automatické obnovení tray ikony (`TaskbarCreated` UIPI) i skleněné lišty po restartu `explorer.exe`.
- **Rust 1.101.0 & hloubkové optimalizace hot-paths:** per-function `#[optimize(speed)]` / `#[optimize(size)]` napříč `Spanky.RuntimeHost` a `Spanky.NativeCore`, bounding-box fast-reject v tray renderingu (>85&nbsp;% méně SDF výpočtů), zero-alloc snapshoty procesů, filtrování `ReadDirectoryChangesW` a nové **Windows 11 26H2** tweaky v Debloateru.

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
| **Personalizace & Glass** | **TaskbarGlass v33** (výška 32–64 px, intenzita okraje, auto-obnova po restartu Exploreru), GPU animace oken ve stylu FluidWin 1.6.3 (otevírání, zavírání, genie, jelly drag, drag-time layout picker, doplnění zbytku obrazovky s náhledy, `Ctrl+Win+←/→`), tapety, témata, kurzory a PowerShell. |
| **Obsidian Tray & Chlazení** | Čistě černý tray hover popup s kontrolou aktualizací na pozadí a přímým HID ovládáním **Lian Li UNI FAN SL-Infinity**. |
| **GPU, úložiště & síť** | Správa GPU/displeje, NVMe/disků, USB/HID, síťových nástrojů, Windows Update, Po spuštění a **Spotify / Spicetify**. |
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

## ✨ What's new in v17.569

- **Stutter-free GPU window animations (FluidWin 1.6.3 parity):** DirectComposition swapchain upgraded to **triple buffering (`BufferCount: 3` + `FLIP_DISCARD`)**, extended `IDLE_TEARDOWN` to 5 min to eliminate 30 s cold-recreate hitches (scratch buffers still release immediately after each animation), and elevated animation/input thread priorities (0&nbsp;% idle CPU).
- **Drag-time layout picker & fill remaining space:** dragging a window to the top edge opens the layout picker after 250 ms; snapping into a partial zone offers a glass panel with live window thumbnails (including minimized windows) and titles to fill remaining slots, alongside shared-edge snap and 30 rounds of concurrency & state-machine audits.
- **TaskbarGlass v33 & Explorer restart resilience:** border intensity slider, taskbar height (32–64 px), automatic tray icon recovery (`TaskbarCreated` UIPI) and glass taskbar re-apply after `explorer.exe` restarts.
- **Rust 1.101.0 & deep hot-path optimizations:** per-function `#[optimize(speed)]` / `#[optimize(size)]` across `Spanky.RuntimeHost` and `Spanky.NativeCore`, bounding-box fast-reject in tray rendering (>85&nbsp;% fewer SDF evaluations), zero-alloc process snapshots, coalesced `ReadDirectoryChangesW` watcher and new **Windows 11 26H2** Debloater tweaks.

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
| **Personalization & Glass** | **TaskbarGlass v33** (32–64 px height, border intensity, auto-restore after Explorer restart), FluidWin 1.6.3-style GPU window animations (open, close, genie, jelly drag, drag-time layout picker, fill remaining space with previews, `Ctrl+Win+←/→`), wallpapers, themes, cursors and PowerShell. |
| **Obsidian Tray & Cooling** | Pure black tray hover popup with background update checks and direct HID control for **Lian Li UNI FAN SL-Infinity**. |
| **GPU, storage & network** | GPU/display management, NVMe/drives, USB/HID, network tools, Windows Update, Startup and **Spotify / Spicetify**. |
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
