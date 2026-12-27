using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class Ps5ManagerView : UserControl
    {
        public abstract class IconRowVmBase : INotifyPropertyChanged
        {
            private readonly Ps5ManagerView _owner;
            private readonly string _localIconPath;
            private readonly string _remoteMediaUrl;
            private BitmapImage _iconImage;
            private bool _requested;

            public event PropertyChangedEventHandler PropertyChanged;

            protected IconRowVmBase(Ps5ManagerView owner, string localIconPath, string remoteMediaUrl)
            {
                _owner = owner;
                _localIconPath = localIconPath;
                _remoteMediaUrl = remoteMediaUrl;
            }

            public BitmapImage IconImage
            {
                get
                {
                    if (!_requested)
                    {
                        _requested = true;
                        if (_owner != null)
                        {
                            _iconImage = _owner.ResolveGameIconAsync(_localIconPath, _remoteMediaUrl, delegate(BitmapImage loaded)
                            {
                                _iconImage = loaded;
                                OnPropertyChanged("IconImage");
                                OnPropertyChanged("PlaceholderVisibility");
                            });
                        }
                    }
                    return _iconImage;
                }
            }

            public Visibility PlaceholderVisibility
            {
                get { return IconImage == null ? Visibility.Visible : Visibility.Collapsed; }
            }

            private void OnPropertyChanged(string name)
            {
                PropertyChangedEventHandler h = PropertyChanged;
                if (h != null) h(this, new PropertyChangedEventArgs(name));
            }
        }

        public sealed class InstalledRowVm : IconRowVmBase
        {
            public InstalledRowVm(Ps5ManagerView owner, string localIconPath, string remoteMediaUrl)
                : base(owner, localIconPath, remoteMediaUrl) { }

            public string SearchBlob { get; set; }
            public string DriveKey { get; set; }
            public bool InLibrary { get; set; }
            public long SizeBytes { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string CompactMeta { get; set; }
            public Visibility CompactMetaVisibility { get; set; }
            public string SizeText { get; set; }
            public string LaunchText { get; set; }
            public string DeleteText { get; set; }
            public string LocateText { get; set; }
            public double IconSize { get; set; }
            public Thickness RowPadding { get; set; }
            public Visibility CloudVisibility { get; set; }
            public Visibility LocateVisibility { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
            public Brush AccentBrush { get; set; }
            public Brush DangerFg { get; set; }
            public Brush DangerBorder { get; set; }
            public ICommand LaunchCommand { get; set; }
            public ICommand DeleteCommand { get; set; }
            public ICommand LocateCommand { get; set; }
        }

        public sealed class QueueRowVm : IconRowVmBase
        {
            public QueueRowVm(Ps5ManagerView owner, string localIconPath, string remoteMediaUrl)
                : base(owner, localIconPath, remoteMediaUrl) { }

            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public string StatusText { get; set; }
            public Brush StatusFg { get; set; }
            public double IconSize { get; set; }
            public Thickness RowPadding { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public Brush TextMuted { get; set; }
        }

        public sealed class UninstalledRowVm : IconRowVmBase
        {
            public UninstalledRowVm(Ps5ManagerView owner, string localIconPath, string remoteMediaUrl)
                : base(owner, localIconPath, remoteMediaUrl) { }

            public string SearchBlob { get; set; }
            public bool HasEntitlement { get; set; }
            public string Title { get; set; }
            public string Subtitle { get; set; }
            public Visibility SubtitleVisibility { get; set; }
            public Brush SubtitleFg { get; set; }
            public string ActionText { get; set; }
            public FontWeight ActionWeight { get; set; }
            public Thickness ActionBorderThickness { get; set; }
            public Brush ActionBorderBrush { get; set; }
            public double IconSize { get; set; }
            public Thickness RowPadding { get; set; }
            public Brush RowBg { get; set; }
            public Brush BorderBrush { get; set; }
            public Brush TextPrimary { get; set; }
            public ICommand DownloadCommand { get; set; }
        }

        private static readonly HttpClient IconHttp = CreateIconHttpClient();
        private static readonly SemaphoreSlim RemoteIconGate = new SemaphoreSlim(4, 4);
        private static readonly ConcurrentDictionary<string, BitmapImage> LocalIconCache = new ConcurrentDictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, BitmapImage> RemoteIconCache = new ConcurrentDictionary<string, BitmapImage>(StringComparer.OrdinalIgnoreCase);

        private static DataTemplate _installedTemplate;
        private static DataTemplate _queueTemplate;
        private static DataTemplate _uninstalledTemplate;

        private readonly PlayniteToolkitPlugin _plugin;
        private readonly Ps5Service _service;
        private readonly IPlayniteAPI _api;

        private CancellationTokenSource _viewCts;
        private DateTime _lastAutoRefreshUtc = DateTime.MinValue;
        private bool _isRefreshing;
        private bool _suppressUiEvents;

        private ComboBox _cmbDevices;
        private TextBlock _txtSummary;
        private WrapPanel _storageDrivesPanel;
        private TextBlock _txtLanStatus;
        private TextBlock _txtFeedback;
        private TabControl _tabs;

        // Tab 0: Installed
        private ComboBox _cmbStorageFilter;
        private ComboBox _cmbInstalledSort;
        private CheckBox _chkOnlyInLibrary;
        private CheckBox _chkCompactInstalled;
        private TextBox _txtInstalledFilter;
        private ItemsControl _installedList;
        private Border _installedEmpty;
        private TextBlock _txtInstalledCount;

        // Tab 1: Downloads
        private StackPanel _activeDownloadsPanel;
        private ItemsControl _remoteQueueList;
        private Border _remoteQueueEmpty;

        // Tab 2: Uninstalled
        private CheckBox _chkDownloadableOnly;
        private CheckBox _chkCompactUninstalled;
        private TextBox _txtLibraryFilter;
        private ItemsControl _uninstalledList;
        private Border _uninstalledEmpty;
        private TextBlock _txtLibraryCount;

        // Tab 3: Config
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
        private readonly bool[] _tabDirty = new bool[] { true, true, true };
        private List<Ps5DeviceInfo> _devices = new List<Ps5DeviceInfo>();
        private List<Ps5DownloadItem> _remoteQueue = new List<Ps5DownloadItem>();
        private Dictionary<string, Ps5EntitlementEntry> _entitlements = new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);

        private Dictionary<string, Game> _cachedPlaynitePsnByTitleId = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        private List<Game> _cachedPsnGames = new List<Game>();
        private List<InstalledRowVm> _allInstalledRows = new List<InstalledRowVm>();
        private List<UninstalledRowVm> _allUninstalledRows = new List<UninstalledRowVm>();

        private DispatcherTimer _installedFilterTimer;
        private DispatcherTimer _libraryFilterTimer;

        private static HttpClient CreateIconHttpClient()
        {
            return new HttpClient { Timeout = TimeSpan.FromSeconds(8) };
        }

        public Ps5ManagerView(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;
            _service = plugin != null ? plugin.Ps5Service : null;
            _api = plugin != null ? plugin.PlayniteApi : null;

            Background = Brushes.Transparent;

            _installedFilterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(140) };
            _installedFilterTimer.Tick += delegate { _installedFilterTimer.Stop(); ApplyInstalledFilter(); };

            _libraryFilterTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _libraryFilterTimer.Tick += delegate { _libraryFilterTimer.Stop(); ApplyUninstalledFilter(); };

            BuildUi();

            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private bool IsCompactMode()
        {
            return _plugin != null && _plugin.Settings != null && _plugin.Settings.CompactManagerRows;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_viewCts != null) { try { _viewCts.Cancel(); _viewCts.Dispose(); } catch { } }
            _viewCts = new CancellationTokenSource();

            if (_service != null)
            {
                _service.StateChanged -= OnServiceStateChanged;
                _service.StateChanged += OnServiceStateChanged;
            }

            SyncDisplayControlsFromSettings();
            RebuildPlaynitePsnCache();
            LoadConfigFields();
            RenderHeaderAndActiveTab();

            bool isStale = _devices.Count == 0 || (DateTime.UtcNow - _lastAutoRefreshUtc).TotalSeconds > 45.0;
            if (isStale) RefreshAllAsync(false);
        }

        private void OnUnloaded(object sender, RoutedEventArgs e)
        {
            _installedFilterTimer.Stop();
            _libraryFilterTimer.Stop();
            if (_service != null) _service.StateChanged -= OnServiceStateChanged;
            if (_viewCts != null) { try { _viewCts.Cancel(); _viewCts.Dispose(); } catch { } _viewCts = null; }
        }

        private void OnServiceStateChanged(object sender, EventArgs e)
        {
            RunOnUi(delegate
            {
                RebuildPlaynitePsnCache();
                RenderHeaderAndActiveTab();
            });
        }

        private void SyncDisplayControlsFromSettings()
        {
            if (_plugin == null || _plugin.Settings == null) return;
            _suppressUiEvents = true;
            try
            {
                ToolkitSettings s = _plugin.Settings;
                _chkOnlyInLibrary.IsChecked = s.Ps5InstalledOnlyInLibrary;
                _chkDownloadableOnly.IsChecked = s.Ps5UninstalledDownloadableOnly;
                _chkCompactInstalled.IsChecked = s.CompactManagerRows;
                _chkCompactUninstalled.IsChecked = s.CompactManagerRows;

                string sortMode = string.IsNullOrWhiteSpace(s.Ps5InstalledSortMode) ? "Size" : s.Ps5InstalledSortMode;
                for (int i = 0; i < _cmbInstalledSort.Items.Count; i++)
                {
                    var item = _cmbInstalledSort.Items[i] as ComboBoxItem;
                    if (item != null && string.Equals(item.Tag as string, sortMode, StringComparison.OrdinalIgnoreCase))
                    {
                        _cmbInstalledSort.SelectedIndex = i;
                        break;
                    }
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void BuildUi()
        {
            EnsureTemplates();

            var root = new DockPanel { Margin = new Thickness(12, 10, 12, 8) };

            Border headerCard = BuildHeaderCard();
            DockPanel.SetDock(headerCard, Dock.Top);
            root.Children.Add(headerCard);

            var footer = new Border
            {
                BorderBrush = ToolkitUi.GetDividerBrush(),
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(2, 5, 2, 0),
                Margin = new Thickness(0, 6, 0, 0)
            };
            _txtFeedback = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Common_Ready", "Ready"), true);
            _txtFeedback.FontSize = 11.5;
            _txtFeedback.TextTrimming = TextTrimming.CharacterEllipsis;
            footer.Child = _txtFeedback;
            DockPanel.SetDock(footer, Dock.Bottom);
            root.Children.Add(footer);

            _tabs = ToolkitUi.CreateTabControl();
            _tabs.SelectionChanged += delegate(object s, SelectionChangedEventArgs args)
            {
                if (!ReferenceEquals(args.OriginalSource, _tabs)) return;
                RenderActiveTabIfDirty();
            };

            _tabs.Items.Add(new TabItem { Header = Loc.Get("LOCPlayniteToolkit_Ps5_TabInstalled", "Installed"), Content = BuildInstalledTab() });
            _tabs.Items.Add(new TabItem { Header = Loc.Get("LOCPlayniteToolkit_Ps5_TabQueue", "Download Queue"), Content = BuildDownloadsTab() });
            _tabs.Items.Add(new TabItem { Header = Loc.Get("LOCPlayniteToolkit_Ps5_TabUninstalled", "Library (Not Installed)"), Content = BuildUninstalledTab() });
            _tabs.Items.Add(new TabItem { Header = Loc.Get("LOCPlayniteToolkit_Ps5_TabConfig", "Connection"), Content = BuildConfigTab() });

            root.Children.Add(_tabs);
            Content = root;
        }

        private static void EnsureTemplates()
        {
            if (_installedTemplate == null)
            {
                const string instXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='{Binding RowPadding}' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' VerticalAlignment='Center'>" +
                    "        <TextBlock Text='{Binding CompactMeta}' Foreground='{Binding TextMuted}' FontSize='11.5' VerticalAlignment='Center' Margin='0,0,10,0' Visibility='{Binding CompactMetaVisibility}'/>" +
                    "        <TextBlock Text='{Binding SizeText}' Foreground='{Binding TextPrimary}' FontWeight='SemiBold' FontSize='12' VerticalAlignment='Center' MinWidth='66' TextAlignment='Right' Margin='0,0,10,0'/>" +
                    "        <Button Content='{Binding LaunchText}' Command='{Binding LaunchCommand}' Visibility='{Binding CloudVisibility}' FontWeight='SemiBold' BorderThickness='1' BorderBrush='{Binding AccentBrush}' Padding='8,2' FontSize='11.5' Margin='0,0,5,0' Cursor='Hand'/>" +
                    "        <Button Content='{Binding DeleteText}' Command='{Binding DeleteCommand}' Visibility='{Binding CloudVisibility}' Foreground='{Binding DangerFg}' BorderBrush='{Binding DangerBorder}' BorderThickness='1' Padding='8,2' FontSize='11.5' Margin='0,0,5,0' Cursor='Hand'/>" +
                    "        <Button Content='{Binding LocateText}' Command='{Binding LocateCommand}' Visibility='{Binding LocateVisibility}' Padding='8,2' FontSize='11.5' Cursor='Hand'/>" +
                    "      </StackPanel>" +
                    "      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,12,0'>" +
                    "        <Border Width='{Binding IconSize}' Height='{Binding IconSize}' CornerRadius='4' Background='{Binding BorderBrush}' ClipToBounds='True' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                    "          <Grid>" +
                    "            <TextBlock Text='PS' Foreground='{Binding TextMuted}' FontSize='9.5' FontWeight='SemiBold' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='{Binding PlaceholderVisibility}'/>" +
                    "            <Image Source='{Binding IconImage}' Stretch='UniformToFill' RenderOptions.BitmapScalingMode='Fant'/>" +
                    "          </Grid>" +
                    "        </Border>" +
                    "        <StackPanel VerticalAlignment='Center'>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='12.5' FontWeight='Medium' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding Subtitle}' Foreground='{Binding TextMuted}' FontSize='11' TextTrimming='CharacterEllipsis' Visibility='{Binding SubtitleVisibility}'/>" +
                    "        </StackPanel>" +
                    "      </StackPanel>" +
                    "    </DockPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _installedTemplate = (DataTemplate)XamlReader.Parse(instXaml);
            }

            if (_queueTemplate == null)
            {
                const string qXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='{Binding RowPadding}' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <TextBlock DockPanel.Dock='Right' Text='{Binding StatusText}' Foreground='{Binding StatusFg}' FontSize='11.5' FontWeight='Medium' VerticalAlignment='Center' Margin='10,0,2,0'/>" +
                    "      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "        <Border Width='{Binding IconSize}' Height='{Binding IconSize}' CornerRadius='4' Background='{Binding BorderBrush}' ClipToBounds='True' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                    "          <Grid>" +
                    "            <TextBlock Text='PS' Foreground='{Binding TextMuted}' FontSize='9.5' FontWeight='SemiBold' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='{Binding PlaceholderVisibility}'/>" +
                    "            <Image Source='{Binding IconImage}' Stretch='UniformToFill' RenderOptions.BitmapScalingMode='Fant'/>" +
                    "          </Grid>" +
                    "        </Border>" +
                    "        <StackPanel VerticalAlignment='Center'>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='12.5' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding Subtitle}' Foreground='{Binding TextMuted}' FontSize='11' TextTrimming='CharacterEllipsis' Visibility='{Binding SubtitleVisibility}'/>" +
                    "        </StackPanel>" +
                    "      </StackPanel>" +
                    "    </DockPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _queueTemplate = (DataTemplate)XamlReader.Parse(qXaml);
            }

            if (_uninstalledTemplate == null)
            {
                const string unXaml =
                    "<DataTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'>" +
                    "  <Border Background='{Binding RowBg}' BorderBrush='{Binding BorderBrush}' BorderThickness='1' CornerRadius='4' Padding='{Binding RowPadding}' Margin='0,0,6,4'>" +
                    "    <DockPanel LastChildFill='True'>" +
                    "      <Button DockPanel.Dock='Right' Content='{Binding ActionText}' Command='{Binding DownloadCommand}' FontWeight='{Binding ActionWeight}' BorderThickness='{Binding ActionBorderThickness}' BorderBrush='{Binding ActionBorderBrush}' Padding='8,2' FontSize='11.5' Cursor='Hand'/>" +
                    "      <StackPanel Orientation='Horizontal' VerticalAlignment='Center' Margin='0,0,10,0'>" +
                    "        <Border Width='{Binding IconSize}' Height='{Binding IconSize}' CornerRadius='4' Background='{Binding BorderBrush}' ClipToBounds='True' Margin='0,0,10,0' VerticalAlignment='Center'>" +
                    "          <Grid>" +
                    "            <TextBlock Text='PS' Foreground='{Binding SubtitleFg}' FontSize='9.5' FontWeight='SemiBold' HorizontalAlignment='Center' VerticalAlignment='Center' Visibility='{Binding PlaceholderVisibility}'/>" +
                    "            <Image Source='{Binding IconImage}' Stretch='UniformToFill' RenderOptions.BitmapScalingMode='Fant'/>" +
                    "          </Grid>" +
                    "        </Border>" +
                    "        <StackPanel VerticalAlignment='Center'>" +
                    "          <TextBlock Text='{Binding Title}' Foreground='{Binding TextPrimary}' FontSize='12.5' TextTrimming='CharacterEllipsis'/>" +
                    "          <TextBlock Text='{Binding Subtitle}' Foreground='{Binding SubtitleFg}' FontSize='11' TextTrimming='CharacterEllipsis' Visibility='{Binding SubtitleVisibility}'/>" +
                    "        </StackPanel>" +
                    "      </StackPanel>" +
                    "    </DockPanel>" +
                    "  </Border>" +
                    "</DataTemplate>";
                _uninstalledTemplate = (DataTemplate)XamlReader.Parse(unXaml);
            }
        }

        private Border BuildHeaderCard()
        {
            var stack = new StackPanel();
            var topBar = new DockPanel { LastChildFill = true };

            _txtLanStatus = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Ps5_LanDetecting", "LAN probing..."), true);
            _txtLanStatus.FontSize = 11.5;
            _txtLanStatus.Margin = new Thickness(10, 0, 0, 2);
            DockPanel.SetDock(_txtLanStatus, Dock.Right);
            topBar.Children.Add(_txtLanStatus);

            var leftBar = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
            _cmbDevices = new ComboBox { Width = 190, Margin = new Thickness(0, 0, 8, 2), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            _cmbDevices.SelectionChanged += OnSelectedDeviceChanged;
            leftBar.Children.Add(_cmbDevices);

            AddToolbarButton(leftBar, Loc.Get("LOCPlayniteToolkit_Common_Refresh", "Refresh"), ToolkitButtonTone.Primary, delegate { RefreshAllAsync(true); });
            AddToolbarButton(leftBar, Loc.Get("LOCPlayniteToolkit_Ps5_BtnSync", "Sync"), ToolkitButtonTone.Default, delegate { RunSyncToPlayniteAsync(); });
            AddToolbarButton(leftBar, Loc.Get("LOCPlayniteToolkit_Ps5_BtnWake", "Wake"), ToolkitButtonTone.Default, delegate { RunWakeConsoleAsync(); });
            AddToolbarButton(leftBar, Loc.Get("LOCPlayniteToolkit_Ps5_BtnRest", "Rest"), ToolkitButtonTone.Default, delegate { RunPutToRestModeAsync(); });
            AddToolbarButton(leftBar, Loc.Get("LOCPlayniteToolkit_Ps5_BtnStream", "Stream"), ToolkitButtonTone.Default, delegate { LaunchRemotePlayClient(); });

            _txtSummary = ToolkitUi.CreateLabel(string.Empty, true);
            _txtSummary.FontSize = 11.5;
            _txtSummary.Margin = new Thickness(6, 0, 0, 2);
            leftBar.Children.Add(_txtSummary);

            topBar.Children.Add(leftBar);
            stack.Children.Add(topBar);

            _storageDrivesPanel = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };
            stack.Children.Add(_storageDrivesPanel);

            return ToolkitUi.CreateCard(stack, new Thickness(10, 8, 10, 7), new Thickness(0, 0, 0, 6));
        }

        private static void AddToolbarButton(Panel parent, string text, ToolkitButtonTone tone, RoutedEventHandler onClick)
        {
            Button btn = ToolkitUi.CreateButton(text, tone, true);
            btn.Margin = new Thickness(0, 0, 5, 2);
            btn.Click += onClick;
            parent.Children.Add(btn);
        }

        private UIElement BuildInstalledTab()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 6, 2, 2) };

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _txtInstalledCount = ToolkitUi.CreateLabel("--", true);
            _txtInstalledCount.FontSize = 11.5;
            DockPanel.SetDock(_txtInstalledCount, Dock.Left);

            var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            _cmbStorageFilter = new ComboBox { Width = 112, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_FilterAllStorage", "All Storage"), Tag = "all" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_StorageEmbedded", "Console SSD"), Tag = "embedded" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_StorageM2", "M.2 SSD"), Tag = "m2Extended" });
            _cmbStorageFilter.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_StorageUsb", "USB Storage"), Tag = "mounted" });
            _cmbStorageFilter.SelectedIndex = 0;
            _cmbStorageFilter.SelectionChanged += delegate { ApplyInstalledFilter(); };
            controls.Children.Add(_cmbStorageFilter);

            _cmbInstalledSort = new ComboBox { Width = 96, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _cmbInstalledSort.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_SortBySize", "By Size"), Tag = "Size" });
            _cmbInstalledSort.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_SortByName", "By Name"), Tag = "Name" });
            _cmbInstalledSort.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_SortByDrive", "By Drive"), Tag = "Drive" });
            _cmbInstalledSort.SelectedIndex = 0;
            _cmbInstalledSort.SelectionChanged += delegate
            {
                if (_suppressUiEvents) return;
                var sel = _cmbInstalledSort.SelectedItem as ComboBoxItem;
                if (sel != null && sel.Tag is string && _plugin != null && _plugin.Settings != null)
                {
                    _plugin.Settings.Ps5InstalledSortMode = (string)sel.Tag;
                    _plugin.PersistSettingsWithoutReapply();
                }
                ApplyInstalledFilter();
            };
            controls.Children.Add(_cmbInstalledSort);

            _chkOnlyInLibrary = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Ps5_OnlyInLibrary", "In Library"),
                Loc.Get("LOCPlayniteToolkit_Ps5_OnlyInLibraryTip", "Hide media apps and titles not in your Playnite library."));
            _chkOnlyInLibrary.Margin = new Thickness(0, 0, 10, 0);
            _chkOnlyInLibrary.Checked += OnInstalledFilterToggleChanged;
            _chkOnlyInLibrary.Unchecked += OnInstalledFilterToggleChanged;
            controls.Children.Add(_chkOnlyInLibrary);

            _chkCompactInstalled = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Common_Compact", "Compact"),
                Loc.Get("LOCPlayniteToolkit_Ps5_CompactTip", "Toggle compact single-line rows."));
            _chkCompactInstalled.Margin = new Thickness(0, 0, 10, 0);
            _chkCompactInstalled.Checked += OnCompactToggleChanged;
            _chkCompactInstalled.Unchecked += OnCompactToggleChanged;
            controls.Children.Add(_chkCompactInstalled);

            Grid searchGrid = ToolkitUi.CreateSearchInput(Loc.Get("LOCPlayniteToolkit_Ps5_FilterPlaceholder", "Filter..."), 170, out _txtInstalledFilter);
            _txtInstalledFilter.TextChanged += delegate { _installedFilterTimer.Stop(); _installedFilterTimer.Start(); };
            controls.Children.Add(searchGrid);

            DockPanel.SetDock(controls, Dock.Right);
            bar.Children.Add(controls);
            bar.Children.Add(_txtInstalledCount);
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);

            var listGrid = new Grid();
            _installedList = ToolkitUi.CreateVirtualizedList(_installedTemplate);
            _installedEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Ps5_EmptyInstalled", "No installed games found. Click Refresh above."));
            _installedEmpty.VerticalAlignment = VerticalAlignment.Top;
            _installedEmpty.Visibility = Visibility.Collapsed;
            listGrid.Children.Add(_installedList);
            listGrid.Children.Add(_installedEmpty);
            dock.Children.Add(listGrid);
            return dock;
        }

        private UIElement BuildDownloadsTab()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 6, 2, 2) };

            var topStack = new StackPanel();
            _activeDownloadsPanel = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            topStack.Children.Add(_activeDownloadsPanel);

            var queueHeader = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            Button btnRefreshQ = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_BtnRefreshQueue", "Refresh Queue"), ToolkitButtonTone.Default, true);
            btnRefreshQ.Click += delegate { RefreshRemoteQueueAsync(); };
            DockPanel.SetDock(btnRefreshQ, Dock.Right);
            queueHeader.Children.Add(btnRefreshQ);
            queueHeader.Children.Add(ToolkitUi.CreateSectionHeading(Loc.Get("LOCPlayniteToolkit_Ps5_SecRemoteQueue", "Remote Download History"), null));
            topStack.Children.Add(queueHeader);

            DockPanel.SetDock(topStack, Dock.Top);
            dock.Children.Add(topStack);

            var qGrid = new Grid();
            _remoteQueueList = ToolkitUi.CreateVirtualizedList(_queueTemplate);
            _remoteQueueEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Ps5_EmptyQueue", "No remote download records."));
            _remoteQueueEmpty.VerticalAlignment = VerticalAlignment.Top;
            _remoteQueueEmpty.Visibility = Visibility.Collapsed;
            qGrid.Children.Add(_remoteQueueList);
            qGrid.Children.Add(_remoteQueueEmpty);
            dock.Children.Add(qGrid);

            return dock;
        }

        private UIElement BuildUninstalledTab()
        {
            var dock = new DockPanel { Margin = new Thickness(2, 6, 2, 2) };

            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            _txtLibraryCount = ToolkitUi.CreateLabel("--", true);
            _txtLibraryCount.FontSize = 11.5;
            DockPanel.SetDock(_txtLibraryCount, Dock.Left);

            var controls = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };

            _chkDownloadableOnly = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Ps5_DownloadableOnly", "Downloadable"),
                Loc.Get("LOCPlayniteToolkit_Ps5_DownloadableOnlyTip", "Show only titles with a matched PSN digital download entitlement."));
            _chkDownloadableOnly.Margin = new Thickness(0, 0, 10, 0);
            _chkDownloadableOnly.Checked += OnUninstalledFilterToggleChanged;
            _chkDownloadableOnly.Unchecked += OnUninstalledFilterToggleChanged;
            controls.Children.Add(_chkDownloadableOnly);

            _chkCompactUninstalled = ToolkitUi.CreateCheckBox(
                Loc.Get("LOCPlayniteToolkit_Common_Compact", "Compact"),
                Loc.Get("LOCPlayniteToolkit_Ps5_CompactTip", "Toggle compact single-line rows."));
            _chkCompactUninstalled.Margin = new Thickness(0, 0, 10, 0);
            _chkCompactUninstalled.Checked += OnCompactToggleChanged;
            _chkCompactUninstalled.Unchecked += OnCompactToggleChanged;
            controls.Children.Add(_chkCompactUninstalled);

            Grid searchGrid = ToolkitUi.CreateSearchInput(Loc.Get("LOCPlayniteToolkit_Common_SearchPlaceholder", "Search..."), 180, out _txtLibraryFilter);
            searchGrid.Margin = new Thickness(0, 0, 6, 0);
            _txtLibraryFilter.TextChanged += delegate { _libraryFilterTimer.Stop(); _libraryFilterTimer.Start(); };
            controls.Children.Add(searchGrid);

            Button btnReloadEnt = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_BtnRefreshEnt", "Refresh Entitlements"), ToolkitButtonTone.Default, true);
            btnReloadEnt.Click += delegate { RefreshEntitlementsAsync(true); };
            controls.Children.Add(btnReloadEnt);

            DockPanel.SetDock(controls, Dock.Right);
            bar.Children.Add(controls);
            bar.Children.Add(_txtLibraryCount);
            DockPanel.SetDock(bar, Dock.Top);
            dock.Children.Add(bar);

            var listGrid = new Grid();
            _uninstalledList = ToolkitUi.CreateVirtualizedList(_uninstalledTemplate);
            _uninstalledEmpty = ToolkitUi.CreateEmptyState(Loc.Get("LOCPlayniteToolkit_Ps5_EmptyUninstalled", "No uninstalled library games."));
            _uninstalledEmpty.VerticalAlignment = VerticalAlignment.Top;
            _uninstalledEmpty.Visibility = Visibility.Collapsed;
            listGrid.Children.Add(_uninstalledList);
            listGrid.Children.Add(_uninstalledEmpty);
            dock.Children.Add(listGrid);
            return dock;
        }

        private UIElement BuildConfigTab()
        {
            const double inputWidth = 310;
            var stack = new StackPanel { Margin = new Thickness(2, 8, 8, 8) };

            var lanBody = new StackPanel();
            lanBody.Children.Add(ToolkitUi.CreateSectionHeading(Loc.Get("LOCPlayniteToolkit_Ps5_CfgSecLan", "LAN Wake Fallback (UDP 9302)"), null));
            var lanForm = CreateTwoColumnForm();
            var ipControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            _txtLanIp = new TextBox { Width = 210, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            ipControls.Children.Add(_txtLanIp);
            Button btnScanLan = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnScanLan", "Scan LAN"), ToolkitButtonTone.Default, true);
            btnScanLan.Click += delegate { ScanLanAndFillIpAsync(); };
            ipControls.Children.Add(btnScanLan);
            AddFormRow(lanForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgHostIp", "Console IP:"), ipControls);

            var credControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            _pwdLanCred = new PasswordBox
            {
                Width = 210,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Loc.Get("LOCPlayniteToolkit_Ps5_CfgWakeCredTip", "Encrypted with DPAPI. Leave blank to keep existing value.")
            };
            credControls.Children.Add(_pwdLanCred);
            _txtLanCredStatus = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Ps5_CfgCredNotSet", "Not configured"), true);
            _txtLanCredStatus.FontSize = 11.5;
            credControls.Children.Add(_txtLanCredStatus);
            AddFormRow(lanForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgWakeCred", "Wake Credential:"), credControls);
            lanBody.Children.Add(lanForm);
            stack.Children.Add(ToolkitUi.CreateCard(lanBody));

            var rpBody = new StackPanel();
            rpBody.Children.Add(ToolkitUi.CreateSectionHeading(Loc.Get("LOCPlayniteToolkit_Ps5_CfgSecPlayStream", "Play Action & Streaming"), null));
            var rpForm = CreateTwoColumnForm();
            _cmbPlayMode = new ComboBox { Width = inputWidth, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Settings_PlayModeAsk", "Ask every time (Console / Stream / Wake)"), Tag = "Ask" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Settings_PlayModeCloudLaunch", "Launch directly on PS5 (Play on Console)"), Tag = "CloudLaunch" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Ps5_CfgPlayModeRemotePlayShort", "Launch streaming client (tracks playtime)"), Tag = "RemotePlay" });
            _cmbPlayMode.Items.Add(new ComboBoxItem { Content = Loc.Get("LOCPlayniteToolkit_Settings_PlayModeWakeLan", "Wake console only"), Tag = "WakeLan" });
            AddFormRow(rpForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgPlayAction", "Play action:"), _cmbPlayMode);

            var exeControls = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
            _txtRemotePlayExe = new TextBox { Width = inputWidth, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center };
            exeControls.Children.Add(_txtRemotePlayExe);
            Button btnDetect = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnDetect", "Detect"), ToolkitButtonTone.Default, true);
            btnDetect.Margin = new Thickness(0, 0, 5, 0);
            btnDetect.Click += delegate
            {
                string detected = Ps5LanClient.AutoDetectRemotePlayExecutable();
                if (!string.IsNullOrEmpty(detected)) { _txtRemotePlayExe.Text = detected; SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbDetected", "Detected: {0}", detected)); }
                else SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbDetectNone", "Chiaki-ng or PS Remote Play not detected."));
            };
            exeControls.Children.Add(btnDetect);
            Button btnBrowse = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnBrowse", "Browse..."), ToolkitButtonTone.Default, true);
            btnBrowse.Click += delegate
            {
                var dlg = new OpenFileDialog { Filter = Loc.Get("LOCPlayniteToolkit_Ps5_CfgExeFilter", "Executables (*.exe)|*.exe|All Files (*.*)|*.*") };
                if (dlg.ShowDialog() == true) _txtRemotePlayExe.Text = dlg.FileName;
            };
            exeControls.Children.Add(btnBrowse);
            AddFormRow(rpForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgStreamApp", "Stream client:"), exeControls);

            _txtRemotePlayArgs = new TextBox
            {
                Width = inputWidth,
                Padding = new Thickness(6, 3, 6, 3),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Loc.Get("LOCPlayniteToolkit_Ps5_CfgArgsTip", "Supports {ip} placeholder.")
            };
            AddFormRow(rpForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgArgs", "Arguments:"), _txtRemotePlayArgs);
            rpBody.Children.Add(rpForm);

            _chkWakeBeforeRp = ToolkitUi.CreateCheckBox(Loc.Get("LOCPlayniteToolkit_Ps5_CfgWakeBeforeRp", "Auto-wake console before streaming"), null);
            _chkWakeBeforeRp.Margin = new Thickness(124, 2, 0, 0);
            rpBody.Children.Add(_chkWakeBeforeRp);
            stack.Children.Add(ToolkitUi.CreateCard(rpBody));

            var authBody = new StackPanel();
            authBody.Children.Add(ToolkitUi.CreateSectionHeading(Loc.Get("LOCPlayniteToolkit_Ps5_CfgSecAuth", "PSN Authentication"), null));
            var authForm = CreateTwoColumnForm();
            var npssoControls = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Left };
            _pwdNpsso = new PasswordBox
            {
                Width = 210,
                Padding = new Thickness(6, 3, 6, 3),
                Margin = new Thickness(0, 0, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalContentAlignment = VerticalAlignment.Center,
                ToolTip = Loc.Get("LOCPlayniteToolkit_Ps5_CfgManualNpssoTip", "Reuses official PlayStation plugin session by default. Leave blank unless needed.")
            };
            npssoControls.Children.Add(_pwdNpsso);
            _txtNpssoStatus = ToolkitUi.CreateLabel(Loc.Get("LOCPlayniteToolkit_Ps5_CfgAuthOfficial", "Official plugin session"), true);
            _txtNpssoStatus.FontSize = 11.5;
            npssoControls.Children.Add(_txtNpssoStatus);
            AddFormRow(authForm, Loc.Get("LOCPlayniteToolkit_Ps5_CfgManualNpsso", "Manual NPSSO:"), npssoControls);
            authBody.Children.Add(authForm);
            stack.Children.Add(ToolkitUi.CreateCard(authBody));

            var btnRow = new WrapPanel { Margin = new Thickness(0, 2, 0, 0) };
            Button btnSaveCfg = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnSave", "Save Config"), ToolkitButtonTone.Primary, false);
            btnSaveCfg.Margin = new Thickness(0, 0, 6, 4);
            btnSaveCfg.Click += delegate { SaveConfigFields(); };
            btnRow.Children.Add(btnSaveCfg);

            Button btnClearCred = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnClearCred", "Clear Wake Credential"), ToolkitButtonTone.Default, false);
            btnClearCred.Margin = new Thickness(0, 0, 6, 4);
            btnClearCred.Click += delegate
            {
                if (_service != null)
                {
                    _service.SecretStore.SetLanUserCredential(string.Empty);
                    _pwdLanCred.Password = string.Empty;
                    LoadConfigFields();
                    SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbCredCleared", "Wake credential cleared."));
                }
            };
            btnRow.Children.Add(btnClearCred);

            Button btnClearNpsso = ToolkitUi.CreateButton(Loc.Get("LOCPlayniteToolkit_Ps5_CfgBtnRestoreAuth", "Use Official Session"), ToolkitButtonTone.Default, false);
            btnClearNpsso.Margin = new Thickness(0, 0, 6, 4);
            btnClearNpsso.Click += delegate
            {
                if (_service != null)
                {
                    _service.SecretStore.SetManualNpsso(string.Empty);
                    _service.AuthProvider.InvalidateToken();
                    _pwdNpsso.Password = string.Empty;
                    LoadConfigFields();
                    SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbAuthRestored", "Restored official PlayStation plugin session."));
                }
            };
            btnRow.Children.Add(btnClearNpsso);
            stack.Children.Add(btnRow);

            return new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = stack };
        }

        private void OnInstalledFilterToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (_plugin != null && _plugin.Settings != null)
            {
                _plugin.Settings.Ps5InstalledOnlyInLibrary = _chkOnlyInLibrary.IsChecked == true;
                _plugin.PersistSettingsWithoutReapply();
            }
            ApplyInstalledFilter();
        }

        private void OnUninstalledFilterToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            if (_plugin != null && _plugin.Settings != null)
            {
                _plugin.Settings.Ps5UninstalledDownloadableOnly = _chkDownloadableOnly.IsChecked == true;
                _plugin.PersistSettingsWithoutReapply();
            }
            ApplyUninstalledFilter();
        }

        private void OnCompactToggleChanged(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;
            var src = sender as CheckBox;
            bool compact = src != null && src.IsChecked == true;
            _suppressUiEvents = true;
            try
            {
                if (_chkCompactInstalled != null) _chkCompactInstalled.IsChecked = compact;
                if (_chkCompactUninstalled != null) _chkCompactUninstalled.IsChecked = compact;
            }
            finally { _suppressUiEvents = false; }

            if (_plugin != null && _plugin.Settings != null)
            {
                _plugin.Settings.CompactManagerRows = compact;
                _plugin.PersistSettingsWithoutReapply();
            }
            MarkTabsDirty();
            RenderActiveTabIfDirty();
        }

        private static Grid CreateTwoColumnForm()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(124) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static void AddFormRow(Grid grid, string label, UIElement control)
        {
            int rowIdx = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var lbl = ToolkitUi.CreateLabel(label, true);
            lbl.FontSize = 12;
            lbl.Margin = new Thickness(0, 3, 8, 6);
            Grid.SetRow(lbl, rowIdx);
            Grid.SetColumn(lbl, 0);
            grid.Children.Add(lbl);

            var wrap = new Border
            {
                Margin = new Thickness(0, 0, 0, 6),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = control
            };
            Grid.SetRow(wrap, rowIdx);
            Grid.SetColumn(wrap, 1);
            grid.Children.Add(wrap);
        }

        internal BitmapImage ResolveGameIconAsync(string localPath, string remoteUrl, Action<BitmapImage> onRemoteLoaded)
        {
            if (!string.IsNullOrWhiteSpace(localPath) &&
                (localPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || localPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                if (string.IsNullOrWhiteSpace(remoteUrl)) remoteUrl = localPath;
                localPath = null;
            }

            if (!string.IsNullOrEmpty(localPath))
            {
                BitmapImage cached;
                if (LocalIconCache.TryGetValue(localPath, out cached))
                {
                    if (cached != null) return cached;
                }
                else
                {
                    try
                    {
                        if (File.Exists(localPath))
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 48;
                            bmp.UriSource = new Uri(localPath, UriKind.Absolute);
                            bmp.EndInit();
                            bmp.Freeze();
                            LocalIconCache[localPath] = bmp;
                            return bmp;
                        }
                        LocalIconCache[localPath] = null;
                    }
                    catch
                    {
                        LocalIconCache[localPath] = null;
                    }
                }
            }

            if (!string.IsNullOrWhiteSpace(remoteUrl) &&
                (remoteUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) || remoteUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase)))
            {
                BitmapImage cached;
                if (RemoteIconCache.TryGetValue(remoteUrl, out cached)) return cached;

                CancellationToken ct = GetCurrentToken();
                Task.Run(async delegate
                {
                    bool entered = false;
                    try
                    {
                        await RemoteIconGate.WaitAsync(ct).ConfigureAwait(false);
                        entered = true;
                        if (ct.IsCancellationRequested) return;
                        if (RemoteIconCache.TryGetValue(remoteUrl, out cached))
                        {
                            if (cached != null && onRemoteLoaded != null) RunOnUi(delegate { onRemoteLoaded(cached); });
                            return;
                        }
                        byte[] bytes = await IconHttp.GetByteArrayAsync(remoteUrl).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) return;
                        if (bytes == null || bytes.Length < 64) { RemoteIconCache[remoteUrl] = null; return; }
                        using (var ms = new MemoryStream(bytes))
                        {
                            var bmp = new BitmapImage();
                            bmp.BeginInit();
                            bmp.CacheOption = BitmapCacheOption.OnLoad;
                            bmp.DecodePixelWidth = 48;
                            bmp.StreamSource = ms;
                            bmp.EndInit();
                            bmp.Freeze();
                            RemoteIconCache[remoteUrl] = bmp;
                            if (onRemoteLoaded != null) RunOnUi(delegate { onRemoteLoaded(bmp); });
                        }
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    catch
                    {
                        if (!ct.IsCancellationRequested) RemoteIconCache[remoteUrl] = null;
                    }
                    finally
                    {
                        if (entered) { try { RemoteIconGate.Release(); } catch { } }
                    }
                });
            }

            return null;
        }

        private string GetLocalGameIconPath(Game g)
        {
            if (g == null || _api == null || _api.Database == null) return null;
            try
            {
                if (!string.IsNullOrEmpty(g.Icon))
                {
                    string iconPath = _api.Database.GetFullFilePath(g.Icon);
                    if (!string.IsNullOrEmpty(iconPath)) return iconPath;
                }
                if (!string.IsNullOrEmpty(g.CoverImage))
                {
                    string coverPath = _api.Database.GetFullFilePath(g.CoverImage);
                    if (!string.IsNullOrEmpty(coverPath)) return coverPath;
                }
            }
            catch { }
            return null;
        }

        private void RebuildPlaynitePsnCache()
        {
            var map = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
            var list = new List<Game>();
            if (_api != null && _api.Database != null && _api.Database.Games != null)
            {
                foreach (Game g in _api.Database.Games)
                {
                    if (Ps5Service.IsSupportedPsnConsoleGame(g))
                    {
                        string key = g.GameId.Trim();
                        if (!map.ContainsKey(key)) map[key] = g;
                        list.Add(g);
                    }
                }
            }
            list.Sort(delegate(Game a, Game b) { return string.Compare(a.Name ?? string.Empty, b.Name ?? string.Empty, StringComparison.CurrentCultureIgnoreCase); });
            _cachedPlaynitePsnByTitleId = map;
            _cachedPsnGames = list;
        }

        private void MarkTabsDirty() { _tabDirty[0] = true; _tabDirty[1] = true; _tabDirty[2] = true; }

        private void RenderHeaderAndActiveTab()
        {
            if (_service == null) return;
            _devices = _service.GetCachedDevicesSnapshot();
            PopulateDeviceCombo();
            RenderLanStatus(_service.GetCachedLanHost());
            MarkTabsDirty();
            RenderActiveTabIfDirty();
        }

        private void RenderActiveTabIfDirty()
        {
            if (_tabs == null) return;
            int idx = _tabs.SelectedIndex;
            if (idx < 0 || idx >= _tabDirty.Length || !_tabDirty[idx]) return;
            _tabDirty[idx] = false;

            if (idx == 0) RebuildAndApplyInstalledTab();
            else if (idx == 1) RenderDownloadsTab();
            else if (idx == 2) RebuildAndApplyUninstalledTab();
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
                if (item != null && string.Equals(item.Tag as string, mode, StringComparison.OrdinalIgnoreCase)) { _cmbPlayMode.SelectedIndex = i; break; }
            }
            if (_cmbPlayMode.SelectedIndex < 0 && _cmbPlayMode.Items.Count > 0) _cmbPlayMode.SelectedIndex = 0;

            if (_service != null)
            {
                bool hasCred = !string.IsNullOrWhiteSpace(_service.SecretStore.GetLanUserCredential());
                _txtLanCredStatus.Text = hasCred
                    ? Loc.Get("LOCPlayniteToolkit_Ps5_CfgCredSaved", "Saved (encrypted)")
                    : Loc.Get("LOCPlayniteToolkit_Ps5_CfgCredNotSet", "Not configured");
                ToolkitUi.BindToneForeground(_txtLanCredStatus, hasCred ? ToolkitPillTone.Success : ToolkitPillTone.Neutral);

                bool hasManualNpsso = !string.IsNullOrWhiteSpace(_service.SecretStore.GetManualNpsso());
                _txtNpssoStatus.Text = hasManualNpsso
                    ? Loc.Get("LOCPlayniteToolkit_Ps5_CfgAuthManual", "Manual NPSSO")
                    : Loc.Get("LOCPlayniteToolkit_Ps5_CfgAuthOfficial", "Official plugin session");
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

            if (!string.IsNullOrWhiteSpace(_pwdLanCred.Password)) { _service.SecretStore.SetLanUserCredential(_pwdLanCred.Password.Trim()); _pwdLanCred.Password = string.Empty; }
            if (!string.IsNullOrWhiteSpace(_pwdNpsso.Password)) { _service.SecretStore.SetManualNpsso(_pwdNpsso.Password.Trim()); _service.AuthProvider.InvalidateToken(); _pwdNpsso.Password = string.Empty; }

            _plugin.PersistSettingsWithoutReapply();
            LoadConfigFields();
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbCfgSaved", "Configuration saved."));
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
                    if (selected != null && string.Equals(_devices[i].Duid, selected.Duid, StringComparison.Ordinal)) selIdx = i;
                }
                if (selIdx >= 0) _cmbDevices.SelectedIndex = selIdx;

                if (selected != null)
                {
                    _txtSummary.Text = Loc.Format("LOCPlayniteToolkit_Ps5_SummaryFormat", "{0} installed · {1}", selected.InstalledGames.Count, Ps5FormatHelper.FormatBytes(selected.TotalInstalledBytes));
                    RenderStorageDriveCards(selected);
                }
                else
                {
                    _txtSummary.Text = Loc.Get("LOCPlayniteToolkit_Ps5_NoDevice", "No console detected");
                    if (_storageDrivesPanel != null) _storageDrivesPanel.Children.Clear();
                }
            }
            finally { _isPopulatingDevices = false; }
        }

        private void RenderStorageDriveCards(Ps5DeviceInfo dev)
        {
            if (_storageDrivesPanel == null) return;
            _storageDrivesPanel.Children.Clear();
            if (dev == null || dev.StorageDrives == null || dev.StorageDrives.Count == 0) return;

            for (int i = 0; i < dev.StorageDrives.Count; i++)
            {
                Ps5StorageDriveInfo dr = dev.StorageDrives[i];
                var cardStack = new StackPanel { Width = 230 };
                var top = new DockPanel();
                var freeTxt = ToolkitUi.CreateLabel(
                    Loc.Format("LOCPlayniteToolkit_Ps5_DriveFreeFormat", "Free {0} / {1}", Ps5FormatHelper.FormatBytes(dr.FreeBytes), Ps5FormatHelper.FormatBytes(dr.TotalBytes)),
                    false);
                freeTxt.FontSize = 11;
                ToolkitUi.BindToneForeground(freeTxt, dr.UsedPercent > 88.0 ? ToolkitPillTone.Warning : ToolkitPillTone.Success);
                DockPanel.SetDock(freeTxt, Dock.Right);
                top.Children.Add(freeTxt);

                var labelTxt = ToolkitUi.CreateLabel(dr.DisplayLabel, true);
                labelTxt.FontSize = 11;
                top.Children.Add(labelTxt);
                cardStack.Children.Add(top);

                cardStack.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = dr.UsedPercent, Height = 3, Margin = new Thickness(0, 3, 0, 0) });

                var strip = ToolkitUi.CreateRow(cardStack);
                strip.Padding = new Thickness(8, 4, 8, 4);
                strip.Margin = new Thickness(0, 0, 8, 0);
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

            MarkTabsDirty();
            RenderActiveTabIfDirty();
            RefreshRemoteQueueAsync();
        }

        private void RenderLanStatus(Ps5LanHostInfo host)
        {
            if (host == null)
            {
                _txtLanStatus.Text = Loc.Get("LOCPlayniteToolkit_Ps5_LanNotFound", "LAN not found");
                ToolkitUi.BindTextMuted(_txtLanStatus);
                return;
            }
            ToolkitPillTone tone = host.IsAwake ? ToolkitPillTone.Success : (host.IsStandby ? ToolkitPillTone.Warning : ToolkitPillTone.Neutral);
            string stateLabel = host.IsAwake
                ? Loc.Get("LOCPlayniteToolkit_Ps5_LanAwake", "Awake")
                : (host.IsStandby ? Loc.Get("LOCPlayniteToolkit_Ps5_LanStandby", "Standby") : Loc.Get("LOCPlayniteToolkit_Ps5_LanOnline", "Online"));
            _txtLanStatus.Text = string.Format("● {0} ({1})", stateLabel, host.IpAddress);
            ToolkitUi.BindToneForeground(_txtLanStatus, tone);
        }

        private void RebuildAndApplyInstalledTab()
        {
            ToolkitThemePalette p = ToolkitUi.GetPalette();
            bool compact = IsCompactMode();
            Ps5DeviceInfo dev = _service != null ? _service.ResolveSelectedDevice(_devices) : null;
            var rows = new List<InstalledRowVm>();

            string launchText = Loc.Get("LOCPlayniteToolkit_Ps5_BtnLaunch", "Launch");
            string deleteText = Loc.Get("LOCPlayniteToolkit_Ps5_BtnUninstall", "Uninstall");
            string locateText = Loc.Get("LOCPlayniteToolkit_Common_Locate", "Locate");
            string mediaTag = Loc.Get("LOCPlayniteToolkit_Ps5_TagMedia", "Media");
            string notInLibTag = Loc.Get("LOCPlayniteToolkit_Ps5_TagNotInLib", "Not in library");
            string pendingSyncTag = Loc.Get("LOCPlayniteToolkit_Ps5_TagPendingSync", "Pending sync");

            if (dev != null && dev.InstalledGames != null && dev.InstalledGames.Count > 0)
            {
                for (int i = 0; i < dev.InstalledGames.Count; i++)
                {
                    Ps5InstalledGame ig = dev.InstalledGames[i];
                    if (ig == null) continue;

                    Game matchedGame;
                    bool inPlaynite = _cachedPlaynitePsnByTitleId.TryGetValue(ig.TitleId, out matchedGame);
                    string title = inPlaynite && !string.IsNullOrWhiteSpace(matchedGame.Name) ? matchedGame.Name : ig.DisplayName;
                    string plats = ig.TargetPlatforms != null && ig.TargetPlatforms.Count > 0
                        ? string.Join("/", ig.TargetPlatforms.ToArray())
                        : (ig.TitleId.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) ? "PS5" : "PS4");

                    var metaParts = new List<string> { plats };
                    if (!string.IsNullOrWhiteSpace(ig.StorageLocation)) metaParts.Add(ig.StorageLabel);
                    string discLabel = Ps5FormatHelper.TranslateDiscStatus(ig.DiscStatus);
                    if (!string.IsNullOrEmpty(discLabel)) metaParts.Add(discLabel);
                    if (!inPlaynite)
                    {
                        metaParts.Add(string.Equals(ig.DisplayLocationSpace, "media", StringComparison.OrdinalIgnoreCase) ? mediaTag : notInLibTag);
                    }
                    else if (!matchedGame.IsInstalled)
                    {
                        metaParts.Add(pendingSyncTag);
                    }
                    if (!string.IsNullOrWhiteSpace(ig.InstalledVersion)) metaParts.Add("v" + ig.InstalledVersion);

                    string compactMeta = !string.IsNullOrWhiteSpace(ig.StorageLocation) ? (plats + " · " + ig.StorageLabel) : plats;

                    Ps5InstalledGame capturedIg = ig;
                    string capturedTitle = title;
                    Guid targetId = inPlaynite ? matchedGame.Id : Guid.Empty;
                    string localIcon = inPlaynite ? GetLocalGameIconPath(matchedGame) : null;

                    rows.Add(new InstalledRowVm(this, localIcon, ig.MediaUrl)
                    {
                        SearchBlob = (title + " " + ig.DisplayName + " " + ig.TitleId).ToLowerInvariant(),
                        DriveKey = ig.EffectiveStorageLocation,
                        InLibrary = inPlaynite,
                        SizeBytes = ig.InstallationSizeBytes,
                        Title = title,
                        Subtitle = string.Join(" · ", metaParts.ToArray()),
                        SubtitleVisibility = compact ? Visibility.Collapsed : Visibility.Visible,
                        CompactMeta = compactMeta,
                        CompactMetaVisibility = compact ? Visibility.Visible : Visibility.Collapsed,
                        SizeText = Ps5FormatHelper.FormatBytes(ig.InstallationSizeBytes),
                        LaunchText = launchText,
                        DeleteText = deleteText,
                        LocateText = locateText,
                        IconSize = compact ? 22 : 32,
                        RowPadding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(10, 6, 10, 6),
                        CloudVisibility = dev.SupportsCloudCommands ? Visibility.Visible : Visibility.Collapsed,
                        LocateVisibility = (inPlaynite && _api != null && _api.MainView != null) ? Visibility.Visible : Visibility.Collapsed,
                        RowBg = p.Row,
                        BorderBrush = p.Border,
                        TextPrimary = p.TextPrimary,
                        TextMuted = p.TextMuted,
                        AccentBrush = p.Accent,
                        DangerFg = p.Danger,
                        DangerBorder = p.DangerBorder,
                        LaunchCommand = new ToolkitRelayCommand(delegate { RunLaunchInstalledTitleAsync(capturedIg, capturedTitle); }),
                        DeleteCommand = new ToolkitRelayCommand(delegate { RunDeleteInstalledTitleAsync(capturedIg, capturedTitle); }),
                        LocateCommand = new ToolkitRelayCommand(delegate
                        {
                            try { if (targetId != Guid.Empty && _api != null && _api.MainView != null) _api.MainView.SelectGame(targetId); } catch { }
                        })
                    });
                }
            }

            _allInstalledRows = rows;
            ApplyInstalledFilter();
        }

        private void ApplyInstalledFilter()
        {
            string filter = _txtInstalledFilter != null ? (_txtInstalledFilter.Text ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;
            ComboBoxItem selStorage = _cmbStorageFilter != null ? (_cmbStorageFilter.SelectedItem as ComboBoxItem) : null;
            string driveFilter = (selStorage != null && selStorage.Tag is string) ? (string)selStorage.Tag : "all";
            bool onlyLib = _chkOnlyInLibrary != null && _chkOnlyInLibrary.IsChecked == true;

            ComboBoxItem selSort = _cmbInstalledSort != null ? (_cmbInstalledSort.SelectedItem as ComboBoxItem) : null;
            string sortMode = (selSort != null && selSort.Tag is string) ? (string)selSort.Tag : "Size";

            IEnumerable<InstalledRowVm> query = _allInstalledRows.Where(r =>
                (!onlyLib || r.InLibrary) &&
                (driveFilter == "all" || string.Equals(r.DriveKey, driveFilter, StringComparison.OrdinalIgnoreCase)) &&
                (string.IsNullOrEmpty(filter) || (r.SearchBlob != null && r.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0)));

            if (string.Equals(sortMode, "Name", StringComparison.OrdinalIgnoreCase))
                query = query.OrderBy(r => r.Title, StringComparer.CurrentCultureIgnoreCase);
            else if (string.Equals(sortMode, "Drive", StringComparison.OrdinalIgnoreCase))
                query = query.OrderBy(r => r.DriveKey).ThenByDescending(r => r.SizeBytes);
            else
                query = query.OrderByDescending(r => r.SizeBytes);

            List<InstalledRowVm> filtered = query.ToList();
            long shownBytes = 0;
            for (int i = 0; i < filtered.Count; i++) shownBytes += filtered[i].SizeBytes;

            _installedList.ItemsSource = filtered;
            _installedEmpty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _txtInstalledCount.Text = Loc.Format("LOCPlayniteToolkit_Ps5_CountInstalledFormat", "{0} / {1} items · {2}", filtered.Count, _allInstalledRows.Count, Ps5FormatHelper.FormatBytes(shownBytes));
        }

        private void RenderDownloadsTab()
        {
            _activeDownloadsPanel.Children.Clear();
            List<Ps5ActiveDownloadState> active = _service != null ? _service.GetActiveDownloadsSnapshot() : new List<Ps5ActiveDownloadState>();
            if (active.Count > 0)
            {
                _activeDownloadsPanel.Children.Add(ToolkitUi.CreateSectionHeading(Loc.Get("LOCPlayniteToolkit_Ps5_SecActiveDownloads", "Active"), null));
                for (int i = 0; i < active.Count; i++)
                {
                    Ps5ActiveDownloadState st = active[i];
                    var stack = new StackPanel();
                    var top = new DockPanel();
                    var statusTxt = ToolkitUi.CreateLabel(Ps5FormatHelper.TranslateDownloadStatus(st.Status), false);
                    statusTxt.FontSize = 11.5;
                    ToolkitUi.BindToneForeground(statusTxt, ToolkitPillTone.Success);
                    DockPanel.SetDock(statusTxt, Dock.Right);
                    top.Children.Add(statusTxt);

                    var nameTb = ToolkitUi.CreateLabel(st.GameName, false);
                    nameTb.FontWeight = FontWeights.SemiBold;
                    top.Children.Add(nameTb);
                    stack.Children.Add(top);

                    double pct = st.TotalBytes > 0 ? Math.Min(100.0, (st.DownloadedBytes * 100.0) / st.TotalBytes) : 0;
                    stack.Children.Add(new ProgressBar { Minimum = 0, Maximum = 100, Value = pct, IsIndeterminate = st.TotalBytes <= 0, Height = 4, Margin = new Thickness(0, 5, 0, 3) });

                    string detail = st.TotalBytes > 0
                        ? Loc.Format("LOCPlayniteToolkit_Ps5_ProgressDetailFormat", "{0} / {1} ({2:0.0}%) · ETA {3}", Ps5FormatHelper.FormatBytes(st.DownloadedBytes), Ps5FormatHelper.FormatBytes(st.TotalBytes), pct, Ps5FormatHelper.FormatRemainingSeconds(st.RemainingSeconds))
                        : Loc.Get("LOCPlayniteToolkit_Ps5_WaitingProgress", "Waiting for console progress...");
                    var detTb = ToolkitUi.CreateLabel(detail, true);
                    detTb.FontSize = 11;
                    stack.Children.Add(detTb);
                    _activeDownloadsPanel.Children.Add(ToolkitUi.CreateRow(stack));
                }
            }

            ToolkitThemePalette p = ToolkitUi.GetPalette();
            bool compact = IsCompactMode();
            var rows = new List<QueueRowVm>(_remoteQueue != null ? _remoteQueue.Count : 0);
            if (_remoteQueue != null)
            {
                for (int i = 0; i < _remoteQueue.Count; i++)
                {
                    Ps5DownloadItem item = _remoteQueue[i];
                    bool isDone = string.Equals(item.Status, "PLAYABLE", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.Status, "INSTALLED", StringComparison.OrdinalIgnoreCase);
                    bool isActive = string.Equals(item.Status, "DOWNLOADING", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.Status, "QUEUED", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.Status, "INSTALLING", StringComparison.OrdinalIgnoreCase);

                    Game matched;
                    string localIcon = (!string.IsNullOrEmpty(item.TitleId) && _cachedPlaynitePsnByTitleId.TryGetValue(item.TitleId, out matched))
                        ? GetLocalGameIconPath(matched)
                        : null;

                    ToolkitPillTone tone = isDone ? ToolkitPillTone.Success : (isActive ? ToolkitPillTone.Warning : ToolkitPillTone.Neutral);
                    rows.Add(new QueueRowVm(this, localIcon, item.MediaUrl)
                    {
                        Title = string.IsNullOrWhiteSpace(item.Title) ? item.EntitlementId : item.Title,
                        Subtitle = item.Platform + (string.IsNullOrEmpty(item.TitleId) ? "" : (" · " + item.TitleId)),
                        SubtitleVisibility = compact ? Visibility.Collapsed : Visibility.Visible,
                        StatusText = Ps5FormatHelper.TranslateDownloadStatus(item.Status),
                        StatusFg = p.GetToneFg(tone),
                        IconSize = compact ? 22 : 30,
                        RowPadding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(10, 6, 10, 6),
                        RowBg = p.Row,
                        BorderBrush = p.Border,
                        TextPrimary = p.TextPrimary,
                        TextMuted = p.TextMuted
                    });
                }
            }
            _remoteQueueList.ItemsSource = rows;
            _remoteQueueEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RebuildAndApplyUninstalledTab()
        {
            ToolkitThemePalette p = ToolkitUi.GetPalette();
            bool compact = IsCompactMode();
            Ps5DeviceInfo dev = _service != null ? _service.ResolveSelectedDevice(_devices) : null;
            var installedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (dev != null && dev.InstalledGames != null)
            {
                for (int i = 0; i < dev.InstalledGames.Count; i++)
                {
                    if (!string.IsNullOrEmpty(dev.InstalledGames[i].TitleId)) installedSet.Add(dev.InstalledGames[i].TitleId.Trim());
                }
            }

            string noEntTag = Loc.Get("LOCPlayniteToolkit_Ps5_NoEntitlementTag", "No entitlement");
            string pushText = Loc.Get("LOCPlayniteToolkit_Ps5_BtnPushDownload", "Download");
            string tryText = Loc.Get("LOCPlayniteToolkit_Ps5_BtnTryDownload", "Try Download");

            var rows = new List<UninstalledRowVm>(_cachedPsnGames.Count);
            for (int i = 0; i < _cachedPsnGames.Count; i++)
            {
                Game g = _cachedPsnGames[i];
                string tid = g.GameId.Trim();
                if (installedSet.Contains(tid)) continue;

                Ps5EntitlementEntry ent;
                bool hasEnt = _entitlements.TryGetValue(tid, out ent);

                Game capturedGame = g;
                Ps5EntitlementEntry capturedEnt = ent;
                string title = g.Name ?? tid;
                string plat = tid.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) ? "PS5" : "PS4";

                rows.Add(new UninstalledRowVm(this, GetLocalGameIconPath(g), null)
                {
                    SearchBlob = (title + " " + tid).ToLowerInvariant(),
                    HasEntitlement = hasEnt,
                    Title = title,
                    Subtitle = plat + " · " + tid + (hasEnt ? "" : (" · " + noEntTag)),
                    SubtitleVisibility = compact ? Visibility.Collapsed : Visibility.Visible,
                    SubtitleFg = hasEnt ? p.TextMuted : p.Warning,
                    ActionText = hasEnt ? pushText : tryText,
                    ActionWeight = hasEnt ? FontWeights.SemiBold : FontWeights.Normal,
                    ActionBorderThickness = new Thickness(hasEnt ? 1 : 0),
                    ActionBorderBrush = hasEnt ? p.Accent : Brushes.Transparent,
                    IconSize = compact ? 22 : 30,
                    RowPadding = compact ? new Thickness(8, 4, 8, 4) : new Thickness(10, 6, 10, 6),
                    RowBg = p.Row,
                    BorderBrush = p.Border,
                    TextPrimary = p.TextPrimary,
                    DownloadCommand = new ToolkitRelayCommand(delegate { TriggerRemoteDownloadFromList(capturedGame, capturedEnt); })
                });
            }

            _allUninstalledRows = rows;
            ApplyUninstalledFilter();
        }

        private void ApplyUninstalledFilter()
        {
            string filter = _txtLibraryFilter != null ? (_txtLibraryFilter.Text ?? string.Empty).Trim().ToLowerInvariant() : string.Empty;
            bool onlyDl = _chkDownloadableOnly != null && _chkDownloadableOnly.IsChecked == true;

            List<UninstalledRowVm> filtered = _allUninstalledRows.Where(r =>
                (!onlyDl || r.HasEntitlement) &&
                (string.IsNullOrEmpty(filter) || (r.SearchBlob != null && r.SearchBlob.IndexOf(filter, StringComparison.Ordinal) >= 0))).ToList();

            _uninstalledList.ItemsSource = filtered;
            _uninstalledEmpty.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            _txtLibraryCount.Text = Loc.Format("LOCPlayniteToolkit_Ps5_CountUninstalledFormat", "{0} / {1} games", filtered.Count, _allUninstalledRows.Count);
        }

        private CancellationToken GetCurrentToken() { return _viewCts != null ? _viewCts.Token : CancellationToken.None; }

        private void RunLaunchInstalledTitleAsync(Ps5InstalledGame ig, string displayTitle)
        {
            if (ig == null || _service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    Loc.Format("LOCPlayniteToolkit_Ps5_ConfirmLaunchMsg", "Launch \"{0}\" on your PS5?", displayTitle),
                    Loc.Get("LOCPlayniteToolkit_Ps5_ConfirmLaunchTitle", "Playnite Toolkit — Launch Game"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }

            SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbLaunching", "Launching \"{0}\"...", displayTitle));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    Ps5CanCommandStatus st = await _service.LaunchGameOnConsoleAsync(ig.TitleId, true, ct).ConfigureAwait(false);
                    SetFeedbackOnUi(st != null && st.IsSucceeded
                        ? Loc.Format("LOCPlayniteToolkit_Ps5_FbLaunched", "\"{0}\" launched on PS5.", displayTitle)
                        : Loc.Format("LOCPlayniteToolkit_Ps5_FbLaunchIncomplete", "Launch failed: {0}", st != null ? (st.ErrorMessage ?? st.CommandResult) : Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
                }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbLaunchFail", "Launch error: {0}", ex.Message)); }
            });
        }

        private void RunDeleteInstalledTitleAsync(Ps5InstalledGame ig, string displayTitle)
        {
            if (ig == null || _service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    Loc.Format("LOCPlayniteToolkit_Ps5_ConfirmDeleteMsg", "Delete \"{1}\" from {0}? (Frees {2}; save data is kept)", ig.StorageLabel, displayTitle, Ps5FormatHelper.FormatBytes(ig.InstallationSizeBytes)),
                    Loc.Get("LOCPlayniteToolkit_Ps5_ConfirmDeleteTitle", "Playnite Toolkit — Remote Uninstall"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Warning);
                if (r != MessageBoxResult.Yes) return;
            }

            SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbDeleting", "Uninstalling \"{0}\"...", displayTitle));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    Ps5CanCommandStatus st = await _service.UninstallGameOnConsoleAsync(ig.TitleId, ig.EffectiveStorageLocation, ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        RebuildPlaynitePsnCache();
                        RenderHeaderAndActiveTab();
                        SetFeedback(st != null && st.IsSucceeded
                            ? Loc.Format("LOCPlayniteToolkit_Ps5_FbDeleted", "Uninstalled \"{0}\".", displayTitle)
                            : Loc.Format("LOCPlayniteToolkit_Ps5_FbDeleteIncomplete", "Uninstall incomplete: {0}", st != null ? (st.ErrorMessage ?? st.CommandResult) : Loc.Get("LOCPlayniteToolkit_Common_Unknown", "Unknown")));
                    });
                }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbDeleteFail", "Uninstall error: {0}", ex.Message)); }
            });
        }

        private void TriggerRemoteDownloadFromList(Game game, Ps5EntitlementEntry knownEnt)
        {
            if (game == null || _service == null) return;
            Ps5DeviceInfo dev = _service.ResolveSelectedDevice(_devices);
            if (dev == null) { SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbSelectDeviceFirst", "Refresh and select a target console first.")); return; }

            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult confirm = _api.Dialogs.ShowMessage(
                    Loc.Format("LOCPlayniteToolkit_Ps5_ConfirmDownloadMsg", "Schedule remote download of \"{1}\" on {0}?", dev.DeviceName, game.Name),
                    Loc.Get("LOCPlayniteToolkit_Ps5_ConfirmDownloadTitle", "Playnite Toolkit — Remote Download"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (confirm != MessageBoxResult.Yes) return;
            }

            SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbScheduling", "Scheduling download for \"{0}\"...", game.Name));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    Ps5EntitlementEntry ent = knownEnt ?? await _service.CloudClient.FindEntitlementByTitleIdAsync(game.GameId.Trim(), ct).ConfigureAwait(false);
                    if (ent == null || string.IsNullOrEmpty(ent.EntitlementId))
                    {
                        SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbNoEntitlement", "No digital download entitlement found for \"{0}\".", game.Name));
                        return;
                    }
                    string plat = Ps5Service.InferPlatformForGame(game, ent);
                    Ps5ScheduleResult res = await _service.CloudClient.ScheduleRemoteDownloadAsync(dev.Duid, ent.EntitlementId, plat, ct).ConfigureAwait(false);
                    SetFeedbackOnUi(res.Success
                        ? Loc.Format("LOCPlayniteToolkit_Ps5_FbDownloadPushed", "Download scheduled: \"{0}\"", game.Name)
                        : Loc.Format("LOCPlayniteToolkit_Ps5_FbDownloadFail", "Failed: {0}", res.Message));
                    if (res.Success) await RefreshRemoteQueueInternalAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbDownloadError", "Download error: {0}", ex.Message)); }
            });
        }

        private void RefreshAllAsync(bool forceEntitlementRefresh)
        {
            if (_service == null || (_isRefreshing && !forceEntitlementRefresh)) return;
            _isRefreshing = true;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbRefreshing", "Refreshing console status..."));
            CancellationToken ct = GetCurrentToken();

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
                    _lastAutoRefreshUtc = DateTime.UtcNow;

                    RunOnUi(delegate
                    {
                        RenderHeaderAndActiveTab();
                        SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbRefreshed", "Refreshed ({0} entitlements)", _entitlements.Count));
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbRefreshFail", "Refresh failed: {0}", ex.Message)); }
                finally { _isRefreshing = false; }
            });
        }

        private void RefreshRemoteQueueAsync()
        {
            if (_service == null) return;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbRefreshingQueue", "Refreshing download queue..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    await RefreshRemoteQueueInternalAsync(ct).ConfigureAwait(false);
                    SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbQueueUpdated", "Queue updated ({0} items)", _remoteQueue.Count));
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbQueueFail", "Failed to refresh queue: {0}", ex.Message)); }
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
            RunOnUi(delegate { _tabDirty[1] = true; RenderActiveTabIfDirty(); });
        }

        private void RefreshEntitlementsAsync(bool force)
        {
            if (_service == null) return;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbFetchingEnt", "Fetching entitlements..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    _entitlements = await _service.CloudClient.GetEntitlementMapAsync(force, ct).ConfigureAwait(false);
                    RunOnUi(delegate
                    {
                        _tabDirty[2] = true;
                        RenderActiveTabIfDirty();
                        SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbEntUpdated", "Entitlements updated ({0} titles)", _entitlements.Count));
                    });
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbEntFail", "Failed to fetch entitlements: {0}", ex.Message)); }
            });
        }

        private void RunSyncToPlayniteAsync()
        {
            if (_service == null) return;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbSyncing", "Syncing installed games to Playnite..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                Ps5SyncResult res = await _service.SyncInstalledGamesAsync(ct).ConfigureAwait(false);
                RunOnUi(delegate
                {
                    RebuildPlaynitePsnCache();
                    RenderHeaderAndActiveTab();
                    SetFeedback(res.Success
                        ? Loc.Format("LOCPlayniteToolkit_Ps5_FbSyncDone", "Synced: {0} matched (+{1} / -{2})", res.MatchedPlayniteInstalled, res.NewlyMarkedInstalled, res.NewlyMarkedUninstalled)
                        : Loc.Format("LOCPlayniteToolkit_Ps5_FbSyncFail", "Sync failed: {0}", res.ErrorMessage));
                });
            });
        }

        private void RunWakeConsoleAsync()
        {
            if (_service == null) return;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbWaking", "Waking console..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    string msg = await _service.WakeConsoleSmartAsync(20, ct).ConfigureAwait(false);
                    RunOnUi(delegate { RenderLanStatus(_service.GetCachedLanHost()); SetFeedback(msg); });
                }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbWakeFail", "Wake failed: {0}", ex.Message)); }
            });
        }

        private void RunPutToRestModeAsync()
        {
            if (_service == null) return;
            if (_api != null && _api.Dialogs != null)
            {
                MessageBoxResult r = _api.Dialogs.ShowMessage(
                    Loc.Format("LOCPlayniteToolkit_Ps5_ConfirmRestMsg", "Put {0} into Rest Mode?", _service.GetSelectedDeviceDisplayName()),
                    Loc.Get("LOCPlayniteToolkit_Ps5_ConfirmRestTitle", "Playnite Toolkit — Rest Mode"),
                    MessageBoxButton.YesNo,
                    MessageBoxImage.Question);
                if (r != MessageBoxResult.Yes) return;
            }
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbResting", "Sending Rest Mode command..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                try
                {
                    string msg = await _service.PutConsoleToRestModeAsync(ct).ConfigureAwait(false);
                    RunOnUi(delegate { RenderLanStatus(_service.GetCachedLanHost()); SetFeedback(msg); });
                }
                catch (Exception ex) { SetFeedbackOnUi(Loc.Format("LOCPlayniteToolkit_Ps5_FbRestFail", "Rest Mode failed: {0}", ex.Message)); }
            });
        }

        private void ScanLanAndFillIpAsync()
        {
            if (_service == null) return;
            SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbScanningLan", "Scanning LAN for PS5..."));
            CancellationToken ct = GetCurrentToken();
            Task.Run(async delegate
            {
                Ps5LanHostInfo host = await _service.RefreshLanStatusAsync(ct).ConfigureAwait(false);
                RunOnUi(delegate
                {
                    RenderLanStatus(host);
                    if (host != null) { _txtLanIp.Text = host.IpAddress; SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbLanFound", "Found console: {0}", host.IpAddress)); }
                    else SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbLanNone", "No PS5 found on LAN."));
                });
            });
        }

        private void LaunchRemotePlayClient()
        {
            if (_service == null) return;
            string exe = _service.ResolveEffectiveRemotePlayPath();
            if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) { SetFeedback(Loc.Get("LOCPlayniteToolkit_Ps5_FbStreamNotFound", "Streaming client not found. Configure it in Connection tab.")); return; }
            try
            {
                string args = (_plugin != null && _plugin.Settings != null ? _plugin.Settings.Ps5RemotePlayArgs : string.Empty) ?? string.Empty;
                string ip = (_plugin != null && _plugin.Settings != null ? _plugin.Settings.Ps5LanHostIp : string.Empty) ?? string.Empty;
                if (!string.IsNullOrEmpty(ip)) args = args.Replace("{ip}", ip);
                Process.Start(new ProcessStartInfo { FileName = exe, Arguments = args, WorkingDirectory = Path.GetDirectoryName(exe) ?? string.Empty, UseShellExecute = true });
                SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbStreamLaunched", "Launched: {0}", Path.GetFileName(exe)));
            }
            catch (Exception ex) { SetFeedback(Loc.Format("LOCPlayniteToolkit_Ps5_FbStreamFail", "Launch failed: {0}", ex.Message)); }
        }

        private void RunOnUi(Action action)
        {
            if (action == null) return;
            if (Dispatcher != null && !Dispatcher.CheckAccess()) Dispatcher.BeginInvoke(action);
            else action();
        }

        private void SetFeedback(string msg) { if (_txtFeedback != null) _txtFeedback.Text = msg ?? string.Empty; }
        private void SetFeedbackOnUi(string msg) { RunOnUi(delegate { SetFeedback(msg); }); }
    }
}
