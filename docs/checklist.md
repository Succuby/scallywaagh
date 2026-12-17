# Implementation checklist (PRD v0.5)

Status of v0.1.0. ✅ done and tested · 🟡 partly done · ⬜ not started

## M1 Foundation
- ✅ Solution skeleton, MVVM shell, dark theme (PRD 15 palette), orc logo and icon
- ✅ Hardware scan without elevation: CPU, GPU + VRAM + driver, RAM, Windows build, power, drives, explicit Unknowns
- ✅ Logging with user-name redaction, JSON state with schema version, atomic writes
- ✅ Tests run with mocked adapters / registry / processes

## M2 Discovery
- ✅ Steam (all libraries, non-default library tested), Epic, GOG, Ubisoft, uninstall-registry publishers (Battle.net, EA, Riot, Rockstar…), Xbox, drive-root "*Games" folders, user folders, manual add
- ✅ De-duplication, provider isolation, support statuses (Discovered / Config located / Auto-optimization supported / Manual guidance only)
- ✅ Running / Closed state, refreshed every 4 s
- 🟡 Cover art: Steam only

## M3 Recommendations
- ✅ 25/50/75/100 overall + independent CPU/RAM/GPU, Performance/Balanced/Quality, persisted per game
- ✅ Desktop-mode reference display, output kept at desktop mode, render scale labelled honestly, refresh-aware FPS caps, infeasible-budget warnings
- ✅ Personal Preferences (13 effects, Clean image set, per-game exceptions in the model, Apply to all supported games)
- 🟡 Per-game exceptions: work through Custom tab choices; no dedicated exception toggle in the UI yet
- ⬜ DLSS/FSR/XeSS/frame-generation feature detection

## M4 Safe edits
- ✅ Adapter contract, Satisfactory and Valheim adapters verified against real files
- ✅ Preview, consent, backup, running re-check, atomic replace, read-back validation, rollback, restore with external-edit warning, history
- ✅ Read-only files refused, encoding/BOM/line endings preserved

## M5 Adaptive optimization (PRD FR-05A)
- ⬜ Opt-in session monitoring, baselines, after-exit proposals

## M6 Hardening
- 🟡 Keyboard navigation and screen-reader names on main controls
- ⬜ Installer, code signing, Background Apps / Bloatware cleanup (PRD 19-20), Windows recommendations (FR-06)
