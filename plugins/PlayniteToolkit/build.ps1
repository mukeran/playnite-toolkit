param(
    [string]$PlayniteDir = '',
    [string]$PlayniteDataDir = '',
    [switch]$NoDeploy,
    [switch]$CleanLegacy
)

$ErrorActionPreference = 'Stop'

function Resolve-PlayniteInstallDir([string]$explicit) {
    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($explicit)) { $candidates += $explicit }
    if (-not [string]::IsNullOrWhiteSpace($env:PLAYNITE_DIR)) { $candidates += $env:PLAYNITE_DIR }
    $candidates += (Join-Path $env:LOCALAPPDATA 'Playnite')
    $candidates += (Join-Path $env:ProgramFiles 'Playnite')
    if (${env:ProgramFiles(x86)}) { $candidates += (Join-Path ${env:ProgramFiles(x86)} 'Playnite') }

    foreach ($dir in $candidates) {
        if (-not [string]::IsNullOrWhiteSpace($dir) -and (Test-Path (Join-Path $dir 'Playnite.SDK.dll'))) {
            return $dir
        }
    }
    throw "Unable to locate Playnite installation containing Playnite.SDK.dll. Pass -PlayniteDir <path> or set PLAYNITE_DIR."
}

$srcDir      = $PSScriptRoot
$repoRoot    = Split-Path -Parent (Split-Path -Parent $srcDir)
$libDir      = Join-Path $srcDir 'lib'
$outDir      = Join-Path $srcDir 'bin'
$resolvedPn  = Resolve-PlayniteInstallDir $PlayniteDir

if ([string]::IsNullOrWhiteSpace($PlayniteDataDir)) {
    if (Test-Path (Join-Path $resolvedPn 'Extensions')) {
        # Portable Playnite check (config.json or library inside install dir)
        if (Test-Path (Join-Path $resolvedPn 'config.json')) {
            $PlayniteDataDir = $resolvedPn
        }
    }
    if ([string]::IsNullOrWhiteSpace($PlayniteDataDir)) {
        $PlayniteDataDir = Join-Path $env:APPDATA 'Playnite'
    }
}

$extRoot     = Join-Path $PlayniteDataDir 'Extensions'
$extDataRoot = Join-Path $PlayniteDataDir 'ExtensionsData'
$deployDir   = Join-Path $extRoot 'PlayniteToolkit'
$fxDir       = 'C:\Windows\Microsoft.NET\Framework\v4.0.30319'
$csc         = Join-Path $fxDir 'csc.exe'
$wpfDir      = Join-Path $fxDir 'WPF'
$harmonyDll  = Join-Path $libDir '0Harmony.dll'

if (-not (Test-Path $csc)) {
    throw "Missing .NET Framework 4.x compiler at $csc"
}

if (-not (Test-Path $harmonyDll)) {
    $restoreScript = Join-Path $repoRoot 'scripts\restore-deps.ps1'
    if (Test-Path $restoreScript) {
        & $restoreScript -TargetDir $libDir
    } else {
        throw "Missing dependency: $harmonyDll (Lib.Harmony 2.2.2 net45)"
    }
}

if (-not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$dllOut = Join-Path $outDir 'PlayniteToolkit.dll'
$sources = @(
    (Join-Path $srcDir 'AssemblyInfo.cs'),
    (Join-Path $srcDir 'Ui\PlayniteThemeHelper.cs'),
    (Join-Path $srcDir 'ToolkitSettings.cs'),
    (Join-Path $srcDir 'ToolkitSettingsView.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\MultilingualModels.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\NameStore.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\BilingualNameFetcher.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\MultilingualSearchContext.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\MultilingualTitleControl.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\MultilingualSubtitleControl.cs'),
    (Join-Path $srcDir 'Modules\Multilingual\EditMultilingualNameDialog.cs'),
    (Join-Path $srcDir 'Modules\Merge\MergeStateStore.cs'),
    (Join-Path $srcDir 'Modules\Merge\DuplicateHiderBridge.cs'),
    (Join-Path $srcDir 'Modules\Merge\MergeMatcher.cs'),
    (Join-Path $srcDir 'Modules\Merge\MergeManagerView.cs'),
    (Join-Path $srcDir 'Modules\PsnStrictMatch\PsnTrophyStrictMatchPatcher.cs'),
    (Join-Path $srcDir 'Modules\TrueGamingThrottle\TrueGamingThrottlePatcher.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\BeatenModels.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\BeatenStateStore.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\SqliteWinConditionReader.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\DuplicateHiderReader.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\AutoBeatenEngine.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\BeatenBadgeControl.cs'),
    (Join-Path $srcDir 'Modules\BeatenTracker\BeatenAuditWindow.cs'),
    (Join-Path $srcDir 'Modules\StatusOrder\CompletionStatusOrderPatcher.cs'),
    (Join-Path $srcDir 'Modules\DemoCleaner\DemoExclusionEngine.cs'),
    (Join-Path $srcDir 'Modules\CopyDiff\CopyDiffService.cs'),
    (Join-Path $srcDir 'Modules\CopyDiff\CopyDiffBadgeControl.cs'),
    (Join-Path $srcDir 'Modules\PsPlusGroup\PsPlusGroupService.cs'),
    (Join-Path $srcDir 'Modules\PsPlusGroup\PsPlusBadgeControl.cs'),
    (Join-Path $srcDir 'Modules\DuplicateHiderOrder\DuplicateHiderIconOrderPatcher.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\Ps5Models.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\PsnAuthProvider.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\Ps5CloudClient.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\Ps5LanClient.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\PsnLibraryInstallPatcher.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\Ps5GameController.cs'),
    (Join-Path $srcDir 'Modules\Ps5Control\Ps5ManagerView.cs'),
    (Join-Path $srcDir 'PlayniteToolkitPlugin.cs')
)

$refs = @(
    (Join-Path $resolvedPn 'Playnite.SDK.dll'),
    (Join-Path $resolvedPn 'Newtonsoft.Json.dll'),
    $harmonyDll,
    (Join-Path $fxDir 'System.dll'),
    (Join-Path $fxDir 'System.Core.dll'),
    (Join-Path $fxDir 'System.Net.Http.dll'),
    (Join-Path $fxDir 'System.Security.dll'),
    (Join-Path $fxDir 'System.Xaml.dll'),
    (Join-Path $wpfDir 'WindowsBase.dll'),
    (Join-Path $wpfDir 'PresentationCore.dll'),
    (Join-Path $wpfDir 'PresentationFramework.dll')
)

$argsList = @(
    '/nologo',
    '/target:library',
    '/platform:anycpu',
    '/optimize+',
    '/utf8output',
    '/codepage:65001',
    '/warn:4',
    "/out:$dllOut"
)
foreach ($r in $refs) { $argsList += "/reference:$r" }
foreach ($s in $sources) { $argsList += $s }

Write-Host "Compiling PlayniteToolkit.dll ($($sources.Count) source files, SDK from $resolvedPn)..."
& $csc @argsList
if ($LASTEXITCODE -ne 0) {
    throw "csc.exe failed with exit code $LASTEXITCODE"
}
Write-Host "Build succeeded: $dllOut" -ForegroundColor Green

if ($NoDeploy) {
    Write-Host "Skipping deploy (-NoDeploy specified)."
    exit 0
}

if (Get-Process Playnite* -ErrorAction SilentlyContinue) {
    throw "Playnite is currently running! Close Playnite before deploying PlayniteToolkit (or use -NoDeploy)."
}

# Deploy PlayniteToolkit extension
if (-not (Test-Path $deployDir)) {
    New-Item -ItemType Directory -Path $deployDir -Force | Out-Null
}
Get-ChildItem -Path $deployDir -File | Where-Object { $_.Name -notin @('PlayniteToolkit.dll', '0Harmony.dll', 'extension.yaml') } | Remove-Item -Force
Copy-Item -Path $dllOut -Destination (Join-Path $deployDir 'PlayniteToolkit.dll') -Force
Copy-Item -Path $harmonyDll -Destination (Join-Path $deployDir '0Harmony.dll') -Force
Copy-Item -Path (Join-Path $srcDir 'extension.yaml') -Destination (Join-Path $deployDir 'extension.yaml') -Force

# Optional lossless migration from legacy standalone plugin data directories (no-op on fresh installs)
$newDataDir = Join-Path $extDataRoot 'a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80'
$migrations = @(
    @{ Src = (Join-Path $extDataRoot 'b7e4c19a-5d28-4f13-9a62-8c3e1f4d7b21\names.json'); Dst = (Join-Path $newDataDir 'names.json') },
    @{ Src = (Join-Path $extDataRoot 'b7e4c19a-5d28-4f13-9a62-8c3e1f4d7b21\merge_state.json'); Dst = (Join-Path $newDataDir 'merge_state.json') },
    @{ Src = (Join-Path $extDataRoot 'c93a7f14-6b2e-4d81-9f50-3e8a1c6d2b74\auto_beaten_state.json'); Dst = (Join-Path $newDataDir 'auto_beaten_state.json') }
)
foreach ($m in $migrations) {
    if ((Test-Path $m.Src) -and (-not (Test-Path $m.Dst))) {
        if (-not (Test-Path $newDataDir)) { New-Item -ItemType Directory -Path $newDataDir -Force | Out-Null }
        Copy-Item -Path $m.Src -Destination $m.Dst -Force
        Write-Host "Migrated legacy data: $(Split-Path $m.Dst -Leaf) -> $newDataDir" -ForegroundColor Cyan
    }
}

if ($CleanLegacy) {
    foreach ($legacyName in @('MultilingualNames', 'PsnTrophyStrictMatch', 'AutoBeatenTracker')) {
        $legacyDir = Join-Path $extRoot $legacyName
        if (Test-Path $legacyDir) {
            Remove-Item -Path $legacyDir -Recurse -Force
            Write-Host "Removed legacy plugin folder: $legacyDir" -ForegroundColor Yellow
        }
    }
}

Write-Host "Deployed plugin to: $deployDir" -ForegroundColor Green
Get-ChildItem -Path $deployDir | Format-Table Name, Length, LastWriteTime -AutoSize
