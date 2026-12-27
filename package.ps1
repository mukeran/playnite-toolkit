param(
    [string]$PlayniteDir = '',
    [string]$OutputDir = ''
)

$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot 'dist'
}
if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null
}

function Read-YamlValue([string]$filePath, [string]$key) {
    $line = Get-Content -Path $filePath | Where-Object { $_ -match "^\s*${key}\s*:\s*(.+)$" } | Select-Object -First 1
    if (-not $line) { throw "Key '$key' not found in $filePath" }
    return ($line -replace "^\s*${key}\s*:\s*", '').Trim().Trim('"').Trim("'")
}

function New-CleanZip([string]$zipPath, [hashtable]$fileMap) {
    if (Test-Path $zipPath) { Remove-Item -Path $zipPath -Force }
    $fs = [System.IO.File]::Create($zipPath)
    try {
        $archive = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            foreach ($entryName in ($fileMap.Keys | Sort-Object)) {
                $srcPath = $fileMap[$entryName]
                $normalizedName = $entryName -replace '\\', '/'
                [void][System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                    $archive,
                    $srcPath,
                    $normalizedName,
                    [System.IO.Compression.CompressionLevel]::Optimal
                )
            }
        }
        finally {
            $archive.Dispose()
        }
    }
    finally {
        $fs.Dispose()
    }
}

# 1. Build PlayniteToolkit (-NoDeploy)
Write-Host "=== 1. Building PlayniteToolkit ===" -ForegroundColor Cyan
$buildArgs = @{ NoDeploy = $true }
if (-not [string]::IsNullOrWhiteSpace($PlayniteDir)) { $buildArgs['PlayniteDir'] = $PlayniteDir }
& (Join-Path $repoRoot 'plugins\PlayniteToolkit\build.ps1') @buildArgs

$pluginSrc   = Join-Path $repoRoot 'plugins\PlayniteToolkit'
$pluginVer   = Read-YamlValue (Join-Path $pluginSrc 'extension.yaml') 'Version'
$pextPath    = Join-Path $OutputDir ("PlayniteToolkit_v{0}.pext" -f $pluginVer)

$pextFiles = @{
    'extension.yaml'      = (Join-Path $pluginSrc 'extension.yaml')
    'PlayniteToolkit.dll' = (Join-Path $pluginSrc 'bin\PlayniteToolkit.dll')
    '0Harmony.dll'        = (Join-Path $pluginSrc 'lib\0Harmony.dll')
}
New-CleanZip -zipPath $pextPath -fileMap $pextFiles
Write-Host "Packaged plugin: $pextPath" -ForegroundColor Green

# 2. Package Harmony Enhanced Theme (.pthm)
Write-Host "=== 2. Packaging Harmony Enhanced Theme ===" -ForegroundColor Cyan
$themeDirName = 'Harmony_Custom_a8c4e219-7b3d-4f6a-9c12-6e5f8a2d4b01'
$themeSrc     = Join-Path $repoRoot ("themes\" + $themeDirName)
$themeVer     = Read-YamlValue (Join-Path $themeSrc 'theme.yaml') 'Version'
$pthmPath     = Join-Path $OutputDir ("Harmony_Enhanced_v{0}.pthm" -f $themeVer)

$pthmFiles = @{}
$rootPrefixLen = $themeSrc.TrimEnd('\').Length + 1
Get-ChildItem -Path $themeSrc -Recurse -File | Where-Object {
    $_.Name -notin @('Thumbs.db', '.DS_Store') -and $_.Extension -notin @('.bak', '.orig', '.tmp')
} | ForEach-Object {
    $rel = $_.FullName.Substring($rootPrefixLen)
    $pthmFiles[$rel] = $_.FullName
}
New-CleanZip -zipPath $pthmPath -fileMap $pthmFiles
Write-Host "Packaged theme:  $pthmPath ($($pthmFiles.Count) files)" -ForegroundColor Green

# 3. Generate SHA256 checksums
$checksumFile = Join-Path $OutputDir 'SHA256SUMS.txt'
$sumLines = @()
foreach ($pkg in @($pextPath, $pthmPath)) {
    $h = (Get-FileHash -Path $pkg -Algorithm SHA256).Hash.ToLowerInvariant()
    $sumLines += ("{0}  {1}" -f $h, (Split-Path $pkg -Leaf))
}
[System.IO.File]::WriteAllText($checksumFile, ($sumLines -join "`n") + "`n", (New-Object System.Text.UTF8Encoding($false)))

Write-Host "`nRelease artifacts ready in $OutputDir`:" -ForegroundColor Green
Get-ChildItem -Path $OutputDir | Format-Table Name, Length, LastWriteTime -AutoSize
