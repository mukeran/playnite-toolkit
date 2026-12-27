# Changelog

**English** | [简体中文](CHANGELOG.zh-CN.md)

All notable changes to **Playnite Toolkit** and **Harmony Enhanced** are documented in this file.

## [2.1.0] - 2026-12-27

### Added
- **Modern .NET Build, Package Management & CI/CD**:
  - Migrated to standard `PlayniteToolkit.sln`, SDK-style `net462` WPF `.csproj`, `Directory.Build.props`, `Directory.Build.targets`, and NuGet Central Package Management (`Directory.Packages.props` with official `PlayniteSDK 6.20.0`, `Lib.Harmony 2.2.2`, and `Microsoft.NETFramework.ReferenceAssemblies.net462`).
  - Added xUnit (x86 `net462` + WPF STA runner) test project (`tests/PlayniteToolkit.Tests/`) covering all core modules, WPF STA views, virtualization, and optional live Playnite integration tests.
  - Added MSBuild `PackPlayniteAddons` (`-p:PackAddons=true`) using official Playnite `Toolbox.exe pack` (with MSBuild `ZipDirectory` CI fallback) plus `SHA256SUMS.txt` generation, and `DeployLocal` (`-p:DeployToPlaynite=true`).
  - Added GitHub Actions CI (`.github/workflows/ci.yml`) and tag-driven Release CD (`.github/workflows/release.yml`).
- **PS5 Full Cloud & LAN Control (Module 8)**:
  - Zero-login PSN OAuth session reuse with stable Web Apps client DUID (`device_type=WEB APPS` for `initiateDownload` + `cloudAssistedNavigation` V2 compatibility).
  - Native Playnite Install / Uninstall / Play takeover, console SSD + M.2 capacity bars & sync, cloud remote uninstall, cloud "Play on Console", cloud wake/rest mode, LAN UDP 9302 wake fallback, and Chiaki-ng / PS Remote Play launcher.
- **Playnite-Native Virtualized UI (`ToolkitUi`) & Decluttered UX**:
  - Cached Playnite theme palette (`ToolkitThemePalette`) supporting Default, Harmony, and Dark/Light third-party themes.
  - Compact 4-tab `ToolkitSettingsView` with live sidebar visibility toggles (no restart required); fully virtualized (`VirtualizingStackPanel` + `Recycling` + `ScrollUnit.Pixel`), async-loaded `MergeManagerView`, `Ps5ManagerView` (with game icons), and `BeatenAuditView`; grouped Extensions/Game menus and sidebar view instance reuse.
- **Full 38-Locale Internationalization & Dynamic Multilingual Titles**:
  - Complete Playnite `Localization/*.xaml` dictionaries for all 38 Playnite-supported languages (594 keys each, verified by WPF `XamlReader.Parse` unit tests).
  - Bilingual game titles automatically follow Playnite's active language (English primary + current-language subtitle; hidden when Playnite is set to English), with startup background auto-fetch and instant on-demand fetch on game selection.
  - Localized achievement badges and tooltips in `Harmony Enhanced` (including `Perfect Game`, `Mythic`, and `Beaten`).

### Removed
- Removed primitive raw `csc.exe` / custom NuGet zip scripts (`build.ps1`, `verify.ps1`, `deploy.ps1`, `package.ps1`, `scripts/restore-deps.ps1`) and retired legacy plugin folders.

## [2.0.0] - 2026-12-26

### Added
- Consolidated all Playnite enhancement modules into unified `PlayniteToolkit` (Multilingual Names & Search, Cross-Platform Merge Manager, PSN Trophy Strict Match, WinCondition Auto Beaten Tracker & Badge, Custom CompletionStatus Group Ordering, TrueGaming Request Throttling, Demo Exclusion, Copy Diff & Group PS+ Badges, Platform Icon Grouping & Double-Click Guard) alongside `Harmony Enhanced`.
