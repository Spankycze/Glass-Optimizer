# Changelog

Only the newest public release stays on GitHub. The complete development history ships
with the application (in-app changelog) and as the `CHANGELOG.md` asset of the release.

## 17.210.0

- A byte payload is now on the disk before the file is renamed. The atomic byte writer used
  by the Google Drive token, the blocked-application lists, the workload forecast and the
  journal snapshot lacked the durability barrier that both text writers already had, so a
  power loss could keep a file whose contents never reached stable storage.
- Rolling back a user configuration file is atomic instead of truncating the same file in
  place. The previous bytes live only in memory and are zeroed right after the rollback, so
  a crash halfway through the restore used to destroy the only copy. Either the old or the
  new version survives, never a mixture.
- Left as it is on purpose: the fan agent task XML (read by `schtasks /Create` immediately)
  and the idempotent version stamps, where a short write only causes a repeated write.

## 17.209.0

- The restore centre no longer hides a restorable app removal behind newer activity. The
  list keeps the 30 most recent operations and additionally pins the newest restorable
  removal for each package that fell outside that window, capped at 12 pinned rows, so an
  "Restore application" button cannot disappear just because other operations came after it.
- Journal reading for that view went from 80 to 200 rows, which is also the reader default,
  so older restorable operations are reachable again. No new controls or diagnostics were added.

## 17.208.0

- Registry restore now knows its own owner. Every backup record carries the DWORD the
  application verified after its own write, and a bulk "Restore registry" reverts only values
  it can prove it created or changed. A value left with a foreign setting is reported and kept.
- Application inventory writes its durable cache inside the same lock that checks the current
  generation, and rows are deduplicated by full package identity, so a second architecture or
  version of one package is no longer hidden and an obsolete list cannot be written back.
- `MicrosoftWindows.*` packages are classified as first-party in the native core and in the
  managed fallback; they no longer carry a "third-party application" risk label.
- The shared operation journal stores the account SID of the account that acted, so the
  restore centre offers to undo only your own operations, not another user's.

## 17.207.0

- The Debloater `Dsh` step distinguishes three states instead of treating any non-zero value
  as its own: the value the Optimizer holds, the documented Windows default, and anything set
  by another owner such as a group policy. A foreign policy is left untouched and the removal
  result says so.

## 17.206.0

- Native interface sizes are now proven by the compiler: twelve `size_of` assertions across
  seven files fix the layout of the structures that cross the C ABI boundary.
- Fixed the GPU telemetry flag width (managed `uint` against a native `u8`). A truncated value
  could have read as "no adapter name" and cleared the stored first GPU name.
- Removed a panic path in the UI page-cache eviction callback.
- The release publisher can create a GitHub release again instead of only topping up assets,
  and publishes a trimmed release note while keeping the full changelog as an asset.

## Verification

Every release above passed the full strict gate: read-only release policy suite, power-plan
safety regressions, source architecture gate, installer and bundle hash checks, native DLL
guard, compact installer with its own recorded SHA-256, and a silent installed-version
read-back from `Program Files` and the registry uninstall entry.
