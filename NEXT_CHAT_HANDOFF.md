# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 01:42 +01:
  Source `17.134.0`, VerifiedRelease `17.133.0`, Installed `17.133.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Ověřený Compact na desktopu má SHA
  `CC8C83EDFE2C6377E245F0D49C3129A95FE8118FE1749FB0875271833A4F2A6E`.
- Dávka 131 je uzavřená content commitem `8d41509`, strict release
  `outcome=OK` pro `17.133.0` a instalací `--silent-install` přes UAC, exit `0`.

## Co je hotovo

- NIC A/B score a verdict jsou v `nic_ab.rs`: avg + jitter*1.5 + loss*10,
  required gain `Math.Max(0.5, baselineScore*0.03)` a loss veto. ABI
  `0x000D5B00`, crate `13.51.0`, 32bajtový `repr(C)` výstup.
- Jeden export nahradil dvě stejné C# implementace pro advanced NIC toggles
  a interrupt affinity. C# má přesný managed fallback; mutace, rollback,
  read-back, síťové I/O, XAML a vzhled zůstávají managed.
- Probe: 50 021 scénářů, 600 268 porovnání, 0 rozdílů, 21 hraničních vstupů,
  tři raw guardy a tři fallback cesty. Jde o architektonický port, ne slib zrychlení.
- `rustfmt`, check/Clippy/native build, Debug build, CoreTests 116/116 a
  QualityTests 43/43 prošly. Strict release trval `116,17 s`.
- Nasazené EXE/RuntimeHost/Core mají `17.133.0.0`, HKLM `17.133.0`.
  EXE SHA `37B971E1ED9C0ED1332246A904350F9F59BF6737D54207E4943D287B49BC488A`;
  RuntimeHost `691F7C20D7590C65ED697B90150CB18DBB7419910EFBBCA08C0A797B3732AE97`;
  Core `7E1857C739D93DB2BF38FD5EB8569BB211A206EC021A12B5BE9580DC0A946238`.
  NativeCore má 854 016 B, SHA
  `F78D565640688CE695036A71561648B24D12ABA8EFA60D50B03DD5711A1DE024`;
  nainstalovaná probe potvrdila ABI `0x000D5B00` a 144 268/144 268 paritu.

## Další krok

1. Vybrat další skutečné computation/state-machine jádro; nejprve ověřit
   callers, paritu, absenci duplikátu a přínos portu.
2. Implementovat native-first s kompletním managed fallbackem a differential
   probe; používat stávající cílené testy, žádné nové testovací soubory.
3. Po ověření vytvořit scoped commit, strict release, SHA-ověřenou instalaci
   a record commit. Debloater až nakonec; DNS a bufferblot mimo cyklus.

## Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v `PowerPlanGuardService.BuildGuardScript`.
  Živý power plán bez přímého pokynu nedlábit.
- XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls.
- Žádné živé změny NIC, DNS, registry, driverů, služeb či browser profilů;
  žádný RAM cleanup. Instalovanou aplikaci nerestartovat ručně.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
  Staré 3 372 testů nespouštět ani test bloat přidávat.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
