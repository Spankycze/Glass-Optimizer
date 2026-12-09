---
name: rust-doctor
description: "Substantive Rust review, explicit Cargo workspace audit or Rust Doctor finding diagnosis; use scoped native checks for routine edits. CZ: audit Rustu, kontrola kvality, rust-doctor."
---
<!-- Installed by rust-doctor 0.10.0. Refresh with `rust-doctor skill install --update`. -->

# rust-doctor

`rust-doctor` scans a Cargo workspace with 142 curated rules and scores it out of
100. It runs locally, opens no network connection and uploads nothing; Cargo
downloads missing dependencies as `cargo build` does, and
`CARGO_NET_OFFLINE=true` forbids it. The scan runs `cargo clippy` inside the
workspace, which executes its build scripts and procedural macros, so scan
trusted local paths only.

## The ceiling decides what to fix first

Prioritize the worst tier and applied ceiling. P0/P1 cap the overall score at 40/65; P2 caps its dimension at 75. Read audit.score.worst_tier, audit.score.applied_ceiling, ceilings, projected_rule_ids, projected_after_top_three and withheld_rule_ids. Fix verified root causes, not the score itself. For the complete scoring model, density, weights and report schema, see [references/local-scoring-details.md](references/local-scoring-details.md).

## After changing Rust code

```bash
rust-doctor . --json --scope lines
```

Lines scope reports only the findings on the lines your change touched, and
baseline scope (`--scope baseline`) only what the change introduced, at the
cost of a second compilation of the base. Neither needs `--base`, since the
base is the first of `origin/HEAD`, `origin/main`, `origin/master`, `main` and
`master` that resolves, or `HEAD` when that branch is checked out, and
`scope.base_ref` names it. Verify each relevant introduced finding before fixing; report unresolved findings and preserve the project release/commit gates. Add `--include-untracked` to judge a file
you created and have not added yet; without it the terminal says how many
were left out. Add `--staged` to judge what `git commit` would record rather
than the working tree: it compares the index with `HEAD`.

## Auditing a workspace

```bash
rust-doctor . --json
```

Record `audit.score.value` as the baseline, then work the shortlist:

1. Read each diagnostic in `diagnostics`. It carries its `code`, `message`,
   `help`, `path`, `span` and `occurrences`, and, when Clippy wrote one, a
   `suggestion` with the `replacement` for the span and its `applicability`;
   only `machine-applicable` is safe to paste unread. Applying it is yours to
   do: the tool never edits a workspace it scans, so there is no fix
   subcommand and none is coming. It writes only build artifacts under Cargo's
   target directory, as `cargo clippy` itself does, including the
   `rust-doctor/baseline` and `rust-doctor/staged` directories a baseline or
   staged run keeps its dependencies in. `policy.rules` carries
   the `tier` and `category` of every rule the scan ran. A diagnostic at
   severity `info` is shown and costs nothing, such as a print in a binary
   target.
2. Open the flagged file and read around the span. Report no finding you have
   not read the source of.
3. Read [references/expert-review.md](references/expert-review.md) and apply it
   to the file you just opened. A flagged line usually sits next to unflagged
   problems the catalog has no rule for, and finding those is the reason an
   agent runs this rather than reading the score alone.
4. Fix the root cause rather than the flagged symptom, and show the before and
   after:

```
#### rust_doctor::source::disabled_tls_verification (security, P0)
src/client.rs:42, inside `fn connect()`, public API
- before: `.danger_accept_invalid_certs(true)`
- after:  `.danger_accept_invalid_certs(cfg!(test))`
- why:    every caller of this client accepted forged certificates in production.
```

5. Rescan. The pass is done when the new value reaches
   `projected_after_top_three`, or when you name which projected rule fell short
   and why. A value that did not move means the ceiling did not move: check
   `worst_tier` again.

Close on the score delta, the dimensions that moved, the fixes applied with
their `file:line`, what expert review found beyond the catalog, and what you
left.

## Explaining or tuning a rule

Every rule publishes, in `rules list --json` and in the handoff prompt, a
`not_a_defect_when` check: the situation in which a finding of it is not a
defect. Apply it to each site before editing; a site it describes is left
alone, and a rule that keeps hitting it is tuned below rather than fixed.

`rust-doctor rules list --json` prints every catalogued rule with its category,
producer, default level, tier and help, which is what a diagnostic's `code`
resolves against. `rust-doctor rules explain <id> . --json` adds the rule's
corpus noise and the level this workspace's `rust-doctor.toml` sets, with its
source and every `[[overrides]]` table touching it; `rust-doctor why
<path:line> --report report.json --json` names each finding at that line, the
directives near it and the one to write, without scanning again. Explain the
rule from its help before offering to switch it off: most findings people
dislike are real.

Prefer fixing the code, then the narrowest control:

- One native site: `// rust-doctor: allow(<rule-id>) -- <reason>` on the line
  above, or `# rust-doctor: allow(<rule-id>) -- <reason>` above a key in
  `Cargo.toml` or `.cargo/config.toml`. Without a reason it suppresses nothing.
  A Clippy lint takes `#[expect(<lint>, reason = "...")]` instead, and every
  directive is listed in `suppressions[]` with its status.
- One path: `[[overrides]]` in `rust-doctor.toml`, with `paths` globs and
  `rules` or `categories` levels. `[ignore] paths` drops a path from the report
  and the score, counted in `scan.ignored`; Clippy still compiles it.
- Files `.gitattributes` marks `linguist-generated` or `linguist-vendored`, and
  files opening on a generator header, are left out, counted in
  `scan.excluded_generated`.
- One run: `--rule <id>=off` or `--category <name>=<level>`, which win over the
  file. `#[allow]` attributes are themselves catalogued findings when they
  carry no reason.

## Commands and result handling

Use the installed CLI, not an automatic package install. Run only the authorized necessary scan after targeted cargo check/Clippy or for explicit Rust Doctor audit/diagnosis. Do not install hooks, CI or background rescans without explicit approval.

- rust-doctor . --json --scope lines : changed lines; add --include-untracked or --staged where appropriate.
- rust-doctor . --json : full workspace audit only when justified; --package NAME for one member.
- rust-doctor rules explain ID . --json : one rule; reuse saved reports for follow-up queries.
- rust-doctor report markdown report.json --limit 20 : summarize a saved JSON report without rescanning.
- Exit 0 = scan/gate passed; 1 = gate failure or incomplete scan; 2 = scan failure/deadline/invalid arguments; 130 = interrupted. Warning exit codes may be 3-125. Inspect errors and audit.score.reasons before asserting completeness.

Save large JSON reports to a task-owned UTF-8 file; inspect score, errors, relevant diagnostics and counts. Respect the actual shell on Windows. Do not dump the full rule catalog or report into context. Full command table, installers, timing, exit precedence and partial-score behavior: [references/local-command-reference.md](references/local-command-reference.md).
