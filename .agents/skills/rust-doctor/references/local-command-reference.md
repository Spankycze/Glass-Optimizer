## Commands

| Command | Purpose |
| --- | --- |
| `rust-doctor . --json` | Full structured report, the shape every step above reads |
| `rust-doctor . --json --scope lines` | Only the lines the branch touched |
| `rust-doctor . --json --scope contextual` | Those lines, plus the findings a rule reports above them in a function they changed, such as a lock held across an `.await` you added; for reviewing a change, not for the rescan loop |
| `rust-doctor . --json --scope baseline` | Only what the branch introduced |
| `rust-doctor . --json --scope files --base <REF>` | Only the files touched since a ref you name |
| `rust-doctor . --json --staged --scope lines` | Only what the next commit records |
| `rust-doctor . --json --package <NAME>` | One workspace member, scored alone; every scan publishes `audit.packages` |
| `rust-doctor rules list --json` | The catalog the binary shipped with |
| `rust-doctor rules explain todo . --json` | One rule, by id or unambiguous suffix, and how this workspace sets it |
| `rust-doctor why src/lib.rs:12 --json` | Why a line is reported, scanning only its member; `--report <FILE>` reads a saved report instead |
| `rust-doctor . --rule <id>=off` | Run without one rule |
| `rust-doctor . --category <name>=error` | Raise or lower a whole category |
| `rust-doctor . --blocking <none\|error\|warning>` | The level that makes the run exit non-zero |
| `rust-doctor . --json --advisory-db <PATH>` | Judge `Cargo.lock` against a RustSec database you name instead of the clone `cargo audit` or `cargo deny` fetched last |
| `rust-doctor . --json --max-duration 300` | Stop after 300 seconds, killing every process the scan started |
| `rust-doctor . --json --timings` | Publish how long each phase took, in milliseconds, under `timings` |
| `rust-doctor hook install git` | A pre-commit hook running `--staged --scope lines --blocking warning` |
| `rust-doctor hook install claude` | A Claude Code `Stop` hook that rescans each turn (`--shared` for the committed settings, `--no-clippy` for one that compiles nothing) |
| `rust-doctor hook install cursor` | A Cursor `stop` hook that asks for a follow-up on findings |
| `rust-doctor skill install --agent all --update` | Refresh this skill for Claude Code, Codex and Cursor after an upgrade |
| `rust-doctor setup --dry-run` | Plan the skill, the git hook and the end-of-turn hooks for the agents detected on `PATH` or in the workspace; without `--dry-run` it writes them, and never adds CI |
| `rust-doctor ci install --comment` | A GitHub Actions workflow judging each pull request in baseline scope, plus its sticky comment |
| `rust-doctor report markdown report.json --limit 20` | A saved `--json` report as Markdown, without scanning |

Every installer prints what it writes, takes `--dry-run`, and never writes
through a symlink. The skill, the git hook and the CI workflow never write over
a file rust-doctor did not create; the agent-hook installers merge their one
entry into an existing settings file and keep every other key. `hook install --update` rewrites
a hook rust-doctor wrote that an older release left behind. The pre-commit hook
refuses a commit that adds a warning, and lets one through, saying so, when
`rust-doctor` is not on `PATH` or the scan itself fails (exit 2), and git's
no-verify option skips it. The
end-of-turn hook runs `rust-doctor hook run claude`, which rescans with
`--scope lines --base HEAD --include-untracked --blocking warning`, exits 2
with up to ten findings when the turn introduced one, and never blocks when the
scan itself fails. That rescan runs `cargo clippy`, so the build scripts and
procedural macros of the tree the agent wrote execute at the end of every turn
with the user's authority, and the installer says so. `--no-clippy`, on
`hook install claude|cursor` or `hook run`, turns every Clippy rule off
whatever `rust-doctor.toml` says: that hook compiles nothing. The Cursor hook stays silent on a turn whose `status` is not
`completed` or whose `loop_count` is already 1.

| Exit status | Meaning |
| --- | --- |
| `0` | the scan completed and the gate passed |
| `1` | the gate failed, or the scan is incomplete |
| `2` | the scan failed, ran past --max-duration, or the arguments are invalid |
| `3-125` | --warning-exit-code: the gate passed with a finding --blocking warning would block |
| `130` | a SIGINT, SIGTERM or SIGHUP stopped the scan |

The precedence is 2, 1, the warning code, then 0.
A run cut by `--max-duration` exits 2 with `deadline-exceeded` in `errors` and
in `audit.score.reasons`, and keeps the findings collected before the limit. An interrupted run (Ctrl-C,
SIGTERM or SIGHUP) exits 130 with `interrupted` in `errors` and a null
`audit.score`, leaving no process behind.
When the score is partial, `audit.score.reasons` says why. Without a local
RustSec database the two advisory rules publish `not_evaluated` and the score
stays authoritative; the scan never downloads one.

Use `--json` for anything you parse. `--verbose` is for a human reading a
terminal, and a run with neither flag on a terminal opens an interactive report
that an agent cannot drive, unless one of the variables of
`NON_INTERACTIVE_MARKERS` is set to a non-empty value: the agent markers
`CLAUDECODE`, `CLAUDE_CODE`, `CODEX_SANDBOX`, `CODEX_CI`, `CURSOR_AGENT`,
`OPENCODE`, `GOOSE_TERMINAL`, `AMP_THREAD_ID`, `CLINE_ACTIVE`,
`AUGMENT_AGENT`, `TRAE_AI_SHELL_ID`, `AGENT_SESSION_ID` and
`AGENT_THREAD_ID`, the git hook markers `GIT_DIR` and `GIT_INDEX_FILE`, and
the CI markers `GITHUB_ACTIONS`, `GITLAB_CI`, `BUILDKITE`, `CIRCLECI`,
`TF_BUILD`, `JENKINS_URL`, `TEAMCITY_VERSION`, `CODEBUILD_BUILD_ID`,
`BITBUCKET_BUILD_NUMBER`, `TRAVIS` and `DRONE`. `CI` keeps it closed too,
unless it is `false`, `0` or empty. Any of them, or `--yes`, also stops the
score's count-up and the rewritten progress line, so a transcript holds the
final output only. Pass `--yes` to be sure. If the binary is not on `PATH`, prefix with
`npx rust-doctor@latest`.
