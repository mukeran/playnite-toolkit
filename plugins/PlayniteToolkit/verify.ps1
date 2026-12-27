param(
    [string]$PlayniteDir = '',
    [string]$PlayniteDataDir = '',
    [switch]$SkipLive
)

$ErrorActionPreference = 'Stop'

# Ensure 32-bit x86 STA PowerShell (Playnite 10 is 32-bit x86 + WPF requires STA)
if ([IntPtr]::Size -ne 4 -or [System.Threading.Thread]::CurrentThread.ApartmentState -ne [System.Threading.ApartmentState]::STA) {
    $ps86 = 'C:\Windows\SysWOW64\WindowsPowerShell\v1.0\powershell.exe'
    $relaunchArgs = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-STA', '-File', $PSCommandPath)
    if (-not [string]::IsNullOrWhiteSpace($PlayniteDir)) { $relaunchArgs += @('-PlayniteDir', $PlayniteDir) }
    if (-not [string]::IsNullOrWhiteSpace($PlayniteDataDir)) { $relaunchArgs += @('-PlayniteDataDir', $PlayniteDataDir) }
    if ($SkipLive) { $relaunchArgs += '-SkipLive' }
    & $ps86 @relaunchArgs
    exit $LASTEXITCODE
}

Add-Type -AssemblyName PresentationCore, PresentationFramework, WindowsBase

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
    throw "Playnite installation not found. Pass -PlayniteDir <path> or set PLAYNITE_DIR."
}

$pluginDir   = $PSScriptRoot
$playniteDir = Resolve-PlayniteInstallDir $PlayniteDir
if ([string]::IsNullOrWhiteSpace($PlayniteDataDir)) {
    $PlayniteDataDir = Join-Path $env:APPDATA 'Playnite'
}
$dllPath     = Join-Path $pluginDir 'bin\PlayniteToolkit.dll'
$harmonyPath = Join-Path $pluginDir 'lib\0Harmony.dll'

if (-not (Test-Path $dllPath)) {
    throw "PlayniteToolkit.dll not found at $dllPath. Run build.ps1 -NoDeploy first."
}

[void][System.Reflection.Assembly]::LoadFrom((Join-Path $playniteDir 'Playnite.SDK.dll'))
[void][System.Reflection.Assembly]::LoadFrom((Join-Path $playniteDir 'Newtonsoft.Json.dll'))
[void][System.Reflection.Assembly]::LoadFrom($harmonyPath)
$asm = [System.Reflection.Assembly]::LoadFrom($dllPath)

function Assert-True($cond, $msg) {
    if (-not $cond) { throw "ASSERTION FAILED: $msg" }
}

# ==============================================================================
# Suite 1: Unified Settings (ISettings BeginEdit / CancelEdit / EndEdit / Verify) + WPF STA Views
# ==============================================================================
$settings = New-Object PlayniteToolkit.ToolkitSettings
Assert-True ($settings.EnableMultilingualDisplay -and $settings.EnableCrossPlatformMerge -and $settings.EnablePsnTrophyStrictMatch -and $settings.EnableAutoBeatenTracker -and $settings.ShowBeatenBadge -and $settings.EnableCustomGroupOrder) "Core module toggles should default to true"

$vm = New-Object PlayniteToolkit.ToolkitSettingsViewModel($null, $settings)
$vm.BeginEdit()
$vm.Settings.EnableMultilingualDisplay = $false
$vm.Settings.EnablePsnTrophyStrictMatch = $false
$vm.Settings.AutoMergeThreshold = 50
$errList = $null
$valid = $vm.VerifySettings([ref]$errList)
Assert-True (-not $valid) "VerifySettings should fail when AutoMergeThreshold=50"
Assert-True ($errList.Count -ge 1) "VerifySettings should report validation errors"

$vm.CancelEdit()
Assert-True ($vm.Settings.EnableMultilingualDisplay -eq $true) "CancelEdit should restore EnableMultilingualDisplay"
Assert-True ($vm.Settings.EnablePsnTrophyStrictMatch -eq $true) "CancelEdit should restore EnablePsnTrophyStrictMatch"
Assert-True ($vm.Settings.AutoMergeThreshold -eq 95) "CancelEdit should restore AutoMergeThreshold"

$vm.BeginEdit()
$vm.Settings.ShowBeatenBadge = $false
$vm.Settings.AutoMergeThreshold = 90
$errList2 = $null
Assert-True ($vm.VerifySettings([ref]$errList2)) "VerifySettings should pass for valid settings"
$vm.EndEdit()
Assert-True ($vm.Settings.ShowBeatenBadge -eq $false -and $vm.Settings.AutoMergeThreshold -eq 90) "EndEdit should retain modified values"

$settingsView = New-Object PlayniteToolkit.ToolkitSettingsView($vm)
Assert-True ($null -ne $settingsView.Content) "ToolkitSettingsView should render content on STA thread"

$mergeView = New-Object PlayniteToolkit.MergeManagerView -ArgumentList @(,$null)
Assert-True ($null -ne $mergeView.Content) "MergeManagerView should render content on STA thread"

$vList = [PlayniteToolkit.ToolkitUi]::CreateVirtualizedList($null)
Assert-True ([System.Windows.Controls.VirtualizingPanel]::GetIsVirtualizing($vList) -eq $true) "CreateVirtualizedList must enable UI virtualization"
Write-Host "[PASS] Suite 1: Unified ToolkitSettings (ISettings edit/cancel/verify/save) & ToolkitSettingsView / MergeManagerView / VirtualizedList WPF STA render"

# ==============================================================================
# Suite 2: Multilingual NameStore & Display Resolution
# ==============================================================================
$tempDir = Join-Path $env:TEMP ('PlayniteToolkit_Verify_' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    $nameStore = New-Object PlayniteToolkit.NameStore($tempDir)
    $g1 = New-Object Playnite.SDK.Models.Game('Cyberpunk 2077')
    $entry = New-Object PlayniteToolkit.GameNameEntry
    $entry.EnName = 'Cyberpunk 2077'
    $entry.ZhName = '赛博朋克 2077'
    [void]$nameStore.UpsertAutoEntry($g1, $entry, $true)
    $pName = $null; $sName = $null; $tip = $null
    $nameStore.ResolveDisplay($g1, [ref]$pName, [ref]$sName, [ref]$tip)
    Assert-True ($pName -eq 'Cyberpunk 2077') "Primary title should be English, got '$pName'"
    Assert-True ($sName -eq '赛博朋克 2077') "Subtitle should be Chinese, got '$sName'"
    Write-Host "[PASS] Suite 2: Multilingual NameStore persistence & EN primary / ZH subtitle resolution"

    # ==============================================================================
    # Suite 3: Cross-Platform Merge Matcher (cross-platform match & same-platform exclusion)
    # ==============================================================================
    $mergeStore = New-Object PlayniteToolkit.MergeStateStore($tempDir)
    Assert-True ($mergeStore.AutoMergeOnLibraryUpdate -eq $true -and $mergeStore.AutoMergeThreshold -eq 95) "MergeStateStore defaults verified"
    $gPs5 = New-Object Playnite.SDK.Models.Game('Cyberpunk 2077')
    $gPs5.SourceId = [Guid]::NewGuid()
    $gPs5.PlatformIds = New-Object 'System.Collections.Generic.List[Guid]'
    $ps5Plat = [Guid]::NewGuid()
    $gPs5.PlatformIds.Add($ps5Plat)

    $gXbox = New-Object Playnite.SDK.Models.Game('Cyberpunk 2077 (Xbox)')
    $gXbox.SourceId = [Guid]::NewGuid()
    $gXbox.PlatformIds = New-Object 'System.Collections.Generic.List[Guid]'
    $xboxPlat = [Guid]::NewGuid()
    $gXbox.PlatformIds.Add($xboxPlat)

    $gPs5Ed = New-Object Playnite.SDK.Models.Game('Cyberpunk 2077: Ultimate Edition')
    $gPs5Ed.SourceId = $gPs5.SourceId
    $gPs5Ed.PlatformIds = New-Object 'System.Collections.Generic.List[Guid]'
    $gPs5Ed.PlatformIds.Add($ps5Plat)

    $allGames = New-Object 'System.Collections.Generic.List[Playnite.SDK.Models.Game]'
    $allGames.Add($gPs5); $allGames.Add($gXbox)
    $emptyGroups = New-Object 'System.Collections.Generic.List[PlayniteToolkit.MergedGroupSnapshot]'
    $emptyIgnored = New-Object 'System.Collections.Generic.HashSet[Guid]'
    $cands = [PlayniteToolkit.MergeMatcher]::FindCandidateGroups($allGames, $nameStore, $mergeStore, $emptyGroups, $emptyIgnored, 75)
    Assert-True ($cands.Count -eq 1 -and $cands[0].BestScore -ge 90) "Cross-platform Cyberpunk 2077 PS5+Xbox should match with high score"

    $samePlatGames = New-Object 'System.Collections.Generic.List[Playnite.SDK.Models.Game]'
    $samePlatGames.Add($gPs5); $samePlatGames.Add($gPs5Ed)
    $sameCands = [PlayniteToolkit.MergeMatcher]::FindCandidateGroups($samePlatGames, $nameStore, $mergeStore, $emptyGroups, $emptyIgnored, 75)
    Assert-True ($sameCands.Count -eq 0) "Same-storefront+same-platform edition variants should NOT be suggested for cross-platform merge"
    Write-Host "[PASS] Suite 3: Cross-Platform MergeMatcher (cross-platform match >=90% & same-platform exclusion)"

    # ==============================================================================
    # Suite 4: PSN Trophy Strict Match Patcher (live against PlayniteAchievements.dll if installed)
    # ==============================================================================
    $paDll = Join-Path $PlayniteDataDir 'Extensions\PlayniteAchievements\PlayniteAchievements.dll'
    if (-not (Test-Path $paDll)) {
        $extSearch = Join-Path $PlayniteDataDir 'Extensions'
        if (Test-Path $extSearch) {
            $found = Get-ChildItem $extSearch -Recurse -Filter 'PlayniteAchievements.dll' -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($found) { $paDll = $found.FullName }
        }
    }
    if ((-not $SkipLive) -and (Test-Path $paDll)) {
        $paAsm = [System.Reflection.Assembly]::LoadFrom($paDll)
        [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::SetEnabled($true)
        $patched = [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::TryPatchAssembly($paAsm)
        Assert-True $patched "PsnTrophyStrictMatchPatcher should patch live PlayniteAchievements.dll"

        $scannerType = $paAsm.GetType('PlayniteAchievements.Providers.PSN.PsnScanner')
        $scanner = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($scannerType)
        $resolveMethod = $scannerType.GetMethod('ResolveByNameAsync', [System.Reflection.BindingFlags]'Instance,NonPublic,Public')
        $parms = $resolveMethod.GetParameters()
        $invokeArgs = New-Object object[] $parms.Length
        for ($i = 0; $i -lt $parms.Length; $i++) {
            if ($parms[$i].ParameterType -eq [string]) { $invokeArgs[$i] = 'Cyberpunk 2077' }
            elseif ($parms[$i].ParameterType -eq [System.Threading.CancellationToken]) { $invokeArgs[$i] = [System.Threading.CancellationToken]::None }
            else { $invokeArgs[$i] = $null }
        }
        $beforeCount = [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::GetBlockedCount()
        $taskObj = $resolveMethod.Invoke($scanner, $invokeArgs)
        $taskObj.Wait()
        Assert-True ($null -eq $taskObj.Result) "When enabled, ResolveByNameAsync must return null Task result"
        Assert-True ([PlayniteToolkit.PsnTrophyStrictMatchPatcher]::GetBlockedCount() -eq ($beforeCount + 1)) "BlockedCount must increment"

        [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::SetEnabled($false)
        Assert-True (-not [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::Enabled) "PsnTrophyStrictMatchPatcher live disable flag verified"
        [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::Unpatch()
        Write-Host "[PASS] Suite 4: PSN Trophy Strict Match Harmony patch verified live against PlayniteAchievements.dll"
    } else {
        Write-Host "[SKIP] Suite 4: PlayniteAchievements.dll not present or -SkipLive enabled"
    }

    # ==============================================================================
    # Suite 5: WinCondition Strict Tag Parser + CoreProgression Classifier + Optional Live SQLite Scan
    # ==============================================================================
    Assert-True ([PlayniteToolkit.SqliteWinConditionReader]::ContainsWinConditionTag('WinCondition')) "WinCondition exact"
    Assert-True ([PlayniteToolkit.SqliteWinConditionReader]::ContainsWinConditionTag('Progression|WinCondition')) "WinCondition pipe-delimited"
    Assert-True ([PlayniteToolkit.SqliteWinConditionReader]::ContainsWinConditionTag('Progression, win_condition')) "WinCondition comma-delimited snake_case"
    Assert-True (-not [PlayniteToolkit.SqliteWinConditionReader]::ContainsWinConditionTag('Progression')) "Progression must NOT match WinCondition"

    Assert-True ([PlayniteToolkit.SqliteWinConditionReader]::IsCoreStoryProgressionAchievement('Singleplayer|Progression|OfflineMode', 'Base')) "Base story Progression must qualify"
    Assert-True ([PlayniteToolkit.SqliteWinConditionReader]::IsCoreStoryProgressionAchievement('Singleplayer|Progression|Stackable|OfflineMode', '')) "Stackable story Progression must qualify"
    Assert-True (-not [PlayniteToolkit.SqliteWinConditionReader]::IsCoreStoryProgressionAchievement('Singleplayer|Progression|Difficulty|Stackable|OfflineMode', 'Base')) "Difficulty Progression must NOT qualify"
    Assert-True (-not [PlayniteToolkit.SqliteWinConditionReader]::IsCoreStoryProgressionAchievement('Singleplayer|Progression|OfflineMode', 'DLC')) "DLC Progression must NOT qualify"
    Assert-True (-not [PlayniteToolkit.SqliteWinConditionReader]::IsCoreStoryProgressionAchievement('Singleplayer|Progression|Missable|OfflineMode', 'Base')) "Missable Progression must NOT qualify"

    $liveDb = [PlayniteToolkit.SqliteWinConditionReader]::ResolveAchievementCachePath((Join-Path $PlayniteDataDir 'ExtensionsData'))
    if ((-not $SkipLive) -and (Test-Path $liveDb)) {
        $scanStrict = [PlayniteToolkit.SqliteWinConditionReader]::ScanDatabase($liveDb, $playniteDir, $false)
        $scan = [PlayniteToolkit.SqliteWinConditionReader]::ScanDatabase($liveDb, $playniteDir, $true)
        Assert-True ($scan.DatabaseFound -and [string]::IsNullOrEmpty($scan.ErrorMessage)) ("Live SQLite scan error: " + $scan.ErrorMessage)
        Assert-True ($scan.GamesWithProgressionFallbackCount -ge 0) "Fallback count must be non-negative"
        Assert-True ($scan.UnlockedHitsByGame.Count -eq ($scanStrict.UnlockedHitsByGame.Count + $scan.GamesWithProgressionFallbackCount)) "Fallback hits must strictly add to WinCondition-only hits"
        Write-Host ("[PASS] Suite 5: WinCondition + CoreProgression tag classifier & live SQLite scan (GamesWithWC={0}, StrictWC={1}, ProgFallback=+{2}, Total={3})" -f $scan.GamesWithWinConditionMetadata, $scanStrict.UnlockedHitsByGame.Count, $scan.GamesWithProgressionFallbackCount, $scan.UnlockedHitsByGame.Count)
    } else {
        Write-Host "[PASS] Suite 5: WinCondition & CoreProgression tag classifier verified (offline mode)"
    }

    # ==============================================================================
    # Suite 6: BeatenBadgeControl Live Toggle + BeatenAuditView / Window STA Render
    # ==============================================================================
    $beatenStore = New-Object PlayniteToolkit.BeatenStateStore($tempDir)
    $engine = New-Object PlayniteToolkit.AutoBeatenEngine($null, $beatenStore)
    $hitGame = New-Object Playnite.SDK.Models.Game('Bloodborne')
    $sibGame = New-Object Playnite.SDK.Models.Game('Bloodborne Xbox')
    $hit = New-Object PlayniteToolkit.WinConditionHit
    $hit.PlayniteGameId = $hitGame.Id
    $hit.DisplayName = 'Yharnam Sunrise'
    $hit.Description = 'You lived through the hunt.'
    $hit.ProviderKey = 'PSN'
    $hit.TagSource = 'Metadata'
    $sibHit = $hit.CloneWithSyncSource($sibGame.Id, $hitGame.Id, 'Bloodborne [PSN]')
    $dict = New-Object 'System.Collections.Generic.Dictionary[Guid,PlayniteToolkit.WinConditionHit]'
    $dict[$hitGame.Id] = $hit
    $dict[$sibGame.Id] = $sibHit
    $setHits = $engine.GetType().GetMethod('SetCachedHitsForTesting', [System.Reflection.BindingFlags]'Instance,NonPublic')
    $setHits.Invoke($engine, [object[]]@($dict.PSObject.BaseObject))

    $script:badgeEnabled = $true
    $badgeToggle = [Func[bool]]{ return $script:badgeEnabled }
    $badge = New-Object PlayniteToolkit.BeatenBadgeControl($engine, $badgeToggle)
    $badge.GameContextChanged($null, $hitGame)
    Assert-True ($badge.Visibility -eq [System.Windows.Visibility]::Visible) "BeatenBadgeControl should be Visible when enabled & direct hit"

    $badge.GameContextChanged($hitGame, $sibGame)
    Assert-True ($badge.Visibility -eq [System.Windows.Visibility]::Collapsed) "BeatenBadgeControl must stay Collapsed on synced non-direct sibling copy"
    $badge.GameContextChanged($sibGame, $hitGame)
    Assert-True ($badge.Visibility -eq [System.Windows.Visibility]::Visible) "BeatenBadgeControl should return Visible on direct hit copy"

    $script:badgeEnabled = $false
    $engine.NotifyVisualChanged()
    $badge.GameContextChanged($hitGame, $hitGame)
    Assert-True ($badge.Visibility -eq [System.Windows.Visibility]::Collapsed) "BeatenBadgeControl should collapse immediately when ShowBeatenBadge=false"

    $auditView = New-Object PlayniteToolkit.BeatenAuditView($null, $beatenStore, $engine, 0, $null)
    Assert-True ($null -ne $auditView.Content) "BeatenAuditView should render content on STA thread"
    $auditWin = New-Object PlayniteToolkit.BeatenAuditWindow($null, $beatenStore, $engine, 3, $null)
    Assert-True ($auditWin.Title -like '*Playnite Toolkit*') "BeatenAuditWindow should construct on STA thread"
    Write-Host "[PASS] Suite 6: BeatenBadgeControl live ON/OFF toggle & BeatenAuditView / BeatenAuditWindow STA render"

    # ==============================================================================
    # Suite 7: CompletionStatusOrderPatcher End-to-End Live WPF ListCollectionView Grouping
    # ==============================================================================
    Assert-True ([PlayniteToolkit.CompletionStatusOrderPatcher]::EnsurePatched()) "CompletionStatusOrderPatcher.EnsurePatched should succeed"

    $csPlaying   = New-Object Playnite.SDK.Models.CompletionStatus('Playing')
    $csBeaten    = New-Object Playnite.SDK.Models.CompletionStatus('Beaten')
    $csCompleted = New-Object Playnite.SDK.Models.CompletionStatus('Completed')
    $csNotPlayed = New-Object Playnite.SDK.Models.CompletionStatus('Not Played')

    $rankMap = New-Object 'System.Collections.Generic.Dictionary[Guid,int]'
    $rankMap[$csBeaten.Id]    = 0
    $rankMap[$csPlaying.Id]   = 1
    $rankMap[$csNotPlayed.Id] = 2
    $rankMap[$csCompleted.Id] = 3
    [PlayniteToolkit.CompletionStatusOrderPatcher]::SetTestRankMap($true, $rankMap)

    $rowTypeName = 'PlayniteToolkitVerifyGameRow'
    if (-not ($rowTypeName -as [type])) {
        Add-Type -ReferencedAssemblies @((Join-Path $playniteDir 'Playnite.SDK.dll')) -TypeDefinition @"
using Playnite.SDK.Models;
public class PlayniteToolkitVerifyGameRow {
    public string Title { get; set; }
    public CompletionStatus CompletionStatus { get; set; }
}
"@
    }
    $items = New-Object System.Collections.ArrayList
    foreach ($pair in @(
        @('G_Done',   $csCompleted),
        @('G_New',    $csNotPlayed),
        @('G_Play',   $csPlaying),
        @('G_Beaten', $csBeaten)
    )) {
        $row = New-Object PlayniteToolkitVerifyGameRow
        $row.Title = $pair[0]
        $row.CompletionStatus = $pair[1]
        [void]$items.Add($row)
    }

    $lcv = New-Object System.Windows.Data.ListCollectionView -ArgumentList (,$items)
    $lcv.SortDescriptions.Add((New-Object System.ComponentModel.SortDescription('CompletionStatus', [System.ComponentModel.ListSortDirection]::Ascending)))
    $lcv.GroupDescriptions.Add((New-Object System.Windows.Data.PropertyGroupDescription('CompletionStatus')))
    $lcv.Refresh()

    $groupOrder = @($lcv.Groups | ForEach-Object { $_.Name.Name })
    Assert-True (($groupOrder -join '|') -eq 'Beaten|Playing|Not Played|Completed') ("Unexpected custom group order: " + ($groupOrder -join ' -> '))

    [PlayniteToolkit.CompletionStatusOrderPatcher]::SetTestRankMap($false, $rankMap)
    $lcv.Refresh()
    $defaultOrder = @($lcv.Groups | ForEach-Object { $_.Name.Name })
    Assert-True (($defaultOrder -join '|') -ne 'Beaten|Playing|Not Played|Completed') "Disabling custom order should revert to alphabetical order"

    [PlayniteToolkit.CompletionStatusOrderPatcher]::SetTestRankMap($true, $rankMap)
    $pA = New-Object Playnite.SDK.Models.Platform('Alpha')
    $pZ = New-Object Playnite.SDK.Models.Platform('Zulu')
    Assert-True ($pA.CompareTo($pZ) -lt 0 -and $pZ.CompareTo($pA) -gt 0) "Platform.CompareTo must remain unaffected"
    [PlayniteToolkit.CompletionStatusOrderPatcher]::Unpatch()
    Write-Host "[PASS] Suite 7: Live WPF ListCollectionView custom CompletionStatus group ordering + live disable + Platform non-interference"

    # ==============================================================================
    # Suite 8: Legacy Data Migration Safety Check
    # ==============================================================================
    $migRoot = Join-Path $tempDir 'ExtData'
    $legMulti = Join-Path $migRoot 'b7e4c19a-5d28-4f13-9a62-8c3e1f4d7b21'
    $legBeat  = Join-Path $migRoot 'c93a7f14-6b2e-4d81-9f50-3e8a1c6d2b74'
    $newDst   = Join-Path $migRoot 'a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80'
    New-Item -ItemType Directory -Path $legMulti, $legBeat, $newDst -Force | Out-Null
    [System.IO.File]::WriteAllText((Join-Path $legMulti 'names.json'), '{"legacy":true}')
    [System.IO.File]::WriteAllText((Join-Path $legBeat 'auto_beaten_state.json'), '{"AutoApplyEnabled":true}')
    [System.IO.File]::WriteAllText((Join-Path $newDst 'merge_state.json'), '{"existing":true}')
    [System.IO.File]::WriteAllText((Join-Path $legMulti 'merge_state.json'), '{"legacy_should_not_overwrite":true}')

    $copyIfMissing = $asm.GetType('PlayniteToolkit.PlayniteToolkitPlugin').GetMethod('CopyIfMissing', [System.Reflection.BindingFlags]'Static,NonPublic')
    $copyIfMissing.Invoke($null, [object[]]@([string](Join-Path $legMulti 'names.json'), [string](Join-Path $newDst 'names.json')))
    $copyIfMissing.Invoke($null, [object[]]@([string](Join-Path $legMulti 'merge_state.json'), [string](Join-Path $newDst 'merge_state.json')))
    $copyIfMissing.Invoke($null, [object[]]@([string](Join-Path $legBeat 'auto_beaten_state.json'), [string](Join-Path $newDst 'auto_beaten_state.json')))

    Assert-True ((Get-Content (Join-Path $newDst 'names.json') -Raw) -eq '{"legacy":true}') "names.json should migrate"
    Assert-True ((Get-Content (Join-Path $newDst 'auto_beaten_state.json') -Raw) -eq '{"AutoApplyEnabled":true}') "auto_beaten_state.json should migrate"
    Assert-True ((Get-Content (Join-Path $newDst 'merge_state.json') -Raw) -eq '{"existing":true}') "Existing target file must NOT be overwritten"
    Write-Host "[PASS] Suite 8: Lossless legacy ExtensionData migration verified"

    # ==============================================================================
    # Suite 9: TrueGamingThrottlePatcher Live Against PlayniteAchievements.dll (if installed)
    # ==============================================================================
    if ((-not $SkipLive) -and (Test-Path $paDll)) {
        $paAsm2 = [System.Reflection.Assembly]::LoadFrom($paDll)
        [PlayniteToolkit.TrueGamingThrottlePatcher]::Configure($true, 1500, 3, 3, $true, $true, $true)
        Assert-True ([PlayniteToolkit.TrueGamingThrottlePatcher]::TryPatchAssembly($paAsm2)) "TrueGamingThrottlePatcher should patch live PlayniteAchievements.dll"

        $tgType = $paAsm2.GetType('PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingMetadataProvider')
        $reqType = $paAsm2.GetType('PlayniteAchievements.Providers.Metadata.MetadataLinkRequest')
        $dataType = $paAsm2.GetType('PlayniteAchievements.Models.Achievements.GameAchievementData')
        $siteType = $paAsm2.GetType('PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingSite')
        $fieldEnum = $paAsm2.GetType('PlayniteAchievements.Providers.Metadata.MetadataField')

        $tgInst = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($tgType)
        $bfAll = [System.Reflection.BindingFlags]'Public,NonPublic,Instance,Static'

        $chalField = $tgType.GetField('_challenged', $bfAll)
        $chalDict = [Activator]::CreateInstance($chalField.FieldType)
        $chalField.SetValue($tgInst, $chalDict)

        $zeroData = [Activator]::CreateInstance($dataType)
        $zeroReq = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($reqType)
        $reqType.GetField('<Data>k__BackingField', $bfAll).SetValue($zeroReq, $zeroData)
        $reqType.GetField('<LinkIsUserSet>k__BackingField', $bfAll).SetValue($zeroReq, $false)

        $resolveM = $tgType.GetMethod('ResolveLinkAsync', $bfAll)
        $rlTask = $resolveM.Invoke($tgInst, [object[]]@($zeroReq, [System.Threading.CancellationToken]::None))
        $rlTask.Wait()
        Assert-True ($null -ne $rlTask.Result -and $rlTask.Result.IsUnavailable -eq $true) "0-unlocked game should return MetadataSourceLink.Unavailable"

        $fetchM = $tgType.GetMethod('FetchAsync', $bfAll)
        $faTask = $fetchM.Invoke($tgInst, [object[]]@($zeroReq, 'ta:Test-Game', [System.Threading.CancellationToken]::None))
        $faTask.Wait()
        $tagsFlag = [Enum]::Parse($fieldEnum, 'Tags')
        Assert-True ($null -ne $faTask.Result -and $faTask.Result.UnavailableFields -eq $tagsFlag) "FetchAsync skip must set UnavailableFields=Tags"

        $siteInst = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($siteType)
        $hostBack = $siteType.GetField('<Host>k__BackingField', $bfAll)
        if ($hostBack) { $hostBack.SetValue($siteInst, 'www.truetrophies.com') }
        $beforeMark = [DateTime]::UtcNow
        $tgType.GetMethod('MarkChallenged', $bfAll).Invoke($tgInst, [object[]]@($siteInst))
        $deltaMin = ($chalDict[$siteInst].ToUniversalTime() - $beforeMark).TotalMinutes
        Assert-True ($deltaMin -ge 2.5 -and $deltaMin -le 3.5) ("Expected ~3 min extended cooldown, got " + $deltaMin)

        $cts = New-Object System.Threading.CancellationTokenSource
        $cts.Cancel()
        $rtTask = $tgType.GetMethod('ReadThroughFetchAsync', $bfAll).Invoke($tgInst, [object[]]@($null, $siteInst, 'https://www.truetrophies.com/game/Test/trophies', $cts.Token))
        Assert-True ($null -ne $rtTask -and $rtTask.IsCanceled) "ReadThroughFetchAsync Prefix must honor CancellationToken"
        $cts.Dispose()

        $ipfType = $paAsm2.GetType('PlayniteAchievements.Common.InPageFetch')
        $ipfMethod = $ipfType.GetMethod('FetchAsync', $bfAll)
        $cts2 = New-Object System.Threading.CancellationTokenSource
        $cts2.Cancel()
        $ipfTask = $ipfMethod.Invoke($null, [object[]]@($null, 'https://www.truetrophies.com/game/Test/trophies', $cts2.Token, 1000, 'text/html'))
        Assert-True ($null -ne $ipfTask) "InPageFetch.FetchAsync Prefix should return a valid Task"
        $cts2.Dispose()

        $taSite = $siteType.GetField('TrueAchievements', $bfAll).GetValue($null)
        $tsaSite = $siteType.GetField('TrueSteamAchievements', $bfAll).GetValue($null)
        $lookupNow = $siteType.GetField('LookupOrder', $bfAll).GetValue($null)
        Assert-True ($lookupNow.Length -eq 2 -and ($lookupNow | Where-Object { $_.Host -eq 'www.trueachievements.com' }).Count -eq 0) "LookupOrder should exclude TrueAchievements"

        $siteOrderRes = $tgType.GetMethod('SiteOrder', $bfAll).Invoke($null, [object[]]@($tsaSite))
        Assert-True ($siteOrderRes.Count -eq 2 -and $siteOrderRes[0].Host -eq 'www.truetrophies.com') "SiteOrder(TSA) should put TrueTrophies first"

        $linksType = $paAsm2.GetType('PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingLinks')
        $xmlSearch = '<Game><Title>Prince of Persia: The Lost Crown</Title><Url>/game/Prince-of-Persia-The-Lost-Crown-v3/trophies</Url><Platform><Name>PS5</Name></Platform></Game><Game><Title>Prince of Persia: The Lost Crown</Title><Url>/game/Prince-of-Persia-The-Lost-Crown/trophies</Url><Platform><Name>PS5</Name></Platform></Game>'
        $parsedSearch = $linksType.GetMethod('ParseSiteSearch', $bfAll).Invoke($null, [object[]]@($xmlSearch))
        Assert-True ($parsedSearch.Count -eq 2 -and $parsedSearch[0].Item1 -eq 'Prince-of-Persia-The-Lost-Crown') "ParseSiteSearch must demote regional -v3 stack"

        $saTask = $tgType.GetMethod('SearchAsync', $bfAll).Invoke($tgInst, [object[]]@($taSite, 'Test', $null, [System.Threading.CancellationToken]::None))
        $saTask.Wait()
        Assert-True ($saTask.Result.Count -eq 0) "SearchAsync(TrueAchievements) should short-circuit cleanly"

        [PlayniteToolkit.TrueGamingThrottlePatcher]::Configure($false, 1500, 3, 3, $true, $false, $true, $true)
        $lookupRestored = $siteType.GetField('LookupOrder', $bfAll).GetValue($null)
        Assert-True ($lookupRestored.Length -eq 3) "Disabling patch should restore 3-site LookupOrder"
        [PlayniteToolkit.TrueGamingThrottlePatcher]::Unpatch()
        Write-Host ("[PASS] Suite 9: TrueGamingThrottlePatcher verified live (cooldown={0:0.00}m, live toggle)" -f $deltaMin)
    } else {
        Write-Host "[SKIP] Suite 9: PlayniteAchievements.dll not present or -SkipLive enabled"
    }

    # ==============================================================================
    # Suite 10: DemoExclusionEngine & CopyDiffService / Group PsPlusBadgeControl
    # ==============================================================================
    $rOut = $null
    Assert-True ([PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent('FINAL FANTASY XVI DEMO', 'PPSA13804_00', [ref]$rOut)) "FF16 Demo must match"
    Assert-True ([PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent('Horizon Forbidden West Digital Deluxe Content', 'PPSA03780_00', [ref]$rOut)) "Digital Deluxe Content must match"
    Assert-True ([PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent('Wo Long: Fallen Dynasty Complete Edition Demo', '946B6A6E.WoLongFallenDynastyFinalDemo_dkffhzhmh6pmy', [ref]$rOut)) "Wo Long Demo must match"
    Assert-True (-not [PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent("Demon's Souls", 'PPSA01340_00', [ref]$rOut)) "Demon's Souls must NOT match"
    Assert-True (-not [PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent('The Outlast Trials', 'PPSA19187_00', [ref]$rOut)) "The Outlast Trials must NOT match"
    Assert-True (-not [PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent('SpellForce 2 - Demons of the Past', '245050', [ref]$rOut)) "Demons of the Past must NOT match"

    $mHfw = [PlayniteToolkit.CopyDiffService]::ParsePsnPatchHtml('PPSA17903', '<h1>Horizon Forbidden West</h1><span>EP9000-PPSA17903_00-HFWCE00000000000</span>')
    Assert-True ($mHfw.RegionCode -eq 'EU' -and $mHfw.EditionLabel -like '*完整版*') "PPSA17903 should parse as EU Complete Edition"
    $mDemo = [PlayniteToolkit.CopyDiffService]::ParsePsnPatchHtml('PPSA10234', '<h1>[DEMO] Star Wars</h1><span>HP1082-PPSA10234_00-CHALUPA000000000</span>')
    Assert-True ($mDemo.RegionCode -eq 'AS' -and $mDemo.IsDemo -eq $true) "PPSA10234 should parse as AS [DEMO]"
    $mDemonsSouls = [PlayniteToolkit.CopyDiffService]::ParsePsnPatchHtml('PPSA01340', '<h1>Demon''s Souls</h1><span>EP9000-PPSA01340_00-DEMONSSOULS00000</span>')
    Assert-True ($mDemonsSouls.IsDemo -eq $false) "Demon's Souls H1 must NOT trigger IsDemo false positive"

    if (-not $SkipLive) {
        $mSteamMac = [PlayniteToolkit.CopyDiffService]::FetchSteamSkuMetaAsync('12240').GetAwaiter().GetResult()
        Assert-True ($mSteamMac.OsLabel -like '*macOS*') "Steam 12240 should resolve as legacy macOS AppID"
    }

    $cdSvc = New-Object PlayniteToolkit.CopyDiffService($null, $tempDir)
    $cdSvc.GetType().GetMethod('SetCachedMetaForTesting', [System.Reflection.BindingFlags]'Instance,NonPublic').Invoke($cdSvc, [object[]]@('PSN:PPSA10234', $mDemo))
    $stealthDemo = New-Object Playnite.SDK.Models.Game("Star Wars: Tales from the Galaxy's Edge - Enhanced Edition")
    $stealthDemo.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'
    $stealthDemo.GameId = 'PPSA10234_00'
    $stealthReason = $null
    Assert-True (-not [PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent($stealthDemo, [ref]$stealthReason)) "Title-only check does not match stealth demo"
    Assert-True ([PlayniteToolkit.DemoExclusionEngine]::IsDemoOrBonusContent($stealthDemo, $cdSvc, [ref]$stealthReason)) "CopyDiffService-backed check MUST match stealth demo"

    $cdCtrl = New-Object PlayniteToolkit.CopyDiffBadgeControl($cdSvc, [Func[bool]]{ $true })
    $cdCtrl.GameContextChanged($null, $hitGame)
    Assert-True ($cdCtrl.Visibility -eq [System.Windows.Visibility]::Collapsed) "CopyDiffBadgeControl should stay Collapsed when no duplicates"

    $psSvc = New-Object PlayniteToolkit.PsPlusGroupService -ArgumentList @(,$null)
    $steamPrimary = New-Object Playnite.SDK.Models.Game('Test Steam Primary')
    $psDict = New-Object 'System.Collections.Generic.Dictionary[Guid,PlayniteToolkit.PsPlusBadgeInfo]'
    $psInfo = New-Object PlayniteToolkit.PsPlusBadgeInfo
    $psInfo.IsDirectPsPlus = $false
    $psInfo.HasGroupPsPlus = $true
    $psInfo.TooltipText = 'PlayStation Plus'
    $psDict[$steamPrimary.Id] = $psInfo
    $psSvc.GetType().GetMethod('SetCacheForTesting', [System.Reflection.BindingFlags]'Instance,NonPublic').Invoke($psSvc, [object[]]@($psDict.PSObject.BaseObject))

    $script:groupPsOn = $true
    $psCtrl = New-Object PlayniteToolkit.PsPlusBadgeControl($psSvc, [PlayniteToolkit.PsPlusBadgeMode]::OverviewHeader, [Func[bool]]{ return $script:groupPsOn })
    $psCtrl.GameContextChanged($null, $steamPrimary)
    Assert-True ($psCtrl.Visibility -eq [System.Windows.Visibility]::Visible) "PsPlusBadgeControl should be Visible when merged group has PS+ copy"
    $script:groupPsOn = $false
    $psCtrl.GameContextChanged($steamPrimary, $steamPrimary)
    Assert-True ($psCtrl.Visibility -eq [System.Windows.Visibility]::Collapsed) "PsPlusBadgeControl should collapse when toggle is OFF"

    Write-Host "[PASS] Suite 10: DemoExclusionEngine, CopyDiffBadgeControl & Group PsPlusBadgeControl verified"

    # ==============================================================================
    # Suite 11: DuplicateHiderIconOrderPatcher (same-platform clustering + double-click guard)
    # ==============================================================================
    $gPs5 = New-Object Playnite.SDK.Models.Game('Test PS5'); $gPs5.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'; $gPs5.GameId = 'PPSA00001_00'
    $gPs4 = New-Object Playnite.SDK.Models.Game('Test PS4'); $gPs4.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'; $gPs4.GameId = 'CUSA00001_00'
    $gSteam = New-Object Playnite.SDK.Models.Game('Test Steam'); $gSteam.PluginId = [Guid]'cb91dfc9-b977-43bf-8e70-55f46e410fab'; $gSteam.GameId = '100'
    $gXboxS = New-Object Playnite.SDK.Models.Game('Test Xbox XPA'); $gXboxS.PluginId = [Guid]'7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287'; $gXboxS.GameId = 'X1'
    $gXboxPc = New-Object Playnite.SDK.Models.Game('Test Xbox PC'); $gXboxPc.PluginId = [Guid]'7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287'; $gXboxPc.GameId = 'X2'

    $inA = New-Object 'System.Collections.Generic.List[Playnite.SDK.Models.Game]'
    $inA.Add($gPs5); $inA.Add($gSteam); $inA.Add($gPs4)
    $outA = [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::ClusterByPlatformFamily($inA)
    Assert-True ($outA.Count -eq 3 -and $outA[0].Id -eq $gPs5.Id -and $outA[1].Id -eq $gPs4.Id -and $outA[2].Id -eq $gSteam.Id) "Expected [PS5, PS4, Steam]"

    $inB = New-Object 'System.Collections.Generic.List[Playnite.SDK.Models.Game]'
    $inB.Add($gSteam); $inB.Add($gPs5); $inB.Add($gXboxS); $inB.Add($gPs4); $inB.Add($gXboxPc)
    $outB = [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::ClusterByPlatformFamily($inB)
    Assert-True ($outB.Count -eq 5 -and $outB[0].Id -eq $gSteam.Id -and $outB[1].Id -eq $gPs5.Id -and $outB[2].Id -eq $gPs4.Id -and $outB[3].Id -eq $gXboxS.Id -and $outB[4].Id -eq $gXboxPc.Id) "Expected [Steam, PS5, PS4, Xbox XPA, Xbox PC]"

    $dhDll = Join-Path $PlayniteDataDir 'Extensions\felixkmh_DuplicateHider_Plugin\DuplicateHider.dll'
    if ((-not $SkipLive) -and (Test-Path $dhDll)) {
        $dhAsm = [System.Reflection.Assembly]::LoadFrom($dhDll)
        [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::Configure($true, $true)
        Assert-True ([PlayniteToolkit.DuplicateHiderIconOrderPatcher]::TryPatchAssembly($dhAsm)) "DuplicateHiderIconOrderPatcher should patch real DuplicateHider.dll"

        $ssType = $dhAsm.GetType('DuplicateHider.Controls.SourceSelector')
        $dblMethod = $ssType.GetMethod('Bt_MouseDoubleClick', [System.Reflection.BindingFlags]'Static,NonPublic,Public')
        $cc = New-Object System.Windows.Controls.ContentControl
        $mArgs = New-Object System.Windows.Input.MouseButtonEventArgs([System.Windows.Input.Mouse]::PrimaryDevice, 0, [System.Windows.Input.MouseButton]::Left)
        $mArgs.RoutedEvent = [System.Windows.Controls.Control]::MouseDoubleClickEvent
        $mArgs.Handled = $false
        $dblMethod.Invoke($null, [object[]]@($cc.PSObject.BaseObject, $mArgs.PSObject.BaseObject))
        Assert-True ($mArgs.Handled -eq $true) "Double-click guard must set Handled=true"

        [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::Configure($false, $false)
        $mArgs2 = New-Object System.Windows.Input.MouseButtonEventArgs([System.Windows.Input.Mouse]::PrimaryDevice, 0, [System.Windows.Input.MouseButton]::Left)
        $mArgs2.RoutedEvent = [System.Windows.Controls.Control]::MouseDoubleClickEvent
        $mArgs2.Handled = $false
        $dblMethod.Invoke($null, [object[]]@($cc.PSObject.BaseObject, $mArgs2.PSObject.BaseObject))
        Assert-True ($mArgs2.Handled -eq $false) "When double-click guard is OFF, original Bt_MouseDoubleClick should run"

        [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::Unpatch()
    }
    Write-Host "[PASS] Suite 11: DuplicateHiderIconOrderPatcher verified"

    # ==============================================================================
    # Suite 12: PS5 Remote Control (DPAPI secrets, LAN DDP/WAKEUP, CAN v2 & GraphQL parsers, WPF STA view)
    # ==============================================================================
    $gPs5Test = New-Object Playnite.SDK.Models.Game('Test PS5'); $gPs5Test.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'; $gPs5Test.GameId = 'PPSA06020_00'
    $gPs4Test = New-Object Playnite.SDK.Models.Game('Test PS4'); $gPs4Test.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'; $gPs4Test.GameId = 'CUSA01363_00'
    $gPs3Test = New-Object Playnite.SDK.Models.Game('Test PS3'); $gPs3Test.PluginId = [Guid]'e4ac81cb-1b1a-4ec9-8639-9a9633989a71'; $gPs3Test.GameId = 'NPUB30123_00'
    $gSteamTest = New-Object Playnite.SDK.Models.Game('Test Steam'); $gSteamTest.PluginId = [Guid]'cb91dfc9-b977-43bf-8e70-55f46e410fab'; $gSteamTest.GameId = '1091500'
    Assert-True ([PlayniteToolkit.Ps5Service]::IsSupportedPsnConsoleGame($gPs5Test)) "PS5 PPSA game must be supported"
    Assert-True ([PlayniteToolkit.Ps5Service]::IsSupportedPsnConsoleGame($gPs4Test)) "PS4 CUSA game must be supported"
    Assert-True (-not [PlayniteToolkit.Ps5Service]::IsSupportedPsnConsoleGame($gPs3Test)) "PS3 NPUB game must NOT be targeted"
    Assert-True (-not [PlayniteToolkit.Ps5Service]::IsSupportedPsnConsoleGame($gSteamTest)) "Steam game must NOT be targeted"

    # DPAPI round-trip
    $secStore = New-Object PlayniteToolkit.Ps5SecretStore($tempDir)
    $secStore.SetLanUserCredential('a1b2c3d4')
    Assert-True ($secStore.GetLanUserCredential() -eq 'a1b2c3d4') "DPAPI secret store should decrypt saved credential"
    $rawSecretBytes = [System.IO.File]::ReadAllText((Join-Path $tempDir 'ps5_secrets.dat'))
    Assert-True ($rawSecretBytes.IndexOf('a1b2c3d4') -lt 0) "DPAPI ciphertext must NOT contain plaintext"

    # Client DUID injection for PSN OAuth (ensures JWT contains device_type for remoteDownloadSchedule)
    $clientDuid = [PlayniteToolkit.PsnAuthProvider]::BuildStableClientDuid()
    Assert-True ($clientDuid.Length -eq 64 -and $clientDuid.StartsWith('0000000700090000')) "Stable client DUID should be 64-hex with 0000000700090000 prefix"
    $authUrlWithDuid = [PlayniteToolkit.PsnAuthProvider]::AppendClientDuidToAuthorizeUrl('https://ca.account.sony.com/api/authz/v3/oauth/authorize?response_type=code', $clientDuid)
    Assert-True ($authUrlWithDuid.Contains('&duid=' + $clientDuid)) "Authorize URL should include client duid parameter"

    # Generic RFC 5737 LAN DDP fixture & WAKEUP builder
    $ddpSample = "HTTP/1.1 620 Server Standby`nhost-id:001122334455`nhost-type:PS5`nhost-name:PS5-Example`nhost-request-port:997`ndevice-discovery-protocol-version:00030010`nsystem-version:14420001`n"
    $parsedLan = [PlayniteToolkit.Ps5LanClient]::ParseDdpResponse($ddpSample, '192.0.2.10')
    Assert-True ($parsedLan.StatusCode -eq 620 -and $parsedLan.IsStandby -and (-not $parsedLan.IsAwake) -and $parsedLan.HostName -eq 'PS5-Example') "DDP 620 standby parser failed"
    Assert-True ([PlayniteToolkit.Ps5LanClient]::NormalizeWakeCredential('a1b2c3d4') -eq '2712847316') "Hex regist_key should convert to unsigned decimal"
    Assert-True ([PlayniteToolkit.Ps5LanClient]::NormalizeWakeCredential('-987654321') -eq '-987654321') "Signed decimal credential should preserve value"
    $wakePkt = [PlayniteToolkit.Ps5LanClient]::BuildWakeupPacket('a1b2c3d4')
    Assert-True ($wakePkt.Contains('WAKEUP * HTTP/1.1') -and $wakePkt.Contains('user-credential:2712847316')) "WAKEUP packet format invalid"

    # GraphQL initiateDownload & CAN v2 payload builders
    $dlPayload = [PlayniteToolkit.Ps5CloudClient]::BuildInitiateDownloadPayload('TEST_DUID', 'HP9000-PPSA06020_00-TESTAMENT0000000', 'PS5', [PlayniteToolkit.Ps5HashConfig]::DefaultInitiateDownloadHash)
    Assert-True ($dlPayload.Contains('"downloadSchedules"') -and $dlPayload.Contains('"entitlementId":"HP9000-PPSA06020_00-TESTAMENT0000000"')) "initiateDownload payload invalid"
    Assert-True ([PlayniteToolkit.Ps5CloudClient]::ParseScheduleResponse('{"data":{"remoteDownloadSchedule":[{"entitlementId":"X","errorCode":"","reasonCode":"00"}]}}', 'X').Success -eq $true) "ScheduleResponse ok case failed"
    Assert-True ([PlayniteToolkit.Ps5CloudClient]::ParseScheduleResponse('{"data":{"remoteDownloadSchedule":[{"entitlementId":"X","errorCode":"999","reasonCode":"05"}]}}', 'X').Success -eq $false) "ScheduleResponse error case failed"

    Assert-True ([PlayniteToolkit.Ps5FormatHelper]::ToShortTitleId('PPSA06020_00') -eq 'PPSA06020') "ToShortTitleId should strip _00"
    $launchBody = [PlayniteToolkit.Ps5CloudClient]::BuildLaunchTitleCommandBody('00001234', 'PPSA06020_00')
    Assert-True ($launchBody.Contains('"commandType":"launchTitle"') -and $launchBody.Contains('"titleIds":["PPSA06020"]')) "launchTitle CAN v2 body invalid"
    $delTarget = New-Object PlayniteToolkit.Ps5DeleteTitleTarget
    $delTarget.TitleId = 'PPSA06020_00'; $delTarget.Storage = 'm2Extended'
    $delList = New-Object 'System.Collections.Generic.List[PlayniteToolkit.Ps5DeleteTitleTarget]'
    $delList.Add($delTarget)
    $delBody = [PlayniteToolkit.Ps5CloudClient]::BuildDeleteTitlesCommandBody('00001234', $delList)
    Assert-True ($delBody.Contains('"commandType":"storageManagement"') -and $delBody.Contains('"operation":"delete"')) "storageManagement delete body invalid"
    Assert-True ([PlayniteToolkit.Ps5CloudClient]::BuildPowerModeCommandBody('00001234', $false).Contains('"commandType":"enterWorkingMode"')) "Wake body invalid"
    Assert-True ([PlayniteToolkit.Ps5CloudClient]::BuildPowerModeCommandBody('00001234', $true).Contains('"commandType":"enterRestMode"')) "Rest mode body invalid"
    $cmdDone = [PlayniteToolkit.Ps5CloudClient]::ParseCanCommandStatusResponse('{"commands":[{"commandId":"c1","commandStatus":"COMPLETED","commandResult":"SUCCEEDED","actions":[{"actionProcessingDetail":{"titles":[{"titleId":"PPSA06020","status":"complete"}]}}]}]}', 'c1')
    Assert-True ($cmdDone.IsCompleted -and $cmdDone.IsSucceeded -and $cmdDone.CompletedTitleIds.Count -eq 1) "CAN command status parser failed"

    $psnDll = Join-Path $PlayniteDataDir 'Extensions\PlayStationLibrary_Builtin\PSNLibrary.dll'
    if ((-not $SkipLive) -and (Test-Path $psnDll)) {
        $psnAsm = [System.Reflection.Assembly]::LoadFrom($psnDll)
        [PlayniteToolkit.PsnLibraryInstallPatcher]::SetEnabled($true)
        Assert-True ([PlayniteToolkit.PsnLibraryInstallPatcher]::TryPatchAssembly($psnAsm)) "PsnLibraryInstallPatcher should patch PSNLibrary.dll"

        $psnLibType = $psnAsm.GetType('PSNLibrary.PSNLibrary')
        $psnInst = [System.Runtime.Serialization.FormatterServices]::GetUninitializedObject($psnLibType)
        $getInstM = $psnLibType.GetMethod('GetInstallActions', [System.Reflection.BindingFlags]'Instance,Public')
        $instArgs = New-Object Playnite.SDK.Plugins.GetInstallActionsArgs
        $instArgs.Game = $gPs5Test
        $beforeSup = [PlayniteToolkit.PsnLibraryInstallPatcher]::SuppressedCount
        $resEnum = $getInstM.Invoke($psnInst.PSObject.BaseObject, [object[]]@($instArgs.PSObject.BaseObject))
        $resList = New-Object 'System.Collections.Generic.List[Playnite.SDK.Plugins.InstallController]'
        foreach ($x in $resEnum) { $resList.Add($x) }
        Assert-True ($resList.Count -eq 0 -and ([PlayniteToolkit.PsnLibraryInstallPatcher]::SuppressedCount -eq ($beforeSup + 1))) "PSNLibrary.GetInstallActions suppression failed"
        [PlayniteToolkit.PsnLibraryInstallPatcher]::Unpatch()
    }

    $ps5View = New-Object PlayniteToolkit.Ps5ManagerView -ArgumentList @(,$null)
    Assert-True ($null -ne $ps5View.Content) "Ps5ManagerView should render cleanly on STA thread"

    $extDataPath = Join-Path $PlayniteDataDir 'ExtensionsData'
    $liveAuth = New-Object PlayniteToolkit.PsnAuthProvider($extDataPath, $secStore)
    if ((-not $SkipLive) -and $liveAuth.HasCredentialSource()) {
        $liveTok = $liveAuth.GetAccessTokenAsync($true, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        $jwtPart = $liveTok.Split('.')[1].Replace('-','+').Replace('_','/')
        while (($jwtPart.Length % 4) -ne 0) { $jwtPart += '=' }
        $jwtClaims = [Newtonsoft.Json.Linq.JObject]::Parse([System.Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($jwtPart)))
        $dtVal = $jwtClaims.GetValue('device_type')
        Assert-True ($null -ne $dtVal -and (-not [string]::IsNullOrWhiteSpace($dtVal.ToString()))) "Live PSN OAuth JWT must include device_type claim for remote download"

        $liveCloud = New-Object PlayniteToolkit.Ps5CloudClient($liveAuth, $tempDir)
        $liveDevs = $liveCloud.GetDevicesAsync([System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        Assert-True ($liveDevs.Count -ge 1) "Live getUserDevices+CAN should return at least 1 bound console"
        $dev0 = $liveDevs[0]
        Assert-True ($dev0.SupportsCloudCommands) "Live PS5 should support CAN v2 cloud commands"
        Assert-True ($dev0.StorageDrives.Count -ge 1) "Live PS5 should report storage drives"
        $liveDl = $liveCloud.GetRemoteDownloadListAsync($dev0.Duid, $dev0.DevicePlatform, [System.Threading.CancellationToken]::None).GetAwaiter().GetResult()
        Assert-True ($null -ne $liveDl) "Live GetRemoteDownloadList should return non-null list"
        Write-Host ("[PASS] Suite 12: PS5 Cloud+LAN Control (unit + live read-only check: {0} installed, {1} drive(s), {2} queue item(s))" -f $dev0.InstalledGames.Count, $dev0.StorageDrives.Count, $liveDl.Count)
    } else {
        Write-Host "[PASS] Suite 12: PS5 Remote Control unit & WPF STA verification (offline mode)"
    }
}
finally {
    [PlayniteToolkit.PsnTrophyStrictMatchPatcher]::Unpatch()
    [PlayniteToolkit.TrueGamingThrottlePatcher]::Unpatch()
    [PlayniteToolkit.CompletionStatusOrderPatcher]::Unpatch()
    [PlayniteToolkit.DuplicateHiderIconOrderPatcher]::Unpatch()
    [PlayniteToolkit.PsnLibraryInstallPatcher]::Unpatch()
    if (Test-Path $tempDir) {
        Remove-Item -Path $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "`nALL 12 PLAYNITETOOLKIT VERIFICATION SUITES PASSED!" -ForegroundColor Green
