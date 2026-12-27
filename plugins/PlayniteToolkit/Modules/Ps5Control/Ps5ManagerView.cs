using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class Ps5ManagerView : UserControl
    {
        private readonly PlayniteToolkitPlugin _plugin;
        private readonly Ps5Service _service;
        private readonly IPlayniteAPI _api;
        private readonly CancellationTokenSource _viewCts = new CancellationTokenSource();

        private ComboBox _cmbDevices;
        private TextBlock _txtSummary;
        private WrapPanel _storageDrivesPanel;
        private Border _lanPill;
        private TextBlock _txtLanStatus;
        private TextBlock _txtFeedback;

        // Tab 1: Installed on PS5
        private ComboBox _cmbStorageFilter;
        private TextBox _txtInstalledFilter;
        private StackPanel _installedListPanel;
        private TextBlock _txtInstalledCount;

        // Tab 2: Remote downloads
        private StackPanel _activeDownloadsPanel;
        private StackPanel _remoteQueuePanel;

        // Tab 3: Uninstalled library
        private TextBox _txtLibraryFilter;
        private StackPanel _uninstalledListPanel;
        private TextBlock _txtLibraryCount;
        private Dictionary<string, Ps5EntitlementEntry> _entitlements = new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);

        // Tab 4: LAN & Remote Play config
        private TextBox _txtLanIp;
        private PasswordBox _pwdLanCred;
        private TextBlock _txtLanCredStatus;
        private PasswordBox _pwdNpsso;
        private TextBlock _txtNpssoStatus;
        private ComboBox _cmbPlayMode;
        private TextBox _txtRemotePlayExe;
        private TextBox _txtRemotePlayArgs;
        private CheckBox _chkWakeBeforeRp;

        private bool _isPopulatingDevices;
        private List<Ps5DeviceInfo> _devices = new List<Ps5DeviceInfo>();
        private List<Ps5DownloadItem> _remoteQueue = new List<Ps5DownloadItem>();

        public Ps5ManagerView(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;
            _service = plugin != null ? plugin.Ps5Service : null;
            _api = plugin != null ? plugin.PlayniteApi : null;

            Background = Brushes.Transparent;
            BuildUi();

            if (_service != null)
            {
                _service.StateChanged += OnServiceStateChanged;
            }

            Loaded += delegate
            {
                LoadConfigFields();
                RenderCachedState();
                RefreshAllAsync(false);
            };
            Unloaded += delegate
            {
                if (_service != null)
                {
                    _service.StateChanged -= OnServiceStateChanged;
                }
                try { _viewCts.Cancel(); } catch { }
            };
        }

        private void OnServiceStateChanged(object sender, EventArgs e)
        {
            if (Dispatcher != null && !Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(new Action(RenderCachedState));
            }
            else
            {
                RenderCachedState();
            }
        }

        private void BuildUi()
        {
            var root = new DockPanel { Margin = new Thickness(14, 12, 14, 10) };

            // Top console control bar
            Border headerCard = BuildHeaderCard();
            DockPanel.SetDock(headerCard, Dock.Top);
            root.Children.Add(headerCard);

            // Compact bottom status bar
            var footer = new Border
            {
                BorderBrush = ToolkitUi.GetDividerBrush(),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(2, 6, 2, 0),
                Margin = new Thickness(0, 8, 0, 0)
            };
            _txtFeedback = ToolkitUi.CreateLabel("就绪。", true);
            _txtFeedback.FontSize = 11.5;
            _txtFeedback.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Child = _txtFeedback;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            // Native Playnite TabControl
            TabControl tabs = ToolkitUi.CreateTabControl();
            tabs.Items.Add(new TabItem { Header = "已安装 (SSD)", Content = BuildInstalledTab() });
            tabs.Items.Add(new TabItem { Header = "下载队列", Content = BuildDownloadsTab() });
            tabs.Items.Add(new TabItem { Header = "未安装库", Content = BuildUninstalledTab() });
            tabs.Items.Add(new TabItem { Header = "连接与串流", Content = BuildConfigTab() });

            root.Children.Add(tabs);
            Content = root;
        }

        private Border BuildHeaderCard()
        {
            var stack = new StackPanel();

            var topRow = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            _lanPill = ToolkitUi.CreateStatusPill(out _txtLanStatus);
            ToolkitUi.UpdateStatusPill(_lanPill, _txtLanStatus, "LAN: 检测中...", ToolkitPillTone.Neutral);
            DockPanel.SetDock(_lanPill, Dock.Right);
            topRow.Children.Add(_lanPill);

            var titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleStack.Children.Add(ToolkitUi.CreateTitle("PS5 控制台与远程安装", 16));
            _txtSummary = ToolkitUi.CreateLabel("正在读取绑定主机与 SSD 已安装列表...", true);
            _txtSummary.FontSize = 12;
            _txtSummary.Margin = new Thickness(0, 2, 0, 0);
            titleStack.Children.Add(_txtSummary);
            topRow.Children.Add(titleStack);
            stack.Children.Add(topRow);

            var actionRow = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            var lblHost = ToolkitUi.CreateLabel("主机：", true);
            lblHost.FontSize = 12;
            lblHost.Margin = new Thickness(0, 0, 6, 4);
            actionRow.Children.Add(lblHost);

            _cmbDevices = new ComboBox
            {
                Width = 210,
                Margin = new Thickness(0, 0, 8, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            _cmbDevices.SelectionChanged += OnSelectedDeviceChanged;
            actionRow.Children.Add(_cmbDevices);

            AddToolbarButton(actionRow, "刷新状态", ToolkitButtonTone.Primary, delegate { RefreshAllAsync(true); });
            AddToolbarButton(actionRow, "同步到 Playnite", ToolkitButtonTone.Default, delegate { RunSyncToPlayniteAsync(); });
            AddToolbarButton(actionRow, "开机唤醒", ToolkitButtonTone.Default, delegate { RunWakeConsoleAsync(); });
            AddToolbarButton(actionRow, "待机休眠", ToolkitButtonTone.Default, delegate { RunPutToRestModeAsync(); });
            AddToolbarButton(actionRow, "启动串流", ToolkitButtonTone.Default, delegate { LaunchRemotePlayClient(); });

            stack.Children.Add(actionRow);

            _storageDrivesPanel = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            stack.Children.Add(_storageDrivesPanel);

            return ToolkitUi.CreateCard(stack, new Thickness(12, 10, 12, 8), new Thickness(0, 0, 0, 8));
        }

        private static void AddToolbarButton(Panel parent, string text, ToolkitButtonTone tone, RoutedEventHandler onClick)
        {
            Button btn = ToolkitUi.CreateButton(text, tone, true);
            btn.Margin = new Thickness(0, 0, 6, 4);
            btn.Click += onClick;
            parent.Children.Add(btn);
        }

        private UIElement BuildInstalledTab()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            _txtInstalledCount = ToolkitUi.CreateLabel("已安装：--", true);
            _txtInstalledCount.FontSize = 12;
            DockPanel.SetDock(_txtInstalledCount, Dock.Left);

            Grid searchGrid = ToolkitUi.CreateSearchInput("筛选游戏名或 TitleId...", 210, out _txtInstalledFilter);
            _txtInstalledFilter.TextChanged += delegate { RenderInstalledList(); };
            DockPanel.SetDock(searchGrid, Dock.Right);

            _cmbStorageFilter = new ComboBox
            {
                Width = 124,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = "全部存储", Tag = "all" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = "机身 SSD", Tag = "embedded" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = "M.2 扩展 SSD", Tag = "m2Extended" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = "外置 USB", Tag = "mounted" });
            _cmbStorageFilter.SelectedIndex = 0;
            _cmbStorageFilter.SelectionChanged += delegate { RenderInstalledList(); };
            DockPanel.SetDock(_cmbStorageFilter, Dock.Right);

            bar.Children.Add(_txtInstalledCount);
            bar.Children.Add(searchGrid);
            bar.Children.Add(_cmbStorageFilter);
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);

            _installedListPanel = new StackPanel();
            dock.Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _installedListPanel
            });
            return dock;
        }

        private UIElement BuildDownloadsTab()
        {
            var stack = new StackPanel { Margin = new Thickness(2, 8, 6, 4) };

            stack.Children.Add(ToolkitUi.CreateSectionHeading("当前活跃远程下载", null));
            _activeDownloadsPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 12) };
            stack.Children.Add(_activeDownloadsPanel);

            var queueHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button btnRefreshQ = ToolkitUi.CreateButton("刷新队列", ToolkitButtonTone.Default, true);
            btnRefreshQ.Click += delegate { RefreshRemoteQueueAsync(); };
            DockPanel.SetDock(btnRefreshQ, Dock.Right);
            queueHeader.Children.Add(btnRefreshQ);
            queueHeader.Children.Add(ToolkitUi.CreateSectionHeading("PSN 云端下载队列与历史", null));
            stack.Children.Add(queueHeader);

            _remoteQueuePanel = new StackPanel();
            stack.Children.Add(_remoteQueuePanel);

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = stack
            };
        }

        private UIElement BuildUninstalledTab()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 8, 2, 2) };

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            _txtLibraryCount = ToolkitUi.CreateLabel("未安装可下载游戏：加载中...", true);
            _txtLibraryCount.FontSize = 12;
            DockPanel.SetDock(_txtLibraryCount, Dock.Left);

            Button btnReloadEnt = ToolkitUi.CreateButton("刷新授权", ToolkitButtonTone.Default, true);
            btnReloadEnt.Margin = new Thickness(8, 0, 0, 0);
            btnReloadEnt.Click += delegate { RefreshEntitlementsAsync(true); };
            DockPanel.SetDock(btnReloadEnt, Dock.Right);

            Grid searchGrid = ToolkitUi.CreateSearchInput("搜索未安装游戏或 TitleId...", 220, out _txtLibraryFilter);
            _txtLibraryFilter.TextChanged += delegate { RenderUninstalledList(); };
            DockPanel.SetDock(searchGrid, Dock.Right);

            bar.Children.Add(_txtLibraryCount);
            bar.Children.Add(btnReloadEnt);
            bar.Children.Add(searchGrid);
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);

            _uninstalledListPanel = new StackPanel();
            dock.Children.Add(new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = _uninstalledListPanel
            });
            return dock;
        }

        private UIElement BuildConfigTab()
        {
            var stack = new StackPanel { Margin = new Thickness(2, 8, 8, 8) };

            // Card 1: LAN Wake
            var lanBody = new StackPanel();
            lanBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "局域网唤醒 (UDP 9302 备用通道)",
                "PSN 云端开机 / 休眠 / 启动 / 卸载默认开箱即用；下方凭证仅作局域网备用通道，以 Windows DPAPI 加密保存。"));

            var lanForm = CreateTwoColumnForm();
            var ipControls = new StackPanel { Orientation = Orientation.Horizontal };
            _txtLanIp = new TextBox { Width = 200, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
            ipControls.Children.Add(_txtLanIp);
            Button btnScanLan = ToolkitUi.CreateButton("自动扫描局域网 PS5", ToolkitButtonTone.Default, true);
            btnScanLan.Click += delegate { ScanLanAndFillIpAsync(); };
            ipControls.Children.Add(btnScanLan);
            AddFormRow(lanForm, "PS5 局域网 IP：", ipControls);

            var credControls = new StackPanel { Orientation = Orientation.Horizontal };
            _pwdLanCred = new PasswordBox { Width = 200, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
            credControls.Children.Add(_pwdLanCred);
            _txtLanCredStatus = ToolkitUi.CreateLabel("未配置", true);
            _txtLanCredStatus.FontSize = 11.5;
            credControls.Children.Add(_txtLanCredStatus);
            AddFormRow(lanForm, "唤醒凭证 (可选)：", credControls);
            lanBody.Children.Add(lanForm);
            stack.Children.Add(ToolkitUi.CreateCard(lanBody));

            // Card 2: Play Mode & Remote Play
            var rpBody = new StackPanel();
            rpBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "游玩动作与串流客户端",
                "配置在 Playnite 中点击已安装 PS5 游戏「游玩」按钮时的行为。"));

            var rpForm = CreateTwoColumnForm();
            _cmbPlayMode = new ComboBox { Width = 300, VerticalAlignment = VerticalAlignment.Center };
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = "每次询问（主机直启 / 串流 / 唤醒 / 管理）", Tag = "Ask" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = "云端在 PS5 启动游戏 (Play on Console)", Tag = "CloudLaunch" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = "启动串流客户端（并记录游玩时长）", Tag = "RemotePlay" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = "仅唤醒 PS5 开机", Tag = "WakeLan" });
            AddFormRow(rpForm, "点击「游玩」时：", _cmbPlayMode);

            var exeControls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _txtRemotePlayExe = new TextBox { Width = 300, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
            exeControls.Children.Add(_txtRemotePlayExe);
            Button btnDetect = ToolkitUi.CreateButton("自动检测", ToolkitButtonTone.Default, true);
            btnDetect.Margin = new Thickness(0, 0, 6, 0);
            btnDetect.Click += delegate
            {
                string detected = Ps5LanClient.AutoDetectRemotePlayExecutable();
                if (!string.IsNullOrEmpty(detected))
                {
                    _txtRemotePlayExe.Text = detected;
                    SetFeedback("已检测到串流客户端：" + detected);
                }
                else
                {
                    SetFeedback("未在常见路径检测到 Chiaki-ng 或 PS Remote Play，可点击「浏览」手动指定。");
                }
            };
            exeControls.Children.Add(btnDetect);
            Button btnBrowse = ToolkitUi.CreateButton("浏览...", ToolkitButtonTone.Default, true);
            btnBrowse.Click += delegate
            {
                var dlg = new OpenFileDialog
                {
                    Filter = "可执行文件 (*.exe)|*.exe|所有文件 (*.*)|*.*",
                    Title = "选择 Chiaki-ng 或 PS Remote Play 可执行文件"
                };
                if (dlg.ShowDialog() == true) _txtRemotePlayExe.Text = dlg.FileName;
            };
            exeControls.Children.Add(btnBrowse);
            AddFormRow(rpForm, "串流客户端路径：", exeControls);

            _txtRemotePlayArgs = new TextBox { Width = 300, Padding = new Thickness(6, 3, 6, 3), HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            AddFormRow(rpForm, "附加参数 ({ip})：", _txtRemotePlayArgs);
            rpBody.Children.Add(rpForm);

            _chkWakeBeforeRp = ToolkitUi.CreateCheckBox("启动串流客户端前先自动发送局域网唤醒包", null);
            _chkWakeBeforeRp.Margin = new Thickness(148, 4, 0, 0);
            rpBody.Children.Add(_chkWakeBeforeRp);
            stack.Children.Add(ToolkitUi.CreateCard(rpBody));

            // Card 3: PSN Auth Override
            var authBody = new StackPanel();
            authBody.Children.Add(ToolkitUi.CreateSectionHeading(
                "PSN 鉴权来源",
                "默认自动复用 Playnite 官方 PlayStation 扩展登录态，无需单独输入 NPSSO。"));

            var authForm = CreateTwoColumnForm();
            var npssoControls = new StackPanel { Orientation = Orientation.Horizontal };
            _pwdNpsso = new PasswordBox { Width = 220, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center };
            npssoControls.Children.Add(_pwdNpsso);
            _txtNpssoStatus = ToolkitUi.CreateLabel("自动复用官方扩展登录态", true);
            _txtNpssoStatus.FontSize = 11.5;
            npssoControls.Children.Add(_txtNpssoStatus);
            AddFormRow(authForm, "手动 NPSSO 覆盖：", npssoControls);
            authBody.Children.Add(authForm);
            stack.Children.Add(ToolkitUi.CreateCard(authBody));

            // Save / Reset Bar
            var btnRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            Button btnSaveCfg = ToolkitUi.CreateButton("保存配置", ToolkitButtonTone.Primary, false);
            btnSaveCfg.Margin = new Thickness(0, 0, 8, 4);
            btnSaveCfg.Click += delegate { SaveConfigFields(); };
            btnRow.Children.Add(btnSaveCfg);

            Button btnClearCred = ToolkitUi.CreateButton("清除唤醒凭证", ToolkitButtonTone.Default, false);
            btnClearCred.Margin = new Thickness(0, 0, 8, 4);
            btnClearCred.Click += delegate
            {
                if (_service != null)
                {
                    _service.SecretStore.SetLanUserCredential(string.Empty);
                    _pwdLanCred.Password = string.Empty;
                    LoadConfigFields();
                    SetFeedback("已清除加密保存的局域网唤醒凭证。");
                }
            };
            btnRow.Children.Add(btnClearCred);

            Button btnClearNpsso = ToolkitUi.CreateButton("恢复复用官方登录态", ToolkitButtonTone.Default, false);
            btnClearNpsso.Margin = new Thickness(0, 0, 8, 4);
            btnClearNpsso.Click += delegate
            {
                if (_service != null)
                {
                    _service.SecretStore.SetManualNpsso(string.Empty);
                    _service.AuthProvider.InvalidateToken();
                    _pwdNpsso.Password = string.Empty;
                    LoadConfigFields();
                    SetFeedback("已清除手动 NPSSO，恢复自动复用 PlayStation 官方扩展登录态。");
                }
            };
            btnRow.Children.Add(btnClearNpsso);
            stack.Children.Add(btnRow);

            return new ScrollViewer
            {
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = stack
            };
        }

        private static Grid CreateTwoColumnForm()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(148) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void AddFormRow(Grid grid, string label, UIElement control)
        {
            int rowIdx = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var lbl = ToolkitUi.CreateLabel(label, true);
            lbl.FontSize = 12;
            lbl.Margin = new Thickness(0, 3, 10, 6);
            Grid.SetRow(lbl, rowIdx);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var wrap = new Border { Margin = new Thickness(0, 0, 0, 6), Child = control };
            Grid.SetRow(wrap, rowIdx);
            Grid.SetColumn(wrap, 1);
            grid.Children.Add(wrap);
        }

        private void LoadConfigFields()
        {
            if (_plugin == null || _plugin.Settings == null) return;
            ToolkitSettings s = _plugin.Settings;
            _txtLanIp.Text = s.Ps5LanHostIp ?? string.Empty;
            _txtRemotePlayExe.Text = s.Ps5RemotePlayExePath ?? string.Empty;
            _txtRemotePlayArgs.Text = s.Ps5RemotePlayArgs ?? string.Empty;
            _chkWakeBeforeRp.IsChecked = s.Ps5WakeBeforeRemotePlay;

            string mode = string.IsNullOrWhiteSpace(s.Ps5PlayMode) ? "Ask" : s.Ps5PlayMode;
            for (int i = 0; i < _cmbPlayMode.Items.Count; i++)
            {
                var item = _cmbPlayMode.Items[i] as ComboBoxItem;
                if (item != null && string.Equals(item.Tag as string, mode, StringComparison.OrdinalIgnoreCase))
                {
                    _cmbPlayMode.SelectedIndex = i;
                    break;
                }
            }
            if (_cmbPlayMode.SelectedIndex < 0 && _cmbPlayMode.Items.Count > 0) _cmbPlayMode.SelectedIndex = 0;

            if (_service != null)
            {
                bool hasCred = !string.IsNullOrWhiteSpace(_service.SecretStore.GetLanUserCredential());
                _txtLanCredStatus.Text = hasCred ? "已 DPAPI 加密保存" : "未配置";
                ToolkitUi.BindToneForeground(_txtLanCredStatus, hasCred ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);

                bool hasManualNpsso = !string.IsNullOrWhiteSpace(_service.SecretStore.GetManualNpsso());
                _txtNpssoStatus.Text = hasManualNpsso ? "已设置手动 NPSSO (DPAPI)" : "自动复用官方扩展登录态";
                ToolkitUi.BindToneForeground(_txtNpssoStatus, ToolkitPillTone.Success);
            }
        }

        private void SaveConfigFields()
        {
            if (_plugin == null || _plugin.Settings == null || _service == null) return;
            ToolkitSettings s = _plugin.Settings;
            s.Ps5LanHostIp = (_txtLanIp.Text ?? string.Empty).Trim();
            s.Ps5RemotePlayExePath = (_txtRemotePlayExe.Text ?? string.Empty).Trim();
            s.Ps5RemotePlayArgs = (_txtRemotePlayArgs.Text ?? string.Empty).Trim();
            s.Ps5WakeBeforeRemotePlay = _chkWakeBeforeRp.IsChecked == true;

            var selMode = _cmbPlayMode.SelectedItem as ComboBoxItem;
            if (selMode != null && selMode.Tag is string) s.Ps5PlayMode = (string)selMode.Tag;

            if (!string.IsNullOrWhiteSpace(_pwdLanCred.Password))
            {
                _service.SecretStore.SetLanUserCredential(_pwdLanCred.Password.Trim());
                _pwdLanCred.Password = string.Empty;
            }
            if (!string.IsNullOrWhiteSpace(_pwdNpsso.Password))
            {
                _service.SecretStore.SetManualNpsso(_pwdNpsso.Password.Trim());
                _service.AuthProvider.InvalidateToken();
                _pwdNpsso.Password = string.Empty;
            }

            _plugin.PersistSettingsWithoutReapply();
            LoadConfigFields();
            SetFeedback("连接与串流配置已保存。");
        }

        private void RenderCachedState()
        {
            if (_service == null) return;
            _devices = _service.GetCachedDevicesSnapshot();
            PopulateDeviceCombo();
            RenderLanPill(_service.GetCachedLanHost());
            RenderInstalledList();
            RenderActiveDownloads();
            RenderRemoteQueue();
            RenderUninstalledList();
        }

        private void PopulateDeviceCombo()
        {
            _isPopulatingDevices = true;
            try
            {
                _cmbDevices.Items.Clear();
                Ps5DeviceInfo selected = _service != null ? _service.ResolveSelectedDevice(_devices) : null;
                int selIdx = -1;
                for (int i = 0; i < _devices.Count; i++)
                {
                    _cmbDevices.Items.Add(_devices[i]);
                    if (selected != null && string.Equals(_devices[i].Duid, selected.Duid, StringComparison.Ordinal))
                    {
                        selIdx = i;
                    }
                }
                if (selIdx >= 0) _cmbDevices.SelectedIndex = selIdx;

                if (selected != null)
                {
                    string freePart = selected.TotalFreeSpaceBytes > 0
                        ? (" · 可用 " + Ps5FormatHelper.FormatBytes(selected.TotalFreeSpaceBytes))
                        : string.Empty;
                    string cloudTag = selected.SupportsCloudCommands ? " · 云端控制就绪" : string.Empty;
                    _txtSummary.Text = string.Format(
                        "{0} ({1}) · 已安装 {2} 项 · 占用 {3}{4}{5}",
                        selected.DeviceName,
                        selected.DevicePlatform,
                        selected.InstalledGames.Count,
                        Ps5FormatHelper.FormatBytes(selected.TotalInstalledBytes),
                        freePart,
                        cloudTag);
                    RenderStorageDriveCards(selected);
                }
                else
                {
                    _txtSummary.Text = "未检测到绑定主机，请点击「刷新状态」。";
                    if (_storageDrivesPanel != null) _storageDrivesPanel.Children.Clear();
                }
            }
            finally
            {
                _isPopulatingDevices = false;
            }
        }

        private void RenderStorageDriveCards(Ps5DeviceInfo dev)
        {
            if (_storageDrivesPanel == null) return;
            _storageDrivesPanel.Children.Clear();
            if (dev == null || dev.StorageDrives == null || dev.StorageDrives.Count == 0) return;

            for (int i = 0; i < dev.StorageDrives.Count; i++)
            {
                Ps5StorageDriveInfo dr = dev.StorageDrives[i];
                var cardStack = new StackPanel { Width = 250 };
                var top = new DockPanel();
                var freeTxt = ToolkitUi.CreateLabel(
                    "可用 " + Ps5FormatHelper.FormatBytes(dr.FreeBytes) + " / " + Ps5FormatHelper.FormatBytes(dr.TotalBytes),
                    false);
                freeTxt.FontSize = 11;
                ToolkitUi.BindToneForeground(freeTxt, dr.UsedPercent > 88.0 ? ToolkitPillTone.Warning : ToolkitPillTone.Success);
                DockPanel.SetDock(freeTxt, Dock.Right);
                top.Children.Add(freeTxt);

                var labelTxt = ToolkitUi.CreateLabel(dr.DisplayLabel, false);
                labelTxt.FontSize = 11.5;
                labelTxt.FontWeight = FontWeights.SemiBold;
                top.Children.Add(labelTxt);
                cardStack.Children.Add(top);

                cardStack.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = dr.UsedPercent,
                    Height = 4,
                    Margin = new Thickness(0, 4, 0, 0)
                });

                var strip = ToolkitUi.CreateRow(cardStack);
                strip.Padding = new Thickness(8, 5, 8, 5);
                strip.Margin = new Thickness(0, 0, 8, 2);
                _storageDrivesPanel.Children.Add(strip);
            }
        }

        private void OnSelectedDeviceChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isPopulatingDevices || _plugin == null || _plugin.Settings == null) return;
            Ps5DeviceInfo dev = _cmbDevices.SelectedItem as Ps5DeviceInfo;
            if (dev == null) return;

            _plugin.Settings.SelectedPs5DeviceDuid = dev.Duid;
            _plugin.Settings.SelectedPs5DeviceName = dev.DeviceName;
            _plugin.PersistSettingsWithoutReapply();

            RenderInstalledList();
            RefreshRemoteQueueAsync();
        }

        private void RenderLanPill(Ps5LanHostInfo host)
        {
            if (host == null)
            {
                ToolkitUi.UpdateStatusPill(_lanPill, _txtLanStatus, "LAN: 未发现主机", ToolkitPillTone.Neutral);
                return;
            }

            ToolkitPillTone tone = host.IsAwake
                ? ToolkitPillTone.Success
                : (host.IsStandby ? ToolkitPillTone.Warning : ToolkitPillTone.Neutral);
            string name = string.IsNullOrWhiteSpace(host.HostName) ? host.HostType : host.HostName;
            ToolkitUi.UpdateStatusPill(_lanPill, _txtLanStatus, string.Format("LAN {0} ({1}) · {2}", name, host.IpAddress, host.PowerStateText), tone);
        }

        private void RenderInstalledList()
        {
            _installedListPanel.Children.Clear();
            Ps5DeviceInfo dev = _service != null ? _service.ResolveSelectedDevice(_devices) : null;
            if (dev == null || dev.InstalledGames == null || dev.InstalledGames.Count == 0)
            {
                _txtInstalledCount.Text = "已安装：0 款";
                _installedListPanel.Children.Add(ToolkitUi.CreateEmptyState("暂无已安装游戏数据，请点击顶部「刷新状态」。"));
                return;
            }

            Dictionary<string, Game> playniteByTitleId = BuildPlaynitePsnMap();
            string filter = (_txtInstalledFilter.Text ?? string.Empty).Trim();
            ComboBoxItem selStorage = _cmbStorageFilter != null ? (_cmbStorageFilter.SelectedItem as ComboBoxItem) : null;
            string driveFilter = (selStorage != null && selStorage.Tag is string) ? (string)selStorage.Tag : "all";

            List<Ps5InstalledGame> items = dev.InstalledGames
                .Where(g => g != null
                    && (driveFilter == "all" || string.Equals(g.EffectiveStorageLocation, driveFilter, StringComparison.OrdinalIgnoreCase))
                    && (string.IsNullOrEmpty(filter)
                        || (g.TitleId != null && g.TitleId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (g.DisplayName != null && g.DisplayName.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        || (playniteByTitleId.ContainsKey(g.TitleId) && playniteByTitleId[g.TitleId].Name != null && playniteByTitleId[g.TitleId].Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)))
                .OrderByDescending(g => g.InstallationSizeBytes)
                .ToList();

            _txtInstalledCount.Text = string.Format(
                "显示 {0} / {1} 项 · 共 {2}",
                items.Count,
                dev.InstalledGames.Count,
                Ps5FormatHelper.FormatBytes(dev.TotalInstalledBytes));

            for (int i = 0; i < items.Count; i++)
            {
                Ps5InstalledGame ig = items[i];
                Game matchedGame;
                bool inPlaynite = playniteByTitleId.TryGetValue(ig.TitleId, out matchedGame);

                var row = new DockPanel();
                var rightStack = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                var sizeTxt = ToolkitUi.CreateLabel(Ps5FormatHelper.FormatBytes(ig.InstallationSizeBytes), false);
                sizeTxt.FontWeight = FontWeights.SemiBold;
                sizeTxt.FontSize = 12;
                sizeTxt.Margin = new Thickness(0, 0, 8, 0);
                rightStack.Children.Add(sizeTxt);

                if (!string.IsNullOrWhiteSpace(ig.StorageLocation))
                {
                    bool isM2 = string.Equals(ig.StorageLocation, "m2Extended", StringComparison.OrdinalIgnoreCase);
                    rightStack.Children.Add(ToolkitUi.CreateBadge(
                        ig.StorageLabel,
                        isM2 ? ToolkitPillTone.Warning : ToolkitPillTone.Neutral,
                        FontWeights.Normal,
                        new Thickness(0, 0, 5, 0)));
                }

                string discLabel = Ps5FormatHelper.TranslateDiscStatus(ig.DiscStatus);
                if (!string.IsNullOrEmpty(discLabel))
                {
                    bool discIn = string.Equals(ig.DiscStatus, "available", StringComparison.OrdinalIgnoreCase);
                    rightStack.Children.Add(ToolkitUi.CreateBadge(
                        discLabel,
                        discIn ? ToolkitPillTone.Success : ToolkitPillTone.Neutral,
                        FontWeights.Normal,
                        new Thickness(0, 0, 5, 0)));
                }

                rightStack.Children.Add(ToolkitUi.CreateBadge(
                    inPlaynite ? (matchedGame.IsInstalled ? "已同步" : "待同步") : (string.Equals(ig.DisplayLocationSpace, "media", StringComparison.OrdinalIgnoreCase) ? "媒体" : "非本库"),
                    inPlaynite ? ToolkitPillTone.Success : ToolkitPillTone.Neutral,
                    FontWeights.Normal,
                    new Thickness(0, 0, 8, 0)));

                Ps5InstalledGame capturedIg = ig;
                string capturedTitle = inPlaynite && !string.IsNullOrWhiteSpace(matchedGame.Name) ? matchedGame.Name : ig.DisplayName;

                if (dev.SupportsCloudCommands)
                {
                    Button btnLaunch = ToolkitUi.CreateButton("启动", ToolkitButtonTone.Primary, true);
                    btnLaunch.Margin = new Thickness(0, 0, 5, 0);
                    btnLaunch.ToolTip = "通过 PSN 云端在主机上启动";
                    btnLaunch.Click += delegate { RunLaunchInstalledTitleAsync(capturedIg, capturedTitle); };
                    rightStack.Children.Add(btnLaunch);

                    Button btnDel = ToolkitUi.CreateButton("卸载", ToolkitButtonTone.Danger, true);
                    btnDel.Margin = new Thickness(0, 0, 5, 0);
                    btnDel.ToolTip = "通过 PSN 云端从主机 SSD 卸载（保留存档）";
                    btnDel.Click += delegate { RunDeleteInstalledTitleAsync(capturedIg, capturedTitle); };
                    rightStack.Children.Add(btnDel);
                }

                if (inPlaynite && _api != null && _api.MainView != null)
                {
                    Guid targetId = matchedGame.Id;
                    Button btnSelect = ToolkitUi.CreateButton("定位", ToolkitButtonTone.Default, true);
                    btnSelect.Click += delegate { try { _api.MainView.SelectGame(targetId); } catch { } };
                    rightStack.Children.Add(btnSelect);
                }

                DockPanel.SetDock(rightStack, Dock.Right);
                row.Children.Add(rightStack);

                var leftStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) };
                var titleTb = ToolkitUi.CreateLabel(capturedTitle, false);
                titleTb.FontWeight = FontWeights.Medium;
                titleTb.TextTrimming = TextTrimming.CharacterEllipsis;
                leftStack.Children.Add(titleTb);

                string plats = ig.TargetPlatforms != null && ig.TargetPlatforms.Count > 0
                    ? string.Join("/", ig.TargetPlatforms.ToArray())
                    : (ig.TitleId.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) ? "PS5" : "PS4");
                string verPart = !string.IsNullOrWhiteSpace(ig.InstalledVersion) ? (" · v" + ig.InstalledVersion) : string.Empty;
                var subTb = ToolkitUi.CreateLabel(ig.TitleId + " · " + plats + verPart, true);
                subTb.FontSize = 11;
                subTb.TextTrimming = TextTrimming.CharacterEllipsis;
                leftStack.Children.Add(subTb);
                row.Children.Add(leftStack);

                _installedListPanel.Children.Add(ToolkitUi.CreateRow(row));
            }
        }

        private void RunLaunchInstalledTitleAsync(Ps5InstalledGame ig, string displayTitle)
        {
            if (ig == null || _service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    "确定通过 PSN 云端唤醒主机并直接启动《" + displayTitle + "》(" + ig.TitleId + ") 吗？",
                    "Playnite Toolkit — 在 PS5 上启动游戏",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }

            SetFeedback("正在通过 PSN 云端在 PS5 上启动《" + displayTitle + "》...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    Ps5CanCommandStatus st = await _service.LaunchGameOnConsoleAsync(ig.TitleId, true, ct).ConfigureAwait(false);
                    SetFeedbackOnUi(st != null && st.IsSucceeded
                        ? ("成功：《" + displayTitle + "》已在 PS5 上启动！")
                        : ("启动命令未成功：" + (st != null ? (st.ErrorMessage ?? (st.CommandStatus + " / " + st.CommandResult)) : "未知")));
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("云端启动失败：" + ex.Message);
                }
            });
        }

        private void RunDeleteInstalledTitleAsync(Ps5InstalledGame ig, string displayTitle)
        {
            if (ig == null || _service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    string.Format(
                        "确定通过 PSN 云端永久从 PS5 删除《{0}》吗？\r\n\r\n• 位置：{1}\r\n• 释放空间：{2}\r\n• 存档不会被删除。",
                        displayTitle, ig.StorageLabel, Ps5FormatHelper.FormatBytes(ig.InstallationSizeBytes)),
                    "Playnite Toolkit — 远程卸载确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }

            SetFeedback("正在从 " + ig.StorageLabel + " 远程卸载《" + displayTitle + "》...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    Ps5CanCommandStatus st = await _service.UninstallGameOnConsoleAsync(ig.TitleId, ig.EffectiveStorageLocation, ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        RenderCachedState();
                        SetFeedback(st != null && st.IsSucceeded
                            ? ("卸载成功：《" + displayTitle + "》已删除，Playnite 状态与空间已同步。")
                            : ("远程卸载未完成：" + (st != null ? (st.ErrorMessage ?? (st.CommandStatus + " / " + st.CommandResult)) : "未知")));
                    });
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("远程卸载失败：" + ex.Message);
                }
            });
        }

        private void RenderActiveDownloads()
        {
            _activeDownloadsPanel.Children.Clear();
            List<Ps5ActiveDownloadState> active = _service != null ? _service.GetActiveDownloadsSnapshot() : new List<Ps5ActiveDownloadState>();
            if (active.Count == 0)
            {
                _activeDownloadsPanel.Children.Add(ToolkitUi.CreateMutedHint("当前没有进行中的远程下载任务。"));
                return;
            }

            for (int i = 0; i < active.Count; i++)
            {
                Ps5ActiveDownloadState st = active[i];
                var stack = new StackPanel();
                var top = new DockPanel();
                var badge = ToolkitUi.CreateBadge(Ps5FormatHelper.TranslateDownloadStatus(st.Status), ToolkitPillTone.Success);
                DockPanel.SetDock(badge, Dock.Right);
                top.Children.Add(badge);

                var nameTb = ToolkitUi.CreateLabel(st.GameName + " (" + st.TitleId + ")", false);
                nameTb.FontWeight = FontWeights.SemiBold;
                top.Children.Add(nameTb);
                stack.Children.Add(top);

                double pct = st.TotalBytes > 0 ? Math.Min(100.0, (st.DownloadedBytes * 100.0) / st.TotalBytes) : 0;
                stack.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 100,
                    Value = pct,
                    IsIndeterminate = st.TotalBytes <= 0,
                    Height = 5,
                    Margin = new Thickness(0, 6, 0, 4)
                });

                string detail = st.TotalBytes > 0
                    ? string.Format("{0} / {1} ({2:0.0}%) · 剩余 {3} · {4}",
                        Ps5FormatHelper.FormatBytes(st.DownloadedBytes),
                        Ps5FormatHelper.FormatBytes(st.TotalBytes),
                        pct,
                        Ps5FormatHelper.FormatRemainingSeconds(st.RemainingSeconds),
                        st.DeviceName)
                    : ("等待主机回报字节进度... · " + st.DeviceName);
                var detTb = ToolkitUi.CreateLabel(detail, true);
                detTb.FontSize = 11.5;
                stack.Children.Add(detTb);
                _activeDownloadsPanel.Children.Add(ToolkitUi.CreateRow(stack));
            }
        }

        private void RenderRemoteQueue()
        {
            _remoteQueuePanel.Children.Clear();
            if (_remoteQueue == null || _remoteQueue.Count == 0)
            {
                _remoteQueuePanel.Children.Add(ToolkitUi.CreateMutedHint("远程下载队列为空，或点击右上角「刷新队列」。"));
                return;
            }

            for (int i = 0; i < _remoteQueue.Count; i++)
            {
                Ps5DownloadItem item = _remoteQueue[i];
                var row = new DockPanel();

                bool isDone = string.Equals(item.Status, "PLAYABLE", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Status, "INSTALLED", StringComparison.OrdinalIgnoreCase);
                bool isActive = string.Equals(item.Status, "DOWNLOADING", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Status, "QUEUED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(item.Status, "INSTALLING", StringComparison.OrdinalIgnoreCase);

                var pill = ToolkitUi.CreateBadge(
                    Ps5FormatHelper.TranslateDownloadStatus(item.Status),
                    isDone ? ToolkitPillTone.Success : (isActive ? ToolkitPillTone.Warning : ToolkitPillTone.Neutral));
                DockPanel.SetDock(pill, Dock.Right);
                row.Children.Add(pill);

                var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                var titleTb = ToolkitUi.CreateLabel(string.IsNullOrWhiteSpace(item.Title) ? item.EntitlementId : item.Title, false);
                titleTb.TextTrimming = TextTrimming.CharacterEllipsis;
                left.Children.Add(titleTb);

                var subTb = ToolkitUi.CreateLabel(
                    item.Platform + " · " + item.EntitlementId + (string.IsNullOrEmpty(item.ReasonCode) ? "" : (" · code=" + item.ReasonCode)),
                    true);
                subTb.FontSize = 11;
                left.Children.Add(subTb);
                row.Children.Add(left);

                _remoteQueuePanel.Children.Add(ToolkitUi.CreateRow(row));
            }
        }

        private void RenderUninstalledList()
        {
            _uninstalledListPanel.Children.Clear();
            if (_api == null || _api.Database == null || _api.Database.Games == null)
            {
                _txtLibraryCount.Text = "Playnite 数据库不可用";
                return;
            }

            Ps5DeviceInfo dev = _service != null ? _service.ResolveSelectedDevice(_devices) : null;
            var installedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (dev != null && dev.InstalledGames != null)
            {
                for (int i = 0; i < dev.InstalledGames.Count; i++)
                {
                    if (!string.IsNullOrEmpty(dev.InstalledGames[i].TitleId))
                    {
                        installedSet.Add(dev.InstalledGames[i].TitleId.Trim());
                    }
                }
            }

            string filter = (_txtLibraryFilter.Text ?? string.Empty).Trim();
            List<Game> uninstalled = _api.Database.Games
                .Where(g => Ps5Service.IsSupportedPsnConsoleGame(g)
                    && !installedSet.Contains(g.GameId.Trim())
                    && (string.IsNullOrEmpty(filter)
                        || (g.Name != null && g.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                        || g.GameId.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0))
                .OrderBy(g => g.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            int downloadableCount = 0;
            for (int i = 0; i < uninstalled.Count; i++)
            {
                if (_entitlements.ContainsKey(uninstalled[i].GameId.Trim())) downloadableCount++;
            }

            _txtLibraryCount.Text = string.Format("未安装：{0} 款 · 可推送下载授权：{1} 款", uninstalled.Count, downloadableCount);

            int maxRender = Math.Min(150, uninstalled.Count);
            for (int i = 0; i < maxRender; i++)
            {
                Game g = uninstalled[i];
                string tid = g.GameId.Trim();
                Ps5EntitlementEntry ent;
                bool hasEnt = _entitlements.TryGetValue(tid, out ent);

                var row = new DockPanel();
                Button btnDl = ToolkitUi.CreateButton(hasEnt ? "推送下载" : "尝试下载", hasEnt ? ToolkitButtonTone.Primary : ToolkitButtonTone.Default, true);
                Game capturedGame = g;
                Ps5EntitlementEntry capturedEnt = ent;
                btnDl.Click += delegate { TriggerRemoteDownloadFromList(capturedGame, capturedEnt); };
                DockPanel.SetDock(btnDl, Dock.Right);
                row.Children.Add(btnDl);

                var left = new StackPanel { Margin = new Thickness(0, 0, 10, 0) };
                var titleTb = ToolkitUi.CreateLabel(g.Name ?? tid, false);
                titleTb.TextTrimming = TextTrimming.CharacterEllipsis;
                left.Children.Add(titleTb);

                string sub = tid + (hasEnt ? (" · " + ent.Platform + " · " + ent.EntitlementId) : " · 未在缓存授权命中（可刷新授权）");
                var subTb = ToolkitUi.CreateLabel(sub, true);
                subTb.FontSize = 11;
                if (!hasEnt) ToolkitUi.BindToneForeground(subTb, ToolkitPillTone.Warning);
                subTb.TextTrimming = TextTrimming.CharacterEllipsis;
                left.Children.Add(subTb);
                row.Children.Add(left);

                _uninstalledListPanel.Children.Add(ToolkitUi.CreateRow(row));
            }

            if (uninstalled.Count > maxRender)
            {
                _uninstalledListPanel.Children.Add(ToolkitUi.CreateMutedHint("仅展示前 " + maxRender + " 款，请输入关键词筛选定位其他游戏。"));
            }
        }

        private void TriggerRemoteDownloadFromList(Game game, Ps5EntitlementEntry knownEnt)
        {
            if (game == null || _service == null) return;
            Ps5DeviceInfo dev = _service.ResolveSelectedDevice(_devices);
            if (dev == null)
            {
                SetFeedback("请先刷新并选择目标 PS5 主机。");
                return;
            }

            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult confirm = _api.Dialogs.ShowMessage(
                    "确定向 " + dev.DeviceName + " 推送远程下载《" + game.Name + "》(" + game.GameId + ") 吗？",
                    "Playnite Toolkit — PS5 远程下载确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
            }

            SetFeedback("正在向 " + dev.DeviceName + " 调度远程下载：《" + game.Name + "》...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    Ps5EntitlementEntry ent = knownEnt ?? await _service.CloudClient.FindEntitlementByTitleIdAsync(game.GameId.Trim(), ct).ConfigureAwait(false);
                    if (ent == null || string.IsNullOrEmpty(ent.EntitlementId))
                    {
                        SetFeedbackOnUi("未找到《" + game.Name + "》的数字版下载授权，无法推送远程下载。");
                        return;
                    }
                    string plat = Ps5Service.InferPlatformForGame(game, ent);
                    Ps5ScheduleResult res = await _service.CloudClient.ScheduleRemoteDownloadAsync(dev.Duid, ent.EntitlementId, plat, ct).ConfigureAwait(false);
                    SetFeedbackOnUi(res.Success
                        ? ("成功：" + res.Message + "（《" + game.Name + "》）")
                        : ("失败：" + res.Message));
                    if (res.Success)
                    {
                        await RefreshRemoteQueueInternalAsync(ct).ConfigureAwait(false);
                    }
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("远程下载异常：" + ex.Message);
                }
            });
        }

        private void RefreshAllAsync(bool forceEntitlementRefresh)
        {
            if (_service == null) return;
            SetFeedback("正在连接 PSN 云端与局域网主机...");
            CancellationToken ct = _viewCts.Token;

            Task.Run(async delegate
            {
                try
                {
                    Task<List<Ps5DeviceInfo>> devTask = _service.RefreshDevicesAsync(ct);
                    Task<Ps5LanHostInfo> lanTask = _service.RefreshLanStatusAsync(ct);
                    Task<Dictionary<string, Ps5EntitlementEntry>> entTask = _service.CloudClient.GetEntitlementMapAsync(forceEntitlementRefresh, ct);

                    await Task.WhenAll(devTask, lanTask, entTask).ConfigureAwait(false);
                    _entitlements = entTask.Result ?? new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);

                    await RefreshRemoteQueueInternalAsync(ct).ConfigureAwait(false);

                    RunOnUi(delegate
                    {
                        RenderCachedState();
                        SetFeedback("刷新完成（数字授权：" + _entitlements.Count + " 款 · 认证：" + _service.AuthProvider.LastAuthSource + "）。");
                    });
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("刷新失败：" + ex.Message);
                }
            });
        }

        private void RefreshRemoteQueueAsync()
        {
            if (_service == null) return;
            SetFeedback("正在刷新远程下载队列...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    await RefreshRemoteQueueInternalAsync(ct).ConfigureAwait(false);
                    SetFeedbackOnUi("下载队列已刷新（共 " + _remoteQueue.Count + " 条）。");
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("刷新下载队列失败：" + ex.Message);
                }
            });
        }

        private async Task RefreshRemoteQueueInternalAsync(CancellationToken ct)
        {
            List<Ps5DeviceInfo> devs = _service.GetCachedDevicesSnapshot();
            Ps5DeviceInfo dev = _service.ResolveSelectedDevice(devs);
            if (dev == null) return;

            string plat = string.IsNullOrWhiteSpace(dev.DevicePlatform) ? "PS5" : dev.DevicePlatform;
            List<Ps5DownloadItem> list = await _service.CloudClient.GetRemoteDownloadListAsync(dev.Duid, plat, ct).ConfigureAwait(false);
            _remoteQueue = list ?? new List<Ps5DownloadItem>();
            RunOnUi(RenderRemoteQueue);
        }

        private void RefreshEntitlementsAsync(bool force)
        {
            if (_service == null) return;
            SetFeedback("正在从 PSN 拉取数字授权列表...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    _entitlements = await _service.CloudClient.GetEntitlementMapAsync(force, ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        RenderUninstalledList();
                        SetFeedback("授权列表已更新（" + _entitlements.Count + " 款）。");
                    });
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("拉取授权失败：" + ex.Message);
                }
            });
        }

        private void RunSyncToPlayniteAsync()
        {
            if (_service == null) return;
            SetFeedback("正在同步 PS5 SSD 已安装列表到 Playnite...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                Ps5SyncResult res = await _service.SyncInstalledGamesAsync(ct).ConfigureAwait(false);
                RunOnUi(delegate
                {
                    RenderCachedState();
                    if (res.Success)
                    {
                        SetFeedback(string.Format(
                            "同步完成：{0} 已安装 {1} 款（{2}），匹配 {3} 款（新增 {4}，移除 {5}，更新体积 {6}）。",
                            res.DeviceName, res.DeviceInstalledTotal, Ps5FormatHelper.FormatBytes(res.DeviceInstalledBytes),
                            res.MatchedPlayniteInstalled, res.NewlyMarkedInstalled, res.NewlyMarkedUninstalled, res.UpdatedSizeCount));
                    }
                    else
                    {
                        SetFeedback("同步失败：" + res.ErrorMessage);
                    }
                });
            });
        }

        private void RunWakeConsoleAsync()
        {
            if (_service == null) return;
            SetFeedback("正在唤醒 PS5...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    string msg = await _service.WakeConsoleSmartAsync(20, ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        RenderLanPill(_service.GetCachedLanHost());
                        SetFeedback(msg);
                    });
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("唤醒失败：" + ex.Message);
                }
            });
        }

        private void RunPutToRestModeAsync()
        {
            if (_service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    "确定通过 PSN 云端让 " + _service.GetSelectedDeviceDisplayName() + " 进入待机休眠（Rest Mode）吗？",
                    "Playnite Toolkit — PS5 待机休眠确认",
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }

            SetFeedback("正在发送云端待机休眠指令...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                try
                {
                    string msg = await _service.PutConsoleToRestModeAsync(ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        RenderLanPill(_service.GetCachedLanHost());
                        SetFeedback(msg);
                    });
                }
                catch (Exception ex)
                {
                    SetFeedbackOnUi("待机休眠失败：" + ex.Message);
                }
            });
        }

        private void ScanLanAndFillIpAsync()
        {
            if (_service == null) return;
            SetFeedback("正在扫描局域网 PS5 (UDP 9302)...");
            CancellationToken ct = _viewCts.Token;
            Task.Run(async delegate
            {
                Ps5LanHostInfo host = await _service.RefreshLanStatusAsync(ct).ConfigureAwait(false);
                RunOnUi(delegate
                {
                    RenderLanPill(host);
                    if (host != null)
                    {
                        _txtLanIp.Text = host.IpAddress;
                        SetFeedback(string.Format("发现主机：{0} ({1}) · {2}", host.HostName, host.IpAddress, host.PowerStateText));
                    }
                    else
                    {
                        SetFeedback("未在局域网发现 PS5（请确认主机已开机或待机且与 PC 同网段）。");
                    }
                });
            });
        }

        private void LaunchRemotePlayClient()
        {
            if (_service == null) return;
            string exe = _service.ResolveEffectiveRemotePlayPath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
            {
                SetFeedback("未检测到 Chiaki-ng 或 PS Remote Play，请在「连接与串流」标签页指定路径。");
                return;
            }
            try
            {
                string args = (_plugin != null && _plugin.Settings != null ? _plugin.Settings.Ps5RemotePlayArgs : string.Empty) ?? string.Empty;
                string ip = (_plugin != null && _plugin.Settings != null ? _plugin.Settings.Ps5LanHostIp : string.Empty) ?? string.Empty;
                if (!string.IsNullOrEmpty(ip)) args = args.Replace("{ip}", ip);

                Process.Start(new ProcessStartInfo
                {
                    FileName = exe,
                    Arguments = args,
                    WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty,
                    UseShellExecute = true
                });
                SetFeedback("已启动串流客户端：" + Path.GetFileName(exe));
            }
            catch (Exception ex)
            {
                SetFeedback("启动串流客户端失败：" + ex.Message);
            }
        }

        private Dictionary<string, Game> BuildPlaynitePsnMap()
        {
            var map = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
            if (_api == null || _api.Database == null || _api.Database.Games == null) return map;
            foreach (Game g in _api.Database.Games)
            {
                if (Ps5Service.IsSupportedPsnConsoleGame(g))
                {
                    string key = g.GameId.Trim();
                    if (!map.ContainsKey(key)) map[key] = g;
                }
            }
            return map;
        }

        private void RunOnUi(Action action)
        {
            if (action == null) return;
            if (Dispatcher != null && !Dispatcher.CheckAccess())
            {
                Dispatcher.BeginInvoke(action);
            }
            else
            {
                action();
            }
        }

        private void SetFeedback(string msg)
        {
            if (_txtFeedback != null) _txtFeedback.Text = msg ?? string.Empty;
        }

        private void SetFeedbackOnUi(string msg)
        {
            RunOnUi(delegate { SetFeedback(msg); });
        }
    }
}
