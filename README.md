# Playnite Toolkit & Harmony Enhanced

[![Playnite](https://img.shields.io/badge/Playnite-10.x%20Desktop-2f6fe4)](https://playnite.link/)
[![Target](https://img.shields.io/badge/.NET%20Framework-4.6.2-512bd4)](https://dotnet.microsoft.com/)
[![Build](https://img.shields.io/badge/Build-MSBuild%20%2B%20NuGet%20CPM-0e7490)](PlayniteToolkit.sln)
[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

**English** | [简体中文](README.zh-CN.md)

An open-source enhancement suite for **Playnite 10 Desktop**, built with modern **.NET SDK-style projects, NuGet Central Package Management, xUnit + WPF STA automated tests, official Playnite `Toolbox.exe` packaging, and GitHub Actions CI/CD**:

1. **`PlayniteToolkit`**: A modular native C# GenericPlugin with 8 independently toggleable modules, full UI localization across all 38 Playnite-supported languages, native Playnite theme adaptation, and virtualized WPF UI;
2. **`Harmony Enhanced`**: An enhanced desktop theme derived from [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony), featuring localized bilingual titles, refined PlayStation/Xbox platform badges, group-shared PS+ icons, enriched achievement summaries, and 4K WPF rendering optimizations.

> Both add-ons can be installed independently. Even when using `PlayniteToolkit` alone with Playnite's Default theme or any third-party dark/light theme, every view automatically adapts to the active theme palette.

---

## Screenshots

### Details View (Harmony Enhanced + Platform & PS+ Badges + Achievement Bar)
![Details View](docs/screenshots/en/details-view.png)

### PS5 Remote Control & Storage Management
![PS5 Console & Installs](docs/screenshots/en/ps5-console.png)

### Cross-Platform Merge Manager
![Cross-Platform Merge Manager](docs/screenshots/en/merge-manager.png)

### Global Multilingual Search (`m` Prefix)
![Multilingual Search](docs/screenshots/en/multilingual-search.png)

### Modular Settings (Playnite-Native Theme Adaptation)
![Playnite Toolkit Settings](docs/screenshots/en/settings.png)

---

## Features

### 1. PlayniteToolkit Plugin (8 Independent Modules)

| Module | Highlights |
| :--- | :--- |
| **1. Multilingual Names & Search (All 38 Locales)** | Full UI localization for all 38 Playnite languages; displays English primary title + current-language subtitle on non-English UIs (automatically hidden on English UI); auto-fetches official localized titles from Steam and Wikidata on startup, selection, and library update; optional CJK-to-English primary name normalization for clean sorting and cross-platform matching; `Ctrl+F` global search (`m` prefix) across English titles, localized titles, initials, and custom aliases. |
| **2. Cross-Platform Merge Manager** | Deeply integrated with DuplicateHider; asynchronously discovers cross-platform copies via token and semantic similarity (with built-in sequel, Demo/DLC, and same-platform false-positive guards); virtualized sidebar manager for manual merging, splitting, and dismissal recovery with live updates. |
| **3. PSN Trophy Strict Match** | Disables fuzzy name fallback in PlayniteAchievements and enforces exact `npTitleId` matching, preventing unplayed PS4/PS5 copies from inheriting the wrong trophy list. |
| **4. WinCondition Auto Beaten Tracker & Badge** | Watches PlayniteAchievements cache read-only and automatically marks games as Beaten upon unlocking a `WinCondition` achievement (or all base-game story `Progression` achievements as a fallback) without ever downgrading `Completed`; syncs across merged groups and shows an emerald Beaten badge on the beaten platform. |
| **5. Custom Completion Status Group Ordering** | Reorders "Group by Completion Status" live without renaming any status, remaining fully compatible with third-party achievement and metadata plugins. |
| **6. TrueGaming Request Throttling & Scope Filtering** | Serializes per-host requests to TrueTrophies and TrueSteamAchievements with exponential HTTP 429 retry and host cooldowns, plus optional filters to skip 0-unlocked or 100%-completed games, skip TrueAchievements, and prefer TrueTrophies main stacks (never interferes with Cloudflare checks). |
| **7. Library Hygiene & Platform Icon Enhancements** | Auto-removes demos, trials, and bonus apps and registers Playnite import exclusions; displays SKU / region / OS diff capsules for same-platform duplicates; shares gold PS+ badges across merged groups; clusters same-ecosystem platform icons (PS5/PS4, Xbox); optionally disables accidental double-click game launches on platform icons. |
| **8. PS5 Remote Control & Storage Management** | Reuses the official PlayStation plugin login with zero extra sign-in and takes over Playnite's native Install / Uninstall / Play actions: remote download scheduling, Console + M.2 SSD free-space bars and installed-game sync, cloud remote uninstall, cloud "Play on Console", cloud Wake / Rest Mode, LAN UDP 9302 wakeup fallback, and Chiaki-ng / PS Remote Play launcher with playtime tracking. |

### 2. Harmony Enhanced Desktop Theme

See [CUSTOM_CHANGELOG.md](themes/Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/CUSTOM_CHANGELOG.md) for the full list:

- **PlayStation & Xbox Store Badges**: PS5 `5` / PS4 `4` / PS `PC`; Xbox `XPA` / `X|S` / `One` / `360` / `PC`.
- **Official PlayStation Plus Vector Badges**: Shown across Details list, Grid covers, and Overview headers with cross-group sharing.
- **Details View Achievement Bar**: Universal completion percentage, PSN Platinum/Gold/Silver/Bronze counts, Steam 100% Perfect Game ribbon & 4-tier rarity breakdown, Xbox Gamerscore & Mythic badge, and WinCondition Beaten badge — all fully localized.
- **Bilingual Title Integration & Fallback** plus **4K WPF rendering optimizations**.

---

## Installation

### End Users (Recommended)

Download from [Releases](../../releases) or build locally with `dotnet build -c Release -p:PackAddons=true`:
- `PlayniteToolkit_v<version>.pext`
- `Harmony_Enhanced_v<version>.pthm` *(optional)*

Double-click or drag and drop into Playnite, confirm installation, and restart Playnite.

### Building, Testing, Packaging & Local Deployment

**Prerequisites**: [.NET 8.0+ SDK](https://dotnet.microsoft.com/download) (`winget install -e --id Microsoft.DotNet.SDK.8`). Neither Visual Studio nor a local Playnite installation is required to build, test, or package.

```powershell
# 1. Restore NuGet packages and build (pulls PlayniteSDK 6.20.0, Lib.Harmony 2.2.2, and net462 reference assemblies)
dotnet build -c Release

# 2. Run xUnit + WPF STA automated tests (x86 net462)
dotnet test -c Release
# Offline unit tests only (CI mode, no local Playnite installation/session required)
dotnet test -c Release --filter "Category!=Live"

# 3. Package .pext plugin, .pthm theme, and SHA256SUMS.txt into dist/
#    Uses official Playnite Toolbox.exe pack when installed locally, falling back to MSBuild ZipDirectory in CI
dotnet build -c Release -p:PackAddons=true

# 4. Deploy locally into Playnite (close Playnite before deploying the plugin)
dotnet build -c Release -p:DeployToPlaynite=true
# Deploy theme only (safe while Playnite is running)
dotnet build -c Release -p:DeployToPlaynite=true -p:DeployPlugin=false
# Deploy plugin only
dotnet build -c Release -p:DeployToPlaynite=true -p:DeployTheme=false
```

> For portable Playnite installations, pass `-p:PlayniteDataDir=<data-dir>` and `-p:PlayniteInstallDir=<install-dir>`.

---

## Repository Layout

```text
.
├── PlayniteToolkit.sln               # Standard .NET solution
├── Directory.Build.props             # Shared version, deterministic build & /warnaserror
├── Directory.Build.targets           # Wires Playnite pack & local deploy MSBuild targets
├── Directory.Packages.props          # NuGet Central Package Management (CPM)
├── global.json                       # .NET SDK policy (8.0+)
├── build/
│   └── PlayniteAddons.targets        # MSBuild Pack (.pext/.pthm + Toolbox.exe) & DeployLocal targets
├── .github/workflows/
│   ├── ci.yml                        # GitHub Actions CI (build + xUnit STA tests + artifacts)
│   └── release.yml                   # GitHub Actions CD (tag-driven v* GitHub Releases)
├── plugins/
│   └── PlayniteToolkit/
│       ├── PlayniteToolkit.csproj    # SDK-style net462 WPF project
│       ├── extension.yaml            # Playnite extension manifest
│       ├── Localization/             # All 38 Playnite UI locale dictionaries (*.xaml)
│       ├── Ui/                       # Cached Playnite theme palette & virtualized controls (ToolkitUi)
│       ├── Modules/                  # 8 decoupled feature modules
│       └── PlayniteToolkitPlugin.cs  # Plugin entry point
├── tests/
│   └── PlayniteToolkit.Tests/        # xUnit + Xunit.StaFact (x86 net462) test suite
└── themes/
    └── Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01/
        ├── theme.yaml
        ├── CUSTOM_CHANGELOG.md
        └── Constants.xaml, DerivedStyles/, Views/, ...
```

---

## Privacy & Security

- **Zero Plaintext Secrets**: Optional manual NPSSO tokens and LAN wake credentials are encrypted with Windows **DPAPI (`DataProtectionScope.CurrentUser`)** and stored locally in `ps5_secrets.dat` inside the plugin's extension data directory — never written to `config.json` or logs.
- **Official Session Reuse**: The PS5 control module reuses the official Playnite `PlayStationLibrary` session read-only with no third-party relay servers; all PSN calls go directly to Sony's official endpoints.
- **Non-Destructive Runtime Hooks**: Enhancements to DuplicateHider, PlayniteAchievements, and PSNLibrary operate strictly via in-memory Harmony patches and are completely reverted when disabled or uninstalled.

## Optional Companion Plugins

- [DuplicateHider](https://github.com/felixkmh/DuplicateHider)
- [PlayniteAchievements](https://github.com/eFMann/playnite-achievements)
- [Playnite PlayStation Library](https://github.com/JosefNemec/PlayniteExtensions)

## Contributing & License

- See [CONTRIBUTING.md](CONTRIBUTING.md) for guidelines and [CHANGELOG.md](CHANGELOG.md) for release history.
- Licensed under the [MIT License](LICENSE). The desktop theme is derived from [darklinkpower/Harmony](https://github.com/darklinkpower/Harmony) (MIT).
