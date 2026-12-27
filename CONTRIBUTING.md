# Contributing to Playnite Toolkit & Harmony Enhanced

**English** | [简体中文](CONTRIBUTING.zh-CN.md)

Thank you for contributing! This repository uses standard .NET SDK tooling (`dotnet` CLI, MSBuild, NuGet Central Package Management, and xUnit).

## Prerequisites

- [.NET 8.0+ SDK](https://dotnet.microsoft.com/download) (`winget install -e --id Microsoft.DotNet.SDK.8`)
- Windows 10/11 (required for WPF `net462` compilation and STA tests)
- Visual Studio, Rider, or VS Code (optional; full workflow works from CLI)

## Coding Conventions

1. **Zero Warnings (`TreatWarningsAsErrors=true`)**: All projects enforce `/warn:4` with warnings treated as errors in `Directory.Build.props`.
2. **Playnite-Native & Virtualized UI**: Use `ToolkitUi` (`Ui/PlayniteThemeHelper.cs`) for theme-adaptive palette caching and `CreateVirtualizedList` for any dynamic list/collection views; avoid blocking the WPF UI thread.
3. **Central Package Management**: Manage all NuGet dependency versions in `Directory.Packages.props`. Keep host-provided dependencies (`PlayniteSDK`, `Newtonsoft.Json`) marked `ExcludeAssets="runtime"` in `PlayniteToolkit.csproj`.
4. **Localization Dictionary Parity**: When adding or changing any `LOCPlayniteToolkit_*` key, update `Localization/en_US.xaml` and all 38 Playnite locale dictionaries so `LocalizationTests` passes.
5. **Preserve Extension & Theme IDs**: Never change `PlayniteToolkit_a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80` or `Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01`.
6. **Security & Privacy**: Never commit personal hostnames, IPs, PSN tokens, cookies, NPSSO values, or local database files. Runtime secrets must use Windows DPAPI (`DataProtectionScope.CurrentUser`).

## Pull Request Checklist

```powershell
# 1. Build Release with zero warnings
dotnet build -c Release

# 2. Run unit & WPF STA tests
dotnet test -c Release --filter "Category!=Live"

# 3. Verify official .pext & .pthm packaging
dotnet build -c Release -p:PackAddons=true
```
