using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public static class BilingualNameFetcher
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        public static readonly Guid SteamPluginId = Guid.Parse("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly HttpClient Http = CreateHttpClient();

        private static readonly string[] GameDescriptionKeywords = new string[]
        {
            "video game", "action-adventure", "role-playing", "first-person shooter",
            "third-person shooter", "fighting game", "racing game", "platform game",
            "survival horror", "puzzle game", "strategy game", "simulation game",
            "playstation", "xbox", "nintendo", "steam", "pc game",
            "电子游戏", "電子遊戲", "电脑游戏", "電腦遊戲", "动作冒险", "角色扮演",
            "射击游戏", "格斗游戏", "竞速游戏", "平台游戏", "生存恐怖", "电玩", "游戏",
            "ビデオゲーム", "アクションゲーム", "ロールプレイング", "비디오 게임", "jeu vidéo", "computerspiel", "videojuego"
        };

        private static readonly string[] NonGameDescriptionKeywords = new string[]
        {
            "film", "movie", "television", "tv series", "album", "song", "single by",
            "novel", "book", "comic", "manga", "anime", "soundtrack",
            "电影", "電影", "电视剧", "電視劇", "专辑", "專輯", "歌曲", "小说", "小說", "漫画", "漫畫", "动画", "動畫"
        };

        private static readonly HashSet<string> WikidataGameTypeIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "Q7889",      // video game
            "Q21125433",  // video game expansion pack
            "Q1066707",   // downloadable content
            "Q4393107",   // video game remake
            "Q65963104",  // video game remaster
            "Q61475894",  // video game compilation
            "Q16070115"   // video game edition
        };

        private static HttpClient CreateHttpClient()
        {
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch
            {
            }

            var handler = new HttpClientHandler();
            if (handler.SupportsAutomaticDecompression)
            {
                handler.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            }

            var client = new HttpClient(handler);
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("PlayniteToolkit/2.1");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            return client;
        }

        public static Task<GameNameEntry> FetchForGameAsync(Game game, CancellationToken ct)
        {
            return FetchForGameAsync(game, "zh_CN", ct);
        }

        public static async Task<GameNameEntry> FetchForGameAsync(Game game, string targetLanguage, CancellationToken ct)
        {
            if (game == null || string.IsNullOrWhiteSpace(game.Name))
            {
                return null;
            }

            ct.ThrowIfCancellationRequested();

            LanguageFetchProfile profile = NameLocaleHelper.ResolveProfile(targetLanguage);
            bool wantLocalized = !NameLocaleHelper.IsEnglish(profile.PlayniteCode);

            // 1. Direct Steam AppDetails for Steam library games
            if (game.PluginId == SteamPluginId && !string.IsNullOrWhiteSpace(game.GameId))
            {
                int appId;
                if (int.TryParse(game.GameId.Trim(), out appId) && appId > 0)
                {
                    GameNameEntry steamEntry = await FetchSteamAppDetailsAsync(appId, profile, ct).ConfigureAwait(false);
                    if (steamEntry != null)
                    {
                        string curLoc = NameLocaleHelper.GetLocalizedName(steamEntry, profile.PlayniteCode);
                        bool hasLoc = !wantLocalized || IsAcceptableLocalizedName(curLoc, steamEntry.EnName, profile);
                        if (hasLoc && !string.IsNullOrEmpty(steamEntry.EnName))
                        {
                            return steamEntry;
                        }

                        string queryTitle = !string.IsNullOrEmpty(steamEntry.EnName) ? steamEntry.EnName : game.Name;
                        GameNameEntry wdSupplement = await FetchFromWikidataAsync(queryTitle, profile, ct).ConfigureAwait(false);
                        if (wdSupplement != null)
                        {
                            string wdLoc = NameLocaleHelper.GetLocalizedName(wdSupplement, profile.PlayniteCode);
                            if (wantLocalized && !hasLoc && IsAcceptableLocalizedName(wdLoc, steamEntry.EnName, profile))
                            {
                                NameLocaleHelper.SetLocalizedName(steamEntry, profile.PlayniteCode, wdLoc);
                                steamEntry.Source = "steam+wikidata";
                            }
                            if (string.IsNullOrEmpty(steamEntry.EnName) && !string.IsNullOrEmpty(wdSupplement.EnName))
                            {
                                steamEntry.EnName = wdSupplement.EnName;
                                steamEntry.Source = "steam+wikidata";
                            }
                        }

                        if (!string.IsNullOrEmpty(steamEntry.EnName) || !string.IsNullOrEmpty(NameLocaleHelper.GetLocalizedName(steamEntry, profile.PlayniteCode)))
                        {
                            return steamEntry;
                        }
                    }
                }
            }

            // 2. Non-Steam games (or delisted Steam fallback): Steam Store Search with strong normalized match
            string cleaned = NameUtils.CleanGameTitleForQuery(game.Name);
            if (string.IsNullOrWhiteSpace(cleaned))
            {
                return null;
            }

            GameNameEntry storeEntry = await FetchViaSteamStoreSearchAsync(cleaned, profile, ct).ConfigureAwait(false);
            if (storeEntry != null)
            {
                string curLoc = NameLocaleHelper.GetLocalizedName(storeEntry, profile.PlayniteCode);
                bool hasLoc = !wantLocalized || IsAcceptableLocalizedName(curLoc, storeEntry.EnName, profile);
                bool hasEn = !string.IsNullOrEmpty(storeEntry.EnName);
                if (hasLoc && hasEn)
                {
                    return storeEntry;
                }

                string queryTitle = hasEn ? storeEntry.EnName : cleaned;
                GameNameEntry wdSupplement = await FetchFromWikidataAsync(queryTitle, profile, ct).ConfigureAwait(false);
                if (wdSupplement != null)
                {
                    string wdLoc = NameLocaleHelper.GetLocalizedName(wdSupplement, profile.PlayniteCode);
                    if (wantLocalized && !hasLoc && IsAcceptableLocalizedName(wdLoc, storeEntry.EnName, profile))
                    {
                        NameLocaleHelper.SetLocalizedName(storeEntry, profile.PlayniteCode, wdLoc);
                        storeEntry.Source = "steam+wikidata";
                    }
                    if (!hasEn && !string.IsNullOrEmpty(wdSupplement.EnName))
                    {
                        storeEntry.EnName = wdSupplement.EnName;
                        storeEntry.Source = "steam+wikidata";
                    }
                }

                if (!string.IsNullOrEmpty(storeEntry.EnName) || !string.IsNullOrEmpty(NameLocaleHelper.GetLocalizedName(storeEntry, profile.PlayniteCode)))
                {
                    return storeEntry;
                }
            }

            // 3. Fallback for console exclusives or non-Steam games: Wikidata
            GameNameEntry wikiEntry = await FetchFromWikidataAsync(cleaned, profile, ct).ConfigureAwait(false);
            if (wikiEntry != null)
            {
                if (string.IsNullOrEmpty(wikiEntry.EnName) && !NameUtils.ContainsCjk(cleaned))
                {
                    wikiEntry.EnName = cleaned;
                }
                if (!string.IsNullOrEmpty(wikiEntry.EnName) || !string.IsNullOrEmpty(NameLocaleHelper.GetLocalizedName(wikiEntry, profile.PlayniteCode)))
                {
                    return wikiEntry;
                }
            }

            return null;
        }

        private static bool IsAcceptableLocalizedName(string candidate, string enName, LanguageFetchProfile profile)
        {
            string clean = NameUtils.TrimOrNull(candidate);
            if (string.IsNullOrEmpty(clean))
            {
                return false;
            }
            if (profile.RequiresCjk)
            {
                return NameUtils.ContainsCjk(clean);
            }
            if (!string.IsNullOrEmpty(enName) && NameUtils.AreTitlesEquivalent(clean, enName))
            {
                return false;
            }
            return true;
        }

        private static async Task<GameNameEntry> FetchSteamAppDetailsAsync(int appId, LanguageFetchProfile profile, CancellationToken ct)
        {
            string appIdStr = appId.ToString();
            string enUrl = "https://store.steampowered.com/api/appdetails?appids=" + appIdStr + "&l=english&filters=basic";
            string enName = await FetchSteamAppNameAsync(enUrl, appIdStr, ct).ConfigureAwait(false);

            string locName = null;
            bool wantLocalized = !NameLocaleHelper.IsEnglish(profile.PlayniteCode) &&
                                 !string.Equals(profile.SteamLang, "english", StringComparison.OrdinalIgnoreCase);
            if (wantLocalized)
            {
                string locUrl = "https://store.steampowered.com/api/appdetails?appids=" + appIdStr + "&l=" + profile.SteamLang + "&filters=basic";
                locName = await FetchSteamAppNameAsync(locUrl, appIdStr, ct).ConfigureAwait(false);
            }

            if (string.IsNullOrEmpty(locName) && string.IsNullOrEmpty(enName))
            {
                return null;
            }

            var entry = new GameNameEntry();
            entry.EnName = !string.IsNullOrEmpty(enName) ? enName : (!NameUtils.ContainsCjk(locName) ? locName : null);
            if (wantLocalized && IsAcceptableLocalizedName(locName, entry.EnName, profile))
            {
                NameLocaleHelper.SetLocalizedName(entry, profile.PlayniteCode, locName);
            }
            entry.Source = "steam";
            entry.Manual = false;
            return entry;
        }

        private static async Task<string> FetchSteamAppNameAsync(string url, string appIdStr, CancellationToken ct)
        {
            string body = await GetStringSafeAsync(url, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body))
            {
                return null;
            }

            try
            {
                JObject root = JObject.Parse(body);
                JToken appNode = root[appIdStr];
                if (appNode == null) return null;
                JToken successToken = appNode["success"];
                if (successToken == null || !successToken.Value<bool>()) return null;
                JToken dataNode = appNode["data"];
                if (dataNode == null) return null;
                JToken nameToken = dataNode["name"];
                return nameToken != null ? NameUtils.TrimOrNull(nameToken.Value<string>()) : null;
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: Failed to parse Steam appdetails for " + appIdStr + ": " + ex.Message);
                return null;
            }
        }

        private static async Task<GameNameEntry> FetchViaSteamStoreSearchAsync(string cleanedTitle, LanguageFetchProfile profile, CancellationToken ct)
        {
            string targetNorm = NameUtils.NormalizeUnicodeLetters(cleanedTitle);
            if (string.IsNullOrEmpty(targetNorm))
            {
                return null;
            }

            bool isNonAscii = HasNonAsciiLetters(cleanedTitle);
            string encoded = Uri.EscapeDataString(cleanedTitle);
            string enSearchUrl = "https://store.steampowered.com/api/storesearch/?term=" + encoded + "&l=english&cc=US";
            string locSearchUrl = "https://store.steampowered.com/api/storesearch/?term=" + encoded + "&l=" + profile.SteamLang + "&cc=" + profile.SteamCountry;

            bool useLocFirst = isNonAscii && !string.Equals(profile.SteamLang, "english", StringComparison.OrdinalIgnoreCase);
            string primaryUrl = useLocFirst ? locSearchUrl : enSearchUrl;
            string secondaryUrl = useLocFirst ? enSearchUrl : (string.Equals(profile.SteamLang, "english", StringComparison.OrdinalIgnoreCase) ? null : locSearchUrl);

            int matchedAppId = await SearchSteamAppIdAsync(primaryUrl, targetNorm, ct).ConfigureAwait(false);
            if (matchedAppId <= 0 && !string.IsNullOrEmpty(secondaryUrl))
            {
                matchedAppId = await SearchSteamAppIdAsync(secondaryUrl, targetNorm, ct).ConfigureAwait(false);
            }

            if (matchedAppId <= 0)
            {
                return null;
            }

            return await FetchSteamAppDetailsAsync(matchedAppId, profile, ct).ConfigureAwait(false);
        }

        private static async Task<int> SearchSteamAppIdAsync(string url, string targetNorm, CancellationToken ct)
        {
            string body = await GetStringSafeAsync(url, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(body))
            {
                return 0;
            }

            try
            {
                JObject root = JObject.Parse(body);
                JArray items = root["items"] as JArray;
                if (items == null || items.Count == 0) return 0;

                for (int i = 0; i < items.Count; i++)
                {
                    JToken item = items[i];
                    if (item == null) continue;
                    string type = item["type"] != null ? item["type"].Value<string>() : null;
                    if (!string.IsNullOrEmpty(type) && !string.Equals(type, "app", StringComparison.OrdinalIgnoreCase)) continue;
                    string name = item["name"] != null ? item["name"].Value<string>() : null;
                    int id = item["id"] != null ? item["id"].Value<int>() : 0;
                    if (id <= 0 || string.IsNullOrEmpty(name)) continue;

                    if (string.Equals(NameUtils.NormalizeUnicodeLetters(name), targetNorm, StringComparison.Ordinal))
                    {
                        return id;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: Failed to parse Steam storesearch: " + ex.Message);
            }

            return 0;
        }

        private static async Task<GameNameEntry> FetchFromWikidataAsync(string cleanedTitle, LanguageFetchProfile profile, CancellationToken ct)
        {
            string targetNorm = NameUtils.NormalizeUnicodeLetters(cleanedTitle);
            if (string.IsNullOrEmpty(targetNorm))
            {
                return null;
            }

            bool isNonAscii = HasNonAsciiLetters(cleanedTitle);
            string searchLang = isNonAscii ? (profile.WikidataSearchLang ?? "en") : "en";
            string searchUrl = "https://www.wikidata.org/w/api.php?action=wbsearchentities&search=" +
                               Uri.EscapeDataString(cleanedTitle) +
                               "&language=" + searchLang +
                               "&format=json&limit=5";

            string searchBody = await GetStringSafeAsync(searchUrl, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(searchBody))
            {
                return null;
            }

            var candidateIds = new List<string>();
            var descScores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            var matchTexts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            try
            {
                JObject searchRoot = JObject.Parse(searchBody);
                JArray results = searchRoot["search"] as JArray;
                if (results == null || results.Count == 0) return null;

                for (int i = 0; i < results.Count; i++)
                {
                    JToken item = results[i];
                    if (item == null) continue;
                    string id = item["id"] != null ? item["id"].Value<string>() : null;
                    if (string.IsNullOrEmpty(id)) continue;

                    string label = item["label"] != null ? item["label"].Value<string>() : string.Empty;
                    string desc = item["description"] != null ? item["description"].Value<string>() : string.Empty;
                    string matchText = string.Empty;
                    JToken matchToken = item["match"];
                    if (matchToken != null && matchToken["text"] != null)
                    {
                        matchText = matchToken["text"].Value<string>() ?? string.Empty;
                    }

                    int score = ScoreWikidataDescription(desc);
                    if (NameUtils.NormalizeUnicodeLetters(label) == targetNorm || NameUtils.NormalizeUnicodeLetters(matchText) == targetNorm)
                    {
                        score += 50;
                    }

                    candidateIds.Add(id);
                    descScores[id] = score;
                    matchTexts[id] = matchText;
                }
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: Failed to parse Wikidata search: " + ex.Message);
                return null;
            }

            if (candidateIds.Count == 0) return null;

            var langParamSet = new List<string>();
            if (profile.WikidataCodes != null)
            {
                for (int i = 0; i < profile.WikidataCodes.Length; i++)
                {
                    if (!langParamSet.Contains(profile.WikidataCodes[i])) langParamSet.Add(profile.WikidataCodes[i]);
                }
            }
            if (!langParamSet.Contains("en")) langParamSet.Add("en");

            string entitiesUrl = "https://www.wikidata.org/w/api.php?action=wbgetentities&ids=" +
                                 Uri.EscapeDataString(string.Join("|", candidateIds.ToArray())) +
                                 "&props=labels|claims&languages=" + Uri.EscapeDataString(string.Join("|", langParamSet.ToArray())) +
                                 "&format=json";

            string entitiesBody = await GetStringSafeAsync(entitiesUrl, ct).ConfigureAwait(false);
            if (string.IsNullOrEmpty(entitiesBody)) return null;

            bool wantLocalized = !NameLocaleHelper.IsEnglish(profile.PlayniteCode);

            try
            {
                JObject entitiesRoot = JObject.Parse(entitiesBody);
                JObject entities = entitiesRoot["entities"] as JObject;
                if (entities == null) return null;

                int bestScore = int.MinValue;
                GameNameEntry bestEntry = null;

                for (int i = 0; i < candidateIds.Count; i++)
                {
                    string qid = candidateIds[i];
                    JToken entity = entities[qid];
                    if (entity == null) continue;

                    int score = descScores[qid];
                    bool isGameClaim = HasWikidataGameClaims(entity["claims"] as JObject);
                    if (isGameClaim) score += 100;
                    if (!isGameClaim && score < 60) continue;

                    JObject labels = entity["labels"] as JObject;
                    if (labels == null) continue;

                    string enLabel = GetLabelValue(labels, "en");
                    string locLabel = wantLocalized ? PickBestLocalizedLabel(labels, profile) : null;

                    bool labelMatched = false;
                    for (int k = 0; k < langParamSet.Count; k++)
                    {
                        string val = GetLabelValue(labels, langParamSet[k]);
                        if (!string.IsNullOrEmpty(val) && NameUtils.NormalizeUnicodeLetters(val) == targetNorm)
                        {
                            labelMatched = true;
                            break;
                        }
                    }

                    if (!labelMatched && NameUtils.NormalizeUnicodeLetters(matchTexts[qid]) == targetNorm)
                    {
                        labelMatched = true;
                    }
                    if (!labelMatched) continue;

                    bool validLoc = wantLocalized && IsAcceptableLocalizedName(locLabel, enLabel, profile);
                    if (!validLoc && string.IsNullOrEmpty(enLabel)) continue;

                    if (validLoc && !string.IsNullOrEmpty(enLabel)) score += 25;

                    if (score > bestScore)
                    {
                        bestScore = score;
                        bestEntry = new GameNameEntry();
                        bestEntry.EnName = NameUtils.TrimOrNull(enLabel);
                        if (validLoc)
                        {
                            NameLocaleHelper.SetLocalizedName(bestEntry, profile.PlayniteCode, locLabel);
                        }
                        bestEntry.Source = "wikidata";
                        bestEntry.Manual = false;
                    }
                }

                return bestEntry;
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: Failed to parse Wikidata entities: " + ex.Message);
                return null;
            }
        }

        private static bool HasNonAsciiLetters(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] > 127 && char.IsLetter(s[i])) return true;
            }
            return false;
        }

        private static int ScoreWikidataDescription(string desc)
        {
            if (string.IsNullOrEmpty(desc)) return 0;

            string lower = desc.ToLowerInvariant();
            for (int i = 0; i < GameDescriptionKeywords.Length; i++)
            {
                if (lower.IndexOf(GameDescriptionKeywords[i], StringComparison.Ordinal) >= 0) return 70;
            }
            for (int i = 0; i < NonGameDescriptionKeywords.Length; i++)
            {
                if (lower.IndexOf(NonGameDescriptionKeywords[i], StringComparison.Ordinal) >= 0) return -100;
            }
            return 0;
        }

        private static bool HasWikidataGameClaims(JObject claims)
        {
            if (claims == null) return false;
            if (claims["P1733"] != null || claims["P400"] != null) return true;

            JArray p31 = claims["P31"] as JArray;
            if (p31 != null)
            {
                for (int i = 0; i < p31.Count; i++)
                {
                    JToken mainsnak = p31[i]["mainsnak"];
                    if (mainsnak == null) continue;
                    JToken datavalue = mainsnak["datavalue"];
                    if (datavalue == null) continue;
                    JToken val = datavalue["value"];
                    if (val == null) continue;
                    string entityId = val["id"] != null ? val["id"].Value<string>() : null;
                    if (!string.IsNullOrEmpty(entityId) && WikidataGameTypeIds.Contains(entityId)) return true;
                }
            }
            return false;
        }

        private static string PickBestLocalizedLabel(JObject labels, LanguageFetchProfile profile)
        {
            if (profile == null || profile.WikidataCodes == null) return null;
            for (int i = 0; i < profile.WikidataCodes.Length; i++)
            {
                string val = GetLabelValue(labels, profile.WikidataCodes[i]);
                if (!string.IsNullOrEmpty(val))
                {
                    if (!profile.RequiresCjk || NameUtils.ContainsCjk(val))
                    {
                        return val;
                    }
                }
            }
            return null;
        }

        private static string GetLabelValue(JObject labels, string key)
        {
            JToken node = labels[key];
            if (node == null || node["value"] == null) return null;
            return NameUtils.TrimOrNull(node["value"].Value<string>());
        }

        private static async Task<string> GetStringSafeAsync(string url, CancellationToken ct)
        {
            try
            {
                using (HttpResponseMessage response = await Http.GetAsync(url, ct).ConfigureAwait(false))
                {
                    if (!response.IsSuccessStatusCode) return null;
                    return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                if (ct.IsCancellationRequested) throw;
                return null;
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: HTTP request failed for " + url + ": " + ex.Message);
                return null;
            }
        }
    }
}
