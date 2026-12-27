# Changelog

All notable changes to **Playnite Toolkit** and **Harmony Enhanced** are documented in this file.

## [2.1.0] - 2026-12-27

### Added
- **PS5 Full Cloud & LAN Control (Module 8)**:
  - Zero-login PSN OAuth session reuse (DPAPI-protected) with optional manual NPSSO override.
  - Native Playnite Install / Uninstall / Play action takeover for PS5 & PS4 console games (suppressing the built-in PSNLibrary unsupported-install popup).
  - Official PlayStation App `cloudAssistedNavigation` V2 integration: console SSD + M.2 capacity reporting, installed games & install size sync, cloud remote uninstall (`storageManagement`/`delete`), cloud "Play on Console" (`launchTitle`), and cloud wake/rest mode (`enterWorkingMode`/`enterRestMode`).
  - LAN UDP 9302 DDP console discovery, wake packet fallback, and Chiaki-ng / PS Remote Play launcher with playtime tracking.
- **Playnite-Native Unified UI (`ToolkitUi`)**:
  - Dynamic binding to Playnite theme resources (`TextBrush`, `TextBrushDarker`, `GlyphBrush`, `PositiveRatingBrush`, `MixedRatingBrush`, `NegativeRatingBrush`, `WindowBackgroundBrush`/`WindowBackgourndBrush`) with automatic Dark/Light surface adaptation and native Playnite `Button`/`TabControl`/`CheckBox`/`ComboBox`/`TextBox` templates.
  - Reorganized `ToolkitSettingsView` into a compact 4-tab layout (`显示与库整理` / `跨平台与排序` / `成就与通关` / `PS5 控制`).
  - Redesigned `Ps5ManagerView`, `MergeManagerView`, `BeatenAuditView` / `BeatenAuditWindow`, and `EditMultilingualNameDialog` for compact density, native Playnite window chrome, and theme consistency.
- **Open-Source Packaging & Developer Tooling**:
  - Added `package.ps1` to generate official redistributable `.pext` and `.pthm` archives plus `SHA256SUMS.txt`.
  - Added `scripts/restore-deps.ps1` to automatically fetch and SHA256-verify `Lib.Harmony 2.2.2` from NuGet.
  - Made `build.ps1`, `deploy.ps1`, and `verify.ps1` portable with `-PlayniteDir`, `-PlayniteDataDir`, and `-SkipLive` options.
  - Added `LICENSE` (MIT), `CONTRIBUTING.md`, `CHANGELOG.md`, `.gitignore`, and `.gitattributes`.

### Changed
- Renamed runtime Harmony IDs to the clean `io.playnitetoolkit.*` namespace.
- Generalized hidden giveaway category filtering to recognize both Chinese (`喜加一`) and English (`Freebies`, `Giveaway`, `Giveaways`) category names.
- Removed retired legacy standalone plugin folders (`AutoBeatenTracker`, `MultilingualNames`, `PsnTrophyStrictMatch`) now fully consolidated inside `PlayniteToolkit`.

## [2.0.0] - 2026-12-26

### Added
- Consolidated all custom Playnite enhancements into unified `PlayniteToolkit`:
  - Multilingual Names, English primary normalization & `m` global search.
  - Cross-Platform Merge Manager with multi-dimensional token matcher and DuplicateHider live bridge.
  - PSN Trophy Strict `npTitleId` Match.
  - WinCondition & CoreProgression Auto Beaten Tracker + Emerald Beaten Badge + Audit Window.
  - Custom CompletionStatus Group Ordering without renaming statuses.
  - TrueGaming request throttling, 429 retry backoff, cooldown extension, and scope optimization.
  - Demo / Bonus auto-exclusion, same-platform SKU/Region CopyDiff badges, group-aware PS+ badges, same-platform icon clustering, and double-click launch guard.
- Harmony Enhanced theme updates (PS5/PS4/Xbox platform badges, official PS+ vector icon, achievement summary bar enhancements, multilingual title controls, 4K WPF performance optimization).
