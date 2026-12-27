param(
    [string]$TargetDir = (Join-Path (Split-Path -Parent $PSScriptRoot) 'plugins\PlayniteToolkit\lib')
)

$ErrorActionPreference = 'Stop'

$harmonyVersion = '2.2.2'
$expectedSha256 = '6928F117D52C0683C44683C0656CD5A345D21AA45720B11C64DC72A35771CAC5'
$dllPath        = Join-Path $TargetDir '0Harmony.dll'

if (Test-Path $dllPath) {
    $actual = (Get-FileHash -Path $dllPath -Algorithm SHA256).Hash
    if ($actual -eq $expectedSha256) {
        Write-Host "0Harmony.dll ($harmonyVersion) already present and verified."
        exit 0
    }
    Write-Warning "Existing 0Harmony.dll SHA256 mismatch ($actual); re-downloading..."
}

if (-not (Test-Path $TargetDir)) {
    New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12

$nupkgUrl = "https://www.nuget.org/api/v2/package/Lib.Harmony/$harmonyVersion"
$tmpPkg   = Join-Path $env:TEMP ("Lib.Harmony.$harmonyVersion." + [Guid]::NewGuid().ToString('N') + '.nupkg')

try {
    Write-Host "Downloading Lib.Harmony $harmonyVersion from NuGet..."
    Invoke-WebRequest -Uri $nupkgUrl -OutFile $tmpPkg -UseBasicParsing

    $zip = [System.IO.Compression.ZipFile]::OpenRead($tmpPkg)
    try {
        $entry = $zip.GetEntry('lib/net45/0Harmony.dll')
        if ($null -eq $entry) {
            throw "Entry 'lib/net45/0Harmony.dll' not found inside Lib.Harmony $harmonyVersion package."
        }
        [System.IO.Compression.ZipFileExtensions]::ExtractToFile($entry, $dllPath, $true)
    }
    finally {
        $zip.Dispose()
    }

    $hash = (Get-FileHash -Path $dllPath -Algorithm SHA256).Hash
    if ($hash -ne $expectedSha256) {
        Remove-Item -Path $dllPath -Force -ErrorAction SilentlyContinue
        throw "SHA256 verification failed for 0Harmony.dll. Expected: $expectedSha256, Actual: $hash"
    }

    Write-Host "Restored & verified: $dllPath" -ForegroundColor Green
}
finally {
    if (Test-Path $tmpPkg) {
        Remove-Item -Path $tmpPkg -Force -ErrorAction SilentlyContinue
    }
}
