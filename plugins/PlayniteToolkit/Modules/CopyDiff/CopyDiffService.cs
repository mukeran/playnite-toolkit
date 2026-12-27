using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class CopySkuMeta
    {
        public string Key { get; set; }
        public string Provider { get; set; }
        public string Sku { get; set; }
        public string RegionCode { get; set; }
        public string RegionLabel { get; set; }
        public string ContentId { get; set; }
        public string EditionLabel { get; set; }
        public string OsLabel { get; set; }
        public bool IsDemo { get; set; }
        public string FetchedUtc { get; set; }
    }

    public sealed class CopyDiffSummary
    {
        public bool HasSamePlatformDuplicates { get; set; }
        public string InlineText { get; set; }
        public string TooltipText { get; set; }
        public bool IsDemoWarning { get; set; }
    }

    public sealed class CopyDiffService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        private static readonly Regex NormNameRx = new Regex(@"[^a-z0-9\u4e00-\u9fff]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PsnTitleIdRx = new Regex(@"^(PPSA|CUSA)\d{5}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex PsnContentIdRx = new Regex(@"([A-Z]{2}\d{4}-(?:PPSA|CUSA)\d{5}_00-[A-Z0-9]{16})", RegexOptions.Compiled);
        private static readonly Regex HtmlH1Rx = new Regex(@"<h1[^>]*>(.*?)</h1>", RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.Compiled);
        private static readonly Regex HtmlTagRx = new Regex(@"<[^>]+>", RegexOptions.Compiled);
        private static readonly Regex StrictDemoWordRx = new Regex(@"(?:(?<![A-Za-z0-9])demo(?![A-Za-z0-9]))|(?:试玩版|体验版)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex ContentIdDemoSuffixRx = new Regex(@"DEMO(?:$|[0-9])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Guid SteamPluginId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid PsnPluginId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71");
        private static readonly Guid XboxPluginId = new Guid("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287");

        // Known legacy Steam dual-AppIDs where Steam store metadata is delisted or misreports OS
        private static readonly Dictionary<string, string> KnownSteamOsOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "12230", "macOS (旧版独立 AppID)" },
            { "12240", "macOS (旧版独立 AppID · 已下架)" },
            { "12250", "macOS (旧版独立 AppID)" }
        };

        private static readonly HttpClient SharedHttp = CreateHttpClient();

        private readonly IPlayniteAPI _api;
        private readonly string _cachePath;
        private readonly object _cacheLock = new object();
        private readonly ConcurrentDictionary<string, byte> _inFlight = new ConcurrentDictionary<string, byte>(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, CopySkuMeta> _cache = new Dictionary<string, CopySkuMeta>(StringComparer.OrdinalIgnoreCase);

        public event EventHandler MetadataUpdated;
        public event EventHandler DemoSkuDiscovered;

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }

            var client = new HttpClient();
            client.Timeout = TimeSpan.FromSeconds(8);
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "PlayniteToolkit/2.0");
            return client;
        }

        public CopyDiffService(IPlayniteAPI api, string userDataDir)
        {
            _api = api;
            _cachePath = Path.Combine(string.IsNullOrEmpty(userDataDir) ? Path.GetTempPath() : userDataDir, "copy_diff_cache.json");
            LoadCache();
        }

        public void RaiseUpdated()
        {
            EventHandler h = MetadataUpdated;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }

        private void RaiseDemoSkuDiscovered()
        {
            EventHandler h = DemoSkuDiscovered;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }

        public bool TryGetCachedDemoReason(Game game, out string reason)
        {
            reason = null;
            if (game == null)
            {
                return false;
            }

            string key = BuildMetaCacheKey(game);
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }

            CopySkuMeta meta = GetCachedMeta(key);
            if (meta != null && meta.IsDemo)
            {
                string sku = !string.IsNullOrEmpty(meta.Sku) ? meta.Sku : key;
                reason = "SKU 元数据确认试玩版 (" + sku + ")";
                return true;
            }

            return false;
        }

        public CopyDiffSummary EvaluateForGame(Game game)
        {
            var empty = new CopyDiffSummary { HasSamePlatformDuplicates = false };
            if (game == null || _api == null || _api.Database == null || _api.Database.Games == null)
            {
                return empty;
            }

            List<Game> siblings = FindSamePlatformDuplicates(game);
            if (siblings.Count < 2)
            {
                return empty;
            }

            // Trigger background metadata lookup for any uncached sibling SKUs
            var toFetch = new List<Game>();
            for (int i = 0; i < siblings.Count; i++)
            {
                string key = BuildMetaCacheKey(siblings[i]);
                if (!string.IsNullOrEmpty(key) && GetCachedMeta(key) == null && !_inFlight.ContainsKey(key))
                {
                    toFetch.Add(siblings[i]);
                }
            }
            if (toFetch.Count > 0)
            {
                QueueBackgroundFetch(toFetch);
            }

            // Check whether siblings differ in Source (e.g. PlayStation Plus vs PlayStation)
            bool sourcesDiffer = false;
            string firstSrc = GetSourceName(siblings[0]);
            for (int i = 1; i < siblings.Count; i++)
            {
                if (!string.Equals(firstSrc, GetSourceName(siblings[i]), StringComparison.OrdinalIgnoreCase))
                {
                    sourcesDiffer = true;
                    break;
                }
            }

            CopySkuMeta curMeta = GetCachedMeta(BuildMetaCacheKey(game));
            string inlineText = FormatInlineBadge(game, curMeta, sourcesDiffer, siblings.Count);
            string tooltip = BuildComparisonTooltip(game, siblings, sourcesDiffer);

            return new CopyDiffSummary
            {
                HasSamePlatformDuplicates = true,
                InlineText = inlineText,
                TooltipText = tooltip,
                IsDemoWarning = curMeta != null && curMeta.IsDemo
            };
        }

        public void WarmupAllDuplicatesInBackground()
        {
            if (_api == null || _api.Database == null || _api.Database.Games == null)
            {
                return;
            }

            try
            {
                var grouped = new Dictionary<string, List<Game>>(StringComparer.OrdinalIgnoreCase);
                foreach (Game g in _api.Database.Games)
                {
                    if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                    string bucketKey = BuildSamePlatformBucketKey(g);
                    if (string.IsNullOrEmpty(bucketKey)) continue;
                    List<Game> list;
                    if (!grouped.TryGetValue(bucketKey, out list))
                    {
                        list = new List<Game>();
                        grouped[bucketKey] = list;
                    }
                    list.Add(g);
                }

                var toFetch = new List<Game>();
                foreach (KeyValuePair<string, List<Game>> kv in grouped)
                {
                    if (kv.Value.Count < 2) continue;
                    for (int i = 0; i < kv.Value.Count; i++)
                    {
                        string key = BuildMetaCacheKey(kv.Value[i]);
                        if (!string.IsNullOrEmpty(key) && GetCachedMeta(key) == null)
                        {
                            toFetch.Add(kv.Value[i]);
                        }
                    }
                }

                if (toFetch.Count > 0)
                {
                    QueueBackgroundFetch(toFetch);
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:CopyDiff] Warmup scan error.");
            }
        }

        public List<Game> FindSamePlatformDuplicates(Game target)
        {
            var result = new List<Game>();
            if (target == null || _api == null || _api.Database == null || _api.Database.Games == null)
            {
                return result;
            }

            string targetBucket = BuildSamePlatformBucketKey(target);
            if (string.IsNullOrEmpty(targetBucket))
            {
                return result;
            }

            foreach (Game g in _api.Database.Games)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                if (string.Equals(BuildSamePlatformBucketKey(g), targetBucket, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(g);
                }
            }

            result.Sort(delegate(Game a, Game b)
            {
                int c = b.Playtime.CompareTo(a.Playtime);
                if (c != 0) return c;
                return string.Compare(a.GameId ?? string.Empty, b.GameId ?? string.Empty, StringComparison.OrdinalIgnoreCase);
            });
            return result;
        }

        public static string BuildSamePlatformBucketKey(Game game)
        {
            if (game == null || string.IsNullOrWhiteSpace(game.Name))
            {
                return null;
            }
            string normName = NormNameRx.Replace(game.Name.ToLowerInvariant(), string.Empty).Trim();
            if (string.IsNullOrEmpty(normName))
            {
                return null;
            }
            string firstPlat = GetFirstPlatformKey(game);
            return game.PluginId.ToString("N") + "|" + firstPlat + "|" + normName;
        }

        private static string GetFirstPlatformKey(Game game)
        {
            if (game == null) return string.Empty;
            if (game.PlatformIds != null && game.PlatformIds.Count > 0)
            {
                return game.PlatformIds[0].ToString("N");
            }
            if (game.Platforms != null && game.Platforms.Count > 0 && game.Platforms[0] != null)
            {
                return (game.Platforms[0].Name ?? string.Empty).Trim().ToLowerInvariant();
            }
            return string.Empty;
        }

        private static string GetSourceName(Game game)
        {
            if (game != null && game.Source != null && !string.IsNullOrWhiteSpace(game.Source.Name))
            {
                return game.Source.Name.Trim();
            }
            return string.Empty;
        }

        private static string BuildMetaCacheKey(Game game)
        {
            if (game == null || string.IsNullOrWhiteSpace(game.GameId))
            {
                return null;
            }
            if (game.PluginId == PsnPluginId)
            {
                Match m = PsnTitleIdRx.Match(game.GameId.Trim());
                if (m.Success)
                {
                    return "PSN:" + m.Value.ToUpperInvariant();
                }
            }
            if (game.PluginId == SteamPluginId)
            {
                return "STEAM:" + game.GameId.Trim();
            }
            return null;
        }

        private string FormatInlineBadge(Game game, CopySkuMeta meta, bool sourcesDiffer, int totalSamePlat)
        {
            var parts = new List<string>();

            if (game.PluginId == PsnPluginId)
            {
                string sku = !string.IsNullOrWhiteSpace(game.GameId) ? game.GameId.Trim() : "-";
                parts.Add("SKU " + sku);
                if (meta != null)
                {
                    if (!string.IsNullOrEmpty(meta.RegionLabel))
                    {
                        parts.Add(meta.RegionLabel);
                    }
                    if (!string.IsNullOrEmpty(meta.EditionLabel))
                    {
                        parts.Add(meta.EditionLabel);
                    }
                }
                if (sourcesDiffer)
                {
                    string src = GetSourceName(game);
                    if (!string.IsNullOrEmpty(src))
                    {
                        parts.Add(src);
                    }
                }
            }
            else if (game.PluginId == SteamPluginId)
            {
                string appId = !string.IsNullOrWhiteSpace(game.GameId) ? game.GameId.Trim() : "-";
                parts.Add("Steam AppID " + appId);
                string os = ResolveSteamOsLabel(appId, meta);
                if (!string.IsNullOrEmpty(os))
                {
                    parts.Add(os);
                }
            }
            else if (game.PluginId == XboxPluginId)
            {
                string gid = !string.IsNullOrWhiteSpace(game.GameId) ? game.GameId.Trim() : "-";
                bool isConsole = gid.StartsWith("CONSOLE_", StringComparison.OrdinalIgnoreCase);
                parts.Add(isConsole ? "Xbox 主机 SKU" : "Xbox PC 包");
                parts.Add(gid.Length > 28 ? (gid.Substring(0, 28) + "…") : gid);
            }
            else
            {
                if (!string.IsNullOrWhiteSpace(game.GameId))
                {
                    parts.Add("ID " + game.GameId.Trim());
                }
                if (sourcesDiffer)
                {
                    string src = GetSourceName(game);
                    if (!string.IsNullOrEmpty(src)) parts.Add(src);
                }
            }

            parts.Add("同平台共 " + totalSamePlat + " 版");
            return string.Join("  ·  ", parts.ToArray());
        }

        private string BuildComparisonTooltip(Game current, List<Game> siblings, bool sourcesDiffer)
        {
            var sb = new StringBuilder();
            sb.AppendLine("检测到同平台多版本副本（共 " + siblings.Count + " 个）：");
            for (int i = 0; i < siblings.Count; i++)
            {
                Game g = siblings[i];
                bool isCur = g.Id == current.Id;
                CopySkuMeta m = GetCachedMeta(BuildMetaCacheKey(g));

                var segs = new List<string>();
                if (g.PluginId == PsnPluginId)
                {
                    segs.Add(g.GameId ?? "-");
                    if (m != null && !string.IsNullOrEmpty(m.RegionLabel)) segs.Add(m.RegionLabel);
                    if (m != null && !string.IsNullOrEmpty(m.EditionLabel)) segs.Add(m.EditionLabel);
                    if (m != null && !string.IsNullOrEmpty(m.ContentId)) segs.Add(m.ContentId);
                    if (sourcesDiffer && !string.IsNullOrEmpty(GetSourceName(g))) segs.Add("来源: " + GetSourceName(g));
                }
                else if (g.PluginId == SteamPluginId)
                {
                    string appId = (g.GameId ?? "-").Trim();
                    segs.Add("AppID " + appId);
                    string os = ResolveSteamOsLabel(appId, m);
                    if (!string.IsNullOrEmpty(os)) segs.Add("系统: " + os);
                }
                else
                {
                    segs.Add(g.GameId ?? "-");
                    if (sourcesDiffer && !string.IsNullOrEmpty(GetSourceName(g))) segs.Add(GetSourceName(g));
                }

                segs.Add("时长: " + FormatPlaytime(g.Playtime));
                sb.Append(isCur ? "▶ [当前] " : "   [其他] ");
                sb.AppendLine(string.Join(" | ", segs.ToArray()));
            }
            return sb.ToString().TrimEnd();
        }

        private static string ResolveSteamOsLabel(string appId, CopySkuMeta meta)
        {
            string known;
            if (!string.IsNullOrEmpty(appId) && KnownSteamOsOverrides.TryGetValue(appId, out known))
            {
                return known;
            }
            if (meta != null && !string.IsNullOrEmpty(meta.OsLabel))
            {
                return meta.OsLabel;
            }
            return "读取系统中…";
        }

        private static string FormatPlaytime(ulong seconds)
        {
            if (seconds == 0) return "未游玩";
            if (seconds < 3600) return Math.Max(1, (int)(seconds / 60)) + " 分钟";
            return (seconds / 3600.0).ToString("0.1") + " 小时";
        }

        private void QueueBackgroundFetch(List<Game> games)
        {
            var workItems = new List<KeyValuePair<string, Game>>();
            for (int i = 0; i < games.Count; i++)
            {
                string key = BuildMetaCacheKey(games[i]);
                if (!string.IsNullOrEmpty(key) && _inFlight.TryAdd(key, 1))
                {
                    workItems.Add(new KeyValuePair<string, Game>(key, games[i]));
                }
            }
            if (workItems.Count == 0) return;

            Task.Run(async delegate
            {
                bool anyUpdated = false;
                bool anyDemoFound = false;
                try
                {
                    for (int i = 0; i < workItems.Count; i++)
                    {
                        string key = workItems[i].Key;
                        Game g = workItems[i].Value;
                        try
                        {
                            CopySkuMeta fetched = null;
                            if (key.StartsWith("PSN:", StringComparison.OrdinalIgnoreCase))
                            {
                                fetched = await FetchPsnSkuMetaAsync(key.Substring(4)).ConfigureAwait(false);
                            }
                            else if (key.StartsWith("STEAM:", StringComparison.OrdinalIgnoreCase))
                            {
                                fetched = await FetchSteamSkuMetaAsync(key.Substring(6)).ConfigureAwait(false);
                            }

                            if (fetched != null)
                            {
                                fetched.Key = key;
                                fetched.FetchedUtc = DateTime.UtcNow.ToString("o");
                                PutCachedMeta(key, fetched);
                                anyUpdated = true;
                                if (fetched.IsDemo)
                                {
                                    anyDemoFound = true;
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Logger.Debug("[PlayniteToolkit:CopyDiff] Fetch failed for " + key + ": " + ex.Message);
                        }
                        finally
                        {
                            byte ignored;
                            _inFlight.TryRemove(key, out ignored);
                        }

                        if (i + 1 < workItems.Count)
                        {
                            await Task.Delay(250).ConfigureAwait(false);
                        }
                    }

                    if (anyUpdated)
                    {
                        SaveCache();
                        RaiseUpdated();
                    }
                    if (anyDemoFound)
                    {
                        RaiseDemoSkuDiscovered();
                    }
                }
                catch { }
            });
        }

        public static async Task<CopySkuMeta> FetchPsnSkuMetaAsync(string titleId)
        {
            if (string.IsNullOrWhiteSpace(titleId)) return null;
            string clean = titleId.Trim().ToUpperInvariant();
            string url = clean.StartsWith("PPSA", StringComparison.OrdinalIgnoreCase)
                ? ("https://prosperopatches.com/" + clean)
                : ("https://orbispatches.com/" + clean);

            HttpResponseMessage resp = await SharedHttp.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }
            string html = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            return ParsePsnPatchHtml(clean, html);
        }

        public static CopySkuMeta ParsePsnPatchHtml(string cleanTitleId, string html)
        {
            if (string.IsNullOrEmpty(html)) return null;

            var meta = new CopySkuMeta
            {
                Provider = "PSN",
                Sku = cleanTitleId
            };

            Match cidMatch = PsnContentIdRx.Match(html);
            if (cidMatch.Success)
            {
                meta.ContentId = cidMatch.Groups[1].Value;
                string prefix = meta.ContentId.Substring(0, 2).ToUpperInvariant();
                meta.RegionCode = MapContentPrefixToRegionCode(prefix);
                meta.RegionLabel = MapRegionCodeToChinese(meta.RegionCode);
            }

            string h1 = string.Empty;
            Match h1Match = HtmlH1Rx.Match(html);
            if (h1Match.Success)
            {
                h1 = WebUtility.HtmlDecode(HtmlTagRx.Replace(h1Match.Groups[1].Value, string.Empty)).Trim();
            }

            // Detect Demo / Complete Edition / Standard Edition hints from H1 or ContentId suffix
            string cidSuffix = string.Empty;
            if (!string.IsNullOrEmpty(meta.ContentId))
            {
                int lastDash = meta.ContentId.LastIndexOf('-');
                if (lastDash >= 0 && lastDash + 1 < meta.ContentId.Length)
                {
                    cidSuffix = meta.ContentId.Substring(lastDash + 1).TrimEnd('0');
                }
            }

            if (StrictDemoWordRx.IsMatch(h1) ||
                ContentIdDemoSuffixRx.IsMatch(cidSuffix))
            {
                meta.IsDemo = true;
                meta.EditionLabel = "DEMO 试玩版";
            }
            else if (cidSuffix.EndsWith("CE", StringComparison.OrdinalIgnoreCase) ||
                     cidSuffix.IndexOf("COMPLETE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     h1.IndexOf("Complete Edition", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                meta.EditionLabel = "完整版 (" + cidSuffix + ")";
            }
            else if (cidSuffix.IndexOf("LITE", StringComparison.OrdinalIgnoreCase) >= 0 ||
                     h1.IndexOf("Lite", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                meta.EditionLabel = "Lite 免费版";
            }
            else if (!string.IsNullOrEmpty(cidSuffix) && cidSuffix.Length >= 3)
            {
                meta.EditionLabel = cidSuffix;
            }

            return meta;
        }

        public static async Task<CopySkuMeta> FetchSteamSkuMetaAsync(string appId)
        {
            if (string.IsNullOrWhiteSpace(appId)) return null;
            string clean = appId.Trim();

            string overrideOs;
            if (KnownSteamOsOverrides.TryGetValue(clean, out overrideOs))
            {
                return new CopySkuMeta
                {
                    Provider = "Steam",
                    Sku = clean,
                    OsLabel = overrideOs
                };
            }

            string url = "https://store.steampowered.com/api/appdetails?appids=" + Uri.EscapeDataString(clean) + "&filters=basic,platforms";
            HttpResponseMessage resp = await SharedHttp.GetAsync(url).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }

            string json = await resp.Content.ReadAsStringAsync().ConfigureAwait(false);
            JObject root = JObject.Parse(json);
            JToken entry = root[clean];
            if (entry == null) return null;

            bool ok = entry["success"] != null && entry["success"].Value<bool>();
            if (!ok)
            {
                return new CopySkuMeta
                {
                    Provider = "Steam",
                    Sku = clean,
                    OsLabel = "已下架 / 历史 AppID"
                };
            }

            JToken data = entry["data"];
            JToken platforms = data != null ? data["platforms"] : null;
            var osList = new List<string>();
            if (platforms != null)
            {
                if (platforms["windows"] != null && platforms["windows"].Value<bool>()) osList.Add("Windows");
                if (platforms["mac"] != null && platforms["mac"].Value<bool>()) osList.Add("macOS");
                if (platforms["linux"] != null && platforms["linux"].Value<bool>()) osList.Add("Linux");
            }

            string steamType = (data != null && data["type"] != null) ? data["type"].Value<string>() : string.Empty;
            bool isSteamDemo = string.Equals(steamType, "demo", StringComparison.OrdinalIgnoreCase);

            return new CopySkuMeta
            {
                Provider = "Steam",
                Sku = clean,
                OsLabel = osList.Count > 0 ? string.Join(" / ", osList.ToArray()) : "未知系统",
                IsDemo = isSteamDemo,
                EditionLabel = isSteamDemo ? "DEMO 试玩版" : null
            };
        }

        private static string MapContentPrefixToRegionCode(string prefix)
        {
            if (prefix == "HP") return "AS";
            if (prefix == "EP") return "EU";
            if (prefix == "UP") return "US";
            if (prefix == "JP") return "JP";
            if (prefix == "KP") return "KR";
            if (prefix == "CP") return "CN";
            return prefix;
        }

        private static string MapRegionCodeToChinese(string code)
        {
            if (code == "AS") return "亚版/港服 (AS)";
            if (code == "EU") return "欧版 (EU)";
            if (code == "US") return "美版 (US)";
            if (code == "JP") return "日版 (JP)";
            if (code == "KR") return "韩版 (KR)";
            if (code == "CN") return "国行 (CN)";
            return code;
        }

        internal void SetCachedMetaForTesting(string key, CopySkuMeta meta)
        {
            PutCachedMeta(key, meta);
        }

        private CopySkuMeta GetCachedMeta(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            lock (_cacheLock)
            {
                CopySkuMeta m;
                return _cache.TryGetValue(key, out m) ? m : null;
            }
        }

        private void PutCachedMeta(string key, CopySkuMeta meta)
        {
            if (string.IsNullOrEmpty(key) || meta == null) return;
            lock (_cacheLock)
            {
                _cache[key] = meta;
            }
        }

        private void LoadCache()
        {
            lock (_cacheLock)
            {
                try
                {
                    if (File.Exists(_cachePath))
                    {
                        string json = File.ReadAllText(_cachePath, Encoding.UTF8);
                        var parsed = JsonConvert.DeserializeObject<Dictionary<string, CopySkuMeta>>(json);
                        if (parsed != null)
                        {
                            _cache = new Dictionary<string, CopySkuMeta>(parsed, StringComparer.OrdinalIgnoreCase);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit:CopyDiff] Failed loading copy_diff_cache.json.");
                }
            }
        }

        private void SaveCache()
        {
            lock (_cacheLock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_cachePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    string json = JsonConvert.SerializeObject(_cache, Formatting.Indented);
                    string tmp = _cachePath + ".tmp";
                    File.WriteAllText(tmp, json, Utf8NoBom);
                    if (File.Exists(_cachePath))
                    {
                        File.Copy(tmp, _cachePath, true);
                        File.Delete(tmp);
                    }
                    else
                    {
                        File.Move(tmp, _cachePath);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit:CopyDiff] Failed saving copy_diff_cache.json.");
                }
            }
        }
    }
}
