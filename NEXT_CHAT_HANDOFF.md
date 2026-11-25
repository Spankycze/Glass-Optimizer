# NEXT_CHAT_HANDOFF

## Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 17:17 +01:
  Source `17.143.0`, VerifiedRelease `17.142.0`, Installed `17.142.0.0`.
  Jsou to tři různé skutečnosti; instalovanou verzi nikdy neodvozovat ze zdroje.
- Content commit `cce992c`; strict checkpoint má `outcome=OK`,
  `builtVersion=17.142.0`, `sourceVersion=17.143.0`. Gate trval 131,54 s.
- Ověřený Compact má SHA
  `315E5916F553B993C4215963EEFC2316FC4B35BF3D97B493E575A8033B1CE353`.
- Instalace proběhla běžnou UAC cestou a skončila `installerExit=0`.
  EXE/RuntimeHost/Core mají FileVersion `17.142.0.0`, HKLM hlásí `17.142.0`.
  Installer nemá Authenticode podpis; ověřen byl SHA ze strict checkpointu.

## Co je hotovo

- `WindowsModernizerService.ReadSnapshot` už dvakrát neenumeruje adaptéry ani
  vendor služby. Native adapter snapshot a nový cílený service export za ABI
  `0x000D6200`, crate `13.58.0`, dodají jednu sadu verdictů; managed fallback
  zůstává při starším ABI, nejednoznačných datech nebo chybě.
- Nový `modernizer_services.rs` provádí jeden průchod
  `HKLM\SYSTEM\CurrentControlSet\Services` a otevírá jen relevantní klíče.
  Ne-ASCII jména a nepodporovaný `Start` způsobují celkový fallback.
- Celý snapshot klesl z `27,92 ms` na `4,35–4,63 ms` (`6,0–6,4×`) a z
  `184 413 B` na `28 784–28 891 B`. Služební střídané A/B bylo `1,14–1,29×`.
  Všech 13 polí i vynucený managed fallback: `ServicesEqual=true`,
  `SnapshotEqual=true`.
- Strict gate, full smoke, readonly CoreTests 24/24, pevný CoreTests 116/116
  (24 + 92) a QualityTests 43/43 prošly. UI, XAML, vzhled, power plán a Windows
  se neměnily.
- Nainstalovaná NativeCore DLL má 891 392 B a SHA
  `BA33F3A12C191A818CD09682AEF28878703D7B1A7B48008C6B7701064E6141C9`;
  shoduje se s `src/SpankyhoOptimizer/Native/Spanky.NativeCore.dll`.

## Další krok

1. Auditovat další měřený hot path kompletní optimalizace; ověřit callers,
   vstupy/výstupy, duplicitu v NativeCore a skutečný přínos. Odmítnutí musí
   stát na měření obou implementací; textová pravidla nad drženým stringem
   neportovat jen pro čas.
2. Po změně Rust zdroje používat u `build-test.ps1` existující `-Force`; běžný
   cache v tomto cyklu nepoznal změnu native source a vrátil `CACHE_HIT`.
3. Implementovat nejmenší bezpečnou úplnou opravu s parity a managed fallbackem.
   Žádné nové testovací soubory ani rozšiřování fixního 116testového allowlistu.
4. Scoped commit, strict release, SHA-ověřená instalace a record commit.
   Debloater až nakonec; DNS a bufferblot mimo cyklus.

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
