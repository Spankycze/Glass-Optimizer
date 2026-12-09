---
name: fast-anything
description: "Measured non-Rust application bottlenecks: profile supported runtimes, port hot pure functions to Rust, verify equivalence on recordings. CZ: profilování, zrychlení programu, přepis úzkého hrdla do Rustu."
---

# fast-anything

The `fast-anything` CLI measures, records, builds, checks and swaps. You write the Rust.
(The same steps are MCP tools: `fast_scan`, `fast_port`, `fast_verify`, `fast_enable`, `fast_bench`, `fast_report`.)

## Loop

1. **Scan**: `fast-anything scan -- python app.py`, using the command the user runs their app with
   (a representative workload, not the test suite). Pick the top function marked "port it".
   Skip anything under 2% of the run: porting it can't make a visible difference.
2. **Port**: `fast-anything port <id>`. It re-runs the app, records up to 500 real calls, and creates
   `.fast/ports/<id>/` with a stub `src/lib.rs` and a `TASK.md`. Read TASK.md fully.
3. **Write the Rust** in `src/lib.rs` (Ruby, Java, Go, PHP, C, C++, C#: `src/port.rs`; `src/lib.rs` there is generated glue):
   - Same semantics: Unicode code points (`.chars()`; JavaScript compares UTF-16 units), integer ranges, float operation order, error cases.
   - Fast: borrow, no needless allocation, ASCII fast paths, `with_capacity`.
   - Keep the function and module names. Run `cargo check` in the crate.
4. **Verify**: `fast-anything verify <id>` builds in release mode and replays every recorded call.
   On mismatch, read the failing call, fix, verify again. Never edit the recordings.
5. **Enable**: `fast-anything enable <id>`, then `fast-anything bench` and `fast-anything report`.
6. Tell the user the end-to-end speedup, the per-call speedup, and how to undo
   (`fast-anything disable <id>`, or `FAST_ANYTHING_DISABLE=1` for a single run).

## Don't

- Don't edit the original Python function: the block appended to its module does the swap.
- Don't enable a port that hasn't passed verify.
- If a function shows ✗ (I/O, randomness, globals, lives in the entry script), say why it can't be ported yet.
  Suggest moving pure logic into its own module when that's the blocker.

## Local execution policy (takes precedence over the upstream loop)
Use only for an explicit performance task with a representative safe workload in the authorized project. Do not use on RAM Guard or Spankyho Optimizer without separate explicit permission. Do not use for routine edits or already-native Rust functions. Profiling executes application code and may write .fast state; never use production data, credentials, live services, or untrusted workloads. Prefer registered MCP fast_scan/fast_status for supported script workloads; no duplicate CLI scan. A scope or tool denial is not permission to bypass it. Porting, recording real calls, building, enabling, benchmarking and disabling are separate operations; plan them first and obtain explicit approval before changing source or executing additional workloads. For approved porting use the host model and CLI workflow; never use go --agent, --force, extra paid agents, or modify recordings. Validate parity and measured end-to-end benefit before activation; keep rollback and cap iterations. No automatic activation.
