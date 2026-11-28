---
name: spanky-optimizer-safe-fix
description: "Use in Spankyho Optimizer for bugfix (oprava chyby), Windows optimization (zrychleni), AI Performance Engine, CPU/RAM, UI lag (sekani), services (sluzby), and EXE builds."
---

# Spankyho Optimizer: safe Windows optimization and production builds

Project scope: V:\ChatGPT Projects\Spankyho Optimizer. Use for correcting or refactoring this application and its actual Windows performance behavior. Maintain the compact black-green desktop design and responsive controls.

## Implementation rules
1. Fix root causes in real code: startup failures, incomplete toggle actions, service orchestration, timer/async races, unresponsive panels, tray state and stale metrics. Changes must produce observable behavior rather than merely changing labels.
2. For AI Performance Engine, use a bounded event-aware work loop, correct cancellation and resource release, adaptive CPU/memory handling and meaningful idle state. Do not create continuous busy loops or perform intrusive system scans on every interval.
3. Respect Windows defaults: Defender/Firewall ON with default protection, memory compression ON, LargeSystemCache=0, DisablePagingExecutive=0. Avoid blindly changing TdrDelay, HPET, MMCSS, scheduler or other undocumented latency settings.
4. Do not alter RSS, DNS, MTU, TCP, network interrupt moderation or the user's active network stack. Do not indiscriminately disable Bluetooth, drivers, devices, critical services or tasks. Confirm dependencies, active use, permissions and a supported restore path before any system-wide change; skip unsafe actions.
5. Ensure Gaming power plan behavior is predictable and user-controlled. Keep fan monitoring, CPU temperature and fan RPM accurate. Preserve the user's system-specific profiles.
6. Fix UI stutter and unnecessary RAM/CPU usage. Minimize disk writes, unbounded queues, redundant polling, timers, unused code and cache growth. Use temporary, scoped measurements during development when needed, not permanent tracking in the finished app.

## Boundaries and delivery
- No Git workflow unless explicitly requested by the user for publishing/versioning; no new telemetry, user-facing diagnostic/log panels, backup systems, export/import, browser tweaks or bulk system cleanups.
- Modify only project code and required build outputs during ordinary development; changes to active Windows services/settings require a separate explicit request.
- Compile and smoke-test the actual Windows EXE/installer with existing tools; verify at least startup, key UI paths and core toggle state updates. Never silently disable security or bypass antivirus.
- Do not delete unknown dependency files or other projects. Keep only necessary current release artifacts after verifying they build.
- Continue through concrete implementation steps, not just an audit. Summarize tested fixes, actual performance gains if measured, build location and unresolved issues, without fabricated benchmarks.
