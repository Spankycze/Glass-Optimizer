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
  <strong>Glass Optimizer</strong> spojuje nejdůležitější systémové nástroje Windows 11, adaptivní správu napájení a lokální AI automatizaci do jedné rychlé, bezpečné a vizuálně čisté <em>Liquid Glass</em> aplikace.
</p>

---

## Ukázka rozhraní

<p align="center">
  <img src="screenshots/overview-dark-glass.png" alt="Glass Optimizer — Přehled v Dark Glass rozhraní" width="96%" />
</p>

> **Liquid Glass design & nativní GPU animace:** Rozhraní používá nativní `Microsoft.UI.Composition` pružiny (`SpringVector3NaturalMotionAnimation`), klouzavou skleněnou pilulku v levém menu, 3-stop diagonální Fresnelovy okraje a diskrétní horní dot-matrix updater, který se zobrazí pouze při dostupné aktualizaci — s nulovou zátěží v klidu.

---

## Stáhnout a nainstalovat

👉 **[Stáhnout nejnovější ověřenou verzi (`Glass_Optimizer_Setup_Compact.exe`)](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**

- Každé vydání prochází kompletní striktní bránou (Rust + C# testy, UI a leak smoke testy) a obsahuje **SHA-256 kontrolní součet**.
- Aplikace umí na pozadí ověřovat nová oficiální vydání na GitHubu a před spuštěním aktualizace kryptograficky kontroluje stažený instalátor.

---

## Hlavní funkce

| Oblast | Co aplikace umí |
|---|---|
| **Přehled & Systém** | Okamžitý přehled stavu CPU, RAM, sítě a teplot; seskupené systémové tweaky, soukromí, Explorer/UI a personalizace. |
| **Dynamický Power Plan** | Jediný vyladěný plán *Spankyho Performance* s dynamickým EPP, core parkingem (`CPMINCORES`) a prahy boostu podle reálné zátěže (klid / běžná práce / hra) — bez trvalého EPP 0 a s trvalou ochranou **4× AC `Never`** (disk, displej, spánek, hibernace). |
| **AI Performance Engine** | 100 % lokální Rust `RuntimeHost` se Schmitt-trigger hysterézí, detekcí her s post-game holdem, měřeným A/B/A ověřováním CPU i RAM přínosu a automatickým rollbackem. |
| **GPU, úložiště & USB** | Ovládání grafiky a displeje, diagnostika NVMe/disků, přehled USB/HID zařízení a podpora chlazení (včetně **Lian Li UNI FAN SL-Infinity** `0CF2:A102` při detekci hardwaru). |
| **Síť, Windows Update & aplikace** | Síťové nástroje, kontrola a oprava Windows Update, správa položek po spuštění, **Spotify / Spicetify**, herní launchery a **Titus PowerShell** profil (s rollbackem). |
| **Knihovna kurzorů** | **22 vybraných balíčků kurzorů** (15× Bibata, Modern Inverted, Glass Glow, Vision Black, Nailong, Clawd Pixel, OpenZone Black/White) s živým náhledem a aplikací na jedno kliknutí. |
| **Ochrana, opravy & Debloater** | **Microsoft Defender** (read-back stavu + povinný bod obnovy před změnou), **Fixer** pro opravy Windows a přehledný **Debloater** s ochranou systémových balíčků. |

---

## Architektura (100 % lokální, bez cloudu)

```mermaid
flowchart LR
    UI["WinUI 3 — Liquid Glass UI<br/>(C# / .NET, GPU Composition)"]
    CORE["Spanky.NativeCore.dll<br/>(Rust FFI, zero-alloc PDH & Win32)"]
    HOST["Spanky.RuntimeHost.exe<br/>(Lokální Rust daemon na pozadí)"]
    AI["AI Performance Engine<br/>(Schmitt-trigger, A/B/A, WAL rollback)"]
    PWR["Dynamický Power Plan<br/>(EPP, Core Parking, 4× AC Never)"]
    WIN["Windows 11<br/>(PPM, služby, úlohy, registr)"]

    UI <--> CORE
    UI <--> HOST
    HOST --> AI
    HOST --> PWR
    CORE --> WIN
    AI --> WIN
    PWR --> WIN
```

---

## Bezpečnostní model

- **Potvrzení, read-back a rollback:** Každý zásah do systému ověřuje výsledek zpětným čtením; rizikové operace vyžadují bod obnovy a používají WAL transakční deník.
- **Konzervativní lokální AI:** Žádná data neopouštějí počítač. AI pracuje pouze nad přísným allowlistem, vyhýbá se chráněným službám/úlohám a při jakékoli regresi vrací původní stav.
- **Ochrana napájení:** Hlídač power plánu trvale chrání všechny 4 uživatelské časovače AC `Never` (`DISKIDLE`, `VIDEOIDLE`, `STANDBYIDLE`, `HIBERNATEIDLE = 0`).
- **Ověřené aktualizace:** Instalační balíčky se před spuštěním ověřují přes SHA-256 proti oficiálnímu GitHub vydání.

---

## Historie verzí a dokumentace

- 📋 Kompletní historie vydání a technický přehled změn: **[`CHANGELOG.md`](CHANGELOG.md)**
- 📦 Nejnovější instalační balíček a kontrolní součty: **[GitHub Releases](https://github.com/Spankycze/Glass-Optimizer/releases/latest)**
