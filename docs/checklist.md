# Implementation checklist (PRD v0.5)

Status of v0.2.0. ✅ done and tested · 🟡 partly done · ⬜ not started

## M1 Foundation
- ✅ Solution skeleton, MVVM shell, dark theme (PRD 15 palette), orc logo and icon
- ✅ Hardware scan without elevation: CPU, GPU + VRAM + driver, RAM, Windows build, power, drives, explicit Unknowns
- ✅ Logging with user-name redaction, JSON state with schema version and safe defaults for old files, atomic writes
- ✅ Tests run with mocked adapters / registry / processes (67 tests)

## M2 Discovery
- ✅ Steam (all libraries, build id as version), Epic, GOG, Ubisoft, uninstall-registry publishers (Battle.net, EA, Riot, Rockstar…), Xbox, drive-root "*Games" folders, user folders, manual add
- ✅ De-duplication, provider isolation, support statuses, Running / Closed state
- ✅ Cover art (Steam) and program icons for other games

## M3 Recommendations
- ✅ 25/50/75/100 overall + independent CPU/RAM/GPU, Performance/Balanced/Quality, persisted per game
- ✅ Desktop-mode reference display, output kept at desktop mode, honest render-scale labels, refresh-aware FPS caps, battery-aware caps, infeasible-budget warnings
- ✅ Personal Preferences (13 effects, Clean image set, Apply to all), per-game exceptions on each game page
- ✅ DLSS / DLSS FG / FSR / FSR FG / XeSS detection from game files, matched to the GPU
- ✅ Windows gaming checks (FR-06): Game Mode, GPU scheduling, background recording, power plan, refresh rate, HDR, windowed optimisations, multi-GPU; read-only with links

## M4 Safe edits
- ✅ Adapter contract; Satisfactory, Valheim and World of Warcraft Forever (Config.wtf) adapters verified against real files (Firestorm BfA client deliberately excluded: different value scale)
- ✅ Preview, consent, backup, running re-check, atomic replace, read-back validation, rollback, restore with external-edit warning, history, game-version stamp

## M5 Adaptive optimization (FR-05A)
- ✅ Opt-in, read-only session monitor (game/system CPU, RAM, per-process GPU via Windows counters); FPS marked not measured
- ✅ 5-minute minimum, stale checks (display, game version, settings, budget), one-session cooldown, no see-sawing, custom choices respected
- ✅ After-exit proposal with evidence and uncertainty; applied only through preview + backup
- ✅ Local storage, retention (7/30/90 days), opt-out, delete history
- ⬜ Real FPS / frame-time measurement (would need PresentMon/ETW and elevated rights)

## Background apps (PRD 19-20)
- ✅ Background Apps page: categories, publisher, measured CPU/RAM/GPU, reasons, warnings (calls, recordings, browsers, unsaved work)
- ✅ Observe Only (default) / Ask Before Closing / Remember Approved Apps; one-time opt-in for automatic cleanup; Disable Cleanup control
- ✅ Versioned allowlist matched by protected package folder (Copilot app, News, Weather…); RasMan/TapiSrv/network/VPN/security/drivers/launchers/anti-cheat never touched
- ✅ Graceful close only, never force; skipped if the app does not close; audit log; pinned apps; per-game keep lists; optional relaunch
- ✅ Runs on Play button and on detected game start

## M6 Hardening
- ✅ Installer (Velopack, per-user, no admin) and portable exe; manual update check
- ✅ First-run choices dialog, diagnostics export with redaction, display-change and game-update detection
- 🟡 Keyboard navigation and screen-reader names on main controls (not audited with a screen reader)
- ⬜ Code signing (SmartScreen will warn)
- ⬜ More verified adapters
