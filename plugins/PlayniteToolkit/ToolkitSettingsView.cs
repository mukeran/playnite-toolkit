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

        // Tab 1: Display & Library Hygiene
        private CheckBox _chkMultiDisplay;
        private CheckBox _chkMultiAutoFetch;
        private CheckBox _chkMultiNormalize;
        private CheckBox _chkMultiSearch;
        private CheckBox _chkAutoExcludeDemos;
        private CheckBox _chkShowCopyDiffBadge;
        private CheckBox _chkShowGroupPsPlus;
        private CheckBox _chkGroupSamePlatformIcons;
        private CheckBox _chkDisableIconDoubleClick;

        // Tab 2: Cross-Platform Merge & Group Order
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
        private Border _psnStatusPill;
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
        private Border _tgStatusPill;
        private TextBlock _txtTgStatus;

        // Tab 4: PS5 Remote Control
        private CheckBox _chkPs5Enable;
        private StackPanel _ps5SubPanel;
        private CheckBox _chkPs5SyncStartup;
        private CheckBox _chkPs5SyncLibUpdate;
        private CheckBox _chkPs5Sidebar;
        private ComboBox _cmbPs5PlayMode;
        private Border _ps5StatusPill;
        private TextBlock _txtPs5Status;

        private sealed class StatusChoice
        {
            public Guid Id { get; set; }
            public string Label { get; set; }
            public override string ToString()
            {
                return Label ?? string.Empty;
            }
        }

        public ToolkitSettingsView(ToolkitSettingsViewModel vm)
        {
            _vm = vm;
            DataContext = vm;
            Background = Brushes.Transparent;

            BuildLayout();

            if (_vm != null)
            {
                _vm.SettingsReloaded += OnSettingsReloaded;
            }

            Loaded += delegate { SyncUiFromSettings(); };
            Unloaded += delegate
            {
                if (_vm != null)
                {
                    _vm.SettingsReloaded -= OnSettingsReloaded;
                }
            };

            SyncUiFromSettings();
        }

        private void OnSettingsReloaded(object sender, EventArgs e)
        {
            if (Dispatcher != null && !Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(SyncUiFromSettings));
            }
            else
            {
                SyncUiFromSettings();
            }
        }

        private void BuildLayout()
        {
            var root = new DockPanel { Margin = new Thickness(12, 8, 12, 8) };

            // Compact single-row header
            var headerDock = new DockPanel { Margin = new Thickness(2, 0, 2, 8) };
            var hint = ToolkitUi.CreateLabel("点击右下角「保存」即刻生效 · 侧边栏入口显隐需重启 Playnite", true);
            hint.FontSize = 11.5;
            DockPanel.SetDock(hint, Dock.Right);
            headerDock.Children.Add(hint);

            var title = ToolkitUi.CreateTitle("Playnite Toolkit", 16);
            title.VerticalAlignment = VerticalAlignment.Center;
            headerDock.Children.Add(title);

            DockPanel.SetDock(headerDock, Dock.Top);
            root.Children.Add(headerDock);

            // Native Playnite TabControl (4 concise groups — zero endless wall scrolling)
            TabControl tabs = ToolkitUi.CreateTabControl();
            tabs.Items.Add(new TabItem { Header = "显示与库整理", Content = WrapScroll(BuildDisplayAndHygieneTab()) });
            tabs.Items.Add(new TabItem { Header = "跨平台与排序", Content = WrapScroll(BuildMergeAndOrderTab()) });
            tabs.Items.Add(new TabItem { Header = "成就与通关", Content = WrapScroll(BuildAchievementsTab()) });
            tabs.Items.Add(new TabItem { Header = "PS5 控制", Content = WrapScroll(BuildPs5Tab()) });

            root.Children.Add(tabs);
            Content = root;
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

        private UIElement BuildDisplayAndHygieneTab()
        {
            var stack = new StackPanel();

            // Section 1: Multilingual Names & Search
            var multiBody = new StackPanel();
            multiBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "多语言名称与双语搜索",
                "英文主标题 + 中文副标题显示，兼容全局搜索与跨平台排序。"));

            _chkMultiDisplay = BindToggle(ToolkitUi.CreateCheckBox(
                "启用双语标题与副标题显示",
                "在支持的主题中显示英文主标题与中文副标题；关闭后恢复原始游戏名。"));
            multiBody.Children.Add(_chkMultiDisplay);

            _chkMultiAutoFetch = BindToggle(ToolkitUi.CreateCheckBox(
                "刷新游戏库时自动在线补全缺失名称",
                "新入库游戏自动从 Steam / Wikidata 拉取官方中英文名称。"));
            multiBody.Children.Add(_chkMultiAutoFetch);

            _chkMultiNormalize = BindToggle(ToolkitUi.CreateCheckBox(
                "自动将中文主名规范化为英文",
                "保留中文名在副标题和搜索中，同时将 Game.Name 规范为英文以便合并与 A–Z 排序。"));
            multiBody.Children.Add(_chkMultiNormalize);

            _chkMultiSearch = BindToggle(ToolkitUi.CreateCheckBox(
                "启用全局搜索 m 前缀多语言检索",
                "在 Playnite Ctrl+F 中输入 m 前缀可按中文、英文、缩写及自定义别名搜索。"));
            multiBody.Children.Add(_chkMultiSearch);

            var multiBtns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button btnFetch = ToolkitUi.CreateButton("补全缺失名称", ToolkitButtonTone.Default, true);
            btnFetch.Margin = new Thickness(0, 0, 6, 2);
            btnFetch.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.FetchMissingNamesWithProgress(); };
            multiBtns.Children.Add(btnFetch);

            Button btnNorm = ToolkitUi.CreateButton("规范化英文主名", ToolkitButtonTone.Default, true);
            btnNorm.Margin = new Thickness(0, 0, 6, 2);
            btnNorm.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.NormalizeAllCjkGameNamesWithFeedback(); };
            multiBtns.Children.Add(btnNorm);

            Button btnReload = ToolkitUi.CreateButton("重载本地缓存", ToolkitButtonTone.Default, true);
            btnReload.Margin = new Thickness(0, 0, 6, 2);
            btnReload.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.ReloadCacheAndNotify(); };
            multiBtns.Children.Add(btnReload);

            multiBody.Children.Add(multiBtns);
            stack.Children.Add(ToolkitUi.CreateCard(multiBody));

            // Section 2: Library Hygiene & Platform Badges
            var hygieneBody = new StackPanel();
            hygieneBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "库清理与平台图标增强",
                "自动排除试玩版与附赠内容，优化多平台副本图标与徽标展示。"));

            _chkAutoExcludeDemos = BindToggle(ToolkitUi.CreateCheckBox(
                "自动清理 Demo / 试玩版 / 附赠内容并加入排除列表",
                "启动与刷新库时自动识别试玩版及数字画集等附赠 App，移除并写入 Playnite 排除列表。"));
            hygieneBody.Children.Add(_chkAutoExcludeDemos);

            _chkShowCopyDiffBadge = BindToggle(ToolkitUi.CreateCheckBox(
                "同平台多版本副本在详情页显示 SKU / 区域差异胶囊",
                "同平台存在多份副本时，展示区域码、版本差异或 Steam 系统标记，悬停可横向对比。"));
            hygieneBody.Children.Add(_chkShowCopyDiffBadge);

            _chkShowGroupPsPlus = BindToggle(ToolkitUi.CreateCheckBox(
                "跨平台合并组含 PS Plus 副本时统一显示金色 PS+ 徽标",
                "即使首选版本为 Steam/Xbox，只要同组包含 PS+ 副本仍在列表、封面与详情页展示 PS+ 标识。"));
            hygieneBody.Children.Add(_chkShowGroupPsPlus);

            _chkGroupSamePlatformIcons = BindToggle(ToolkitUi.CreateCheckBox(
                "同生态平台图标相邻分组排列",
                "将 PS5/PS4 或多个 Xbox 版本图标相邻排在一起，避免中间穿插其他平台图标。"));
            hygieneBody.Children.Add(_chkGroupSamePlatformIcons);

            _chkDisableIconDoubleClick = BindToggle(ToolkitUi.CreateCheckBox(
                "禁止双击平台图标直接启动游戏",
                "保留单击切换平台版本与右键菜单，防止切换平台时误双击触发启动游戏。"));
            hygieneBody.Children.Add(_chkDisableIconDoubleClick);

            var hygieneBtns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button btnCleanDemos = ToolkitUi.CreateButton("立即扫描清理 Demo / 附赠内容", ToolkitButtonTone.Primary, true);
            btnCleanDemos.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunDemoCleanupWithFeedback(); };
            hygieneBtns.Children.Add(btnCleanDemos);
            hygieneBody.Children.Add(hygieneBtns);

            stack.Children.Add(ToolkitUi.CreateCard(hygieneBody));
            return stack;
        }

        private UIElement BuildMergeAndOrderTab()
        {
            var stack = new StackPanel();

            // Section 1: Cross-Platform Merge
            var mergeBody = new StackPanel();
            mergeBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "跨平台合并管理 (DuplicateHider 增强)",
                "基于多维词元相似度识别跨平台副本，提供可视化合并/拆组与自动合并策略。"));

            _chkMergeEnable = BindToggle(ToolkitUi.CreateCheckBox(
                "启用跨平台合并管理与侧边栏入口",
                "侧边栏入口的显隐需重启 Playnite 生效。",
                true));
            mergeBody.Children.Add(_chkMergeEnable);

            _mergeSubPanel = new StackPanel { Margin = new Thickness(20, 2, 0, 0) };
            _chkMergeAuto = BindToggle(ToolkitUi.CreateCheckBox(
                "刷新游戏库时自动合并高置信度跨平台副本",
                "仅自动合并达到上方设定阈值且通过续作/DLC/同平台防护校验的副本。"));
            _mergeSubPanel.Children.Add(_chkMergeAuto);

            var thRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            thRow.Children.Add(CreateInlineLabel("自动合并阈值："));
            _cmbAutoMergeThreshold = new ComboBox { Width = 108, Margin = new Thickness(0, 0, 16, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] autoVals = new int[] { 85, 90, 95, 98, 100 };
            for (int i = 0; i < autoVals.Length; i++)
            {
                _cmbAutoMergeThreshold.Items.Add(new ComboBoxItem
                {
                    Content = autoVals[i] == 95 ? "95% (推荐)" : (autoVals[i] + "%"),
                    Tag = autoVals[i]
                });
            }
            _cmbAutoMergeThreshold.SelectionChanged += OnThresholdChanged;
            thRow.Children.Add(_cmbAutoMergeThreshold);

            thRow.Children.Add(CreateInlineLabel("候选展示阈值："));
            _cmbCandidateThreshold = new ComboBox { Width = 108, Margin = new Thickness(0, 0, 16, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] candVals = new int[] { 65, 70, 75, 80, 85, 90 };
            for (int i = 0; i < candVals.Length; i++)
            {
                _cmbCandidateThreshold.Items.Add(new ComboBoxItem
                {
                    Content = candVals[i] == 75 ? "75% (推荐)" : (candVals[i] + "%"),
                    Tag = candVals[i]
                });
            }
            _cmbCandidateThreshold.SelectionChanged += OnThresholdChanged;
            thRow.Children.Add(_cmbCandidateThreshold);

            Button btnOpenMerge = ToolkitUi.CreateButton("打开合并管理窗口...", ToolkitButtonTone.Primary, true);
            btnOpenMerge.Margin = new Thickness(0, 0, 0, 4);
            btnOpenMerge.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenMergeManagerWindow(); };
            thRow.Children.Add(btnOpenMerge);

            _mergeSubPanel.Children.Add(thRow);
            mergeBody.Children.Add(_mergeSubPanel);
            stack.Children.Add(ToolkitUi.CreateCard(mergeBody));

            // Section 2: CompletionStatus Group Order
            var orderBody = new StackPanel();
            orderBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "完成状态分组排序",
                "自定义「按完成状态分组」顺序，不修改状态原名，完全兼容 PlayniteAchievements。"));

            var orderTop = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            Button btnReset = ToolkitUi.CreateButton("恢复推荐顺序", ToolkitButtonTone.Default, true);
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

            _chkCustomOrder = BindToggle(ToolkitUi.CreateCheckBox(
                "启用自定义完成状态分组顺序",
                "保存后立即实时重排主视图分组，无需添加数字前缀。",
                true));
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

            // Section 1: Auto Beaten Tracker
            var beatenBody = new StackPanel();
            beatenBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "WinCondition 自动通关追踪",
                "只读监听 PlayniteAchievements 的结构化标签，自动标记已通关并点亮详情页徽章。"));

            _chkBeatenEnable = BindToggle(ToolkitUi.CreateCheckBox(
                "启用自动通关追踪",
                "后台监听成就缓存变化，满足通关条件时自动更新状态。",
                true));
            beatenBody.Children.Add(_chkBeatenEnable);

            _beatenSubPanel = new StackPanel { Margin = new Thickness(20, 2, 0, 4) };
            _chkBeatenAutoApply = BindToggle(ToolkitUi.CreateCheckBox(
                "解锁 WinCondition 成就时自动标记「已通关」",
                "仅升级未通关状态，绝不降级已标记为 Completed / 已完成的游戏。"));
            _beatenSubPanel.Children.Add(_chkBeatenAutoApply);

            _chkBeatenProgFallback = BindToggle(ToolkitUi.CreateCheckBox(
                "本体主线 Progression 成就全解锁时兜底判定为已通关",
                "当游戏未标注 WinCondition 时，若本体主线流程成就（≥3 项，自动排除 DLC/难度/联机/易错过）全部解锁也自动判定。"));
            _beatenSubPanel.Children.Add(_chkBeatenProgFallback);

            _chkBeatenSyncGroups = BindToggle(ToolkitUi.CreateCheckBox(
                "跨平台合并组同步「已通关」状态",
                "同组任一平台通关即同步全组状态；详情页成就徽章仍仅在真正通关的平台上点亮。"));
            _beatenSubPanel.Children.Add(_chkBeatenSyncGroups);

            var targetRow = new WrapPanel { Margin = new Thickness(0, 4, 0, 2), VerticalAlignment = VerticalAlignment.Center };
            targetRow.Children.Add(CreateInlineLabel("目标状态："));
            _cmbBeatenTargetStatus = new ComboBox { Width = 200, Margin = new Thickness(0, 0, 12, 2), VerticalAlignment = VerticalAlignment.Center };
            _cmbBeatenTargetStatus.SelectionChanged += OnTargetStatusChanged;
            targetRow.Children.Add(_cmbBeatenTargetStatus);
            _beatenSubPanel.Children.Add(targetRow);
            beatenBody.Children.Add(_beatenSubPanel);

            _chkShowBeatenBadge = BindToggle(ToolkitUi.CreateCheckBox(
                "在详情页与网格视图显示翡翠绿「已通关」旗帜徽章",
                "实时生效，不依赖自动写入开关。"));
            beatenBody.Children.Add(_chkShowBeatenBadge);

            var beatenBtns = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button btnAudit = ToolkitUi.CreateButton("打开通关审计窗口...", ToolkitButtonTone.Primary, true);
            btnAudit.Margin = new Thickness(0, 0, 6, 2);
            btnAudit.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenAuditWindow(0); };
            beatenBtns.Children.Add(btnAudit);

            Button btnScan = ToolkitUi.CreateButton("立即扫描并同步", ToolkitButtonTone.Default, true);
            btnScan.Margin = new Thickness(0, 0, 6, 2);
            btnScan.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunBeatenScanWithFeedback(); };
            beatenBtns.Children.Add(btnScan);
            beatenBody.Children.Add(beatenBtns);

            stack.Children.Add(ToolkitUi.CreateCard(beatenBody));

            // Section 2: PSN Strict Match
            var psnBody = new StackPanel();
            psnBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "PSN 奖杯严格匹配",
                "阻止未游玩副本通过名称模糊回退误借其他世代奖杯组。"));

            _chkPsnStrict = BindToggle(ToolkitUi.CreateCheckBox(
                "仅允许精确 npTitleId 匹配 PSN 奖杯（禁用名称模糊回退）",
                "防止 PS4/PS5 双版本中未游玩的世代错误绑定到另一版本的奖杯进度。",
                true));
            psnBody.Children.Add(_chkPsnStrict);

            _psnStatusPill = ToolkitUi.CreateStatusPill(out _txtPsnStatus);
            _psnStatusPill.Margin = new Thickness(20, 4, 0, 0);
            psnBody.Children.Add(_psnStatusPill);
            stack.Children.Add(ToolkitUi.CreateCard(psnBody));

            // Section 3: TrueGaming Throttle
            var tgBody = new StackPanel();
            tgBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "TrueGaming 元数据抓取限流与范围",
                "控制 PlayniteAchievements 请求频率与站点优先级，降低 429 触发率（不干预人机验证）。"));

            _chkTgThrottle = BindToggle(ToolkitUi.CreateCheckBox(
                "启用 TrueGaming 单站串行节流与范围优化",
                "实时生效，大幅减少批量刷新成就元数据时的 429 限流。",
                true));
            tgBody.Children.Add(_chkTgThrottle);

            _tgSubPanel = new StackPanel { Margin = new Thickness(20, 4, 0, 0) };

            var pacingRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
            pacingRow.Children.Add(CreateInlineLabel("请求间隔："));
            _cmbTgInterval = new ComboBox { Width = 108, Margin = new Thickness(0, 0, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] intervals = new int[] { 500, 1000, 1500, 2000, 3000, 5000 };
            for (int i = 0; i < intervals.Length; i++)
            {
                double sVal = intervals[i] / 1000.0;
                _cmbTgInterval.Items.Add(new ComboBoxItem
                {
                    Content = intervals[i] == 1500 ? "1.5 秒 (推荐)" : string.Format("{0:0.#} 秒", sVal),
                    Tag = intervals[i]
                });
            }
            _cmbTgInterval.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgInterval);

            pacingRow.Children.Add(CreateInlineLabel("429 重试："));
            _cmbTgRetries = new ComboBox { Width = 116, Margin = new Thickness(0, 0, 14, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] retries = new int[] { 0, 1, 2, 3, 5 };
            for (int i = 0; i < retries.Length; i++)
            {
                string rLabel = retries[i] == 0 ? "0 次 (不重试)" : (retries[i] == 3 ? "3 次 (推荐)" : (retries[i] + " 次"));
                _cmbTgRetries.Items.Add(new ComboBoxItem { Content = rLabel, Tag = retries[i] });
            }
            _cmbTgRetries.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgRetries);

            pacingRow.Children.Add(CreateInlineLabel("失败冷却："));
            _cmbTgCooldown = new ComboBox { Width = 112, Margin = new Thickness(0, 0, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            int[] cooldowns = new int[] { 1, 3, 5, 10 };
            for (int i = 0; i < cooldowns.Length; i++)
            {
                string label = cooldowns[i] == 1 ? "1 分钟 (默认)" : (cooldowns[i] == 3 ? "3 分钟 (推荐)" : (cooldowns[i] + " 分钟"));
                _cmbTgCooldown.Items.Add(new ComboBoxItem { Content = label, Tag = cooldowns[i] });
            }
            _cmbTgCooldown.SelectionChanged += OnTrueGamingComboChanged;
            pacingRow.Children.Add(_cmbTgCooldown);
            _tgSubPanel.Children.Add(pacingRow);

            var tgGrid = new Grid();
            tgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tgGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tgGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            tgGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            _chkTgSkipZero = BindToggle(ToolkitUi.CreateCheckBox(
                "跳过 0 解锁成就的游戏",
                "手动绑定链接的游戏不受影响，可减少约半数无效请求。"));
            _chkTgSkipZero.Margin = new Thickness(0, 2, 10, 4);
            Grid.SetRow(_chkTgSkipZero, 0);
            Grid.SetColumn(_chkTgSkipZero, 0);
            tgGrid.Children.Add(_chkTgSkipZero);

            _chkTgSkipCompleted = BindToggle(ToolkitUi.CreateCheckBox(
                "跳过已 100% 全成就 / 白金游戏",
                "自动保留本地缓存标签，不再重复联网抓取。"));
            Grid.SetRow(_chkTgSkipCompleted, 0);
            Grid.SetColumn(_chkTgSkipCompleted, 1);
            tgGrid.Children.Add(_chkTgSkipCompleted);

            _chkTgSkipTa = BindToggle(ToolkitUi.CreateCheckBox(
                "跳过 TrueAchievements",
                "仅使用 TrueTrophies + TrueSteamAchievements，免去 TA 403 等待并防止已匹配标签被丢弃。"));
            _chkTgSkipTa.Margin = new Thickness(0, 2, 10, 4);
            Grid.SetRow(_chkTgSkipTa, 1);
            Grid.SetColumn(_chkTgSkipTa, 0);
            tgGrid.Children.Add(_chkTgSkipTa);

            _chkTgPreferTt = BindToggle(ToolkitUi.CreateCheckBox(
                "优先 TrueTrophies 并降权 -v2/-v3 栈",
                "提升跨平台游戏 WinCondition 命中率；纯 PC 游戏自动回退 TrueSteamAchievements。"));
            Grid.SetRow(_chkTgPreferTt, 1);
            Grid.SetColumn(_chkTgPreferTt, 1);
            tgGrid.Children.Add(_chkTgPreferTt);

            _tgSubPanel.Children.Add(tgGrid);
            tgBody.Children.Add(_tgSubPanel);

            _tgStatusPill = ToolkitUi.CreateStatusPill(out _txtTgStatus);
            _tgStatusPill.Margin = new Thickness(20, 6, 0, 0);
            tgBody.Children.Add(_tgStatusPill);

            stack.Children.Add(ToolkitUi.CreateCard(tgBody));
            return stack;
        }

        private UIElement BuildPs5Tab()
        {
            var stack = new StackPanel();
            var ps5Body = new StackPanel();

            ps5Body.Children.Add(ToolkitUi.CreateSectionHeading(
                "PS5 远程安装、存储管理与云端控制",
                "自动复用官方 PlayStation 登录态，支持远程下载、机身+M.2 SSD 同步、远程卸载、云端启动与开关机。"));

            _chkPs5Enable = BindToggle(ToolkitUi.CreateCheckBox(
                "启用 PS5 远程控制并接管 Playnite 原生安装 / 卸载 / 游玩操作",
                "自动屏蔽官方 PSN 扩展的“不支持安装”提示框，直接触发远程下载、云端卸载与游玩。",
                true));
            ps5Body.Children.Add(_chkPs5Enable);

            _ps5SubPanel = new StackPanel { Margin = new Thickness(20, 4, 0, 0) };

            _chkPs5SyncStartup = BindToggle(ToolkitUi.CreateCheckBox(
                "启动 Playnite 时后台自动同步 PS5 已安装游戏与占用空间",
                "同步完成后自动更新已安装状态、安装大小与 DuplicateHider 图标高亮。"));
            _ps5SubPanel.Children.Add(_chkPs5SyncStartup);

            _chkPs5SyncLibUpdate = BindToggle(ToolkitUi.CreateCheckBox(
                "刷新游戏库时自动同步 PS5 已安装状态",
                "确保每次同步库后 PS5 安装状态保持最新。"));
            _ps5SubPanel.Children.Add(_chkPs5SyncLibUpdate);

            _chkPs5Sidebar = BindToggle(ToolkitUi.CreateCheckBox(
                "在左侧边栏显示「PS5 控制台与安装」快捷入口（重启生效）",
                "也可随时通过顶部菜单 Playnite Toolkit → PS5 控制打开。"));
            _ps5SubPanel.Children.Add(_chkPs5Sidebar);

            var modeRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 4), VerticalAlignment = VerticalAlignment.Center };
            modeRow.Children.Add(CreateInlineLabel("点击「游玩」默认动作："));
            _cmbPs5PlayMode = new ComboBox { Width = 300, VerticalAlignment = VerticalAlignment.Center };
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "每次询问（主机直启 / 串流 / 唤醒 / 管理）", Tag = "Ask" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "云端在 PS5 启动游戏 (Play on Console)", Tag = "CloudLaunch" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "启动串流客户端（Chiaki-ng / Remote Play）", Tag = "RemotePlay" });
            _cmbPs5PlayMode.Items.Add(new ComboBoxItem { Content = "仅唤醒 PS5 开机", Tag = "WakeLan" });
            _cmbPs5PlayMode.SelectionChanged += OnPs5PlayModeChanged;
            modeRow.Children.Add(_cmbPs5PlayMode);
            _ps5SubPanel.Children.Add(modeRow);

            var btnRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            Button btnOpenPs5 = ToolkitUi.CreateButton("打开 PS5 管理窗口...", ToolkitButtonTone.Primary, true);
            btnOpenPs5.Margin = new Thickness(0, 0, 6, 2);
            btnOpenPs5.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.OpenPs5ManagerWindow(); };
            btnRow.Children.Add(btnOpenPs5);

            Button btnSyncPs5 = ToolkitUi.CreateButton("立即同步已安装", ToolkitButtonTone.Default, true);
            btnSyncPs5.Margin = new Thickness(0, 0, 6, 2);
            btnSyncPs5.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5SyncWithFeedback(); };
            btnRow.Children.Add(btnSyncPs5);

            Button btnWakePs5 = ToolkitUi.CreateButton("云端唤醒", ToolkitButtonTone.Default, true);
            btnWakePs5.Margin = new Thickness(0, 0, 6, 2);
            btnWakePs5.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5WakeWithFeedback(); };
            btnRow.Children.Add(btnWakePs5);

            Button btnRestPs5 = ToolkitUi.CreateButton("云端休眠", ToolkitButtonTone.Default, true);
            btnRestPs5.Margin = new Thickness(0, 0, 6, 2);
            btnRestPs5.Click += delegate { if (_vm != null && _vm.Plugin != null) _vm.Plugin.RunPs5RestModeWithFeedback(); };
            btnRow.Children.Add(btnRestPs5);

            _ps5SubPanel.Children.Add(btnRow);
            ps5Body.Children.Add(_ps5SubPanel);

            _ps5StatusPill = ToolkitUi.CreateStatusPill(out _txtPs5Status);
            _ps5StatusPill.Margin = new Thickness(20, 8, 0, 0);
            ps5Body.Children.Add(_ps5StatusPill);

            stack.Children.Add(ToolkitUi.CreateCard(ps5Body));
            return stack;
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
            if (_vm == null || _vm.Settings == null)
            {
                return;
            }

            _isLoadingUi = true;
            try
            {
                ToolkitSettings s = _vm.Settings;

                _chkMultiDisplay.IsChecked = s.EnableMultilingualDisplay;
                _chkMultiAutoFetch.IsChecked = s.EnableMultilingualAutoFetch;
                _chkMultiNormalize.IsChecked = s.EnableAutoNormalizeCjkNames;
                _chkMultiSearch.IsChecked = s.EnableMultilingualSearch;

                _chkMergeEnable.IsChecked = s.EnableCrossPlatformMerge;
                _chkMergeAuto.IsChecked = s.AutoMergeOnLibraryUpdate;
                SelectComboInt(_cmbAutoMergeThreshold, s.AutoMergeThreshold);
                SelectComboInt(_cmbCandidateThreshold, s.CandidateThreshold);

                _chkPsnStrict.IsChecked = s.EnablePsnTrophyStrictMatch;
                UpdatePsnStatusPill(s.EnablePsnTrophyStrictMatch);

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
                UpdateTgStatusPill(s.EnableTrueGamingThrottle);

                _chkAutoExcludeDemos.IsChecked = s.EnableAutoExcludeDemos;
                _chkShowCopyDiffBadge.IsChecked = s.ShowCopyDiffBadge;
                _chkShowGroupPsPlus.IsChecked = s.ShowGroupPsPlusBadge;
                _chkGroupSamePlatformIcons.IsChecked = s.GroupSamePlatformIcons;
                _chkDisableIconDoubleClick.IsChecked = s.DisableSourceIconDoubleClickLaunch;

                _chkPs5Enable.IsChecked = s.EnablePs5RemoteControl;
                _chkPs5SyncStartup.IsChecked = s.AutoSyncPs5InstalledOnStartup;
                _chkPs5SyncLibUpdate.IsChecked = s.AutoSyncPs5InstalledOnLibraryUpdate;
                _chkPs5Sidebar.IsChecked = s.ShowPs5SidebarItem;
                SelectComboString(_cmbPs5PlayMode, s.Ps5PlayMode);
                UpdatePs5StatusPill(s);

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

        private void UpdatePs5StatusPill(ToolkitSettings s)
        {
            if (s == null || !s.EnablePs5RemoteControl)
            {
                ToolkitUi.UpdateStatusPill(_ps5StatusPill, _txtPs5Status, "状态：已关闭（保存后生效）", ToolkitPillTone.Neutral);
                return;
            }

            string devName = !string.IsNullOrWhiteSpace(s.SelectedPs5DeviceName) ? s.SelectedPs5DeviceName : "待刷新检测";
            string lanIp = !string.IsNullOrWhiteSpace(s.Ps5LanHostIp) ? s.Ps5LanHostIp : "自动发现";
            string patchInfo = PsnLibraryInstallPatcher.IsPatched ? "原生安装接管已就绪" : "等待 PSNLibrary 加载";
            ToolkitUi.UpdateStatusPill(
                _ps5StatusPill,
                _txtPs5Status,
                string.Format("目标主机：{0} · LAN：{1} · {2}", devName, lanIp, patchInfo),
                PsnLibraryInstallPatcher.IsPatched ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
        }

        private void UpdateTgStatusPill(bool toggleEnabled)
        {
            if (!toggleEnabled)
            {
                ToolkitUi.UpdateStatusPill(_tgStatusPill, _txtTgStatus, "限流状态：已关闭（保存后生效）", ToolkitPillTone.Neutral);
                return;
            }

            ToolkitUi.UpdateStatusPill(
                _tgStatusPill,
                _txtTgStatus,
                "限流状态：" + TrueGamingThrottlePatcher.GetStatusSummary(false),
                TrueGamingThrottlePatcher.IsPatched ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
        }

        private void UpdatePsnStatusPill(bool toggleEnabled)
        {
            if (!toggleEnabled)
            {
                ToolkitUi.UpdateStatusPill(_psnStatusPill, _txtPsnStatus, "匹配状态：已关闭（保存后生效）", ToolkitPillTone.Neutral);
                return;
            }

            ToolkitUi.UpdateStatusPill(
                _psnStatusPill,
                _txtPsnStatus,
                "匹配状态：" + PsnTrophyStrictMatchPatcher.GetStatusSummary(false),
                PsnTrophyStrictMatchPatcher.IsPatched() ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);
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
                    if (selectedId != Guid.Empty && statuses[i].Id == selectedId)
                    {
                        matched = item;
                    }
                }
            }

            _cmbBeatenTargetStatus.SelectedItem = matched;
        }

        private void LoadWorkingOrder(ToolkitSettings s)
        {
            _workingOrder = new List<CompletionStatus>();
            if (_vm == null || _vm.Plugin == null || _vm.Plugin.PlayniteApi == null)
            {
                return;
            }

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
                _orderListPanel.Children.Add(ToolkitUi.CreateMutedHint("未检测到 Playnite 完成状态列表。"));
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
                var numTb = new TextBlock
                {
                    Text = "#" + (idx + 1),
                    Width = 28,
                    FontWeight = FontWeights.SemiBold,
                    FontSize = 11.5,
                    VerticalAlignment = VerticalAlignment.Center
                };
                ToolkitUi.BindAccentForeground(numTb);
                labelStack.Children.Add(numTb);

                var nameTb = ToolkitUi.CreateLabel(cs.Name ?? cs.Id.ToString(), false);
                labelStack.Children.Add(nameTb);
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
                toIndex < 0 || toIndex >= _workingOrder.Count || fromIndex == toIndex)
            {
                return;
            }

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
            if (_isLoadingUi || _vm == null || _vm.Settings == null)
            {
                return;
            }

            ToolkitSettings s = _vm.Settings;
            s.EnableMultilingualDisplay = _chkMultiDisplay.IsChecked == true;
            s.EnableMultilingualAutoFetch = _chkMultiAutoFetch.IsChecked == true;
            s.EnableAutoNormalizeCjkNames = _chkMultiNormalize.IsChecked == true;
            s.EnableMultilingualSearch = _chkMultiSearch.IsChecked == true;

            s.EnableCrossPlatformMerge = _chkMergeEnable.IsChecked == true;
            s.AutoMergeOnLibraryUpdate = _chkMergeAuto.IsChecked == true;

            s.EnablePsnTrophyStrictMatch = _chkPsnStrict.IsChecked == true;
            UpdatePsnStatusPill(s.EnablePsnTrophyStrictMatch);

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
            UpdateTgStatusPill(s.EnableTrueGamingThrottle);

            s.EnableAutoExcludeDemos = _chkAutoExcludeDemos.IsChecked == true;
            s.ShowCopyDiffBadge = _chkShowCopyDiffBadge.IsChecked == true;
            s.ShowGroupPsPlusBadge = _chkShowGroupPsPlus.IsChecked == true;
            s.GroupSamePlatformIcons = _chkGroupSamePlatformIcons.IsChecked == true;
            s.DisableSourceIconDoubleClickLaunch = _chkDisableIconDoubleClick.IsChecked == true;

            s.EnablePs5RemoteControl = _chkPs5Enable.IsChecked == true;
            s.AutoSyncPs5InstalledOnStartup = _chkPs5SyncStartup.IsChecked == true;
            s.AutoSyncPs5InstalledOnLibraryUpdate = _chkPs5SyncLibUpdate.IsChecked == true;
            s.ShowPs5SidebarItem = _chkPs5Sidebar.IsChecked == true;
            UpdatePs5StatusPill(s);

            UpdateSubPanelEnablement();
        }

        private void OnPs5PlayModeChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;
            var item = _cmbPs5PlayMode.SelectedItem as ComboBoxItem;
            if (item != null && item.Tag is string)
            {
                _vm.Settings.Ps5PlayMode = (string)item.Tag;
            }
        }

        private void OnTrueGamingComboChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;

            var intervalItem = _cmbTgInterval.SelectedItem as ComboBoxItem;
            if (intervalItem != null && intervalItem.Tag is int)
            {
                _vm.Settings.TrueGamingMinIntervalMs = (int)intervalItem.Tag;
            }

            var retryItem = _cmbTgRetries.SelectedItem as ComboBoxItem;
            if (retryItem != null && retryItem.Tag is int)
            {
                _vm.Settings.TrueGamingMax429Retries = (int)retryItem.Tag;
            }

            var cooldownItem = _cmbTgCooldown.SelectedItem as ComboBoxItem;
            if (cooldownItem != null && cooldownItem.Tag is int)
            {
                _vm.Settings.TrueGamingCooldownMinutes = (int)cooldownItem.Tag;
            }
        }

        private void OnThresholdChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;

            var autoItem = _cmbAutoMergeThreshold.SelectedItem as ComboBoxItem;
            if (autoItem != null && autoItem.Tag is int)
            {
                _vm.Settings.AutoMergeThreshold = (int)autoItem.Tag;
            }

            var candItem = _cmbCandidateThreshold.SelectedItem as ComboBoxItem;
            if (candItem != null && candItem.Tag is int)
            {
                _vm.Settings.CandidateThreshold = (int)candItem.Tag;
            }
        }

        private void OnTargetStatusChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi || _vm == null || _vm.Settings == null) return;

            var choice = _cmbBeatenTargetStatus.SelectedItem as StatusChoice;
            if (choice != null)
            {
                _vm.Settings.TargetBeatenStatusId = choice.Id;
            }
        }
    }
}
