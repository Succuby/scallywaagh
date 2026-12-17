<p align="center"><img src="assets/logo-256.png" width="128" alt="ScallyWaagh! orc logo"></p>

# ScallyWaagh!

A Windows 10/11 app that reads your PC's hardware and displays, finds your installed games, and recommends (and, only with your OK, applies) per-game graphics settings, without risky system tweaks.

- **Finds your games**: Steam (every library), Epic, GOG, Ubisoft Connect, Battle.net / EA app / Riot / Rockstar and others via Windows "Installed apps", Xbox (`XboxGames`), game folders at each drive's top level (`C:\Games`, `D:\GOG Games`…), your own folders, and manual adds. No whole-disk scans.
- **Every game gets its own page** with a 25 / 50 / 75 / 100 % resource budget, Performance / Balanced / Quality priority, and separate CPU / RAM / GPU controls.
- **Personal Preferences** at the top of Settings: turn off motion blur, bloom, film grain, chromatic aberration, depth of field, camera shake and more **once, for every game**. They beat every budget and preset.
- **Visual fidelity first**: the game's output stays at your Windows desktop resolution at every budget. Lower internal render scale is always labelled as not native.
- **Safe changes**: exact before/after preview, game must be closed, backup first, read-back check, automatic rollback on failure, one-click restore.
- **Honest**: unknown values are shown as Unknown. No FPS predictions, no claimed savings that were not measured. Everything stays on your PC: no account, no telemetry.

## Download

Get `ScallyWaagh.exe` from [Releases](https://github.com/Succuby/scallywaagh/releases). It is a single portable file: no installer, no administrator rights. Windows SmartScreen may warn because the file is not code-signed yet.

## Which games can it change?

| Game | How | What it can change |
|---|---|---|
| **Valheim** (Steam) | Verified adapter for its registry options | Motion blur, bloom, depth of field, chromatic aberration, sun shafts, camera shake, reduce flashing lights, FPS limit, V-Sync, anti-aliasing, shadows, SSAO, point-light shadows, soft particles, tessellation |
| **Satisfactory** (1.x) | Verified adapter for `GameUserSettings.ini` | Output resolution, render scale, frame rate limit, V-Sync, all quality groups (textures, shadows, GI, reflections, effects, clouds, view distance, foliage…) |
| Every other game | Detected, own page, **manual checklist** | Nothing is written; you get step-by-step advice for the game's own options |

Adapters are only written against real config files and never invent keys. If a game updates its format, the adapter fails closed and falls back to the checklist.

## Build from source

Requires the .NET 10 SDK on Windows.

```powershell
dotnet test
dotnet run --project src/ScallyWaagh.App
dotnet publish src/ScallyWaagh.App -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
```

`tools/ScallyWaagh.Cli` (`scallywaagh-scan`) prints a read-only report of what the app sees on a PC.

## Where things are kept

`%LOCALAPPDATA%\ScallyWaagh\`: `state.json` (your choices), `history.json`, `backups\` (one folder per change) and `logs\` (user name redacted).

## Docs

- [Architecture](docs/architecture.md)
- [Implementation checklist](docs/checklist.md)

## License

[MIT](LICENSE)
