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
        public List<string> Aliases { get; set; }
        public string Source { get; set; }
        public bool Manual { get; set; }

        public GameNameEntry()
        {
            Aliases = new List<string>();
        }

        public GameNameEntry Clone()
        {
            var copy = new GameNameEntry();
            copy.ZhName = ZhName;
            copy.EnName = EnName;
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
        public List<string> Aliases { get; set; }

        public NormalizedNameEntry()
        {
            Aliases = new List<string>();
        }

        public NormalizedNameEntry Clone()
        {
            var copy = new NormalizedNameEntry();
            copy.ZhName = ZhName;
            copy.EnName = EnName;
            copy.Aliases = Aliases != null ? new List<string>(Aliases) : new List<string>();
            return copy;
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
                        // Also capture trailing digits glued to letters if any, e.g. "GTA5"
                        sb.Append(c);
                    }
                }
                else if (c == '\'' || c == '\u2019')
                {
                    // Apostrophe inside a word (e.g. "Assassin's") doesn't start a new word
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

        /// <summary>
        /// Returns true when the game's native Playnite Name contains CJK characters and we have
        /// a clean non-CJK English canonical name to normalize it to (keeping DuplicateHider,
        /// A-Z sorting, and metadata plugins consistent across all platforms).
        /// </summary>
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

        /// <summary>
        /// Default display policy: primary title is always English (EnName) when available,
        /// falling back to the original Playnite game name.
        /// </summary>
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

        /// <summary>
        /// Default display policy: subtitle is always Chinese (ZhName) when available
        /// and distinct from the resolved primary title.
        /// </summary>
        public static string GetSubtitleDisplayName(string gameName, GameNameEntry entry)
        {
            if (entry == null)
            {
                return null;
            }
            return ResolveSubtitleName(gameName, entry.EnName, entry.ZhName);
        }

        public static string ResolveSubtitleName(string gameName, string enName, string zhName)
        {
            string zh = TrimOrNull(zhName);
            if (string.IsNullOrEmpty(zh))
            {
                return null;
            }

            string primary = ResolvePrimaryName(gameName, enName);
            string normPrimary = NormalizeName(primary);
            string normZh = NormalizeName(zh);
            if (!string.IsNullOrEmpty(normPrimary) && normZh == normPrimary)
            {
                return null;
            }

            return zh;
        }

        public static string GetAlternateDisplayName(string gameName, GameNameEntry entry)
        {
            return GetSubtitleDisplayName(gameName, entry);
        }

        public static string BuildTooltip(string gameName, GameNameEntry entry)
        {
            if (entry == null)
            {
                return null;
            }
            return BuildTooltip(entry.EnName, entry.ZhName, entry.Aliases);
        }

        public static string BuildTooltip(string enName, string zhName, List<string> aliases)
        {
            var lines = new List<string>();
            string en = TrimOrNull(enName);
            string zh = TrimOrNull(zhName);

            if (!string.IsNullOrEmpty(en))
            {
                lines.Add("英文名: " + en);
            }
            if (!string.IsNullOrEmpty(zh))
            {
                lines.Add("中文名: " + zh);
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
                    lines.Add("别名: " + string.Join(", ", nonEmpty.ToArray()));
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
            // Strip wrapping Chinese book title marks 《》 or 「」
            if (s.Length >= 2 && ((s[0] == '\u300a' && s[s.Length - 1] == '\u300b') || (s[0] == '\u300c' && s[s.Length - 1] == '\u300d')))
            {
                s = s.Substring(1, s.Length - 2).Trim();
            }
            s = s.Replace("\u300a", " ").Replace("\u300b", " ");
            s = TrademarkRegex.Replace(s, "");
            s = RegionBracketRegex.Replace(s, " ");
            s = MultiSpaceRegex.Replace(s, " ").Trim();

            // Strip trailing standalone platform/language tags after dash or space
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
