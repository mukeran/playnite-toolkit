# Contributing to Playnite Toolkit & Harmony Enhanced

Thank you for your interest in contributing! This repository is designed to build cleanly on Windows with zero heavy IDE dependencies.

## Development Prerequisites

- Windows 10 / 11 with built-in .NET Framework 4.x (`C:\Windows\Microsoft.NET\Framework\v4.0.30319\csc.exe`).
- Playnite 10 Desktop installed (provides `Playnite.SDK.dll` and `Newtonsoft.Json.dll` references).
- `Lib.Harmony 2.2.2` (`net45/0Harmony.dll`) is automatically fetched and SHA256-verified by `scripts/restore-deps.ps1` on first build.

## Coding Conventions

1. **C# 5.0 Compatibility**: Because the project compiles directly with the system .NET Framework 4.x `csc.exe` for maximum portability, avoid C# 6+ syntax (`?.`, `$""`, `nameof`, `out var`, expression-bodied members).
2. **Zero Compiler Warnings**: All builds run with `/warn:4`. Pull requests must compile with **0 warnings**.
3. **Playnite-Native Styling**: All plugin UI must use `ToolkitUi` (`Ui/PlayniteThemeHelper.cs`) and Playnite theme `DynamicResource` keys rather than hardcoded RGB backgrounds/button colors, ensuring full compatibility across Playnite Default, Harmony, and third-party Dark/Light themes.
4. **Preserve Extension & Theme IDs**: Never change `PlayniteToolkit_a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80` or `Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01`, so existing users keep their settings and local databases across upgrades.
5. **Security & Privacy**: Never commit personal IP addresses, hostnames, PSN tokens, cookies, NPSSO strings, or local database dumps. Sensitive runtime secrets must always use Windows DPAPI (`DataProtectionScope.CurrentUser`).

## Build, Verify & Package Checklist

Before submitting a PR, please run:

```powershell
# 1. Compile with 0 warnings
.\plugins\PlayniteToolkit\build.ps1 -NoDeploy

# 2. Run verification suites (32-bit x86 STA; use -SkipLive in CI/offline environments)
.\plugins\PlayniteToolkit\verify.ps1

# 3. Verify official .pext / .pthm packaging
.\package.ps1
```
