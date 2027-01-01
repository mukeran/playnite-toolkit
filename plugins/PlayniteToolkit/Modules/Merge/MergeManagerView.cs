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
            public Visibility PrimaryDotVisibility { get; set; }
            public string PrimaryTip { get; set; }
            public string PrimaryTitle { get; set; }
            public string SubtitleText { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string ToolTipText { get; set; }
            public string MetaText { get; set; }
            public string LocateText { get; set; }
            public string DetachText { get; set; }
            public double IconSize { get; set; }
            public Thickness RowPadding { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
            public Brush AccentBrush { get; set; }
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
            public int ScoreValue { get; set; }
            public ulong TotalPlaytime { get; set; }
            public string ScoreText { get; set; }
            public Brush ScoreFg { get; set; }
            public Visibility ScoreVisibility { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string HeaderMeta { get; set; }
            public Visibility HeaderMetaVisibility { get; set; }
            public string MergeText { get; set; }
            public string DismissText { get; set; }
            public string UnmergeText { get; set; }
            public Thickness CardPadding { get; set; }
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
            public string KindText { get; set; }
            public Brush KindFg { get; set; }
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
            public ManualPickRowVm(Action onChanged) { _onChanged = onChanged; }
            public Guid GameId { get; set; }
            public string Label { get; set; }
            public string SearchBlob { get; set; }
            public Brush TextPrimary { get; set; }
            public bool IsSelected
            {
                get { return _isSelected; }
                set { if (_isSelected != value) { _isSelected = value; if (_onChanged != null) _onChanged(); } }
            }
        }

        private sealed class ScanSnapshot
        {
            public bool DhAvailable;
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

        private Border _dhWarningBanner;
        private TextBox _searchBox;
        private ComboBox _sortCombo;
        private ComboBox _thresholdCombo;
        private CheckBox _compactCheck;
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

        private int _mergedFilterMode;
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
            _refreshTimer.Tick += delegate { _refreshTimer.Stop(); ReloadDataAsync(); };

            _searchDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _searchDebounceTimer.Tick += delegate { _searchDebounceTimer.Stop(); MarkAllTabsDirty(); ApplyFilterToActiveTab(); };

            BuildLayout();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private bool IsCompactMode()
        {
            return _plugin != null && _plugin.Settings != null && _plugin.Settings.CompactManagerRows;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_dhEventToken == null && _plugin != null && _plugin.DhBridge != null)
            {
                _dhEventToken = _plugin.DhBridge.SubscribeGroupUpdated(delegate { ScheduleRefreshOnUiThread(); });
            }

            if (!_hasLoadedOnce)
            {
                _hasLoadedOnce = true;
                ReloadDataAsync();
            }
            else
            {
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
            Dispatcher.BeginInvoke(new Action(delegate { _refreshTimer.Stop(); _refreshTimer.Start(); }));
        }

        private void MarkAllTabsDirty() { _tabDirty[0] = true; _tabDirty[1] = true; _tabDirty[2] = true; }

        private void BuildLayout()
        {
            EnsureTemplates();

            var root = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };

            var headerStack = new StackPanel();
            var toolbar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            Grid searchGrid = ToolkitUi.CreateSearchInput(Loc.Get("LOCPlayniteToolkit_Merge_SearchPlaceholder", "Filter by name or platform..."), 200, out _searchBox);
            searchGrid.Margin = new Thickness(0, 0, 8, 2);
            _searchBox.TextChanged += delegate { _searchDebounceTimer.Stop(); _searchDebounceTimer.Start(); };
            toolbar.Children.Add(searchGrid);

            _sortCombo = new ComboBox { Width = 104, Margin = new Thickness(0, 0, 8, 2), VerticalAlignment = VerticalAlignment.Center };
            _sortCombo.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Merge_SortPlaytime", "By Playtime"), Tag = "Playtime" });
            _sortCombo.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Merge_SortName", "By Name"), Tag = "Name" });
            _sortCombo.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Merge_SortScore", "By Score"), Tag = "Score" });
            _sortCombo.SelectedIndex = 0;
            _sortCombo.SelectionChanged += delegate
            {
                if (_suppressControlEvents) return;
                var sel = _sortCombo.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag is string && _plugin != null && _plugin.Settings != null)
                {
                    _plugin.Settings.MergeSortMode = (string)sel.Tag;
                    _plugin.PersistSettingsWithoutReapply();
                }
                MarkAllTabsDirty();
                ApplyFilterToActiveTab();
            };
            toolbar.Children.Add(_sortCombo);

            _thresholdCombo = new ComboBox { Width = 86, Margin = new Thickness(0, 0, 10, 2), VerticalAlignment = VerticalAlignment.Center, ToolTip = Loc.Get("LOCPlayniteToolkit_Merge_ThresholdTip", "Minimum match score threshold") };
            int[] thresholds = new int[] { 65, 70, 75, 80, 85, 90 };
            for (int i = 0; i < thresholds.Length; i++)
            {
                _thresholdCombo.Items.Add(new ComboBoxItem { Tag = thresholds[i], Content = "≥ " + thresholds[i] + "%" });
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

            _compactCheck = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Common_Compact", "Compact"),
                Loc.Get("LOCPlayniteToolkit_Merge_CompactTip", "Toggle compact row density."));
            _compactCheck.Margin = new Thickness(0, 0, 10, 2);
            _compactCheck.Checked += OnCompactChanged;
            _compactCheck.Unchecked += OnCompactChanged;
            toolbar.Children.Add(_compactCheck);

            _autoMergeCheck = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Merge_AutoMerge", "Auto-Merge"),
                Loc.Get("LOCPlayniteToolkit_Merge_AutoMergeTip", "Automatically merge ≥95% cross-platform matches on library update."));
            _autoMergeCheck.Margin = new Thickness(0, 0, 10, 2);
            _autoMergeCheck.Checked += delegate
            {
                if (!_suppressControlEvents && _plugin != null && _plugin.MergeState != null)
                {
                    _plugin.MergeState.AutoMergeOnLibraryUpdate = true;
                    _plugin.PersistSettingsFromSubStores();
                    SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusAutoOn", "Auto-merge enabled."));
                }
            };
            _autoMergeCheck.Unchecked += delegate
            {
                if (!_suppressControlEvents && _plugin != null && _plugin.MergeState != null)
                {
                    _plugin.MergeState.AutoMergeOnLibraryUpdate = false;
                    _plugin.PersistSettingsFromSubStores();
                    SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusAutoOff", "Auto-merge disabled."));
                }
            };
            toolbar.Children.Add(_autoMergeCheck);

            Button rescanBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Merge_BtnScan", "Scan"), ToolkitButtonTone.Default, true);
            rescanBtn.Margin = new Thickness(0, 0, 5, 2);
            rescanBtn.Click += delegate { ReloadDataAsync(); };
            toolbar.Children.Add(rescanBtn);

            _autoMergeAllBtn = ToolkitUi.CreateButton(Loc.Format("LOCPlayniteToolkit_Merge_BtnMergeHighFormat", "Merge High ({0})", 0), ToolkitButtonTone.Primary, true);
            _autoMergeAllBtn.Margin = new Thickness(0, 0, 5, 2);
            _autoMergeAllBtn.Click += delegate { MergeAllHighConfidence(); };
            toolbar.Children.Add(_autoMergeAllBtn);

            Button manualBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Merge_BtnManualMerge", "Manual Merge..."), ToolkitButtonTone.Default, true);
            manualBtn.Margin = new Thickness(0, 0, 0, 2);
            manualBtn.Click += delegate { ShowManualMergeDialog(); };
            toolbar.Children.Add(manualBtn);

            headerStack.Children.Add(toolbar);

            var warnText = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Merge_DhWarning", "DuplicateHider is not running; preview mode only."), false);
            warnText.FontSize = 11.5;
            ToolkitUi.BindToneForeground(warnText, ToolkitPillTone.Danger);
            _dhWarningBanner = new Border
            {
                Background = ToolkitUi.GetPillBackground(ToolkitPillTone.Danger),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(0, 6, 0, 0),
                Visibility = Visibility.Collapsed,
                Child = warnText
            };
            headerStack.Children.Add(_dhWarningBanner);

            Border headerCard = ToolkitUi.CreateCard(headerStack, new Thickness(10, 8, 10, 6), new Thickness(0, 0, 0, 6));
            DockPanel.SetDock(headerCard, Dock.Top);
            root.Children.Add(headerCard);

            var statusBorder = new Border
            {
                BorderBrush = ToolkitUi.GetDividerBrush(),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(2, 5, 2, 0),
                Margin = new Thickness(0, 6, 0, 0)
            };
            _statusText = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Common_Ready", "Ready"), true);
            _statusText.FontSize = 11.5;
            statusBorder.Child = _statusText;
            DockPanel.SetDock(statusBorder, Dock.Bottom);
            root.Children.Add(statusBorder);

            _tabs = ToolkitUi.CreateTabControl();
            _tabs.SelectionChanged += delegate(object s, SelectionChangedEventArgs args)
            {
                if (!ReferenceEquals(args.OriginalSource, _tabs)) return;
                ApplyFilterToActiveTab();
            };

            var candGrid = new Grid { Margin = new Thickness(2, 6, 2, 2) };
            _candidatesList = ToolkitUi.CreateVirtualizedList(_cardTemplate);
            _candidatesEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Merge_EmptyScanning", "Scanning in background..."));
            _candidatesEmpty.VerticalAlignment = VerticalAlignment.Top;
            _candidatesEmpty.Visibility = Visibility.Collapsed;
            candGrid.Children.Add(_candidatesList);
            candGrid.Children.Add(_candidatesEmpty);
            _tabCandidates = new TabItem { Header = Loc.Format("LOCPlayniteToolkit_Merge_TabCandidatesFormat", "Suggestions ({0})", 0), Content = candGrid };
            _tabs.Items.Add(_tabCandidates);

            var mergedDock = new DockPanel { Margin = new Thickness(2, 6, 2, 2) };
            var subFilterBar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _subFilterAllBtn = CreateFilterToggle(Loc.Get("LOCPlayniteToolkit_Common_All", "All"), true, delegate { SetMergedFilterMode(0); });
            _subFilterAutoBtn = CreateFilterToggle(Loc.Get("LOCPlayniteToolkit_Merge_FilterAuto", "Auto"), false, delegate { SetMergedFilterMode(1); });
            _subFilterCustomBtn = CreateFilterToggle(Loc.Get("LOCPlayniteToolkit_Merge_FilterCustom", "Custom"), false, delegate { SetMergedFilterMode(2); });
            subFilterBar.Children.Add(_subFilterAllBtn);
            subFilterBar.Children.Add(_subFilterAutoBtn);
            subFilterBar.Children.Add(_subFilterCustomBtn);
            DockPanel.SetDock(subFilterBar, Dock.Top);
            mergedDock.Children.Add(subFilterBar);

            var mergedGrid = new Grid();
            _mergedList = ToolkitUi.CreateVirtualizedList(_cardTemplate);
            _mergedEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Merge_EmptyMerged", "No merged game groups."));
            _mergedEmpty.VerticalAlignment = VerticalAlignment.Top;
            _mergedEmpty.Visibility = Visibility.Collapsed;
            mergedGrid.Children.Add(_mergedList);
            mergedGrid.Children.Add(_mergedEmpty);
            mergedDock.Children.Add(mergedGrid);
            _tabMerged = new TabItem { Header = Loc.Format("LOCPlayniteToolkit_Merge_TabMergedFormat", "Merged ({0})", 0), Content = mergedDock };
            _tabs.Items.Add(_tabMerged);

            var ignoredDock = new DockPanel { Margin = new Thickness(2, 6, 2, 2) };
            var ignTopBar = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 0, 0, 6) };
            _restoreAllPairsBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Merge_BtnRestoreAll", "Restore All Dismissed"), ToolkitButtonTone.Default, true);
            _restoreAllPairsBtn.Visibility = Visibility.Collapsed;
            _restoreAllPairsBtn.Click += delegate
            {
                if (_plugin != null && _plugin.MergeState != null) _plugin.MergeState.RestoreAllPairs();
                SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusAllRestored", "All dismissed suggestions restored."));
                ReloadDataAsync();
            };
            DockPanel.SetDock(_restoreAllPairsBtn, Dock.Right);
            ignTopBar.Children.Add(_restoreAllPairsBtn);
            DockPanel.SetDock(ignTopBar, Dock.Top);
            ignoredDock.Children.Add(ignTopBar);

            var ignoredGrid = new Grid();
            _ignoredList = ToolkitUi.CreateVirtualizedList(_ignoredTemplate);
            _ignoredEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Merge_EmptyIgnored", "No ignored or standalone items."));
            _ignoredEmpty.VerticalAlignment = VerticalAlignment.Top;
            _ignoredEmpty.Visibility = Visibility.Collapsed;
            ignoredGrid.Children.Add(_ignoredList);
            ignoredGrid.Children.Add(_ignoredEmpty);
            ignoredDock.Children.Add(ignoredGrid);
            _tabIgnored = new TabItem { Header = Loc.Format("LOCPlayniteToolkit_Merge_TabIgnoredFormat", "Ignored ({0})", 0), Content = ignoredDock };
            _tabs.Items.Add(_tabIgnored);

            root.Children.Add(_tabs);
            Content = root;
        }

        private void OnCompactChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressControlEvents) return;
            if (_plugin != null && _plugin.Settings != null)
            {
                _plugin.Settings.CompactManagerRows = _compactCheck.IsChecked == true;
                _plugin.PersistSettingsWithoutReapply();
            }
            ReloadDataAsync();
        }

        private static void EnsureTemplates()
        {
            if (_cardTemplate == null)
            {
                const string cardXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding CardBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='5' Padding='{Binding CardPadding}' Margin='0,0,6,8'>" +
                    "    <StackPanel>" +
                    "      <DockPanel LastChildFill='True' Margin='0,0,0,6'>" +
                    "        <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' Visibility='{Binding CandidateActionsVisibility}'>" +
                    "          <Button Content='{Binding MergeText}' Command='{Binding MergeCommand}' IsEnabled='{Binding CanAct}' Opacity='{Binding ActionOpacity}' FontWeight='SemiBold' BorderThickness='1' BorderBrush='{Binding AccentBrush}' Padding='8,2' FontSize='11.5' Margin='0,0,5,0' Cursor='Hand'/>" +
                    "          <Button Content='{Binding DismissText}' Command='{Binding DismissCommand}' Padding='8,2' FontSize='11.5' Cursor='Hand'/>" +
                    "        </StackPanel>" +
                    "        <Button DockPanel.Dock='Right' Content='{Binding UnmergeText}' Command='{Binding UnmergeCommand}' IsEnabled='{Binding CanAct}' Opacity='{Binding ActionOpacity}' Visibility='{Binding MergedActionsVisibility}' Foreground='{Binding DangerFg}' BorderBrush='{Binding DangerBorder}' BorderThickness='1' Padding='8,2' FontSize='11.5' Cursor='Hand'/>" +
                    "        <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "          <TextBlock Text='{Binding ScoreText}' Foreground='{Binding ScoreFg}' FontSize='12' FontWeight='SemiBold' VerticalAlignment='Center' Margin='0,0,8,0' Visibility='{Binding ScoreVisibility}'/>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='13.5' FontWeight='SemiBold' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding Subtitle}' Foreground='{Binding TextMuted}' FontSize='12' VerticalAlignment='Center' Margin='7,1,0,0' Visibility='{Binding SubtitleVisibility}' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding HeaderMeta}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Margin='8,1,0,0' Visibility='{Binding HeaderMetaVisibility}'/>" +
                    "        </StackPanel>" +
                    "      </DockPanel>" +
                    "      <ItemsControl ItemsSource='{Binding Rows}' Focusable='False'>" +
                    "        <ItemsControl.ItemTemplate>" +
                    "          <DataTemplate>" +
                    "            <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='{Binding RowPadding}' Margin='0,0,0,3'>" +
                    "              <DockPanel LastChildFill='True'>" +
                    "                <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "                  <TextBlock Text='{Binding MetaText}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Margin='0,0,8,0'/>" +
                    "                  <Button Content='{Binding LocateText}' Command='{Binding LocateCommand}' Padding='7,2' FontSize='11.5' Cursor='Hand'/>" +
                    "                  <Button Content='{Binding DetachText}' Command='{Binding DetachCommand}' IsEnabled='{Binding CanDetach}' Visibility='{Binding DetachVisibility}' Foreground='{Binding DangerFg}' BorderBrush='{Binding DangerBorder}' BorderThickness='1' Padding='7,2' FontSize='11.5' Margin='5,0,0,0' Cursor='Hand'/>" +
                    "                </StackPanel>" +
                    "                <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "                  <CheckBox IsChecked='{Binding IsSelected, Mode=TwoWay}' Visibility='{Binding CheckVisibility}' VerticalAlignment='Center' Margin='0,0,7,0'/>" +
                    "                  <Image Source='{Binding IconImage}' Width='{Binding IconSize}' Height='{Binding IconSize}' Margin='0,0,7,0' VerticalAlignment='Center' Visibility='{Binding IconVisibility}' RenderOptions.BitmapScalingMode='Fant'/>" +
                    "                  <TextBlock Text='★' Foreground='{Binding AccentBrush}' FontSize='10' VerticalAlignment='Center' Margin='0,0,4,0' Visibility='{Binding PrimaryDotVisibility}' ToolTip='{Binding PrimaryTip}'/>" +
                    "                  <TextBlock Text='{Binding PrimaryTitle}' Foreground='{Binding TextPrimary}' FontSize='12.5' VerticalAlignment='Center' TextTrimming='CharacterEllipsis' ToolTip='{Binding ToolTipText}'/>" +
                    "                  <TextBlock Text='{Binding SubtitleText}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Visibility='{Binding SubtitleVisibility}' TextTrimming='CharacterEllipsis'/>" +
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
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='10,5' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <Button DockPanel.Dock='Right' Content='{Binding ActionText}' Command='{Binding RestoreCommand}' IsEnabled='{Binding CanAct}' FontWeight='SemiBold' BorderThickness='1' BorderBrush='{Binding AccentBrush}' Padding='8,2' FontSize='11.5' Cursor='Hand'/>" +
                    "      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "        <TextBlock Text='{Binding KindText}' Foreground='{Binding KindFg}' FontSize='11.5' FontWeight='Medium' VerticalAlignment='Center' Margin='0,0,8,0'/>" +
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
            btn.Margin = new Thickness(0, 0, 5, 0);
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

        public void ReloadDataAndRender() { ReloadDataAsync(); }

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
                    if (item != null && item.Tag is int && (int)item.Tag == savedThreshold) { _thresholdCombo.SelectedIndex = i; break; }
                }
                if (_thresholdCombo.SelectedIndex < 0) _thresholdCombo.SelectedIndex = 2;

                string savedSort = (_plugin.Settings != null && !string.IsNullOrWhiteSpace(_plugin.Settings.MergeSortMode)) ? _plugin.Settings.MergeSortMode : "Playtime";
                for (int i = 0; i < _sortCombo.Items.Count; i++)
                {
                    var item = _sortCombo.Items[i] as ComboBoxItem;
                    if (item != null && string.Equals(item.Tag as string, savedSort, StringComparison.OrdinalIgnoreCase)) { _sortCombo.SelectedIndex = i; break; }
                }

                _compactCheck.IsChecked = IsCompactMode();
                _autoMergeCheck.IsChecked = _plugin.MergeState == null || _plugin.MergeState.AutoMergeOnLibraryUpdate;
            }
            finally { _suppressControlEvents = false; }

            int gen = Interlocked.Increment(ref _scanGeneration);
            ToolkitThemePalette palette = ToolkitUi.GetPalette();
            bool compact = IsCompactMode();
            int threshold = _plugin.MergeState != null ? _plugin.MergeState.CandidateThreshold : 75;
            int autoThreshold = _plugin.MergeState != null ? _plugin.MergeState.AutoMergeThreshold : 95;

            SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusScanning", "Scanning..."));

            List<Game> gamesSnapshot = new List<Game>(_plugin.PlayniteApi.Database.Games);
            bool dhAvailable = _plugin.DhBridge != null && _plugin.DhBridge.IsAvailable;
            List<MergedGroupSnapshot> activeGroups = dhAvailable ? _plugin.DhBridge.GetActiveGroups() : new List<MergedGroupSnapshot>();
            HashSet<Guid> ignoredIds = dhAvailable ? _plugin.DhBridge.GetIgnoredGameIds() : new HashSet<Guid>();
            List<DismissedPairEntry> dismissedPairs = _plugin.MergeState != null ? _plugin.MergeState.GetDismissedPairs() : new List<DismissedPairEntry>();

            Task.Run(delegate
            {
                ScanSnapshot snap = BuildScanSnapshot(gamesSnapshot, activeGroups, ignoredIds, dismissedPairs, dhAvailable, threshold, autoThreshold, compact, palette);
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
            bool compact,
            ToolkitThemePalette p)
        {
            var gameById = new Dictionary<Guid, Game>(gamesSnapshot.Count);
            for (int i = 0; i < gamesSnapshot.Count; i++)
            {
                Game g = gamesSnapshot[i];
                if (g != null && g.Id != Guid.Empty) gameById[g.Id] = g;
            }

            List<MergeCandidateGroup> candidates = MergeMatcher.FindCandidateGroups(
                gamesSnapshot, _plugin.Store, _plugin.MergeState, activeGroups, ignoredIds, threshold);

            int highCount = 0;
            var candidateCards = new List<MergeCardVm>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                MergeCandidateGroup cand = candidates[i];
                if (cand.BestScore >= autoThreshold) highCount++;
                candidateCards.Add(BuildCandidateCardVm(cand, dhAvailable, compact, p));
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
                mergedCards.Add(BuildMergedCardVm(grp, grpGames, dhAvailable, compact, p));
            }

            string standaloneKind = Loc.Get("LOCPlayniteToolkit_Merge_KindStandalone", "Standalone");
            string restoreMergeBtn = Loc.Get("LOCPlayniteToolkit_Merge_BtnRestoreMerge", "Allow Merge");
            string dismissedKind = Loc.Get("LOCPlayniteToolkit_Merge_KindDismissed", "Dismissed");
            string restoreBtn = Loc.Get("LOCPlayniteToolkit_Merge_BtnRestore", "Restore");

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
                    KindText = standaloneKind,
                    KindFg = p.Warning,
                    Title = g.Name ?? string.Empty,
                    Subtitle = sp,
                    SubtitleVisibility = string.IsNullOrEmpty(sp) ? Visibility.Collapsed : Visibility.Visible,
                    ActionText = restoreMergeBtn,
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
                            SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusRestored", "Restored \"{0}\".", captured.Name));
                            ScheduleRefreshOnUiThread();
                        }
                        else SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusRestoreFail", "Restore failed: {0}", err ?? Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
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
                    KindText = dismissedKind,
                    KindFg = p.TextMuted,
                    Title = desc,
                    Subtitle = string.Empty,
                    SubtitleVisibility = Visibility.Collapsed,
                    ActionText = restoreBtn,
                    CanAct = true,
                    RowBg = p.Row,
                    BorderBrush = p.Border,
                    TextPrimary = p.TextPrimary,
                    TextMuted = p.TextMuted,
                    AccentBrush = p.Accent,
                    RestoreCommand = new ToolkitRelayCommand(delegate
                    {
                        if (_plugin.MergeState != null) _plugin.MergeState.RestorePair(pair.GameAId, pair.GameBId);
                        SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusPairRestored", "Suggestion restored."));
                        ReloadDataAsync();
                    })
                });
            }

            return new ScanSnapshot
            {
                DhAvailable = dhAvailable,
                HighConfidenceCount = highCount,
                IgnoredTotal = ignoredIds.Count + dismissedPairs.Count,
                RawCandidates = candidates,
                CandidateCards = candidateCards,
                MergedCards = mergedCards,
                IgnoredRows = ignoredRows,
                DismissedPairCount = dismissedPairs.Count
            };
        }

        private MergeCardVm BuildCandidateCardVm(MergeCandidateGroup cand, bool dhAvailable, bool compact, ToolkitThemePalette p)
        {
            ToolkitPillTone scoreTone = cand.BestScore >= 95 ? ToolkitPillTone.Success : (cand.BestScore >= 85 ? ToolkitPillTone.Warning : ToolkitPillTone.Accent);
            ulong pt = 0;
            var rows = new List<MergeRowVm>(cand.Games.Count);
            for (int i = 0; i < cand.Games.Count; i++)
            {
                Game g = cand.Games[i];
                pt += g.Playtime;
                rows.Add(BuildRowVm(g, true, false, false, false, null, compact, p));
            }

            return new MergeCardVm
            {
                SearchBlob = BuildSearchBlob(cand.ProposedName, cand.SubtitleName, cand.Games),
                ScoreValue = cand.BestScore,
                TotalPlaytime = pt,
                ScoreText = cand.BestScore + "%",
                ScoreFg = p.GetToneFg(scoreTone),
                ScoreVisibility = Visibility.Visible,
                Title = cand.ProposedName ?? string.Empty,
                Subtitle = cand.SubtitleName ?? string.Empty,
                SubtitleVisibility = (!compact && !string.IsNullOrEmpty(cand.SubtitleName)) ? Visibility.Visible : Visibility.Collapsed,
                HeaderMeta = cand.PrimaryReason ?? string.Empty,
                HeaderMetaVisibility = (!compact && !string.IsNullOrEmpty(cand.PrimaryReason)) ? Visibility.Visible : Visibility.Collapsed,
                MergeText = Loc.Get("LOCPlayniteToolkit_Merge_BtnMerge", "Merge"),
                DismissText = Loc.Get("LOCPlayniteToolkit_Merge_BtnDismiss", "Dismiss"),
                UnmergeText = Loc.Get("LOCPlayniteToolkit_Merge_BtnUnmerge", "Unmerge"),
                CardPadding = compact ? new Thickness(10, 7, 10, 5) : new Thickness(12, 9, 12, 6),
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
                    for (int k = 0; k < rows.Count; k++) if (rows[k].IsSelected) selectedIds.Add(rows[k].GameId);
                    if (selectedIds.Count < 2) { SetStatus(Loc.Get("LOCPlayniteToolkit_Merge_StatusNeedTwo", "Select at least 2 games.")); return; }
                    string err = null;
                    if (_plugin.DhBridge != null && _plugin.DhBridge.MergeGames(cand.ProposedName, selectedIds, out err))
                    {
                        if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(selectedIds);
                        SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusMerged", "Merged \"{0}\" ({1} copies).", cand.ProposedName, selectedIds.Count));
                        ScheduleRefreshOnUiThread();
                    }
                    else SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusMergeFail", "Merge failed: {0}", err ?? Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
                }),
                DismissCommand = new ToolkitRelayCommand(delegate
                {
                    if (_plugin.MergeState != null) _plugin.MergeState.DismissGroup(cand.Games, cand.ProposedName);
                    SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusDismissed", "Dismissed \"{0}\".", cand.ProposedName));
                    ReloadDataAsync();
                })
            };
        }

        private MergeCardVm BuildMergedCardVm(MergedGroupSnapshot grp, List<Game> games, bool dhAvailable, bool compact, ToolkitThemePalette p)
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

            ulong pt = 0;
            var rows = new List<MergeRowVm>(games.Count);
            for (int i = 0; i < games.Count; i++)
            {
                Game g = games[i];
                pt += g.Playtime;
                Game capturedG = g;
                rows.Add(BuildRowVm(
                    g, false, i == 0, true, dhAvailable,
                    delegate
                    {
                        string err = null;
                        if (_plugin.DhBridge != null && _plugin.DhBridge.DetachGameFromGroup(capturedG.Id, grp.GameIds, out err))
                        {
                            SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusDetached", "Detached \"{0}\".", capturedG.Name));
                            ScheduleRefreshOnUiThread();
                        }
                        else SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusDetachFail", "Detach failed: {0}", err ?? Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
                    },
                    compact, p));
            }

            string customSuffix = grp.IsCustomGroup ? Loc.Get("LOCPlayniteToolkit_Merge_MetaCustomSuffix", " · Custom") : string.Empty;
            string meta = Loc.Format("LOCPlayniteToolkit_Merge_MetaCopiesFormat", "{0} copies{1}", games.Count, customSuffix);
            return new MergeCardVm
            {
                SearchBlob = BuildSearchBlob(primaryTitle, subTitle, games),
                IsCustomGroup = grp.IsCustomGroup,
                ScoreValue = 100,
                TotalPlaytime = pt,
                ScoreVisibility = Visibility.Collapsed,
                Title = primaryTitle ?? string.Empty,
                Subtitle = subTitle ?? string.Empty,
                SubtitleVisibility = (!compact && !string.IsNullOrEmpty(subTitle)) ? Visibility.Visible : Visibility.Collapsed,
                HeaderMeta = meta,
                HeaderMetaVisibility = Visibility.Visible,
                MergeText = Loc.Get("LOCPlayniteToolkit_Merge_BtnMerge", "Merge"),
                DismissText = Loc.Get("LOCPlayniteToolkit_Merge_BtnDismiss", "Dismiss"),
                UnmergeText = Loc.Get("LOCPlayniteToolkit_Merge_BtnUnmerge", "Unmerge"),
                CardPadding = compact ? new Thickness(10, 7, 10, 5) : new Thickness(12, 9, 12, 6),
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
                        SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusUnmerged", "Unmerged \"{0}\".", primaryTitle));
                        ScheduleRefreshOnUiThread();
                    }
                    else SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusUnmergeFail", "Unmerge failed: {0}", err ?? Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
                })
            };
        }

        private MergeRowVm BuildRowVm(
            Game g,
            bool showCheck,
            bool isPrimary,
            bool showDetach,
            bool canDetach,
            Action detachAction,
            bool compact,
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

            var metaParts = new List<string> { FormatSourcePlatform(g) };
            string pt = FormatPlaytime(g.Playtime);
            if (!string.IsNullOrEmpty(pt)) metaParts.Add(pt);
            if (g.IsInstalled) metaParts.Add(Loc.Get("LOCPlayniteToolkit_Merge_TagInstalled", "Installed"));

            Guid gid = g.Id;
            return new MergeRowVm(ResolveIconLazy, iconPath)
            {
                GameId = gid,
                IsSelected = true,
                CheckVisibility = showCheck ? Visibility.Visible : Visibility.Collapsed,
                PrimaryDotVisibility = isPrimary ? Visibility.Visible : Visibility.Collapsed,
                PrimaryTip = Loc.Get("LOCPlayniteToolkit_Merge_PrimaryTip", "Current primary copy"),
                PrimaryTitle = primary ?? string.Empty,
                SubtitleText = string.IsNullOrEmpty(subtitle) ? string.Empty : (" · " + subtitle),
                SubtitleVisibility = (!compact && !string.IsNullOrEmpty(subtitle)) ? Visibility.Visible : Visibility.Collapsed,
                ToolTipText = tip ?? g.Name,
                MetaText = string.Join(" · ", metaParts.ToArray()),
                LocateText = Loc.Get("LOCPlayniteToolkit_Common_Locate", "Locate"),
                DetachText = Loc.Get("LOCPlayniteToolkit_Merge_BtnDetach", "Detach"),
                IconSize = compact ? 16 : 20,
                RowPadding = compact ? new Thickness(7, 3, 7, 3) : new Thickness(9, 5, 9, 5),
                RowBg = p.Row,
                BorderBrush = p.Border,
                TextPrimary = p.TextPrimary,
                TextMuted = p.TextMuted,
                AccentBrush = p.Accent,
                DangerFg = p.Danger,
                DangerBorder = p.DangerBorder,
                DetachVisibility = showDetach ? Visibility.Visible : Visibility.Collapsed,
                CanDetach = canDetach,
                LocateCommand = new ToolkitRelayCommand(delegate
                {
                    try { _plugin.PlayniteApi.MainView.SwitchToLibraryView(); _plugin.PlayniteApi.MainView.SelectGame(gid); } catch { }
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

            _tabCandidates.Header = Loc.Format("LOCPlayniteToolkit_Merge_TabCandidatesFormat", "Suggestions ({0})", _allCandidateCards.Count);
            _tabMerged.Header = Loc.Format("LOCPlayniteToolkit_Merge_TabMergedFormat", "Merged ({0})", _allMergedCards.Count);
            _tabIgnored.Header = Loc.Format("LOCPlayniteToolkit_Merge_TabIgnoredFormat", "Ignored ({0})", snap.IgnoredTotal);

            _autoMergeAllBtn.Content = Loc.Format("LOCPlayniteToolkit_Merge_BtnMergeHighFormat", "Merge High ({0})", snap.HighConfidenceCount);
            _autoMergeAllBtn.IsEnabled = snap.DhAvailable && snap.HighConfidenceCount > 0;
            _autoMergeAllBtn.Opacity = _autoMergeAllBtn.IsEnabled ? 1.0 : 0.45;
            _restoreAllPairsBtn.Visibility = snap.DismissedPairCount > 0 ? Visibility.Visible : Visibility.Collapsed;

            MarkAllTabsDirty();
            ApplyFilterToActiveTab();
            SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusSummaryFormat", "{0} merged · {1} suggestions", _allMergedCards.Count, _allCandidateCards.Count));
        }

        private List<MergeCardVm> SortCards(IEnumerable<MergeCardVm> cards, bool isCandidates)
        {
            ComboBoxItem sel = _sortCombo != null ? (_sortCombo.SelectedItem as ComboBoxItem) : null;
            string mode = (sel != null && sel.Tag is string) ? (string)sel.Tag : "Playtime";
            if (string.Equals(mode, "Name", StringComparison.OrdinalIgnoreCase))
                return cards.OrderBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (string.Equals(mode, "Score", StringComparison.OrdinalIgnoreCase) && isCandidates)
                return cards.OrderByDescending(c => c.ScoreValue).ThenByDescending(c => c.TotalPlaytime).ToList();
            return cards.OrderByDescending(c => c.TotalPlaytime).ThenBy(c => c.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private void ApplyFilterToActiveTab()
        {
            if (_tabs == null) return;
            int idx = _tabs.SelectedIndex;
            if (idx < 0 || idx > 2 || !_tabDirty[idx]) return;
            _tabDirty[idx] = false;

            string filter = _searchBox != null ? (_searchBox.Text ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;

            if (idx == 0)
            {
                IEnumerable<MergeCardVm> q = string.IsNullOrEmpty(filter)
                    ? _allCandidateCards
                    : _allCandidateCards.Where(c => c.SearchBlob != null && c.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0);
                List<MergeCardVm> list = SortCards(q, true);
                _candidatesList.ItemsSource = list;
                UpdateEmptyState(_candidatesEmpty, list.Count == 0,
                    string.IsNullOrEmpty(filter)
                        ? Loc.Get("LOCPlayniteToolkit_Merge_EmptyCandidates", "No merge suggestions at current threshold.")
                        : Loc.Get("LOCPlayniteToolkit_Merge_EmptySearch", "No matching suggestions."));
            }
            else if (idx == 1)
            {
                IEnumerable<MergeCardVm> q = _allMergedCards.Where(c =>
                    (_mergedFilterMode == 0 || (_mergedFilterMode == 1 && !c.IsCustomGroup) || (_mergedFilterMode == 2 && c.IsCustomGroup)) &&
                    (string.IsNullOrEmpty(filter) || (c.SearchBlob != null && c.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0)));
                List<MergeCardVm> list = SortCards(q, false);
                _mergedList.ItemsSource = list;
                UpdateEmptyState(_mergedEmpty, list.Count == 0, Loc.Get("LOCPlayniteToolkit_Merge_EmptyMergedFilter", "No matching merged groups."));
            }
            else
            {
                List<IgnoredRowVm> list = string.IsNullOrEmpty(filter)
                    ? _allIgnoredRows
                    : _allIgnoredRows.Where(r => r.SearchBlob != null && r.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0).ToList();
                _ignoredList.ItemsSource = list;
                UpdateEmptyState(_ignoredEmpty, list.Count == 0, Loc.Get("LOCPlayniteToolkit_Merge_EmptyIgnored", "No ignored or standalone items."));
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
            var requests = new List<MergeGroupRequest>();
            var allIds = new List<Guid>();

            for (int i = 0; i < _cachedRawCandidates.Count; i++)
            {
                MergeCandidateGroup cand = _cachedRawCandidates[i];
                if (cand.BestScore < autoThreshold || cand.Games.Count < 2) continue;
                var ids = new List<Guid>(cand.Games.Count);
                for (int k = 0; k < cand.Games.Count; k++)
                {
                    ids.Add(cand.Games[k].Id);
                    allIds.Add(cand.Games[k].Id);
                }
                requests.Add(new MergeGroupRequest(cand.ProposedName, ids));
            }

            if (requests.Count == 0) return;

            int mergedGroups;
            string lastErr;
            if (_plugin.DhBridge.MergeGameGroups(requests, out mergedGroups, out lastErr) && mergedGroups > 0)
            {
                if (_plugin.MergeState != null) _plugin.MergeState.UndismissGames(allIds);
                SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusMergedHigh", "Merged {0} high-confidence group(s).", mergedGroups));
                ScheduleRefreshOnUiThread();
            }
            else if (!string.IsNullOrEmpty(lastErr)) SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusMergeFail", "Merge failed: {0}", lastErr));
        }

        private void ShowManualMergeDialog()
        {
            if (_plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null) return;
            EnsureTemplates();
            ToolkitThemePalette p = ToolkitUi.GetPalette();

            var options = new WindowCreationOptions { ShowMinimizeButton = false, ShowMaximizeButton = false, ShowCloseButton = true };
            Window win = _plugin.PlayniteApi.Dialogs.CreateWindow(options);
            win.Title = Loc.Get("LOCPlayniteToolkit_Merge_ManualTitle", "Manual Merge Group");
            win.Width = 580;
            win.Height = 500;
            win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            try { Window owner = _plugin.PlayniteApi.Dialogs.GetCurrentAppWindow(); if (owner != null) win.Owner = owner; } catch { }

            var root = new DockPanel { Margin = new Thickness(14) };

            TextBox searchBox;
            Grid searchGrid = ToolkitUi.CreateSearchInput(Loc.Get("LOCPlayniteToolkit_Merge_ManualSearchHint", "Search and select 2 or more games..."), double.NaN, out searchBox);
            searchGrid.Margin = new Thickness(0, 0, 0, 8);
            DockPanel.SetDock(searchGrid, Dock.Top);
            root.Children.Add(searchGrid);

            var footerDock = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 10, 0, 0) };
            var selCountText = ToolkitUi.CreateLabel(Loc.Format("LOCPlayniteToolkit_Merge_ManualSelectedFormat", "{0} selected", 0), true);
            selCountText.FontSize = 12;
            DockPanel.SetDock(selCountText, Dock.Left);
            footerDock.Children.Add(selCountText);

            var btnRight = new StackPanel { Orientation = Orientation.Horizontal };
            Button okBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Merge_BtnMerge", "Merge"), ToolkitButtonTone.Primary, false);
            okBtn.IsEnabled = false;
            okBtn.Opacity = 0.45;
            okBtn.Margin = new Thickness(0, 0, 8, 0);
            btnRight.Children.Add(okBtn);

            Button cancelBtn = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Common_Cancel", "Cancel"), ToolkitButtonTone.Default, false);
            cancelBtn.Click += delegate { win.Close(); };
            btnRight.Children.Add(cancelBtn);
            DockPanel.SetDock(btnRight, Dock.Right);
            footerDock.Children.Add(btnRight);

            DockPanel.SetDock(footerDock, Dock.Bottom);
            root.Children.Add(footerDock);

            ItemsControl pickList = ToolkitUi.CreateVirtualizedList(_manualPickTemplate);
            root.Children.Add(ToolkitUi.CreateCard(pickList, new Thickness(6, 4, 6, 4), new Thickness(0)));

            var allRows = new List<ManualPickRowVm>();
            Action updateSelectionState = delegate
            {
                int cnt = 0;
                for (int i = 0; i < allRows.Count; i++) if (allRows[i].IsSelected) cnt++;
                selCountText.Text = Loc.Format("LOCPlayniteToolkit_Merge_ManualSelectedFormat", "{0} selected", cnt);
                okBtn.IsEnabled = cnt >= 2;
                okBtn.Opacity = okBtn.IsEnabled ? 1.0 : 0.45;
            };

            foreach (Game g in _plugin.PlayniteApi.Database.Games)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                string pr, sb, tip;
                if (_plugin.Store != null) _plugin.Store.ResolveDisplay(g, out pr, out sb, out tip);
                else { pr = g.Name; sb = null; }

                string label = (!string.IsNullOrEmpty(sb) ? (pr + " (" + sb + ")") : pr) + "  [" + FormatSourcePlatform(g) + "]";
                allRows.Add(new ManualPickRowVm(updateSelectionState)
                {
                    GameId = g.Id,
                    Label = label,
                    SearchBlob = BuildSearchBlob(pr, sb, new List<Game> { g }),
                    TextPrimary = p.TextPrimary
                });
            }
            allRows.Sort(delegate(ManualPickRowVm a, ManualPickRowVm b) { return string.Compare(a.Label, b.Label, StringComparison.OrdinalIgnoreCase); });

            var dlgDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            Action applyDlgFilter = delegate
            {
                string q = (searchBox.Text ?? string.Empty).Trim().ToLowerInvariant();
                pickList.ItemsSource = string.IsNullOrEmpty(q)
                    ? allRows
                    : allRows.Where(r => r.IsSelected || (r.SearchBlob != null && r.SearchBlob.IndexOf(q, StringComparison.Ordinal) >= 0)).ToList();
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
                    SetStatus(Loc.Format("LOCPlayniteToolkit_Merge_StatusMerged", "Merged \"{0}\" ({1} copies).", groupName, ids.Count));
                    ScheduleRefreshOnUiThread();
                    win.Close();
                }
                else
                {
                    _plugin.PlayniteApi.Dialogs.ShowMessage(
                        Loc.Format("LOCPlayniteToolkit_Merge_StatusMergeFail", "Merge failed: {0}", err ?? Loc.Get("LOCPlayniteToolkit_Merge_ManualFail", "DuplicateHider unavailable")),
                        Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Cross-Platform Merge"));
                }
            };

            applyDlgFilter();
            win.Content = root;
            win.ShowDialog();
        }

        private string BuildSearchBlob(string title, string subtitle, List<Game> games)
        {
            var parts = new List<string>();
            if (!string.IsNullOrEmpty(title)) { parts.Add(title); parts.Add(NameUtils.NormalizeName(title)); }
            if (!string.IsNullOrEmpty(subtitle)) parts.Add(subtitle);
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
                if (!File.Exists(fullPath)) { _iconCache[fullPath] = null; return null; }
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
            catch { _iconCache[fullPath] = null; return null; }
        }

        private static Game TryLookupByStringId(string idStr, Dictionary<Guid, Game> map)
        {
            Guid gid;
            if (string.IsNullOrEmpty(idStr) || !Guid.TryParse(idStr, out gid)) return null;
            Game g;
            return map.TryGetValue(gid, out g) ? g : null;
        }

        private static string FormatSourcePlatform(Game g)
        {
            if (g == null) return string.Empty;
            string src = (g.Source != null && !string.IsNullOrEmpty(g.Source.Name)) ? g.Source.Name : Loc.Get("LOCPlayniteToolkit_Common_Local", "Local");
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
            return string.Format(CultureInfo.InvariantCulture, "{0}m", Math.Max(1, (int)(seconds / 60)));
        }

        private void SetStatus(string message) { if (_statusText != null) _statusText.Text = message ?? string.Empty; }
    }
}
