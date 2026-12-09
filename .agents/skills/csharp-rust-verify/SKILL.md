---
name: csharp-rust-verify
description: "Rychlá cílená kontrola C#/.NET nebo Rust projektu po změnách kódu, bez zbytečných agentů a výpisů."
---

# C# a Rust: rychlá kontrola kvality
- Nejprve rozpoznej jazyk a skutečný projekt. Neprocházej automaticky podsložky `bin`, `obj`, `target`, `.git`, `.ai-state` nebo staré release buildy.
- Při změně C#: použij správný `.sln` / `.csproj`, `dotnet build --no-restore` pouze pokud je restore hotový; jinak běžný build. Cílené testy `dotnet test` spouštěj na relevantním projektu. Respektuj nastavení analyzátorů v repozitáři.
- Při změně Rust: nejdřív `cargo check` a cílené `cargo test`; `cargo clippy` jen pokud je dostupný a má přínos. `cargo fmt --check` používá kontrolu bez přepsání souborů.
- Testy neprohlašuj za úspěšné bez skutečného výstupu. Chyby shrň stručně s cestou a řádkem, celé dlouhé výpisy nevkládej do kontextu.
- Oprav příčinu, zachovej výkon, kompatibilitu, uživatelská nastavení a bezpečnost. Nepoužívej Git/GitHub bez výslovného požadavku.
- Nezakládej trvalé logy, diagnostiku ani zálohy. Nedělej rozsáhlý lint či build všech podprojektů, pokud postačí cílená kontrola.
