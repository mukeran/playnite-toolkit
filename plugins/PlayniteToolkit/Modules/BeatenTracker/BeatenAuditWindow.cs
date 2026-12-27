using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    /// <summary>
    /// Playnite-native virtualized UserControl for WinCondition beaten audit and CompletionStatus group ordering.
    /// </summary>
    public sealed class BeatenAuditView : UserControl
    {
        public sealed class AuditRowVm
        {
            public string Title { get; set; }
            public string Badge1Text { get; set; }
            public Brush Badge1Bg { get; set; }
            public Brush Badge1Fg { get; set; }
            public Visibility Badge1Visibility { get; set; }
            public string Badge2Text { get; set; }
            public Brush Badge2Bg { get; set; }
            public Brush Badge2Fg { get; set; }
            public Visibility Badge2Visibility { get; set; }
            public string DetailText { get; set; }
            public Visibility DetailVisibility { get; set; }
            public string MetaText { get; set; }
            public Visibility MetaVisibility { get; set; }
            public string Action1Text { get; set; }
            public Visibility Action1Visibility { get; set; }
            public Brush Action1Fg { get; set; }
            public Brush Action1Border { get; set; }
            public Thickness Action1BorderThickness { get; set; }
            public FontWeight Action1Weight { get; set; }
            public ICommand Action1Command { get; set; }
            public string Action2Text { get; set; }
            public Visibility Action2Visibility { get; set; }
            public ICommand Action2Command { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
        }

        private static DataTemplate _auditRowTemplate;

        private readonly IPlayniteAPI _api;
        private readonly BeatenStateStore _store;
        private readonly AutoBeatenEngine _engine;
        private readonly Action _onStatePersisted;

        private CheckBox _chkAutoApply;
        private CheckBox _chkSyncGroups;
        private CheckBox _chkCustomOrder;
        private ComboBox _cmbTargetStatus;
        private TextBlock _txtStats;
        private TextBlock _txtOrderStatus;
        private TabControl _tabs;
        private ItemsControl _markedList;
        private Border _markedEmpty;
        private ItemsControl _candidatesList;
        private Border _candidatesEmpty;
        private ItemsControl _excludedList;
        private Border _excludedEmpty;
        private StackPanel _orderPanel;
        private List<CompletionStatus> _workingOrder = new List<CompletionStatus>();
        private bool _isLoadingUi;

        public BeatenAuditView(IPlayniteAPI api, BeatenStateStore store, AutoBeatenEngine engine, int initialTabIndex = 0, Action onStatePersisted = null)
        {
            _api = api;
            _store = store;
            _engine = engine;
            _onStatePersisted = onStatePersisted;

            Background = Brushes.Transparent;
            BuildLayout();

            if (_tabs != null && initialTabIndex >= 0 && initialTabIndex < _tabs.Items.Count)
            {
                _tabs.SelectedIndex = initialTabIndex;
            }
            RefreshDataAsync(false);
        }

        private static void EnsureTemplates()
        {
            if (_auditRowTemplate == null)
            {
                const string rowXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='10,6' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "        <Button Content='{Binding Action1Text}' Command='{Binding Action1Command}' Visibility='{Binding Action1Visibility}' Foreground='{Binding Action1Fg}' BorderBrush='{Binding Action1Border}' BorderThickness='{Binding Action1BorderThickness}' FontWeight='{Binding Action1Weight}' Padding='8,3' FontSize='11.5' Cursor='Hand'/>" +
                    "        <Button Content='{Binding Action2Text}' Command='{Binding Action2Command}' Visibility='{Binding Action2Visibility}' Padding='8,3' FontSize='11.5' Margin='5,0,0,0' Cursor='Hand'/>" +
                    "      </StackPanel>" +
                    "      <StackPanel VerticalAlignment='Center' Margin='0,0,12,0'>" +
                    "        <StackPanel Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='12.5' FontWeight='SemiBold' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>" +
                    "          <Border Background='{Binding Badge1Bg}' CornerRadius='3' Padding='6,2' Margin='8,0,0,0' VerticalAlignment='Center' Visibility='{Binding Badge1Visibility}'>" +
                    "            <TextBlock Text='{Binding Badge1Text}' Foreground='{Binding Badge1Fg}' FontSize='11'/>" +
                    "          </Border>" +
                    "          <Border Background='{Binding Badge2Bg}' CornerRadius='3' Padding='6,2' Margin='5,0,0,0' VerticalAlignment='Center' Visibility='{Binding Badge2Visibility}'>" +
                    "            <TextBlock Text='{Binding Badge2Text}' Foreground='{Binding Badge2Fg}' FontSize='11'/>" +
                    "          </Border>" +
                    "        </StackPanel>" +
                    "        <TextBlock Text='{Binding DetailText}' Foreground='{Binding TextMuted}' FontSize='11.5' TextWrapping='Wrap' Margin='0,2,0,0' Visibility='{Binding DetailVisibility}'/>" +
                    "        <TextBlock Text='{Binding MetaText}' Foreground='{Binding TextMuted}' FontSize='11' Opacity='0.8' Margin='0,1,0,0' Visibility='{Binding MetaVisibility}'/>" +
                    "      </StackPanel>" +
                    "    </DockPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _auditRowTemplate = (DataTemplate)XamlReader.Parse(rowXaml);
            }
        }

        private void BuildLayout()
        {
            EnsureTemplates();

            var root = new DockPanel { Margin = new Thickness(14, 12, 14, 12) };

            var topStack = new StackPanel();
            var titleRow = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button btnSync = ToolkitUi.CreateButton("立即扫描并同步", ToolkitButtonTone.Primary, true);
            btnSync.Click += delegate { RefreshDataAsync(true); };
            DockPanel.SetDock(btnSync, Dock.Right);
            titleRow.Children.Add(btnSync);

            var title = ToolkitUi.CreateTitle("WinCondition 自动通关审计", 15.5);
            title.VerticalAlignment = VerticalAlignment.Center;
            titleRow.Children.Add(title);
            topStack.Children.Add(titleRow);

            var optPanel = new WrapPanel { Margin = new Thickness(0, 2, 0, 6), VerticalAlignment = VerticalAlignment.Center };
            _chkAutoApply = ToolkitUi.CreateCheckBox("自动写入「已通关」（不覆盖 Completed）", null);
            _chkAutoApply.Margin = new Thickness(0, 0, 14, 4);
            _chkAutoApply.Checked += OnSettingChanged;
            _chkAutoApply.Unchecked += OnSettingChanged;
            optPanel.Children.Add(_chkAutoApply);

            _chkSyncGroups = ToolkitUi.CreateCheckBox("跨平台合并组同步", "同组任一副本通关即同步全组状态。");
            _chkSyncGroups.Margin = new Thickness(0, 0, 14, 4);
            _chkSyncGroups.Checked += OnSettingChanged;
            _chkSyncGroups.Unchecked += OnSettingChanged;
            optPanel.Children.Add(_chkSyncGroups);

            var targetWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 4) };
            var lblTarget = ToolkitUi.CreateLabel("目标状态：", true);
            lblTarget.FontSize = 12;
            lblTarget.Margin = new Thickness(0, 0, 6, 0);
            targetWrap.Children.Add(lblTarget);

            _cmbTargetStatus = new ComboBox { Width = 150, DisplayMemberPath = "Name", VerticalAlignment = VerticalAlignment.Center };
            _cmbTargetStatus.SelectionChanged += OnTargetStatusChanged;
            targetWrap.Children.Add(_cmbTargetStatus);
            optPanel.Children.Add(targetWrap);
            topStack.Children.Add(optPanel);

            _txtStats = ToolkitUi.CreateLabel("正在后台统计通关成就...", false);
            _txtStats.FontSize = 12;
            _txtStats.TextWrapping = TextWrapping.Wrap;
            ToolkitUi.BindAccentForeground(_txtStats);
            topStack.Children.Add(_txtStats);

            var hint = ToolkitUi.CreateLabel(
                "提示：在 PlayniteAchievements 元数据设置中将 Tags 设为 TrueGaming 可自动获取 Story Completed (WinCondition) 标签。",
                true);
            hint.FontSize = 11;
            hint.TextWrapping = TextWrapping.Wrap;
            hint.Margin = new Thickness(0, 4, 0, 0);
            topStack.Children.Add(hint);

            Border topCard = ToolkitUi.CreateCard(topStack, new Thickness(12, 10, 12, 10), new Thickness(0, 0, 0, 10));
            DockPanel.SetDock(topCard, Dock.Top);
            root.Children.Add(topCard);

            _tabs = ToolkitUi.CreateTabControl();

            _tabs.Items.Add(new TabItem
            {
                Header = "自动标记记录",
                Content = BuildListHost(out _markedList, out _markedEmpty, "暂无自动标记记录。当检测到已解锁的 WinCondition 通关成就时将自动记录于此。")
            });

            _tabs.Items.Add(new TabItem
            {
                Header = "全部 WinCondition 命中",
                Content = BuildListHost(out _candidatesList, out _candidatesEmpty, "当前未检测到已解锁的 WinCondition 成就。")
            });

            _tabs.Items.Add(new TabItem
            {
                Header = "已排除游戏",
                Content = BuildListHost(out _excludedList, out _excludedEmpty, "暂无已排除游戏。")
            });

            _tabs.Items.Add(new TabItem
            {
                Header = "完成状态分组顺序",
                Content = BuildGroupOrderTabContent()
            });

            root.Children.Add(_tabs);
            Content = root;
        }

        private static UIElement BuildListHost(out ItemsControl listCtrl, out Border emptyBorder, string emptyText)
        {
            var grid = new Grid { Margin = new Thickness(2, 8, 2, 2) };
            listCtrl = ToolkitUi.CreateVirtualizedList(_auditRowTemplate);
            emptyBorder = ToolkitUi.CreateEmptyState(emptyText);
            emptyBorder.VerticalAlignment = VerticalAlignment.Top;
            emptyBorder.Visibility = Visibility.Collapsed;
            grid.Children.Add(listCtrl);
            grid.Children.Add(emptyBorder);
            return grid;
        }

        private UIElement BuildGroupOrderTabContent()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };

            var headerBar = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            DockPanel.SetDock(headerBar, Dock.Top);

            var topLine = new DockPanel { Margin = new Thickness(0, 0, 0, 4) };
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Button btnReset = ToolkitUi.CreateButton("重置默认", ToolkitButtonTone.Default, true);
            btnReset.Margin = new Thickness(0, 0, 6, 0);
            btnReset.Click += delegate
            {
                _workingOrder = CompletionStatusOrderPatcher.GetRecommendedDefaultOrder(_api);
                RenderOrderList();
            };
            btns.Children.Add(btnReset);

            Button btnSaveOrder = ToolkitUi.CreateButton("保存并刷新视图", ToolkitButtonTone.Primary, true);
            btnSaveOrder.Click += delegate { SaveAndApplyOrder(); };
            btns.Children.Add(btnSaveOrder);
            DockPanel.SetDock(btns, Dock.Right);
            topLine.Children.Add(btns);

            _chkCustomOrder = ToolkitUi.CreateCheckBox("启用自定义「按完成状态分组」顺序", "不修改状态原名，100% 兼容 PlayniteAchievements。", true);
            topLine.Children.Add(_chkCustomOrder);
            headerBar.Children.Add(topLine);

            _txtOrderStatus = ToolkitUi.CreateLabel("调整顺序后点击「保存并刷新视图」，主视图分组将立即生效。", true);
            _txtOrderStatus.FontSize = 11.5;
            _txtOrderStatus.TextWrapping = TextWrapping.Wrap;
            headerBar.Children.Add(_txtOrderStatus);
            dock.Children.Add(headerBar);

            _orderPanel = new StackPanel { Margin = new Thickness(0, 2, 6, 4) };
            dock.Children.Add(new ScrollViewer { Content = _orderPanel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

            return dock;
        }

        private void SaveAndApplyOrder()
        {
            AutoBeatenState state = _store.GetState();
            state.CustomGroupOrderEnabled = _chkCustomOrder.IsChecked == true;
            state.CompletionStatusOrder = _workingOrder.Select(s => s.Id).ToList();
            _store.Save();
            NotifyStatePersisted();

            CompletionStatusOrderPatcher.EnsurePatched();
            CompletionStatusOrderPatcher.ApplyConfiguration(_api, state);
            bool liveRefreshed = CompletionStatusOrderPatcher.RefreshLiveGamesView();

            _txtOrderStatus.Text = liveRefreshed
                ? "已保存并实时刷新 Playnite 分组视图。"
                : "已保存顺序配置（按完成状态分组时自动生效）。";
            ToolkitUi.BindToneForeground(_txtOrderStatus, ToolkitPillTone.Success);
        }

        private void RenderOrderList()
        {
            _orderPanel.Children.Clear();
            if (_workingOrder == null || _workingOrder.Count == 0)
            {
                _orderPanel.Children.Add(ToolkitUi.CreateEmptyState("未读取到完成状态列表。"));
                return;
            }

            for (int i = 0; i < _workingOrder.Count; i++)
            {
                int idx = i;
                CompletionStatus cs = _workingOrder[i];
                var dock = new DockPanel();

                var actionRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                AddOrderButton(actionRow, "置顶", idx > 0, delegate { MoveOrderItem(idx, 0); });
                AddOrderButton(actionRow, "▲", idx > 0, delegate { MoveOrderItem(idx, idx - 1); });
                AddOrderButton(actionRow, "▼", idx < _workingOrder.Count - 1, delegate { MoveOrderItem(idx, idx + 1); });
                AddOrderButton(actionRow, "置底", idx < _workingOrder.Count - 1, delegate { MoveOrderItem(idx, _workingOrder.Count - 1); });
                DockPanel.SetDock(actionRow, Dock.Right);
                dock.Children.Add(actionRow);

                var leftRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                leftRow.Children.Add(ToolkitUi.CreateBadge("#" + (idx + 1), ToolkitPillTone.Accent, FontWeights.SemiBold, new Thickness(0, 0, 8, 0)));
                var nameTb = ToolkitUi.CreateLabel(cs.Name ?? cs.Id.ToString(), false);
                nameTb.FontWeight = FontWeights.Medium;
                leftRow.Children.Add(nameTb);
                dock.Children.Add(leftRow);

                _orderPanel.Children.Add(ToolkitUi.CreateRow(dock));
            }
        }

        private static void AddOrderButton(Panel parent, string text, bool enabled, RoutedEventHandler onClick)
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
            RenderOrderList();
        }

        private void OnSettingChanged(object sender, RoutedEventArgs e)
        {
            if (_isLoadingUi) return;
            AutoBeatenState state = _store.GetState();
            state.AutoApplyEnabled = _chkAutoApply.IsChecked == true;
            state.SyncAcrossDuplicateHiderGroups = _chkSyncGroups.IsChecked == true;
            _store.Save();
            NotifyStatePersisted();
        }

        private void OnTargetStatusChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isLoadingUi) return;
            CompletionStatus selected = _cmbTargetStatus.SelectedItem as CompletionStatus;
            if (selected != null)
            {
                AutoBeatenState state = _store.GetState();
                state.TargetBeatenStatusId = selected.Id;
                _store.Save();
                NotifyStatePersisted();
            }
        }

        private void NotifyStatePersisted()
        {
            if (_onStatePersisted != null)
            {
                try { _onStatePersisted(); } catch { }
            }
        }

        private void RefreshDataAsync(bool runAutoApply)
        {
            _isLoadingUi = true;
            try
            {
                AutoBeatenState state = _store.GetState();
                _chkAutoApply.IsChecked = state.AutoApplyEnabled;
                _chkSyncGroups.IsChecked = state.SyncAcrossDuplicateHiderGroups;
                if (_chkCustomOrder != null) _chkCustomOrder.IsChecked = state.CustomGroupOrderEnabled;

                if (_api != null && _api.Database != null && _api.Database.CompletionStatuses != null)
                {
                    var statuses = _api.Database.CompletionStatuses.OrderBy(s => s.Name).ToList();
                    _cmbTargetStatus.ItemsSource = statuses;
                    CompletionStatus resolved = _engine.ResolveTargetBeatenStatus();
                    if (resolved != null) _cmbTargetStatus.SelectedItem = statuses.FirstOrDefault(s => s.Id == resolved.Id);
                }

                _workingOrder = CompletionStatusOrderPatcher.GetEffectiveOrderedStatuses(_api, state);
                RenderOrderList();
            }
            finally
            {
                _isLoadingUi = false;
            }

            _txtStats.Text = runAutoApply ? "正在扫描并同步 WinCondition 通关成就..." : "正在加载通关统计...";
            Task.Run(delegate
            {
                SyncRunSummary summary = _engine.EvaluateAndSync(runAutoApply, null, null);
                if (Dispatcher != null)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { ApplySummaryOnUi(summary); }));
                }
            });
        }

        private void ApplySummaryOnUi(SyncRunSummary summary)
        {
            AutoBeatenState latest = _store.GetState();
            int recordCount = latest.AutoMarkedRecords != null ? latest.AutoMarkedRecords.Count : 0;

            if (!string.IsNullOrEmpty(summary.ErrorMessage))
            {
                _txtStats.Text = "状态异常：" + summary.ErrorMessage;
                ToolkitUi.BindToneForeground(_txtStats, ToolkitPillTone.Danger);
            }
            else
            {
                ToolkitUi.BindAccentForeground(_txtStats);
                _txtStats.Text =
                    "含 WinCondition 游戏：" + summary.GamesWithWinConditionMetadata +
                    "  ·  已解锁命中：" + summary.TotalMatchedGames +
                    (summary.GamesWithProgressionFallbackCount > 0 ? ("（含主线全解锁 " + summary.GamesWithProgressionFallbackCount + "）") : string.Empty) +
                    "  ·  累计自动标记：" + recordCount +
                    "  ·  本次新增：" + summary.NewlyMarkedCount +
                    "  ·  已完成保护跳过：" + summary.SkippedCompletedCount;
            }

            ToolkitThemePalette p = ToolkitUi.GetPalette();
            BindMarkedRecords(latest, p);
            BindAllCandidates(summary, p);
            BindExcluded(latest, p);
        }

        private void BindMarkedRecords(AutoBeatenState state, ToolkitThemePalette p)
        {
            var records = state.AutoMarkedRecords != null
                ? state.AutoMarkedRecords.Values.OrderByDescending(r => r.MarkedUtc).ToList()
                : new List<AutoMarkedRecord>();

            var rows = new List<AuditRowVm>(records.Count);
            foreach (AutoMarkedRecord rec in records)
            {
                AutoMarkedRecord captured = rec;
                string detail = "触发成就：" + captured.TriggerAchievementName;
                if (!string.IsNullOrEmpty(captured.TriggerDescription)) detail += " — " + captured.TriggerDescription;
                string meta = captured.ProviderKey + " / " + captured.TagSource + " · " + captured.MarkedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
                if (!string.IsNullOrEmpty(captured.SyncedFromGameName)) meta += " · 同步自 " + captured.SyncedFromGameName;

                rows.Add(new AuditRowVm
                {
                    Title = captured.GameName + "  (" + captured.PreviousStatusName + " → " + captured.AppliedStatusName + ")",
                    Badge1Visibility = Visibility.Collapsed,
                    Badge2Visibility = Visibility.Collapsed,
                    DetailText = detail,
                    DetailVisibility = Visibility.Visible,
                    MetaText = meta,
                    MetaVisibility = Visibility.Visible,
                    Action1Text = "撤销并排除",
                    Action1Visibility = Visibility.Visible,
                    Action1Fg = p.Danger,
                    Action1Border = p.DangerBorder,
                    Action1BorderThickness = new Thickness(1),
                    Action1Weight = FontWeights.Normal,
                    Action1Command = new ToolkitRelayCommand(delegate
                    {
                        _engine.UndoAndExclude(captured.GameId, true);
                        RefreshDataAsync(false);
                    }),
                    Action2Visibility = Visibility.Collapsed,
                    RowBg = p.Row,
                    BorderBrush = p.Border,
                    TextPrimary = p.TextPrimary,
                    TextMuted = p.TextMuted
                });
            }

            _markedList.ItemsSource = rows;
            _markedEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BindAllCandidates(SyncRunSummary summary, ToolkitThemePalette p)
        {
            var rows = new List<AuditRowVm>();
            if (summary.Candidates != null)
            {
                foreach (EvaluatedBeatenCandidate cand in summary.Candidates)
                {
                    EvaluatedBeatenCandidate captured = cand;
                    string line = string.Empty;
                    WinConditionHit hit = captured.PrimaryHit;
                    if (hit != null)
                    {
                        line = "WinCondition：" + (hit.DisplayName ?? hit.ApiName);
                        if (!string.IsNullOrEmpty(hit.Description)) line += " — " + hit.Description;
                        if (!string.IsNullOrEmpty(hit.SyncedFromGameName)) line += "（同步自 " + hit.SyncedFromGameName + "）";
                    }

                    bool showApply = captured.CanApplyNow;
                    bool showEx = !captured.IsExcluded && !captured.IsProtectedCompleted;

                    rows.Add(new AuditRowVm
                    {
                        Title = captured.GameName,
                        Badge1Text = captured.CurrentStatusName,
                        Badge1Bg = p.PillNeutralBg,
                        Badge1Fg = p.TextMuted,
                        Badge1Visibility = Visibility.Visible,
                        Badge2Text = captured.ActionState,
                        Badge2Bg = captured.CanApplyNow ? p.PillSuccessBg : p.PillAccentBg,
                        Badge2Fg = captured.CanApplyNow ? p.Success : p.Accent,
                        Badge2Visibility = Visibility.Visible,
                        DetailText = line,
                        DetailVisibility = string.IsNullOrEmpty(line) ? Visibility.Collapsed : Visibility.Visible,
                        MetaVisibility = Visibility.Collapsed,
                        Action1Text = "标记已通关",
                        Action1Visibility = showApply ? Visibility.Visible : Visibility.Collapsed,
                        Action1Fg = p.TextPrimary,
                        Action1Border = p.Accent,
                        Action1BorderThickness = new Thickness(1),
                        Action1Weight = FontWeights.SemiBold,
                        Action1Command = new ToolkitRelayCommand(delegate
                        {
                            _engine.ManualApplyGame(captured.GameId, captured.PrimaryHit);
                            RefreshDataAsync(false);
                        }),
                        Action2Text = "排除",
                        Action2Visibility = showEx ? Visibility.Visible : Visibility.Collapsed,
                        Action2Command = new ToolkitRelayCommand(delegate
                        {
                            _engine.UndoAndExclude(captured.GameId, true);
                            RefreshDataAsync(false);
                        }),
                        RowBg = p.Row,
                        BorderBrush = p.Border,
                        TextPrimary = p.TextPrimary,
                        TextMuted = p.TextMuted
                    });
                }
            }

            _candidatesList.ItemsSource = rows;
            _candidatesEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void BindExcluded(AutoBeatenState state, ToolkitThemePalette p)
        {
            var rows = new List<AuditRowVm>();
            if (state.ExcludedGameIds != null)
            {
                foreach (Guid gid in state.ExcludedGameIds.ToList())
                {
                    Guid capturedId = gid;
                    Game g = _api != null && _api.Database != null ? _api.Database.Games.Get(capturedId) : null;
                    string gName = g != null ? g.Name : capturedId.ToString();

                    rows.Add(new AuditRowVm
                    {
                        Title = gName,
                        Badge1Visibility = Visibility.Collapsed,
                        Badge2Visibility = Visibility.Collapsed,
                        DetailVisibility = Visibility.Collapsed,
                        MetaVisibility = Visibility.Collapsed,
                        Action1Text = "取消排除",
                        Action1Visibility = Visibility.Visible,
                        Action1Fg = p.TextPrimary,
                        Action1Border = p.Accent,
                        Action1BorderThickness = new Thickness(1),
                        Action1Weight = FontWeights.SemiBold,
                        Action1Command = new ToolkitRelayCommand(delegate
                        {
                            _engine.UnexcludeGame(capturedId);
                            RefreshDataAsync(true);
                        }),
                        Action2Visibility = Visibility.Collapsed,
                        RowBg = p.Row,
                        BorderBrush = p.Border,
                        TextPrimary = p.TextPrimary,
                        TextMuted = p.TextMuted
                    });
                }
            }

            _excludedList.ItemsSource = rows;
            _excludedEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public sealed class BeatenAuditWindow : Window
    {
        public BeatenAuditWindow(IPlayniteAPI api, BeatenStateStore store, AutoBeatenEngine engine, int initialTabIndex = 0, Action onStatePersisted = null)
        {
            Title = "Playnite Toolkit — 通关追踪与分组排序";
            Width = 920;
            Height = 640;
            MinWidth = 740;
            MinHeight = 500;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            ToolkitUi.ApplyNativeWindowStyle(this);
            Content = new BeatenAuditView(api, store, engine, initialTabIndex, onStatePersisted);
        }

        public static void Show(IPlayniteAPI api, BeatenStateStore store, AutoBeatenEngine engine, int initialTabIndex = 0, Action onStatePersisted = null)
        {
            if (api != null && api.Dialogs != null)
            {
                var options = new WindowCreationOptions
                {
                    ShowMinimizeButton = true,
                    ShowMaximizeButton = true,
                    ShowCloseButton = true
                };
                Window win = api.Dialogs.CreateWindow(options);
                win.Title = "Playnite Toolkit — 通关追踪与分组排序";
                win.Width = 920;
                win.Height = 640;
                win.MinWidth = 740;
                win.MinHeight = 500;
                win.WindowStartupLocation = WindowStartupLocation.CenterOwner;
                try
                {
                    Window owner = api.Dialogs.GetCurrentAppWindow();
                    if (owner != null) win.Owner = owner;
                }
                catch { }
                win.Content = new BeatenAuditView(api, store, engine, initialTabIndex, onStatePersisted);
                win.ShowDialog();
                return;
            }

            var fallbackWin = new BeatenAuditWindow(api, store, engine, initialTabIndex, onStatePersisted);
            if (Application.Current != null && Application.Current.MainWindow != null)
            {
                fallbackWin.Owner = Application.Current.MainWindow;
            }
            fallbackWin.ShowDialog();
        }
    }
}
