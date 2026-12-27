param(
    [switch]$ThemeOnly,
    [switch]$PluginOnly,
    [switch]$Package,
    [string]$PlayniteDir = '',
    [string]$PlayniteDataDir = ''
)

$ErrorActionPreference = 'Stop'
$repoRoot = $PSScriptRoot

if ($Package) {
    $pkgArgs = @{}
    if (-not [string]::IsNullOrWhiteSpace($PlayniteDir)) { $pkgArgs['PlayniteDir'] = $PlayniteDir }
    & (Join-Path $repoRoot 'package.ps1') @pkgArgs
    exit 0
}

$deployPlugin = (-not $ThemeOnly) -or $PluginOnly
$deployTheme  = (-not $PluginOnly) -or $ThemeOnly

if ([string]::IsNullOrWhiteSpace($PlayniteDataDir)) {
    $PlayniteDataDir = Join-Path $env:APPDATA 'Playnite'
}

if ($deployPlugin) {
    Write-Host "=== Building & Deploying Plugin: PlayniteToolkit ===" -ForegroundColor Cyan
    $buildArgs = @{ PlayniteDataDir = $PlayniteDataDir }
    if (-not [string]::IsNullOrWhiteSpace($PlayniteDir)) { $buildArgs['PlayniteDir'] = $PlayniteDir }
    & (Join-Path $repoRoot 'plugins\PlayniteToolkit\build.ps1') @buildArgs
}

if ($deployTheme) {
    Write-Host "=== Deploying Theme: Harmony Enhanced ===" -ForegroundColor Cyan
    $themeName = 'Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01'
    $themeSrc  = Join-Path $repoRoot ("themes\" + $themeName)
    $themeDst  = Join-Path $PlayniteDataDir ("Themes\Desktop\" + $themeName)

    if (-not (Test-Path $themeSrc)) { throw "Theme source not found: $themeSrc" }
    if (-not (Test-Path $themeDst)) { New-Item -ItemType Directory -Path $themeDst -Force | Out-Null }

    & robocopy $themeSrc $themeDst /MIR /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) {
        throw "robocopy failed with exit code $LASTEXITCODE"
    }
    $count = @(Get-ChildItem $themeDst -Recurse -File).Count
    Write-Host "Theme deployed ($count files) -> $themeDst" -ForegroundColor Green
}

Write-Host "`nDone! Restart Playnite to pick up changes." -ForegroundColor Green
