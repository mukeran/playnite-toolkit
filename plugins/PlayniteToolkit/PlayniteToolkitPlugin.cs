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
        private const int MaxAutoFetchPerUpdate = 120;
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

        private readonly HashSet<string> _autoFetchAttempted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly object _autoFetchLock = new object();
        private readonly object _timerLock = new object();
        private readonly CancellationTokenSource _pluginCts = new CancellationTokenSource();

        private int _isAutoFetching;
        private Timer _beatenDebounceTimer;
        private FileSystemWatcher _cacheWatcher;
        private bool _paEventsSubscribed;
        private bool _assemblyHooksRegistered;
        private bool _disposed;
        private SidebarItem _mergeSidebarItem;
        private SidebarItem _ps5SidebarItem;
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
            string activeLanguage = (api != null && api.ApplicationSettings != null) ? api.ApplicationSettings.Language : null;
            Loc.Initialize(_pluginDir, activeLanguage);
            RegisterAssemblyHooks();

            string userDataPath = GetPluginUserDataPath();
            MigrateLegacyDataIfNeeded(api, userDataPath);

            _store = new NameStore(userDataPath, activeLanguage);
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
                new SearchSupport("m", Loc.Get("LOCPlayniteToolkit_Search_SupportName", "Multilingual Game Search (Localized / Aliases)"), new MultilingualSearchContext(this))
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

            // 4d. Live sidebar visibility update (no restart required)
            UpdateSidebarVisibility(settings);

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
            if (_mergeSidebarItem == null)
            {
                _mergeSidebarItem = new SidebarItem
                {
                    Type = SiderbarItemType.View,
                    Title = Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Cross-Platform Merge"),
                    Icon = CreateMergeSidebarIcon(),
                    Opened = delegate
                    {
                        if (_sidebarMergeView == null) _sidebarMergeView = new MergeManagerView(this);
                        return _sidebarMergeView;
                    }
                };
            }

            if (_ps5SidebarItem == null)
            {
                _ps5SidebarItem = new SidebarItem
                {
                    Type = SiderbarItemType.View,
                    Title = Loc.Get("LOCPlayniteToolkit_Sidebar_Ps5Title", "PS5 Console & Installs"),
                    Icon = CreatePs5SidebarIcon(),
                    Opened = delegate
                    {
                        if (_sidebarPs5View == null) _sidebarPs5View = new Ps5ManagerView(this);
                        return _sidebarPs5View;
                    }
                };
            }

            UpdateSidebarVisibility(Settings);

            return new List<SidebarItem> { _mergeSidebarItem, _ps5SidebarItem };
        }

        internal void UpdateSidebarVisibility(ToolkitSettings settings)
        {
            bool showMerge = settings == null || (settings.EnableCrossPlatformMerge && settings.ShowMergeSidebarItem);
            bool showPs5 = settings == null || (settings.EnablePs5RemoteControl && settings.ShowPs5SidebarItem);

            Action apply = delegate
            {
                if (_mergeSidebarItem != null && _mergeSidebarItem.Visible != showMerge)
                {
                    _mergeSidebarItem.Visible = showMerge;
                }
                if (_ps5SidebarItem != null && _ps5SidebarItem.Visible != showPs5)
                {
                    _ps5SidebarItem.Visible = showPs5;
                }
            };

            Application app = Application.Current;
            if (app != null && app.Dispatcher != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.BeginInvoke(apply);
            }
            else
            {
                apply();
            }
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

            // 1. Multilingual cache reload, active Playnite language sync & optional CJK normalization
            if (PlayniteApi != null && PlayniteApi.ApplicationSettings != null)
            {
                _store.SetActiveLanguage(PlayniteApi.ApplicationSettings.Language);
            }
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

            // 7. Background multilingual name auto-fetch on startup (covers language switches where Playnite passes --nolibupdate)
            if (s.EnableMultilingualAutoFetch)
            {
                StartBackgroundAutoFetch(false, 2500);
            }
        }

        public override void OnGameSelected(OnGameSelectedEventArgs args)
        {
            if (_disposed || args == null || args.NewValue == null || args.NewValue.Count != 1)
            {
                return;
            }
            ToolkitSettings s = Settings ?? new ToolkitSettings();
            if (!s.EnableMultilingualDisplay || !s.EnableMultilingualAutoFetch)
            {
                return;
            }

            Game game = args.NewValue[0];
            if (game == null || string.IsNullOrWhiteSpace(game.Name))
            {
                return;
            }

            string activeLang = _store.ActiveLanguage;
            bool isEnglishUi = NameLocaleHelper.IsEnglish(activeLang);
            bool isCjk = NameUtils.ContainsCjk(game.Name);
            if (isEnglishUi && !isCjk)
            {
                return;
            }
            if (_store.IsManual(game.Id) || _store.HasEntryForGame(game, activeLang))
            {
                return;
            }

            string attemptKey = game.Id.ToString("N") + "|" + activeLang;
            lock (_autoFetchLock)
            {
                if (!_autoFetchAttempted.Add(attemptKey))
                {
                    return;
                }
            }

            CancellationToken ct;
            if (!TryGetPluginCancellationToken(out ct))
            {
                return;
            }

            Task.Run(async delegate
            {
                try
                {
                    GameNameEntry fetched = await BilingualNameFetcher.FetchForGameAsync(game, activeLang, ct).ConfigureAwait(false);
                    if (fetched == null || ct.IsCancellationRequested)
                    {
                        return;
                    }
                    EnsureChinesePreserved(game.Name, fetched);
                    if (_store.UpsertAutoEntry(game, fetched, true))
                    {
                        if (Settings != null && Settings.EnableAutoNormalizeCjkNames &&
                            NameUtils.NeedsEnglishNameNormalization(game.Name, fetched.EnName))
                        {
                            ApplyEnglishNameUpdatesOnUiThread(new List<Game> { game });
                        }
                        NotifyNamesUpdated();
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Logger.Debug("[PlayniteToolkit] On-demand fetch failed for " + game.Name + ": " + ex.Message);
                }
            });
        }

        public override void OnLibraryUpdated(OnLibraryUpdatedEventArgs args)
        {
            if (_disposed || PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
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

            StartBackgroundAutoFetch(shouldAutoMerge, 0);
        }

        private void StartBackgroundAutoFetch(bool runAutoMergeAfter, int initialDelayMs)
        {
            if (_disposed || PlayniteApi == null || PlayniteApi.Database == null || PlayniteApi.Database.Games == null)
            {
                return;
            }

            if (Interlocked.CompareExchange(ref _isAutoFetching, 1, 0) != 0)
            {
                return;
            }

            List<Game> candidates = new List<Game>();
            string activeLang = _store.ActiveLanguage;
            bool isEnglishUi = NameLocaleHelper.IsEnglish(activeLang);
            try
            {
                List<Game> prioritized = PlayniteApi.Database.Games
                    .Where(g => g != null && !string.IsNullOrWhiteSpace(g.Name))
                    .OrderByDescending(g => g.IsInstalled)
                    .ThenByDescending(g => g.LastActivity ?? DateTime.MinValue)
                    .ThenByDescending(g => g.Playtime)
                    .ToList();

                for (int i = 0; i < prioritized.Count; i++)
                {
                    Game game = prioritized[i];
                    bool isCjk = NameUtils.ContainsCjk(game.Name);
                    if (game.Hidden && (!isCjk || IsGiveawayCategory(game)))
                    {
                        continue;
                    }
                    if (isEnglishUi && !isCjk)
                    {
                        continue;
                    }
                    if (_store.HasEntryForGame(game, activeLang))
                    {
                        continue;
                    }

                    string attemptKey = game.Id.ToString("N") + "|" + activeLang;
                    bool alreadyTried;
                    lock (_autoFetchLock)
                    {
                        alreadyTried = _autoFetchAttempted.Contains(attemptKey);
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
                Logger.Warn(ex, "[PlayniteToolkit] Failed to snapshot games for background auto-fetch");
                return;
            }

            if (candidates.Count == 0)
            {
                Interlocked.Exchange(ref _isAutoFetching, 0);
                if (runAutoMergeAfter)
                {
                    int autoMergedEarly = RunHighConfidenceAutoMerge();
                    if (autoMergedEarly > 0)
                    {
                        Logger.Info("[PlayniteToolkit] Auto-merged " + autoMergedEarly + " high-confidence cross-platform group(s).");
                    }
                }
                return;
            }

            CancellationToken ct;
            if (!TryGetPluginCancellationToken(out ct))
            {
                Interlocked.Exchange(ref _isAutoFetching, 0);
                return;
            }
            Task.Run(async delegate
            {
                int updatedCount = 0;
                int normalizedCount = 0;
                int unsavedCount = 0;
                var toNormalize = new List<Game>();
                try
                {
                    if (initialDelayMs > 0)
                    {
                        await Task.Delay(initialDelayMs, ct).ConfigureAwait(false);
                    }

                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (ct.IsCancellationRequested)
                        {
                            break;
                        }

                        Game game = candidates[i];
                        string attemptKey = game.Id.ToString("N") + "|" + activeLang;
                        lock (_autoFetchLock)
                        {
                            _autoFetchAttempted.Add(attemptKey);
                        }

                        if (_store.IsManual(game.Id) || _store.HasEntryForGame(game, activeLang))
                        {
                            continue;
                        }

                        try
                        {
                            GameNameEntry fetched = await BilingualNameFetcher.FetchForGameAsync(game, activeLang, ct).ConfigureAwait(false);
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
                                        NotifyNamesUpdated();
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
                        Logger.Info("[PlayniteToolkit] Auto-fetched " + updatedCount + " game(s) for '" + activeLang + "' and normalized " + normalizedCount + " CJK Game.Name(s).");
                        NotifyNamesUpdated();
                    }

                    if (runAutoMergeAfter && !ct.IsCancellationRequested && Settings != null && Settings.EnableCrossPlatformMerge &&
                        _mergeState != null && _mergeState.AutoMergeOnLibraryUpdate)
                    {
                        int autoMerged = RunHighConfidenceAutoMerge();
                        if (autoMerged > 0)
                        {
                            Logger.Info("[PlayniteToolkit] Auto-merged " + autoMerged + " high-confidence cross-platform group(s).");
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit] Unexpected error during background name auto-fetch");
                }
                finally
                {
                    Interlocked.Exchange(ref _isAutoFetching, 0);
                }
            });
        }

        public override void OnGameStopped(OnGameStoppedEventArgs args)
        {
            if (_disposed) return;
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

                var requests = new List<MergeGroupRequest>();
                for (int i = 0; i < candidates.Count; i++)
                {
                    MergeCandidateGroup cand = candidates[i];
                    if (cand.BestScore < threshold || cand.Games.Count < 2) continue;

                    var ids = new List<Guid>(cand.Games.Count);
                    for (int k = 0; k < cand.Games.Count; k++) ids.Add(cand.Games[k].Id);
                    requests.Add(new MergeGroupRequest(cand.ProposedName, ids));
                }

                if (requests.Count == 0)
                {
                    return 0;
                }

                int mergedCount;
                string err;
                if (!_dhBridge.MergeGameGroups(requests, out mergedCount, out err))
                {
                    if (!string.IsNullOrEmpty(err))
                    {
                        Logger.Warn("[PlayniteToolkit] High-confidence auto-merge failed: " + err);
                    }
                    return 0;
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

            string secPs5 = "@Playnite Toolkit|" + Loc.Get("LOCPlayniteToolkit_Menu_GroupPs5", "PS5 Control");
            string secMerge = "@Playnite Toolkit|" + Loc.Get("LOCPlayniteToolkit_Menu_GroupMergeLibrary", "Merge & Library");
            string secMulti = "@Playnite Toolkit|" + Loc.Get("LOCPlayniteToolkit_Menu_GroupMultilingual", "Multilingual Names");
            string secAch = "@Playnite Toolkit|" + Loc.Get("LOCPlayniteToolkit_Menu_GroupAchievements", "Achievements & Beaten");

            items.Add(new MainMenuItem
            {
                MenuSection = "@Playnite Toolkit",
                Description = Loc.Get("LOCPlayniteToolkit_Menu_OpenSettings", "Settings..."),
                Action = delegate { OpenSettingsView(); }
            });

            // Group 1: PS5 Control
            items.Add(new MainMenuItem
            {
                MenuSection = secPs5,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_Ps5Console", "Open Console..."),
                Action = delegate { OpenPs5ManagerWindow(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secPs5,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_Ps5Sync", "Sync Installed Games"),
                Action = delegate { RunPs5SyncWithFeedback(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secPs5,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_Ps5Wake", "Wake Console"),
                Action = delegate { RunPs5WakeWithFeedback(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secPs5,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_Ps5Rest", "Enter Rest Mode"),
                Action = delegate { RunPs5RestModeWithFeedback(); }
            });

            // Group 2: Merge & Library Hygiene
            items.Add(new MainMenuItem
            {
                MenuSection = secMerge,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_MergeManager", "Cross-Platform Merge Manager..."),
                Action = delegate { OpenMergeManagerWindow(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secMerge,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_CleanDemos", "Clean Demos & Bonus Content"),
                Action = delegate { RunDemoCleanupWithFeedback(); }
            });

            // Group 3: Multilingual Names
            items.Add(new MainMenuItem
            {
                MenuSection = secMulti,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_FetchMissingNames", "Fetch Missing Names"),
                Action = delegate { FetchMissingNamesWithProgress(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secMulti,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_NormalizeEnglish", "Normalize Primary Names to English"),
                Action = delegate { NormalizeAllCjkGameNamesWithFeedback(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secMulti,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_ReloadCache", "Reload Local Cache"),
                Action = delegate { ReloadCacheAndNotify(); }
            });

            // Group 4: Achievements & Beaten
            items.Add(new MainMenuItem
            {
                MenuSection = secAch,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_BeatenAudit", "Beaten Audit & Group Ordering..."),
                Action = delegate { OpenAuditWindow(0); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secAch,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_ScanBeaten", "Scan Beaten Achievements Now"),
                Action = delegate { RunBeatenScanWithFeedback(); }
            });
            items.Add(new MainMenuItem
            {
                MenuSection = secAch,
                Description = Loc.Get("LOCPlayniteToolkit_Menu_RuntimeStatus", "View Runtime Status"),
                Action = delegate
                {
                    if (Settings == null || Settings.EnablePsnTrophyStrictMatch) PsnTrophyStrictMatchPatcher.TryPatchLoadedAssemblies();
                    if (Settings == null || Settings.EnableTrueGamingThrottle) TrueGamingThrottlePatcher.TryPatchLoadedAssemblies();
                    string report = Loc.Format(
                        "LOCPlayniteToolkit_Dialog_RuntimeStatusFormat",
                        "[PSN Trophy Strict Match]\n{0}\n\n[TrueGaming Request Throttling]\n{1}",
                        PsnTrophyStrictMatchPatcher.GetStatusSummary(true),
                        TrueGamingThrottlePatcher.GetStatusSummary(true));
                    PlayniteApi.Dialogs.ShowMessage(report, Loc.Get("LOCPlayniteToolkit_Dialog_RuntimeStatusTitle", "Playnite Toolkit — Runtime Status"));
                }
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
                    Description = Loc.Get("LOCPlayniteToolkit_GameMenu_EditMultilingual", "Edit Multilingual Name..."),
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
                Description = Loc.Get("LOCPlayniteToolkit_GameMenu_RefetchMultilingual", "Re-fetch Multilingual Name"),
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
                string ps5Section = "Playnite Toolkit|" + Loc.Get("LOCPlayniteToolkit_GameMenu_Ps5Group", "PS5");
                if (args.Games.Count == 1 && args.Games[0].IsInstalled)
                {
                    Game targetGame = args.Games[0];
                    items.Add(new GameMenuItem
                    {
                        MenuSection = ps5Section,
                        Description = Loc.Get("LOCPlayniteToolkit_GameMenu_Ps5Launch", "Launch on Console"),
                        Action = delegate { RunPs5CloudLaunchWithFeedback(targetGame); }
                    });
                }
                items.Add(new GameMenuItem
                {
                    MenuSection = ps5Section,
                    Description = Loc.Get("LOCPlayniteToolkit_GameMenu_Ps5OpenConsole", "Open Console..."),
                    Action = delegate { OpenPs5ManagerWindow(); }
                });
                items.Add(new GameMenuItem
                {
                    MenuSection = ps5Section,
                    Description = Loc.Get("LOCPlayniteToolkit_GameMenu_Ps5Sync", "Sync Installed Status"),
                    Action = delegate { RunPs5SyncWithFeedback(); }
                });
            }

            return items;
        }

        private bool TryGetPluginCancellationToken(out CancellationToken ct)
        {
            ct = CancellationToken.None;
            if (_disposed) return false;
            try
            {
                ct = _pluginCts.Token;
                return !ct.IsCancellationRequested;
            }
            catch (ObjectDisposedException)
            {
                return false;
            }
        }

        private void StartPs5BackgroundSync()
        {
            if (_disposed || _ps5Service == null || !_ps5Service.AuthProvider.HasCredentialSource()) return;
            CancellationToken ct;
            if (!TryGetPluginCancellationToken(out ct)) return;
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
            win.Title = Loc.Get("LOCPlayniteToolkit_Window_Ps5Title", "PS5 Console & Installs (Playnite Toolkit)");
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
            var opts = new GlobalProgressOptions(Loc.Get("LOCPlayniteToolkit_Dialog_Ps5SyncProgress", "Connecting to PSN to sync PS5 installed games and sizes..."), true);
            opts.IsIndeterminate = true;
            PlayniteApi.Dialogs.ActivateGlobalProgress(delegate(GlobalProgressActionArgs pArgs)
            {
                res = _ps5Service.SyncInstalledGamesAsync(pArgs.CancelToken).GetAwaiter().GetResult();
            }, opts);

            if (res == null) return;
            if (!res.Success)
            {
                PlayniteApi.Dialogs.ShowErrorMessage(
                    Loc.Format("LOCPlayniteToolkit_Dialog_Ps5SyncFailMsg", "Failed to sync PS5 installed games:\n{0}", res.ErrorMessage),
                    Loc.Get("LOCPlayniteToolkit_Dialog_Ps5SyncFailTitle", "Playnite Toolkit — PS5 Sync"));
                return;
            }

            string msg = Loc.Format(
                "LOCPlayniteToolkit_Dialog_Ps5SyncDoneMsg",
                "Synced Console: {0}\n• Installed on PS5 SSD: {1} ({2})\n• Matched in Playnite library: {3}\n• Newly marked Installed: {4}\n• Marked Uninstalled: {5}\n• Install sizes updated: {6}",
                res.DeviceName,
                res.DeviceInstalledTotal,
                Ps5FormatHelper.FormatBytes(res.DeviceInstalledBytes),
                res.MatchedPlayniteInstalled,
                res.NewlyMarkedInstalled,
                res.NewlyMarkedUninstalled,
                res.UpdatedSizeCount);
            PlayniteApi.Dialogs.ShowMessage(msg, Loc.Get("LOCPlayniteToolkit_Dialog_Ps5SyncDoneTitle", "Playnite Toolkit — PS5 Sync Complete"));
        }

        public void RunPs5WakeWithFeedback()
        {
            if (_ps5Service == null) return;
            string resultMsg = null;
            string err = null;
            var opts = new GlobalProgressOptions(Loc.Get("LOCPlayniteToolkit_Dialog_Ps5WakeProgress", "Waking PS5 console via PSN Cloud..."), true);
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

            string title = Loc.Get("LOCPlayniteToolkit_Dialog_Ps5WakeTitle", "Playnite Toolkit — Wake PS5");
            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5WakeFailMsg", "Failed to wake PS5:\n{0}", err), title);
                return;
            }
            if (!string.IsNullOrEmpty(resultMsg))
            {
                PlayniteApi.Dialogs.ShowMessage(resultMsg, title);
            }
        }

        public void RunPs5RestModeWithFeedback()
        {
            if (_ps5Service == null) return;
            MessageBoxResult confirm = PlayniteApi.Dialogs.ShowMessage(
                Loc.Format("LOCPlayniteToolkit_Dialog_Ps5RestConfirmMsg", "Put {0} into Rest Mode via PSN Cloud?", _ps5Service.GetSelectedDeviceDisplayName()),
                Loc.Get("LOCPlayniteToolkit_Dialog_Ps5RestConfirmTitle", "Playnite Toolkit — Confirm Rest Mode"),
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes) return;

            string resultMsg = null;
            string err = null;
            var opts = new GlobalProgressOptions(Loc.Get("LOCPlayniteToolkit_Dialog_Ps5RestProgress", "Sending Rest Mode command via PSN Cloud..."), true);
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

            string title = Loc.Get("LOCPlayniteToolkit_Dialog_Ps5RestTitle", "Playnite Toolkit — PS5 Rest Mode");
            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5RestFailMsg", "Failed to enter Rest Mode:\n{0}", err), title);
                return;
            }
            if (!string.IsNullOrEmpty(resultMsg))
            {
                PlayniteApi.Dialogs.ShowMessage(resultMsg, title);
            }
        }

        public void RunPs5CloudLaunchWithFeedback(Game game)
        {
            if (_ps5Service == null || game == null) return;
            Ps5CanCommandStatus st = null;
            string err = null;
            var opts = new GlobalProgressOptions(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5LaunchProgress", "Waking PS5 and launching \"{0}\" via PSN Cloud...", game.Name), true);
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

            string title = Loc.Get("LOCPlayniteToolkit_Dialog_Ps5LaunchTitle", "Playnite Toolkit — Play on PS5");
            if (!string.IsNullOrEmpty(err))
            {
                PlayniteApi.Dialogs.ShowErrorMessage(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5LaunchFailMsg", "Cloud launch failed:\n{0}", err), title);
                return;
            }
            if (st != null && st.IsSucceeded)
            {
                PlayniteApi.Dialogs.ShowMessage(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5LaunchDoneMsg", "\"{0}\" launched on {1}.", game.Name, _ps5Service.GetSelectedDeviceDisplayName()), title);
            }
            else
            {
                string detail = st != null && !string.IsNullOrEmpty(st.ErrorMessage) ? st.ErrorMessage : (st != null ? st.CommandResult : Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown"));
                PlayniteApi.Dialogs.ShowErrorMessage(Loc.Format("LOCPlayniteToolkit_Dialog_Ps5LaunchIncompleteMsg", "Launch command did not complete: {0}", detail), title);
            }
        }

        public void RunDemoCleanupWithFeedback()
        {
            DemoCleanupResult res = DemoExclusionEngine.ScanAndExclude(PlayniteApi, _copyDiffService, false);
            string title = Loc.Get("LOCPlayniteToolkit_Dialog_DemoCleanTitle", "Playnite Toolkit — Demo Cleanup");
            if (res.RemovedCount == 0)
            {
                PlayniteApi.Dialogs.ShowMessage(Loc.Get("LOCPlayniteToolkit_Dialog_DemoCleanNone", "No demos, trials, or bonus content items were found in your library."), title);
                return;
            }

            string msg = Loc.Format(
                "LOCPlayniteToolkit_Dialog_DemoCleanDone",
                "Removed {0} demo/bonus item(s) and added {1} import exclusion rule(s):\n\n• {2}",
                res.RemovedCount,
                res.AddedExclusionsCount,
                string.Join("\r\n• ", res.RemovedDescriptions.ToArray()));
            PlayniteApi.Dialogs.ShowMessage(msg, title);
        }

        public void RunBeatenScanWithFeedback()
        {
            bool allowAutoApply = Settings == null || (Settings.EnableAutoBeatenTracker && Settings.AutoBeatenAutoApply);
            SyncRunSummary summary = _beatenEngine.EvaluateAndSync(allowAutoApply, null, null);
            string msg;
            if (!string.IsNullOrEmpty(summary.ErrorMessage))
            {
                msg = Loc.Format("LOCPlayniteToolkit_Dialog_BeatenScanFail", "Scan failed: {0}", summary.ErrorMessage);
            }
            else
            {
                msg = Loc.Format(
                    "LOCPlayniteToolkit_Dialog_BeatenScanDone",
                    "Scan complete (WinCondition tag mode):\n• Games with WinCondition tags: {0}\n• Matched unlocked games: {1}\n• Newly marked Beaten: {2}\n• Protected Completed skipped: {3}\n• Already Beaten skipped: {4}",
                    summary.GamesWithWinConditionMetadata,
                    summary.TotalMatchedGames,
                    summary.NewlyMarkedCount,
                    summary.SkippedCompletedCount,
                    summary.SkippedAlreadyBeatenCount);
            }
            PlayniteApi.Dialogs.ShowMessage(msg, Loc.Get("LOCPlayniteToolkit_Dialog_BeatenScanTitle", "Playnite Toolkit — WinCondition Beaten Tracker"));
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
                PlayniteApi.Dialogs.ShowErrorMessage(Loc.Format("LOCPlayniteToolkit_Dialog_AuditOpenFail", "Failed to open audit window: {0}", ex.Message), "Playnite Toolkit");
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
            win.Title = Loc.Get("LOCPlayniteToolkit_Window_MergeTitle", "Cross-Platform Merge Manager (Playnite Toolkit)");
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
                PlayniteApi.Dialogs.ShowMessage(Loc.Get("LOCPlayniteToolkit_Dialog_AllNamesPresent", "All visible games already have multilingual name entries."), "Playnite Toolkit");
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

            var progressOptions = new GlobalProgressOptions(Loc.Get("LOCPlayniteToolkit_Dialog_FetchProgressTitle", "Fetching multilingual game names..."), true);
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

                    progressArgs.Text = Loc.Format("LOCPlayniteToolkit_Dialog_FetchProgressItem", "Matching ({0}/{1}): {2}", i + 1, targetGames.Count, game.Name);

                    if (_store.IsManual(game.Id))
                    {
                        skippedManualCount++;
                        progressArgs.CurrentProgressValue = i + 1;
                        continue;
                    }

                    string targetLang = _store.ActiveLanguage;
                    if (!forceRefetch && _store.HasEntryForGame(game, targetLang))
                    {
                        progressArgs.CurrentProgressValue = i + 1;
                        continue;
                    }

                    try
                    {
                        GameNameEntry fetched = BilingualNameFetcher
                            .FetchForGameAsync(game, targetLang, progressArgs.CancelToken)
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
            lines.Add(wasCanceled
                ? Loc.Get("LOCPlayniteToolkit_Dialog_FetchCanceled", "Multilingual name fetch canceled.")
                : Loc.Get("LOCPlayniteToolkit_Dialog_FetchCompleted", "Multilingual name fetch complete."));
            lines.Add(Loc.Format("LOCPlayniteToolkit_Dialog_FetchUpdated", "Updated entries: {0}", updatedCount));
            if (normalizedCount > 0)
            {
                lines.Add(Loc.Format("LOCPlayniteToolkit_Dialog_FetchNormalized", "Normalized to English primary name: {0} (original title preserved in subtitle & search)", normalizedCount));
            }
            lines.Add(Loc.Format("LOCPlayniteToolkit_Dialog_FetchNotFound", "Unmatched: {0}", notFoundCount));
            if (skippedManualCount > 0)
            {
                lines.Add(Loc.Format("LOCPlayniteToolkit_Dialog_FetchSkippedManual", "Skipped manual entries: {0} (use online match in Edit dialog to overwrite)", skippedManualCount));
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
                    Loc.Format("LOCPlayniteToolkit_Dialog_NormalizeDone", "Normalized {0} CJK game name(s) to English (original title preserved in subtitle & search; DuplicateHider will update automatically).", count),
                    "Playnite Toolkit");
            }
            else
            {
                PlayniteApi.Dialogs.ShowMessage(Loc.Get("LOCPlayniteToolkit_Dialog_NormalizeNone", "No CJK game names need English normalization."), "Playnite Toolkit");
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
                Loc.Format("LOCPlayniteToolkit_Dialog_CacheReloaded", "Local name cache reloaded.\nBy Game ID: {0}\nBy Normalized Name: {1}", byIdCount, byNormCount),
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
