using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public class MergeCandidateGroup
    {
        public string ProposedName { get; set; }
        public string SubtitleName { get; set; }
        public int BestScore { get; set; }
        public string PrimaryReason { get; set; }
        public List<Game> Games { get; set; }
        public HashSet<Guid> AlreadyMergedIds { get; set; }

        public MergeCandidateGroup()
        {
            Games = new List<Game>();
            AlreadyMergedIds = new HashSet<Guid>();
        }
    }

    /// <summary>
    /// Robust multi-signal token + lexical similarity matcher with hard sequel, demo/DLC,
    /// subtitle-clash, and same-platform guards. Replaces brittle manual regex lists.
    /// </summary>
    public static class MergeMatcher
    {
        private static readonly Regex TrademarkRx = new Regex(@"[™®©]", RegexOptions.Compiled);
        private static readonly Regex RomanRange13Rx = new Regex(@"(?i)\bI\s*-\s*III\b", RegexOptions.Compiled);
        private static readonly Regex RomanRange46Rx = new Regex(@"(?i)\bIV\s*-\s*VI\b", RegexOptions.Compiled);
        private static readonly Regex NonFullRx = new Regex(
            @"(?i)\b(?:demo|trial|beta|alpha|playtest|teaser|soundtrack|ost|artbook|bonus\s+content|digital\s+deluxe\s+content|season\s+pass|expansion\s+pass|upgrade\s+pack|public\s+test|test\s+server)\b|体验版|试玩版|测试版",
            RegexOptions.Compiled);

        private static readonly Regex[] PlatformPhraseRxs = new Regex[]
        {
            new Regex(@"(?i)\s*[\(\[]\s*(?:PS[345](?:\s*(?:&|/|and)\s*PS[45])?|PlayStation\s*[345](?:\s*(?:&|/|and)\s*PlayStation\s*[45])?|PS\s*Vita|Xbox(?:\s+(?:360|One|Series\s*X[\|/]S))?(?:\s*(?:&|/|and)\s*Xbox\s+Series\s*X[\|/]S)?|PC|Windows(?:\s*(?:10|11))?|Win\s*10|Microsoft\s+Store|Cross-?Gen(?:\s+(?:Bundle|Edition))?|Standard\s+Edition)\s*[\)\]]", RegexOptions.Compiled),
            new Regex(@"(?i)\s*(?:[-–—:]\s*|\s+)(?:Standard\s+Edition|Base\s+Game|Cross-?Gen\s+(?:Bundle|Edition))\s*$", RegexOptions.Compiled),
            new Regex(@"(?i)\s*(?:[-–—:]\s*|\s+)(?:(?:for\s+)?(?:PS[345](?:\s*(?:&|/|and)\s*PS[45])?|PlayStation\s*[345](?:\s*(?:&|/|and)\s*PlayStation\s*[45])?|PS\s*Vita)(?:\s+(?:Version|Edition))?)\s*$", RegexOptions.Compiled),
            new Regex(@"(?i)\s*(?:(?:[-–—:]\s*|\s+)(?:for\s+)?(?:Xbox\s+One\s*(?:&|/|and)\s*Xbox\s+Series\s*X[\|/]S|Xbox\s+Series\s*X[\|/]S|Xbox\s+One|Xbox\s+360|Windows\s*(?:10|11)|Win\s*10|Microsoft\s+Store)(?:\s+(?:Version|Edition))?|(?:[-–—:]\s*|\s+for\s+)(?:Windows|PC)(?:\s+(?:Version|Edition))?|\s+(?:Windows|PC|Xbox)\s+(?:Version|Edition))\s*$", RegexOptions.Compiled)
        };

        private static readonly Regex[] EditionPhraseRxs = new Regex[]
        {
            new Regex(@"(?i)\s*(?:[-–—:]\s*|\s+)(?:the\s+)?(?:game\s+of\s+the\s+year(?:\s+edition)?|goty(?:\s+edition)?|definitive\s+edition|complete\s+(?:edition|journey|collection)|ultimate\s+(?:edition|knockout)|legendary\s+edition|director'?s\s+cut|remastered|remake|special\s+edition|anniversary\s+edition|enhanced\s+edition|deluxe\s+edition|gold\s+edition|platinum\s+edition|console\s+edition|voidheart\s+edition|rehydrated|hd\s+edition|hd|edition)\s*$", RegexOptions.Compiled)
        };

        private static readonly Dictionary<string, string> RomanMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "ii", "2" }, { "iii", "3" }, { "iv", "4" }, { "v", "5" }, { "vi", "6" },
            { "vii", "7" }, { "viii", "8" }, { "ix", "9" }, { "x", "10" }, { "xi", "11" },
            { "xii", "12" }, { "xiii", "13" }, { "xiv", "14" }, { "xv", "15" }, { "xvi", "16" }
        };

        private static readonly HashSet<string> StopWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "the", "a", "an", "of", "and", "in", "on", "to", "for", "with"
        };

        private static readonly HashSet<string> KnownExpansionOrAliasSubtitleWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "iceborne", "sunbreak", "phantom", "liberty", "shadow", "erdtree", "starring", "lara", "croft",
            "tamriel", "unlimited", "ultimate", "knockout", "royal", "golden", "fes", "reload", "scholar",
            "prepare", "die", "intergrade", "directors", "director", "cut", "definitive", "complete", "goty"
        };

        public class TitleFingerprint
        {
            public Game Game;
            public string CanonicalEn;
            public string CanonicalZh;
            public bool IsNonFullGame;
            public string PlatformStripped;
            public string BaseCore;
            public string MainPart;
            public string SubPart;
            public string NormExact;
            public string NormPlatformStripped;
            public string NormBase;
            public string NormEnFromStore;
            public string NormZh;
            public List<string> CoreTokens;
            public List<string> BaseTokens;
            public List<string> EditionTokens;
            public List<string> CoreNumbers;
            public string SourceKey;
            public string PlatformKey;
        }

        private class PairMatch
        {
            public int IndexA;
            public int IndexB;
            public int Score;
            public string Reason;
        }

        public static TitleFingerprint BuildFingerprint(Game game, NameStore store)
        {
            var fp = new TitleFingerprint();
            fp.Game = game;
            fp.EditionTokens = new List<string>();
            fp.CoreNumbers = new List<string>();

            string primaryName = null;
            string subtitleName = null;
            string tooltip = null;
            if (store != null)
            {
                store.ResolveDisplay(game, out primaryName, out subtitleName, out tooltip);
            }

            string rawName = game != null ? (game.Name ?? string.Empty) : string.Empty;
            fp.CanonicalEn = !string.IsNullOrWhiteSpace(primaryName) ? primaryName.Trim() : rawName.Trim();
            fp.CanonicalZh = NameUtils.TrimOrNull(subtitleName);
            fp.NormEnFromStore = NormAlnum(fp.CanonicalEn);
            fp.NormZh = NormAlnum(fp.CanonicalZh);

            // Analyze rawName first for exact platform/edition differences; fall back to CanonicalEn if rawName is CJK
            string analyzeTitle = NameUtils.ContainsCjk(rawName) ? fp.CanonicalEn : rawName;
            string cleaned = NormalizePunctuation(analyzeTitle);

            fp.IsNonFullGame = NonFullRx.IsMatch(cleaned) || NonFullRx.IsMatch(rawName);
            fp.NormExact = NormAlnum(cleaned);

            // Iteratively strip recognized platform / store / packaging phrases
            string pStripped = cleaned;
            bool changed = true;
            int guard = 0;
            while (changed && guard++ < 4)
            {
                changed = false;
                for (int i = 0; i < PlatformPhraseRxs.Length; i++)
                {
                    if (PlatformPhraseRxs[i].IsMatch(pStripped))
                    {
                        pStripped = PlatformPhraseRxs[i].Replace(pStripped, string.Empty).Trim();
                        changed = true;
                    }
                }
            }
            fp.PlatformStripped = pStripped;
            fp.NormPlatformStripped = NormAlnum(pStripped);
            fp.CoreTokens = Tokenize(pStripped);

            // Iteratively strip edition phrases (recording what was stripped as explainable reason)
            string bStripped = pStripped;
            changed = true;
            guard = 0;
            while (changed && guard++ < 3)
            {
                changed = false;
                for (int i = 0; i < EditionPhraseRxs.Length; i++)
                {
                    Match m = EditionPhraseRxs[i].Match(bStripped);
                    if (m.Success)
                    {
                        string ed = m.Value.Trim().TrimStart('-', ':').Trim();
                        if (!string.IsNullOrEmpty(ed))
                        {
                            fp.EditionTokens.Add(ed);
                        }
                        bStripped = EditionPhraseRxs[i].Replace(bStripped, string.Empty).Trim();
                        changed = true;
                    }
                }
            }
            fp.BaseCore = bStripped;
            fp.NormBase = NormAlnum(bStripped);
            fp.BaseTokens = Tokenize(bStripped);

            // Split main title vs subtitle on ':' or " - "
            int splitIdx = pStripped.IndexOf(':');
            int sepLen = 1;
            if (splitIdx < 0)
            {
                splitIdx = pStripped.IndexOf(" - ", StringComparison.Ordinal);
                sepLen = 3;
            }
            if (splitIdx > 0)
            {
                fp.MainPart = pStripped.Substring(0, splitIdx).Trim();
                fp.SubPart = pStripped.Substring(splitIdx + sepLen).Trim();
            }
            else
            {
                fp.MainPart = pStripped;
                fp.SubPart = string.Empty;
            }

            // Extract core sequel/installment numbers (after platform numbers like PS5 / Windows 10 were stripped!)
            for (int i = 0; i < fp.BaseTokens.Count; i++)
            {
                if (IsNumberToken(fp.BaseTokens[i]))
                {
                    fp.CoreNumbers.Add(fp.BaseTokens[i]);
                }
            }

            if (game != null && game.Source != null && !string.IsNullOrEmpty(game.Source.Name))
            {
                fp.SourceKey = game.Source.Name.Trim().ToLowerInvariant();
            }
            else if (game != null && game.SourceId != Guid.Empty)
            {
                fp.SourceKey = game.SourceId.ToString().ToLowerInvariant();
            }
            else
            {
                fp.SourceKey = string.Empty;
            }

            if (game != null && game.Platforms != null && game.Platforms.Count > 0)
            {
                var pNames = new List<string>(game.Platforms.Count);
                for (int i = 0; i < game.Platforms.Count; i++)
                {
                    if (game.Platforms[i] != null && !string.IsNullOrEmpty(game.Platforms[i].Name))
                    {
                        pNames.Add(game.Platforms[i].Name.Trim().ToLowerInvariant());
                    }
                }
                pNames.Sort(StringComparer.Ordinal);
                fp.PlatformKey = string.Join("|", pNames.ToArray());
            }
            else if (game != null && game.PlatformIds != null && game.PlatformIds.Count > 0)
            {
                var pIds = new List<string>(game.PlatformIds.Count);
                for (int i = 0; i < game.PlatformIds.Count; i++)
                {
                    pIds.Add(game.PlatformIds[i].ToString().ToLowerInvariant());
                }
                pIds.Sort(StringComparer.Ordinal);
                fp.PlatformKey = string.Join("|", pIds.ToArray());
            }
            else
            {
                fp.PlatformKey = string.Empty;
            }

            return fp;
        }

        public static int ScorePair(TitleFingerprint a, TitleFingerprint b, out string reason)
        {
            reason = string.Empty;
            if (a == null || b == null || a.Game == null || b.Game == null)
            {
                return 0;
            }
            if (a.Game.Id == b.Game.Id)
            {
                return 0;
            }

            // Hard Guard 1: Demo / Trial / DLC / Bonus Content never merges with full game
            if (a.IsNonFullGame != b.IsNonFullGame)
            {
                return 0;
            }

            // Hard Guard 2: Same storefront/plugin + exact same platform(s) (e.g. Steam PC vs Steam PC)
            // should never be suggested/auto-merged as cross-platform duplicates when titles differ.
            // (Cross-store PC like Steam vs Xbox, or cross-gen like PS5 vs PS4 / Xbox PC vs Console still match!)
            bool sameStoreAndPlatform =
                a.Game.PluginId == b.Game.PluginId &&
                string.Equals(a.SourceKey, b.SourceKey, StringComparison.Ordinal) &&
                string.Equals(a.PlatformKey, b.PlatformKey, StringComparison.Ordinal) &&
                (!string.IsNullOrEmpty(a.SourceKey) || !string.IsNullOrEmpty(a.PlatformKey));

            if (sameStoreAndPlatform && a.NormExact != b.NormExact)
            {
                return 0;
            }

            // Signal 1: Exact normalized match after stripping platform/store/packaging suffixes
            if (!string.IsNullOrEmpty(a.NormPlatformStripped) && a.NormPlatformStripped == b.NormPlatformStripped)
            {
                if (a.NormExact == b.NormExact)
                {
                    reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonExact", "Exact title match");
                    return 100;
                }
                reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonPlatformSuffix", "Platform suffix match");
                return 97;
            }

            // Hard Guard 3: Sequel / installment numbers MUST match
            if (!ListsEqual(a.CoreNumbers, b.CoreNumbers))
            {
                return 0;
            }

            // Signal 2: Exact canonical EnName match from names.json (e.g., Fall Guys vs Ultimate Knockout, ESO vs Tamriel Unlimited, Tomb Raider I-III vs Starring Lara Croft)
            if (!string.IsNullOrEmpty(a.NormEnFromStore) && a.NormEnFromStore == b.NormEnFromStore)
            {
                reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonOfficialEn", "Matching official English title");
                return 96;
            }

            // Signal 3: Exact base match with Edition difference (GOTY, Director's Cut, Remastered, Definitive, Complete, Console, Legendary...)
            if (!string.IsNullOrEmpty(a.NormBase) && a.NormBase == b.NormBase)
            {
                var edDiff = new List<string>();
                for (int i = 0; i < a.EditionTokens.Count; i++)
                {
                    if (!ContainsIgnoreCase(b.EditionTokens, a.EditionTokens[i])) edDiff.Add(a.EditionTokens[i]);
                }
                for (int i = 0; i < b.EditionTokens.Count; i++)
                {
                    if (!ContainsIgnoreCase(a.EditionTokens, b.EditionTokens[i])) edDiff.Add(b.EditionTokens[i]);
                }

                string edLabel = edDiff.Count > 0 ? string.Join(" / ", edDiff.ToArray()) : Loc.Get("LOCPlayniteToolkit_Merge_ReasonEditionDefault", "Edition difference");
                bool isGoty = edLabel.IndexOf("game of the year", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              edLabel.IndexOf("goty", StringComparison.OrdinalIgnoreCase) >= 0;

                reason = Loc.Format("LOCPlayniteToolkit_Merge_ReasonEditionDiff", "Edition diff: {0}", edLabel);
                return isGoty ? 91 : 86;
            }

            // Signal 4: Bilingual ZhName exact match
            if (!string.IsNullOrEmpty(a.NormZh) && a.NormZh == b.NormZh)
            {
                reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonExactZh", "Exact Chinese title match");
                return 95;
            }

            // Hard Guard 4: Subtitle clash (both have distinct colon/dash subtitles under the same franchise, e.g. Hitman: Absolution vs Blood Money)
            if (!string.IsNullOrEmpty(a.SubPart) && !string.IsNullOrEmpty(b.SubPart))
            {
                if (NormAlnum(a.MainPart) == NormAlnum(b.MainPart))
                {
                    List<string> subA = FilterStopWords(Tokenize(a.SubPart));
                    List<string> subB = FilterStopWords(Tokenize(b.SubPart));
                    if (CountIntersection(subA, subB) == 0)
                    {
                        return 0;
                    }
                }
            }

            // Signal 5: Token Dice + Prefix Containment + Character Levenshtein
            var setA = new HashSet<string>(FilterStopWords(a.BaseTokens));
            var setB = new HashSet<string>(FilterStopWords(b.BaseTokens));
            if (setA.Count == 0 || setB.Count == 0)
            {
                return 0;
            }

            int inter = 0;
            foreach (string t in setA)
            {
                if (setB.Contains(t)) inter++;
            }
            if (inter == 0)
            {
                return 0;
            }

            double dice = (2.0 * inter) / (setA.Count + setB.Count);
            double containment = (double)inter / Math.Min(setA.Count, setB.Count);

            int maxLen = Math.Max(a.NormBase.Length, b.NormBase.Length);
            double charSim = maxLen > 0 ? 1.0 - ((double)Levenshtein(a.NormBase, b.NormBase) / maxLen) : 0.0;

            List<string> shortToks = a.CoreTokens.Count <= b.CoreTokens.Count ? a.CoreTokens : b.CoreTokens;
            List<string> longToks = a.CoreTokens.Count <= b.CoreTokens.Count ? b.CoreTokens : a.CoreTokens;
            bool isPrefix = IsTokenPrefix(shortToks, longToks);
            int extraTokens = longToks.Count - shortToks.Count;

            double score = 0;

            // High lexical + token similarity
            if (charSim >= 0.85 && dice >= 0.72)
            {
                score = Math.Round((0.55 * dice + 0.45 * charSim) * 100.0);
                reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonTextSim", "High string similarity");
            }
            else if (isPrefix && containment >= 0.99 && shortToks.Count >= 2 && extraTokens >= 1 && extraTokens <= 3)
            {
                bool extraHasKnownExpansionOrAlias = false;
                for (int k = shortToks.Count; k < longToks.Count; k++)
                {
                    if (KnownExpansionOrAliasSubtitleWords.Contains(longToks[k]))
                    {
                        extraHasKnownExpansionOrAlias = true;
                        break;
                    }
                }

                double ratio = (double)shortToks.Count / longToks.Count;
                if (extraHasKnownExpansionOrAlias)
                {
                    score = Math.Round(74.0 + ratio * 16.0);
                    reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonSubtitleDiff", "Expansion / subtitle difference");
                }
                else if (ratio >= 0.50)
                {
                    score = Math.Round(58.0 + ratio * 18.0);
                    reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonPrefix", "Prefix match (possible sequel/subtitle)");
                }
            }
            else if (dice >= 0.80 && charSim >= 0.72)
            {
                score = Math.Round((0.60 * dice + 0.40 * charSim) * 100.0);
                reason = Loc.Get("LOCPlayniteToolkit_Merge_ReasonTokenSim", "High token similarity");
            }

            if (score > 94)
            {
                score = 94;
            }
            return (int)score;
        }

        public static List<MergeCandidateGroup> FindCandidateGroups(
            IEnumerable<Game> allGames,
            NameStore nameStore,
            MergeStateStore mergeState,
            List<MergedGroupSnapshot> activeGroups,
            HashSet<Guid> ignoredGameIds,
            int minScore)
        {
            var results = new List<MergeCandidateGroup>();
            if (allGames == null)
            {
                return results;
            }

            var activeMap = new Dictionary<Guid, MergedGroupSnapshot>();
            if (activeGroups != null)
            {
                for (int i = 0; i < activeGroups.Count; i++)
                {
                    MergedGroupSnapshot g = activeGroups[i];
                    for (int j = 0; j < g.GameIds.Count; j++)
                    {
                        activeMap[g.GameIds[j]] = g;
                    }
                }
            }

            var fps = new List<TitleFingerprint>();
            var gameById = new Dictionary<Guid, Game>();
            foreach (Game g in allGames)
            {
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;
                if (g.Hidden && IsGiveawayCategory(g)) continue;
                gameById[g.Id] = g;
                if (ignoredGameIds != null && ignoredGameIds.Contains(g.Id)) continue;
                fps.Add(BuildFingerprint(g, nameStore));
            }

            int n = fps.Count;
            if (n < 2)
            {
                return results;
            }

            // Build candidate edges (skip pairs already in the same active DuplicateHider group or dismissed)
            var edges = new List<PairMatch>();
            for (int i = 0; i < n; i++)
            {
                TitleFingerprint fpA = fps[i];
                MergedGroupSnapshot grpA;
                activeMap.TryGetValue(fpA.Game.Id, out grpA);

                for (int j = i + 1; j < n; j++)
                {
                    TitleFingerprint fpB = fps[j];
                    MergedGroupSnapshot grpB;
                    activeMap.TryGetValue(fpB.Game.Id, out grpB);

                    if (grpA != null && grpB != null && ReferenceEquals(grpA, grpB))
                    {
                        continue; // Already merged together!
                    }
                    if (mergeState != null && mergeState.IsPairDismissed(fpA.Game.Id, fpB.Game.Id))
                    {
                        continue;
                    }

                    string reason;
                    int score = ScorePair(fpA, fpB, out reason);
                    if (score >= minScore)
                    {
                        var pm = new PairMatch();
                        pm.IndexA = i;
                        pm.IndexB = j;
                        pm.Score = score;
                        pm.Reason = reason;
                        edges.Add(pm);
                    }
                }
            }

            if (edges.Count == 0)
            {
                return results;
            }

            // Union-Find connected components on candidate edges
            int[] parent = new int[n];
            for (int i = 0; i < n; i++) parent[i] = i;

            for (int i = 0; i < edges.Count; i++)
            {
                Union(parent, edges[i].IndexA, edges[i].IndexB);
            }

            // Also union games that already share the same active DuplicateHider group if any member is involved
            var groupFirstIdx = new Dictionary<MergedGroupSnapshot, int>();
            for (int i = 0; i < n; i++)
            {
                MergedGroupSnapshot grp;
                if (activeMap.TryGetValue(fps[i].Game.Id, out grp) && grp != null)
                {
                    int first;
                    if (groupFirstIdx.TryGetValue(grp, out first))
                    {
                        Union(parent, first, i);
                    }
                    else
                    {
                        groupFirstIdx[grp] = i;
                    }
                }
            }

            // Collect component best score & reason from edges
            var compEdges = new Dictionary<int, PairMatch>();
            for (int i = 0; i < edges.Count; i++)
            {
                int root = Find(parent, edges[i].IndexA);
                PairMatch cur;
                if (!compEdges.TryGetValue(root, out cur) || edges[i].Score > cur.Score)
                {
                    compEdges[root] = edges[i];
                }
            }

            // Collect all member games for each component that has at least one edge
            var compMembers = new Dictionary<int, List<Game>>();
            for (int i = 0; i < n; i++)
            {
                int root = Find(parent, i);
                if (!compEdges.ContainsKey(root)) continue;
                List<Game> list;
                if (!compMembers.TryGetValue(root, out list))
                {
                    list = new List<Game>();
                    compMembers[root] = list;
                }
                list.Add(fps[i].Game);
            }

            foreach (var kvp in compMembers)
            {
                List<Game> members = kvp.Value;
                if (members.Count < 2) continue;

                // Sort members: highest playtime first, then installed, then non-hidden, then name
                members.Sort(delegate(Game x, Game y)
                {
                    int cmp = y.Playtime.CompareTo(x.Playtime);
                    if (cmp != 0) return cmp;
                    cmp = y.IsInstalled.CompareTo(x.IsInstalled);
                    if (cmp != 0) return cmp;
                    cmp = x.Hidden.CompareTo(y.Hidden);
                    if (cmp != 0) return cmp;
                    return string.Compare(x.Name, y.Name, StringComparison.OrdinalIgnoreCase);
                });

                PairMatch bestEdge = compEdges[kvp.Key];
                var cand = new MergeCandidateGroup();
                cand.BestScore = bestEdge.Score;
                cand.PrimaryReason = bestEdge.Reason;
                cand.Games = members;

                // Mark members that already belong to an active DuplicateHider group
                for (int i = 0; i < members.Count; i++)
                {
                    if (activeMap.ContainsKey(members[i].Id))
                    {
                        cand.AlreadyMergedIds.Add(members[i].Id);
                    }
                }

                // Pick cleanest proposed group title (shortest platform-stripped English name among members)
                string bestTitle = members[0].Name;
                string bestSub = null;
                int shortestLen = int.MaxValue;
                for (int i = 0; i < members.Count; i++)
                {
                    string p, s, tip;
                    if (nameStore != null)
                    {
                        nameStore.ResolveDisplay(members[i], out p, out s, out tip);
                    }
                    else
                    {
                        p = members[i].Name;
                        s = null;
                    }
                    if (!string.IsNullOrEmpty(s) && string.IsNullOrEmpty(bestSub))
                    {
                        bestSub = s;
                    }
                    TitleFingerprint mfp = BuildFingerprint(members[i], nameStore);
                    string candidateTitle = !string.IsNullOrEmpty(mfp.PlatformStripped) ? mfp.PlatformStripped : p;
                    if (!string.IsNullOrEmpty(candidateTitle) && candidateTitle.Length < shortestLen)
                    {
                        shortestLen = candidateTitle.Length;
                        bestTitle = candidateTitle;
                    }
                }

                cand.ProposedName = bestTitle;
                cand.SubtitleName = bestSub;
                results.Add(cand);
            }

            results.Sort(delegate(MergeCandidateGroup x, MergeCandidateGroup y)
            {
                int cmp = y.BestScore.CompareTo(x.BestScore);
                if (cmp != 0) return cmp;
                ulong ptX = 0, ptY = 0;
                for (int i = 0; i < x.Games.Count; i++) ptX += x.Games[i].Playtime;
                for (int i = 0; i < y.Games.Count; i++) ptY += y.Games[i].Playtime;
                cmp = ptY.CompareTo(ptX);
                if (cmp != 0) return cmp;
                return string.Compare(x.ProposedName, y.ProposedName, StringComparison.OrdinalIgnoreCase);
            });

            return results;
        }

        private static int Find(int[] parent, int x)
        {
            while (parent[x] != x)
            {
                parent[x] = parent[parent[x]];
                x = parent[x];
            }
            return x;
        }

        private static void Union(int[] parent, int a, int b)
        {
            int ra = Find(parent, a);
            int rb = Find(parent, b);
            if (ra != rb) parent[ra] = rb;
        }

        private static bool IsGiveawayCategory(Game game)
        {
            if (game == null || game.Categories == null) return false;
            for (int i = 0; i < game.Categories.Count; i++)
            {
                if (game.Categories[i] != null && !string.IsNullOrEmpty(game.Categories[i].Name))
                {
                    string n = game.Categories[i].Name.Trim();
                    if (string.Equals(n, "喜加一", StringComparison.Ordinal) ||
                        string.Equals(n, "Freebies", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Giveaway", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(n, "Giveaways", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        private static string NormalizePunctuation(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string cleaned = TrademarkRx.Replace(s, string.Empty)
                .Replace("\u2019", "'")
                .Replace("\u2018", "'")
                .Replace("\u2013", "-")
                .Replace("\u2014", "-")
                .Trim();
            cleaned = RomanRange13Rx.Replace(cleaned, "1-3");
            cleaned = RomanRange46Rx.Replace(cleaned, "4-6");
            return cleaned;
        }

        private static string NormAlnum(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            string lo = s.ToLowerInvariant().Replace("&", "and").Replace("+", "and");
            var sb = new StringBuilder(lo.Length);
            for (int i = 0; i < lo.Length; i++)
            {
                char c = lo[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || (c >= '\u4e00' && c <= '\u9fff'))
                {
                    sb.Append(c);
                }
            }
            return sb.ToString();
        }

        private static List<string> Tokenize(string s)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(s)) return list;
            string clean = s.ToLowerInvariant()
                .Replace("\u2019", "'").Replace("'", string.Empty)
                .Replace("&", " and ").Replace("+", " and ");
            var cur = new StringBuilder();
            for (int i = 0; i < clean.Length; i++)
            {
                char c = clean[i];
                if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
                {
                    cur.Append(c);
                }
                else if (c >= '\u4e00' && c <= '\u9fff')
                {
                    if (cur.Length > 0) { AddToken(list, cur.ToString()); cur.Length = 0; }
                    list.Add(c.ToString());
                }
                else
                {
                    if (cur.Length > 0) { AddToken(list, cur.ToString()); cur.Length = 0; }
                }
            }
            if (cur.Length > 0) AddToken(list, cur.ToString());
            return list;
        }

        private static void AddToken(List<string> list, string tok)
        {
            string mapped;
            if (RomanMap.TryGetValue(tok, out mapped))
            {
                list.Add(mapped);
                return;
            }
            list.Add(tok);
        }

        private static List<string> FilterStopWords(List<string> tokens)
        {
            var filtered = new List<string>(tokens.Count);
            for (int i = 0; i < tokens.Count; i++)
            {
                if (!StopWords.Contains(tokens[i]))
                {
                    filtered.Add(tokens[i]);
                }
            }
            return filtered;
        }

        private static int CountIntersection(List<string> a, List<string> b)
        {
            var setB = new HashSet<string>(b);
            int count = 0;
            var seen = new HashSet<string>();
            for (int i = 0; i < a.Count; i++)
            {
                if (setB.Contains(a[i]) && seen.Add(a[i])) count++;
            }
            return count;
        }

        private static bool IsNumberToken(string t)
        {
            if (string.IsNullOrEmpty(t)) return false;
            for (int i = 0; i < t.Length; i++)
            {
                if (t[i] < '0' || t[i] > '9') return false;
            }
            return true;
        }

        private static bool ListsEqual(List<string> a, List<string> b)
        {
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static bool IsTokenPrefix(List<string> shorter, List<string> longer)
        {
            if (shorter.Count == 0 || shorter.Count > longer.Count) return false;
            for (int i = 0; i < shorter.Count; i++)
            {
                if (!string.Equals(shorter[i], longer[i], StringComparison.Ordinal)) return false;
            }
            return true;
        }

        private static bool ContainsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        private static int Levenshtein(string a, string b)
        {
            int n = a.Length;
            int m = b.Length;
            if (n == 0) return m;
            if (m == 0) return n;

            int[] prev = new int[m + 1];
            int[] curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;

            for (int i = 1; i <= n; i++)
            {
                curr[0] = i;
                for (int j = 1; j <= m; j++)
                {
                    int cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    int v = Math.Min(prev[j] + 1, curr[j - 1] + 1);
                    curr[j] = Math.Min(v, prev[j - 1] + cost);
                }
                int[] tmp = prev;
                prev = curr;
                curr = tmp;
            }
            return prev[m];
        }
    }
}
