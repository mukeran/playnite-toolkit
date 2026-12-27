using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    public sealed class Ps5Service
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly Regex Ps4Ps5TitleIdRx = new Regex(@"^(PPSA|CUSA)\d{5}_\d{2}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly PlayniteToolkitPlugin _plugin;
        private readonly IPlayniteAPI _api;
        private readonly Ps5SecretStore _secretStore;
        private readonly PsnAuthProvider _authProvider;
        private readonly Ps5CloudClient _cloudClient;

        private readonly object _stateLock = new object();
        private readonly ConcurrentDictionary<Guid, Ps5ActiveDownloadState> _activeDownloads = new ConcurrentDictionary<Guid, Ps5ActiveDownloadState>();

        private List<Ps5DeviceInfo> _cachedDevices = new List<Ps5DeviceInfo>();
        private Ps5LanHostInfo _cachedLanHost;
        private DateTime _lastDevicesFetchUtc = DateTime.MinValue;
        private int _syncInFlight;

        public event EventHandler StateChanged;

        public Ps5SecretStore SecretStore { get { return _secretStore; } }
        public PsnAuthProvider AuthProvider { get { return _authProvider; } }
        public Ps5CloudClient CloudClient { get { return _cloudClient; } }

        public Ps5Service(PlayniteToolkitPlugin plugin, IPlayniteAPI api, string userDataDir)
        {
            _plugin = plugin;
            _api = api;
            string extDataRoot = (api != null && api.Paths != null) ? api.Paths.ExtensionsDataPath : string.Empty;
            _secretStore = new Ps5SecretStore(userDataDir);
            _authProvider = new PsnAuthProvider(extDataRoot, _secretStore);
            _cloudClient = new Ps5CloudClient(_authProvider, userDataDir);
        }

        public static bool IsSupportedPsnConsoleGame(Game game)
        {
            if (game == null || game.PluginId != PsnAuthProvider.PsnLibraryPluginId)
            {
                return false;
            }
            if (string.IsNullOrWhiteSpace(game.GameId))
            {
                return false;
            }
            return Ps4Ps5TitleIdRx.IsMatch(game.GameId.Trim());
        }

        public static string InferPlatformForGame(Game game, Ps5EntitlementEntry entitlement)
        {
            if (entitlement != null && !string.IsNullOrWhiteSpace(entitlement.Platform))
            {
                string ep = entitlement.Platform.Trim().ToUpperInvariant();
                if (ep == "PS5" || ep == "PS4")
                {
                    return ep;
                }
            }
            if (game != null && !string.IsNullOrWhiteSpace(game.GameId))
            {
                if (game.GameId.Trim().StartsWith("PPSA", StringComparison.OrdinalIgnoreCase))
                {
                    return "PS5";
                }
                if (game.GameId.Trim().StartsWith("CUSA", StringComparison.OrdinalIgnoreCase))
                {
                    return "PS4";
                }
            }
            return "PS5";
        }

        public List<Ps5DeviceInfo> GetCachedDevicesSnapshot()
        {
            lock (_stateLock)
            {
                return new List<Ps5DeviceInfo>(_cachedDevices);
            }
        }

        public Ps5LanHostInfo GetCachedLanHost()
        {
            lock (_stateLock)
            {
                return _cachedLanHost;
            }
        }

        public List<Ps5ActiveDownloadState> GetActiveDownloadsSnapshot()
        {
            return _activeDownloads.Values.OrderByDescending(x => x.StartedUtc).ToList();
        }

        public void SetActiveDownload(Ps5ActiveDownloadState state)
        {
            if (state == null) return;
            _activeDownloads[state.PlayniteGameId] = state;
            RaiseStateChanged();
        }

        public void RemoveActiveDownload(Guid gameId)
        {
            Ps5ActiveDownloadState removed;
            if (_activeDownloads.TryRemove(gameId, out removed))
            {
                RaiseStateChanged();
            }
        }

        public Ps5DeviceInfo ResolveSelectedDevice(IList<Ps5DeviceInfo> devices)
        {
            if (devices == null || devices.Count == 0)
            {
                return null;
            }

            ToolkitSettings s = _plugin != null ? _plugin.Settings : null;
            string prefDuid = s != null ? (s.SelectedPs5DeviceDuid ?? string.Empty).Trim() : string.Empty;

            if (!string.IsNullOrEmpty(prefDuid))
            {
                for (int i = 0; i < devices.Count; i++)
                {
                    if (string.Equals(devices[i].Duid, prefDuid, StringComparison.Ordinal) ||
                        string.Equals(devices[i].CanDuid, prefDuid, StringComparison.Ordinal))
                    {
                        return devices[i];
                    }
                }
            }

            // Prefer PS5 device first
            for (int i = 0; i < devices.Count; i++)
            {
                if (string.Equals(devices[i].DevicePlatform, "PS5", StringComparison.OrdinalIgnoreCase))
                {
                    return devices[i];
                }
            }
            return devices[0];
        }

        public string GetSelectedDeviceDisplayName()
        {
            Ps5DeviceInfo dev = ResolveSelectedDevice(GetCachedDevicesSnapshot());
            if (dev != null && !string.IsNullOrWhiteSpace(dev.DeviceName))
            {
                return dev.DeviceName;
            }
            ToolkitSettings s = _plugin != null ? _plugin.Settings : null;
            if (s != null && !string.IsNullOrWhiteSpace(s.SelectedPs5DeviceName))
            {
                return s.SelectedPs5DeviceName;
            }
            return "PS5";
        }

        public async Task<List<Ps5DeviceInfo>> RefreshDevicesAsync(CancellationToken ct)
        {
            List<Ps5DeviceInfo> devices = await _cloudClient.GetDevicesAsync(ct).ConfigureAwait(false);
            lock (_stateLock)
            {
                _cachedDevices = devices ?? new List<Ps5DeviceInfo>();
                _lastDevicesFetchUtc = DateTime.UtcNow;
            }

            // Auto-persist selected device if none set yet and we found one
            if (devices != null && devices.Count > 0 && _plugin != null && _plugin.Settings != null)
            {
                ToolkitSettings s = _plugin.Settings;
                Ps5DeviceInfo chosen = ResolveSelectedDevice(devices);
                if (chosen != null && string.IsNullOrWhiteSpace(s.SelectedPs5DeviceDuid))
                {
                    s.SelectedPs5DeviceDuid = !string.IsNullOrWhiteSpace(chosen.Duid) ? chosen.Duid : chosen.CanDuid;
                    s.SelectedPs5DeviceName = chosen.DeviceName;
                    try { _plugin.PersistSettingsWithoutReapply(); } catch { }
                }
            }

            RaiseStateChanged();
            return devices;
        }

        public async Task<Ps5LanHostInfo> RefreshLanStatusAsync(CancellationToken ct)
        {
            ToolkitSettings s = _plugin != null ? _plugin.Settings : null;
            string prefIp = s != null ? s.Ps5LanHostIp : string.Empty;
            List<Ps5LanHostInfo> hosts = await Ps5LanClient.DiscoverAsync(prefIp, 1400, ct).ConfigureAwait(false);
            Ps5LanHostInfo best = null;
            if (hosts != null && hosts.Count > 0)
            {
                for (int i = 0; i < hosts.Count; i++)
                {
                    if (string.Equals(hosts[i].HostType, "PS5", StringComparison.OrdinalIgnoreCase))
                    {
                        best = hosts[i];
                        break;
                    }
                }
                if (best == null) best = hosts[0];
            }

            lock (_stateLock)
            {
                _cachedLanHost = best;
            }

            if (best != null && s != null && string.IsNullOrWhiteSpace(s.Ps5LanHostIp))
            {
                s.Ps5LanHostIp = best.IpAddress;
                try { _plugin.PersistSettingsWithoutReapply(); } catch { }
            }

            RaiseStateChanged();
            return best;
        }

        public async Task<Ps5SyncResult> SyncInstalledGamesAsync(CancellationToken ct)
        {
            var res = new Ps5SyncResult();
            if (_api == null || _api.Database == null || _api.Database.Games == null)
            {
                res.ErrorMessage = "Playnite 数据库不可用。";
                return res;
            }

            if (Interlocked.CompareExchange(ref _syncInFlight, 1, 0) != 0)
            {
                res.ErrorMessage = "正在同步 PS5 已安装列表，请稍候。";
                return res;
            }

            try
            {
                List<Ps5DeviceInfo> devices = await RefreshDevicesAsync(ct).ConfigureAwait(false);
                Ps5DeviceInfo device = ResolveSelectedDevice(devices);
                if (device == null)
                {
                    res.ErrorMessage = "未在当前 PSN 账号下找到已绑定的 PS5/PS4 主机设备。";
                    return res;
                }

                res.DeviceName = device.DeviceName;
                res.DeviceInstalledTotal = device.InstalledGames != null ? device.InstalledGames.Count : 0;
                res.DeviceInstalledBytes = device.TotalInstalledBytes;

                var installedMap = new Dictionary<string, Ps5InstalledGame>(StringComparer.OrdinalIgnoreCase);
                if (device.InstalledGames != null)
                {
                    for (int i = 0; i < device.InstalledGames.Count; i++)
                    {
                        Ps5InstalledGame ig = device.InstalledGames[i];
                        if (ig != null && !string.IsNullOrEmpty(ig.TitleId))
                        {
                            installedMap[ig.TitleId.Trim()] = ig;
                        }
                    }
                }

                Action applyWork = delegate
                {
                    var changed = new List<Game>();
                    foreach (Game g in _api.Database.Games)
                    {
                        if (!IsSupportedPsnConsoleGame(g)) continue;
                        if (g.IsInstalling || g.IsUninstalling) continue;

                        string tid = g.GameId.Trim();
                        Ps5InstalledGame inst;
                        bool isOnPs5 = installedMap.TryGetValue(tid, out inst);
                        if (isOnPs5)
                        {
                            res.MatchedPlayniteInstalled++;
                            bool dirty = false;
                            if (!g.IsInstalled)
                            {
                                g.IsInstalled = true;
                                res.NewlyMarkedInstalled++;
                                dirty = true;
                            }
                            if (inst.InstallationSizeBytes > 0)
                            {
                                ulong targetBytes = (ulong)inst.InstallationSizeBytes;
                                if (!g.InstallSize.HasValue || g.InstallSize.Value != targetBytes)
                                {
                                    g.InstallSize = targetBytes;
                                    g.LastSizeScanDate = DateTime.Now;
                                    res.UpdatedSizeCount++;
                                    dirty = true;
                                }
                            }
                            if (dirty) changed.Add(g);
                        }
                        else
                        {
                            bool dirty = false;
                            if (g.IsInstalled)
                            {
                                g.IsInstalled = false;
                                res.NewlyMarkedUninstalled++;
                                dirty = true;
                            }
                            if (g.InstallSize.HasValue)
                            {
                                g.InstallSize = null;
                                dirty = true;
                            }
                            if (dirty) changed.Add(g);
                        }
                    }

                    if (changed.Count > 0)
                    {
                        IDisposable buf = null;
                        try
                        {
                            buf = _api.Database.BufferedUpdate();
                            _api.Database.Games.Update(changed);
                        }
                        finally
                        {
                            if (buf != null) buf.Dispose();
                        }
                    }
                };

                Application app = Application.Current;
                if (app != null && app.Dispatcher != null && !app.Dispatcher.CheckAccess())
                {
                    app.Dispatcher.Invoke(applyWork);
                }
                else
                {
                    applyWork();
                }

                DuplicateHiderIconOrderPatcher.RefreshLiveSourceSelectors();
                res.Success = true;
                Logger.Info(string.Format(
                    "[PlayniteToolkit:PS5] Synced '{0}': {1} on SSD ({2}), matched {3} in Playnite (+{4} installed, -{5} uninstalled, {6} sizes updated).",
                    res.DeviceName, res.DeviceInstalledTotal, Ps5FormatHelper.FormatBytes(res.DeviceInstalledBytes),
                    res.MatchedPlayniteInstalled, res.NewlyMarkedInstalled, res.NewlyMarkedUninstalled, res.UpdatedSizeCount));
                return res;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit:PS5] SyncInstalledGamesAsync failed.");
                res.ErrorMessage = ex.Message;
                return res;
            }
            finally
            {
                Interlocked.Exchange(ref _syncInFlight, 0);
                RaiseStateChanged();
            }
        }

        public async Task<Ps5DeviceInfo> EnsureSelectedDeviceWithCanAsync(CancellationToken ct)
        {
            List<Ps5DeviceInfo> devs = GetCachedDevicesSnapshot();
            Ps5DeviceInfo dev = ResolveSelectedDevice(devs);
            if (dev == null || string.IsNullOrWhiteSpace(dev.CanDuid))
            {
                devs = await RefreshDevicesAsync(ct).ConfigureAwait(false);
                dev = ResolveSelectedDevice(devs);
            }
            if (dev == null)
            {
                throw new InvalidOperationException("未在当前 PSN 账号下找到已绑定的 PS5 主机。");
            }
            if (string.IsNullOrWhiteSpace(dev.CanDuid))
            {
                throw new InvalidOperationException("未获取到 PS5 云端控制 ID (CAN DUID)，请确认主机已在 PS5 设置中开启「保持与互联网连接」并登录同一 PSN 账号。");
            }
            return dev;
        }

        public Ps5InstalledGame FindCachedInstalledGame(string npTitleId)
        {
            if (string.IsNullOrWhiteSpace(npTitleId)) return null;
            Ps5DeviceInfo dev = ResolveSelectedDevice(GetCachedDevicesSnapshot());
            if (dev == null || dev.InstalledGames == null) return null;
            string clean = npTitleId.Trim();
            string shortTid = Ps5FormatHelper.ToShortTitleId(clean);
            for (int i = 0; i < dev.InstalledGames.Count; i++)
            {
                Ps5InstalledGame ig = dev.InstalledGames[i];
                if (ig == null) continue;
                if (string.Equals(ig.TitleId, clean, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(ig.EffectiveShortTitleId, shortTid, StringComparison.OrdinalIgnoreCase))
                {
                    return ig;
                }
            }
            return null;
        }

        public async Task<Ps5CanCommandStatus> LaunchGameOnConsoleAsync(string npTitleId, bool waitCompletion, CancellationToken ct)
        {
            Ps5DeviceInfo dev = await EnsureSelectedDeviceWithCanAsync(ct).ConfigureAwait(false);
            return await _cloudClient.LaunchTitleOnConsoleAsync(dev.CanDuid, npTitleId, waitCompletion, ct).ConfigureAwait(false);
        }

        public async Task<Ps5CanCommandStatus> UninstallGameOnConsoleAsync(string npTitleId, string explicitStorage, CancellationToken ct)
        {
            Ps5DeviceInfo dev = await EnsureSelectedDeviceWithCanAsync(ct).ConfigureAwait(false);
            string storage = explicitStorage;
            if (string.IsNullOrWhiteSpace(storage))
            {
                Ps5InstalledGame inst = FindCachedInstalledGame(npTitleId);
                if (inst == null)
                {
                    await RefreshDevicesAsync(ct).ConfigureAwait(false);
                    inst = FindCachedInstalledGame(npTitleId);
                }
                storage = inst != null ? inst.EffectiveStorageLocation : "embedded";
            }

            var targets = new List<Ps5DeleteTitleTarget>
            {
                new Ps5DeleteTitleTarget
                {
                    TitleId = Ps5FormatHelper.ToShortTitleId(npTitleId),
                    Storage = storage
                }
            };
            Ps5CanCommandStatus st = await _cloudClient.DeleteTitlesOnConsoleAsync(dev.CanDuid, targets, true, ct).ConfigureAwait(false);
            if (st != null && st.IsSucceeded)
            {
                try { await SyncInstalledGamesAsync(ct).ConfigureAwait(false); } catch { }
            }
            return st;
        }

        public async Task<string> WakeConsoleSmartAsync(int waitSeconds, CancellationToken ct)
        {
            // 1. Prefer zero-config PSN Cloud enterWorkingMode (works without LAN credential and even remotely!)
            string cloudErr = null;
            try
            {
                Ps5DeviceInfo dev = await EnsureSelectedDeviceWithCanAsync(ct).ConfigureAwait(false);
                string cmdId = await _cloudClient.SendCloudPowerCommandAsync(dev.CanDuid, false, ct).ConfigureAwait(false);
                Ps5CanCommandStatus st = await _cloudClient.WaitForCanCommandAsync(cmdId, Math.Max(20, waitSeconds), ct).ConfigureAwait(false);
                try { await RefreshLanStatusAsync(ct).ConfigureAwait(false); } catch { }
                if (st != null && st.IsSucceeded)
                {
                    return "已通过 PSN 云端成功唤醒 " + dev.DeviceName + "！";
                }
                if (st != null && !string.IsNullOrEmpty(st.CommandId))
                {
                    return "已通过 PSN 云端向 " + dev.DeviceName + " 发送开机指令（状态：" + (st.CommandStatus ?? "处理中") + "）。";
                }
            }
            catch (Exception ex)
            {
                cloudErr = ex.Message;
                Logger.Debug("[PlayniteToolkit:PS5] Cloud enterWorkingMode failed, will try LAN fallback: " + ex.Message);
            }

            // 2. Fallback: LAN UDP 9302 WAKEUP if credential is configured
            string cred = _secretStore != null ? _secretStore.GetLanUserCredential() : string.Empty;
            if (!string.IsNullOrWhiteSpace(cred))
            {
                Ps5LanHostInfo host = await WakeConfiguredConsoleAsync(waitSeconds, ct).ConfigureAwait(false);
                if (host != null && host.IsAwake)
                {
                    return "已通过局域网 (UDP 9302) 成功唤醒 " + host.HostName + " (" + host.IpAddress + ")！";
                }
                return "已通过局域网发送唤醒包，请稍候查看主机指示灯。";
            }

            throw new InvalidOperationException("云端唤醒失败" + (string.IsNullOrEmpty(cloudErr) ? "" : "（" + cloudErr + "）") + "，且未配置局域网唤醒凭证。");
        }

        public async Task<string> PutConsoleToRestModeAsync(CancellationToken ct)
        {
            Ps5DeviceInfo dev = await EnsureSelectedDeviceWithCanAsync(ct).ConfigureAwait(false);
            string cmdId = await _cloudClient.SendCloudPowerCommandAsync(dev.CanDuid, true, ct).ConfigureAwait(false);
            Ps5CanCommandStatus st = await _cloudClient.WaitForCanCommandAsync(cmdId, 30, ct).ConfigureAwait(false);
            try { await RefreshLanStatusAsync(ct).ConfigureAwait(false); } catch { }
            if (st != null && st.IsSucceeded)
            {
                return "已通过 PSN 云端让 " + dev.DeviceName + " 进入待机休眠（Rest Mode）！";
            }
            return "已向 " + dev.DeviceName + " 发送待机休眠指令（状态：" + (st != null ? st.CommandStatus : "已发送") + "）。";
        }

        public async Task<Ps5LanHostInfo> WakeConfiguredConsoleAsync(int waitSeconds, CancellationToken ct)
        {
            string cred = _secretStore != null ? _secretStore.GetLanUserCredential() : string.Empty;
            if (string.IsNullOrWhiteSpace(cred))
            {
                throw new InvalidOperationException("尚未配置 PS5 局域网唤醒凭证 (user-credential / Chiaki regist_key)。请在「PS5 控制台与安装管理 → 局域网唤醒与串流配置」中填入并保存。");
            }
            ToolkitSettings s = _plugin != null ? _plugin.Settings : null;
            string ip = s != null ? s.Ps5LanHostIp : string.Empty;
            Ps5LanHostInfo host = await Ps5LanClient.WakeUpAsync(ip, cred, waitSeconds, ct).ConfigureAwait(false);
            if (host != null)
            {
                lock (_stateLock)
                {
                    _cachedLanHost = host;
                }
                RaiseStateChanged();
            }
            return host;
        }

        public string ResolveEffectiveRemotePlayPath()
        {
            ToolkitSettings s = _plugin != null ? _plugin.Settings : null;
            if (s != null && !string.IsNullOrWhiteSpace(s.Ps5RemotePlayExePath) && File.Exists(s.Ps5RemotePlayExePath.Trim()))
            {
                return s.Ps5RemotePlayExePath.Trim();
            }
            return Ps5LanClient.AutoDetectRemotePlayExecutable();
        }

        public void RaiseStateChanged()
        {
            EventHandler h = StateChanged;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }
    }

    public sealed class Ps5InstallController : InstallController
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly Ps5Service _service;
        private readonly IPlayniteAPI _api;
        private CancellationTokenSource _cts;

        public Ps5InstallController(Game game, Ps5Service service, IPlayniteAPI api) : base(game)
        {
            _service = service;
            _api = api;
            Name = "远程安装到 " + (service != null ? service.GetSelectedDeviceDisplayName() : "PS5");
        }

        public override void Dispose()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                try { _cts.Dispose(); } catch { }
                _cts = null;
            }
            if (Game != null && _service != null)
            {
                _service.RemoveActiveDownload(Game.Id);
            }
            base.Dispose();
        }

        public override void Install(InstallActionArgs args)
        {
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;

            Task.Run(async delegate
            {
                try
                {
                    if (_service == null || Game == null)
                    {
                        InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                        return;
                    }

                    // 1. Resolve target console device
                    List<Ps5DeviceInfo> devices = _service.GetCachedDevicesSnapshot();
                    if (devices.Count == 0)
                    {
                        devices = await _service.RefreshDevicesAsync(ct).ConfigureAwait(false);
                    }
                    Ps5DeviceInfo device = _service.ResolveSelectedDevice(devices);
                    if (device == null)
                    {
                        ShowErrorOnUi("未找到已绑定的 PS5 主机。请确认已在 PlayStation 扩展中登录 PSN，且主机已登录同一账号并开启远程下载。");
                        InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                        return;
                    }

                    string titleId = (Game.GameId ?? string.Empty).Trim();

                    // Already installed on PS5? Sync immediately!
                    Ps5InstalledGame already = device.InstalledGames != null
                        ? device.InstalledGames.FirstOrDefault(x => x != null && string.Equals(x.TitleId, titleId, StringComparison.OrdinalIgnoreCase))
                        : null;
                    if (already != null)
                    {
                        UpdateGameInstallSizeOnUi(already.InstallationSizeBytes);
                        ShowNotification("《" + Game.Name + "》已在 " + device.DeviceName + " 上安装，已直接同步状态。");
                        InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData()));
                        return;
                    }

                    // 2. Resolve EntitlementId
                    Ps5EntitlementEntry ent = await _service.CloudClient.FindEntitlementByTitleIdAsync(titleId, ct).ConfigureAwait(false);
                    if (ent == null || string.IsNullOrEmpty(ent.EntitlementId))
                    {
                        ShowErrorOnUi("未在当前 PSN 账号的可下载库中找到《" + Game.Name + "》(" + titleId + ") 的数字版授权（可能是实体光盘版、跨服账号游戏或已下架内容），无法远程下载。");
                        InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                        return;
                    }

                    string platform = Ps5Service.InferPlatformForGame(Game, ent);

                    // 3. Trigger remote download via live verified initiateDownload GraphQL mutation
                    Ps5ScheduleResult sched = await _service.CloudClient.ScheduleRemoteDownloadAsync(
                        device.Duid, ent.EntitlementId, platform, ct).ConfigureAwait(false);

                    if (!sched.Success)
                    {
                        ShowErrorOnUi(sched.Message);
                        InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                        return;
                    }

                    var active = new Ps5ActiveDownloadState
                    {
                        PlayniteGameId = Game.Id,
                        GameName = Game.Name,
                        TitleId = titleId,
                        EntitlementId = ent.EntitlementId,
                        DeviceDuid = device.Duid,
                        DeviceName = device.DeviceName,
                        Status = "SCHEDULED",
                        StartedUtc = DateTime.UtcNow,
                        LastUpdatedUtc = DateTime.UtcNow
                    };
                    _service.SetActiveDownload(active);

                    ShowNotification("已向 " + device.DeviceName + " 推送远程下载：《" + Game.Name + "》。主机将在在线/待机联网时自动拉取。");

                    // 4. Poll live download progress until PLAYABLE / installed on PS5 SSD or cancelled
                    string commandId = null;
                    int pollCount = 0;
                    while (!ct.IsCancellationRequested)
                    {
                        int delaySec = pollCount < 4 ? 5 : 12;
                        await Task.Delay(TimeSpan.FromSeconds(delaySec), ct).ConfigureAwait(false);
                        pollCount++;

                        // 4a. Try byte-level progress
                        try
                        {
                            Ps5DownloadProgress prog = string.IsNullOrEmpty(commandId)
                                ? await _service.CloudClient.GetDownloadProgressAsync(device.Duid, ent.EntitlementId, ct).ConfigureAwait(false)
                                : await _service.CloudClient.PollDownloadProgressAsync(commandId, device.Duid, ent.EntitlementId, ct).ConfigureAwait(false);

                            if (prog != null)
                            {
                                if (!string.IsNullOrEmpty(prog.CommandId)) commandId = prog.CommandId;
                                active.DownloadedBytes = prog.DownloadedBytes;
                                active.TotalBytes = prog.TotalBytes;
                                active.RemainingSeconds = prog.RemainingSeconds;
                                if (!string.IsNullOrEmpty(prog.Status)) active.Status = prog.Status;
                                active.LastUpdatedUtc = DateTime.UtcNow;
                                _service.SetActiveDownload(active);

                                if (string.Equals(prog.Status, "PLAYABLE", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(prog.Status, "INSTALLED", StringComparison.OrdinalIgnoreCase))
                                {
                                    UpdateGameInstallSizeOnUi(prog.TotalBytes);
                                    _service.RemoveActiveDownload(Game.Id);
                                    ShowNotification("《" + Game.Name + "》已在 " + device.DeviceName + " 上下载完成！");
                                    InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData()));
                                    return;
                                }
                            }
                        }
                        catch (Exception exProg)
                        {
                            Logger.Debug("[PlayniteToolkit:PS5] Download progress poll note: " + exProg.Message);
                        }

                        // 4b. Every 2 cycles, also check GetRemoteDownloadList & getUserDevices SSD state
                        if (pollCount % 2 == 0)
                        {
                            try
                            {
                                List<Ps5DownloadItem> list = await _service.CloudClient.GetRemoteDownloadListAsync(device.Duid, platform, ct).ConfigureAwait(false);
                                Ps5DownloadItem match = list.FirstOrDefault(x =>
                                    string.Equals(x.EntitlementId, ent.EntitlementId, StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(x.TitleId, titleId, StringComparison.OrdinalIgnoreCase));
                                if (match != null && !string.IsNullOrEmpty(match.Status))
                                {
                                    active.Status = match.Status;
                                    active.LastUpdatedUtc = DateTime.UtcNow;
                                    _service.SetActiveDownload(active);
                                    if (string.Equals(match.Status, "PLAYABLE", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(match.Status, "INSTALLED", StringComparison.OrdinalIgnoreCase))
                                    {
                                        List<Ps5DeviceInfo> freshDevs = await _service.RefreshDevicesAsync(ct).ConfigureAwait(false);
                                        Ps5DeviceInfo freshDev = _service.ResolveSelectedDevice(freshDevs);
                                        Ps5InstalledGame freshInst = freshDev != null && freshDev.InstalledGames != null
                                            ? freshDev.InstalledGames.FirstOrDefault(x => string.Equals(x.TitleId, titleId, StringComparison.OrdinalIgnoreCase))
                                            : null;
                                        if (freshInst != null) UpdateGameInstallSizeOnUi(freshInst.InstallationSizeBytes);
                                        _service.RemoveActiveDownload(Game.Id);
                                        ShowNotification("《" + Game.Name + "》已在 " + device.DeviceName + " 上准备就绪！");
                                        InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData()));
                                        return;
                                    }
                                }
                            }
                            catch { }
                        }

                        if (pollCount % 6 == 0)
                        {
                            try
                            {
                                List<Ps5DeviceInfo> freshDevs = await _service.RefreshDevicesAsync(ct).ConfigureAwait(false);
                                Ps5DeviceInfo freshDev = _service.ResolveSelectedDevice(freshDevs);
                                Ps5InstalledGame freshInst = freshDev != null && freshDev.InstalledGames != null
                                    ? freshDev.InstalledGames.FirstOrDefault(x => string.Equals(x.TitleId, titleId, StringComparison.OrdinalIgnoreCase))
                                    : null;
                                if (freshInst != null)
                                {
                                    UpdateGameInstallSizeOnUi(freshInst.InstallationSizeBytes);
                                    _service.RemoveActiveDownload(Game.Id);
                                    ShowNotification("《" + Game.Name + "》已检测到安装在 " + device.DeviceName + " SSD 上！");
                                    InvokeOnInstalled(new GameInstalledEventArgs(new GameInstallationData()));
                                    return;
                                }
                            }
                            catch { }
                        }
                    }

                    _service.RemoveActiveDownload(Game.Id);
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }
                catch (OperationCanceledException)
                {
                    if (_service != null && Game != null) _service.RemoveActiveDownload(Game.Id);
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit:PS5] Remote install failed for " + (Game != null ? Game.Name : string.Empty));
                    if (_service != null && Game != null) _service.RemoveActiveDownload(Game.Id);
                    ShowErrorOnUi("PS5 远程安装失败：" + ex.Message);
                    InvokeOnInstallationCancelled(new GameInstallationCancelledEventArgs());
                }
            });
        }

        private void UpdateGameInstallSizeOnUi(long bytes)
        {
            if (bytes <= 0 || _api == null || _api.Database == null || _api.Database.Games == null || Game == null) return;
            Action work = delegate
            {
                try
                {
                    Game dbGame = _api.Database.Games.Get(Game.Id);
                    if (dbGame != null)
                    {
                        dbGame.InstallSize = (ulong)bytes;
                        dbGame.LastSizeScanDate = DateTime.Now;
                        _api.Database.Games.Update(dbGame);
                    }
                }
                catch { }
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

        private void ShowNotification(string text)
        {
            if (_api == null || _api.Notifications == null) return;
            try
            {
                _api.Notifications.Add(new NotificationMessage(
                    "PlayniteToolkit_PS5_" + (Game != null ? Game.Id.ToString("N") : Guid.NewGuid().ToString("N")),
                    text,
                    NotificationType.Info));
            }
            catch { }
        }

        private void ShowErrorOnUi(string text)
        {
            if (_api == null || _api.Dialogs == null) return;
            Action work = delegate
            {
                try { _api.Dialogs.ShowErrorMessage(text, "Playnite Toolkit — PS5 远程安装"); } catch { }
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
    }

    public sealed class Ps5UninstallController : UninstallController
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly Ps5Service _service;
        private readonly IPlayniteAPI _api;

        public Ps5UninstallController(Game game, Ps5Service service, IPlayniteAPI api) : base(game)
        {
            _service = service;
            _api = api;
            Name = "从 " + (service != null ? service.GetSelectedDeviceDisplayName() : "PS5") + " 远程卸载";
        }

        public override void Uninstall(UninstallActionArgs args)
        {
            Ps5InstalledGame cached = (_service != null && Game != null) ? _service.FindCachedInstalledGame(Game.GameId) : null;
            string driveLabel = cached != null ? cached.StorageLabel : "PS5 SSD";
            long bytes = cached != null && cached.InstallationSizeBytes > 0
                ? cached.InstallationSizeBytes
                : (Game != null && Game.InstallSize.HasValue ? (long)Game.InstallSize.Value : 0);
            string sizeHint = bytes > 0 ? Ps5FormatHelper.FormatBytes(bytes) : "未知大小";
            string devName = _service != null ? _service.GetSelectedDeviceDisplayName() : "PS5";

            var optDelete = new MessageBoxOption("确认远程卸载（从 PS5 删除）", true, false);
            var optSyncOnly = new MessageBoxOption("仅重新同步已安装状态", false, false);
            var optCancel = new MessageBoxOption("取消", false, true);

            MessageBoxOption chosen = _api != null && _api.Dialogs != null
                ? _api.Dialogs.ShowMessage(
                    string.Format(
                        "确定通过 PSN 云端直接从 {0} 删除《{1}》吗？\r\n\r\n" +
                        "• 安装位置：{2}\r\n" +
                        "• 预计释放空间：{3}\r\n" +
                        "• 存档不会受影响（云存档与本地存档均会保留）。",
                        devName,
                        Game != null ? Game.Name : string.Empty,
                        driveLabel,
                        sizeHint),
                    "Playnite Toolkit — PS5 远程卸载确认",
                    MessageBoxImage.Warning,
                    new List<MessageBoxOption> { optDelete, optSyncOnly, optCancel })
                : optCancel;

            if (chosen == optDelete && _service != null && Game != null)
            {
                string explicitStorage = cached != null ? cached.EffectiveStorageLocation : null;
                Task.Run(async delegate
                {
                    try
                    {
                        ShowNotification("正在向 " + devName + " 发送远程卸载指令：《" + Game.Name + "》...");
                        Ps5CanCommandStatus st = await _service.UninstallGameOnConsoleAsync(
                            Game.GameId, explicitStorage, CancellationToken.None).ConfigureAwait(false);

                        if (st != null && st.IsSucceeded)
                        {
                            ShowNotification("《" + Game.Name + "》已从 " + devName + " (" + driveLabel + ") 远程卸载完成！");
                            InvokeOnUninstalled();
                            return;
                        }

                        string errDetail = st != null && !string.IsNullOrEmpty(st.ErrorMessage)
                            ? st.ErrorMessage
                            : ("命令结果：" + (st != null ? (st.CommandStatus + " / " + st.CommandResult) : "未知"));
                        ShowErrorOnUi("PS5 远程卸载未完成：" + errDetail + "\r\n请确认主机已开启「待机时保持网络连接」，且当前未处于运行该游戏状态。");
                        ResetUninstallingFlagOnUi();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error(ex, "[PlayniteToolkit:PS5] Remote uninstall failed for " + Game.Name);
                        ShowErrorOnUi("PS5 远程卸载失败：" + ex.Message);
                        ResetUninstallingFlagOnUi();
                    }
                });
                return;
            }

            if (chosen == optSyncOnly && _service != null)
            {
                Task.Run(async delegate
                {
                    Ps5SyncResult sync = await _service.SyncInstalledGamesAsync(CancellationToken.None).ConfigureAwait(false);
                    if (!sync.Success)
                    {
                        ShowErrorOnUi("同步 PS5 状态失败：" + sync.ErrorMessage);
                        ResetUninstallingFlagOnUi();
                        return;
                    }

                    Ps5InstalledGame still = Game != null ? _service.FindCachedInstalledGame(Game.GameId) : null;
                    if (still == null)
                    {
                        InvokeOnUninstalled();
                    }
                    else
                    {
                        ShowInfoOnUi("PS5 云端列表显示《" + (Game != null ? Game.Name : string.Empty) + "》仍安装在 " + still.StorageLabel + " 上，已保持已安装标记。");
                        ResetUninstallingFlagOnUi();
                    }
                });
                return;
            }

            ResetUninstallingFlagOnUi();
        }

        private void ShowNotification(string text)
        {
            if (_api == null || _api.Notifications == null) return;
            try
            {
                _api.Notifications.Add(new NotificationMessage(
                    "PlayniteToolkit_PS5_Uninst_" + (Game != null ? Game.Id.ToString("N") : Guid.NewGuid().ToString("N")),
                    text,
                    NotificationType.Info));
            }
            catch { }
        }

        private void ResetUninstallingFlagOnUi()
        {
            if (_api == null || _api.Database == null || _api.Database.Games == null || Game == null) return;
            Action work = delegate
            {
                try
                {
                    Game dbGame = _api.Database.Games.Get(Game.Id);
                    if (dbGame != null && dbGame.IsUninstalling)
                    {
                        dbGame.IsUninstalling = false;
                        _api.Database.Games.Update(dbGame);
                    }
                }
                catch { }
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

        private void ShowInfoOnUi(string msg)
        {
            if (_api == null || _api.Dialogs == null) return;
            Action work = delegate { try { _api.Dialogs.ShowMessage(msg, "Playnite Toolkit — PS5"); } catch { } };
            if (Application.Current != null && Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                Application.Current.Dispatcher.BeginInvoke(work);
            else work();
        }

        private void ShowErrorOnUi(string msg)
        {
            if (_api == null || _api.Dialogs == null) return;
            Action work = delegate { try { _api.Dialogs.ShowErrorMessage(msg, "Playnite Toolkit — PS5"); } catch { } };
            if (Application.Current != null && Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                Application.Current.Dispatcher.BeginInvoke(work);
            else work();
        }
    }

    public sealed class Ps5PlayController : PlayController
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly PlayniteToolkitPlugin _plugin;
        private readonly Ps5Service _service;
        private readonly IPlayniteAPI _api;
        private CancellationTokenSource _cts;

        public Ps5PlayController(Game game, PlayniteToolkitPlugin plugin, Ps5Service service, IPlayniteAPI api) : base(game)
        {
            _plugin = plugin;
            _service = service;
            _api = api;
            Name = "在 " + (service != null ? service.GetSelectedDeviceDisplayName() : "PS5") + " 上游玩";
        }

        public override void Dispose()
        {
            if (_cts != null)
            {
                try { _cts.Cancel(); } catch { }
                try { _cts.Dispose(); } catch { }
                _cts = null;
            }
            base.Dispose();
        }

        public override void Play(PlayActionArgs args)
        {
            ToolkitSettings s = _plugin != null ? _plugin.Settings : new ToolkitSettings();
            string mode = (s != null && !string.IsNullOrWhiteSpace(s.Ps5PlayMode)) ? s.Ps5PlayMode : "Ask";

            if (string.Equals(mode, "Ask", StringComparison.OrdinalIgnoreCase))
            {
                string rpPath = _service != null ? _service.ResolveEffectiveRemotePlayPath() : string.Empty;
                string rpLabel = string.IsNullOrEmpty(rpPath)
                    ? "启动串流客户端 (未配置)"
                    : ("启动串流 (" + Path.GetFileNameWithoutExtension(rpPath) + ")");

                var optCloudLaunch = new MessageBoxOption("在主机上直接启动游戏 (Play on Console)", true, false);
                var optRp = new MessageBoxOption(rpLabel, false, false);
                var optWake = new MessageBoxOption("仅唤醒 PS5 开机", false, false);
                var optMgr = new MessageBoxOption("打开 PS5 控制台管理", false, false);
                var optCancel = new MessageBoxOption("取消", false, true);

                Ps5InstalledGame cached = (_service != null && Game != null) ? _service.FindCachedInstalledGame(Game.GameId) : null;
                string extra = cached != null
                    ? ("（" + cached.StorageLabel + (string.IsNullOrEmpty(Ps5FormatHelper.TranslateDiscStatus(cached.DiscStatus)) ? "" : " · " + Ps5FormatHelper.TranslateDiscStatus(cached.DiscStatus)) + "）")
                    : string.Empty;

                MessageBoxOption chosen = _api != null && _api.Dialogs != null
                    ? _api.Dialogs.ShowMessage(
                        "《" + (Game != null ? Game.Name : string.Empty) + "》已安装在 " + _service.GetSelectedDeviceDisplayName() + extra + "。\r\n请选择操作方式：",
                        "Playnite Toolkit — 在 PS5 上游玩",
                        MessageBoxImage.Question,
                        new List<MessageBoxOption> { optCloudLaunch, optRp, optWake, optMgr, optCancel })
                    : optCancel;

                if (chosen == optCancel || chosen == null)
                {
                    InvokeOnStopped(new GameStoppedEventArgs(0));
                    return;
                }
                if (chosen == optMgr)
                {
                    InvokeOnStopped(new GameStoppedEventArgs(0));
                    if (_plugin != null) _plugin.OpenPs5ManagerWindow();
                    return;
                }
                if (chosen == optCloudLaunch) mode = "CloudLaunch";
                else if (chosen == optRp) mode = "RemotePlay";
                else mode = "WakeLan";
            }

            if (string.Equals(mode, "CloudLaunch", StringComparison.OrdinalIgnoreCase))
            {
                StartCloudLaunchAction();
                return;
            }
            if (string.Equals(mode, "RemotePlay", StringComparison.OrdinalIgnoreCase))
            {
                StartRemotePlaySession(s);
                return;
            }

            StartWakeOnlyAction();
        }

        private void StartCloudLaunchAction()
        {
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;
            InvokeOnStarted();

            Task.Run(async delegate
            {
                try
                {
                    string devName = _service.GetSelectedDeviceDisplayName();
                    ShowNotification("正在唤醒 " + devName + " 并启动《" + (Game != null ? Game.Name : string.Empty) + "》...");
                    Ps5CanCommandStatus st = await _service.LaunchGameOnConsoleAsync(Game.GameId, true, ct).ConfigureAwait(false);
                    if (st != null && st.IsSucceeded)
                    {
                        ShowNotification("《" + Game.Name + "》已在 " + devName + " 上启动！");
                    }
                    else
                    {
                        string detail = st != null && !string.IsNullOrEmpty(st.ErrorMessage)
                            ? st.ErrorMessage
                            : ("状态：" + (st != null ? (st.CommandStatus + " / " + st.CommandResult) : "未知"));
                        ShowErrorOnUi("云端启动《" + Game.Name + "》未成功：" + detail + "\r\n（如果是实体光盘游戏，请确认光盘已插入光驱。）");
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit:PS5] Cloud launchTitle failed for " + (Game != null ? Game.Name : string.Empty));
                    ShowErrorOnUi("云端启动游戏失败：" + ex.Message);
                }
                finally
                {
                    InvokeOnStopped(new GameStoppedEventArgs(0));
                }
            });
        }

        private void StartWakeOnlyAction()
        {
            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;
            InvokeOnStarted();

            Task.Run(async delegate
            {
                try
                {
                    string msg = await _service.WakeConsoleSmartAsync(20, ct).ConfigureAwait(false);
                    ShowNotification(msg);
                }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    ShowErrorOnUi("唤醒 PS5 失败：" + ex.Message);
                }
                finally
                {
                    InvokeOnStopped(new GameStoppedEventArgs(0));
                }
            });
        }

        private void StartRemotePlaySession(ToolkitSettings s)
        {
            string exePath = _service != null ? _service.ResolveEffectiveRemotePlayPath() : string.Empty;
            if (string.IsNullOrEmpty(exePath) || !File.Exists(exePath))
            {
                ShowInfoOnUi("未检测到 Chiaki-ng 或官方 PS Remote Play 客户端。请先安装客户端并在「PS5 控制台与安装管理 → 局域网唤醒与串流配置」中指定可执行文件路径。");
                InvokeOnStopped(new GameStoppedEventArgs(0));
                if (_plugin != null) _plugin.OpenPs5ManagerWindow();
                return;
            }

            _cts = new CancellationTokenSource();
            CancellationToken ct = _cts.Token;
            bool wakeFirst = s != null && s.Ps5WakeBeforeRemotePlay;
            string extraArgs = s != null ? (s.Ps5RemotePlayArgs ?? string.Empty).Trim() : string.Empty;
            string hostIp = s != null ? (s.Ps5LanHostIp ?? string.Empty).Trim() : string.Empty;
            if (!string.IsNullOrEmpty(extraArgs) && !string.IsNullOrEmpty(hostIp))
            {
                extraArgs = extraArgs.Replace("{ip}", hostIp);
            }

            Task.Run(async delegate
            {
                Stopwatch sw = Stopwatch.StartNew();
                try
                {
                    if (wakeFirst && _service != null)
                    {
                        try
                        {
                            await _service.WakeConsoleSmartAsync(12, ct).ConfigureAwait(false);
                        }
                        catch (Exception exWake)
                        {
                            Logger.Debug("[PlayniteToolkit:PS5] Pre-RemotePlay wake skipped/failed: " + exWake.Message);
                        }
                    }

                    var psi = new ProcessStartInfo
                    {
                        FileName = exePath,
                        Arguments = extraArgs,
                        WorkingDirectory = Path.GetDirectoryName(exePath) ?? string.Empty,
                        UseShellExecute = true
                    };

                    using (Process proc = Process.Start(psi))
                    {
                        InvokeOnStarted();
                        if (proc != null)
                        {
                            while (!proc.HasExited && !ct.IsCancellationRequested)
                            {
                                await Task.Delay(1000, ct).ConfigureAwait(false);
                            }
                        }
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit:PS5] Failed launching Remote Play client.");
                    ShowErrorOnUi("启动串流客户端失败：" + ex.Message);
                }
                finally
                {
                    sw.Stop();
                    ulong elapsed = (ulong)Math.Max(0, (long)sw.Elapsed.TotalSeconds);
                    InvokeOnStopped(new GameStoppedEventArgs(elapsed));
                }
            });
        }

        private void ShowNotification(string text)
        {
            if (_api == null || _api.Notifications == null) return;
            try
            {
                _api.Notifications.Add(new NotificationMessage(
                    "PlayniteToolkit_PS5_Play_" + (Game != null ? Game.Id.ToString("N") : Guid.NewGuid().ToString("N")),
                    text,
                    NotificationType.Info));
            }
            catch { }
        }

        private void ShowInfoOnUi(string msg)
        {
            if (_api == null || _api.Dialogs == null) return;
            Action work = delegate { try { _api.Dialogs.ShowMessage(msg, "Playnite Toolkit — PS5"); } catch { } };
            if (Application.Current != null && Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                Application.Current.Dispatcher.BeginInvoke(work);
            else work();
        }

        private void ShowErrorOnUi(string msg)
        {
            if (_api == null || _api.Dialogs == null) return;
            Action work = delegate { try { _api.Dialogs.ShowErrorMessage(msg, "Playnite Toolkit — PS5"); } catch { } };
            if (Application.Current != null && Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                Application.Current.Dispatcher.BeginInvoke(work);
            else work();
        }
    }
}
