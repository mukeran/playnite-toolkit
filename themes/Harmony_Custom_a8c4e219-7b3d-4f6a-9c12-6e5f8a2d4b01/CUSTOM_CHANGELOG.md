# Harmony Enhanced (Playnite Toolkit)

**English** | [简体中文](CUSTOM_CHANGELOG.zh-CN.md)

An open-source enhanced desktop theme forked from [Harmony](https://github.com/darklinkpower/Harmony) 2.74 (with Playnite Achievements theme migration applied). Uses an independent theme ID so updates to upstream Harmony never overwrite your setup.

## Key Enhancements

1. **PlayStation & Xbox Platform Badges (`DerivedStyles/DetailsViewItemTemplate.xaml`)**
   - Keeps `DuplicateHider_SourceSelector` permanently visible with a clean hover highlight and no jarring text-expansion animation.
   - Overlays high-contrast platform badges at the bottom-right corner of each store icon:
     - **PlayStation**: PS5 white-on-dark-text `5` / PS4 blue `4` / PlayStation PC dark gray `PC`
     - **Xbox**: Xbox Play Anywhere (PC + Console) teal `XPA` / Xbox PC-only dark gray `PC` / Xbox Series (including dual-gen) white with dark green `X|S` / Xbox One-only green `One` / Xbox 360 lime `360`
   - Keeps Steam icons clean without extra overlays; stays synchronized between the left game list and the details overview header.

2. **Official PlayStation Plus Vector Badges (`Constants.xaml`, `DerivedStyles/*`, `Views/DetailsViewGameOverview.xaml`)**
   - Embeds the frozen `PsPlusOfficialGeometry` vector path across the left details list, top-left grid covers, and details overview header.
   - Integrates with `PlayniteToolkit` to share the gold PS+ badge across merged cross-platform groups (displays even when Steam/Xbox is selected as the primary copy).

3. **Details View Achievement Bar & Beaten Badge (`Constants.xaml`, `Views/DetailsViewGameOverview.xaml`)**
   - Displays universal completion percentage directly to the right of the progress bar, highlighted at 100%:
     - **PlayStation**: Platinum / Gold / Silver / Bronze unlocked and total trophy counts (automatically hidden when total is 0).
     - **Steam**: Blue-ribbon "Perfect Game" badge at 100% completion plus 4-tier rarity breakdown.
     - **Xbox / Other Platforms**: Green `G` Gamerscore total, 100% "Mythic" badge, and 4-tier rarity breakdown.
   - All achievement labels and tooltips are localized via `LOCPlayniteToolkit_Theme_*` and `LOCPlayAch_*` keys.
   - Integrates `PlayniteToolkit`'s emerald "Beaten" flag badge (triggered by unlocked `WinCondition` or all base-game `Progression` achievements) and same-platform SKU / region / OS diff capsules.

4. **Multilingual Bilingual Title Integration (`Views/*`, `DerivedStyles/*`)**
   - Displays English primary title with a localized subtitle matching Playnite's active UI language across Details view, list view, and grid covers (automatically switches to a single English title when Playnite is set to English).
   - Seamlessly falls back to Playnite's native game title when `PlayniteToolkit` is not installed or disabled.

5. **WPF 4K Rendering Performance Optimizations (`Constants.xaml`, `Views/DetailsViewGameOverview.xaml`, `Views/Library.xaml`, `Views/Sidebar.xaml`)**
   - Uses lightweight background blur, removes expensive offscreen `VisualBrush` opacity masks, tiled noise textures, and heavy drop shadows, and lowers `SourceUpdateDelay` to `0ms`.
   - Retains `Fant` high-quality scaling for small icons and cover art so visuals stay crisp on 4K/HiDPI displays.
