## 17.144.0 - 25. 11. 2026, vydáno a nasazeno 17.143.0

### Živý stav

- Ověřeno `get-live-project-state.ps1 -AsJson` 25. 11. 2026 18:00 +01:
  Source `17.144.0`, VerifiedRelease `17.143.0`, Installed `17.143.0.0`.
- Content commit `9689b0d`, strict gate, SHA-ověřená instalace a read-back prošly.

### Co bylo dokončeno

- Bluetooth call sites používají stávající class-filtered NativeCore inventory
  místo úplného SetupAPI průchodu. Starší ABI, neznámá třída, chyba i prázdná
  neplatná odpověď zachovávají původní fail-closed chování.
- Nový USB/HID candidate export za ABI `0x000D6300`, crate `13.59.0`, čte jen
  relevantní kandidáty. Finální `IsUsbHid` filtr zůstává v C#. Native enumerace
  rozlišuje selhání `SetupDiGetClassDevsW` (`-1`) od platného prázdného výsledku.
- Opraveno mapování `DeviceInfo` z driver rows: `InstanceId`, `Class`,
  `FriendlyName`, `Present`, `Manufacturer`, `ProblemCode`.
- Cache pro `GpuDriverInfo` a `DeviceInfo[]` používá source-generated metadata;
  starší generic JSON soubory zůstávají čitelné.

### Měření a parita

- Bluetooth A/B: median `233,37 → 5,23 ms` (`44,58×`), parity `1/1`.
- USB/HID A/B: median `233,13 → 157,49 ms` (`1,48×`),
  `fullMatches=candidates=filteredMatches=61`, `equal=True`.
- Studená JSON inicializace: GPU `56,64 → 6,53 ms`, devices `6,24 → 4,29 ms`.
  Teplé čtení je přibližně stejné; není tvrzeno zrychlení každého cache hitu.
- Wrapper parity: Bluetooth `equal=True`, USB/HID `equal=True`, prázdná třída
  `null=False count=0`; cache načte `GpuDriverInfo` a 201 `DeviceInfo` záznamů.
- Runtime ABI `000D6300`, nový export i class inventory export jsou přítomné.
  NativeCore DLL má 893 440 B a SHA
  `CA3A7AB1FF9945798F99AE8E2DB6C89561CC8862708DD65F3A3AC021FB64C066`.

### Validace

- `cargo check --locked` a `cargo clippy --locked --lib -- -D warnings` prošly.
- Vynucený `build-test.ps1 -Force`, startup smoke a section smoke prošly.
- CoreTests `116/116` (24 readonly + 92 cíleně), QualityTests `43/43`.
- `git -c core.whitespace=cr-at-eol diff --check` prošel. Staré 3 372 testů
  neběžely, allowlist ani testovací soubory se neměnily.

### Další krok

1. Dokončit record commit vydané a nasazené 17.143.0 bez build metadata.
2. Podle nového zadání provést rozsáhlý read-only audit mrtvého, duplikovaného
   a zastaralého kódu; cizí ani nedokončenou práci nemazat.
3. Opravovat jen ověřené skutečné vady nejmenšími kompletními změnami a zachovat
   stávající UI, fallbacky, testovací allowlist i přísné release brány.

### Neměnit

- Čtyři AC `Never`: `SUB_DISK DISKIDLE 0`, `SUB_VIDEO VIDEOIDLE 0`,
  `SUB_SLEEP STANDBYIDLE 0`, `SUB_SLEEP HIBERNATEIDLE 0` v apply/read-back/UI
  popisu i čtyři `call :ensure` v guard skriptu. Živý power plán nedlábit.
- UI, XAML a vzhled neměnit. Žádné diagnostické panely, nové metriky ani
  duplicate controls. Žádné živé změny NIC, DNS, registry, driverů, služeb či
  browser profilů; žádný RAM cleanup.
- CoreTests zůstává na 9 zdrojích a 116 testech, QualityTests 43.
- Destruktivní checkout/reset/stash zakázán; cizí práci zachovat scopovým
  commitem. Před stage zkontrolovat aktuální dirty sadu a `git diff --numstat`.
