using System;
using System.Collections;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Data;
using Playnite.SDK.Models;
using Xunit;

namespace PlayniteToolkit.Tests
{
    public sealed class CoreModulesTests : IDisposable
    {
        private readonly string _tempDir;

        public CoreModulesTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "PlayniteToolkit_Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            CompletionStatusOrderPatcher.Unpatch();
            try
            {
                if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
            }
            catch { }
        }

        [Fact]
        public void NameStore_Persists_And_FollowsPlayniteLanguageForBilingualDisplay()
        {
            var store = new NameStore(_tempDir, "zh_CN");
            var game = new Game("Cyberpunk 2077");
            var entry = new GameNameEntry { EnName = "Cyberpunk 2077", ZhName = "赛博朋克 2077" };
            NameLocaleHelper.SetLocalizedName(entry, "ja_JP", "サイバーパンク2077");
            store.UpsertAutoEntry(game, entry, true);

            string primary, subtitle, tip;

            // 1. Simplified Chinese UI: English primary + Chinese subtitle
            store.ResolveDisplay(game, out primary, out subtitle, out tip);
            Assert.Equal("Cyberpunk 2077", primary);
            Assert.Equal("赛博朋克 2077", subtitle);
            Assert.NotNull(tip);

            // 2. English UI: English primary only, NO bilingual subtitle
            store.SetActiveLanguage("en_US");
            store.ResolveDisplay(game, out primary, out subtitle, out tip);
            Assert.Equal("Cyberpunk 2077", primary);
            Assert.Null(subtitle);
            Assert.Null(tip);

            // Canonical lookup remains language-independent for MergeMatcher
            string canEn, canZh;
            store.ResolveCanonicalNames(game, out canEn, out canZh);
            Assert.Equal("Cyberpunk 2077", canEn);
            Assert.Equal("赛博朋克 2077", canZh);

            // 3. Japanese UI: English primary + Japanese subtitle
            store.SetActiveLanguage("ja_JP");
            store.ResolveDisplay(game, out primary, out subtitle, out tip);
            Assert.Equal("Cyberpunk 2077", primary);
            Assert.Equal("サイバーパンク2077", subtitle);
        }

        [Fact]
        public void MergeMatcher_MatchesCrossPlatform_AndExcludesSamePlatformVariants()
        {
            var nameStore = new NameStore(_tempDir);
            var mergeStore = new MergeStateStore(_tempDir);
            Assert.True(mergeStore.AutoMergeOnLibraryUpdate);
            Assert.Equal(95, mergeStore.AutoMergeThreshold);

            Guid ps5Plat = Guid.NewGuid();
            Guid xboxPlat = Guid.NewGuid();
            Guid psnSource = Guid.NewGuid();
            Guid xboxSource = Guid.NewGuid();

            var gPs5 = new Game("Cyberpunk 2077") { SourceId = psnSource, PlatformIds = new List<Guid> { ps5Plat } };
            var gXbox = new Game("Cyberpunk 2077 (Xbox)") { SourceId = xboxSource, PlatformIds = new List<Guid> { xboxPlat } };
            var gPs5Ed = new Game("Cyberpunk 2077: Ultimate Edition") { SourceId = psnSource, PlatformIds = new List<Guid> { ps5Plat } };

            var emptyGroups = new List<MergedGroupSnapshot>();
            var emptyIgnored = new HashSet<Guid>();

            List<MergeCandidateGroup> cross = MergeMatcher.FindCandidateGroups(
                new List<Game> { gPs5, gXbox }, nameStore, mergeStore, emptyGroups, emptyIgnored, 75);
            Assert.Single(cross);
            Assert.True(cross[0].BestScore >= 90);

            List<MergeCandidateGroup> samePlat = MergeMatcher.FindCandidateGroups(
                new List<Game> { gPs5, gPs5Ed }, nameStore, mergeStore, emptyGroups, emptyIgnored, 75);
            Assert.Empty(samePlat);
        }

        [Fact]
        public void SqliteWinConditionReader_ClassifiesWinConditionAndCoreProgression()
        {
            Assert.True(SqliteWinConditionReader.ContainsWinConditionTag("WinCondition"));
            Assert.True(SqliteWinConditionReader.ContainsWinConditionTag("Progression|WinCondition"));
            Assert.True(SqliteWinConditionReader.ContainsWinConditionTag("Progression, win_condition"));
            Assert.False(SqliteWinConditionReader.ContainsWinConditionTag("Progression"));

            Assert.True(SqliteWinConditionReader.IsCoreStoryProgressionAchievement("Singleplayer|Progression|OfflineMode", "Base"));
            Assert.True(SqliteWinConditionReader.IsCoreStoryProgressionAchievement("Singleplayer|Progression|Stackable|OfflineMode", ""));
            Assert.False(SqliteWinConditionReader.IsCoreStoryProgressionAchievement("Singleplayer|Progression|Difficulty|Stackable|OfflineMode", "Base"));
            Assert.False(SqliteWinConditionReader.IsCoreStoryProgressionAchievement("Singleplayer|Progression|OfflineMode", "DLC"));
            Assert.False(SqliteWinConditionReader.IsCoreStoryProgressionAchievement("Singleplayer|Progression|Missable|OfflineMode", "Base"));
        }

        [Fact]
        public void BeatenBadgeControl_LiveToggle_AndDirectOnlyVisibility()
        {
            StaTestRunner.Run(() =>
            {
                var store = new BeatenStateStore(_tempDir);
                var engine = new AutoBeatenEngine(null, store);
                var hitGame = new Game("Bloodborne");
                var sibGame = new Game("Bloodborne Xbox");

                var hit = new WinConditionHit
                {
                    PlayniteGameId = hitGame.Id,
                    DisplayName = "Yharnam Sunrise",
                    Description = "You lived through the hunt.",
                    ProviderKey = "PSN",
                    TagSource = "Metadata"
                };
                WinConditionHit sibHit = hit.CloneWithSyncSource(sibGame.Id, hitGame.Id, "Bloodborne [PSN]");

                var dict = new Dictionary<Guid, WinConditionHit>
                {
                    { hitGame.Id, hit },
                    { sibGame.Id, sibHit }
                };
                MethodInfo setHits = typeof(AutoBeatenEngine).GetMethod("SetCachedHitsForTesting", BindingFlags.Instance | BindingFlags.NonPublic);
                setHits.Invoke(engine, new object[] { dict });

                bool badgeEnabled = true;
                var badge = new BeatenBadgeControl(engine, () => badgeEnabled);
                badge.GameContextChanged(null, hitGame);
                Assert.Equal(Visibility.Visible, badge.Visibility);

                badge.GameContextChanged(hitGame, sibGame);
                Assert.Equal(Visibility.Collapsed, badge.Visibility);

                badge.GameContextChanged(sibGame, hitGame);
                Assert.Equal(Visibility.Visible, badge.Visibility);

                badgeEnabled = false;
                engine.NotifyVisualChanged();
                badge.GameContextChanged(hitGame, hitGame);
                Assert.Equal(Visibility.Collapsed, badge.Visibility);

                var auditView = new BeatenAuditView(null, store, engine, 0, null);
                Assert.NotNull(auditView.Content);
                var auditWin = new BeatenAuditWindow(null, store, engine, 3, null);
                Assert.Contains("Playnite Toolkit", auditWin.Title);
            });
        }

        private sealed class StatusRow
        {
            public CompletionStatus CompletionStatus { get; set; }
        }

        [Fact]
        public void CompletionStatusOrderPatcher_ControlsListCollectionViewGrouping_WithoutAffectingPlatform()
        {
            StaTestRunner.Run(() =>
            {
                Assert.True(CompletionStatusOrderPatcher.EnsurePatched());
                try
                {
                    var csPlaying = new CompletionStatus("Playing");
                    var csBeaten = new CompletionStatus("Beaten");
                    var csCompleted = new CompletionStatus("Completed");
                    var csNotPlayed = new CompletionStatus("Not Played");

                    var rankMap = new Dictionary<Guid, int>
                    {
                        { csBeaten.Id, 0 },
                        { csPlaying.Id, 1 },
                        { csNotPlayed.Id, 2 },
                        { csCompleted.Id, 3 }
                    };
                    CompletionStatusOrderPatcher.SetTestRankMap(true, rankMap);

                    var items = new ArrayList
                    {
                        new StatusRow { CompletionStatus = csCompleted },
                        new StatusRow { CompletionStatus = csNotPlayed },
                        new StatusRow { CompletionStatus = csPlaying },
                        new StatusRow { CompletionStatus = csBeaten }
                    };

                    var lcv = new ListCollectionView(items);
                    lcv.SortDescriptions.Add(new SortDescription("CompletionStatus", ListSortDirection.Ascending));
                    lcv.GroupDescriptions.Add(new PropertyGroupDescription("CompletionStatus"));
                    lcv.Refresh();

                    string[] customOrder = lcv.Groups.Cast<CollectionViewGroup>().Select(g => ((CompletionStatus)g.Name).Name).ToArray();
                    Assert.Equal(new[] { "Beaten", "Playing", "Not Played", "Completed" }, customOrder);

                    CompletionStatusOrderPatcher.SetTestRankMap(false, rankMap);
                    lcv.Refresh();
                    string[] defaultOrder = lcv.Groups.Cast<CollectionViewGroup>().Select(g => ((CompletionStatus)g.Name).Name).ToArray();
                    Assert.NotEqual(new[] { "Beaten", "Playing", "Not Played", "Completed" }, defaultOrder);

                    CompletionStatusOrderPatcher.SetTestRankMap(true, rankMap);
                    var pA = new Platform("Alpha");
                    var pZ = new Platform("Zulu");
                    Assert.True(pA.CompareTo(pZ) < 0);
                    Assert.True(pZ.CompareTo(pA) > 0);
                }
                finally
                {
                    CompletionStatusOrderPatcher.Unpatch();
                }
            });
        }

        [Fact]
        public void LegacyDataMigration_CopyIfMissing_NeverOverwritesExistingTarget()
        {
            string src = Path.Combine(_tempDir, "src.json");
            string dst = Path.Combine(_tempDir, "dst.json");
            string existing = Path.Combine(_tempDir, "existing.json");
            File.WriteAllText(src, "{\"legacy\":true}");
            File.WriteAllText(existing, "{\"keep\":true}");

            MethodInfo copyIfMissing = typeof(PlayniteToolkitPlugin).GetMethod("CopyIfMissing", BindingFlags.Static | BindingFlags.NonPublic);
            copyIfMissing.Invoke(null, new object[] { src, dst });
            copyIfMissing.Invoke(null, new object[] { src, existing });

            Assert.Equal("{\"legacy\":true}", File.ReadAllText(dst));
            Assert.Equal("{\"keep\":true}", File.ReadAllText(existing));
        }

        [Fact]
        public void DemoCleaner_CopyDiff_And_GroupPsPlusBadge_WorkCorrectly()
        {
            StaTestRunner.Run(() =>
            {
                string reason;
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("FINAL FANTASY XVI DEMO", "PPSA13804_00", out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("Horizon Forbidden West Digital Deluxe Content", "PPSA03780_00", out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("Wo Long: Fallen Dynasty Complete Edition Demo", "946B6A6E.WoLongFallenDynastyFinalDemo_dkffhzhmh6pmy", out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("Twinmotion 2023.1.2", "472b1a7ee8714d839bde7816a454db1d", out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("KillingFloor2Beta", "3223ccf6ac9b4189bd4e144c047d33fb", out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent("Unreal Engine 5", "ue5", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("Demon's Souls", "PPSA01340_00", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("The Outlast Trials", "PPSA19187_00", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("SpellForce 2 - Demons of the Past", "245050", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("Unreal Tournament", "ut99", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("Alphabet", "alpha", out reason));
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent("Betrayal at Krondor", "betrayal", out reason));

                var mHfw = CopyDiffService.ParsePsnPatchHtml("PPSA17903", "<h1>Horizon Forbidden West</h1><span>EP9000-PPSA17903_00-HFWCE00000000000</span>");
                Assert.Equal("EU", mHfw.RegionCode);
                Assert.Contains("HFWCE", mHfw.EditionLabel);

                var mDemo = CopyDiffService.ParsePsnPatchHtml("PPSA10234", "<h1>[DEMO] Star Wars</h1><span>HP1082-PPSA10234_00-CHALUPA000000000</span>");
                Assert.Equal("AS", mDemo.RegionCode);
                Assert.True(mDemo.IsDemo);

                var mDemons = CopyDiffService.ParsePsnPatchHtml("PPSA01340", "<h1>Demon's Souls</h1><span>EP9000-PPSA01340_00-DEMONSSOULS00000</span>");
                Assert.False(mDemons.IsDemo);

                var cdSvc = new CopyDiffService(null, _tempDir);
                typeof(CopyDiffService).GetMethod("SetCachedMetaForTesting", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(cdSvc, new object[] { "PSN:PPSA10234", mDemo });

                var stealthDemo = new Game("Star Wars: Tales from the Galaxy's Edge - Enhanced Edition")
                {
                    PluginId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71"),
                    GameId = "PPSA10234_00"
                };
                Assert.False(DemoExclusionEngine.IsDemoOrBonusContent(stealthDemo, out reason));
                Assert.True(DemoExclusionEngine.IsDemoOrBonusContent(stealthDemo, cdSvc, out reason));
                Assert.Contains("PPSA10234", reason);

                var cdCtrl = new CopyDiffBadgeControl(cdSvc, () => true);
                cdCtrl.GameContextChanged(null, new Game("Standalone"));
                Assert.Equal(Visibility.Collapsed, cdCtrl.Visibility);

                var psSvc = new PsPlusGroupService(null);
                var steamPrimary = new Game("Test Steam Primary");
                var psDict = new Dictionary<Guid, PsPlusBadgeInfo>
                {
                    { steamPrimary.Id, new PsPlusBadgeInfo { IsDirectPsPlus = false, HasGroupPsPlus = true, TooltipText = "PlayStation Plus" } }
                };
                typeof(PsPlusGroupService).GetMethod("SetCacheForTesting", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(psSvc, new object[] { psDict });

                bool groupPsOn = true;
                var psCtrl = new PsPlusBadgeControl(psSvc, PsPlusBadgeMode.OverviewHeader, () => groupPsOn);
                psCtrl.GameContextChanged(null, steamPrimary);
                Assert.Equal(Visibility.Visible, psCtrl.Visibility);

                groupPsOn = false;
                psCtrl.GameContextChanged(steamPrimary, steamPrimary);
                Assert.Equal(Visibility.Collapsed, psCtrl.Visibility);
            });
        }

        [Fact]
        public void DuplicateHiderIconOrderPatcher_ClustersSamePlatformFamilies()
        {
            Guid psnId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71");
            Guid steamId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");
            Guid xboxId = new Guid("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287");

            var gPs5 = new Game("PS5") { PluginId = psnId, GameId = "PPSA00001_00" };
            var gPs4 = new Game("PS4") { PluginId = psnId, GameId = "CUSA00001_00" };
            var gSteam = new Game("Steam") { PluginId = steamId, GameId = "100" };
            var gXboxS = new Game("Xbox XPA") { PluginId = xboxId, GameId = "X1" };
            var gXboxPc = new Game("Xbox PC") { PluginId = xboxId, GameId = "X2" };

            List<Game> outA = DuplicateHiderIconOrderPatcher.ClusterByPlatformFamily(new List<Game> { gPs5, gSteam, gPs4 });
            Assert.Equal(new[] { gPs5.Id, gPs4.Id, gSteam.Id }, outA.Select(g => g.Id).ToArray());

            List<Game> outB = DuplicateHiderIconOrderPatcher.ClusterByPlatformFamily(new List<Game> { gSteam, gPs5, gXboxS, gPs4, gXboxPc });
            Assert.Equal(new[] { gSteam.Id, gPs5.Id, gPs4.Id, gXboxS.Id, gXboxPc.Id }, outB.Select(g => g.Id).ToArray());
        }

        private sealed class FakeCustomGroup
        {
            public Guid Id { get; set; }
            public string Name { get; set; }
            public bool ScoreByOrder { get; set; }
            public List<Guid> Games { get; } = new List<Guid>();
        }

        private sealed class FakeDhSettings
        {
            public List<FakeCustomGroup> CustomGroups { get; set; } = new List<FakeCustomGroup>();
            public HashSet<Guid> IgnoredGames { get; set; } = new HashSet<Guid>();
        }

        [Fact]
        public void DuplicateHiderBridge_CopyOnWriteBatchMerge_NeverMutatesEnumeratedCollections()
        {
            Guid g1 = Guid.NewGuid();
            Guid g2 = Guid.NewGuid();
            Guid g3 = Guid.NewGuid();
            Guid g4 = Guid.NewGuid();
            Guid g5 = Guid.NewGuid();
            Guid g6 = Guid.NewGuid();
            Guid g7 = Guid.NewGuid();

            var existingGroup = new FakeCustomGroup { Id = Guid.NewGuid(), Name = "Existing", ScoreByOrder = true };
            existingGroup.Games.AddRange(new[] { g1, g2, g3 });

            var settings = new FakeDhSettings();
            settings.CustomGroups.Add(existingGroup);
            settings.IgnoredGames.Add(g4);

            // Simulate DuplicateHider.GetFilteredName holding an enumerator on the previous list/set references
            List<FakeCustomGroup> oldListRef = settings.CustomGroups;
            List<Guid> oldGroupGamesRef = existingGroup.Games;
            HashSet<Guid> oldIgnoredRef = settings.IgnoredGames;

            using (var listEnum = oldListRef.GetEnumerator())
            using (var gamesEnum = oldGroupGamesRef.GetEnumerator())
            using (var ignoredEnum = oldIgnoredRef.GetEnumerator())
            {
                Assert.True(listEnum.MoveNext());
                Assert.True(gamesEnum.MoveNext());
                Assert.True(ignoredEnum.MoveNext());

                int mergedCount;
                string err;
                var requests = new List<MergeGroupRequest>
                {
                    new MergeGroupRequest("Batch Group 1", new[] { g4, g5 }),
                    new MergeGroupRequest("Batch Group 2", new[] { g2, g4 }), // overlaps existing + request 1
                    new MergeGroupRequest("Batch Group 3", new[] { g6, g7 })  // independent second group
                };
                bool ok = DuplicateHiderBridge.ApplyBatchMergeCopyOnWrite(
                    settings,
                    typeof(FakeCustomGroup),
                    new Dictionary<Guid, MergedGroupSnapshot>(),
                    requests,
                    ids => "Fallback",
                    out mergedCount,
                    out err);

                Assert.True(ok, err);
                Assert.Equal(2, mergedCount);
                Assert.NotSame(oldListRef, settings.CustomGroups);
                Assert.NotSame(oldIgnoredRef, settings.IgnoredGames);
                Assert.Equal(2, settings.CustomGroups.Count);
                Assert.Equal(5, settings.CustomGroups[0].Games.Count);
                Assert.Equal(2, settings.CustomGroups[1].Games.Count);
                Assert.DoesNotContain(g4, settings.IgnoredGames);

                // Verify enumerating old references never throws InvalidOperationException
                Assert.False(listEnum.MoveNext());
                Assert.True(gamesEnum.MoveNext());
                Assert.False(ignoredEnum.MoveNext());
            }

            // Verify detach clones CustomGroup instead of mutating old CustomGroup.Games in place
            var s2 = new FakeDhSettings();
            var grp2 = new FakeCustomGroup { Id = Guid.NewGuid(), Name = "KeepOrder", ScoreByOrder = true };
            grp2.Games.AddRange(new[] { g1, g2, g3 });
            s2.CustomGroups.Add(grp2);
            List<Guid> oldGrp2Games = grp2.Games;
            bool changed = DuplicateHiderBridge.RemoveGamesFromCustomGroupsCopyOnWrite(s2, typeof(FakeCustomGroup), new HashSet<Guid> { g2 }, false);
            Assert.True(changed);
            Assert.Equal(3, oldGrp2Games.Count);
            Assert.Single(s2.CustomGroups);
            Assert.True(s2.CustomGroups[0].ScoreByOrder);
            Assert.Equal(new[] { g1, g3 }, s2.CustomGroups[0].Games);
        }
    }
}
