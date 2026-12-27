using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public class MergeManagerView : UserControl
    {
        private readonly PlayniteToolkitPlugin _plugin;
        private readonly Dictionary<string, BitmapImage> _iconCache = new Dictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);

        private TextBlock _statMergedText;
        private TextBlock _statCandidatesText;
        private TextBlock _statIgnoredText;
        private Border _dhWarningBanner;

        private TextBox _searchBox;
        private ComboBox _thresholdCombo;
        private CheckBox _autoMergeCheck;
        private Button _autoMergeAllBtn;

        private TabControl _tabs;
        private TabItem _tabCandidates;
        private TabItem _tabMerged;
        private TabItem _tabIgnored;

        private Button _subFilterAllBtn;
        private Button _subFilterAutoBtn;
        private Button _subFilterCustomBtn;

        private StackPanel _candidatesHost;
        private StackPanel _mergedHost;
        private StackPanel _ignoredHost;
        private TextBlock _statusText;

        private int _mergedFilterMode; // 0 = All, 1 = Auto, 2 = Custom
        private bool _suppressControlEvents;

        private List<MergedGroupSnapshot> _cachedActiveGroups = new List<MergedGroupSnapshot>();
        private HashSet<Guid> _cachedIgnoredIds = new HashSet<Guid>();
        private List<MergeCandidateGroup> _cachedCandidates = new List<MergeCandidateGroup>();
        private List<DismissedPairEntry> _cachedDismissedPairs = new List<DismissedPairEntry>();

        private Delegate _dhEventToken;
        private DispatcherTimer _refreshTimer;

        public MergeManagerView(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;
            Background = Brushes.Transparent;

            _refreshTimer = new DispatcherTimer();
            _refreshTimer.Interval = TimeSpan.FromMilliseconds(380);
            _refreshTimer.Tick += delegate
            {
                _refreshTimer.Stop();
                ReloadDataAndRender();
            };

            BuildLayout();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_dhEventToken == null && _plugin != null && _plugin.DhBridge != null)
            {
                _dhEventToken = _plugin.DhBridge.SubscribeGroupUpdated(delegate
                {
                    ScheduleRefreshOnUiThread();
                });
            }
            ReloadDataAndRender();
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_refreshTimer != null) _refreshTimer.Stop();
            if (_dhEventToken != null && _plugin != null && _plugin.DhBridge != null)
            {
                _plugin.DhBridge.UnsubscribeGroupUpdated(_dhEventToken);
                _dhEventToken = null;
            }
        }

        private void ScheduleRefreshOnUiThread()
        {
            if (Dispatcher == null) return;
            Dispatcher.BeginInvoke(new Action(delegate
            {
                _refreshTimer.Stop();
                _refreshTimer.Start();
            }));
        }

        private void BuildLayout()
        {
            var root = new DockPanel { Margin = new Thickness(14, 12, 14, 10) };

            // Header & Toolbar card
            var headerStack = new StackPanel();
            var titleDock = new DockPanel { LastChildFill = false };

            var statPanel = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            statPanel.Children.Add(CreateStatPill(ToolkitPillTone.Success, out _statMergedText, "已合并 0 组"));
            statPanel.Children.Add(CreateStatPill(ToolkitPillTone.Warning, out _statCandidatesText, "待建议 0 组"));
            statPanel.Children.Add(CreateStatPill(ToolkitPillTone.Neutral, out _statIgnoredText, "已忽略 0 项"));
            DockPanel.SetDock(statPanel, Dock.Right);
            titleDock.Children.Add(statPanel);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(ToolkitUi.CreateTitle("跨平台合并管理", 16));
            var subTb = ToolkitUi.CreateLabel("与 DuplicateHider 实时联动，合并与拆组即刻生效。", true);
            subTb.FontSize = 11.5;
            subTb.Margin = new Thickness(0, 2, 0, 0);
            titleStack.Children.Add(subTb);
            DockPanel.SetDock(titleStack, Dock.Left);
            titleDock.Children.Add(titleStack);
            headerStack.Children.Add(titleDock);

            // Warning banner when DuplicateHider is not active
            var warnText = ToolkitUi.CreateLabel("未检测到运行中的 DuplicateHider：当前仅可预览匹配扫描结果，无法实时执行合并或拆组。", false);
            warnText.FontSize = 12;
            warnText.TextWrapping = TextWrapping.Wrap;
            ToolkitUi.BindToneForeground(warnText, ToolkitPillTone.Danger);
            _dhWarningBanner = new Border
            {
                Background = ToolkitUi.GetPillBackground(ToolkitPillTone.Danger),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(10, 6, 10, 6),
                Margin = new Thickness(0, 8, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = warnText
            };
            headerStack.Children.Add(_dhWarningBanner);

            // Compact toolbar
            var toolbar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };

            Grid searchGrid = ToolkitUi.CreateSearchInput("筛选游戏名、来源或平台...", 220, out _searchBox);
            searchGrid.Margin = new Thickness(0, 0, 10, 4);
            _searchBox.TextChanged += delegate { RenderCurrentTab(); };
            toolbar.Children.Add(searchGrid);

            var thLabel = ToolkitUi.CreateLabel("阈值：", true);
            thLabel.FontSize = 12;
            thLabel.Margin = new Thickness(0, 0, 5, 4);
            toolbar.Children.Add(thLabel);

            _thresholdCombo = new ComboBox { Width = 104, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] thresholds = new int[] { 65, 70, 75, 80, 85, 90 };
            for (int i = 0; i < thresholds.Length; i++)
            {
                _thresholdCombo.Items.Add(new ComboBoxItem
                {
                    Tag = thresholds[i],
                    Content = thresholds[i] == 75 ? "75% (推荐)" : (thresholds[i] + "%")
                });
            }
            _thresholdCombo.SelectionChanged += delegate
            {
                if (_suppressControlEvents) return;
                var sel = _thresholdCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag is int && _plugin != null && _plugin.MergeState != null)
                {
                    _plugin.MergeState.CandidateThreshold = (int)sel.Tag;
                    _plugin.PersistSettingsFromSubStores();
                    ReloadDataAndRender();
                }
            };
            toolbar.Children.Add(_thresholdCombo);

            _autoMergeCheck = ToolkitUi.CreateCheckBox("同步时自动合并高置信", "刷新游戏库时自动合并 ≥95% 高置信跨平台副本。");
            _autoMergeCheck.Margin = new Thickness(0, 0, 12, 4);
            _autoMergeCheck.Checked += delegate
            {
                if (!_suppressControlEvents && _plugin != null && _plugin.MergeState != null)
                {
                    _plugin.MergeState.AutoMergeOnLibraryUpdate = true;
                    _plugin.PersistSettingsFromSubStores();
                    SetStatus("已开启同步时自动合并高置信跨平台副本。");
                }
            };
            _autoMergeCheck.Unchecked += delegate
            {
                if (!_suppressControlEvents && _plugin != null && _plugin.MergeState != null)
                {
                    _plugin.MergeState.AutoMergeOnLibraryUpdate = false;
                    _plugin.PersistSettingsFromSubStores();
                    SetStatus("已关闭自动合并：后续新游戏将保留在「待合并建议」。");
                }
            };
            toolbar.Children.Add(_autoMergeCheck);

            Button rescanBtn = ToolkitUi.CreateButton("重新扫描", ToolkitButtonTone.Default, true);
            rescanBtn.Margin = new Thickness(0, 0, 6, 4);
            rescanBtn.Click += delegate
            {
                ReloadDataAndRender();
                SetStatus("已完成全库跨平台相似度扫描。");
            };
            toolbar.Children.Add(rescanBtn);

            _autoMergeAllBtn = ToolkitUi.CreateButton("一键合并高置信 (0)", ToolkitButtonTone.Primary, true);
            _autoMergeAllBtn.Margin = new Thickness(0, 0, 6, 4);
            _autoMergeAllBtn.Click += delegate { MergeAllHighConfidence(); };
            toolbar.Children.Add(_autoMergeAllBtn);

            Button manualBtn = ToolkitUi.CreateButton("手动合并...", ToolkitButtonTone.Default, true);
            manualBtn.Margin = new Thickness(0, 0, 0, 4);
            manualBtn.Click += delegate { ShowManualMergeDialog(); };
            toolbar.Children.Add(manualBtn);

            headerStack.Children.Add(toolbar);
            Border headerCard = ToolkitUi.CreateCard(headerStack, new Thickness(12, 10, 12, 8), new Thickness(0, 0, 0, 8));
            DockPanel.SetDock(headerCard, Dock.Top);
            root.Children.Add(headerCard);

            // Status footer
            var statusBorder = new Border
            {
                BorderBrush = ToolkitUi.GetDividerBrush(),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(2, 6, 2, 0),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _statusText = ToolkitUi.CreateLabel("就绪。", true);
            _statusText.FontSize = 11.5;
            statusBorder.Child = _statusText;
            DockPanel.SetDock(statusBorder, Dock.Bottom);
            root.Children.Add(statusBorder);

            // Native Playnite TabControl
            _tabs = ToolkitUi.CreateTabControl();
            _tabs.SelectionChanged += delegate { RenderCurrentTab(); };

            _candidatesHost = new StackPanel { Margin = new Thickness(2, 8, 6, 8) };
            _tabCandidates = new TabItem
            {
                Header = "待合并建议 (0)",
                Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _candidatesHost }
            };
            _tabs.Items.Add(_tabCandidates);

            var mergedDock = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };
            var subFilterBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            _subFilterAllBtn = CreateFilterToggle("全部", true, delegate { SetMergedFilterMode(0); });
            _subFilterAutoBtn = CreateFilterToggle("自动合并", false, delegate { SetMergedFilterMode(1); });
            _subFilterCustomBtn = CreateFilterToggle("自定义合并组", false, delegate { SetMergedFilterMode(2); });
            subFilterBar.Children.Add(_subFilterAllBtn);
            subFilterBar.Children.Add(_subFilterAutoBtn);
            subFilterBar.Children.Add(_subFilterCustomBtn);
            DockPanel.SetDock(subFilterBar, Dock.Top);
            mergedDock.Children.Add(subFilterBar);

            _mergedHost = new StackPanel { Margin = new Thickness(0, 0, 6, 8) };
            mergedDock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _mergedHost });
            _tabMerged = new TabItem { Header = "已合并组 (0)", Content = mergedDock };
            _tabs.Items.Add(_tabMerged);

            _ignoredHost = new StackPanel { Margin = new Thickness(2, 8, 6, 8) };
            _tabIgnored = new TabItem
            {
                Header = "已忽略 / 独立显示 (0)",
                Content = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _ignoredHost }
            };
            _tabs.Items.Add(_tabIgnored);

            root.Children.Add(_tabs);
            Content = root;
        }

        private static Button CreateFilterToggle(string text, bool active, RoutedEventHandler onClick)
        {
            Button btn = ToolkitUi.CreateButton(text, active ? ToolkitButtonTone.Primary : ToolkitButtonTone.Default, true);
            btn.Margin = new Thickness(0, 0, 6, 0);
            btn.Click += onClick;
            return btn;
        }

        private static void UpdateFilterToggle(Button btn, bool active)
        {
            if (btn == null) return;
            btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
            btn.BorderThickness = new Thickness(active ? 1 : 0);
            if (active)
            {
                ToolkitUi.BindBrush(btn, Control.BorderBrushProperty, Brushes.CornflowerBlue, "GlyphBrush");
            }
            else
            {
                btn.ClearValue(Control.BorderBrushProperty);
            }
        }

        private void SetMergedFilterMode(int mode)
        {
            _mergedFilterMode = mode;
            UpdateFilterToggle(_subFilterAllBtn, _mergedFilterMode == 0);
            UpdateFilterToggle(_subFilterAutoBtn, _mergedFilterMode == 1);
            UpdateFilterToggle(_subFilterCustomBtn, _mergedFilterMode == 2);
            RenderCurrentTab();
        }

        public void ReloadDataAndRender()
        {
            if (_plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return;

            _suppressControlEvents = true;
            try
            {
                int savedThreshold = _plugin.MergeState != null ? _plugin.MergeState.CandidateThreshold : 75;
                for (int i = 0; i < _thresholdCombo.Items.Count; i++)
                {
                    var item = _thresholdCombo.Items[i] as ComboBoxItem;
                    if (item != null && item.Tag is int && (int)item.Tag == savedThreshold)
                    {
                        _thresholdCombo.SelectedIndex = i;
                        break;
                    }
                }
                if (_thresholdCombo.SelectedIndex < 0) _thresholdCombo.SelectedIndex = 2;
                _autoMergeCheck.IsChecked = _plugin.MergeState == null || _plugin.MergeState.AutoMergeOnLibraryUpdate;
            }
            finally
            {
                _suppressControlEvents = false;
            }

            bool dhAvailable = _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            _dhWarningBanner.Visibility = dhAvailable ? Visibility.Collapsed : Visibility.Visible;

            _cachedActiveGroups = dhAvailable ? _plugin.DhBridge.GetActiveGroups() : new List<MergedGroupSnapshot>();
            _cachedIgnoredIds = dhAvailable ? _plugin.DhBridge.GetIgnoredGameIds() : new HashSet<Guid>();
            _cachedDismissedPairs = _plugin.MergeState != null ? _plugin.MergeState.GetDismissedPairs() : new List<DismissedPairEntry>();

            int threshold = _plugin.MergeState != null ? _plugin.MergeState.CandidateThreshold : 75;
            _cachedCandidates = MergeMatcher.FindCandidateGroups(
                _plugin.PlayniteApi.Database.Games,
                _plugin.Store,
                _plugin.MergeState,
                _cachedActiveGroups,
                _cachedIgnoredIds,
                threshold);

            _cachedActiveGroups.Sort(delegate(MergedGroupSnapshot a, MergedGroupSnapshot b)
            {
                ulong ptA = ComputeGroupPlaytime(a.GameIds);
                ulong ptB = ComputeGroupPlaytime(b.GameIds);
                int cmp = ptB.CompareTo(ptA);
                if (cmp != 0) return cmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            int totalMergedCopies = 0;
            for (int i = 0; i < _cachedActiveGroups.Count; i++) totalMergedCopies += _cachedActiveGroups[i].GameIds.Count;

            int autoThreshold = _plugin.MergeState != null ? _plugin.MergeState.AutoMergeThreshold : 95;
            int highCount = 0;
            for (int i = 0; i < _cachedCandidates.Count; i++)
            {
                if (_cachedCandidates[i].BestScore >= autoThreshold) highCount++;
            }

            int ignoredTotal = _cachedIgnoredIds.Count + _cachedDismissedPairs.Count;

            _statMergedText.Text = string.Format("已合并 {0} 组 ({1})", _cachedActiveGroups.Count, totalMergedCopies);
            _statCandidatesText.Text = string.Format("待建议 {0} 组", _cachedCandidates.Count);
            _statIgnoredText.Text = string.Format("已忽略 {0} 项", ignoredTotal);

            _tabCandidates.Header = string.Format("待合并建议 ({0})", _cachedCandidates.Count);
            _tabMerged.Header = string.Format("已合并组 ({0})", _cachedActiveGroups.Count);
            _tabIgnored.Header = string.Format("已忽略 / 独立显示 ({0})", ignoredTotal);

            _autoMergeAllBtn.Content = string.Format("一键合并高置信 ({0})", highCount);
            _autoMergeAllBtn.IsEnabled = dhAvailable && highCount > 0;
            _autoMergeAllBtn.Opacity = _autoMergeAllBtn.IsEnabled ? 1.0 : 0.45;

            RenderCurrentTab();
        }

        private void RenderCurrentTab()
        {
            if (_tabs == null) return;
            string filter = _searchBox != null ? (_searchBox.Text ?? string.Empty).Trim() : string.Empty;

            if (_tabs.SelectedIndex == 0) RenderCandidatesTab(filter);
            else if (_tabs.SelectedIndex == 1) RenderMergedTab(filter);
            else RenderIgnoredTab(filter);
        }

        private void RenderCandidatesTab(string filter)
        {
            _candidatesHost.Children.Clear();
            bool dhAvailable = _plugin != null && _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            int shown = 0;

            for (int i = 0; i < _cachedCandidates.Count; i++)
            {
                MergeCandidateGroup cand = _cachedCandidates[i];
                if (!MatchesFilter(cand.ProposedName, cand.SubtitleName, cand.Games, filter)) continue;
                _candidatesHost.Children.Add(BuildCandidateCard(cand, dhAvailable));
                shown++;
            }

            if (shown == 0)
            {
                string msg = string.IsNullOrEmpty(filter)
                    ? "当前阈值下没有待合并建议。可调低「阈值」查看更多候选，或点击「手动合并...」。"
                    : "没有符合筛选条件的待合并建议。";
                _candidatesHost.Children.Add(ToolkitUi.CreateEmptyState(msg));
            }
        }

        private UIElement BuildCandidateCard(MergeCandidateGroup cand, bool dhAvailable)
        {
            var stack = new StackPanel();
            var headerDock = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 8) };

            var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            ToolkitPillTone scoreTone = cand.BestScore >= 95 ? ToolkitPillTone.Success : (cand.BestScore >= 85 ? ToolkitPillTone.Warning : ToolkitPillTone.Accent);
            leftInfo.Children.Add(ToolkitUi.CreateBadge(cand.BestScore + "% · " + cand.PrimaryReason, scoreTone, FontWeights.SemiBold, new Thickness(0)));

            var titleBlock = ToolkitUi.CreateTitle(cand.ProposedName ?? string.Empty, 14);
            titleBlock.VerticalAlignment = VerticalAlignment.Center;
            titleBlock.Margin = new Thickness(8, 0, 0, 0);
            leftInfo.Children.Add(titleBlock);

            if (!string.IsNullOrEmpty(cand.SubtitleName))
            {
                var subBlock = ToolkitUi.CreateLabel(cand.SubtitleName, true);
                subBlock.FontSize = 12;
                subBlock.Margin = new Thickness(8, 1, 0, 0);
                leftInfo.Children.Add(subBlock);
            }
            DockPanel.SetDock(leftInfo, Dock.Left);
            headerDock.Children.Add(leftInfo);

            var btnPanel = new StackPanel { Orientation = Orientation.Horizontal };
            var checkMap = new Dictionary<Guid, CheckBox>();

            Button mergeBtn = ToolkitUi.CreateButton("合并选中", ToolkitButtonTone.Primary, true);
            mergeBtn.IsEnabled = dhAvailable;
            mergeBtn.Opacity = dhAvailable ? 1.0 : 0.45;
            mergeBtn.Margin = new Thickness(0, 0, 6, 0);
            mergeBtn.Click += delegate
            {
                var selectedIds = new List<Guid>();
                for (int k = 0; k < cand.Games.Count; k++)
                {
                    CheckBox cb;
                    if (checkMap.TryGetValue(cand.Games[k].Id, out cb) && cb.IsChecked == true) selectedIds.Add(cand.Games[k].Id);
                }
                if (selectedIds.Count < 2)
                {
                    SetStatus("请至少勾选 2 个游戏再执行合并。");
                    return;
                }
                string err;
                if (_plugin.DhBridge.MergeGames(cand.ProposedName, selectedIds, out err))
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(selectedIds);
                    SetStatus(string.Format("已合并「{0}」（{1} 份副本）。", cand.ProposedName, selectedIds.Count));
                    ScheduleRefreshOnUiThread();
                }
                else
                {
                    SetStatus("合并失败: " + (err ?? "未知错误"));
                }
            };
            btnPanel.Children.Add(mergeBtn);

            Button dismissBtn = ToolkitUi.CreateButton("忽略", ToolkitButtonTone.Default, true);
            dismissBtn.Click += delegate
            {
                if (_plugin.MergeState != null) _plugin.MergeState.DismissGroup(cand.Games, cand.ProposedName);
                SetStatus("已忽略「" + cand.ProposedName + "」的合并建议。");
                ReloadDataAndRender();
            };
            btnPanel.Children.Add(dismissBtn);
            DockPanel.SetDock(btnPanel, Dock.Right);
            headerDock.Children.Add(btnPanel);
            stack.Children.Add(headerDock);

            for (int i = 0; i < cand.Games.Count; i++)
            {
                Game g = cand.Games[i];
                bool alreadyMerged = cand.AlreadyMergedIds.Contains(g.Id);
                var cb = new CheckBox { IsChecked = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                checkMap[g.Id] = cb;

                stack.Children.Add(BuildGameRow(
                    g,
                    cb,
                    ToolkitUi.CreateBadge(alreadyMerged ? "已在组" : "待合并", alreadyMerged ? ToolkitPillTone.Neutral : ToolkitPillTone.Accent),
                    null));
            }

            return ToolkitUi.CreateCard(stack, new Thickness(12, 10, 12, 6), new Thickness(0, 0, 0, 10));
        }

        private void RenderMergedTab(string filter)
        {
            _mergedHost.Children.Clear();
            bool dhAvailable = _plugin != null && _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            int shown = 0;

            for (int i = 0; i < _cachedActiveGroups.Count; i++)
            {
                MergedGroupSnapshot grp = _cachedActiveGroups[i];
                if (_mergedFilterMode == 1 && grp.IsCustomGroup) continue;
                if (_mergedFilterMode == 2 && !grp.IsCustomGroup) continue;

                List<Game> games = ResolveGames(grp.GameIds);
                if (games.Count < 2) continue;

                string primaryTitle = grp.DisplayName;
                string subTitle = null;
                if (_plugin.Store != null && games.Count > 0)
                {
                    string p, s, tip;
                    _plugin.Store.ResolveDisplay(games[0], out p, out s, out tip);
                    if (!string.IsNullOrEmpty(p)) primaryTitle = p;
                    subTitle = s;
                }

                if (!MatchesFilter(primaryTitle, subTitle, games, filter)) continue;
                _mergedHost.Children.Add(BuildMergedGroupCard(grp, games, primaryTitle, subTitle, dhAvailable));
                shown++;
            }

            if (shown == 0)
            {
                string msg = string.IsNullOrEmpty(filter) ? "当前筛选下暂无已合并的游戏组。" : "没有符合搜索条件的已合并游戏组。";
                _mergedHost.Children.Add(ToolkitUi.CreateEmptyState(msg));
            }
        }

        private UIElement BuildMergedGroupCard(MergedGroupSnapshot grp, List<Game> games, string primaryTitle, string subTitle, bool dhAvailable)
        {
            var stack = new StackPanel();
            var headerDock = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 8) };

            var leftInfo = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftInfo.Children.Add(ToolkitUi.CreateBadge(
                grp.IsCustomGroup ? "自定义组" : "自动合并",
                grp.IsCustomGroup ? ToolkitPillTone.Accent : ToolkitPillTone.Neutral,
                grp.IsCustomGroup ? FontWeights.SemiBold : FontWeights.Normal,
                new Thickness(0)));
            leftInfo.Children.Add(ToolkitUi.CreateBadge(games.Count + " 份", ToolkitPillTone.Success, FontWeights.SemiBold, new Thickness(6, 0, 0, 0)));

            var titleBlock = ToolkitUi.CreateTitle(primaryTitle ?? string.Empty, 14);
            titleBlock.VerticalAlignment = VerticalAlignment.Center;
            titleBlock.Margin = new Thickness(8, 0, 0, 0);
            leftInfo.Children.Add(titleBlock);

            if (!string.IsNullOrEmpty(subTitle))
            {
                var subBlock = ToolkitUi.CreateLabel(subTitle, true);
                subBlock.FontSize = 12;
                subBlock.Margin = new Thickness(8, 1, 0, 0);
                leftInfo.Children.Add(subBlock);
            }
            DockPanel.SetDock(leftInfo, Dock.Left);
            headerDock.Children.Add(leftInfo);

            Button unmergeBtn = ToolkitUi.CreateButton("取消整组合并", ToolkitButtonTone.Danger, true);
            unmergeBtn.IsEnabled = dhAvailable;
            unmergeBtn.Opacity = dhAvailable ? 1.0 : 0.45;
            DockPanel.SetDock(unmergeBtn, Dock.Right);
            unmergeBtn.Click += delegate
            {
                string err;
                if (_plugin.DhBridge.UnmergeGroup(grp.GameIds, out err))
                {
                    SetStatus(string.Format("已取消「{0}」的合并（{1} 份副本恢复独立显示）。", primaryTitle, games.Count));
                    ScheduleRefreshOnUiThread();
                }
                else
                {
                    SetStatus("取消合并失败: " + (err ?? "未知错误"));
                }
            };
            headerDock.Children.Add(unmergeBtn);
            stack.Children.Add(headerDock);

            for (int i = 0; i < games.Count; i++)
            {
                Game g = games[i];
                bool isPrimary = (i == 0);
                UIElement roleBadge = ToolkitUi.CreateBadge(
                    isPrimary ? "主入口" : "隐藏副本",
                    isPrimary ? ToolkitPillTone.Success : ToolkitPillTone.Neutral,
                    isPrimary ? FontWeights.SemiBold : FontWeights.Normal,
                    new Thickness(0));

                Button detachBtn = ToolkitUi.CreateButton("移出", ToolkitButtonTone.Danger, true);
                detachBtn.ToolTip = "仅将此平台副本移出合并组";
                detachBtn.IsEnabled = dhAvailable;
                detachBtn.Click += delegate
                {
                    string err;
                    if (_plugin.DhBridge.DetachGameFromGroup(g.Id, grp.GameIds, out err))
                    {
                        SetStatus(string.Format("已将「{0}」（{1}）移出合并组。", g.Name, FormatSourcePlatform(g)));
                        ScheduleRefreshOnUiThread();
                    }
                    else
                    {
                        SetStatus("移出失败: " + (err ?? "未知错误"));
                    }
                };

                stack.Children.Add(BuildGameRow(g, null, roleBadge, detachBtn));
            }

            return ToolkitUi.CreateCard(stack, new Thickness(12, 10, 12, 6), new Thickness(0, 0, 0, 10));
        }

        private void RenderIgnoredTab(string filter)
        {
            _ignoredHost.Children.Clear();
            bool dhAvailable = _plugin != null && _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            int totalShown = 0;

            var ignoredGames = ResolveGames(_cachedIgnoredIds.ToList());
            var filteredIgnored = new List<Game>();
            for (int i = 0; i < ignoredGames.Count; i++)
            {
                if (MatchesFilter(ignoredGames[i].Name, null, new List<Game> { ignoredGames[i] }, filter))
                {
                    filteredIgnored.Add(ignoredGames[i]);
                }
            }

            if (filteredIgnored.Count > 0)
            {
                var stack = new StackPanel();
                stack.Children.Add(ToolkitUi.CreateSectionHeading("独立显示的游戏（已排除自动合并）", null));
                for (int i = 0; i < filteredIgnored.Count; i++)
                {
                    Game g = filteredIgnored[i];
                    Button restoreBtn = ToolkitUi.CreateButton("恢复自动合并", ToolkitButtonTone.Primary, true);
                    restoreBtn.IsEnabled = dhAvailable;
                    restoreBtn.Click += delegate
                    {
                        string err;
                        if (_plugin.DhBridge.RestoreIgnoredGame(g.Id, out err))
                        {
                            SetStatus("已将「" + g.Name + "」移出忽略名单。");
                            ScheduleRefreshOnUiThread();
                        }
                        else
                        {
                            SetStatus("恢复失败: " + (err ?? "未知错误"));
                        }
                    };
                    stack.Children.Add(BuildGameRow(g, null, ToolkitUi.CreateBadge("独立", ToolkitPillTone.Warning), restoreBtn));
                }
                _ignoredHost.Children.Add(ToolkitUi.CreateCard(stack));
                totalShown += filteredIgnored.Count;
            }

            var filteredPairs = new List<DismissedPairEntry>();
            for (int i = 0; i < _cachedDismissedPairs.Count; i++)
            {
                DismissedPairEntry dp = _cachedDismissedPairs[i];
                if (string.IsNullOrEmpty(filter) || (dp.Label != null && dp.Label.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    filteredPairs.Add(dp);
                }
            }

            if (filteredPairs.Count > 0)
            {
                var stack = new StackPanel();
                var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
                Button restoreAllBtn = ToolkitUi.CreateButton("全部恢复", ToolkitButtonTone.Default, true);
                restoreAllBtn.Click += delegate
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.RestoreAllPairs();
                    SetStatus("已恢复全部被忽略的合并建议。");
                    ReloadDataAndRender();
                };
                DockPanel.SetDock(restoreAllBtn, Dock.Right);
                header.Children.Add(restoreAllBtn);
                header.Children.Add(ToolkitUi.CreateSectionHeading("已忽略的合并建议", null));
                stack.Children.Add(header);

                for (int i = 0; i < filteredPairs.Count; i++)
                {
                    DismissedPairEntry pair = filteredPairs[i];
                    Game gA = TryGetGameByStringId(pair.GameAId);
                    Game gB = TryGetGameByStringId(pair.GameBId);

                    var dock = new DockPanel();
                    Button restorePairBtn = ToolkitUi.CreateButton("恢复建议", ToolkitButtonTone.Primary, true);
                    DockPanel.SetDock(restorePairBtn, Dock.Right);
                    restorePairBtn.Click += delegate
                    {
                        if (_plugin.MergeState != null) _plugin.MergeState.RestorePair(pair.GameAId, pair.GameBId);
                        SetStatus("已恢复该合并建议。");
                        ReloadDataAndRender();
                    };
                    dock.Children.Add(restorePairBtn);

                    string text = (gA != null && gB != null)
                        ? string.Format("{0} ({1})  ↔  {2} ({3})", gA.Name, FormatSourcePlatform(gA), gB.Name, FormatSourcePlatform(gB))
                        : (pair.Label ?? (pair.GameAId + " <-> " + pair.GameBId));
                    var descText = ToolkitUi.CreateLabel(text, false);
                    descText.TextTrimming = TextTrimming.CharacterEllipsis;
                    descText.Margin = new Thickness(0, 0, 10, 0);
                    dock.Children.Add(descText);

                    stack.Children.Add(ToolkitUi.CreateRow(dock));
                }

                _ignoredHost.Children.Add(ToolkitUi.CreateCard(stack));
                totalShown += filteredPairs.Count;
            }

            if (totalShown == 0)
            {
                _ignoredHost.Children.Add(ToolkitUi.CreateEmptyState("暂无已忽略的合并建议或独立显示游戏。"));
            }
        }

        private void MergeAllHighConfidence()
        {
            if (_plugin == null || _plugin.DhBridge == null || !_plugin.DhBridge.IsAvailable) return;

            int autoThreshold = _plugin.MergeState != null ? _plugin.MergeState.AutoMergeThreshold : 95;
            int mergedGroups = 0;
            string lastErr = null;

            for (int i = 0; i < _cachedCandidates.Count; i++)
            {
                MergeCandidateGroup cand = _cachedCandidates[i];
                if (cand.BestScore < autoThreshold || cand.Games.Count < 2) continue;

                var ids = new List<Guid>(cand.Games.Count);
                for (int k = 0; k < cand.Games.Count; k++) ids.Add(cand.Games[k].Id);

                string err;
                if (_plugin.DhBridge.MergeGames(cand.ProposedName, ids, out err))
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(ids);
                    mergedGroups++;
                }
                else
                {
                    lastErr = err;
                }
            }

            if (mergedGroups > 0)
            {
                SetStatus(string.Format("已一键合并 {0} 组高置信跨平台游戏。", mergedGroups));
                ScheduleRefreshOnUiThread();
            }
            else if (!string.IsNullOrEmpty(lastErr))
            {
                SetStatus("批量合并出错: " + lastErr);
            }
        }

        private void ShowManualMergeDialog()
        {
            if (_plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return;

            var options = new WindowCreationOptions
            {
                ShowMinimizeButton = false,
                ShowMaximizeButton = false,
                ShowCloseButton = true
            };

            Window win = _plugin.PlayniteApi.Dialogs.CreateWindow(options);
            win.Title = "手动新建合并组";
            win.Width = 620;
            win.Height = 520;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            try
            {
                Window owner = _plugin.PlayniteApi.Dialogs.GetCurrentAppWindow();
                if (owner != null) win.Owner = owner;
            }
            catch { }

            var selectedIds = new HashSet<Guid>();
            var allGames = new List<Game>();
            foreach (Game g in _plugin.PlayniteApi.Database.Games)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                allGames.Add(g);
            }
            allGames.Sort(delegate(Game a, Game b)
            {
                int cmp = a.Hidden.CompareTo(b.Hidden);
                if (cmp != 0) return cmp;
                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            var root = new DockPanel { Margin = new Thickness(14) };

            var topInfo = ToolkitUi.CreateLabel("搜索并勾选 2 个及以上游戏创建手动合并组：", true);
            topInfo.FontSize = 12;
            topInfo.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(topInfo, Dock.Top);
            root.Children.Add(topInfo);

            TextBox searchBox;
            Grid searchGrid = ToolkitUi.CreateSearchInput("按中文名、英文名或别名搜索...", double.NaN, out searchBox);
            searchGrid.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(searchGrid, Dock.Top);
            root.Children.Add(searchGrid);

            var footerDock = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
            var selCountText = ToolkitUi.CreateLabel("已选择 0 个游戏", true);
            selCountText.FontSize = 12;
            DockPanel.SetDock(selCountText, Dock.Left);
            footerDock.Children.Add(selCountText);

            var btnRight = new StackPanel { Orientation = Orientation.Horizontal };
            Button okBtn = ToolkitUi.CreateButton("立即合并", ToolkitButtonTone.Primary, false);
            okBtn.IsEnabled = false;
            okBtn.Opacity = 0.45;
            okBtn.Margin = new Thickness(0, 0, 8, 0);
            btnRight.Children.Add(okBtn);

            Button cancelBtn = ToolkitUi.CreateButton("取消", ToolkitButtonTone.Default, false);
            cancelBtn.Click += delegate { win.Close(); };
            btnRight.Children.Add(cancelBtn);
            DockPanel.SetDock(btnRight, Dock.Right);
            footerDock.Children.Add(btnRight);

            DockPanel.SetDock(footerDock, Dock.Bottom);
            root.Children.Add(footerDock);

            var listStack = new StackPanel();
            var listBorder = ToolkitUi.CreateCard(
                new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = listStack },
                new Thickness(8, 6, 8, 6),
                new Thickness(0));
            root.Children.Add(listBorder);

            Action rebuildList = delegate
            {
                listStack.Children.Clear();
                string q = (searchBox.Text ?? string.Empty).Trim();

                var ordered = new List<Game>();
                for (int i = 0; i < allGames.Count; i++)
                {
                    if (selectedIds.Contains(allGames[i].Id)) ordered.Add(allGames[i]);
                }
                for (int i = 0; i < allGames.Count && ordered.Count < 80; i++)
                {
                    Game g = allGames[i];
                    if (selectedIds.Contains(g.Id)) continue;
                    if (MatchesFilter(g.Name, null, new List<Game> { g }, q)) ordered.Add(g);
                }

                for (int i = 0; i < ordered.Count; i++)
                {
                    Game g = ordered[i];
                    string p, s, tip;
                    if (_plugin.Store != null) _plugin.Store.ResolveDisplay(g, out p, out s, out tip);
                    else { p = g.Name; s = null; }

                    string label = !string.IsNullOrEmpty(s) ? (p + " (" + s + ")") : p;
                    label += "  [" + FormatSourcePlatform(g) + "]";
                    if (g.Hidden) label += "  [已隐藏]";

                    CheckBox cb = ToolkitUi.CreateCheckBox(label, null);
                    cb.IsChecked = selectedIds.Contains(g.Id);
                    cb.Checked += delegate
                    {
                        selectedIds.Add(g.Id);
                        selCountText.Text = "已选择 " + selectedIds.Count + " 个游戏";
                        okBtn.IsEnabled = selectedIds.Count >= 2;
                        okBtn.Opacity = okBtn.IsEnabled ? 1.0 : 0.45;
                    };
                    cb.Unchecked += delegate
                    {
                        selectedIds.Remove(g.Id);
                        selCountText.Text = "已选择 " + selectedIds.Count + " 个游戏";
                        okBtn.IsEnabled = selectedIds.Count >= 2;
                        okBtn.Opacity = okBtn.IsEnabled ? 1.0 : 0.45;
                    };
                    listStack.Children.Add(cb);
                }

                if (ordered.Count == 0)
                {
                    listStack.Children.Add(ToolkitUi.CreateMutedHint("未找到匹配的游戏。"));
                }
            };

            searchBox.TextChanged += delegate { rebuildList(); };

            okBtn.Click += delegate
            {
                var ids = selectedIds.ToList();
                string groupName = null;
                for (int i = 0; i < ids.Count; i++)
                {
                    Game g = _plugin.PlayniteApi.Database.Games.Get(ids[i]);
                    if (g != null && !string.IsNullOrWhiteSpace(g.Name))
                    {
                        groupName = g.Name.Trim();
                        break;
                    }
                }

                string err = null;
                if (_plugin.DhBridge != null && _plugin.DhBridge.MergeGames(groupName, ids, out err))
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(ids);
                    SetStatus(string.Format("已手动合并「{0}」（{1} 份副本）。", groupName, ids.Count));
                    ScheduleRefreshOnUiThread();
                    win.Close();
                }
                else
                {
                    _plugin.PlayniteApi.Dialogs.ShowMessage("合并失败: " + (err ?? "DuplicateHider 不可用"), "跨平台合并管理");
                }
            };

            rebuildList();
            win.Content = root;
            win.ShowDialog();
        }

        private UIElement BuildGameRow(Game g, CheckBox optionalCheck, UIElement statusBadge, Button optionalActionBtn)
        {
            var dock = new DockPanel { LastChildFill = true };

            var rightStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            rightStack.Children.Add(ToolkitUi.CreateBadge(FormatSourcePlatform(g), ToolkitPillTone.Neutral));

            string ptStr = FormatPlaytime(g.Playtime);
            if (!string.IsNullOrEmpty(ptStr))
            {
                var ptTb = ToolkitUi.CreateLabel(ptStr, true);
                ptTb.FontSize = 11.5;
                ptTb.Margin = new Thickness(8, 0, 0, 0);
                ptTb.MinWidth = 40;
                ptTb.TextAlignment = TextAlignment.Right;
                rightStack.Children.Add(ptTb);
            }

            if (g.IsInstalled)
            {
                rightStack.Children.Add(ToolkitUi.CreateBadge("已安装", ToolkitPillTone.Success, FontWeights.Normal, new Thickness(6, 0, 0, 0)));
            }

            Button locateBtn = ToolkitUi.CreateButton("定位", ToolkitButtonTone.Default, true);
            locateBtn.Margin = new Thickness(6, 0, 0, 0);
            locateBtn.Click += delegate
            {
                try
                {
                    _plugin.PlayniteApi.MainView.SwitchToLibraryView();
                    _plugin.PlayniteApi.MainView.SelectGame(g.Id);
                }
                catch { }
            };
            rightStack.Children.Add(locateBtn);

            if (optionalActionBtn != null)
            {
                optionalActionBtn.Margin = new Thickness(5, 0, 0, 0);
                rightStack.Children.Add(optionalActionBtn);
            }
            DockPanel.SetDock(rightStack, Dock.Right);
            dock.Children.Add(rightStack);

            var leftStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
            if (optionalCheck != null) leftStack.Children.Add(optionalCheck);

            if (statusBadge != null)
            {
                leftStack.Children.Add(new Border { Margin = new Thickness(0, 0, 7, 0), Child = statusBadge });
            }

            BitmapImage iconImg = TryLoadIcon(g);
            if (iconImg != null)
            {
                var img = new Image { Source = iconImg, Width = 18, Height = 18, Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.Fant);
                leftStack.Children.Add(img);
            }

            string primary, subtitle, tip;
            if (_plugin != null && _plugin.Store != null) _plugin.Store.ResolveDisplay(g, out primary, out subtitle, out tip);
            else { primary = g.Name ?? string.Empty; subtitle = null; tip = null; }

            var nameTb = ToolkitUi.CreateLabel(primary, false);
            nameTb.TextTrimming = TextTrimming.CharacterEllipsis;
            nameTb.ToolTip = tip ?? g.Name;
            leftStack.Children.Add(nameTb);

            if (!string.IsNullOrEmpty(subtitle))
            {
                var subTb = ToolkitUi.CreateLabel(" · " + subtitle, true);
                subTb.FontSize = 11.5;
                subTb.TextTrimming = TextTrimming.CharacterEllipsis;
                leftStack.Children.Add(subTb);
            }

            if (!string.Equals(g.Name, primary, StringComparison.Ordinal))
            {
                var rawTb = ToolkitUi.CreateLabel(" [" + g.Name + "]", true);
                rawTb.FontSize = 11;
                leftStack.Children.Add(rawTb);
            }

            dock.Children.Add(leftStack);
            return ToolkitUi.CreateRow(dock);
        }

        private bool MatchesFilter(string title, string subtitle, List<Game> games, string filter)
        {
            if (string.IsNullOrWhiteSpace(filter)) return true;
            string normFilter = NameUtils.NormalizeName(filter);

            if (!string.IsNullOrEmpty(title) &&
                (title.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (!string.IsNullOrEmpty(normFilter) && NameUtils.NormalizeName(title).IndexOf(normFilter, StringComparison.Ordinal) >= 0)))
            {
                return true;
            }
            if (!string.IsNullOrEmpty(subtitle) &&
                (subtitle.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 ||
                 (!string.IsNullOrEmpty(normFilter) && NameUtils.NormalizeName(subtitle).IndexOf(normFilter, StringComparison.Ordinal) >= 0)))
            {
                return true;
            }

            if (games != null)
            {
                for (int i = 0; i < games.Count; i++)
                {
                    Game g = games[i];
                    if (g == null) continue;
                    if (!string.IsNullOrEmpty(g.Name) && g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    string sp = FormatSourcePlatform(g);
                    if (sp.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                    if (_plugin != null && _plugin.Store != null)
                    {
                        GameNameEntry entry = _plugin.Store.ResolveEntry(g);
                        if (entry != null)
                        {
                            if (!string.IsNullOrEmpty(entry.ZhName) && entry.ZhName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                            if (!string.IsNullOrEmpty(entry.EnName) && entry.EnName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                            if (entry.Aliases != null)
                            {
                                for (int k = 0; k < entry.Aliases.Count; k++)
                                {
                                    if (!string.IsNullOrEmpty(entry.Aliases[k]) && entry.Aliases[k].IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0) return true;
                                }
                            }
                        }
                    }
                }
            }
            return false;
        }

        private List<Game> ResolveGames(IList<Guid> ids)
        {
            var list = new List<Game>();
            if (ids == null || _plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return list;
            for (int i = 0; i < ids.Count; i++)
            {
                Game g = _plugin.PlayniteApi.Database.Games.Get(ids[i]);
                if (g != null) list.Add(g);
            }
            return list;
        }

        private Game TryGetGameByStringId(string idStr)
        {
            Guid gid;
            if (string.IsNullOrEmpty(idStr) || !Guid.TryParse(idStr, out gid)) return null;
            if (_plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return null;
            return _plugin.PlayniteApi.Database.Games.Get(gid);
        }

        private ulong ComputeGroupPlaytime(IList<Guid> ids)
        {
            ulong total = 0;
            if (ids == null || _plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return 0;
            for (int i = 0; i < ids.Count; i++)
            {
                Game g = _plugin.PlayniteApi.Database.Games.Get(ids[i]);
                if (g != null) total += g.Playtime;
            }
            return total;
        }

        private BitmapImage TryLoadIcon(Game g)
        {
            if (g == null || string.IsNullOrEmpty(g.Icon) || _plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return null;
            try
            {
                string fullPath = _plugin.PlayniteApi.Database.GetFullFilePath(g.Icon);
                if (string.IsNullOrEmpty(fullPath) || !File.Exists(fullPath)) return null;

                BitmapImage cached;
                if (_iconCache.TryGetValue(fullPath, out cached)) return cached;

                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 32;
                bmp.UriSource = new Uri(fullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                _iconCache[fullPath] = bmp;
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        private static string FormatSourcePlatform(Game g)
        {
            if (g == null) return string.Empty;
            string src = (g.Source != null && !string.IsNullOrEmpty(g.Source.Name)) ? g.Source.Name : "本地";
            var plats = new List<string>();
            if (g.Platforms != null)
            {
                for (int i = 0; i < g.Platforms.Count && plats.Count < 2; i++)
                {
                    if (g.Platforms[i] == null || string.IsNullOrEmpty(g.Platforms[i].Name)) continue;
                    string pn = g.Platforms[i].Name;
                    if (pn == "Sony PlayStation 5") pn = "PS5";
                    else if (pn == "Sony PlayStation 4") pn = "PS4";
                    else if (pn == "Sony PlayStation 3") pn = "PS3";
                    else if (pn == "PC (Windows)") pn = "PC";
                    else if (pn == "Microsoft Xbox Series") pn = "Xbox Series";
                    else if (pn == "Microsoft Xbox One") pn = "Xbox One";
                    else if (pn == "Microsoft Xbox 360") pn = "Xbox 360";
                    plats.Add(pn);
                }
            }
            return plats.Count > 0 ? (src + " · " + string.Join("/", plats.ToArray())) : src;
        }

        private static string FormatPlaytime(ulong seconds)
        {
            if (seconds == 0) return string.Empty;
            double hours = seconds / 3600.0;
            if (hours >= 0.1) return string.Format(CultureInfo.InvariantCulture, "{0:0.1}h", hours);
            int mins = Math.Max(1, (int)(seconds / 60));
            return string.Format(CultureInfo.InvariantCulture, "{0}m", mins);
        }

        private void SetStatus(string message)
        {
            if (_statusText != null) _statusText.Text = message ?? string.Empty;
        }

        private static Border CreateStatPill(ToolkitPillTone tone, out TextBlock textBlock, string initial)
        {
            Border pill = ToolkitUi.CreateStatusPill(out textBlock);
            pill.Margin = new Thickness(6, 0, 0, 0);
            ToolkitUi.UpdateStatusPill(pill, textBlock, initial, tone);
            textBlock.FontWeight = FontWeights.SemiBold;
            return pill;
        }
    }
}
