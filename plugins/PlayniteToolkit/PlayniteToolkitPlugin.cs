using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Events;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    public class PlayniteToolkitPlugin : GenericPlugin
    {
        public static readonly Guid PluginGuid = new Guid("a1f4d82c-9e3b-4c71-8a52-6d1e9b4f3c80");
        private static readonly Guid PlayniteAchievementsPluginId = new Guid("e6aad2c9-6e06-4d8d-ac55-ac3b252b5f7b");
        private const string LegacyMultilingualGuid = "b7e4c19a-5d28-4f13-9a62-8c3e1f4d7b21";
        private const string LegacyAutoBeatenGuid = "c93a7f14-6b2e-4d81-9f50-3e8a1c6d2b74";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private const int MaxAutoFetchPerUpdate = 50;
        private const int FetchDelayMs = 200;

        private readonly string _pluginDir;
        private readonly NameStore _store;
        private readonly MergeStateStore _mergeState;
        private readonly DuplicateHiderBridge _dhBridge;
        private readonly BeatenStateStore _beatenStore;
        private readonly AutoBeatenEngine _beatenEngine;
        private readonly CopyDiffService _copyDiffService;
        private readonly PsPlusGroupService _psPlusGroupService;
        private readonly Ps5Service _ps5Service;
        private readonly ToolkitSettingsViewModel _settingsVm;

        private readonly HashSet<Guid> _autoFetchAttempted = new HashSet<Guid>();
        private readonly object _autoFetchLock = new object();
        private readonly object _timerLock = new object();
        private readonly CancellationTokenSource _pluginCts = new CancellationTokenSource();

        private int _isAutoFetching;
        private Timer _beatenDebounceTimer;
        private FileSystemWatcher _cacheWatcher;
        private bool _paEventsSubscribed;
        private bool _assemblyHooksRegistered;
        private bool _disposed;
        private MergeManagerView _sidebarMergeView;
        private Ps5ManagerView _sidebarPs5View;

        public override Guid Id
        {
            get { return PluginGuid; }
        }

        public NameStore Store
        {
            get { return _store; }
        }

        public MergeStateStore MergeState
        {
            get { return _mergeState; }
        }

        public DuplicateHiderBridge DhBridge
        {
            get { return _dhBridge; }
        }

        public BeatenStateStore BeatenStore
        {
            get { return _beatenStore; }
        }

        public AutoBeatenEngine BeatenEngine
        {
            get { return _beatenEngine; }
        }

        public Ps5Service Ps5Service
        {
            get { return _ps5Service; }
        }

        public ToolkitSettings Settings
        {
            get { return _settingsVm != null ? _settingsVm.Settings : null; }
        }

        public event EventHandler NamesUpdated;

        public PlayniteToolkitPlugin(IPlayniteAPI api) : base(api)
        {
            Properties = new GenericPluginProperties
            {
                HasSettings = true
            };

            _pluginDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? string.Empty;
            RegisterAssemblyHooks();

            string userDataPath = GetPluginUserDataPath();
            MigrateLegacyDataIfNeeded(api, userDataPath);

            _store = new NameStore(userDataPath);
            _mergeState = new MergeStateStore(userDataPath);
            _dhBridge = new DuplicateHiderBridge(api);
            _beatenStore = new BeatenStateStore(userDataPath);
            _beatenEngine = new AutoBeatenEngine(api, _beatenStore);
            _copyDiffService = new CopyDiffService(api, userDataPath);
            _copyDiffService.DemoSkuDiscovered += OnDemoSkuDiscovered;
            _psPlusGroupService = new PsPlusGroupService(api);
            _ps5Service = new Ps5Service(this, api, userDataPath);

            ToolkitSettings loaded = LoadOrInitializeSettings();
            _settingsVm = new ToolkitSettingsViewModel(this, loaded);

            ApplyUnifiedSettings(loaded, false);

            Searches = new List<SearchSupport>
            {
                new SearchSupport("m", "多语言游戏搜索 (中/英/别名)", new MultilingualSearchContext(this))
            };

            AddCustomElementSupport(new AddCustomElementSupportArgs
            {
                ElementList = new List<string>
                {
                    "TitleControl",
                    "SubtitleControl",
                    "ListTitleControl",
                    "GridTitleControl",
                    "CoverTitleControl",
                    "BeatenBadgeControl",
                    "CopyDiffBadgeControl",
                    "ListPsPlusBadgeControl",
                    "GridPsPlusBadgeControl",
                    "OverviewPsPlusBadgeControl"
                },
                SourceName = "PlayniteToolkit"
            });
        }

        private ToolkitSettings LoadOrInitializeSettings()
        {
            ToolkitSettings loaded = null;
            try
            {
                loaded = LoadPluginSettings<ToolkitSettings>();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit] Failed to load plugin settings; using hydrated defaults.");
            }

            if (loaded == null)
            {
                loaded = new ToolkitSettings();
                PullSubStoresIntoSettings(loaded);
                try
                {
                    SavePluginSettings(loaded);
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit] Deferred saving initial settings.");
                }
            }

            loaded.Normalize();
            return loaded;
        }

        private static void MigrateLegacyDataIfNeeded(IPlayniteAPI api, string targetUserDataPath)
        {
            try
            {
                if (api == null || api.Paths == null || string.IsNullOrEmpty(api.Paths.ExtensionsDataPath))
                {
                    return;
                }
                if (string.IsNullOrEmpty(targetUserDataPath))
                {
                    return;
                }
                if (!Directory.Exists(targetUserDataPath))
                {
                    Directory.CreateDirectory(targetUserDataPath);
                }

                string extDataRoot = api.Paths.ExtensionsDataPath;
                CopyIfMissing(
                    Path.Combine(Path.Combine(extDataRoot, LegacyMultilingualGuid), "names.json"),
                    Path.Combine(targetUserDataPath, "names.json"));
                CopyIfMissing(
                    Path.Combine(Path.Combine(extDataRoot, LegacyMultilingualGuid), "merge_state.json"),
                    Path.Combine(targetUserDataPath, "merge_state.json"));
                CopyIfMissing(
                    Path.Combine(Path.Combine(extDataRoot, LegacyAutoBeatenGuid), "auto_beaten_state.json"),
                    Path.Combine(targetUserDataPath, "auto_beaten_state.json"));
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit] Legacy ExtensionData migration encountered an error.");
            }
        }

        private static void CopyIfMissing(string srcPath, string dstPath)
        {
            if (!File.Exists(dstPath) && File.Exists(srcPath))
            {
                File.Copy(srcPath, dstPath, false);
                Logger.Info("[PlayniteToolkit] Migrated legacy data file: " + Path.GetFileName(srcPath));
            }
        }

        public void PullSubStoresIntoSettings(ToolkitSettings target)
        {
            if (target == null)
            {
                return;
            }

            if (_mergeState != null)
            {
                target.AutoMergeOnLibraryUpdate = _mergeState.AutoMergeOnLibraryUpdate;
                target.AutoMergeThreshold = _mergeState.AutoMergeThreshold;
                target.CandidateThreshold = _mergeState.CandidateThreshold;
            }

            if (_beatenStore != null)
            {
                AutoBeatenState bs = _beatenStore.GetState();
                if (bs != null)
                {
                    target.AutoBeatenAutoApply = bs.AutoApplyEnabled;
                    target.AutoBeatenAllowProgressionFallback = bs.AllowProgressionFallback;
                    target.AutoBeatenSyncAcrossGroups = bs.SyncAcrossDuplicateHiderGroups;
                    target.TargetBeatenStatusId = bs.TargetBeatenStatusId;
                    target.EnableCustomGroupOrder = bs.CustomGroupOrderEnabled;
                    target.CompletionStatusOrder = bs.CompletionStatusOrder != null
                        ? new List<Guid>(bs.CompletionStatusOrder)
                        : new List<Guid>();
                }
            }
            target.Normalize();
        }

        public void PersistSettingsFromSubStores()
        {
            if (_settingsVm == null || _settingsVm.Settings == null)
            {
                return;
            }
            PullSubStoresIntoSettings(_settingsVm.Settings);
            try
            {
                SavePluginSettings(_settingsVm.Settings);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] Failed to persist settings from sub-stores.");
            }
        }

        public void PersistSettingsWithoutReapply()
        {
            if (_settingsVm == null || _settingsVm.Settings == null)
            {
                return;
            }
            try
            {
                _settingsVm.Settings.Normalize();
                SavePluginSettings(_settingsVm.Settings);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] Failed persisting settings.");
            }
        }

        public void SaveAndApplySettings(ToolkitSettings settings)
        {
            if (settings == null)
            {
                return;
            }
            settings.Normalize();
            try
            {
                SavePluginSettings(settings);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit] Failed saving plugin settings.");
            }
            ApplyUnifiedSettings(settings, true);
        }

        public void ApplyUnifiedSettings(ToolkitSettings settings, bool refreshLiveViews)
        {
            if (settings == null)
            {
                return;
            }

            // 1. Sync MergeStateStore
            if (_mergeState != null)
            {
                _mergeState.AutoMergeOnLibraryUpdate = settings.AutoMergeOnLibraryUpdate;
                _mergeState.AutoMergeThreshold = settings.AutoMergeThreshold;
                _mergeState.CandidateThreshold = settings.CandidateThreshold;
            }

            // 2. Sync BeatenStateStore
            if (_beatenStore != null)
            {
                AutoBeatenState bs = _beatenStore.GetState();
                if (bs != null)
                {
                    bs.AutoApplyEnabled = settings.AutoBeatenAutoApply;
                    bs.AllowProgressionFallback = settings.AutoBeatenAllowProgressionFallback;
                    bs.SyncAcrossDuplicateHiderGroups = settings.AutoBeatenSyncAcrossGroups;
                    bs.TargetBeatenStatusId = settings.TargetBeatenStatusId;
                    bs.CustomGroupOrderEnabled = settings.EnableCustomGroupOrder;
                    bs.CompletionStatusOrder = settings.CompletionStatusOrder != null
                        ? new List<Guid>(settings.CompletionStatusOrder)
                        : new List<Guid>();
                    _beatenStore.Save();
                }
            }

            // 3. PSN Strict Match live toggle
            PsnTrophyStrictMatchPatcher.SetEnabled(settings.EnablePsnTrophyStrictMatch);

            // 3b. TrueGaming Request Throttle & Scope Filter live toggle
            TrueGamingThrottlePatcher.Configure(
                settings.EnableTrueGamingThrottle,
                settings.TrueGamingMinIntervalMs,
                settings.TrueGamingMax429Retries,
                settings.TrueGamingCooldownMinutes,
                settings.TrueGamingSkipZeroUnlocked,
                settings.TrueGamingSkipCompleted,
                settings.TrueGamingSkipTrueAchievements,
                settings.TrueGamingPreferTrueTrophies);

            // 4. CompletionStatus Group Order live toggle & rank map
            if (settings.EnableCustomGroupOrder)
            {
                CompletionStatusOrderPatcher.EnsurePatched();
            }
            CompletionStatusOrderPatcher.ApplyConfiguration(PlayniteApi, _beatenStore != null ? _beatenStore.GetState() : null);

            // 4b. DuplicateHider Same-Platform Icon Grouping & Double-Click Launch Guard live toggle
            DuplicateHiderIconOrderPatcher.Configure(settings.GroupSamePlatformIcons, settings.DisableSourceIconDoubleClickLaunch);

            // 4c. PS5 Remote Control & PSNLibrary Install Popup Suppressor live toggle
            PsnLibraryInstallPatcher.SetEnabled(settings.EnablePs5RemoteControl);

            if (refreshLiveViews)
            {
                if (!settings.AutoBeatenSyncAcrossGroups && _beatenEngine != null)
                {
                    _beatenEngine.RevertSyncedSiblingRecords();
                }
                NotifyNamesUpdated();
                if (_beatenEngine != null)
                {
                    _beatenEngine.NotifyVisualChanged();
                }
                if (_copyDiffService != null)
                {
                    _copyDiffService.RaiseUpdated();
                }
                if (_psPlusGroupService != null)
                {
                    _psPlusGroupService.RebuildCache();
                }
                DuplicateHiderIconOrderPatcher.RefreshLiveSourceSelectors();
                CompletionStatusOrderPatcher.RefreshLiveGamesView();

                if (settings.EnableAutoBeatenTracker)
                {
                    TrySubscribePlayniteAchievementsEvents();
                    if (_cacheWatcher == null)
                    {
                        StartAchievementCacheWatcher();
                    }
                    ScheduleBeatenDebouncedSync(1000);
                }
                else
                {
                    StopAchievementCacheWatcher();
                }
            }
        }

        public override ISettings GetSettings(bool firstRunSettings)
        {
            return _settingsVm;
        }

        public override UserControl GetSettingsView(bool firstRunSettings)
        {
            return new ToolkitSettingsView(_settingsVm);
        }

        public void NotifyNamesUpdated()
        {
            EventHandler handler = NamesUpdated;
            if (handler != null)
            {
                try
                {
                    handler(this, EventArgs.Empty);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "[PlayniteToolkit] Exception in NamesUpdated handler");
                }
            }
        }

        public override IEnumerable<SidebarItem> GetSidebarItems()
        {
            var items = new List<SidebarItem>();

            if (Settings == null || Settings.EnableCrossPlatformMerge)
            {
                var mergeSidebar = new SidebarItem();
                mergeSidebar.Type = SiderbarItemType.View;
                mergeSidebar.Title = "跨平台合并管理";
                mergeSidebar.Icon = CreateMergeSidebarIcon();
                mergeSidebar.Opened = delegate
                {
                    if (_sidebarMergeView == null) _sidebarMergeView = new MergeManagerView(this);
                    return _sidebarMergeView;
                };
                items.Add(mergeSidebar);
            }

            if (Settings == null || (Settings.EnablePs5RemoteControl && Settings.ShowPs5SidebarItem))
            {
                var ps5Sidebar = new SidebarItem();
                ps5Sidebar.Type = SiderbarItemType.View;
                ps5Sidebar.Title = "PS5 控制台与安装";
                ps5Sidebar.Icon = CreatePs5SidebarIcon();
                ps5Sidebar.Opened = delegate
                {
                    if (_sidebarPs5View == null) _sidebarPs5View = new Ps5ManagerView(this);
                    return _sidebarPs5View;
                };
                items.Add(ps5Sidebar);
            }

            return items;
        }

        private static UIElement CreatePs5SidebarIcon()
        {
            var canvas = new Canvas();
            canvas.Width = 24;
            canvas.Height = 24;

            var path = new System.Windows.Shapes.Path();
            path.Data = Geometry.Parse("M6,7 C3.8,7 2,8.8 2,11 L2,16.5 C2,17.9 3.1,19 4.5,19 C5.6,19 6.5,18.3 6.9,17.3 L7.8,15 L16.2,15 L17.1,17.3 C17.5,18.3 18.4,19 19.5,19 C20.9,19 22,17.9 22,16.5 L22,11 C22,8.8 20.2,7 18,7 Z M7,10 L9,10 L9,11 L10,11 L10,13 L9,13 L9,14 L7,14 L7,13 L6,13 L6,11 L7,11 Z M16.5,10 A1,1 0 1 1 16.49,10 Z M18.5,12 A1,1 0 1 1 18.49,12 Z M14.5,12 A1,1 0 1 1 14.49,12 Z");
            var binding = new Binding("Foreground");
            binding.RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1);
            path.SetBinding(System.Windows.Shapes.Shape.FillProperty, binding);

            canvas.Children.Add(path);
            return canvas;
        }

        public override IEnumerable<InstallController> GetInstallActions(GetInstallActionsArgs args)
        {
            if (args != null && args.Game != null &&
                (Settings == null || Settings.EnablePs5RemoteControl) &&
                Ps5Service.IsSupportedPsnConsoleGame(args.Game))
            {
                yield return new Ps5InstallController(args.Game, _ps5Service, PlayniteApi);
            }
        }

        public override IEnumerable<UninstallController> GetUninstallActions(GetUninstallActionsArgs args)
        {
            if (args != null && args.Game != null &&
                (Settings == null || Settings.EnablePs5RemoteControl) &&
                Ps5Service.IsSupportedPsnConsoleGame(args.Game))
            {
                yield return new Ps5UninstallController(args.Game, _ps5Service, PlayniteApi);
            }
        }

        public override IEnumerable<PlayController> GetPlayActions(GetPlayActionsArgs args)
        {
            if (args != null && args.Game != null &&
                (Settings == null || Settings.EnablePs5RemoteControl) &&
                Ps5Service.IsSupportedPsnConsoleGame(args.Game))
            {
                yield return new Ps5PlayController(args.Game, this, _ps5Service, PlayniteApi);
            }
        }

        private static UIElement CreateMergeSidebarIcon()
        {
            var canvas = new Canvas();
            canvas.Width = 24;
            canvas.Height = 24;

            var path = new System.Windows.Shapes.Path();
            path.Data = Geometry.Parse("M12,2 L2,7 L12,12 L22,7 L12,2 Z M2,12 L12,17 L22,12 L20.2,11.1 L12,15.2 L3.8,11.1 L2,12 Z M2,16.5 L12,21.5 L22,16.5 L20.2,15.6 L12,19.7 L3.8,15.6 L2,16.5 Z");
            var binding = new Binding("Foreground");
            binding.RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(Control), 1);
            path.SetBinding(System.Windows.Shapes.Shape.FillProperty, binding);

            canvas.Children.Add(path);
            return canvas;
        }

        public override Control GetGameViewControl(GetGameViewControlArgs args)
        {
            if (args == null)
            {
                return null;
            }

            if (args.Name == "TitleControl")
            {
                return new MultilingualTitleControl(this, TitleDisplayMode.OverviewTitle);
            }
            if (args.Name == "SubtitleControl")
            {
                return new MultilingualSubtitleControl(this);
            }
            if (args.Name == "ListTitleControl")
            {
                return new MultilingualTitleControl(this, TitleDisplayMode.ListTitle);
            }
            if (args.Name == "GridTitleControl")
            {
                return new MultilingualTitleControl(this, TitleDisplayMode.GridTitle);
            }
            if (args.Name == "CoverTitleControl")
            {
                return new MultilingualTitleControl(this, TitleDisplayMode.CoverTitle);
            }
            if (args.Name == "BeatenBadgeControl")
            {
                return new BeatenBadgeControl(_beatenEngine, delegate
                {
                    return Settings == null || Settings.ShowBeatenBadge;
                });
            }
            if (args.Name == "CopyDiffBadgeControl")
            {
                return new CopyDiffBadgeControl(_copyDiffService, delegate
                {
                    return Settings == null || Settings.ShowCopyDiffBadge;
                });
            }
            if (args.Name == "ListPsPlusBadgeControl")
            {
                return new PsPlusBadgeControl(_psPlusGroupService, PsPlusBadgeMode.DetailsList, delegate
                {
                    return Settings == null || Settings.ShowGroupPsPlusBadge;
                });
            }
            if (args.Name == "GridPsPlusBadgeControl")
            {
                return new PsPlusBadgeControl(_psPlusGroupService, PsPlusBadgeMode.GridCover, delegate
                {
                    return Settings == null || Settings.ShowGroupPsPlusBadge;
                });
            }
            if (args.Name == "OverviewPsPlusBadgeControl")
            {
                return new PsPlusBadgeControl(_psPlusGroupService, PsPlusBadgeMode.OverviewHeader, delegate
                {
                    return Settings == null || Settings.ShowGroupPsPlusBadge;
                });
            }
            return null;
        }

        public override void OnApplicationStarted(OnApplicationStartedEventArgs args)
        {
            base.OnApplicationStarted(args);

            ToolkitSettings s = Settings ?? new ToolkitSettings();

            // 1. Multilingual cache reload & optional CJK normalization
            _store.ReloadFromDisk();
            if (s.EnableAutoNormalizeCjkNames)
            {
                NormalizeExistingCjkGamesFromStore();
            }
            NotifyNamesUpdated();

            // 2. PSN strict match & TrueGaming throttle patch checks
            PsnTrophyStrictMatchPatcher.SetEnabled(s.EnablePsnTrophyStrictMatch);
            TrueGamingThrottlePatcher.Configure(
                s.EnableTrueGamingThrottle,
                s.TrueGamingMinIntervalMs,
                s.TrueGamingMax429Retries,
                s.TrueGamingCooldownMinutes,
                s.TrueGamingSkipZeroUnlocked,
                s.TrueGamingSkipCompleted,
                s.TrueGamingSkipTrueAchievements,
                s.TrueGamingPreferTrueTrophies);

            // 3. CompletionStatus group order patch & DuplicateHider icon grouping patch
            if (s.EnableCustomGroupOrder)
            {
                CompletionStatusOrderPatcher.EnsurePatched();
            }
            CompletionStatusOrderPatcher.ApplyConfiguration(PlayniteApi, _beatenStore.GetState());
            CompletionStatusOrderPatcher.RefreshLiveGamesView();
            DuplicateHiderIconOrderPatcher.Configure(s.GroupSamePlatformIcons, s.DisableSourceIconDoubleClickLaunch);
            DuplicateHiderIconOrderPatcher.RefreshLiveSourceSelectors();
            PsnLibraryInstallPatcher.SetEnabled(s.EnablePs5RemoteControl);

            // 4. WinCondition Auto Beaten Tracker startup sync
            if (s.EnableAutoBeatenTracker)
            {
                TrySubscribePlayniteAchievementsEvents();
                StartAchievementCacheWatcher();
                ScheduleBeatenDebouncedSync(2500);
            }
            else if (s.ShowBeatenBadge)
            {
                // Populate read-only badge cache without writing status when only badge is enabled
                ScheduleBeatenDebouncedSync(2500);
            }

            // 5. Auto-clean Demo & Bonus Content (including SKU-confirmed stealth demos) + warm up same-platform copy SKU/region/OS metadata
            if (s.EnableAutoExcludeDemos)
            {
                DemoCleanupResult cleaned = DemoExclusionEngine.ScanAndExclude(PlayniteApi, _copyDiffService, false);
                if (cleaned.RemovedCount > 0)
                {
                    Logger.Info("[PlayniteToolkit] Startup auto-removed & excluded " + cleaned.RemovedCount + " Demo/Bonus entry(ies).");
                }
            }
            if ((s.ShowCopyDiffBadge || s.EnableAutoExcludeDemos) && _copyDiffService != null)
            {
                _copyDiffService.WarmupAllDuplicatesInBackground();
            }
            if (_psPlusGroupService != null)
            {
                _psPlusGroupService.RebuildCache();
            }

            // 6. Background PS5 SSD installed games sync + LAN discovery (non-blocking)
            if (s.EnablePs5RemoteControl && s.AutoSyncPs5InstalledOnStartup)
            {
                StartPs5BackgroundSync();
            }
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            if (PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return;
            }

            ToolkitSettings s = Settings ?? new ToolkitSettings();

            // 0. Auto-clean newly synced Demo / Bonus Content entries (including SKU-confirmed stealth demos) & add to official ImportExclusions
            if (s.EnableAutoExcludeDemos)
            {
                DemoCleanupResult cleaned = DemoExclusionEngine.ScanAndExclude(PlayniteApi, _copyDiffService, false);
                if (cleaned.RemovedCount > 0)
                {
                    Logger.Info("[PlayniteToolkit] OnLibraryUpdated auto-removed & excluded " + cleaned.RemovedCount + " Demo/Bonus entry(ies).");
                }
            }
            if ((s.ShowCopyDiffBadge || s.EnableAutoExcludeDemos) && _copyDiffService != null)
            {
                _copyDiffService.WarmupAllDuplicatesInBackground();
            }
            if (_psPlusGroupService != null)
            {
                _psPlusGroupService.RebuildCache();
            }
            if (s.EnablePs5RemoteControl && s.AutoSyncPs5InstalledOnLibraryUpdate)
            {
                StartPs5BackgroundSync();
            }

            // Auto Beaten Tracker debounced sync
            if (s.EnableAutoBeatenTracker || s.ShowBeatenBadge)
            {
                ScheduleBeatenDebouncedSync(2500);
            }

            // Pass 1 (instant, zero network): normalize newly synced CJK-named games already in local names.json
            if (s.EnableAutoNormalizeCjkNames)
            {
                int instantNormalized = NormalizeExistingCjkGamesFromStore();
                if (instantNormalized > 0)
                {
                    Logger.Info("[PlayniteToolkit] Instantly normalized " + instantNormalized + " CJK game name(s) from local cache.");
                    NotifyNamesUpdated();
                }
            }

            bool shouldFetch = s.EnableMultilingualAutoFetch;
            bool shouldAutoMerge = s.EnableCrossPlatformMerge && _mergeState != null && _mergeState.AutoMergeOnLibraryUpdate;

            if (!shouldFetch)
            {
                if (shouldAutoMerge)
                {
                    int autoMerged = RunHighConfidenceAutoMerge();
                    if (autoMerged > 0)
                    {
                        Logger.Info("[PlayniteToolkit] Auto-merged " + autoMerged + " high-confidence cross-platform group(s).");
                    }
                }
                return;
            }

            if (Interlocked.CompareExchange(ref _isAutoFetching, 1, 0) != 0)
            {
                return;
            }

            List<Game> candidates = new List<Game>();
            try
            {
                foreach (Game game in PlayniteApi.Database.Games)
                {
                    if (game == null || string.IsNullOrWhiteSpace(game.Name))
                    {
                        continue;
                    }
                    bool isCjk = NameUtils.ContainsCjk(game.Name);
                    if (game.Hidden && (!isCjk || IsGiveawayCategory(game)))
                    {
                        continue;
                    }
                    if (_store.HasEntryForGame(game))
                    {
                        continue;
                    }

                    bool alreadyTried;
                    lock (_autoFetchLock)
                    {
                        alreadyTried = _autoFetchAttempted.Contains(game.Id);
                    }
                    if (alreadyTried)
                    {
                        continue;
                    }

                    candidates.Add(game);
                    if (candidates.Count >= MaxAutoFetchPerUpdate)
                    {
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                Interlocked.Exchange(ref _isAutoFetching, 0);
                Logger.Warn(ex, "[PlayniteToolkit] Failed to snapshot games in OnLibraryUpdated");
                return;
            }

            if (candidates.Count == 0)
            {
                Interlocked.Exchange(ref _isAutoFetching, 0);
                if (shouldAutoMerge)
                {
                    int autoMergedEarly = RunHighConfidenceAutoMerge();
                    if (autoMergedEarly > 0)
                    {
                        Logger.Info("[PlayniteToolkit] Auto-merged " + autoMergedEarly + " high-confidence cross-platform group(s).");
                    }
                }
                return;
            }

            CancellationToken ct = _pluginCts.Token;
            Task.Run(async delegate
            {
                int updatedCount = 0;
                int normalizedCount = 0;
                int unsavedCount = 0;
                var toNormalize = new List<Game>();
                try
                {
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            break;
                        }

                        Game game = candidates[i];
                        lock (_autoFetchLock)
                        {
                            _autoFetchAttempted.Add(game.Id);
                        }

                        if (_store.IsManual(game.Id) || _store.HasEntryForGame(game))
                        {
                            continue;
                        }

                        try
                        {
                            GameNameEntry fetched = await BilingualNameFetcher.FetchForGameAsync(game, ct).ConfigureAwait(false);
                            if (fetched != null)
                            {
                                EnsureChinesePreserved(game.Name, fetched);
                                if (_store.UpsertAutoEntry(game, fetched, false))
                                {
                                    updatedCount++;
                                    unsavedCount++;
                                    if (Settings != null && Settings.EnableAutoNormalizeCjkNames &&
                                        NameUtils.NeedsEnglishNameNormalization(game.Name, fetched.EnName))
                                    {
                                        toNormalize.Add(game);
                                    }
                                    if (unsavedCount >= 5)
                                    {
                                        _store.FlushToDisk();
                                        unsavedCount = 0;
                                    }
                                }
                            }
                        }
                        catch (OperationCanceledException)
                        {
                            break;
                        }
                        catch (Exception ex)
                        {
                            Logger.Debug("[PlayniteToolkit] Auto-fetch failed for " + game.Name + ": " + ex.Message);
                        }

                        if (i + 1 < candidates.Count && !ct.IsCancellationRequested)
                        {
                            try
                            {
                                await Task.Delay(FetchDelayMs, ct).ConfigureAwait(false);
                            }
                            catch (TaskCanceledException)
                            {
                                break;
                            }
                        }
                    }

                    if (unsavedCount > 0)
                    {
                        _store.FlushToDisk();
                    }

                    if (toNormalize.Count > 0 && !ct.IsCancellationRequested)
                    {
                        normalizedCount = ApplyEnglishNameUpdatesOnUiThread(toNormalize);
                    }

                    if (updatedCount > 0 || normalizedCount > 0)
                    {
                        Logger.Info("[PlayniteToolkit] Auto-fetched " + updatedCount + " game(s) and normalized " + normalizedCount + " CJK Game.Name(s) to English.");
                        NotifyNamesUpdated();
                    }

                    if (!ct.IsCancellationRequested && Settings != null && Settings.EnableCrossPlatformMerge &&
                        _mergeState != null && _mergeState.AutoMergeOnLibraryUpdate)
                    {
                        int autoMerged = RunHighConfidenceAutoMerge();
                        if (autoMerged > 0)
                        {
                            Logger.Info("[PlayniteToolkit] Auto-merged " + autoMerged + " high-confidence cross-platform group(s).");
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit] Unexpected error during OnLibraryUpdated background fetch");
                }
                finally
                {
                    Interlocked.Exchange(ref _isAutoFetching, 0);
                }
            });
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            ToolkitSettings s = Settings ?? new ToolkitSettings();
            if (s.EnableAutoBeatenTracker || s.ShowBeatenBadge)
            {
                ScheduleBeatenDebouncedSync(5000);
            }
        }

        public override void OnApplicationStopped(OnApplicationStoppedEventArgs args)
        {
            CleanupAll();
        }

        public override void Dispose()
        {
            CleanupAll();
            base.Dispose();
        }

        public int RunHighConfidenceAutoMerge()
        {
            if (_dhBridge == null || !_dhBridge.IsAvailable || PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return 0;
            }

            try
            {
                int threshold = _mergeState != null ? _mergeState.AutoMergeThreshold : 95;
                List<MergedGroupSnapshot> activeGroups = _dhBridge.GetActiveGroups();
                HashSet<Guid> ignored = _dhBridge.GetIgnoredGameIds();

                List<MergeCandidateGroup> candidates = MergeMatcher.FindCandidateGroups(
                    PlayniteApi.Database.Games,
                    _store,
                    _mergeState,
                    activeGroups,
                    ignored,
                    threshold);

                int mergedCount = 0;
                for (int i = 0; i < candidates.Count; i++)
                {
                    MergeCandidateGroup cand = candidates[i];
                    if (cand.BestScore < threshold || cand.Games.Count < 2) continue;

                    var ids = new List<Guid>(cand.Games.Count);
                    for (int k = 0; k < cand.Games.Count; k++) ids.Add(cand.Games[k].Id);

                    string err;
                    if (_dhBridge.MergeGames(cand.ProposedName, ids, out err))
                    {
                        mergedCount++;
                    }
                }
                return mergedCount;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit] Failed during high-confidence auto-merge");
                return 0;
            }
        }

        public override IEnumerable<MainMenuItem> GetMainMenuItems(GetMainMenuItemsArgs args)
        {
            var items = new List<MainMenuItem>();

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "打开统一设置 (功能开关与排序)...",
                Action = delegate { OpenSettingsView(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "跨平台合并：打开合并管理窗口...",
                Action = delegate { OpenMergeManagerWindow(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "通关追踪：打开 WinCondition 审计窗口...",
                Action = delegate { OpenAuditWindow(0); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "分组排序：自定义完成状态分组顺序...",
                Action = delegate { OpenAuditWindow(3); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "通关追踪：立即扫描 WinCondition 并同步",
                Action = delegate { RunBeatenScanWithFeedback(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "多语言：补全缺失的多语言名称",
                Action = delegate { FetchMissingNamesWithProgress(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "多语言：规范化中文主名为英文",
                Action = delegate { NormalizeAllCjkGameNamesWithFeedback(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "多语言：重新加载本地名称缓存",
                Action = delegate { ReloadCacheAndNotify(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "PSN 奖杯：查看严格匹配补丁状态",
                Action = delegate
                {
                    if (Settings == null || Settings.EnablePsnTrophyStrictMatch)
                    {
                        PsnTrophyStrictMatchPatcher.TryPatchLoadedAssemblies();
                    }
                    PlayniteApi.Dialogs.ShowMessage(PsnTrophyStrictMatchPatcher.GetStatusSummary(true), "Playnite Toolkit — PSN 奖杯严格匹配");
                }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "TrueGaming：查看请求限流与跳过统计",
                Action = delegate
                {
                    if (Settings == null || Settings.EnableTrueGamingThrottle)
                    {
                        TrueGamingThrottlePatcher.TryPatchLoadedAssemblies();
                    }
                    PlayniteApi.Dialogs.ShowMessage(TrueGamingThrottlePatcher.GetStatusSummary(true), "Playnite Toolkit — TrueGaming 请求限流");
                }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "库清理：立即扫描并删除排除 Demo / 附赠内容",
                Action = delegate { RunDemoCleanupWithFeedback(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "PS5 控制：打开 PS5 控制台与安装管理窗口...",
                Action = delegate { OpenPs5ManagerWindow(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "PS5 控制：立即同步 PS5 已安装游戏到 Playnite",
                Action = delegate { RunPs5SyncWithFeedback(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "PS5 控制：云端 / 局域网唤醒主机开机",
                Action = delegate { RunPs5WakeWithFeedback(); }
            });

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = "PS5 控制：云端让主机进入待机休眠 (Rest Mode)",
                Action = delegate { RunPs5RestModeWithFeedback(); }
            });

            return items;
        }

        public override IEnumerable<GameMenuItem> GetGameMenuItems(GetGameMenuItemsArgs args)
        {
            var items = new List<GameMenuItem>();
            if (args == null || args.Games == null || args.Games.Count == 0)
            {
                return items;
            }

            if (args.Games.Count == 1)
            {
                items.Add(new GameMenuItem
                {
                    MenuSection = "Playnite Toolkit",
                    Description = "编辑多语言名称 / 别名...",
                    Action = delegate(GameMenuItemActionArgs actionArgs)
                    {
                        if (actionArgs != null && actionArgs.Games != null && actionArgs.Games.Count > 0)
                        {
                            EditMultilingualNameDialog.Show(this, actionArgs.Games[0]);
                        }
                    }
                });
            }

            items.Add(new GameMenuItem
            {
                MenuSection = "Playnite Toolkit",
                Description = "在线重新拉取多语言名称",
                Action = delegate(GameMenuItemActionArgs actionArgs)
                {
                    if (actionArgs != null && actionArgs.Games != null && actionArgs.Games.Count > 0)
                    {
                        FetchGamesWithProgress(actionArgs.Games, true);
                    }
                }
            });

            if ((Settings == null || Settings.EnablePs5RemoteControl) &&
                args.Games.Any(g => Ps5Service.IsSupportedPsnConsoleGame(g)))
            {
                if (args.Games.Count == 1 && args.Games[0].IsInstalled)
                {
                    Game targetGame = args.Games[0];
                    items.Add(new GameMenuItem
                    {
                        MenuSection = "Playnite Toolkit",
                        Description = "PS5：在主机上直接启动游戏 (Play on Console)",
                        Action = delegate { RunPs5CloudLaunchWithFeedback(targetGame); }
                    });
                }
                items.Add(new GameMenuItem
                {
                    MenuSection = "Playnite Toolkit",
                    Description = "PS5：打开控制台与存储管理...",
                    Action = delegate { OpenPs5ManagerWindow(); }
                });
                items.Add(new GameMenuItem
                {
                    MenuSection = "Playnite Toolkit",
                    Description = "PS5：立即同步已安装状态到 Playnite",
                    Action = delegate { RunPs5SyncWithFeedback(); }
                });
            }

            return items;
        }

        private void StartPs5BackgroundSync()
        {
            if (_ps5Service == null || !_ps5Service.AuthProvider.HasCredentialSource()) return;
            CancellationToken ct = _pluginCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    await Task.Delay(3500, ct).ConfigureAwait(false);
                    await _ps5Service.SyncInstalledGamesAsync(ct).ConfigureAwait(false);
                    await _ps5Service.RefreshLanStatusAsync(ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Logger.Debug("[PlayniteToolkit:PS5] Background sync skipped/failed: " + ex.Message);
                }
            });
        }

        public void OpenPs5ManagerWindow()
        {
            if (PlayniteApi == null || PlayniteApi.Dialogs == null) return;
            var options = new WindowCreationOptions();
            options.ShowMinimizeButton = true;
            options.ShowMaximizeButton = true;
            options.ShowCloseButton = true;

            Window win = PlayniteApi.Dialogs.CreateWindow(options);
            win.Title = "PS5 控制台与安装管理 (Playnite Toolkit)";
            win.Width = 1020;
            win.Height = 720;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            try
            {
                Window owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
                if (owner != null) win.Owner = owner;
            }
            catch { }
            win.Content = new Ps5ManagerView(this);
            win.ShowDialog();
        }

        public void RunPs5SyncWithFeedback()
        {
            if (_ps5Service == null) return;
            Ps5SyncResult res = null;
            var opts = new GlobalProgressOptions("正在连接 PSN 同步 PS5 已安装游戏与占用空间...", true);
            opts.IsIndeterminate = true;
            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs pArgs)
            {
                res = _ps5Service.SyncInstalledGamesAsync(pArgs.CancelToken).GetAwaiter().GetResult();
            }, opts);

            if (res == null) return;
            if (!res.Success)
            {
                PlayniteApi.Dialogs.ShowErrorMessage("同步 PS5 已安装游戏失败：\r\n" + res.ErrorMessage, "Playnite Toolkit — PS5 同步");
                return;
            }

            string msg = string.Format(
                "已同步主机：{0}\r\n" +
                "• PS5 SSD 已安装总数：{1} 款（共占用 {2}）\r\n" +
                "• 匹配到 Playnite 库中游戏：{3} 款\r\n" +
                "• 本次新增标记「已安装」：{4} 款\r\n" +
                "• 本次标记「未安装」：{5} 款\r\n" +
                "• 更新磁盘占用体积：{6} 款",
                res.DeviceName,
                res.DeviceInstalledTotal,
                Ps5FormatHelper.FormatBytes(res.DeviceInstalledBytes),
                res.MatchedPlayniteInstalled,
                res.NewlyMarkedInstalled,
                res.NewlyMarkedUninstalled,
                res.UpdatedSizeCount);
            PlayniteApi.Dialogs.ShowMessage(msg, "Playnite Toolkit — PS5 同步完成");
        }

        public void RunPs5WakeWithFeedback()
        {
            if (_ps5Service == null) return;
            string resultMsg = null;
            string err = null;
            var opts = new GlobalProgressOptions("正在通过 PSN 云端唤醒 PS5 主机...", true);
            opts.IsIndeterminate = true;
            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs pArgs)
            {
                try
                {
                    resultMsg = _ps5Service.WakeConsoleSmartAsync(20, pArgs.CancelToken).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
            }, opts);

            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage("唤醒 PS5 失败：\r\n" + err, "Playnite Toolkit — PS5 唤醒");
                return;
            }
            if (!string.IsNullOrEmpty(resultMsg))
            {
                PlayniteApi.Dialogs.ShowMessage(resultMsg, "Playnite Toolkit — PS5 唤醒");
            }
        }

        public void RunPs5RestModeWithFeedback()
        {
            if (_ps5Service == null) return;
            MessageBoxResult confirm = PlayniteApi.Dialogs.ShowMessage(
                "确定通过 PSN 云端让 " + _ps5Service.GetSelectedDeviceDisplayName() + " 进入待机休眠（Rest Mode）吗？",
                "Playnite Toolkit — PS5 待机休眠确认",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            string resultMsg = null;
            string err = null;
            var opts = new GlobalProgressOptions("正在通过 PSN 云端发送待机休眠指令...", true);
            opts.IsIndeterminate = true;
            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs pArgs)
            {
                try
                {
                    resultMsg = _ps5Service.PutConsoleToRestModeAsync(pArgs.CancelToken).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
            }, opts);

            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage("待机休眠失败：\r\n" + err, "Playnite Toolkit — PS5 休眠");
                return;
            }
            if (!string.IsNullOrEmpty(resultMsg))
            {
                PlayniteApi.Dialogs.ShowMessage(resultMsg, "Playnite Toolkit — PS5 休眠");
            }
        }

        public void RunPs5CloudLaunchWithFeedback(Game game)
        {
            if (_ps5Service == null || game == null) return;
            Ps5CanCommandStatus st = null;
            string err = null;
            var opts = new GlobalProgressOptions("正在通过 PSN 云端唤醒 PS5 并启动《" + game.Name + "》...", true);
            opts.IsIndeterminate = true;
            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs pArgs)
            {
                try
                {
                    st = _ps5Service.LaunchGameOnConsoleAsync(game.GameId, true, pArgs.CancelToken).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    err = ex.Message;
                }
            }, opts);

            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage("云端启动游戏失败：\r\n" + err, "Playnite Toolkit — 在 PS5 上游玩");
                return;
            }
            if (st != null && st.IsSucceeded)
            {
                PlayniteApi.Dialogs.ShowMessage("《" + game.Name + "》已在 " + _ps5Service.GetSelectedDeviceDisplayName() + " 上启动！", "Playnite Toolkit — 在 PS5 上游玩");
            }
            else
            {
                string detail = st != null && !string.IsNullOrEmpty(st.ErrorMessage) ? st.ErrorMessage : (st != null ? st.CommandResult : "未知");
                PlayniteApi.Dialogs.ShowErrorMessage("启动指令未完成：" + detail, "Playnite Toolkit — 在 PS5 上游玩");
            }
        }

        public void RunDemoCleanupWithFeedback()
        {
            DemoCleanupResult res = DemoExclusionEngine.ScanAndExclude(PlayniteApi, _copyDiffService, false);
            if (res.RemovedCount == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("当前游戏库中没有检测到需要清理的 Demo / 试玩版 / 附赠内容。", "Playnite Toolkit — Demo 自动清理");
                return;
            }

            string msg = string.Format(
                "已删除 {0} 个 Demo / 附赠内容条目，并新增 {1} 条官方导入排除规则（后续同步不再重新导入）：\r\n\r\n• {2}",
                res.RemovedCount,
                res.AddedExclusionsCount,
                string.Join("\r\n• ", res.RemovedDescriptions.ToArray()));
            PlayniteApi.Dialogs.ShowMessage(msg, "Playnite Toolkit — Demo 自动清理");
        }

        public void RunBeatenScanWithFeedback()
        {
            bool allowAutoApply = Settings == null || (Settings.EnableAutoBeatenTracker && Settings.AutoBeatenAutoApply);
            SyncRunSummary summary = _beatenEngine.EvaluateAndSync(allowAutoApply, null, null);
            string msg;
            if (!string.IsNullOrEmpty(summary.ErrorMessage))
            {
                msg = "扫描失败：" + summary.ErrorMessage;
            }
            else
            {
                msg =
                    "扫描完成（纯 WinCondition 结构化标签模式）：\r\n" +
                    "• 含 WinCondition 标签游戏数：" + summary.GamesWithWinConditionMetadata + "\r\n" +
                    "• 已解锁命中游戏数：" + summary.TotalMatchedGames + "\r\n" +
                    "• 本次新增标记为已通关：" + summary.NewlyMarkedCount + "\r\n" +
                    "• 已是 Completed 保护跳过：" + summary.SkippedCompletedCount + "\r\n" +
                    "• 已是已通关跳过：" + summary.SkippedAlreadyBeatenCount;
            }
            PlayniteApi.Dialogs.ShowMessage(msg, "Playnite Toolkit — WinCondition 通关追踪");
        }

        public void OpenAuditWindow(int initialTabIndex)
        {
            try
            {
                BeatenAuditWindow.Show(PlayniteApi, _beatenStore, _beatenEngine, initialTabIndex, PersistSettingsFromSubStores);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[PlayniteToolkit] Failed to open audit window.");
                PlayniteApi.Dialogs.ShowErrorMessage("打开审计窗口失败：" + ex.Message, "Playnite Toolkit");
            }
        }

        public void OpenMergeManagerWindow()
        {
            if (PlayniteApi == null || PlayniteApi.Dialogs == null) return;
            var options = new WindowCreationOptions();
            options.ShowMinimizeButton = true;
            options.ShowMaximizeButton = true;
            options.ShowCloseButton = true;

            Window win = PlayniteApi.Dialogs.CreateWindow(options);
            win.Title = "跨平台合并管理 (Playnite Toolkit)";
            win.Width = 1040;
            win.Height = 740;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            try
            {
                Window owner = PlayniteApi.Dialogs.GetCurrentAppWindow();
                if (owner != null) win.Owner = owner;
            }
            catch { }
            win.Content = new MergeManagerView(this);
            win.ShowDialog();
        }

        public void FetchMissingNamesWithProgress()
        {
            if (PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return;
            }

            List<Game> missingGames = PlayniteApi.Database.Games
                .Where(g => g != null && !g.Hidden && !string.IsNullOrWhiteSpace(g.Name) && !_store.HasEntryForGame(g))
                .ToList();

            if (missingGames.Count == 0)
            {
                PlayniteApi.Dialogs.ShowMessage("所有可见游戏均已存在多语言名称记录。", "Playnite Toolkit");
                return;
            }

            FetchGamesWithProgress(missingGames, false);
        }

        private void FetchGamesWithProgress(IList<Game> targetGames, bool forceRefetch)
        {
            if (targetGames == null || targetGames.Count == 0)
            {
                return;
            }

            int updatedCount = 0;
            int normalizedCount = 0;
            int notFoundCount = 0;
            int skippedManualCount = 0;
            bool wasCanceled = false;
            var toNormalize = new List<Game>();

            var progressOptions = new GlobalProgressOptions("正在获取多语言游戏名称...", true);
            progressOptions.IsIndeterminate = false;

            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs progressArgs)
            {
                progressArgs.ProgressMaxValue = targetGames.Count;
                progressArgs.CurrentProgressValue = 0;
                int unsavedCount = 0;

                for (int i = 0; i < targetGames.Count; i++)
                {
                    if (progressArgs.CancelToken.IsCancellationRequested)
                    {
                        wasCanceled = true;
                        break;
                    }

                    Game game = targetGames[i];
                    if (game == null || string.IsNullOrWhiteSpace(game.Name))
                    {
                        progressArgs.CurrentProgressValue = i + 1;
                        continue;
                    }

                    progressArgs.Text = string.Format("正在匹配 ({0}/{1}): {2}", i + 1, targetGames.Count, game.Name);

                    if (_store.IsManual(game.Id))
                    {
                        skippedManualCount++;
                        progressArgs.CurrentProgressValue = i + 1;
                        continue;
                    }

                    if (!forceRefetch && _store.HasEntryForGame(game))
                    {
                        progressArgs.CurrentProgressValue = i + 1;
                        continue;
                    }

                    try
                    {
                        GameNameEntry fetched = BilingualNameFetcher
                            .FetchForGameAsync(game, progressArgs.CancelToken)
                            .GetAwaiter()
                            .GetResult();

                        if (fetched != null)
                        {
                            EnsureChinesePreserved(game.Name, fetched);
                            if (_store.UpsertAutoEntry(game, fetched, false))
                            {
                                updatedCount++;
                                unsavedCount++;
                                if ((Settings == null || Settings.EnableAutoNormalizeCjkNames) &&
                                    NameUtils.NeedsEnglishNameNormalization(game.Name, fetched.EnName))
                                {
                                    toNormalize.Add(game);
                                }
                                if (unsavedCount >= 10)
                                {
                                    _store.FlushToDisk();
                                    unsavedCount = 0;
                                }
                            }
                            else
                            {
                                notFoundCount++;
                            }
                        }
                        else
                        {
                            notFoundCount++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        wasCanceled = true;
                        break;
                    }
                    catch (Exception ex)
                    {
                        notFoundCount++;
                        Logger.Warn(ex, "[PlayniteToolkit] Failed to fetch name for " + game.Name);
                    }

                    progressArgs.CurrentProgressValue = i + 1;

                    if (i + 1 < targetGames.Count && !progressArgs.CancelToken.IsCancellationRequested)
                    {
                        try
                        {
                            Task.Delay(FetchDelayMs, progressArgs.CancelToken).GetAwaiter().GetResult();
                        }
                        catch (TaskCanceledException)
                        {
                            wasCanceled = true;
                            break;
                        }
                    }
                }

                if (unsavedCount > 0)
                {
                    _store.FlushToDisk();
                }
            }, progressOptions);

            if (toNormalize.Count > 0)
            {
                normalizedCount = ApplyEnglishNameUpdatesOnUiThread(toNormalize);
            }

            if (updatedCount > 0 || normalizedCount > 0)
            {
                NotifyNamesUpdated();
            }

            var lines = new List<string>();
            lines.Add(wasCanceled ? "多语言名称获取已取消。" : "多语言名称获取完成。");
            lines.Add("成功更新多语言记录: " + updatedCount + " 个");
            if (normalizedCount > 0)
            {
                lines.Add("自动规范化英文主名: " + normalizedCount + " 个（中文名已保留在副标题与搜索中）");
            }
            lines.Add("未匹配: " + notFoundCount + " 个");
            if (skippedManualCount > 0)
            {
                lines.Add("跳过手动编辑: " + skippedManualCount + " 个（如需覆盖请在编辑窗口中使用在线自动匹配）");
            }

            PlayniteApi.Dialogs.ShowMessage(string.Join(Environment.NewLine, lines.ToArray()), "Playnite Toolkit");
        }

        private static void EnsureChinesePreserved(string originalGameName, GameNameEntry entry)
        {
            if (entry == null || string.IsNullOrWhiteSpace(originalGameName))
            {
                return;
            }
            if (string.IsNullOrWhiteSpace(entry.ZhName) && NameUtils.ContainsCjk(originalGameName))
            {
                string cleanedZh = NameUtils.CleanGameTitleForQuery(originalGameName);
                entry.ZhName = !string.IsNullOrEmpty(cleanedZh) ? cleanedZh : originalGameName.Trim();
            }
        }

        private static bool IsGiveawayCategory(Game game)
        {
            if (game == null || game.Categories == null)
            {
                return false;
            }
            for (int i = 0; i < game.Categories.Count; i++)
            {
                Category cat = game.Categories[i];
                if (cat != null && !string.IsNullOrEmpty(cat.Name))
                {
                    string n = cat.Name.Trim();
                    if (string.Equals(n, "喜加一", StringComparison.Ordinal) ||
                        string.Equals(n, "Freebies", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Giveaway", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Giveaways", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        public int NormalizeExistingCjkGamesFromStore()
        {
            if (PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return 0;
            }

            var toUpdate = new List<Game>();
            bool storeTouched = false;

            try
            {
                foreach (Game game in PlayniteApi.Database.Games)
                {
                    if (game == null || string.IsNullOrWhiteSpace(game.Name))
                    {
                        continue;
                    }
                    if (!NameUtils.ContainsCjk(game.Name))
                    {
                        continue;
                    }
                    if (game.Hidden && IsGiveawayCategory(game))
                    {
                        continue;
                    }

                    GameNameEntry entry = _store.ResolveEntry(game);
                    if (entry == null || !NameUtils.NeedsEnglishNameNormalization(game.Name, entry.EnName))
                    {
                        continue;
                    }

                    EnsureChinesePreserved(game.Name, entry);
                    if (!entry.Manual)
                    {
                        if (_store.UpsertAutoEntry(game, entry, false))
                        {
                            storeTouched = true;
                        }
                    }

                    toUpdate.Add(game);
                }

                if (storeTouched)
                {
                    _store.FlushToDisk();
                }

                if (toUpdate.Count == 0)
                {
                    return 0;
                }

                return ApplyEnglishNameUpdatesOnUiThread(toUpdate);
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit] Error while normalizing CJK game names from store");
                return 0;
            }
        }

        public bool SyncSingleGameNameToEnglish(Game game, string enName)
        {
            if (game == null || PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return false;
            }

            string cleanEn = NameUtils.TrimOrNull(enName);
            if (string.IsNullOrEmpty(cleanEn) || NameUtils.ContainsCjk(cleanEn))
            {
                return false;
            }
            if (string.Equals(NameUtils.TrimOrNull(game.Name), cleanEn, StringComparison.Ordinal))
            {
                return false;
            }

            game.Name = cleanEn;
            PlayniteApi.Database.Games.Update(game);
            return true;
        }

        private int ApplyEnglishNameUpdatesOnUiThread(IList<Game> candidates)
        {
            if (candidates == null || candidates.Count == 0 || PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return 0;
            }

            int updated = 0;
            Action work = delegate
            {
                var batch = new List<Game>();
                for (int i = 0; i < candidates.Count; i++)
                {
                    Game g = candidates[i];
                    if (g == null || string.IsNullOrWhiteSpace(g.Name))
                    {
                        continue;
                    }
                    GameNameEntry entry = _store.ResolveEntry(g);
                    if (entry == null || !NameUtils.NeedsEnglishNameNormalization(g.Name, entry.EnName))
                    {
                        continue;
                    }
                    g.Name = entry.EnName.Trim();
                    batch.Add(g);
                }

                if (batch.Count > 0)
                {
                    IDisposable buffer = null;
                    try
                    {
                        buffer = PlayniteApi.Database.BufferedUpdate();
                        PlayniteApi.Database.Games.Update(batch);
                        updated = batch.Count;
                    }
                    finally
                    {
                        if (buffer != null)
                        {
                            buffer.Dispose();
                        }
                    }
                }
            };

            Application app = Application.Current;
            if (app != null && app.Dispatcher != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.Invoke(work);
            }
            else
            {
                work();
            }

            return updated;
        }

        public void NormalizeAllCjkGameNamesWithFeedback()
        {
            int count = NormalizeExistingCjkGamesFromStore();
            if (count > 0)
            {
                NotifyNamesUpdated();
                PlayniteApi.Dialogs.ShowMessage(
                    string.Format("已将 {0} 款中文名游戏的主名规范化为英文（中文名保留在副标题与多语言搜索中，DuplicateHider 会自动重新合并）。", count),
                    "Playnite Toolkit");
            }
            else
            {
                PlayniteApi.Dialogs.ShowMessage("当前没有需要规范化为英文的中文名游戏。", "Playnite Toolkit");
            }
        }

        public void ReloadCacheAndNotify()
        {
            _store.ReloadFromDisk();
            lock (_autoFetchLock)
            {
                _autoFetchAttempted.Clear();
            }
            NotifyNamesUpdated();

            int byIdCount;
            int byNormCount;
            _store.GetCounts(out byIdCount, out byNormCount);
            PlayniteApi.Dialogs.ShowMessage(
                string.Format("已重新加载本地名称缓存。\n按游戏 ID 映射: {0} 条\n按规范化名称映射: {1} 条", byIdCount, byNormCount),
                "Playnite Toolkit");
        }

        private void RegisterAssemblyHooks()
        {
            if (_assemblyHooksRegistered)
            {
                return;
            }
            AppDomain.CurrentDomain.AssemblyResolve += OnAssemblyResolve;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            _assemblyHooksRegistered = true;
        }

        private Assembly OnAssemblyResolve(object sender, ResolveEventArgs args)
        {
            try
            {
                var requested = new AssemblyName(args.Name);
                if (string.Equals(requested.Name, "0Harmony", StringComparison.OrdinalIgnoreCase))
                {
                    Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
                    for (int i = 0; i < loaded.Length; i++)
                    {
                        try
                        {
                            if (string.Equals(loaded[i].GetName().Name, "0Harmony", StringComparison.OrdinalIgnoreCase))
                            {
                                return loaded[i];
                            }
                        }
                        catch { }
                    }

                    string candidate = Path.Combine(_pluginDir, "0Harmony.dll");
                    if (File.Exists(candidate))
                    {
                        return Assembly.LoadFrom(candidate);
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] AssemblyResolve failed for " + args.Name);
            }
            return null;
        }

        private void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            if (args != null && args.LoadedAssembly != null)
            {
                PsnTrophyStrictMatchPatcher.OnAssemblyLoaded(args.LoadedAssembly);
                TrueGamingThrottlePatcher.OnAssemblyLoaded(args.LoadedAssembly);
                DuplicateHiderIconOrderPatcher.OnAssemblyLoaded(args.LoadedAssembly);
                PsnLibraryInstallPatcher.OnAssemblyLoaded(args.LoadedAssembly);
            }
        }

        private void OnDemoSkuDiscovered(object sender, EventArgs args)
        {
            if (_disposed)
            {
                return;
            }
            ToolkitSettings s = Settings;
            if (s != null && !s.EnableAutoExcludeDemos)
            {
                return;
            }

            Action work = delegate
            {
                if (_disposed) return;
                try
                {
                    DemoCleanupResult cleaned = DemoExclusionEngine.ScanAndExclude(PlayniteApi, _copyDiffService, false);
                    if (cleaned.RemovedCount > 0)
                    {
                        Logger.Info("[PlayniteToolkit] Auto-removed & excluded " + cleaned.RemovedCount + " stealth Demo entry(ies) discovered via SKU metadata.");
                        if (_copyDiffService != null) _copyDiffService.RaiseUpdated();
                        if (_psPlusGroupService != null) _psPlusGroupService.RebuildCache();
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit] OnDemoSkuDiscovered cleanup failed.");
                }
            };

            if (Application.Current != null && Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.BeginInvoke(work);
            }
            else
            {
                work();
            }
        }

        private void ScheduleBeatenDebouncedSync(int delayMs)
        {
            lock (_timerLock)
            {
                if (_disposed)
                {
                    return;
                }

                if (_beatenDebounceTimer == null)
                {
                    _beatenDebounceTimer = new Timer(OnBeatenDebounceTimerElapsed, null, delayMs, Timeout.Infinite);
                }
                else
                {
                    _beatenDebounceTimer.Change(delayMs, Timeout.Infinite);
                }
            }
        }

        private void OnBeatenDebounceTimerElapsed(object stateObj)
        {
            if (_disposed)
            {
                return;
            }

            try
            {
                ToolkitSettings s = Settings ?? new ToolkitSettings();
                if (!s.EnableAutoBeatenTracker && !s.ShowBeatenBadge)
                {
                    return;
                }

                if (s.EnableAutoBeatenTracker && !_paEventsSubscribed)
                {
                    TrySubscribePlayniteAchievementsEvents();
                }

                bool allowAutoApply = s.EnableAutoBeatenTracker && s.AutoBeatenAutoApply;
                Action work = delegate
                {
                    try
                    {
                        _beatenEngine.EvaluateAndSync(allowAutoApply, null, null);
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "[PlayniteToolkit] Background WinCondition sync failed.");
                    }
                };

                if (Application.Current != null && Application.Current.Dispatcher != null)
                {
                    Application.Current.Dispatcher.BeginInvoke(work);
                }
                else
                {
                    work();
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] OnBeatenDebounceTimerElapsed error.");
            }
        }

        private void StartAchievementCacheWatcher()
        {
            try
            {
                if (_cacheWatcher != null)
                {
                    return;
                }

                string paDir = Path.Combine(PlayniteApi.Paths.ExtensionsDataPath, SqliteWinConditionReader.PlayniteAchievementsExtId);
                if (!Directory.Exists(paDir))
                {
                    return;
                }

                _cacheWatcher = new FileSystemWatcher(paDir, "achievement_cache.db*")
                {
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.CreationTime,
                    IncludeSubdirectories = false,
                    EnableRaisingEvents = true
                };
                _cacheWatcher.Changed += OnCacheFileChanged;
                _cacheWatcher.Created += OnCacheFileChanged;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] Could not start FileSystemWatcher for achievement_cache.db.");
            }
        }

        private void StopAchievementCacheWatcher()
        {
            if (_cacheWatcher != null)
            {
                try
                {
                    _cacheWatcher.EnableRaisingEvents = false;
                    _cacheWatcher.Dispose();
                }
                catch { }
                _cacheWatcher = null;
            }
        }

        private void OnCacheFileChanged(object sender, FileSystemEventArgs e)
        {
            ToolkitSettings s = Settings;
            if (s != null && !s.EnableAutoBeatenTracker && !s.ShowBeatenBadge)
            {
                return;
            }
            ScheduleBeatenDebouncedSync(4000);
        }

        private void TrySubscribePlayniteAchievementsEvents()
        {
            if (_paEventsSubscribed || PlayniteApi == null || PlayniteApi.Addons == null || PlayniteApi.Addons.Plugins == null)
            {
                return;
            }

            try
            {
                Plugin pa = null;
                foreach (Plugin p in PlayniteApi.Addons.Plugins)
                {
                    if (p != null && p.Id == PlayniteAchievementsPluginId)
                    {
                        pa = p;
                        break;
                    }
                }
                if (pa == null)
                {
                    return;
                }

                int subscribed = 0;
                if (AttachNoArgScheduleHandler(pa, "AchievementUnlocked")) subscribed++;

                PropertyInfo rrProp = pa.GetType().GetProperty("RefreshRuntime", BindingFlags.Instance | BindingFlags.Public);
                object rr = rrProp != null ? rrProp.GetValue(pa, null) : null;
                if (rr != null)
                {
                    if (AttachNoArgScheduleHandler(rr, "GameCacheUpdated")) subscribed++;
                    if (AttachNoArgScheduleHandler(rr, "CacheDeltaUpdated")) subscribed++;
                    if (AttachNoArgScheduleHandler(rr, "RequestCompleted")) subscribed++;
                }

                if (subscribed > 0)
                {
                    _paEventsSubscribed = true;
                    Logger.Info("[PlayniteToolkit] Subscribed to " + subscribed + " PlayniteAchievements live event(s).");
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit] Failed subscribing to PlayniteAchievements events (FileSystemWatcher fallback remains active).");
            }
        }

        private bool AttachNoArgScheduleHandler(object target, string eventName)
        {
            try
            {
                EventInfo ev = target.GetType().GetEvent(eventName, BindingFlags.Instance | BindingFlags.Public);
                if (ev == null) return false;

                MethodInfo invokeMethod = ev.EventHandlerType.GetMethod("Invoke");
                ParameterInfo[] parms = invokeMethod != null ? invokeMethod.GetParameters() : null;
                if (parms == null || parms.Length != 2) return false;

                MethodInfo genericHandler = typeof(PlayniteToolkitPlugin)
                    .GetMethod("OnPlayniteAchievementsEvent", BindingFlags.Instance | BindingFlags.NonPublic)
                    .MakeGenericMethod(parms[1].ParameterType);

                Delegate del = Delegate.CreateDelegate(ev.EventHandlerType, this, genericHandler);
                ev.AddEventHandler(target, del);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private void OnPlayniteAchievementsEvent<TEventArgs>(object sender, TEventArgs args)
        {
            ToolkitSettings s = Settings;
            if (s != null && !s.EnableAutoBeatenTracker && !s.ShowBeatenBadge)
            {
                return;
            }
            ScheduleBeatenDebouncedSync(2000);
        }

        private void CleanupAll()
        {
            lock (_timerLock)
            {
                _disposed = true;
                if (_beatenDebounceTimer != null)
                {
                    try { _beatenDebounceTimer.Dispose(); } catch { }
                    _beatenDebounceTimer = null;
                }
            }

            StopAchievementCacheWatcher();

            try
            {
                _pluginCts.Cancel();
                _pluginCts.Dispose();
            }
            catch { }

            if (_assemblyHooksRegistered)
            {
                AppDomain.CurrentDomain.AssemblyResolve -= OnAssemblyResolve;
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                _assemblyHooksRegistered = false;
            }

            if (_copyDiffService != null)
            {
                _copyDiffService.DemoSkuDiscovered -= OnDemoSkuDiscovered;
            }

            PsnTrophyStrictMatchPatcher.Unpatch();
            TrueGamingThrottlePatcher.Unpatch();
            CompletionStatusOrderPatcher.Unpatch();
            DuplicateHiderIconOrderPatcher.Unpatch();
            PsnLibraryInstallPatcher.Unpatch();
        }
    }
}
