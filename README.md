<p align="center">
  <img src="screenshots/hero-banner.svg" alt="Glass Optimizer — Dark Glass ovládací centrum pro Windows 11" width="100%" />
</p>

<p align="center">
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases/latest">
    <img src="https://img.shields.io/github/v/release/Spankycze/Glass-Optimizer?label=aktu%C3%A1ln%C3%AD%20verze&style=for-the-badge&color=10b981" alt="Aktuální ověřená verze" />
  </a>
  <a href="https://github.com/Spankycze/Glass-Optimizer/releases">
    <img src="https://img.shields.io/github/downloads/Spankycze/Glass-Optimizer/total?label=sta%C5%BEen%C3%AD&style=for-the-badge&color=2563eb" alt="Počet stažení" />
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
| **AI Smoothness & DWM Guard** | Lokální Rust `RuntimeHost` — `WinCompositorGuard`, adaptivní I/O/RAM priorita, Foreground Boost, EcoQoS, 0.5 ms timer a A/B/A ověřování s automatickým rollbackem. |
| **GPU, úložiště & chlazení** | Správa GPU/displeje, NVMe/disky, USB/HID a ovládání ventilátorů (včetně **Lian Li UNI FAN SL-Infinity**). |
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
    AI["AI Smoothness & DWM Guard"]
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
