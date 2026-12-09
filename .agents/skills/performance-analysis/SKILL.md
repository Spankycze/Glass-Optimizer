---
name: performance-analysis
description: "Evidence-based CPU, RAM, GPU, disk, startup, UI and async performance audit; protected projects need explicit authorization. CZ: audit výkonu, spotřeba prostředků."
---

# Performance workflow

Scope: RAM Guard and Spankyho Optimizer are protected projects. Load this workflow for either only with separate explicit authorization. A performance audit alone is read-only; do not launch builds, change code, restart apps or run intrusive profiling without approval. Use existing measurements first and avoid duplicate analysis.
1. Read project AGENTS.md, newest handoff and existing baselines. Capture a comparable pre-change baseline when feasible.
2. Investigate allocations, blocking UI calls, expensive timers, DOM scans, WinUI dispatching, event leaks and async race conditions.
3. Reuse existing performance and release gate scripts. Compare process working set, CPU time, threads, handles, startup/render latency and disk with controlled A/B tests. Uncontrolled snapshots are not evidence of gains.
4. Do not claim faster app execution solely from faster build times or source changes.
5. Optimize root causes; do not blindly terminate Windows services, clear RAM, edit registry, disable security or force process priorities.
6. Never restart running OpenCode, DC Remote, Chrome/Firefox, installed RAM Guard or Spankyho Optimizer, or change user browser profiles.
7. Report actual changes, test cases and before/after measurements only when comparable evidence exists.
