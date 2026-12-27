using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace PlayniteToolkit
{
    public class NameDatabase
    {
        public int Version { get; set; }
        public Dictionary<string, GameNameEntry> ByGameId { get; set; }
        public Dictionary<string, NormalizedNameEntry> ByNormalizedName { get; set; }

        public NameDatabase()
        {
            Version = 1;
            ByGameId = new Dictionary<string, GameNameEntry>(StringComparer.OrdinalIgnoreCase);
            ByNormalizedName = new Dictionary<string, NormalizedNameEntry>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public class GameNameEntry
    {
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public Dictionary<string, string> LocalizedNames { get; set; }
        public List<string> Aliases { get; set; }
        public string Source { get; set; }
        public bool Manual { get; set; }

        public GameNameEntry()
        {
            LocalizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Aliases = new List<string>();
        }

        public GameNameEntry Clone()
        {
            var copy = new GameNameEntry();
            copy.ZhName = ZhName;
            copy.EnName = EnName;
            copy.LocalizedNames = LocalizedNames != null
                ? new Dictionary<string, string>(LocalizedNames, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            copy.Aliases = Aliases != null ? new List<string>(Aliases) : new List<string>();
            copy.Source = Source;
            copy.Manual = Manual;
            return copy;
        }
    }

    public class NormalizedNameEntry
    {
        public string ZhName { get; set; }
        public string EnName { get; set; }
        public Dictionary<string, string> LocalizedNames { get; set; }
        public List<string> Aliases { get; set; }

        public NormalizedNameEntry()
        {
            LocalizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Aliases = new List<string>();
        }

        public NormalizedNameEntry Clone()
        {
            var copy = new NormalizedNameEntry();
            copy.ZhName = ZhName;
            copy.EnName = EnName;
            copy.LocalizedNames = LocalizedNames != null
                ? new Dictionary<string, string>(LocalizedNames, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            copy.Aliases = Aliases != null ? new List<string>(Aliases) : new List<string>();
            return copy;
        }
    }

    public sealed class LanguageFetchProfile
    {
        public string PlayniteCode { get; set; }
        public string SteamLang { get; set; }
        public string SteamCountry { get; set; }
        public string[] WikidataCodes { get; set; }
        public string WikidataSearchLang { get; set; }
        public bool RequiresCjk { get; set; }
    }

    public static class NameLocaleHelper
    {
        public static string NormalizeLanguageCode(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return "en_US";
            }
            string s = language.Trim().Replace('-', '_');
            int idx = s.IndexOf('_');
            if (idx > 0 && idx + 1 < s.Length)
            {
                return s.Substring(0, idx).ToLowerInvariant() + "_" + s.Substring(idx + 1).ToUpperInvariant();
            }
            return s.ToLowerInvariant();
        }

        public static bool IsEnglish(string language)
        {
            if (string.IsNullOrWhiteSpace(language))
            {
                return true;
            }
            string norm = NormalizeLanguageCode(language);
            return string.Equals(norm, "en", StringComparison.OrdinalIgnoreCase) ||
                   norm.StartsWith("en_", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsSimplifiedChinese(string language)
        {
            string norm = NormalizeLanguageCode(language);
            return string.Equals(norm, "zh_CN", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh_SG", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh_HANS", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh", StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsTraditionalChinese(string language)
        {
            string norm = NormalizeLanguageCode(language);
            return string.Equals(norm, "zh_TW", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh_HK", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh_MO", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(norm, "zh_HANT", StringComparison.OrdinalIgnoreCase);
        }

        public static string GetLocalizedName(Dictionary<string, string> localizedNames, string legacyZhName, string language)
        {
            if (IsEnglish(language))
            {
                return null;
            }

            string norm = NormalizeLanguageCode(language);
            if (localizedNames != null)
            {
                string exact;
                if (localizedNames.TryGetValue(norm, out exact) && !string.IsNullOrWhiteSpace(exact))
                {
                    return exact.Trim();
                }

                // Match same primary subtag for regional variants (e.g. es_AR -> es_ES, pt_PT -> pt_BR) except zh_CN vs zh_TW
                if (!IsSimplifiedChinese(norm) && !IsTraditionalChinese(norm))
                {
                    int sep = norm.IndexOf('_');
                    string prefix = sep > 0 ? norm.Substring(0, sep + 1) : (norm + "_");
                    foreach (KeyValuePair<string, string> kv in localizedNames)
                    {
                        if (!string.IsNullOrWhiteSpace(kv.Value) &&
                            (string.Equals(kv.Key, norm, StringComparison.OrdinalIgnoreCase) ||
                             kv.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                        {
                            return kv.Value.Trim();
                        }
                    }
                }
            }

            if (IsSimplifiedChinese(norm))
            {
                return NameUtils.TrimOrNull(legacyZhName);
            }

            return null;
        }

        public static string GetLocalizedName(GameNameEntry entry, string language)
        {
            if (entry == null) return null;
            return GetLocalizedName(entry.LocalizedNames, entry.ZhName, language);
        }

        public static string GetLocalizedName(NormalizedNameEntry entry, string language)
        {
            if (entry == null) return null;
            return GetLocalizedName(entry.LocalizedNames, entry.ZhName, language);
        }

        public static void SetLocalizedName(GameNameEntry entry, string language, string value)
        {
            if (entry == null || IsEnglish(language)) return;
            string norm = NormalizeLanguageCode(language);
            string clean = NameUtils.TrimOrNull(value);
            if (entry.LocalizedNames == null)
            {
                entry.LocalizedNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }

            if (string.IsNullOrEmpty(clean))
            {
                entry.LocalizedNames.Remove(norm);
            }
            else
            {
                entry.LocalizedNames[norm] = clean;
            }

            if (IsSimplifiedChinese(norm))
            {
                entry.ZhName = clean;
            }
        }

        public static Dictionary<string, string> MergeLocalizedNames(Dictionary<string, string> first, Dictionary<string, string> second)
        {
            var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (first != null)
            {
                foreach (KeyValuePair<string, string> kv in first)
                {
                    string clean = NameUtils.TrimOrNull(kv.Value);
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrEmpty(clean))
                    {
                        merged[NormalizeLanguageCode(kv.Key)] = clean;
                    }
                }
            }
            if (second != null)
            {
                foreach (KeyValuePair<string, string> kv in second)
                {
                    string clean = NameUtils.TrimOrNull(kv.Value);
                    if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrEmpty(clean))
                    {
                        merged[NormalizeLanguageCode(kv.Key)] = clean;
                    }
                }
            }
            return merged;
        }

        public static LanguageFetchProfile ResolveProfile(string language)
        {
            string norm = NormalizeLanguageCode(language);
            if (IsEnglish(norm))
            {
                return new LanguageFetchProfile
                {
                    PlayniteCode = "en_US",
                    SteamLang = "english",
                    SteamCountry = "US",
                    WikidataCodes = new string[] { "en" },
                    WikidataSearchLang = "en",
                    RequiresCjk = false
                };
            }

            if (IsSimplifiedChinese(norm))
            {
                return new LanguageFetchProfile
                {
                    PlayniteCode = "zh_CN",
                    SteamLang = "schinese",
                    SteamCountry = "CN",
                    WikidataCodes = new string[] { "zh-cn", "zh-hans", "zh", "zh-hk", "zh-tw" },
                    WikidataSearchLang = "zh",
                    RequiresCjk = true
                };
            }

            if (IsTraditionalChinese(norm))
            {
                return new LanguageFetchProfile
                {
                    PlayniteCode = "zh_TW",
                    SteamLang = "tchinese",
                    SteamCountry = "TW",
                    WikidataCodes = new string[] { "zh-tw", "zh-hant", "zh-hk", "zh", "zh-hans" },
                    WikidataSearchLang = "zh",
                    RequiresCjk = true
                };
            }

            string lower = norm.ToLowerInvariant();
            if (lower.StartsWith("ja")) return MakeProfile("ja_JP", "japanese", "JP", new[] { "ja" }, "ja");
            if (lower.StartsWith("ko")) return MakeProfile("ko_KR", "koreana", "KR", new[] { "ko" }, "ko");
            if (lower.StartsWith("ar")) return MakeProfile("ar_SA", "arabic", "SA", new[] { "ar" }, "ar");
            if (lower.StartsWith("bg")) return MakeProfile("bg_BG", "bulgarian", "BG", new[] { "bg" }, "bg");
            if (lower.StartsWith("ca")) return MakeProfile("ca_ES", "spanish", "ES", new[] { "ca", "es" }, "ca");
            if (lower.StartsWith("cs")) return MakeProfile("cs_CZ", "czech", "CZ", new[] { "cs" }, "cs");
            if (lower.StartsWith("da")) return MakeProfile("da_DK", "danish", "DK", new[] { "da" }, "da");
            if (lower.StartsWith("de")) return MakeProfile("de_DE", "german", "DE", new[] { "de" }, "de");
            if (lower.StartsWith("el")) return MakeProfile("el_GR", "greek", "GR", new[] { "el" }, "el");
            if (lower == "es_ar" || lower == "es_mx" || lower == "es_419") return MakeProfile(norm, "latam", "MX", new[] { "es" }, "es");
            if (lower.StartsWith("es")) return MakeProfile("es_ES", "spanish", "ES", new[] { "es" }, "es");
            if (lower.StartsWith("et")) return MakeProfile("et_EE", "english", "EE", new[] { "et" }, "et");
            if (lower.StartsWith("fa")) return MakeProfile("fa_IR", "english", "IR", new[] { "fa" }, "fa");
            if (lower.StartsWith("fi")) return MakeProfile("fi_FI", "finnish", "FI", new[] { "fi" }, "fi");
            if (lower.StartsWith("fr")) return MakeProfile("fr_FR", "french", "FR", new[] { "fr" }, "fr");
            if (lower.StartsWith("gl")) return MakeProfile("gl_ES", "spanish", "ES", new[] { "gl", "es" }, "gl");
            if (lower.StartsWith("he")) return MakeProfile("he_IL", "english", "IL", new[] { "he" }, "he");
            if (lower.StartsWith("hr")) return MakeProfile("hr_HR", "english", "HR", new[] { "hr" }, "hr");
            if (lower.StartsWith("hu")) return MakeProfile("hu_HU", "hungarian", "HU", new[] { "hu" }, "hu");
            if (lower.StartsWith("id")) return MakeProfile("id_ID", "indonesian", "ID", new[] { "id" }, "id");
            if (lower.StartsWith("it")) return MakeProfile("it_IT", "italian", "IT", new[] { "it" }, "it");
            if (lower.StartsWith("lt")) return MakeProfile("lt_LT", "english", "LT", new[] { "lt" }, "lt");
            if (lower.StartsWith("mr")) return MakeProfile("mr_IN", "english", "IN", new[] { "mr" }, "mr");
            if (lower.StartsWith("nl")) return MakeProfile("nl_NL", "dutch", "NL", new[] { "nl" }, "nl");
            if (lower.StartsWith("no") || lower.StartsWith("nb")) return MakeProfile("no_NO", "norwegian", "NO", new[] { "nb", "no" }, "nb");
            if (lower.StartsWith("pl")) return MakeProfile("pl_PL", "polish", "PL", new[] { "pl" }, "pl");
            if (lower == "pt_br") return MakeProfile("pt_BR", "brazilian", "BR", new[] { "pt-br", "pt" }, "pt");
            if (lower.StartsWith("pt")) return MakeProfile("pt_PT", "portuguese", "PT", new[] { "pt", "pt-br" }, "pt");
            if (lower.StartsWith("ro")) return MakeProfile("ro_RO", "romanian", "RO", new[] { "ro" }, "ro");
            if (lower.StartsWith("ru")) return MakeProfile("ru_RU", "russian", "RU", new[] { "ru" }, "ru");
            if (lower.StartsWith("sk")) return MakeProfile("sk_SK", "english", "SK", new[] { "sk" }, "sk");
            if (lower.StartsWith("sr")) return MakeProfile("sr_SP", "english", "RS", new[] { "sr", "sr-ec", "sr-el" }, "sr");
            if (lower.StartsWith("sv")) return MakeProfile("sv_SE", "swedish", "SE", new[] { "sv" }, "sv");
            if (lower.StartsWith("tr")) return MakeProfile("tr_TR", "turkish", "TR", new[] { "tr" }, "tr");
            if (lower.StartsWith("uk")) return MakeProfile("uk_UA", "ukrainian", "UA", new[] { "uk" }, "uk");
            if (lower.StartsWith("vi")) return MakeProfile("vi_VN", "vietnamese", "VN", new[] { "vi" }, "vi");

            int u = lower.IndexOf('_');
            string iso = u > 0 ? lower.Substring(0, u) : lower;
            return MakeProfile(norm, "english", "US", new[] { iso }, iso);
        }

        private static LanguageFetchProfile MakeProfile(string code, string steamLang, string cc, string[] wdCodes, string wdSearch)
        {
            return new LanguageFetchProfile
            {
                PlayniteCode = code,
                SteamLang = steamLang,
                SteamCountry = cc,
                WikidataCodes = wdCodes,
                WikidataSearchLang = wdSearch,
                RequiresCjk = false
            };
        }
    }

    public static class NameUtils
    {
        private static readonly Regex RegionBracketRegex = new Regex(
            @"\s*[\(\[【（](?:PS[345]|PS4\s*[&/]\s*PS5|Xbox(?:\s+(?:One|Series\s*X\|S|Series\s*X/S|360))?|PC|Switch|Windows|中文版|简体中文版|繁體中文版|中英文版|中日英文版|中英韩文版|英文版|日文版|韩文版|亞洲版|亚洲版|港版|日版|美版|欧版|Asia|US|EU|JP|HK|TW|CN|CHT|CHS|ENG|JPN|Chinese|English|Japanese|Korean|Simplified\s+Chinese|Traditional\s+Chinese|Game\s+Preview|Trial|Demo)[\)\]】）]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private static readonly Regex TrademarkRegex = new Regex(@"[™®©]", RegexOptions.Compiled);
        private static readonly Regex MultiSpaceRegex = new Regex(@"\s+", RegexOptions.Compiled);

        /// <summary>
        /// Lowercase invariant; keep only ASCII letters/digits (a-z0-9) and CJK Unified Ideographs (\u4e00-\u9fff).
        /// </summary>
        public static string NormalizeName(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            string lower = s.ToLowerInvariant();
            var sb = new StringBuilder(lower.Length);
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if ((c >= 'a' && c <= 'z') ||
                    (c >= '0' && c <= '9') ||
                    (c >= '\u4e00' && c <= '\u9fff'))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        /// <summary>
        /// Unicode-aware normalization used for comparing titles across scripts (Latin, CJK, Kana, Hangul, Cyrillic, etc.).
        /// </summary>
        public static string NormalizeUnicodeLetters(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            string lower = s.ToLowerInvariant();
            var sb = new StringBuilder(lower.Length);
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if (char.IsLetterOrDigit(c))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        public static bool AreTitlesEquivalent(string a, string b)
        {
            string na = NormalizeUnicodeLetters(a);
            string nb = NormalizeUnicodeLetters(b);
            return !string.IsNullOrEmpty(na) && string.Equals(na, nb, StringComparison.Ordinal);
        }

        public static bool ContainsCjk(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return false;
            }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '\u4e00' && c <= '\u9fff')
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsPureAsciiAlphaNum(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return false;
            }
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool isAsciiAlNum = (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9');
                if (!isAsciiAlNum)
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary>
        /// Extracts lowercase initials from ASCII alphanumeric words, e.g. "God of War" -> "gow", "Red Dead Redemption 2" -> "rdr2".
        /// </summary>
        public static string GetAsciiInitials(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            string lower = s.ToLowerInvariant();
            var sb = new StringBuilder();
            bool inWord = false;
            int wordCount = 0;

            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                bool isLetter = (c >= 'a' && c <= 'z');
                bool isDigit = (c >= '0' && c <= '9');

                if (isLetter || isDigit)
                {
                    if (!inWord)
                    {
                        sb.Append(c);
                        inWord = true;
                        wordCount++;
                    }
                    else if (isDigit && i > 0 && !(lower[i - 1] >= '0' && lower[i - 1] <= '9'))
                    {
                        sb.Append(c);
                    }
                }
                else if (c == '\'' || c == '\u2019')
                {
                }
                else
                {
                    inWord = false;
                }
            }

            if (wordCount < 2)
            {
                return string.Empty;
            }
            return sb.ToString();
        }

        public static bool NeedsEnglishNameNormalization(string currentGameName, string enName)
        {
            if (!ContainsCjk(currentGameName))
            {
                return false;
            }
            string cleanEn = TrimOrNull(enName);
            if (string.IsNullOrEmpty(cleanEn) || ContainsCjk(cleanEn))
            {
                return false;
            }
            return !string.Equals(currentGameName.Trim(), cleanEn, StringComparison.Ordinal);
        }

        public static string GetPrimaryDisplayName(string gameName, GameNameEntry entry)
        {
            return ResolvePrimaryName(gameName, entry != null ? entry.EnName : null);
        }

        public static string ResolvePrimaryName(string gameName, string enName)
        {
            string en = TrimOrNull(enName);
            if (!string.IsNullOrEmpty(en))
            {
                return en;
            }
            return TrimOrNull(gameName) ?? string.Empty;
        }

        public static string GetSubtitleDisplayName(string gameName, GameNameEntry entry, string activeLanguage = "zh_CN")
        {
            if (entry == null || NameLocaleHelper.IsEnglish(activeLanguage))
            {
                return null;
            }
            string locName = NameLocaleHelper.GetLocalizedName(entry, activeLanguage);
            return ResolveSubtitleName(gameName, entry.EnName, locName, activeLanguage);
        }

        public static string ResolveSubtitleName(string gameName, string enName, string localizedName, string activeLanguage = "zh_CN")
        {
            if (NameLocaleHelper.IsEnglish(activeLanguage))
            {
                return null;
            }

            string loc = TrimOrNull(localizedName);
            if (string.IsNullOrEmpty(loc))
            {
                return null;
            }

            string primary = ResolvePrimaryName(gameName, enName);
            if (AreTitlesEquivalent(primary, loc))
            {
                return null;
            }

            return loc;
        }

        public static string GetAlternateDisplayName(string gameName, GameNameEntry entry, string activeLanguage = "zh_CN")
        {
            return GetSubtitleDisplayName(gameName, entry, activeLanguage);
        }

        public static string BuildTooltip(string gameName, GameNameEntry entry, string activeLanguage = "zh_CN")
        {
            if (entry == null)
            {
                return null;
            }
            string locName = NameLocaleHelper.GetLocalizedName(entry, activeLanguage);
            return BuildTooltip(entry.EnName, locName, entry.Aliases, activeLanguage);
        }

        public static string BuildTooltip(string enName, string localizedName, List<string> aliases, string activeLanguage = "zh_CN")
        {
            var lines = new List<string>();
            bool isEnglish = NameLocaleHelper.IsEnglish(activeLanguage);

            if (!isEnglish)
            {
                string en = TrimOrNull(enName);
                string loc = TrimOrNull(localizedName);

                if (!string.IsNullOrEmpty(en))
                {
                    lines.Add(Loc.Format("LOCPlayniteToolkit_Multilingual_TipEn", "English: {0}", en));
                }
                if (!string.IsNullOrEmpty(loc))
                {
                    string locLine = NameLocaleHelper.IsSimplifiedChinese(activeLanguage)
                        ? Loc.Format("LOCPlayniteToolkit_Multilingual_TipZh", "Chinese: {0}", loc)
                        : Loc.Format("LOCPlayniteToolkit_Multilingual_TipLocal", "Localized ({0}): {1}", NameLocaleHelper.NormalizeLanguageCode(activeLanguage), loc);
                    lines.Add(locLine);
                }
            }

            if (aliases != null && aliases.Count > 0)
            {
                var nonEmpty = new List<string>();
                for (int i = 0; i < aliases.Count; i++)
                {
                    string a = TrimOrNull(aliases[i]);
                    if (!string.IsNullOrEmpty(a))
                    {
                        nonEmpty.Add(a);
                    }
                }
                if (nonEmpty.Count > 0)
                {
                    lines.Add(Loc.Format("LOCPlayniteToolkit_Multilingual_TipAliases", "Aliases: {0}", string.Join(", ", nonEmpty.ToArray())));
                }
            }

            if (lines.Count == 0)
            {
                return null;
            }
            return string.Join(Environment.NewLine, lines.ToArray());
        }

        public static string CleanGameTitleForQuery(string title)
        {
            if (string.IsNullOrEmpty(title))
            {
                return string.Empty;
            }

            string s = title.Trim();
            if (s.Length >= 2 && ((s[0] == '\u300a' && s[s.Length - 1] == '\u300b') || (s[0] == '\u300c' && s[s.Length - 1] == '\u300d')))
            {
                s = s.Substring(1, s.Length - 2).Trim();
            }
            s = s.Replace("\u300a", " ").Replace("\u300b", " ");
            s = TrademarkRegex.Replace(s, "");
            s = RegionBracketRegex.Replace(s, " ");
            s = MultiSpaceRegex.Replace(s, " ").Trim();

            string[] trailingTags = new string[]
            {
                " - PS4 & PS5", " - PS4", " - PS5", " PS4 & PS5", " PS4", " PS5",
                " 中文版", " 中英文版", " 中日英文版", " 英文版", " 日文版", " 简体中文版", " 繁體中文版"
            };
            bool stripped = true;
            while (stripped)
            {
                stripped = false;
                for (int i = 0; i < trailingTags.Length; i++)
                {
                    string tag = trailingTags[i];
                    if (s.Length > tag.Length && s.EndsWith(tag, StringComparison.OrdinalIgnoreCase))
                    {
                        s = s.Substring(0, s.Length - tag.Length).Trim();
                        stripped = true;
                    }
                }
            }

            return s;
        }

        public static List<string> ParseAliases(string raw)
        {
            var result = new List<string>();
            if (string.IsNullOrEmpty(raw))
            {
                return result;
            }

            string[] parts = raw.Split(new char[] { ',', '\uff0c', ';', '\uff1b', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < parts.Length; i++)
            {
                string item = parts[i].Trim();
                if (!string.IsNullOrEmpty(item) && seen.Add(item))
                {
                    result.Add(item);
                }
            }
            return result;
        }

        public static List<string> MergeAliases(List<string> first, List<string> second)
        {
            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (first != null)
            {
                for (int i = 0; i < first.Count; i++)
                {
                    string a = TrimOrNull(first[i]);
                    if (!string.IsNullOrEmpty(a) && seen.Add(a))
                    {
                        result.Add(a);
                    }
                }
            }
            if (second != null)
            {
                for (int i = 0; i < second.Count; i++)
                {
                    string a = TrimOrNull(second[i]);
                    if (!string.IsNullOrEmpty(a) && seen.Add(a))
                    {
                        result.Add(a);
                    }
                }
            }
            return result;
        }

        public static string TrimOrNull(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return null;
            }
            return s.Trim();
        }
    }
}
