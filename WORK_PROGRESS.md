## 17.74.0 - 22. 11. 2026, Dávka 67 vydána a nasazena jako 17.73.0

- Vydání 17.73.0 (commit `ab0bd1b`): brána `RELEASE_OK 141,15 s`, kompakt
  46,94 MB, SHA `7C0AB095041A2D8A7AE73739CA31CFF5A20BC137294B3D0A124C74D648F43B49`,
  `--silent-install` přes UAC s EXIT=0, EXE `17.73.0.0`, HKLM `17.73.0`,
  instalovaná `Spanky.NativeCore.dll`
  `32575C104AEF92F8ADBFDF4F171196FA84CEB00FC1B855D3D21D9D7124ACA3A6` (667 648 B)
  = totožná s `src/SpankyhoOptimizer/Native`. Zdroj po bráně 17.74.0.
  CoreTests 116/116, QualityTests 43/43, `cargo clippy` bez hlášení.
- Dávka 67 (inventura síťových adaptérů): `spanky_get_mtu_adapter_snapshot_utf8`
  je jedna davka `GetAdaptersAddresses` se 12 sloupci (přibyl
  `IPV4_UNICAST_CSV`), ABI `0x000D2F00`, `AdapterSnapshotGatewaysAbi`, crate
  13.9.0. `DnsProfileService.GetActiveDnsSummary` čte native-first s managed
  fallbackem; aplikace resolverů a rollback zůstaly managed, protože zapisují.
- Měření: výběr cílového adaptéru 15,24 → 2,675 ms (**5,70×**), cesta summary
  15,09 → 2,586 ms (**5,84×**), alokace 51 016 → 11 296 B (4,5×). Parita
  `compared=6 dnsSameOrder=6 gwSame=6 fieldCount=12`, `targetListIdentical=True`.
- Dvě skryté degradace dosavadního exportu, bez opravy se portovat nedalo:
  `GATEWAY` byl vždy prázdný (volání nepoužilo `GAA_FLAG_INCLUDE_GATEWAYS`),
  takže `GetActiveAdapterAsync` přes ni nemohl vybrat adaptér; `DNS_CSV` se
  třídilo a deduplikovalo, čímž ztrácelo pořadí, se kterým pracuje zobrazení i
  fingerprint před/po. `.NET` ignoruje `sin6_scope_id`, proto zóna `%N` nesmí.
- Agregát procesů: režim 3 → 6 bez systémového `TH32CS_SNAPTHREAD`, obě cesty
  sdílejí `render_process_snapshot(mode)`; 420 řádků v obou režimech,
  11,0 → 6,6 ms, syrový snapshot 39,2 → 11,4 ms.
- Zamítnuto s číslem: counters export pro proces podle jména 0,90×, navázání
  jen indexů procesů 0,44–0,49×, `SteamReadOnlyInventoryService` je mrtvý kód
  bez volajícího, zůstal managed.
- Past: předčasné `break` u bran není oříznutý výčet – bez `gateway_found`
  vracel export `-1` při jakékoli velikosti bufferu.