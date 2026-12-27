using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public class MergeManagerView : UserControl
    {
        public sealed class MergeRowVm
        {
            private readonly Func<string, BitmapImage> _iconResolver;
            private readonly string _iconFullPath;
            private BitmapImage _cachedIcon;
            private bool _iconLoaded;

            public MergeRowVm(Func<string, BitmapImage> iconResolver, string iconFullPath)
            {
                _iconResolver = iconResolver;
                _iconFullPath = iconFullPath;
            }

            public Guid GameId { get; set; }
            public bool IsSelected { get; set; }
            public Visibility CheckVisibility { get; set; }
            public string RoleText { get; set; }
            public Brush RoleBg { get; set; }
            public Brush RoleFg { get; set; }
            public FontWeight RoleWeight { get; set; }
            public string PrimaryTitle { get; set; }
            public string SubtitleText { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string RawNameText { get; set; }
            public Visibility RawNameVisibility { get; set; }
            public string ToolTipText { get; set; }
            public string PlatformText { get; set; }
            public string PlaytimeText { get; set; }
            public Visibility PlaytimeVisibility { get; set; }
            public Visibility InstalledVisibility { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
            public Brush NeutralPillBg { get; set; }
            public Brush SuccessPillBg { get; set; }
            public Brush SuccessFg { get; set; }
            public Brush DangerFg { get; set; }
            public Brush DangerBorder { get; set; }
            public Visibility DetachVisibility { get; set; }
            public bool CanDetach { get; set; }
            public ICommand LocateCommand { get; set; }
            public ICommand DetachCommand { get; set; }

            public Visibility IconVisibility
            {
                get { return string.IsNullOrEmpty(_iconFullPath) ? Visibility.Collapsed : Visibility.Visible; }
            }

            // Lazy-decoded ONLY when this virtualized item enters the viewport
            public BitmapImage IconImage
            {
                get
                {
                    if (!_iconLoaded)
                    {
                        _iconLoaded = true;
                        if (_iconResolver != null && !string.IsNullOrEmpty(_iconFullPath))
                        {
                            _cachedIcon = _iconResolver(_iconFullPath);
                        }
                    }
                    return _cachedIcon;
                }
            }
        }

        public sealed class MergeCardVm
        {
            public string SearchBlob { get; set; }
            public bool IsCustomGroup { get; set; }
            public string Badge1Text { get; set; }
            public Brush Badge1Bg { get; set; }
            public Brush Badge1Fg { get; set; }
            public FontWeight Badge1Weight { get; set; }
            public string Badge2Text { get; set; }
            public Brush Badge2Bg { get; set; }
            public Brush Badge2Fg { get; set; }
            public Visibility Badge2Visibility { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public Brush CardBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
            public Brush AccentBrush { get; set; }
            public Brush DangerFg { get; set; }
            public Brush DangerBorder { get; set; }
            public bool CanAct { get; set; }
            public double ActionOpacity { get; set; }
            public Visibility CandidateActionsVisibility { get; set; }
            public Visibility MergedActionsVisibility { get; set; }
            public ICommand MergeCommand { get; set; }
            public ICommand DismissCommand { get; set; }
            public ICommand UnmergeCommand { get; set; }
            public List<MergeRowVm> Rows { get; set; }
        }

        public sealed class IgnoredRowVm
        {
            public string SearchBlob { get; set; }
            public string BadgeText { get; set; }
            public Brush BadgeBg { get; set; }
            public Brush BadgeFg { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string ActionText { get; set; }
            public bool CanAct { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
            public Brush AccentBrush { get; set; }
            public ICommand RestoreCommand { get; set; }
        }

        public sealed class ManualPickRowVm
        {
            private readonly Action _onChanged;
            private bool _isSelected;

            public ManualPickRowVm(Action onChanged)
            {
                _onChanged = onChanged;
            }

            public Guid GameId { get; set; }
            public string Label { get; set; }
            public string SearchBlob { get; set; }
            public Brush TextPrimary { get; set; }

            public bool IsSelected
            {
                get { return _isSelected; }
                set
                {
                    if (_isSelected != value)
                    {
                        _isSelected = value;
                        if (_onChanged != null) _onChanged();
                    }
                }
            }
        }

        private sealed class ScanSnapshot
        {
            public bool DhAvailable;
            public int TotalMergedCopies;
            public int HighConfidenceCount;
            public int IgnoredTotal;
            public List<MergeCandidateGroup> RawCandidates;
            public List<MergeCardVm> CandidateCards;
            public List<MergeCardVm> MergedCards;
            public List<IgnoredRowVm> IgnoredRows;
            public int DismissedPairCount;
        }

        private static DataTemplate _cardTemplate;
        private static DataTemplate _ignoredTemplate;
        private static DataTemplate _manualPickTemplate;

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
        private Button _restoreAllPairsBtn;

        private ItemsControl _candidatesList;
        private Border _candidatesEmpty;
        private ItemsControl _mergedList;
        private Border _mergedEmpty;
        private ItemsControl _ignoredList;
        private Border _ignoredEmpty;
        private TextBlock _statusText;

        private int _mergedFilterMode; // 0 = All, 1 = Auto, 2 = Custom
        private bool _suppressControlEvents;
        private int _scanGeneration;
        private bool _hasLoadedOnce;
        private readonly bool[] _tabDirty = new bool[] { true, true, true };

        private List<MergeCandidateGroup> _cachedRawCandidates = new List<MergeCandidateGroup>();
        private List<MergeCardVm> _allCandidateCards = new List<MergeCardVm>();
        private List<MergeCardVm> _allMergedCards = new List<MergeCardVm>();
        private List<IgnoredRowVm> _allIgnoredRows = new List<IgnoredRowVm>();

        private Delegate _dhEventToken;
        private DispatcherTimer _refreshTimer;
        private DispatcherTimer _searchDebounceTimer;

        public MergeManagerView(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;
            Background = Brushes.Transparent;

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(350) };
            _refreshTimer.Tick += delegate
            {
                _refreshTimer.Stop();
                ReloadDataAsync();
            };

            _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _searchDebounceTimer.Tick += delegate
            {
                _searchDebounceTimer.Stop();
                MarkAllTabsDirty();
                ApplyFilterToActiveTab();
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

            if (!_hasLoadedOnce)
            {
                _hasLoadedOnce = true;
                ReloadDataAsync();
            }
            else
            {
                // Instant display on sidebar switch-back; refresh quietly in background
                ApplyFilterToActiveTab();
                ReloadDataAsync();
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            if (_refreshTimer != null) _refreshTimer.Stop();
            if (_searchDebounceTimer != null) _searchDebounceTimer.Stop();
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

        private void MarkAllTabsDirty()
        {
            _tabDirty[0] = true;
            _tabDirty[1] = true;
            _tabDirty[2] = true;
        }

        private void BuildLayout()
        {
            EnsureTemplates();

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

            var toolbar = new WrapPanel { Margin = new Thickness(0, 10, 0, 0), VerticalAlignment = VerticalAlignment.Center };

            Grid searchGrid = ToolkitUi.CreateSearchInput("筛选游戏名、来源或平台...", 220, out _searchBox);
            searchGrid.Margin = new Thickness(0, 0, 10, 4);
            _searchBox.TextChanged += delegate
            {
                _searchDebounceTimer.Stop();
                _searchDebounceTimer.Start();
            };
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
                    ReloadDataAsync();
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
            rescanBtn.Click += delegate { ReloadDataAsync(); };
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

            // Native Playnite TabControl with virtualized lists
            _tabs = ToolkitUi.CreateTabControl();
            _tabs.SelectionChanged += delegate(object s, SelectionChangedEventArgs args)
            {
                // Ignore bubbled SelectionChanged from child ComboBoxes
                if (!ReferenceEquals(args.OriginalSource, _tabs)) return;
                ApplyFilterToActiveTab();
            };

            // Tab 0: Candidates
            var candGrid = new Grid { Margin = new Thickness(2, 8, 2, 2) };
            _candidatesList = ToolkitUi.CreateVirtualizedList(_cardTemplate);
            _candidatesEmpty = ToolkitUi.CreateEmptyState("正在后台扫描跨平台匹配建议...");
            _candidatesEmpty.VerticalAlignment = VerticalAlignment.Top;
            _candidatesEmpty.Visibility = Visibility.Collapsed;
            candGrid.Children.Add(_candidatesList);
            candGrid.Children.Add(_candidatesEmpty);
            _tabCandidates = new TabItem { Header = "待合并建议 (0)", Content = candGrid };
            _tabs.Items.Add(_tabCandidates);

            // Tab 1: Merged Groups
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

            var mergedGrid = new Grid();
            _mergedList = ToolkitUi.CreateVirtualizedList(_cardTemplate);
            _mergedEmpty = ToolkitUi.CreateEmptyState("当前筛选下暂无已合并的游戏组。");
            _mergedEmpty.VerticalAlignment = VerticalAlignment.Top;
            _mergedEmpty.Visibility = Visibility.Collapsed;
            mergedGrid.Children.Add(_mergedList);
            mergedGrid.Children.Add(_mergedEmpty);
            mergedDock.Children.Add(mergedGrid);
            _tabMerged = new TabItem { Header = "已合并组 (0)", Content = mergedDock };
            _tabs.Items.Add(_tabMerged);

            // Tab 2: Ignored / Dismissed
            var ignoredDock = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };
            var ignTopBar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
            _restoreAllPairsBtn = ToolkitUi.CreateButton("全部恢复忽略建议", ToolkitButtonTone.Default, true);
            _restoreAllPairsBtn.Visibility = Visibility.Collapsed;
            _restoreAllPairsBtn.Click += delegate
            {
                if (_plugin != null && _plugin.MergeState != null) _plugin.MergeState.RestoreAllPairs();
                SetStatus("已恢复全部被忽略的合并建议。");
                ReloadDataAsync();
            };
            DockPanel.SetDock(_restoreAllPairsBtn, Dock.Right);
            ignTopBar.Children.Add(_restoreAllPairsBtn);
            DockPanel.SetDock(ignTopBar, Dock.Top);
            ignoredDock.Children.Add(ignTopBar);

            var ignoredGrid = new Grid();
            _ignoredList = ToolkitUi.CreateVirtualizedList(_ignoredTemplate);
            _ignoredEmpty = ToolkitUi.CreateEmptyState("暂无已忽略的合并建议或独立显示游戏。");
            _ignoredEmpty.VerticalAlignment = VerticalAlignment.Top;
            _ignoredEmpty.Visibility = Visibility.Collapsed;
            ignoredGrid.Children.Add(_ignoredList);
            ignoredGrid.Children.Add(_ignoredEmpty);
            ignoredDock.Children.Add(ignoredGrid);
            _tabIgnored = new TabItem { Header = "已忽略 / 独立显示 (0)", Content = ignoredDock };
            _tabs.Items.Add(_tabIgnored);

            root.Children.Add(_tabs);
            Content = root;
        }

        private static void EnsureTemplates()
        {
            if (_cardTemplate == null)
            {
                const string cardXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding CardBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='5' Padding='12,9,12,6' Margin='0,0,6,8'>" +
                    "    <StackPanel>" +
                    "      <DockPanel LastChildFill='False' Margin='0,0,0,7'>" +
                    "        <StackPanel DockPanel.Dock='Left' Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "          <Border Background='{Binding Badge1Bg}' CornerRadius='3' Padding='7,2' VerticalAlignment='Center'>" +
                    "            <TextBlock Text='{Binding Badge1Text}' Foreground='{Binding Badge1Fg}' FontSize='11' FontWeight='{Binding Badge1Weight}'/>" +
                    "          </Border>" +
                    "          <Border Background='{Binding Badge2Bg}' CornerRadius='3' Padding='7,2' Margin='6,0,0,0' VerticalAlignment='Center' Visibility='{Binding Badge2Visibility}'>" +
                    "            <TextBlock Text='{Binding Badge2Text}' Foreground='{Binding Badge2Fg}' FontSize='11' FontWeight='SemiBold'/>" +
                    "          </Border>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='14' FontWeight='SemiBold' VerticalAlignment='Center' Margin='8,0,0,0' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding Subtitle}' Foreground='{Binding TextMuted}' FontSize='12' VerticalAlignment='Center' Margin='8,1,0,0' Visibility='{Binding SubtitleVisibility}' TextTrimming='CharacterEllipsis'/>" +
                    "        </StackPanel>" +
                    "        <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' Visibility='{Binding CandidateActionsVisibility}'>" +
                    "          <Button Content='合并选中' Command='{Binding MergeCommand}' IsEnabled='{Binding CanAct}' Opacity='{Binding ActionOpacity}' FontWeight='SemiBold' BorderThickness='1' BorderBrush='{Binding AccentBrush}' Padding='8,3' FontSize='11.5' Margin='0,0,6,0' Cursor='Hand'/>" +
                    "          <Button Content='忽略' Command='{Binding DismissCommand}' Padding='8,3' FontSize='11.5' Cursor='Hand'/>" +
                    "        </StackPanel>" +
                    "        <Button DockPanel.Dock='Right' Content='取消整组合并' Command='{Binding UnmergeCommand}' IsEnabled='{Binding CanAct}' Opacity='{Binding ActionOpacity}' Visibility='{Binding MergedActionsVisibility}' Foreground='{Binding DangerFg}' BorderBrush='{Binding DangerBorder}' BorderThickness='1' Padding='8,3' FontSize='11.5' Cursor='Hand'/>" +
                    "      </DockPanel>" +
                    "      <ItemsControl ItemsSource='{Binding Rows}' Focusable='False'>" +
                    "        <ItemsControl.ItemTemplate>" +
                    "          <DataTemplate>" +
                    "            <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='9,5' Margin='0,0,0,4'>" +
                    "              <DockPanel LastChildFill='True'>" +
                    "                <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "                  <Border Background='{Binding NeutralPillBg}' CornerRadius='3' Padding='6,2' VerticalAlignment='Center'>" +
                    "                    <TextBlock Text='{Binding PlatformText}' Foreground='{Binding TextMuted}' FontSize='11'/>" +
                    "                  </Border>" +
                    "                  <TextBlock Text='{Binding PlaytimeText}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Margin='8,0,0,0' MinWidth='38' TextAlignment='Right' Visibility='{Binding PlaytimeVisibility}'/>" +
                    "                  <Border Background='{Binding SuccessPillBg}' CornerRadius='3' Padding='6,2' Margin='6,0,0,0' VerticalAlignment='Center' Visibility='{Binding InstalledVisibility}'>" +
                    "                    <TextBlock Text='已安装' Foreground='{Binding SuccessFg}' FontSize='11'/>" +
                    "                  </Border>" +
                    "                  <Button Content='定位' Command='{Binding LocateCommand}' Padding='7,2' FontSize='11.5' Margin='6,0,0,0' Cursor='Hand'/>" +
                    "                  <Button Content='移出' Command='{Binding DetachCommand}' IsEnabled='{Binding CanDetach}' Visibility='{Binding DetachVisibility}' Foreground='{Binding DangerFg}' BorderBrush='{Binding DangerBorder}' BorderThickness='1' Padding='7,2' FontSize='11.5' Margin='5,0,0,0' Cursor='Hand' ToolTip='仅将此平台副本移出合并组'/>" +
                    "                </StackPanel>" +
                    "                <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "                  <CheckBox IsChecked='{Binding IsSelected, Mode=TwoWay}' Visibility='{Binding CheckVisibility}' VerticalAlignment='Center' Margin='0,0,7,0'/>" +
                    "                  <Border Background='{Binding RoleBg}' CornerRadius='3' Padding='6,2' Margin='0,0,7,0' VerticalAlignment='Center'>" +
                    "                    <TextBlock Text='{Binding RoleText}' Foreground='{Binding RoleFg}' FontSize='11' FontWeight='{Binding RoleWeight}'/>" +
                    "                  </Border>" +
                    "                  <Image Source='{Binding IconImage}' Width='18' Height='18' Margin='0,0,7,0' VerticalAlignment='Center' Visibility='{Binding IconVisibility}' RenderOptions.BitmapScalingMode='Fant'/>" +
                    "                  <TextBlock Text='{Binding PrimaryTitle}' Foreground='{Binding TextPrimary}' FontSize='12.5' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' ToolTip='{Binding ToolTipText}'/>" +
                    "                  <TextBlock Text='{Binding SubtitleText}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Visibility='{Binding SubtitleVisibility}' TextTrimming='CharacterEllipsis'/>" +
                    "                  <TextBlock Text='{Binding RawNameText}' Foreground='{Binding TextMuted}' FontSize='11' VerticalAlignment='Center' Visibility='{Binding RawNameVisibility}'/>" +
                    "                </StackPanel>" +
                    "              </DockPanel>" +
                    "            </Border>" +
                    "          </DataTemplate>" +
                    "        </ItemsControl.ItemTemplate>" +
                    "      </ItemsControl>" +
                    "    </StackPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _cardTemplate = (DataTemplate)XamlReader.Parse(cardXaml);
            }

            if (_ignoredTemplate == null)
            {
                const string ignXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='10,6' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <Button DockPanel.Dock='Right' Content='{Binding ActionText}' Command='{Binding RestoreCommand}' IsEnabled='{Binding CanAct}' FontWeight='SemiBold' BorderThickness='1' BorderBrush='{Binding AccentBrush}' Padding='8,3' FontSize='11.5' Cursor='Hand'/>" +
                    "      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "        <Border Background='{Binding BadgeBg}' CornerRadius='3' Padding='6,2' Margin='0,0,8,0' VerticalAlignment='Center'>" +
                    "          <TextBlock Text='{Binding BadgeText}' Foreground='{Binding BadgeFg}' FontSize='11'/>" +
                    "        </Border>" +
                    "        <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='12.5' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>" +
                    "        <TextBlock Text='{Binding Subtitle}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Margin='8,0,0,0' Visibility='{Binding SubtitleVisibility}' TextTrimming='CharacterEllipsis'/>" +
                    "      </StackPanel>" +
                    "    </DockPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _ignoredTemplate = (DataTemplate)XamlReader.Parse(ignXaml);
            }

            if (_manualPickTemplate == null)
            {
                const string pickXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <CheckBox IsChecked='{Binding IsSelected, Mode=TwoWay}' Margin='4,3' VerticalContentAlignment='Center'>" +
                    "    <TextBlock Text='{Binding Label}' Foreground='{Binding TextPrimary}' FontSize='12.5' TextTrimming='CharacterEllipsis'/>" +
                    "  </CheckBox>" +
                    "</DataTemplate>";
                _manualPickTemplate = (DataTemplate)XamlReader.Parse(pickXaml);
            }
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
            if (active) ToolkitUi.BindAccentBorder(btn);
            else btn.ClearValue(Control.BorderBrushProperty);
        }

        private void SetMergedFilterMode(int mode)
        {
            _mergedFilterMode = mode;
            UpdateFilterToggle(_subFilterAllBtn, _mergedFilterMode == 0);
            UpdateFilterToggle(_subFilterAutoBtn, _mergedFilterMode == 1);
            UpdateFilterToggle(_subFilterCustomBtn, _mergedFilterMode == 2);
            _tabDirty[1] = true;
            ApplyFilterToActiveTab();
        }

        public void ReloadDataAndRender()
        {
            ReloadDataAsync();
        }

        private void ReloadDataAsync()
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

            int gen = Interlocked.Increment(ref _scanGeneration);
            ToolkitThemePalette palette = ToolkitUi.GetPalette();
            int threshold = _plugin.MergeState != null ? _plugin.MergeState.CandidateThreshold : 75;
            int autoThreshold = _plugin.MergeState != null ? _plugin.MergeState.AutoMergeThreshold : 95;

            SetStatus("正在后台扫描跨平台副本...");

            // Snapshot game references & bridge state quickly, then run all matching/sorting off the UI thread
            List<Game> gamesSnapshot = new List<Game>(_plugin.PlayniteApi.Database.Games);
            bool dhAvailable = _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            List<MergedGroupSnapshot> activeGroups = dhAvailable ? _plugin.DhBridge.GetActiveGroups() : new List<MergedGroupSnapshot>();
            HashSet<Guid> ignoredIds = dhAvailable ? _plugin.DhBridge.GetIgnoredGameIds() : new HashSet<Guid>();
            List<DismissedPairEntry> dismissedPairs = _plugin.MergeState != null ? _plugin.MergeState.GetDismissedPairs() : new List<DismissedPairEntry>();

            Task.Run(delegate
            {
                ScanSnapshot snap = BuildScanSnapshot(gamesSnapshot, activeGroups, ignoredIds, dismissedPairs, dhAvailable, threshold, autoThreshold, palette);
                if (gen != _scanGeneration) return;

                if (Dispatcher != null)
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (gen != _scanGeneration) return;
                        ApplyScanSnapshotOnUi(snap);
                    }), DispatcherPriority.Background);
                }
            });
        }

        private ScanSnapshot BuildScanSnapshot(
            List<Game> gamesSnapshot,
            List<MergedGroupSnapshot> activeGroups,
            HashSet<Guid> ignoredIds,
            List<DismissedPairEntry> dismissedPairs,
            bool dhAvailable,
            int threshold,
            int autoThreshold,
            ToolkitThemePalette p)
        {
            var gameById = new Dictionary<Guid, Game>(gamesSnapshot.Count);
            for (int i = 0; i < gamesSnapshot.Count; i++)
            {
                Game g = gamesSnapshot[i];
                if (g != null && g.Id != Guid.Empty) gameById[g.Id] = g;
            }

            List<MergeCandidateGroup> candidates = MergeMatcher.FindCandidateGroups(
                gamesSnapshot,
                _plugin.Store,
                _plugin.MergeState,
                activeGroups,
                ignoredIds,
                threshold);

            activeGroups.Sort(delegate(MergedGroupSnapshot a, MergedGroupSnapshot b)
            {
                ulong ptA = ComputeGroupPlaytime(a.GameIds, gameById);
                ulong ptB = ComputeGroupPlaytime(b.GameIds, gameById);
                int cmp = ptB.CompareTo(ptA);
                if (cmp != 0) return cmp;
                return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
            });

            int totalMergedCopies = 0;
            for (int i = 0; i < activeGroups.Count; i++) totalMergedCopies += activeGroups[i].GameIds.Count;

            int highCount = 0;
            var candidateCards = new List<MergeCardVm>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                MergeCandidateGroup cand = candidates[i];
                if (cand.BestScore >= autoThreshold) highCount++;
                candidateCards.Add(BuildCandidateCardVm(cand, dhAvailable, p));
            }

            var mergedCards = new List<MergeCardVm>(activeGroups.Count);
            for (int i = 0; i < activeGroups.Count; i++)
            {
                MergedGroupSnapshot grp = activeGroups[i];
                var grpGames = new List<Game>(grp.GameIds.Count);
                for (int k = 0; k < grp.GameIds.Count; k++)
                {
                    Game found;
                    if (gameById.TryGetValue(grp.GameIds[k], out found)) grpGames.Add(found);
                }
                if (grpGames.Count < 2) continue;
                mergedCards.Add(BuildMergedCardVm(grp, grpGames, dhAvailable, p));
            }

            var ignoredRows = new List<IgnoredRowVm>(ignoredIds.Count + dismissedPairs.Count);
            foreach (Guid gid in ignoredIds)
            {
                Game g;
                if (!gameById.TryGetValue(gid, out g)) continue;
                Game captured = g;
                string sp = FormatSourcePlatform(g);
                ignoredRows.Add(new IgnoredRowVm
                {
                    SearchBlob = BuildSearchBlob(g.Name, null, new List<Game> { g }),
                    BadgeText = "独立显示",
                    BadgeBg = p.PillWarningBg,
                    BadgeFg = p.Warning,
                    Title = g.Name ?? string.Empty,
                    Subtitle = sp,
                    SubtitleVisibility = string.IsNullOrEmpty(sp) ? Visibility.Collapsed : Visibility.Visible,
                    ActionText = "恢复自动合并",
                    CanAct = dhAvailable,
                    RowBg = p.Row,
                    BorderBrush = p.Border,
                    TextPrimary = p.TextPrimary,
                    TextMuted = p.TextMuted,
                    AccentBrush = p.Accent,
                    RestoreCommand = new ToolkitRelayCommand(delegate
                    {
                        string err = null;
                        if (_plugin.DhBridge != null && _plugin.DhBridge.RestoreIgnoredGame(captured.Id, out err))
                        {
                            SetStatus("已将「" + captured.Name + "」移出忽略名单。");
                            ScheduleRefreshOnUiThread();
                        }
                        else
                        {
                            SetStatus("恢复失败: " + (err ?? "未知错误"));
                        }
                    })
                });
            }

            for (int i = 0; i < dismissedPairs.Count; i++)
            {
                DismissedPairEntry pair = dismissedPairs[i];
                Game gA = TryLookupByStringId(pair.GameAId, gameById);
                Game gB = TryLookupByStringId(pair.GameBId, gameById);
                string desc = (gA != null && gB != null)
                    ? string.Format("{0} ({1})  ↔  {2} ({3})", gA.Name, FormatSourcePlatform(gA), gB.Name, FormatSourcePlatform(gB))
                    : (pair.Label ?? (pair.GameAId + " <-> " + pair.GameBId));
                ignoredRows.Add(new IgnoredRowVm
                {
                    SearchBlob = (desc + " " + (pair.Label ?? string.Empty)).ToLowerInvariant(),
                    BadgeText = "已忽略建议",
                    BadgeBg = p.PillNeutralBg,
                    BadgeFg = p.TextMuted,
                    Title = desc,
                    Subtitle = string.Empty,
                    SubtitleVisibility = Visibility.Collapsed,
                    ActionText = "恢复建议",
                    CanAct = true,
                    RowBg = p.Row,
                    BorderBrush = p.Border,
                    TextPrimary = p.TextPrimary,
                    TextMuted = p.TextMuted,
                    AccentBrush = p.Accent,
                    RestoreCommand = new ToolkitRelayCommand(delegate
                    {
                        if (_plugin.MergeState != null) _plugin.MergeState.RestorePair(pair.GameAId, pair.GameBId);
                        SetStatus("已恢复该合并建议。");
                        ReloadDataAsync();
                    })
                });
            }

            return new ScanSnapshot
            {
                DhAvailable = dhAvailable,
                TotalMergedCopies = totalMergedCopies,
                HighConfidenceCount = highCount,
                IgnoredTotal = ignoredIds.Count + dismissedPairs.Count,
                RawCandidates = candidates,
                CandidateCards = candidateCards,
                MergedCards = mergedCards,
                IgnoredRows = ignoredRows,
                DismissedPairCount = dismissedPairs.Count
            };
        }

        private MergeCardVm BuildCandidateCardVm(MergeCandidateGroup cand, bool dhAvailable, ToolkitThemePalette p)
        {
            ToolkitPillTone scoreTone = cand.BestScore >= 95 ? ToolkitPillTone.Success : (cand.BestScore >= 85 ? ToolkitPillTone.Warning : ToolkitPillTone.Accent);
            var rows = new List<MergeRowVm>(cand.Games.Count);
            for (int i = 0; i < cand.Games.Count; i++)
            {
                Game g = cand.Games[i];
                bool alreadyMerged = cand.AlreadyMergedIds.Contains(g.Id);
                rows.Add(BuildRowVm(
                    g,
                    true,
                    alreadyMerged ? "已在组" : "待合并",
                    alreadyMerged ? ToolkitPillTone.Neutral : ToolkitPillTone.Accent,
                    FontWeights.Normal,
                    false,
                    false,
                    null,
                    p));
            }

            return new MergeCardVm
            {
                SearchBlob = BuildSearchBlob(cand.ProposedName, cand.SubtitleName, cand.Games),
                Badge1Text = cand.BestScore + "% · " + cand.PrimaryReason,
                Badge1Bg = p.GetPillBg(scoreTone),
                Badge1Fg = p.GetToneFg(scoreTone),
                Badge1Weight = FontWeights.SemiBold,
                Badge2Visibility = Visibility.Collapsed,
                Title = cand.ProposedName ?? string.Empty,
                Subtitle = cand.SubtitleName ?? string.Empty,
                SubtitleVisibility = string.IsNullOrEmpty(cand.SubtitleName) ? Visibility.Collapsed : Visibility.Visible,
                CardBg = p.Surface,
                BorderBrush = p.Border,
                TextPrimary = p.TextPrimary,
                TextMuted = p.TextMuted,
                AccentBrush = p.Accent,
                DangerFg = p.Danger,
                DangerBorder = p.DangerBorder,
                CanAct = dhAvailable,
                ActionOpacity = dhAvailable ? 1.0 : 0.45,
                CandidateActionsVisibility = Visibility.Visible,
                MergedActionsVisibility = Visibility.Collapsed,
                Rows = rows,
                MergeCommand = new ToolkitRelayCommand(delegate
                {
                    var selectedIds = new List<Guid>();
                    for (int k = 0; k < rows.Count; k++)
                    {
                        if (rows[k].IsSelected) selectedIds.Add(rows[k].GameId);
                    }
                    if (selectedIds.Count < 2)
                    {
                        SetStatus("请至少勾选 2 个游戏再执行合并。");
                        return;
                    }
                    string err = null;
                    if (_plugin.DhBridge != null && _plugin.DhBridge.MergeGames(cand.ProposedName, selectedIds, out err))
                    {
                        if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(selectedIds);
                        SetStatus(string.Format("已合并「{0}」（{1} 份副本）。", cand.ProposedName, selectedIds.Count));
                        ScheduleRefreshOnUiThread();
                    }
                    else
                    {
                        SetStatus("合并失败: " + (err ?? "未知错误"));
                    }
                }),
                DismissCommand = new ToolkitRelayCommand(delegate
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.DismissGroup(cand.Games, cand.ProposedName);
                    SetStatus("已忽略「" + cand.ProposedName + "」的合并建议。");
                    ReloadDataAsync();
                })
            };
        }

        private MergeCardVm BuildMergedCardVm(MergedGroupSnapshot grp, List<Game> games, bool dhAvailable, ToolkitThemePalette p)
        {
            string primaryTitle = grp.DisplayName;
            string subTitle = null;
            if (_plugin.Store != null && games.Count > 0)
            {
                string pr, sb, tip;
                _plugin.Store.ResolveDisplay(games[0], out pr, out sb, out tip);
                if (!string.IsNullOrEmpty(pr)) primaryTitle = pr;
                subTitle = sb;
            }

            var rows = new List<MergeRowVm>(games.Count);
            for (int i = 0; i < games.Count; i++)
            {
                Game g = games[i];
                bool isPrimary = (i == 0);
                Game capturedG = g;
                rows.Add(BuildRowVm(
                    g,
                    false,
                    isPrimary ? "主入口" : "隐藏副本",
                    isPrimary ? ToolkitPillTone.Success : ToolkitPillTone.Neutral,
                    isPrimary ? FontWeights.SemiBold : FontWeights.Normal,
                    true,
                    dhAvailable,
                    delegate
                    {
                        string err = null;
                        if (_plugin.DhBridge != null && _plugin.DhBridge.DetachGameFromGroup(capturedG.Id, grp.GameIds, out err))
                        {
                            SetStatus(string.Format("已将「{0}」（{1}）移出合并组。", capturedG.Name, FormatSourcePlatform(capturedG)));
                            ScheduleRefreshOnUiThread();
                        }
                        else
                        {
                            SetStatus("移出失败: " + (err ?? "未知错误"));
                        }
                    },
                    p));
            }

            ToolkitPillTone typeTone = grp.IsCustomGroup ? ToolkitPillTone.Accent : ToolkitPillTone.Neutral;
            return new MergeCardVm
            {
                SearchBlob = BuildSearchBlob(primaryTitle, subTitle, games),
                IsCustomGroup = grp.IsCustomGroup,
                Badge1Text = grp.IsCustomGroup ? "自定义组" : "自动合并",
                Badge1Bg = p.GetPillBg(typeTone),
                Badge1Fg = p.GetToneFg(typeTone),
                Badge1Weight = grp.IsCustomGroup ? FontWeights.SemiBold : FontWeights.Normal,
                Badge2Text = games.Count + " 份",
                Badge2Bg = p.PillSuccessBg,
                Badge2Fg = p.Success,
                Badge2Visibility = Visibility.Visible,
                Title = primaryTitle ?? string.Empty,
                Subtitle = subTitle ?? string.Empty,
                SubtitleVisibility = string.IsNullOrEmpty(subTitle) ? Visibility.Collapsed : Visibility.Visible,
                CardBg = p.Surface,
                BorderBrush = p.Border,
                TextPrimary = p.TextPrimary,
                TextMuted = p.TextMuted,
                AccentBrush = p.Accent,
                DangerFg = p.Danger,
                DangerBorder = p.DangerBorder,
                CanAct = dhAvailable,
                ActionOpacity = dhAvailable ? 1.0 : 0.45,
                CandidateActionsVisibility = Visibility.Collapsed,
                MergedActionsVisibility = Visibility.Visible,
                Rows = rows,
                UnmergeCommand = new ToolkitRelayCommand(delegate
                {
                    string err = null;
                    if (_plugin.DhBridge != null && _plugin.DhBridge.UnmergeGroup(grp.GameIds, out err))
                    {
                        SetStatus(string.Format("已取消「{0}」的合并（{1} 份副本恢复独立显示）。", primaryTitle, games.Count));
                        ScheduleRefreshOnUiThread();
                    }
                    else
                    {
                        SetStatus("取消合并失败: " + (err ?? "未知错误"));
                    }
                })
            };
        }

        private MergeRowVm BuildRowVm(
            Game g,
            bool showCheck,
            string roleText,
            ToolkitPillTone roleTone,
            FontWeight roleWeight,
            bool showDetach,
            bool canDetach,
            Action detachAction,
            ToolkitThemePalette p)
        {
            string primary, subtitle, tip;
            if (_plugin != null && _plugin.Store != null) _plugin.Store.ResolveDisplay(g, out primary, out subtitle, out tip);
            else { primary = g.Name ?? string.Empty; subtitle = null; tip = null; }

            string iconPath = null;
            if (!string.IsNullOrEmpty(g.Icon) && _plugin != null && _plugin.PlayniteApi != null && _plugin.PlayniteApi.Database != null)
            {
                try { iconPath = _plugin.PlayniteApi.Database.GetFullFilePath(g.Icon); } catch { }
            }

            string pt = FormatPlaytime(g.Playtime);
            Guid gid = g.Id;
            return new MergeRowVm(ResolveIconLazy, iconPath)
            {
                GameId = gid,
                IsSelected = true,
                CheckVisibility = showCheck ? Visibility.Visible : Visibility.Collapsed,
                RoleText = roleText,
                RoleBg = p.GetPillBg(roleTone),
                RoleFg = p.GetToneFg(roleTone),
                RoleWeight = roleWeight,
                PrimaryTitle = primary ?? string.Empty,
                SubtitleText = string.IsNullOrEmpty(subtitle) ? string.Empty : (" · " + subtitle),
                SubtitleVisibility = string.IsNullOrEmpty(subtitle) ? Visibility.Collapsed : Visibility.Visible,
                RawNameText = string.Equals(g.Name, primary, StringComparison.Ordinal) ? string.Empty : (" [" + g.Name + "]"),
                RawNameVisibility = string.Equals(g.Name, primary, StringComparison.Ordinal) ? Visibility.Collapsed : Visibility.Visible,
                ToolTipText = tip ?? g.Name,
                PlatformText = FormatSourcePlatform(g),
                PlaytimeText = pt,
                PlaytimeVisibility = string.IsNullOrEmpty(pt) ? Visibility.Collapsed : Visibility.Visible,
                InstalledVisibility = g.IsInstalled ? Visibility.Visible : Visibility.Collapsed,
                RowBg = p.Row,
                BorderBrush = p.Border,
                TextPrimary = p.TextPrimary,
                TextMuted = p.TextMuted,
                NeutralPillBg = p.PillNeutralBg,
                SuccessPillBg = p.PillSuccessBg,
                SuccessFg = p.Success,
                DangerFg = p.Danger,
                DangerBorder = p.DangerBorder,
                DetachVisibility = showDetach ? Visibility.Visible : Visibility.Collapsed,
                CanDetach = canDetach,
                LocateCommand = new ToolkitRelayCommand(delegate
                {
                    try
                    {
                        _plugin.PlayniteApi.MainView.SwitchToLibraryView();
                        _plugin.PlayniteApi.MainView.SelectGame(gid);
                    }
                    catch { }
                }),
                DetachCommand = detachAction != null ? new ToolkitRelayCommand(detachAction) : null
            };
        }

        private void ApplyScanSnapshotOnUi(ScanSnapshot snap)
        {
            _dhWarningBanner.Visibility = snap.DhAvailable ? Visibility.Collapsed : Visibility.Visible;

            _cachedRawCandidates = snap.RawCandidates ?? new List<MergeCandidateGroup>();
            _allCandidateCards = snap.CandidateCards ?? new List<MergeCardVm>();
            _allMergedCards = snap.MergedCards ?? new List<MergeCardVm>();
            _allIgnoredRows = snap.IgnoredRows ?? new List<IgnoredRowVm>();

            _statMergedText.Text = string.Format("已合并 {0} 组 ({1})", _allMergedCards.Count, snap.TotalMergedCopies);
            _statCandidatesText.Text = string.Format("待建议 {0} 组", _allCandidateCards.Count);
            _statIgnoredText.Text = string.Format("已忽略 {0} 项", snap.IgnoredTotal);

            _tabCandidates.Header = string.Format("待合并建议 ({0})", _allCandidateCards.Count);
            _tabMerged.Header = string.Format("已合并组 ({0})", _allMergedCards.Count);
            _tabIgnored.Header = string.Format("已忽略 / 独立显示 ({0})", snap.IgnoredTotal);

            _autoMergeAllBtn.Content = string.Format("一键合并高置信 ({0})", snap.HighConfidenceCount);
            _autoMergeAllBtn.IsEnabled = snap.DhAvailable && snap.HighConfidenceCount > 0;
            _autoMergeAllBtn.Opacity = _autoMergeAllBtn.IsEnabled ? 1.0 : 0.45;
            _restoreAllPairsBtn.Visibility = snap.DismissedPairCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            MarkAllTabsDirty();
            ApplyFilterToActiveTab();
            SetStatus(string.Format("扫描完成：{0} 组已合并，{1} 组待合并建议。", _allMergedCards.Count, _allCandidateCards.Count));
        }

        private void ApplyFilterToActiveTab()
        {
            if (_tabs == null) return;
            int idx = _tabs.SelectedIndex;
            if (idx < 0 || idx > 2) return;
            if (!_tabDirty[idx]) return;
            _tabDirty[idx] = false;

            string filter = _searchBox != null ? (_searchBox.Text ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;

            if (idx == 0)
            {
                List<MergeCardVm> filtered = string.IsNullOrEmpty(filter)
                    ? _allCandidateCards
                    : _allCandidateCards.Where(c => c.SearchBlob != null && c.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0).ToList();
                _candidatesList.ItemsSource = filtered;
                UpdateEmptyState(_candidatesEmpty, filtered.Count == 0,
                    string.IsNullOrEmpty(filter) ? "当前阈值下没有待合并建议。可调低「阈值」或点击「手动合并...」。" : "没有符合筛选条件的待合并建议。");
            }
            else if (idx == 1)
            {
                List<MergeCardVm> filtered = _allMergedCards.Where(c =>
                    (_mergedFilterMode == 0 || (_mergedFilterMode == 1 && !c.IsCustomGroup) || (_mergedFilterMode == 2 && c.IsCustomGroup)) &&
                    (string.IsNullOrEmpty(filter) || (c.SearchBlob != null && c.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0))).ToList();
                _mergedList.ItemsSource = filtered;
                UpdateEmptyState(_mergedEmpty, filtered.Count == 0,
                    string.IsNullOrEmpty(filter) ? "当前筛选下暂无已合并的游戏组。" : "没有符合搜索条件的已合并游戏组。");
            }
            else
            {
                List<IgnoredRowVm> filtered = string.IsNullOrEmpty(filter)
                    ? _allIgnoredRows
                    : _allIgnoredRows.Where(r => r.SearchBlob != null && r.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0).ToList();
                _ignoredList.ItemsSource = filtered;
                UpdateEmptyState(_ignoredEmpty, filtered.Count == 0, "暂无已忽略的合并建议或独立显示游戏。");
            }
        }

        private static void UpdateEmptyState(Border emptyBorder, bool show, string text)
        {
            if (emptyBorder == null) return;
            emptyBorder.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            var tb = emptyBorder.Child as TextBlock;
            if (tb != null) tb.Text = text;
        }

        private void MergeAllHighConfidence()
        {
            if (_plugin == null || _plugin.DhBridge == null || !_plugin.DhBridge.IsAvailable) return;

            int autoThreshold = _plugin.MergeState != null ? _plugin.MergeState.AutoMergeThreshold : 95;
            int mergedGroups = 0;
            string lastErr = null;

            for (int i = 0; i < _cachedRawCandidates.Count; i++)
            {
                MergeCandidateGroup cand = _cachedRawCandidates[i];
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
            EnsureTemplates();
            ToolkitThemePalette p = ToolkitUi.GetPalette();

            var options = new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false, ShowCloseButton = true };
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

            ItemsControl pickList = ToolkitUi.CreateVirtualizedList(_manualPickTemplate);
            Border listBorder = ToolkitUi.CreateCard(pickList, new Thickness(6, 4, 6, 4), new Thickness(0));
            root.Children.Add(listBorder);

            var allRows = new List<ManualPickRowVm>();
            Action updateSelectionState = delegate
            {
                int cnt = 0;
                for (int i = 0; i < allRows.Count; i++) if (allRows[i].IsSelected) cnt++;
                selCountText.Text = "已选择 " + cnt + " 个游戏";
                okBtn.IsEnabled = cnt >= 2;
                okBtn.Opacity = okBtn.IsEnabled ? 1.0 : 0.45;
            };

            foreach (Game g in _plugin.PlayniteApi.Database.Games)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                string pr, sb, tip;
                if (_plugin.Store != null) _plugin.Store.ResolveDisplay(g, out pr, out sb, out tip);
                else { pr = g.Name; sb = null; }

                string label = !string.IsNullOrEmpty(sb) ? (pr + " (" + sb + ")") : pr;
                label += "  [" + FormatSourcePlatform(g) + "]";
                if (g.Hidden) label += "  [已隐藏]";

                allRows.Add(new ManualPickRowVm(updateSelectionState)
                {
                    GameId = g.Id,
                    Label = label,
                    SearchBlob = BuildSearchBlob(pr, sb, new List<Game> { g }),
                    TextPrimary = p.TextPrimary
                });
            }
            allRows.Sort(delegate(ManualPickRowVm a, ManualPickRowVm b)
            {
                return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase);
            });

            var dlgDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            Action applyDlgFilter = delegate
            {
                string q = (searchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
                if (string.IsNullOrEmpty(q))
                {
                    pickList.ItemsSource = allRows;
                }
                else
                {
                    pickList.ItemsSource = allRows.Where(r => r.IsSelected || (r.SearchBlob != null && r.SearchBlob.IndexOf(q, StringComparison.Ordinal) >= 0)).ToList();
                }
            };
            dlgDebounce.Tick += delegate { dlgDebounce.Stop(); applyDlgFilter(); };
            searchBox.TextChanged += delegate { dlgDebounce.Stop(); dlgDebounce.Start(); };
            win.Closed += delegate { dlgDebounce.Stop(); };

            okBtn.Click += delegate
            {
                var ids = new List<Guid>();
                for (int i = 0; i < allRows.Count; i++) if (allRows[i].IsSelected) ids.Add(allRows[i].GameId);

                string groupName = null;
                for (int i = 0; i < ids.Count; i++)
                {
                    Game g = _plugin.PlayniteApi.Database.Games.Get(ids[i]);
                    if (g != null && !string.IsNullOrWhiteSpace(g.Name)) { groupName = g.Name.Trim(); break; }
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

            applyDlgFilter();
            win.Content = root;
            win.ShowDialog();
        }

        private string BuildSearchBlob(string title, string subtitle, List<Game> games)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(title))
            {
                parts.Add(title);
                parts.Add(NameUtils.NormalizeName(title));
            }
            if (!string.IsNullOrEmpty(subtitle))
            {
                parts.Add(subtitle);
            }
            if (games != null)
            {
                for (int i = 0; i < games.Count; i++)
                {
                    Game g = games[i];
                    if (g == null) continue;
                    if (!string.IsNullOrEmpty(g.Name)) parts.Add(g.Name);
                    parts.Add(FormatSourcePlatform(g));
                    if (_plugin != null && _plugin.Store != null)
                    {
                        GameNameEntry entry = _plugin.Store.ResolveEntry(g);
                        if (entry != null)
                        {
                            if (!string.IsNullOrEmpty(entry.ZhName)) parts.Add(entry.ZhName);
                            if (!string.IsNullOrEmpty(entry.EnName)) parts.Add(entry.EnName);
                            if (entry.Aliases != null)
                            {
                                for (int k = 0; k < entry.Aliases.Count; k++)
                                {
                                    if (!string.IsNullOrEmpty(entry.Aliases[k])) parts.Add(entry.Aliases[k]);
                                }
                            }
                        }
                    }
                }
            }
            return string.Join(" ", parts.ToArray()).ToLowerInvariant();
        }

        private BitmapImage ResolveIconLazy(string fullPath)
        {
            if (string.IsNullOrEmpty(fullPath)) return null;
            BitmapImage cached;
            if (_iconCache.TryGetValue(fullPath, out cached)) return cached;

            try
            {
                if (!File.Exists(fullPath))
                {
                    _iconCache[fullPath] = null;
                    return null;
                }
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 24;
                bmp.UriSource = new Uri(fullPath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();
                _iconCache[fullPath] = bmp;
                return bmp;
            }
            catch
            {
                _iconCache[fullPath] = null;
                return null;
            }
        }

        private static Game TryLookupByStringId(string idStr, Dictionary<Guid, Game> map)
        {
            Guid gid;
            if (string.IsNullOrEmpty(idStr) || !Guid.TryParse(idStr, out gid)) return null;
            Game g;
            return map.TryGetValue(gid, out g) ? g : null;
        }

        private static ulong ComputeGroupPlaytime(IList<Guid> ids, Dictionary<Guid, Game> map)
        {
            ulong total = 0;
            if (ids == null) return 0;
            for (int i = 0; i < ids.Count; i++)
            {
                Game g;
                if (map.TryGetValue(ids[i], out g) && g != null) total += g.Playtime;
            }
            return total;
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
