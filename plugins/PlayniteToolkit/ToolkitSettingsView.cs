using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class ToolkitSettingsView : UserControl
    {
        private readonly ToolkitSettingsViewModel _vm;
        private bool _isLoadingUi;

        // Tab 1: Display & General
        private CheckBox _chkShowMergeSidebar;
        private CheckBox _chkShowPs5Sidebar;
        private CheckBox _chkCompactRows;
        private CheckBox _chkMultiDisplay;
        private CheckBox _chkMultiAutoFetch;
        private CheckBox _chkMultiNormalize;
        private CheckBox _chkMultiSearch;
        private CheckBox _chkAutoExcludeDemos;
        private CheckBox _chkShowCopyDiffBadge;
        private CheckBox _chkShowGroupPsPlus;
        private CheckBox _chkGroupSamePlatformIcons;
        private CheckBox _chkDisableIconDoubleClick;

        // Tab 2: Merge & Ordering
        private CheckBox _chkMergeEnable;
        private StackPanel _mergeSubPanel;
        private CheckBox _chkMergeAuto;
        private ComboBox _cmbAutoMergeThreshold;
        private ComboBox _cmbCandidateThreshold;
        private CheckBox _chkCustomOrder;
        private StackPanel _orderSubPanel;
        private StackPanel _orderListPanel;
        private List<CompletionStatus> _workingOrder = new List<CompletionStatus>();

        // Tab 3: Achievements & Beaten
        private CheckBox _chkBeatenEnable;
        private StackPanel _beatenSubPanel;
        private CheckBox _chkBeatenAutoApply;
        private CheckBox _chkBeatenProgFallback;
        private CheckBox _chkBeatenSyncGroups;
        private ComboBox _cmbBeatenTargetStatus;
        private CheckBox _chkShowBeatenBadge;
        private CheckBox _chkPsnStrict;
        private TextBlock _txtPsnStatus;
        private CheckBox _chkTgThrottle;
        private StackPanel _tgSubPanel;
        private ComboBox _cmbTgInterval;
        private ComboBox _cmbTgRetries;
        private ComboBox _cmbTgCooldown;
        private CheckBox _chkTgSkipZero;
        private CheckBox _chkTgSkipCompleted;
        private CheckBox _chkTgSkipTa;
        private CheckBox _chkTgPreferTt;
        private TextBlock _txtTgStatus;

        // Tab 4: PS5 Control
        private CheckBox _chkPs5Enable;
        private StackPanel _ps5SubPanel;
        private CheckBox _chkPs5SyncStartup;
        private CheckBox _chkPs5SyncLibUpdate;
        private ComboBox _cmbPs5PlayMode;
        private TextBlock _txtPs5Status;

        private sealed class StatusChoice
        {
            public Guid Id { get; set; }
            public string Label { get; set; }
            public override string ToString() { return Label ?? string.Empty; }
        }

        public ToolkitSettingsView(ToolkitSettingsViewModel vm)
        {
            _vm = vm;
            DataContext = vm;
            Background = Brushes.Transparent;

            BuildLayout();

            if (_vm != null) _vm.SettingsReloaded += OnSettingsReloaded;
            Loaded += delegate { SyncUiFromSettings(); };
            Unloaded += delegate
            {
                if (_vm != null) _vm.SettingsReloaded -= OnSettingsReloaded;
            };

            SyncUiFromSettings();
        }

        private void OnSettingsReloaded(object sender, EventArgs e)
        {
            if (Dispatcher != null && !Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(new Action(SyncUiFromSettings));
            else SyncUiFromSettings();
        }

        private void BuildLayout()
        {
            TabControl tabs = ToolkitUi.CreateTabControl();
            tabs.Margin = new Thickness(10, 6, 10, 6);
            tabs.Items.Add(new TabItem { Header = "界面与常规", Content = WrapScroll(BuildGeneralTab()) });
            tabs.Items.Add(new TabItem { Header = "跨平台与排序", Content = WrapScroll(BuildMergeAndOrderTab()) });
            tabs.Items.Add(new TabItem { Header = "成就与通关", Content = WrapScroll(BuildAchievementsTab()) });
            tabs.Items.Add(new TabItem { Header = "PS5 控制", Content = WrapScroll(BuildPs5Tab()) });
            Content = tabs;
        }

        private static ScrollViewer WrapScroll(UIElement content)
        {
            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = content,
                Padding = new Thickness(2, 8, 8, 6)
            };
        }

        private UIElement BuildGeneralTab()
        {
            var stack = new StackPanel();

            // Page & Sidebar Display Controls
            var displayBody = new StackPanel();
            displayBody.Children.Add(ToolkitUi.CreateSectionHeading("页面与侧边栏显示", null));

            var displayRow = new WrapPanel();
            _chkShowMergeSidebar = BindToggle(ToolkitUi.CreateCheckBox("侧边栏显示「跨平台合并」", "关闭后仍可从扩展菜单打开；侧边栏显隐重启生效。"));
            _chkShowMergeSidebar.Margin = new Thickness(0, 2, 18, 4);
            displayRow.Children.Add(_chkShowMergeSidebar);

            _chkShowPs5Sidebar = BindToggle(ToolkitUi.CreateCheckBox("侧边栏显示「PS5 控制台」", "关闭后仍可从扩展菜单打开；侧边栏显隐重启生效。"));
            _chkShowPs5Sidebar.Margin = new Thickness(0, 2, 18, 4);
            displayRow.Children.Add(_chkShowPs5Sidebar);

            _chkCompactRows = BindToggle(ToolkitUi.CreateCheckBox("管理页使用紧凑行高", "在跨平台合并页与 PS5 控制台默认使用紧凑单行视图。"));
            _chkCompactRows.Margin = new Thickness(0, 2, 0, 4);
            displayRow.Children.Add(_chkCompactRows);

            displayBody.Children.Add(displayRow);
            stack.Children.Add(ToolkitUi.CreateCard(displayBody));

            // Multilingual Names
            var multiBody = new StackPanel();
            multiBody.Children.Add(ToolkitUi.CreateSectionHeading("多语言名称与搜索", null));

            var multiGrid = CreateTwoColumnGrid();
            _chkMultiDisplay = AddGridCheck(multiGrid, 0, 0, "双语标题显示", "英文主标题 + 中文副标题，关闭恢复原名。");
            _chkMultiAutoFetch = AddGridCheck(multiGrid, 0, 1, "刷新库自动在线补全", "从 Steam / Wikidata 拉取官方中英文名。");
            _chkMultiNormalize = AddGridCheck(multiGrid, 1, 0, "中文主名规范化为英文", "中文保留在副标题与搜索中，便于排序与合并。");
            _chkMultiSearch = AddGridCheck(multiGrid, 1, 1, "全局搜索 m 前缀检索", "Ctrl+F 中使用 m 前缀支持中英文/缩写/别名搜索。");
            multiBody.Children.Add(multiGrid);

            var multiBtns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            AddActionBtn(multiBtns, "补全缺失名称", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.FetchMissingNamesWithProgress(); });
            AddActionBtn(multiBtns, "规范英文主名", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.NormalizeAllCjkGameNamesWithFeedback(); });
            AddActionBtn(multiBtns, "重载缓存", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.ReloadCacheAndNotify(); });
            multiBody.Children.Add(multiBtns);
            stack.Children.Add(ToolkitUi.CreateCard(multiBody));

            // Library Hygiene & Platform Icons
            var hygieneBody = new StackPanel();
            hygieneBody.Children.Add(ToolkitUi.CreateSectionHeading("库清理与平台徽标", null));

            var hygGrid = CreateTwoColumnGrid();
            _chkAutoExcludeDemos = AddGridCheck(hygGrid, 0, 0, "自动清理并排除 Demo / 附赠内容", "启动与刷新库时移除试玩版和数字画集并加入排除列表。");
            _chkShowCopyDiffBadge = AddGridCheck(hygGrid, 0, 1, "同平台副本显示 SKU / 区域差异", "同平台多份副本时在详情页展示差异胶囊。");
            _chkShowGroupPsPlus = AddGridCheck(hygGrid, 1, 0, "合并组共享金色 PS+ 徽标", "同组含 PS+ 副本时首选其他平台也显示 PS+ 标识。");
            _chkGroupSamePlatformIcons = AddGridCheck(hygGrid, 1, 1, "同生态平台图标相邻分组", "PS5/PS4 或多个 Xbox 版本图标相邻排列。");
            _chkDisableIconDoubleClick = AddGridCheck(hygGrid, 2, 0, "禁止双击平台图标启动游戏", "保留单击切换与右键菜单，防止误触启动。");
            hygieneBody.Children.Add(hygGrid);

            var hygBtns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            AddActionBtn(hygBtns, "立即清理 Demo", ToolkitButtonTone.Primary, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunDemoCleanupWithFeedback(); });
            hygieneBody.Children.Add(hygBtns);
            stack.Children.Add(ToolkitUi.CreateCard(hygieneBody));

            return stack;
        }

        private UIElement BuildMergeAndOrderTab()
        {
            var stack = new StackPanel();

            var mergeBody = new StackPanel();
            mergeBody.Children.Add(ToolkitUi.CreateSectionHeading("跨平台合并 (DuplicateHider)", null));

            _chkMergeEnable = BindToggle(ToolkitUi.CreateCheckBox("启用跨平台合并管理", "基于词元相似度识别跨平台副本并与 DuplicateHider 实时联动。", true));
            mergeBody.Children.Add(_chkMergeEnable);

            _mergeSubPanel = new StackPanel { Margin = new Thickness(20, 2, 0, 0) };
            _chkMergeAuto = BindToggle(ToolkitUi.CreateCheckBox("刷新库时自动合并高置信副本", "仅自动合并达到下方阈值的跨平台副本。"));
            _mergeSubPanel.Children.Add(_chkMergeAuto);

            var thRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            thRow.Children.Add(CreateInlineLabel("自动阈值："));
            _cmbAutoMergeThreshold = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] autoVals = new int[] { 85, 90, 95, 98, 100 };
            for (int i = 0; i < autoVals.Length; i++)
            {
                _cmbAutoMergeThreshold.Items.Add(new ComboBoxItem { Content = autoVals[i] == 95 ? "95% (推荐)" : (autoVals[i] + "%"), Tag = autoVals[i] });
            }
            _cmbAutoMergeThreshold.SelectionChanged += OnThresholdChanged;
            thRow.Children.Add(_cmbAutoMergeThreshold);

            thRow.Children.Add(CreateInlineLabel("候选阈值："));
            _cmbCandidateThreshold = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] candVals = new int[] { 65, 70, 75, 80, 85, 90 };
            for (int i = 0; i < candVals.Length; i++)
            {
                _cmbCandidateThreshold.Items.Add(new ComboBoxItem { Content = candVals[i] == 75 ? "75% (推荐)" : (candVals[i] + "%"), Tag = candVals[i] });
            }
            _cmbCandidateThreshold.SelectionChanged += OnThresholdChanged;
            thRow.Children.Add(_cmbCandidateThreshold);

            AddActionBtn(thRow, "打开合并管理...", ToolkitButtonTone.Primary, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenMergeManagerWindow(); });
            _mergeSubPanel.Children.Add(thRow);
            mergeBody.Children.Add(_mergeSubPanel);
            stack.Children.Add(ToolkitUi.CreateCard(mergeBody));

            // CompletionStatus Group Ordering
            var orderBody = new StackPanel();
            orderBody.Children.Add(ToolkitUi.CreateSectionHeading("完成状态分组排序", null));

            var orderTop = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            Button btnReset = ToolkitUi.CreateButton("恢复默认", ToolkitButtonTone.Default, true);
            btnReset.Click += delegate
            {
                if (_vm != null && _vm.Plugin != null && _vm.Plugin.PlayniteApi != null)
                {
                    _workingOrder = CompletionStatusOrderPatcher.GetRecommendedDefaultOrder(_vm.Plugin.PlayniteApi);
                    WriteWorkingOrderToSettings();
                    RenderOrderList();
                }
            };
            DockPanel.SetDock(btnReset, Dock.Right);
            orderTop.Children.Add(btnReset);

            _chkCustomOrder = BindToggle(ToolkitUi.CreateCheckBox("启用自定义分组顺序", "不修改状态原名，保存后主视图实时重排。", true));
            orderTop.Children.Add(_chkCustomOrder);
            orderBody.Children.Add(orderTop);

            _orderSubPanel = new StackPanel { Margin = new Thickness(20, 4, 0, 0) };
            _orderListPanel = new StackPanel();
            _orderSubPanel.Children.Add(_orderListPanel);
            orderBody.Children.Add(_orderSubPanel);
            stack.Children.Add(ToolkitUi.CreateCard(orderBody));

            return stack;
        }

        private UIElement BuildAchievementsTab()
        {
            var stack = new StackPanel();

            var beatenBody = new StackPanel();
            beatenBody.Children.Add(ToolkitUi.CreateSectionHeading("自动通关追踪 (WinCondition)", null));

            _chkBeatenEnable = BindToggle(ToolkitUi.CreateCheckBox("启用自动通关追踪", "监听 PlayniteAchievements 成就缓存并自动同步。", true));
            beatenBody.Children.Add(_chkBeatenEnable);

            _beatenSubPanel = new StackPanel { Margin = new Thickness(20, 2, 0, 4) };
            var beatGrid = CreateTwoColumnGrid();
            _chkBeatenAutoApply = AddGridCheck(beatGrid, 0, 0, "自动写入「已通关」", "绝不降级已标记为 Completed 的游戏。");
            _chkBeatenProgFallback = AddGridCheck(beatGrid, 0, 1, "主线 Progression 全解锁兜底", "未标 WinCondition 时，本体主线流程成就（≥3项）全解锁自动判定。");
            _chkBeatenSyncGroups = AddGridCheck(beatGrid, 1, 0, "跨平台合并组同步状态", "同组任一平台通关即同步整组；徽章仅在通关平台显示。");
            _chkShowBeatenBadge = AddGridCheck(beatGrid, 1, 1, "详情页显示已通关徽章", "实时生效。");
            _beatenSubPanel.Children.Add(beatGrid);

            var targetRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            targetRow.Children.Add(CreateInlineLabel("目标状态："));
            _cmbBeatenTargetStatus = new ComboBox { Width = 190, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
            _cmbBeatenTargetStatus.SelectionChanged += OnTargetStatusChanged;
            targetRow.Children.Add(_cmbBeatenTargetStatus);
            AddActionBtn(targetRow, "审计窗口...", ToolkitButtonTone.Primary, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenAuditWindow(0); });
            AddActionBtn(targetRow, "立即扫描", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunBeatenScanWithFeedback(); });
            _beatenSubPanel.Children.Add(targetRow);
            beatenBody.Children.Add(_beatenSubPanel);
            stack.Children.Add(ToolkitUi.CreateCard(beatenBody));

            // PSN Strict Match
            var psnBody = new StackPanel();
            psnBody.Children.Add(ToolkitUi.CreateSectionHeading("PSN 奖杯严格匹配", null));
            _chkPsnStrict = BindToggle(ToolkitUi.CreateCheckBox("仅允许精确 npTitleId 匹配", "禁用按游戏名模糊回退，防止 PS4/PS5 跨世代奖杯误绑。", true));
            psnBody.Children.Add(_chkPsnStrict);
            _txtPsnStatus = CreateInlineStatus();
            psnBody.Children.Add(_txtPsnStatus);
            stack.Children.Add(ToolkitUi.CreateCard(psnBody));

            // TrueGaming Throttle
            var tgBody = new StackPanel();
            tgBody.Children.Add(ToolkitUi.CreateSectionHeading("TrueGaming 请求限流", null));
            _chkTgThrottle = BindToggle(ToolkitUi.CreateCheckBox("启用单站串行节流与范围优化", "减少批量抓取元数据时的 429 限流，不干预 Cloudflare 验证。", true));
            tgBody.Children.Add(_chkTgThrottle);

            _tgSubPanel = new StackPanel { Margin = new Thickness(20, 4, 0, 0) };
            var pacingRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            pacingRow.Children.Add(CreateInlineLabel("间隔："));
            _cmbTgInterval = new ComboBox { Width = 100, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] intervals = new int[] { 500, 1000, 1500, 2000, 3000, 5000 };
            for (int i = 0; i < intervals.Length; i++)
            {
                _cmbTgInterval.Items.Add(new ComboBoxItem { Content = intervals[i] == 1500 ? "1.5 秒" : string.Format("{0:0.#} 秒", intervals[i] / 1000.0), Tag = intervals[i] });
            }
            _cmbTgInterval.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgInterval);

            pacingRow.Children.Add(CreateInlineLabel("429 重试："));
            _cmbTgRetries = new ComboBox { Width = 90, Margin = new Thickness(0, 0, 12, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] retries = new int[] { 0, 1, 2, 3, 5 };
            for (int i = 0; i < retries.Length; i++)
            {
                _cmbTgRetries.Items.Add(new ComboBoxItem { Content = retries[i] + " 次", Tag = retries[i] });
            }
            _cmbTgRetries.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgRetries);

            pacingRow.Children.Add(CreateInlineLabel("冷却："));
            _cmbTgCooldown = new ComboBox { Width = 96, Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] cooldowns = new int[] { 1, 3, 5, 10 };
            for (int i = 0; i < cooldowns.Length; i++)
            {
                _cmbTgCooldown.Items.Add(new ComboBoxItem { Content = cooldowns[i] + " 分钟", Tag = cooldowns[i] });
            }
            _cmbTgCooldown.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgCooldown);
            _tgSubPanel.Children.Add(pacingRow);

            var tgGrid = CreateTwoColumnGrid();
            _chkTgSkipZero = AddGridCheck(tgGrid, 0, 0, "跳过 0 解锁成就游戏", "手动绑定链接不受影响。");
            _chkTgSkipCompleted = AddGridCheck(tgGrid, 0, 1, "跳过已 100% 游戏", "保留本地已有缓存标签。");
            _chkTgSkipTa = AddGridCheck(tgGrid, 1, 0, "跳过 TrueAchievements", "仅用 TrueTrophies + TrueSteamAchievements。");
            _chkTgPreferTt = AddGridCheck(tgGrid, 1, 1, "优先 TrueTrophies 主栈", "降权 -v2/-v3 外区空壳栈，纯 PC 自动回退 TSA。");
            _tgSubPanel.Children.Add(tgGrid);
            tgBody.Children.Add(_tgSubPanel);

            _txtTgStatus = CreateInlineStatus();
            tgBody.Children.Add(_txtTgStatus);
            stack.Children.Add(ToolkitUi.CreateCard(tgBody));

            return stack;
        }

        private UIElement BuildPs5Tab()
        {
            var stack = new StackPanel();
            var ps5Body = new StackPanel();
            ps5Body.Children.Add(ToolkitUi.CreateSectionHeading("PS5 远程控制与存储同步", null));

            _chkPs5Enable = BindToggle(ToolkitUi.CreateCheckBox("启用 PS5 远程控制", "复用官方 PlayStation 登录态，接管安装 / 卸载 / 游玩操作。", true));
            ps5Body.Children.Add(_chkPs5Enable);

            _ps5SubPanel = new StackPanel { Margin = new Thickness(20, 4, 0, 0) };
            var syncRow = new WrapPanel();
            _chkPs5SyncStartup = BindToggle(ToolkitUi.CreateCheckBox("启动时同步已安装游戏", "自动同步 SSD 已安装列表与占用大小。"));
            _chkPs5SyncStartup.Margin = new Thickness(0, 2, 18, 4);
            syncRow.Children.Add(_chkPs5SyncStartup);

            _chkPs5SyncLibUpdate = BindToggle(ToolkitUi.CreateCheckBox("刷新库时同步已安装", null));
            _chkPs5SyncLibUpdate.Margin = new Thickness(0, 2, 0, 4);
            syncRow.Children.Add(_chkPs5SyncLibUpdate);
            _ps5SubPanel.Children.Add(syncRow);

            var modeRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            modeRow.Children.Add(CreateInlineLabel("点击「游玩」："));
            _cmbPs5PlayMode = new ComboBox { Width = 280, VerticalAlignment = VerticalAlignment.Center };
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "每次询问（主机直启 / 串流 / 唤醒）", Tag = "Ask" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "直接在 PS5 上启动 (Play on Console)", Tag = "CloudLaunch" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "启动串流客户端（Chiaki / Remote Play）", Tag = "RemotePlay" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "仅唤醒开机", Tag = "WakeLan" });
            _cmbPs5PlayMode.SelectionChanged += OnPs5PlayModeChanged;
            modeRow.Children.Add(_cmbPs5PlayMode);
            _ps5SubPanel.Children.Add(modeRow);

            var btnRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 0) };
            AddActionBtn(btnRow, "打开 PS5 控制台...", ToolkitButtonTone.Primary, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenPs5ManagerWindow(); });
            AddActionBtn(btnRow, "同步已安装", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5SyncWithFeedback(); });
            AddActionBtn(btnRow, "唤醒", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5WakeWithFeedback(); });
            AddActionBtn(btnRow, "休眠", ToolkitButtonTone.Default, delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5RestModeWithFeedback(); });
            _ps5SubPanel.Children.Add(btnRow);
            ps5Body.Children.Add(_ps5SubPanel);

            _txtPs5Status = CreateInlineStatus();
            ps5Body.Children.Add(_txtPs5Status);
            stack.Children.Add(ToolkitUi.CreateCard(ps5Body));

            return stack;
        }

        private static Grid CreateTwoColumnGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private CheckBox AddGridCheck(Grid g, int row, int col, string label, string tip)
        {
            while (g.RowDefinitions.Count <= row) g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            CheckBox cb = BindToggle(ToolkitUi.CreateCheckBox(label, tip));
            cb.Margin = new Thickness(0, 2, col == 0 ? 12 : 0, 4);
            Grid.SetRow(cb, row);
            Grid.SetColumn(cb, col);
            g.Children.Add(cb);
            return cb;
        }

        private static void AddActionBtn(Panel parent, string text, ToolkitButtonTone tone, RoutedEventHandler onClick)
        {
            Button btn = ToolkitUi.CreateButton(text, tone, true);
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.Click += onClick;
            parent.Children.Add(btn);
        }

        private static TextBlock CreateInlineStatus()
        {
            TextBlock tb = ToolkitUi.CreateLabel(string.Empty, true);
            tb.FontSize = 11.5;
            tb.Margin = new Thickness(20, 4, 0, 0);
            tb.TextWrapping = TextWrapping.Wrap;
            return tb;
        }

        private CheckBox BindToggle(CheckBox cb)
        {
            cb.Checked += OnAnyOptionChanged;
            cb.Unchecked += OnAnyOptionChanged;
            return cb;
        }

        private static TextBlock CreateInlineLabel(string text)
        {
            TextBlock tb = ToolkitUi.CreateLabel(text, true);
            tb.FontSize = 12;
            tb.Margin = new Thickness(0, 0, 6, 4);
            return tb;
        }

        public void SyncUiFromSettings()
        {
            if (_vm == null || _vm.Settings == null) return;

            _isLoadingUi = true;
            try
            {
                ToolkitSettings s = _vm.Settings;

                _chkShowMergeSidebar.IsChecked = s.ShowMergeSidebarItem;
                _chkShowPs5Sidebar.IsChecked = s.ShowPs5SidebarItem;
                _chkCompactRows.IsChecked = s.CompactManagerRows;

                _chkMultiDisplay.IsChecked = s.EnableMultilingualDisplay;
                _chkMultiAutoFetch.IsChecked = s.EnableMultilingualAutoFetch;
                _chkMultiNormalize.IsChecked = s.EnableAutoNormalizeCjkNames;
                _chkMultiSearch.IsChecked = s.EnableMultilingualSearch;

                _chkMergeEnable.IsChecked = s.EnableCrossPlatformMerge;
                _chkMergeAuto.IsChecked = s.AutoMergeOnLibraryUpdate;
                SelectComboInt(_cmbAutoMergeThreshold, s.AutoMergeThreshold);
                SelectComboInt(_cmbCandidateThreshold, s.CandidateThreshold);

                _chkPsnStrict.IsChecked = s.EnablePsnTrophyStrictMatch;
                UpdatePsnStatus(s.EnablePsnTrophyStrictMatch);

                _chkBeatenEnable.IsChecked = s.EnableAutoBeatenTracker;
                _chkBeatenAutoApply.IsChecked = s.AutoBeatenAutoApply;
                _chkBeatenProgFallback.IsChecked = s.AutoBeatenAllowProgressionFallback;
                _chkBeatenSyncGroups.IsChecked = s.AutoBeatenSyncAcrossGroups;
                _chkShowBeatenBadge.IsChecked = s.ShowBeatenBadge;
                PopulateTargetStatusCombo(s.TargetBeatenStatusId);

                _chkCustomOrder.IsChecked = s.EnableCustomGroupOrder;
                LoadWorkingOrder(s);
                RenderOrderList();

                _chkTgThrottle.IsChecked = s.EnableTrueGamingThrottle;
                SelectComboInt(_cmbTgInterval, s.TrueGamingMinIntervalMs);
                SelectComboInt(_cmbTgRetries, s.TrueGamingMax429Retries);
                SelectComboInt(_cmbTgCooldown, s.TrueGamingCooldownMinutes);
                _chkTgSkipZero.IsChecked = s.TrueGamingSkipZeroUnlocked;
                _chkTgSkipCompleted.IsChecked = s.TrueGamingSkipCompleted;
                _chkTgSkipTa.IsChecked = s.TrueGamingSkipTrueAchievements;
                _chkTgPreferTt.IsChecked = s.TrueGamingPreferTrueTrophies;
                UpdateTgStatus(s.EnableTrueGamingThrottle);

                _chkAutoExcludeDemos.IsChecked = s.EnableAutoExcludeDemos;
                _chkShowCopyDiffBadge.IsChecked = s.ShowCopyDiffBadge;
                _chkShowGroupPsPlus.IsChecked = s.ShowGroupPsPlusBadge;
                _chkGroupSamePlatformIcons.IsChecked = s.GroupSamePlatformIcons;
                _chkDisableIconDoubleClick.IsChecked = s.DisableSourceIconDoubleClickLaunch;

                _chkPs5Enable.IsChecked = s.EnablePs5RemoteControl;
                _chkPs5SyncStartup.IsChecked = s.AutoSyncPs5InstalledOnStartup;
                _chkPs5SyncLibUpdate.IsChecked = s.AutoSyncPs5InstalledOnLibraryUpdate;
                SelectComboString(_cmbPs5PlayMode, s.Ps5PlayMode);
                UpdatePs5Status(s);

                UpdateSubPanelEnablement();
            }
            finally
            {
                _isLoadingUi = false;
            }
        }

        private void UpdateSubPanelEnablement()
        {
            SetGroupEnabled(_mergeSubPanel, _chkMergeEnable.IsChecked == true);
            SetGroupEnabled(_beatenSubPanel, _chkBeatenEnable.IsChecked == true);
            SetGroupEnabled(_orderSubPanel, _chkCustomOrder.IsChecked == true);
            SetGroupEnabled(_tgSubPanel, _chkTgThrottle.IsChecked == true);
            SetGroupEnabled(_ps5SubPanel, _chkPs5Enable.IsChecked == true);
        }

        private static void SetGroupEnabled(UIElement panel, bool enabled)
        {
            if (panel == null) return;
            panel.IsEnabled = enabled;
            panel.Opacity = enabled ? 1.0 : 0.45;
        }

        private void UpdatePs5Status(ToolkitSettings s)
        {
            if (s == null || !s.EnablePs5RemoteControl)
            {
                _txtPs5Status.Text = "已关闭";
                ToolkitUi.BindTextMuted(_txtPs5Status);
                return;
            }
            string devName = !string.IsNullOrWhiteSpace(s.SelectedPs5DeviceName) ? s.SelectedPs5DeviceName : "待刷新";
            _txtPs5Status.Text = string.Format("主机：{0} · {1}", devName, PsnLibraryInstallPatcher.IsPatched ? "已就绪" : "等待 PSNLibrary");
            ToolkitUi.BindToneForeground(_txtPs5Status, PsnLibraryInstallPatcher.IsPatched ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
        }

        private void UpdateTgStatus(bool enabled)
        {
            if (!enabled) { _txtTgStatus.Text = "已关闭"; ToolkitUi.BindTextMuted(_txtTgStatus); return; }
            _txtTgStatus.Text = TrueGamingThrottlePatcher.GetStatusSummary(false);
            ToolkitUi.BindToneForeground(_txtTgStatus, TrueGamingThrottlePatcher.IsPatched ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
        }

        private void UpdatePsnStatus(bool enabled)
        {
            if (!enabled) { _txtPsnStatus.Text = "已关闭"; ToolkitUi.BindTextMuted(_txtPsnStatus); return; }
            _txtPsnStatus.Text = PsnTrophyStrictMatchPatcher.GetStatusSummary(false);
            ToolkitUi.BindToneForeground(_txtPsnStatus, PsnTrophyStrictMatchPatcher.IsPatched() ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
        }

        private void PopulateTargetStatusCombo(Guid selectedId)
        {
            _cmbBeatenTargetStatus.Items.Clear();
            var autoChoice = new StatusChoice { Id = Guid.Empty, Label = "自动识别（已通关 / Beaten）" };
            _cmbBeatenTargetStatus.Items.Add(autoChoice);

            StatusChoice matched = autoChoice;
            if (_vm != null && _vm.Plugin != null && _vm.Plugin.PlayniteApi != null &&
                _vm.Plugin.PlayniteApi.Database != null && _vm.Plugin.PlayniteApi.Database.CompletionStatuses != null)
            {
                List<CompletionStatus> statuses = _vm.Plugin.PlayniteApi.Database.CompletionStatuses
                    .Where(x => x != null && x.Id != Guid.Empty)
                    .OrderBy(x => x.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                    .ToList();

                for (int i = 0; i < statuses.Count; i++)
                {
                    var item = new StatusChoice { Id = statuses[i].Id, Label = statuses[i].Name ?? statuses[i].Id.ToString() };
                    _cmbBeatenTargetStatus.Items.Add(item);
                    if (selectedId != Guid.Empty && statuses[i].Id == selectedId) matched = item;
                }
            }
            _cmbBeatenTargetStatus.SelectedItem = matched;
        }

        private void LoadWorkingOrder(ToolkitSettings s)
        {
            _workingOrder = new List<CompletionStatus>();
            if (_vm == null || _vm.Plugin == null || _vm.Plugin.PlayniteApi == null) return;
            var tempState = new AutoBeatenState
            {
                CustomGroupOrderEnabled = s.EnableCustomGroupOrder,
                CompletionStatusOrder = s.CompletionStatusOrder != null ? new List<Guid>(s.CompletionStatusOrder) : new List<Guid>()
            };
            _workingOrder = CompletionStatusOrderPatcher.GetEffectiveOrderedStatuses(_vm.Plugin.PlayniteApi, tempState);
        }

        private void WriteWorkingOrderToSettings()
        {
            if (_vm != null && _vm.Settings != null)
            {
                _vm.Settings.CompletionStatusOrder = _workingOrder.Select(x => x.Id).ToList();
            }
        }

        private void RenderOrderList()
        {
            _orderListPanel.Children.Clear();
            if (_workingOrder == null || _workingOrder.Count == 0)
            {
                _orderListPanel.Children.Add(ToolkitUi.CreateMutedHint("未检测到完成状态列表。"));
                return;
            }

            for (int i = 0; i < _workingOrder.Count; i++)
            {
                int idx = i;
                CompletionStatus cs = _workingOrder[i];
                var dock = new DockPanel();

                var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                AddMiniOrderBtn(actions, "置顶", idx > 0, delegate { MoveOrderItem(idx, 0); });
                AddMiniOrderBtn(actions, "▲", idx > 0, delegate { MoveOrderItem(idx, idx - 1); });
                AddMiniOrderBtn(actions, "▼", idx < _workingOrder.Count - 1, delegate { MoveOrderItem(idx, idx + 1); });
                AddMiniOrderBtn(actions, "置底", idx < _workingOrder.Count - 1, delegate { MoveOrderItem(idx, _workingOrder.Count - 1); });
                DockPanel.SetDock(actions, Dock.Right);
                dock.Children.Add(actions);

                var labelStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                var numTb = new TextBlock { Text = (idx + 1).ToString(), Width = 22, FontWeight = FontWeights.SemiBold, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
                ToolkitUi.BindAccentForeground(numTb);
                labelStack.Children.Add(numTb);
                labelStack.Children.Add(ToolkitUi.CreateLabel(cs.Name ?? cs.Id.ToString(), false));
                dock.Children.Add(labelStack);

                _orderListPanel.Children.Add(ToolkitUi.CreateRow(dock));
            }
        }

        private static void AddMiniOrderBtn(Panel parent, string text, bool enabled, RoutedEventHandler onClick)
        {
            Button btn = ToolkitUi.CreateButton(text, ToolkitButtonTone.Default, true);
            btn.Padding = new Thickness(7, 2, 7, 2);
            btn.Margin = new Thickness(4, 0, 0, 0);
            btn.IsEnabled = enabled;
            btn.Opacity = enabled ? 1.0 : 0.35;
            btn.Click += onClick;
            parent.Children.Add(btn);
        }

        private void MoveOrderItem(int fromIndex, int toIndex)
        {
            if (_workingOrder == null || fromIndex < 0 || fromIndex >= _workingOrder.Count ||
                toIndex < 0 || toIndex >= _workingOrder.Count || fromIndex == toIndex) return;

            CompletionStatus item = _workingOrder[fromIndex];
            _workingOrder.RemoveAt(fromIndex);
            _workingOrder.Insert(toIndex, item);
            WriteWorkingOrderToSettings();
            RenderOrderList();
        }

        private static void SelectComboString(ComboBox combo, string value)
        {
            if (combo == null) return;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                var item = combo.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Tag as string, value, StringComparison.OrdinalIgnoreCase))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private static void SelectComboInt(ComboBox combo, int value)
        {
            if (combo == null) return;
            for (int i = 0; i < combo.Items.Count; i++)
            {
                var item = combo.Items[i] as ComboBoxItem;
                if (item != null && item.Tag is int && (int)item.Tag == value)
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        private void OnAnyOptionChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;

            ToolkitSettings s = _vm.Settings;
            s.ShowMergeSidebarItem = _chkShowMergeSidebar.IsChecked == true;
            s.ShowPs5SidebarItem = _chkShowPs5Sidebar.IsChecked == true;
            s.CompactManagerRows = _chkCompactRows.IsChecked == true;

            s.EnableMultilingualDisplay = _chkMultiDisplay.IsChecked == true;
            s.EnableMultilingualAutoFetch = _chkMultiAutoFetch.IsChecked == true;
            s.EnableAutoNormalizeCjkNames = _chkMultiNormalize.IsChecked == true;
            s.EnableMultilingualSearch = _chkMultiSearch.IsChecked == true;

            s.EnableCrossPlatformMerge = _chkMergeEnable.IsChecked == true;
            s.AutoMergeOnLibraryUpdate = _chkMergeAuto.IsChecked == true;

            s.EnablePsnTrophyStrictMatch = _chkPsnStrict.IsChecked == true;
            UpdatePsnStatus(s.EnablePsnTrophyStrictMatch);

            s.EnableAutoBeatenTracker = _chkBeatenEnable.IsChecked == true;
            s.AutoBeatenAutoApply = _chkBeatenAutoApply.IsChecked == true;
            s.AutoBeatenAllowProgressionFallback = _chkBeatenProgFallback.IsChecked == true;
            s.AutoBeatenSyncAcrossGroups = _chkBeatenSyncGroups.IsChecked == true;
            s.ShowBeatenBadge = _chkShowBeatenBadge.IsChecked == true;

            s.EnableCustomGroupOrder = _chkCustomOrder.IsChecked == true;

            s.EnableTrueGamingThrottle = _chkTgThrottle.IsChecked == true;
            s.TrueGamingSkipZeroUnlocked = _chkTgSkipZero.IsChecked == true;
            s.TrueGamingSkipCompleted = _chkTgSkipCompleted.IsChecked == true;
            s.TrueGamingSkipTrueAchievements = _chkTgSkipTa.IsChecked == true;
            s.TrueGamingPreferTrueTrophies = _chkTgPreferTt.IsChecked == true;
            UpdateTgStatus(s.EnableTrueGamingThrottle);

            s.EnableAutoExcludeDemos = _chkAutoExcludeDemos.IsChecked == true;
            s.ShowCopyDiffBadge = _chkShowCopyDiffBadge.IsChecked == true;
            s.ShowGroupPsPlusBadge = _chkShowGroupPsPlus.IsChecked == true;
            s.GroupSamePlatformIcons = _chkGroupSamePlatformIcons.IsChecked == true;
            s.DisableSourceIconDoubleClickLaunch = _chkDisableIconDoubleClick.IsChecked == true;

            s.EnablePs5RemoteControl = _chkPs5Enable.IsChecked == true;
            s.AutoSyncPs5InstalledOnStartup = _chkPs5SyncStartup.IsChecked == true;
            s.AutoSyncPs5InstalledOnLibraryUpdate = _chkPs5SyncLibUpdate.IsChecked == true;
            UpdatePs5Status(s);

            UpdateSubPanelEnablement();
        }

        private void OnPs5PlayModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;
            var item = _cmbPs5PlayMode.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is string) _vm.Settings.Ps5PlayMode = (string)item.Tag;
        }

        private void OnTrueGamingComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;
            var intervalItem = _cmbTgInterval.SelectedItem as ComboBoxItem;
            if (intervalItem != null && intervalItem.Tag is int) _vm.Settings.TrueGamingMinIntervalMs = (int)intervalItem.Tag;
            var retryItem = _cmbTgRetries.SelectedItem as ComboBoxItem;
            if (retryItem != null && retryItem.Tag is int) _vm.Settings.TrueGamingMax429Retries = (int)retryItem.Tag;
            var cooldownItem = _cmbTgCooldown.SelectedItem as ComboBoxItem;
            if (cooldownItem != null && cooldownItem.Tag is int) _vm.Settings.TrueGamingCooldownMinutes = (int)cooldownItem.Tag;
        }

        private void OnThresholdChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;
            var autoItem = _cmbAutoMergeThreshold.SelectedItem as ComboBoxItem;
            if (autoItem != null && autoItem.Tag is int) _vm.Settings.AutoMergeThreshold = (int)autoItem.Tag;
            var candItem = _cmbCandidateThreshold.SelectedItem as ComboBoxItem;
            if (candItem != null && candItem.Tag is int) _vm.Settings.CandidateThreshold = (int)candItem.Tag;
        }

        private void OnTargetStatusChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;
            var choice = _cmbBeatenTargetStatus.SelectedItem as StatusChoice;
            if (choice != null) _vm.Settings.TargetBeatenStatusId = choice.Id;
        }
    }
}
