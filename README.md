<p align="center">
  <img src="screenshots/hero-banner.svg" alt="Glass Optimizer — Dark Glass ovládací centrum pro Windows 11" width="100%" />
</p>

<p align="center">
  <a href="#cestina"><strong>🇨🇿 Čeština</strong></a> ·
  <a href="#english"><strong>🇬🇧 English</strong></a>
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest">
    <img src="https://img.shields.io/github/v/release/Spankycze/Glass-Optimizer?label=aktu%C3%A1ln%C3%AD%20verze&style=for-the-badge&color=10b981" alt="Aktuální ověřená verze" />
  </a>
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases">
    <img src="https://img.shields.io/github/downloads/Spankycze/Glass-Optimizer/total?label=sta%C5%BEen%C3%AD&style=for-the-badge&color=2563eb" alt="Počet stažení" />
  </a>
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest">
    <img src="https://img.shields.io/github/downloads/Spankycze/Glass-Optimizer/latest/total?label=nejnov%C4%9Bj%C5%A1%C3%AD%20vyd%C3%A1n%C3%AD&style=for-the-badge&color=0ea5e9" alt="Počet stažení nejnovějšího vydání" />
  </a>
  <img src="https://img.shields.io/badge/Windows%2011-x64-0ea5e9?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 x64" />
  <img src="https://img.shields.io/badge/WinUI%203%20%2B%20Rust-NativeCore-f97316?style=for-the-badge&logo=rust&logoColor=white" alt="WinUI 3 a Rust NativeCore" />
  <a href="CHANGELOG.md">
    <img src="https://img.shields.io/badge/historie%20zm%C4%9Bn-CHANGELOG-7c5cff?style=for-the-badge" alt="Historie změn" />
  </a>
</p>

<p align="center">
  <strong>Glass Optimizer</strong> spojuje systémové nástroje Windows 11, adaptivní správu napájení a 100 % lokální AI automatizaci do rychlé <em>Dark Glass</em> aplikace.
</p>

---

<a id="cestina"></a>

## Ukázka rozhraní

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Přehled v Dark Glass rozhraní" width="96%" />
</p>

> **Dark Glass & GPU animace:** Nativní `Microsoft.UI.Composition` pružiny, akrylové sklo bez bliknutí při startu i zavírání a diskrétní horní updater s nulovou zátěží v klidu.

---

## Stažení a instalace

👉 **[Stáhnout nejnovější verzi (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**

- Každé vydání prochází striktní bránou (Rust + C# testy, UI a leak smoke testy) a má **SHA-256 kontrolní součet**.
- Aktualizace na pozadí kryptograficky ověřují stažený instalátor před spuštěním.

---

## Hlavní funkce

| Oblast | Popis |
|---|---|
| **Přehled & Systém** | Živý přehled CPU, RAM, sítě a teplot; seskupené systémové tweaky, soukromí, Explorer/UI a personalizace. |
| **Dynamický Power Plan** | Vyladěný plán *Spankyho Performance* s dynamickým EPP, core parkingem a trvalou ochranou **4× AC `Never`** (disk, displej, spánek, hibernace). |
| **Personalizace & Glass** | Glass Taskbar včetně barvy z ikony aktivní aplikace a plynulého posuvníku výšky (32–64 px, ikony beze změny), animace oken ve stylu FluidWin (otevírání, zavírání, genie, zoom, snap s výběrem rozložení, gelatina a plynulé přepínání virtuálních ploch Ctrl+Win+←/→ — funguje ve všech aplikacích včetně WinUI 3, Tauri a bezrámečkových oken), vzhled Windows, tapety, témata, kurzory a PowerShell na jednom místě. |
| **DWM Optimizer** | Lokální Rust `RuntimeHost` — `WinCompositorGuard` a AI Smoothness: priorita aktivního okna, adaptivní I/O/RAM, Foreground Boost, EcoQoS, 0,5 ms časovač a A/B/A ověřování s automatickým rollbackem. |
| **GPU, úložiště & chlazení** | Správa GPU/displeje včetně **NVIDIA Telemetry Reducer** (snížení telemetrie a logování NVIDIA App / ovladače, vratné změny se zálohou, kontrola nových vydání NVTR na GitHubu), NVMe/disky, USB/HID a ovládání ventilátorů (včetně **Lian Li UNI FAN SL-Infinity**). |
| **Síť, Update & aplikace** | Síťové nástroje, Windows Update, Po spuštění, **Spotify / Spicetify**, herní launchery a **PowerShell** profil. |
| **Knihovna kurzorů** | **22 balíčků kurzorů** s živým náhledem a aplikací na jedno kliknutí. |
| **Defender, Fixer & Debloater** | Read-back stavu Defenderu s bodem obnovy, opravy Windows a bezpečný Debloater. |

---

## Architektura (100 % lokální)

```mermaid
flowchart LR
    UI["WinUI 3 — Dark Glass UI (C# / .NET)"]
    CORE["Spanky.NativeCore.dll (Rust FFI)"]
    HOST["Spanky.RuntimeHost.exe (Rust daemon)"]
    AI["DWM Optimizer & AI Smoothness"]
    PWR["Dynamický Power Plan (4× AC Never)"]
    WIN["Windows 11"]

    UI <--> CORE
    UI <--> HOST
    HOST --> AI
    HOST --> PWR
    CORE --> WIN
    AI --> WIN
    PWR --> WIN
```

---

## Bezpečnost

- **Read-back a WAL rollback:** Změny ověřují výsledek zpětným čtením; rizikové zásahy vyžadují bod obnovy.
- **Konzervativní lokální AI:** Bez cloudu, pouze nad allowlistem a s automatickým vrácením při regresi.
- **Ochrana napájení:** Trvale chrání všechny 4 časovače AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).

---

## Odkazy

- 📋 Přehled posledních změn: **[`CHANGELOG.md`](CHANGELOG.md)**
- 📦 Instalátor a SHA-256: **[GitHub Releases](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**

---

<a id="english"></a>

<p align="center">
  <a href="#cestina"><strong>🇨🇿 Čeština</strong></a> ·
  <a href="#english"><strong>🇬🇧 English</strong></a>
</p>

# 🇬🇧 Glass Optimizer

<p align="center">
  <strong>Glass Optimizer</strong> combines Windows 11 system tools, adaptive power management and 100 % local AI automation in a fast <em>Dark Glass</em> application.
</p>

## Interface preview

> **Dark Glass & GPU animations:** Native `Microsoft.UI.Composition` springs, acrylic glass without flicker on start or close, and a discreet top updater with zero idle load.

## Download and installation

👉 **[Download the latest version (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**

- Every release passes a strict gate (Rust + C# tests, UI and leak smoke tests) and has a **SHA-256 checksum**.
- Background updates cryptographically verify the downloaded installer before running it.

## Key features

| Area | Description |
|---|---|
| **Overview & System** | Live CPU, RAM, network and temperature overview; grouped system tweaks, privacy, Explorer/UI and personalization. |
| **Dynamic Power Plan** | Tuned *Spanky's Performance* plan with dynamic EPP, core parking and permanent protection of all **4× AC `Never`** timers (disk, display, sleep, hibernation). |
| **Personalization & Glass** | Glass Taskbar including foreground-application icon tint and a smooth height slider (32–64 px, icons unchanged), FluidWin-style window animations (opening, closing, genie, zoom, snapping with layout picker, jelly and Ctrl+Win+←/→ virtual desktop fading — works in all apps including WinUI 3, Tauri and frameless windows), Windows appearance, wallpapers, themes, cursors and PowerShell in one place. |
| **DWM Optimizer** | Local Rust `RuntimeHost` — `WinCompositorGuard` and AI Smoothness: active-window priority, adaptive I/O/RAM, Foreground Boost, EcoQoS, 0.5 ms timer and A/B/A verification with automatic rollback. |
| **GPU, storage & cooling** | GPU/display management including **NVIDIA Telemetry Reducer** (NVIDIA App / driver telemetry and logging reduction with backed-up, reversible changes and NVTR GitHub release checks), NVMe/drives, USB/HID and fan control (including **Lian Li UNI FAN SL-Infinity**). |
| **Network, Update & apps** | Network tools, Windows Update, Startup, **Spotify / Spicetify**, game launchers and a **PowerShell** profile. |
| **Cursor library** | **22 cursor packages** with live preview and one-click application. |
| **Defender, Fixer & Debloater** | Defender status read-back with a restore point, Windows repairs and a safe Debloater. |

## Architecture (100 % local)

```mermaid
flowchart LR
    UI["WinUI 3 — Dark Glass UI (C# / .NET)"]
    CORE["Spanky.NativeCore.dll (Rust FFI)"]
    HOST["Spanky.RuntimeHost.exe (Rust daemon)"]
    AI["DWM Optimizer & AI Smoothness"]
    PWR["Dynamic Power Plan (4× AC Never)"]
    WIN["Windows 11"]

    UI <--> CORE
    UI <--> HOST
    HOST --> AI
    HOST --> PWR
    CORE --> WIN
    AI --> WIN
    PWR --> WIN
```

## Security

- **Read-back and WAL rollback:** changes are verified by reading the result back; risky changes require a restore point.
- **Conservative local AI:** no cloud, allowlist-only, with automatic rollback on regression.
- **Power protection:** permanently protects all 4 AC `Never` timers (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).

## Links

- 📋 Recent changes: **[CHANGELOG.md](CHANGELOG.md)**
- 📦 Installer and SHA-256: **[GitHub Releases](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**

