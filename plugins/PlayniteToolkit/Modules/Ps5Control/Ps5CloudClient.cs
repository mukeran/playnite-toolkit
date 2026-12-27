using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public sealed class Ps5CloudClient
    {
        private const string GraphQlEndpoint = "https://web.np.playstation.com/api/graphql/v1/op";
        private const string EntitlementsV2Endpoint = "https://m.np.playstation.com/api/entitlement/v2/users/me/internal/entitlements";
        private const string CanBaseUrl = "https://m.np.playstation.com/api/cloudAssistedNavigation";
        private const string PsAppVersionHeader = "26.11.2";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Regex TitleIdInEntitlementRx = new Regex(@"((?:PPSA|CUSA)\d{5}_00)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly HttpClient SharedHttp = CreateClient();

        private readonly PsnAuthProvider _auth;
        private readonly string _hashesPath;
        private readonly string _entitlementCachePath;
        private readonly object _cacheLock = new object();

        private Ps5HashConfig _hashes;
        private Dictionary<string, Ps5EntitlementEntry> _entitlementByTitleId = new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);
        private DateTime _entitlementCacheUtc = DateTime.MinValue;

        private static HttpClient CreateClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }

            var handler = new HttpClientHandler
            {
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            };
            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(25);
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept", "application/json");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Accept-Language", "zh-Hans,zh;q=0.9,en-US;q=0.8");
            return client;
        }

        public Ps5CloudClient(PsnAuthProvider auth, string userDataDir)
        {
            _auth = auth;
            string dir = string.IsNullOrEmpty(userDataDir) ? Path.GetTempPath() : userDataDir;
            _hashesPath = Path.Combine(dir, "ps5_hashes.json");
            _entitlementCachePath = Path.Combine(dir, "ps5_entitlement_cache.json");
            LoadHashes();
            LoadEntitlementCacheFromDisk();
        }

        public Ps5HashConfig GetHashConfig()
        {
            lock (_cacheLock)
            {
                return _hashes;
            }
        }

        private void LoadHashes()
        {
            lock (_cacheLock)
            {
                Ps5HashConfig cfg = null;
                try
                {
                    if (File.Exists(_hashesPath))
                    {
                        cfg = JsonConvert.DeserializeObject<Ps5HashConfig>(File.ReadAllText(_hashesPath, Encoding.UTF8));
                    }
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "[PlayniteToolkit:PS5] Failed loading ps5_hashes.json; using defaults.");
                }
                if (cfg == null)
                {
                    cfg = new Ps5HashConfig();
                }
                cfg.EnsureDefaults();
                _hashes = cfg;
            }
        }

        private void LoadEntitlementCacheFromDisk()
        {
            lock (_cacheLock)
            {
                try
                {
                    if (!File.Exists(_entitlementCachePath)) return;
                    string json = File.ReadAllText(_entitlementCachePath, Encoding.UTF8);
                    var items = JsonConvert.DeserializeObject<List<Ps5EntitlementEntry>>(json);
                    if (items == null) return;

                    var map = new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);
                    for (int i = 0; i < items.Count; i++)
                    {
                        Ps5EntitlementEntry e = items[i];
                        if (e != null && !string.IsNullOrEmpty(e.TitleId) && !string.IsNullOrEmpty(e.EntitlementId))
                        {
                            map[e.TitleId] = e;
                        }
                    }
                    _entitlementByTitleId = map;
                    _entitlementCacheUtc = File.GetLastWriteTimeUtc(_entitlementCachePath);
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit:PS5] Failed loading entitlement cache.");
                }
            }
        }

        private void SaveEntitlementCacheToDisk(Dictionary<string, Ps5EntitlementEntry> map)
        {
            try
            {
                string dir = Path.GetDirectoryName(_entitlementCachePath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }
                var list = new List<Ps5EntitlementEntry>(map.Values);
                File.WriteAllText(_entitlementCachePath, JsonConvert.SerializeObject(list, Formatting.None), Utf8NoBom);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:PS5] Failed saving entitlement cache.");
            }
        }

        public async Task<List<Ps5DeviceInfo>> GetDevicesAsync(CancellationToken ct)
        {
            Task<List<Ps5DeviceInfo>> gqlTask = GetGraphQlDevicesSafeAsync(ct);
            Task<List<Ps5DeviceInfo>> canTask = GetCanClientsSafeAsync(ct);
            await Task.WhenAll(gqlTask, canTask).ConfigureAwait(false);

            List<Ps5DeviceInfo> gqlDevices = gqlTask.Result ?? new List<Ps5DeviceInfo>();
            List<Ps5DeviceInfo> canDevices = canTask.Result ?? new List<Ps5DeviceInfo>();

            if (gqlDevices.Count == 0 && canDevices.Count == 0)
            {
                // Retry GraphQL directly so callers get a meaningful auth/network exception
                string hash = GetHashConfig().GetUserDevices;
                string raw = await ExecuteGraphQlGetAsync("getUserDevices", hash, "{}", ct).ConfigureAwait(false);
                return ParseDevicesResponse(raw);
            }

            return MergeGraphQlAndCanDevices(gqlDevices, canDevices);
        }

        private async Task<List<Ps5DeviceInfo>> GetGraphQlDevicesSafeAsync(CancellationToken ct)
        {
            try
            {
                string hash = GetHashConfig().GetUserDevices;
                string raw = await ExecuteGraphQlGetAsync("getUserDevices", hash, "{}", ct).ConfigureAwait(false);
                return ParseDevicesResponse(raw);
            }
            catch (Exception ex)
            {
                Logger.Debug("[PlayniteToolkit:PS5] getUserDevices fetch failed (will try CAN v2): " + ex.Message);
                return new List<Ps5DeviceInfo>();
            }
        }

        private async Task<List<Ps5DeviceInfo>> GetCanClientsSafeAsync(CancellationToken ct)
        {
            try
            {
                return await GetCanClientsAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Debug("[PlayniteToolkit:PS5] cloudAssistedNavigation clients fetch failed: " + ex.Message);
                return new List<Ps5DeviceInfo>();
            }
        }

        public async Task<List<Ps5DeviceInfo>> GetCanClientsAsync(CancellationToken ct)
        {
            string url = CanBaseUrl + "/v2/users/me/clients?platform=PS5&includeFields=device%2CsystemData";
            string raw = await ExecuteCanRequestAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            return ParseCanClientsResponse(raw);
        }

        public static List<Ps5DeviceInfo> ParseCanClientsResponse(string rawJson)
        {
            var result = new List<Ps5DeviceInfo>();
            if (string.IsNullOrWhiteSpace(rawJson)) return result;

            JObject root = JObject.Parse(rawJson);
            JArray clients = root["clients"] as JArray;
            if (clients == null) return result;

            for (int i = 0; i < clients.Count; i++)
            {
                JObject c = clients[i] as JObject;
                if (c == null) continue;

                JObject devObj = c["device"] as JObject;
                var info = new Ps5DeviceInfo
                {
                    CanDuid = ReadString(c["duid"]),
                    DevicePlatform = ReadString(c["platform"]),
                    DeviceName = devObj != null ? ReadString(devObj["name"]) : string.Empty
                };

                if (devObj != null)
                {
                    JArray wakeModes = devObj["wakeupEnabledPowerModes"] as JArray;
                    if (wakeModes != null)
                    {
                        for (int k = 0; k < wakeModes.Count; k++)
                        {
                            string w = ReadString(wakeModes[k]);
                            if (!string.IsNullOrEmpty(w)) info.WakeupEnabledPowerModes.Add(w);
                        }
                    }
                    JArray features = devObj["enabledFeatures"] as JArray;
                    if (features != null)
                    {
                        for (int k = 0; k < features.Count; k++)
                        {
                            string f = ReadString(features[k]);
                            if (!string.IsNullOrEmpty(f)) info.EnabledFeatures.Add(f);
                        }
                    }
                }

                JObject sysData = c["systemData"] as JObject;
                if (sysData != null)
                {
                    JObject storage = sysData["storage"] as JObject;
                    if (storage != null)
                    {
                        string[] driveOrder = new string[] { "embedded", "m2Extended", "mounted" };
                        for (int d = 0; d < driveOrder.Length; d++)
                        {
                            JObject driveObj = storage[driveOrder[d]] as JObject;
                            if (driveObj != null)
                            {
                                long freeBytes = ReadLong(driveObj["freeSize"]);
                                long totalBytes = ReadLong(driveObj["totalSize"]);
                                if (totalBytes > 0 || freeBytes > 0)
                                {
                                    info.StorageDrives.Add(new Ps5StorageDriveInfo
                                    {
                                        DriveKey = driveOrder[d],
                                        FreeBytes = freeBytes,
                                        TotalBytes = totalBytes
                                    });
                                }
                            }
                        }
                        info.AvailableSpaceBytes = info.TotalFreeSpaceBytes;
                    }

                    JObject instObj = sysData["installedTitles"] as JObject;
                    JArray titles = instObj != null ? instObj["titles"] as JArray : null;
                    if (titles != null)
                    {
                        for (int t = 0; t < titles.Count; t++)
                        {
                            JObject item = titles[t] as JObject;
                            if (item == null) continue;
                            string npTid = ReadString(item["npTitleId"]);
                            string shortTid = ReadString(item["titleId"]);
                            if (string.IsNullOrEmpty(npTid) && !string.IsNullOrEmpty(shortTid))
                            {
                                npTid = shortTid + "_00";
                            }
                            if (string.IsNullOrEmpty(npTid)) continue;

                            var ig = new Ps5InstalledGame
                            {
                                TitleId = npTid,
                                ShortTitleId = string.IsNullOrEmpty(shortTid) ? Ps5FormatHelper.ToShortTitleId(npTid) : shortTid,
                                Name = ReadString(item["comment"]),
                                InstallationSizeBytes = ReadLong(item["size"]),
                                StorageLocation = ReadString(item["storage"]),
                                DisplayLocationSpace = ReadString(item["displayLocationSpace"]),
                                InstalledVersion = ReadString(item["version"]),
                                DiscStatus = ReadString(item["disc"])
                            };
                            string plat = ReadString(item["psPlatform"]);
                            if (!string.IsNullOrEmpty(plat)) ig.TargetPlatforms.Add(plat);
                            info.InstalledGames.Add(ig);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(info.CanDuid))
                {
                    result.Add(info);
                }
            }
            return result;
        }

        public static List<Ps5DeviceInfo> MergeGraphQlAndCanDevices(List<Ps5DeviceInfo> gqlDevices, List<Ps5DeviceInfo> canDevices)
        {
            if (gqlDevices == null || gqlDevices.Count == 0) return canDevices ?? new List<Ps5DeviceInfo>();
            if (canDevices == null || canDevices.Count == 0) return gqlDevices;

            var unmatchedCan = new List<Ps5DeviceInfo>(canDevices);
            for (int i = 0; i < gqlDevices.Count; i++)
            {
                Ps5DeviceInfo g = gqlDevices[i];
                Ps5DeviceInfo matched = null;

                // Match by exact device name first, then single-PS5 fallback
                for (int k = 0; k < unmatchedCan.Count; k++)
                {
                    if (!string.IsNullOrWhiteSpace(g.DeviceName) &&
                        string.Equals(g.DeviceName.Trim(), (unmatchedCan[k].DeviceName ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        matched = unmatchedCan[k];
                        unmatchedCan.RemoveAt(k);
                        break;
                    }
                }
                if (matched == null && gqlDevices.Count == 1 && unmatchedCan.Count == 1)
                {
                    matched = unmatchedCan[0];
                    unmatchedCan.RemoveAt(0);
                }

                if (matched == null) continue;

                g.CanDuid = matched.CanDuid;
                if (string.IsNullOrWhiteSpace(g.DeviceName)) g.DeviceName = matched.DeviceName;
                if (matched.StorageDrives != null && matched.StorageDrives.Count > 0)
                {
                    g.StorageDrives = matched.StorageDrives;
                    g.AvailableSpaceBytes = matched.TotalFreeSpaceBytes;
                }
                g.WakeupEnabledPowerModes = matched.WakeupEnabledPowerModes;
                g.EnabledFeatures = matched.EnabledFeatures;

                // Enrich installed games with storage drive (embedded/m2Extended/mounted), version, disc status & game/media space
                var canByTid = new Dictionary<string, Ps5InstalledGame>(StringComparer.OrdinalIgnoreCase);
                for (int t = 0; t < matched.InstalledGames.Count; t++)
                {
                    Ps5InstalledGame cig = matched.InstalledGames[t];
                    if (cig != null && !string.IsNullOrEmpty(cig.TitleId))
                    {
                        canByTid[cig.TitleId] = cig;
                    }
                }

                var seenTids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int t = 0; t < g.InstalledGames.Count; t++)
                {
                    Ps5InstalledGame gig = g.InstalledGames[t];
                    if (gig == null || string.IsNullOrEmpty(gig.TitleId)) continue;
                    seenTids.Add(gig.TitleId);

                    Ps5InstalledGame cig;
                    if (canByTid.TryGetValue(gig.TitleId, out cig))
                    {
                        gig.ShortTitleId = cig.ShortTitleId;
                        gig.StorageLocation = cig.StorageLocation;
                        gig.DisplayLocationSpace = cig.DisplayLocationSpace;
                        gig.InstalledVersion = cig.InstalledVersion;
                        gig.DiscStatus = cig.DiscStatus;
                        if (string.IsNullOrWhiteSpace(gig.Name) && !string.IsNullOrWhiteSpace(cig.Name))
                        {
                            gig.Name = cig.Name;
                        }
                        if (gig.InstallationSizeBytes <= 0 && cig.InstallationSizeBytes > 0)
                        {
                            gig.InstallationSizeBytes = cig.InstallationSizeBytes;
                        }
                    }
                    else
                    {
                        gig.ShortTitleId = Ps5FormatHelper.ToShortTitleId(gig.TitleId);
                    }
                }

                // Append any title present in CAN installedTitles that wasn't in GraphQL list
                for (int t = 0; t < matched.InstalledGames.Count; t++)
                {
                    Ps5InstalledGame cig = matched.InstalledGames[t];
                    if (cig != null && !string.IsNullOrEmpty(cig.TitleId) && !seenTids.Contains(cig.TitleId))
                    {
                        g.InstalledGames.Add(cig);
                    }
                }
            }

            for (int k = 0; k < unmatchedCan.Count; k++)
            {
                gqlDevices.Add(unmatchedCan[k]);
            }
            return gqlDevices;
        }

        public static string BuildLaunchTitleCommandBody(string canDuid, string npTitleId)
        {
            string shortTid = Ps5FormatHelper.ToShortTitleId(npTitleId);
            var payload = new
            {
                commandDetail = new
                {
                    platform = "PS5",
                    duid = canDuid,
                    commandType = "launchTitle",
                    parameters = new
                    {
                        titleIds = new string[] { shortTid }
                    }
                }
            };
            return JsonConvert.SerializeObject(payload, Formatting.None);
        }

        public static string BuildDeleteTitlesCommandBody(string canDuid, IList<Ps5DeleteTitleTarget> targets)
        {
            var titleItems = new List<object>();
            if (targets != null)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Ps5DeleteTitleTarget t = targets[i];
                    if (t == null || string.IsNullOrWhiteSpace(t.TitleId)) continue;
                    titleItems.Add(new
                    {
                        titleId = Ps5FormatHelper.ToShortTitleId(t.TitleId),
                        storage = string.IsNullOrWhiteSpace(t.Storage) ? "embedded" : t.Storage.Trim()
                    });
                }
            }

            var payload = new
            {
                commandDetail = new
                {
                    platform = "PS5",
                    duid = canDuid,
                    commandType = "storageManagement",
                    parameters = new
                    {
                        operation = "delete",
                        titles = titleItems
                    }
                }
            };
            return JsonConvert.SerializeObject(payload, Formatting.None);
        }

        public static string BuildPowerModeCommandBody(string canDuid, bool enterRestMode)
        {
            var payload = new
            {
                commandDetail = new
                {
                    platform = "PS5",
                    duid = canDuid,
                    commandType = enterRestMode ? "enterRestMode" : "enterWorkingMode"
                }
            };
            return JsonConvert.SerializeObject(payload, Formatting.None);
        }

        public async Task<string> PostCanCommandAsync(string bodyJson, CancellationToken ct)
        {
            string url = CanBaseUrl + "/v2/users/me/commands";
            string raw = await ExecuteCanRequestAsync(HttpMethod.Post, url, bodyJson, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            JObject jo = JObject.Parse(raw);
            return ReadString(jo["commandId"]);
        }

        public async Task<Ps5CanCommandStatus> GetCanCommandStatusAsync(string commandId, CancellationToken ct)
        {
            string url = CanBaseUrl + "/v2/users/me/commands?platform=PS5&commandIds=" + Uri.EscapeDataString(commandId ?? string.Empty);
            Tuple<string, int> res = await ExecuteCanRequestWithIntervalAsync(HttpMethod.Get, url, null, ct).ConfigureAwait(false);
            Ps5CanCommandStatus status = ParseCanCommandStatusResponse(res.Item1, commandId);
            if (res.Item2 > 0) status.PollIntervalSeconds = res.Item2;
            return status;
        }

        public async Task DeleteCanCommandAsync(string commandId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(commandId)) return;
            string url = CanBaseUrl + "/v2/users/me/commands?commandIds=" + Uri.EscapeDataString(commandId);
            await ExecuteCanRequestAsync(HttpMethod.Delete, url, null, ct).ConfigureAwait(false);
        }

        public static Ps5CanCommandStatus ParseCanCommandStatusResponse(string rawJson, string fallbackCommandId)
        {
            var st = new Ps5CanCommandStatus { CommandId = fallbackCommandId ?? string.Empty };
            if (string.IsNullOrWhiteSpace(rawJson)) return st;

            JObject root = JObject.Parse(rawJson);
            JArray cmds = root["commands"] as JArray;
            JObject cmd = (cmds != null && cmds.Count > 0) ? cmds[0] as JObject : root;
            if (cmd == null) return st;

            string cid = ReadString(cmd["commandId"]);
            if (!string.IsNullOrEmpty(cid)) st.CommandId = cid;
            st.CommandStatus = ReadString(cmd["commandStatus"]);
            st.CommandResult = ReadString(cmd["commandResult"]);

            JArray actions = cmd["actions"] as JArray;
            if (actions != null)
            {
                for (int i = 0; i < actions.Count; i++)
                {
                    JObject a = actions[i] as JObject;
                    if (a == null) continue;
                    JObject detail = a["actionProcessingDetail"] as JObject;
                    if (detail != null)
                    {
                        JArray titles = detail["titles"] as JArray;
                        if (titles != null)
                        {
                            for (int t = 0; t < titles.Count; t++)
                            {
                                JObject ti = titles[t] as JObject;
                                if (ti == null) continue;
                                string tStatus = ReadString(ti["status"]);
                                string tid = ReadString(ti["titleId"]);
                                if (string.Equals(tStatus, "complete", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(tid))
                                {
                                    st.CompletedTitleIds.Add(tid);
                                }
                            }
                        }
                    }
                    JObject errObj = a["error"] as JObject;
                    if (errObj != null && string.IsNullOrEmpty(st.ErrorMessage))
                    {
                        string em = ReadString(errObj["message"]);
                        string ec = ReadString(errObj["code"]);
                        st.ErrorMessage = !string.IsNullOrEmpty(em) ? em : ec;
                    }
                }
            }
            return st;
        }

        public async Task<Ps5CanCommandStatus> WaitForCanCommandAsync(string commandId, int timeoutSeconds, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(commandId))
            {
                return new Ps5CanCommandStatus { CommandStatus = "COMPLETED", CommandResult = "SUCCEEDED" };
            }

            if (timeoutSeconds < 10) timeoutSeconds = 10;
            DateTime deadline = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            Ps5CanCommandStatus latest = new Ps5CanCommandStatus { CommandId = commandId };
            int intervalSec = 2;

            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(intervalSec), ct).ConfigureAwait(false);
                latest = await GetCanCommandStatusAsync(commandId, ct).ConfigureAwait(false);
                if (latest.IsCompleted)
                {
                    return latest;
                }
                intervalSec = latest.PollIntervalSeconds >= 2 && latest.PollIntervalSeconds <= 15
                    ? latest.PollIntervalSeconds
                    : 3;
            }

            latest.ErrorMessage = Loc.Format("LOCPlayniteToolkit_Ps5_ErrCanTimeout", "Timed out waiting for PS5 response ({0}s). Console may be offline or Rest Mode networking disabled.", timeoutSeconds);
            return latest;
        }

        public async Task<Ps5CanCommandStatus> LaunchTitleOnConsoleAsync(string canDuid, string npTitleId, bool waitForCompletion, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(canDuid))
                throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrMissingCanDuid", "Missing PS5 cloud control ID (CAN DUID). Refresh PS5 devices first."));
            string body = BuildLaunchTitleCommandBody(canDuid, npTitleId);
            string cmdId = await PostCanCommandAsync(body, ct).ConfigureAwait(false);
            if (!waitForCompletion)
            {
                return new Ps5CanCommandStatus { CommandId = cmdId, CommandStatus = "IN_PROGRESS" };
            }
            return await WaitForCanCommandAsync(cmdId, 90, ct).ConfigureAwait(false);
        }

        public async Task<Ps5CanCommandStatus> DeleteTitlesOnConsoleAsync(string canDuid, IList<Ps5DeleteTitleTarget> targets, bool waitForCompletion, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(canDuid))
                throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrMissingCanDuid", "Missing PS5 cloud control ID (CAN DUID). Refresh PS5 devices first."));
            if (targets == null || targets.Count == 0)
                throw new ArgumentException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrDeleteTargetsEmpty", "At least one game must be specified for deletion."), "targets");
            string body = BuildDeleteTitlesCommandBody(canDuid, targets);
            string cmdId = await PostCanCommandAsync(body, ct).ConfigureAwait(false);
            if (!waitForCompletion)
            {
                return new Ps5CanCommandStatus { CommandId = cmdId, CommandStatus = "IN_PROGRESS" };
            }
            return await WaitForCanCommandAsync(cmdId, 120, ct).ConfigureAwait(false);
        }

        public async Task<string> SendCloudPowerCommandAsync(string canDuid, bool enterRestMode, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(canDuid))
                throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrMissingCanDuid", "Missing PS5 cloud control ID (CAN DUID). Refresh PS5 devices first."));
            string body = BuildPowerModeCommandBody(canDuid, enterRestMode);
            return await PostCanCommandAsync(body, ct).ConfigureAwait(false);
        }

        public static List<Ps5DeviceInfo> ParseDevicesResponse(string rawJson)
        {
            var result = new List<Ps5DeviceInfo>();
            if (string.IsNullOrWhiteSpace(rawJson)) return result;

            JObject root = JObject.Parse(rawJson);
            ThrowIfGraphQlFatalError(root, "getUserDevices");

            JArray devices = root["data"] != null ? root["data"]["deviceStorageDetailsRetrieve"] as JArray : null;
            if (devices == null) return result;

            for (int i = 0; i < devices.Count; i++)
            {
                JObject d = devices[i] as JObject;
                if (d == null) continue;

                var info = new Ps5DeviceInfo
                {
                    Duid = ReadString(d["duid"]),
                    DeviceName = ReadString(d["deviceName"]),
                    DevicePlatform = ReadString(d["devicePlatform"])
                };

                JObject storage = d["deviceStorageDetails"] as JObject;
                if (storage != null)
                {
                    info.AvailableSpaceBytes = ReadLong(storage["deviceAvailableSpace"]);
                    JArray games = storage["installedGames"] as JArray;
                    if (games != null)
                    {
                        for (int k = 0; k < games.Count; k++)
                        {
                            JObject g = games[k] as JObject;
                            if (g == null) continue;
                            var ig = new Ps5InstalledGame
                            {
                                TitleId = ReadString(g["titleId"]),
                                Name = ReadString(g["name"]),
                                Title = ReadString(g["title"]),
                                InstallationSizeBytes = g["installationSize"] != null ? ReadLong(g["installationSize"]["bytes"]) : 0,
                                MediaUrl = g["media"] != null ? ReadString(g["media"]["url"]) : string.Empty
                            };
                            JArray plats = g["targetPlatforms"] as JArray;
                            if (plats != null)
                            {
                                for (int p = 0; p < plats.Count; p++)
                                {
                                    string pv = ReadString(plats[p]);
                                    if (!string.IsNullOrEmpty(pv)) ig.TargetPlatforms.Add(pv);
                                }
                            }
                            if (!string.IsNullOrEmpty(ig.TitleId))
                            {
                                info.InstalledGames.Add(ig);
                            }
                        }
                    }
                }

                if (!string.IsNullOrEmpty(info.Duid))
                {
                    result.Add(info);
                }
            }

            return result;
        }

        public async Task<List<Ps5DownloadItem>> GetRemoteDownloadListAsync(string duid, string platform, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(duid))
            {
                throw new ArgumentException("Device DUID is required.", "duid");
            }
            string plat = string.IsNullOrWhiteSpace(platform) ? "PS5" : platform.ToUpperInvariant();
            string varsJson = JsonConvert.SerializeObject(new
            {
                duid = duid,
                platform = plat
            });
            string hash = GetHashConfig().GetRemoteDownloadList;
            string raw = await ExecuteGraphQlGetAsync("GetRemoteDownloadList", hash, varsJson, ct).ConfigureAwait(false);
            return ParseRemoteDownloadListResponse(raw);
        }

        public static List<Ps5DownloadItem> ParseRemoteDownloadListResponse(string rawJson)
        {
            var result = new List<Ps5DownloadItem>();
            if (string.IsNullOrWhiteSpace(rawJson)) return result;

            JObject root = JObject.Parse(rawJson);
            ThrowIfGraphQlFatalError(root, "GetRemoteDownloadList");

            JToken listTok = root["data"] != null && root["data"]["remoteDownloadStatusesRetrieve"] != null
                ? root["data"]["remoteDownloadStatusesRetrieve"]["downloadStatuses"]
                : null;
            JArray arr = listTok as JArray;
            if (arr == null) return result;

            for (int i = 0; i < arr.Count; i++)
            {
                JObject item = arr[i] as JObject;
                if (item == null) continue;
                string entId = ReadString(item["entitlementId"]);
                result.Add(new Ps5DownloadItem
                {
                    EntitlementId = entId,
                    TitleId = ExtractTitleIdFromEntitlementId(entId),
                    Title = ReadString(item["title"]),
                    Platform = ReadString(item["platform"]),
                    Status = ReadString(item["status"]),
                    ReasonCode = ReadString(item["reasonCode"]),
                    MediaUrl = item["media"] != null ? ReadString(item["media"]["url"]) : string.Empty
                });
            }
            return result;
        }

        public async Task<Ps5DownloadProgress> GetDownloadProgressAsync(string duid, string entitlementId, CancellationToken ct)
        {
            string varsJson = JsonConvert.SerializeObject(new
            {
                duid = duid,
                entitlementId = entitlementId
            });
            string hash = GetHashConfig().DownloadProgress;
            string raw = await ExecuteGraphQlGetAsync("downloadProgress", hash, varsJson, ct).ConfigureAwait(false);
            return ParseDownloadProgressResponse(raw, "downloadProgressRetrieve");
        }

        public async Task<Ps5DownloadProgress> PollDownloadProgressAsync(string commandId, string duid, string entitlementId, CancellationToken ct)
        {
            string varsJson = JsonConvert.SerializeObject(new
            {
                commandId = commandId,
                duid = duid,
                entitlementId = entitlementId
            });
            string hash = GetHashConfig().PollDownloadProgress;
            string raw = await ExecuteGraphQlGetAsync("pollDownloadProgress", hash, varsJson, ct).ConfigureAwait(false);
            return ParseDownloadProgressResponse(raw, "pollDownloadProgressRetrieve");
        }

        public static Ps5DownloadProgress ParseDownloadProgressResponse(string rawJson, string fieldName)
        {
            if (string.IsNullOrWhiteSpace(rawJson)) return null;
            JObject root = JObject.Parse(rawJson);
            JObject data = root["data"] != null ? root["data"][fieldName] as JObject : null;
            if (data == null) return null;

            return new Ps5DownloadProgress
            {
                CommandId = ReadString(data["commandId"]),
                DownloadedBytes = ReadLong(data["downloadedSize"]),
                PlayableBytes = ReadLong(data["playableSize"]),
                TotalBytes = ReadLong(data["totalSize"]),
                RemainingSeconds = (int)ReadLong(data["remainingTime"]),
                PollIntervalSeconds = (int)ReadLong(data["pollInterval"]),
                Status = ReadString(data["status"])
            };
        }

        public static string BuildInitiateDownloadPayload(string duid, string entitlementId, string platform, string sha256Hash)
        {
            string plat = string.IsNullOrWhiteSpace(platform) ? "PS5" : platform.ToUpperInvariant();
            var scheduleItem = new Dictionary<string, object>();
            if (!string.IsNullOrWhiteSpace(duid))
            {
                scheduleItem["duid"] = duid;
            }
            scheduleItem["entitlementId"] = entitlementId;
            scheduleItem["platform"] = plat;

            var payload = new
            {
                operationName = "initiateDownload",
                variables = new
                {
                    scheduleRequests = new
                    {
                        downloadSchedules = new object[] { scheduleItem }
                    }
                },
                extensions = new
                {
                    persistedQuery = new
                    {
                        version = 1,
                        sha256Hash = sha256Hash
                    }
                }
            };
            return JsonConvert.SerializeObject(payload, Formatting.None);
        }

        public async Task<Ps5ScheduleResult> ScheduleRemoteDownloadAsync(string duid, string entitlementId, string platform, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(entitlementId))
            {
                return new Ps5ScheduleResult
                {
                    Success = false,
                    Message = Loc.Get("LOCPlayniteToolkit_Ps5_ErrMissingEntitlementId", "Missing valid PSN Entitlement ID for remote download.")
                };
            }

            string hash = GetHashConfig().InitiateDownload;
            string payload = BuildInitiateDownloadPayload(duid, entitlementId, platform, hash);
            string raw = await ExecuteGraphQlPostAsync("initiateDownload", payload, ct).ConfigureAwait(false);
            return ParseScheduleResponse(raw, entitlementId);
        }

        public static Ps5ScheduleResult ParseScheduleResponse(string rawJson, string requestedEntitlementId)
        {
            if (string.IsNullOrWhiteSpace(rawJson))
            {
                return new Ps5ScheduleResult
                {
                    Success = false,
                    EntitlementId = requestedEntitlementId,
                    Message = Loc.Get("LOCPlayniteToolkit_Ps5_ErrEmptySonyResp", "Sony server returned an empty response.")
                };
            }

            JObject root = JObject.Parse(rawJson);
            JArray errors = root["errors"] as JArray;
            if (errors != null && errors.Count > 0)
            {
                string errMsg = ReadString(errors[0]["message"]);
                return new Ps5ScheduleResult
                {
                    Success = false,
                    EntitlementId = requestedEntitlementId,
                    Message = Loc.Format("LOCPlayniteToolkit_Ps5_ErrScheduleGraphQl", "Remote download scheduling failed: {0}", string.IsNullOrEmpty(errMsg) ? "GraphQL error" : errMsg)
                };
            }

            JToken schedTok = root["data"] != null ? root["data"]["remoteDownloadSchedule"] : null;
            JObject first = null;
            if (schedTok is JArray)
            {
                JArray arr = (JArray)schedTok;
                if (arr.Count > 0) first = arr[0] as JObject;
            }
            else if (schedTok is JObject)
            {
                first = (JObject)schedTok;
            }

            if (first == null)
            {
                return new Ps5ScheduleResult
                {
                    Success = false,
                    EntitlementId = requestedEntitlementId,
                    Message = Loc.Get("LOCPlayniteToolkit_Ps5_ErrNoSchedulableItem", "Sony returned no schedulable download item (entitlement may not support remote download on this console).")
                };
            }

            string entId = ReadString(first["entitlementId"]);
            string errCode = ReadString(first["errorCode"]);
            string reasonCode = ReadString(first["reasonCode"]);
            bool ok = string.IsNullOrEmpty(errCode) || errCode == "0" || errCode == "00";

            return new Ps5ScheduleResult
            {
                Success = ok,
                EntitlementId = string.IsNullOrEmpty(entId) ? requestedEntitlementId : entId,
                ErrorCode = errCode,
                ReasonCode = reasonCode,
                Message = ok
                    ? Loc.Get("LOCPlayniteToolkit_Ps5_MsgDownloadSent", "Remote download command sent to console.")
                    : Loc.Format("LOCPlayniteToolkit_Ps5_ErrScheduleRejected", "Remote download rejected (errorCode={0}{1}). Check PS5 Rest Mode networking, free space, or entitlement eligibility.", errCode, string.IsNullOrEmpty(reasonCode) ? "" : ", reasonCode=" + reasonCode)
            };
        }

        public async Task<Dictionary<string, Ps5EntitlementEntry>> GetEntitlementMapAsync(bool forceRefresh, CancellationToken ct)
        {
            lock (_cacheLock)
            {
                if (!forceRefresh && _entitlementByTitleId.Count > 0 && (DateTime.UtcNow - _entitlementCacheUtc).TotalHours < 12)
                {
                    return new Dictionary<string, Ps5EntitlementEntry>(_entitlementByTitleId, StringComparer.OrdinalIgnoreCase);
                }
            }

            var map = new Dictionary<string, Ps5EntitlementEntry>(StringComparer.OrdinalIgnoreCase);

            // 1. Primary: getPurchasedGameList (includes exact isDownloadable, platform, titleId -> entitlementId)
            try
            {
                string hash = GetHashConfig().GetPurchasedGameList;
                const int pageSize = 100;
                int start = 0;
                for (int page = 0; page < 25; page++)
                {
                    ct.ThrowIfCancellationRequested();
                    string varsJson = JsonConvert.SerializeObject(new
                    {
                        isActive = true,
                        platform = new string[] { "ps4", "ps5" },
                        size = pageSize,
                        start = start,
                        sortBy = "ACTIVE_DATE",
                        sortDirection = "desc"
                    });
                    string raw = await ExecuteGraphQlGetAsync("getPurchasedGameList", hash, varsJson, ct).ConfigureAwait(false);
                    JObject root = JObject.Parse(raw);
                    JObject ptr = root["data"] != null ? root["data"]["purchasedTitlesRetrieve"] as JObject : null;
                    if (ptr == null) break;

                    JArray games = ptr["games"] as JArray;
                    if (games == null || games.Count == 0) break;

                    for (int i = 0; i < games.Count; i++)
                    {
                        JObject g = games[i] as JObject;
                        if (g == null) continue;
                        string tid = ReadString(g["titleId"]);
                        string ent = ReadString(g["entitlementId"]);
                        if (string.IsNullOrEmpty(tid) || string.IsNullOrEmpty(ent)) continue;

                        bool downloadable = g["isDownloadable"] != null && g["isDownloadable"].Value<bool>();
                        bool active = g["isActive"] == null || g["isActive"].Value<bool>();
                        var entry = new Ps5EntitlementEntry
                        {
                            TitleId = tid,
                            EntitlementId = ent,
                            ProductId = ReadString(g["productId"]),
                            Name = ReadString(g["name"]),
                            Platform = ReadString(g["platform"]),
                            IsDownloadable = downloadable,
                            IsActive = active
                        };

                        Ps5EntitlementEntry existing;
                        if (!map.TryGetValue(tid, out existing) || (!existing.IsDownloadable && entry.IsDownloadable))
                        {
                            map[tid] = entry;
                        }
                    }

                    JObject pageInfo = ptr["pageInfo"] as JObject;
                    bool isLast = pageInfo != null && pageInfo["isLast"] != null && pageInfo["isLast"].Value<bool>();
                    if (isLast || games.Count < pageSize) break;
                    start += pageSize;
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "[PlayniteToolkit:PS5] getPurchasedGameList entitlement fetch encountered an error.");
            }

            // 2. Fallback: m.np.playstation.com entitlement/v2 (catches PS Plus catalog & legacy titles missing from purchased list)
            try
            {
                const int limit = 500;
                int offset = 0;
                for (int page = 0; page < 10; page++)
                {
                    ct.ThrowIfCancellationRequested();
                    string url = EntitlementsV2Endpoint + "?limit=" + limit + "&start=" + offset;
                    string raw = await ExecuteRestGetAsync(url, ct).ConfigureAwait(false);
                    if (string.IsNullOrWhiteSpace(raw)) break;

                    JObject root = JObject.Parse(raw);
                    JArray ents = root["entitlements"] as JArray;
                    if (ents == null || ents.Count == 0) break;

                    for (int i = 0; i < ents.Count; i++)
                    {
                        JObject e = ents[i] as JObject;
                        if (e == null) continue;
                        string entId = ReadString(e["id"]);
                        if (string.IsNullOrEmpty(entId)) continue;
                        string tid = ExtractTitleIdFromEntitlementId(entId);
                        if (string.IsNullOrEmpty(tid)) continue;

                        // Skip add-on / DLC content ids when full-game entitlement is already present
                        if (map.ContainsKey(tid)) continue;

                        int entType = e["entitlementType"] != null ? (int)ReadLong(e["entitlementType"]) : 0;
                        bool activeFlag = e["activeFlag"] == null || e["activeFlag"].Value<bool>();
                        if (!activeFlag) continue;

                        // Entitlement type 5 = PS4/PS5 game/app entitlement; ignore pure microtransaction consumables where possible
                        if (entType != 0 && entType != 2 && entType != 5) continue;

                        string plat = tid.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase) ? "PS5" : "PS4";
                        map[tid] = new Ps5EntitlementEntry
                        {
                            TitleId = tid,
                            EntitlementId = entId,
                            Platform = plat,
                            IsDownloadable = true,
                            IsActive = true
                        };
                    }

                    int total = root["totalResults"] != null ? (int)ReadLong(root["totalResults"]) : 0;
                    offset += ents.Count;
                    if (ents.Count < limit || (total > 0 && offset >= total)) break;
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:PS5] entitlement/v2 fallback fetch failed.");
            }

            if (map.Count > 0)
            {
                lock (_cacheLock)
                {
                    _entitlementByTitleId = map;
                    _entitlementCacheUtc = DateTime.UtcNow;
                }
                SaveEntitlementCacheToDisk(map);
            }

            return map;
        }

        public async Task<Ps5EntitlementEntry> FindEntitlementByTitleIdAsync(string titleId, CancellationToken ct)
        {
            if (string.IsNullOrWhiteSpace(titleId)) return null;
            string clean = titleId.Trim();

            Dictionary<string, Ps5EntitlementEntry> map = await GetEntitlementMapAsync(false, ct).ConfigureAwait(false);
            Ps5EntitlementEntry found;
            if (map.TryGetValue(clean, out found))
            {
                return found;
            }

            // Refresh once on cache miss
            map = await GetEntitlementMapAsync(true, ct).ConfigureAwait(false);
            if (map.TryGetValue(clean, out found))
            {
                return found;
            }
            return null;
        }

        public static string ExtractTitleIdFromEntitlementId(string entitlementId)
        {
            if (string.IsNullOrWhiteSpace(entitlementId)) return string.Empty;
            Match m = TitleIdInEntitlementRx.Match(entitlementId);
            return m.Success ? m.Groups[1].Value.ToUpperInvariant() : string.Empty;
        }

        private async Task<string> ExecuteGraphQlGetAsync(string opName, string sha256Hash, string variablesJson, CancellationToken ct)
        {
            string extJson = "{\"persistedQuery\":{\"version\":1,\"sha256Hash\":\"" + sha256Hash + "\"}}";
            string url = GraphQlEndpoint
                + "?operationName=" + Uri.EscapeDataString(opName)
                + "&variables=" + Uri.EscapeDataString(string.IsNullOrEmpty(variablesJson) ? "{}" : variablesJson)
                + "&extensions=" + Uri.EscapeDataString(extJson);

            return await SendWithAuthRetryAsync(delegate(string token)
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                req.Headers.TryAddWithoutValidation("x-apollo-operation-name", opName);
                return req;
            }, ct).ConfigureAwait(false);
        }

        private async Task<string> ExecuteGraphQlPostAsync(string opName, string bodyJson, CancellationToken ct)
        {
            return await SendWithAuthRetryAsync(delegate(string token)
            {
                var req = new HttpRequestMessage(HttpMethod.Post, GraphQlEndpoint);
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                req.Headers.TryAddWithoutValidation("x-apollo-operation-name", opName);
                req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                return req;
            }, ct).ConfigureAwait(false);
        }

        private async Task<string> ExecuteRestGetAsync(string url, CancellationToken ct)
        {
            return await SendWithAuthRetryAsync(delegate(string token)
            {
                var req = new HttpRequestMessage(HttpMethod.Get, url);
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                return req;
            }, ct).ConfigureAwait(false);
        }

        private async Task<string> ExecuteCanRequestAsync(HttpMethod method, string url, string bodyJson, CancellationToken ct)
        {
            Tuple<string, int> res = await ExecuteCanRequestWithIntervalAsync(method, url, bodyJson, ct).ConfigureAwait(false);
            return res.Item1;
        }

        private async Task<Tuple<string, int>> ExecuteCanRequestWithIntervalAsync(HttpMethod method, string url, string bodyJson, CancellationToken ct)
        {
            string token = await _auth.GetAccessTokenAsync(false, ct).ConfigureAwait(false);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using (var req = new HttpRequestMessage(method, url))
                {
                    req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + token);
                    req.Headers.TryAddWithoutValidation("X-Psn-Request-Id", Guid.NewGuid().ToString());
                    req.Headers.TryAddWithoutValidation("X-Psn-Sampled", "0");
                    req.Headers.TryAddWithoutValidation("X-Psn-Span-Id", Guid.NewGuid().ToString("N").Substring(0, 16));
                    req.Headers.TryAddWithoutValidation("X-Psn-Trace-Id", Guid.NewGuid().ToString("N"));
                    req.Headers.TryAddWithoutValidation("X-Psn-App-Ver", PsAppVersionHeader);
                    if (bodyJson != null)
                    {
                        req.Content = new StringContent(bodyJson, Encoding.UTF8, "application/json");
                    }

                    using (HttpResponseMessage resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false))
                    {
                        if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                        {
                            _auth.InvalidateToken();
                            token = await _auth.GetAccessTokenAsync(true, ct).ConfigureAwait(false);
                            continue;
                        }

                        string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                        int pollInterval = 0;
                        IEnumerable<string> freqVals;
                        if (resp.Headers.TryGetValues("x-psn-can-frequency-control", out freqVals))
                        {
                            foreach (string fv in freqVals)
                            {
                                int parsed;
                                if (int.TryParse((fv ?? string.Empty).Trim(), out parsed) && parsed > 0)
                                {
                                    pollInterval = parsed;
                                    break;
                                }
                            }
                        }

                        if (!resp.IsSuccessStatusCode)
                        {
                            throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrCanHttp", "PS5 Cloud API returned HTTP {0}: {1}", (int)resp.StatusCode, Truncate(body, 220)));
                        }
                        return Tuple.Create(body, pollInterval);
                    }
                }
            }
            throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrCanAuthRetry", "PS5 Cloud API authentication retry failed."));
        }

        private async Task<string> SendWithAuthRetryAsync(Func<string, HttpRequestMessage> requestFactory, CancellationToken ct)
        {
            string token = await _auth.GetAccessTokenAsync(false, ct).ConfigureAwait(false);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                using (HttpRequestMessage req = requestFactory(token))
                using (HttpResponseMessage resp = await SharedHttp.SendAsync(req, ct).ConfigureAwait(false))
                {
                    if (resp.StatusCode == HttpStatusCode.Unauthorized && attempt == 0)
                    {
                        _auth.InvalidateToken();
                        token = await _auth.GetAccessTokenAsync(true, ct).ConfigureAwait(false);
                        continue;
                    }

                    string body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!resp.IsSuccessStatusCode)
                    {
                        if (body.IndexOf("not whitelisted", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrHashOutdated", "Sony updated GraphQL persistedQuery hash ({0}); update ps5_hashes.json.", body));
                        }
                        throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrPsnHttp", "PSN API returned HTTP {0}: {1}", (int)resp.StatusCode, Truncate(body, 200)));
                    }
                    return body;
                }
            }
            throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrPsnAuthRetry", "PSN API authentication retry failed."));
        }

        private static void ThrowIfGraphQlFatalError(JObject root, string opName)
        {
            if (root == null) return;
            JToken data = root["data"];
            JArray errors = root["errors"] as JArray;
            if (errors != null && errors.Count > 0 && (data == null || data.Type == JTokenType.Null))
            {
                string msg = ReadString(errors[0]["message"]);
                throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrGraphQl", "PSN GraphQL ({0}) error: {1}", opName, msg));
            }
        }

        private static string ReadString(JToken tok)
        {
            return tok != null && tok.Type != JTokenType.Null ? tok.ToString() : string.Empty;
        }

        private static long ReadLong(JToken tok)
        {
            if (tok == null || tok.Type == JTokenType.Null) return 0;
            long val;
            if (long.TryParse(tok.ToString(), out val)) return val;
            return 0;
        }

        private static string Truncate(string s, int max)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            return s.Length <= max ? s : s.Substring(0, max) + "...";
        }
    }
}
