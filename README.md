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
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest"><strong>⬇️ Stáhnout `Glass_Optimizer_Setup_Compact.exe` (~33,6 MB)</strong></a>
</p>

---

<a id="cestina"></a>

## ✨ Novinky ve v17.488

- **Kompletně přepracovaný Obsidian tray popup:** 100&nbsp;% neprůhledné černé pozadí (`#0B0C0F`), přehledné sub-karty pro **CPU teplotu** s horizontálním teploměrem a **ventilátory (RPM)** s mini-bary, čipy `REŽIM` / `AI` a **animovaná vektorová ikona DWM Optimizeru** s rotujícím obloukem místo statické tečky.
- **Upgrade na moderní runtime stack:** `Microsoft.WindowsAppSDK.WinUI` **2.7.2**, `Microsoft.WindowsAppSDK.Runtime` **2.7.2**, `WebView2` **1.0.4402.50** a finální stabilní **`.NET 11.0.1`** (`RUNTIME_READY_OK 564 ms`).
- **Diskrétní upozornění na aktualizace:** tray agent kontroluje nové verze i při zavřeném hlavním okně; zvukové upozornění se přehraje pouze při běžícím UI.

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

---

## ⚙️ Hlavní funkce

| Oblast | Popis |
|---|---|
| **Přehled & Systém** | Živý přehled CPU, RAM, sítě a teplot; seskupené systémové tweaky, soukromí, Explorer/UI a personalizace. |
| **Dynamický Power Plan** | Vyladěný plán *Spankyho Performance* s dynamickým EPP, core parkingem a trvalou ochranou **4× AC `Never`** (disk, displej, spánek, hibernace). |
| **Personalizace & Glass** | Glass Taskbar s posuvníkem výšky (32–64 px), animace oken ve stylu FluidWin (otevírání, zavírání, genie, snap, přepínání ploch `Ctrl+Win+←/→`), tapety, témata, kurzory a PowerShell. |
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

## ✨ What's new in v17.488

- **Redesigned Obsidian tray popup:** 100&nbsp;% opaque pure black surface (`#0B0C0F`), clean sub-cards for **CPU temperature** with a horizontal thermal bar and **Fan RPM** mini-bars, `MODE` / `AI` chips, and an **animated vector DWM Optimizer icon** with a rotating arc instead of a static dot.
- **Modern runtime stack:** `Microsoft.WindowsAppSDK.WinUI` **2.7.2**, `Microsoft.WindowsAppSDK.Runtime` **2.7.2**, `WebView2` **1.0.4402.50**, and final stable **`.NET 11.0.1`** (`RUNTIME_READY_OK 564 ms`).
- **Discreet update checks:** the tray agent checks for updates even when the main window is closed; the notification chime plays only when the UI is open.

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

## ⚙️ Key features

| Area | Description |
|---|---|
| **Overview & System** | Live CPU, RAM, network and temperature overview; grouped system tweaks, privacy, Explorer/UI and personalization. |
| **Dynamic Power Plan** | Tuned *Spanky's Performance* plan with dynamic EPP, core parking and permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Personalization & Glass** | Glass Taskbar with height slider (32–64 px), FluidWin-style window animations (open, close, genie, snap, `Ctrl+Win+←/→` virtual desktops), wallpapers, themes, cursors and PowerShell. |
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
