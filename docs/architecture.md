# Architecture

C# / .NET 10, WPF with MVVM (CommunityToolkit.Mvvm). Every Windows dependency sits behind an interface so the logic runs in tests with fakes.

```
scan -> normalise hardware facts -> discover games -> resolve verified adapter -> rules -> preview diff
     -> consent -> running check -> backup -> running re-check -> write -> read back -> record history
                                                                   \-> on any failure: restore backup
```

| Project | Role |
|---|---|
| `ScallyWaagh.Core` | Cleanup policy + allowlist, adaptive advisor + session store, upscaler detection. Models (`SystemSnapshot`, `GameInstallation`, `GameProfile`, `PersonalPreferences`), adapter contract (`IGameAdapter`), `RuleBasedRecommendationEngine`, manual guidance, JSON state store, redacting log |
| `ScallyWaagh.Windows` | Windows gaming checks, Background Apps scan + graceful close + cleanup runner/log, read-only `SessionMonitor`, GPU counters. Read-only probes: WMI + registry (CPU, GPU/VRAM, RAM, OS, power), `QueryDisplayConfig` / `EnumDisplaySettingsEx` / `GetDpiForMonitor` (displays, preferred mode, HDR), process monitor |
| `ScallyWaagh.Discovery` | `IGameDiscoveryProvider` per source (Steam VDF, Epic manifests, GOG, Ubisoft, uninstall registry, Xbox, folder scan, manual) and `DiscoveryService` (isolation + de-duplication) |
| `ScallyWaagh.GameAdapters` | `IniDocument` (byte-preserving editor), `SatisfactoryAdapter`, `ValheimAdapter`, read-only `ConfigLocator` for Unreal/Unity hints |
| `ScallyWaagh.Changes` | `ChangeService` (the only write path), `HistoryRepository`, backup manifests |
| `ScallyWaagh.App` | WPF shell: Games Library, game page (Automatic / Custom tabs, Display & Limits, preferences, backups), System & Displays, History & Restore, Settings (Personal Preferences first), About |
| `ScallyWaagh.Tests` | xUnit: discovery, encoding preservation, fail-closed formats, read-only files, running-game block, injected-failure rollback, byte-exact revert, recommendation rules |
| `tools/ScallyWaagh.Cli` | Read-only diagnostic report |

## Key rules in code

- **Never edit a running game**: `ChangeService` checks before backup and again right before writing; process-check errors count as "running".
- **Never invent settings**: `IniDocument.Set` and the Valheim adapter throw when a key is absent; `ChangeService` refuses ids or values the adapter does not declare.
- **Precedence**: Custom tab choice > per-game exception > Personal Preference > automatic rule.
- **Reference display** is the current Windows desktop mode of the selected monitor, not the native mode. Higher available refresh rates are pointed out, never changed.
- **Budgets are soft**: they steer frame caps and quality levels; RAM is only a warning threshold.

## Adding a game adapter

1. Get a real settings file (or registry export) from the game and add it as a test fixture, scrubbed of personal IDs.
2. Implement `IGameAdapter`: declare each setting with its exact key, valid values and `SettingRole` (set `EffectId` for Personal Preference effects).
3. Validate the format version in `Probe`/`ReadCurrent` and throw `AdapterFormatException` on anything unexpected.
4. Register it in `AdapterRegistry.CreateDefault` and add tests for read, write-only-what-changed, and backup/restore.
