using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Playnite;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class DemoCleanupResult
    {
        public int MatchedCount { get; set; }
        public int RemovedCount { get; set; }
        public int AddedExclusionsCount { get; set; }
        public List<string> RemovedDescriptions { get; set; }

        public DemoCleanupResult()
        {
            RemovedDescriptions = new List<string>();
        }
    }

    public static class DemoExclusionEngine
    {
        private static readonly ILogger Logger = LogManager.GetLogger();

        // Strict word-boundary patterns for Demo / Trial / Beta / Bonus / Companion / non-game creative tools.
        // Carefully avoids false positives on real full games like "Demon's Souls", "The Outlast Trials", "Unreal Tournament", "Betrayal".
        private static readonly Regex TitleDemoBonusRx = new Regex(
            @"(?:(?<![A-Za-z0-9])(?:demo|playable\s+teaser|playtest|beta|open\s+beta|closed\s+beta|network\s+test|technical\s+test|public\s+test\s+server|test\s+server|dedicated\s+server|free\s+trial|game\s+trial|time\s+trial|prologue\s+demo|digital\s+deluxe\s+content|deluxe\s+edition\s+content|bonus\s+content|digital\s+art\s*book|original\s+soundtrack|mini\s+soundtrack|companion\s+app|twinmotion|unreal\s+engine|reality\s*capture)(?![A-Za-z0-9]))|(?:体验版|试玩版|免费体验|数字豪华版内容|数字画集|原声带)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Matches CamelCase/digit-joined Beta suffixes such as "KillingFloor2Beta" without matching words like "Betrayal" or "Alphabet".
        private static readonly Regex TitleCamelBetaRx = new Regex(
            @"(?<=[a-z0-9])Beta(?![A-Za-z])",
            RegexOptions.Compiled);

        private static readonly Regex GameIdDemoRx = new Regex(
            @"(?:FinalDemo_|Demo_|_Demo$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        public static bool IsDemoOrBonusContent(Game game, out string matchedReason)
        {
            return IsDemoOrBonusContent(game, null, out matchedReason);
        }

        public static bool IsDemoOrBonusContent(Game game, CopyDiffService copyDiffService, out string matchedReason)
        {
            matchedReason = null;
            if (game == null)
            {
                return false;
            }

            if (IsDemoOrBonusContent(game.Name, game.GameId, out matchedReason))
            {
                return true;
            }

            if (copyDiffService != null && copyDiffService.TryGetCachedDemoReason(game, out matchedReason))
            {
                return true;
            }

            return false;
        }

        public static bool IsDemoOrBonusContent(string name, string gameId, out string matchedReason)
        {
            matchedReason = null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                Match m = TitleDemoBonusRx.Match(name);
                if (m.Success)
                {
                    matchedReason = Loc.Format("LOCPlayniteToolkit_Demo_ReasonTitle", "Title match: {0}", m.Value.Trim());
                    return true;
                }
                Match cb = TitleCamelBetaRx.Match(name);
                if (cb.Success)
                {
                    matchedReason = Loc.Format("LOCPlayniteToolkit_Demo_ReasonTitle", "Title match: {0}", cb.Value.Trim());
                    return true;
                }
            }

            if (!string.IsNullOrWhiteSpace(gameId))
            {
                Match gm = GameIdDemoRx.Match(gameId);
                if (gm.Success)
                {
                    matchedReason = Loc.Format("LOCPlayniteToolkit_Demo_ReasonGameId", "GameId match: {0}", gm.Value.Trim());
                    return true;
                }
            }

            return false;
        }

        public static DemoCleanupResult ScanAndExclude(IPlayniteAPI api, bool dryRun)
        {
            return ScanAndExclude(api, null, dryRun);
        }

        public static DemoCleanupResult ScanAndExclude(IPlayniteAPI api, CopyDiffService copyDiffService, bool dryRun)
        {
            var result = new DemoCleanupResult();
            if (api == null || api.Database == null || api.Database.Games == null)
            {
                return result;
            }

            var targets = new List<Game>();
            var reasons = new Dictionary<Guid, string>();

            foreach (Game g in api.Database.Games)
            {
                if (g == null)
                {
                    continue;
                }
                string reason;
                if (IsDemoOrBonusContent(g, copyDiffService, out reason))
                {
                    targets.Add(g);
                    reasons[g.Id] = reason;
                }
            }

            result.MatchedCount = targets.Count;
            if (targets.Count == 0)
            {
                return result;
            }

            if (dryRun)
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Game g = targets[i];
                    result.RemovedDescriptions.Add((g.Name ?? g.Id.ToString()) + " [" + reasons[g.Id] + "]");
                }
                return result;
            }

            // Build existing exclusion lookup (LibraryId|GameId) to keep ImportExclusions idempotent
            var existingExclusions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (api.Database.ImportExclusions != null)
            {
                foreach (ImportExclusionItem ex in api.Database.ImportExclusions)
                {
                    if (ex != null && !string.IsNullOrEmpty(ex.GameId))
                    {
                        existingExclusions.Add(MakeExclusionKey(ex.LibraryId, ex.GameId));
                    }
                }
            }

            using (api.Database.BufferedUpdate())
            {
                for (int i = 0; i < targets.Count; i++)
                {
                    Game g = targets[i];
                    try
                    {
                        if (api.Database.ImportExclusions != null &&
                            g.PluginId != Guid.Empty &&
                            !string.IsNullOrWhiteSpace(g.GameId))
                        {
                            string key = MakeExclusionKey(g.PluginId, g.GameId);
                            if (existingExclusions.Add(key))
                            {
                                string libName = ResolveLibraryName(g);
                                var excl = new ImportExclusionItem(g.GameId, g.Name ?? g.GameId, g.PluginId, libName);
                                api.Database.ImportExclusions.Add(excl);
                                result.AddedExclusionsCount++;
                            }
                        }

                        api.Database.Games.Remove(g);
                        result.RemovedCount++;
                        string desc = (g.Name ?? g.Id.ToString()) + " (" + (g.GameId ?? "-") + ", " + reasons[g.Id] + ")";
                        result.RemovedDescriptions.Add(desc);
                        Logger.Info("[PlayniteToolkit:DemoCleaner] Removed & excluded: " + desc);
                    }
                    catch (Exception ex)
                    {
                        Logger.Warn(ex, "[PlayniteToolkit:DemoCleaner] Failed removing/excluding " + (g.Name ?? g.Id.ToString()));
                    }
                }
            }

            return result;
        }

        private static string MakeExclusionKey(Guid libraryId, string gameId)
        {
            return libraryId.ToString("N") + "|" + (gameId ?? string.Empty).Trim().ToLowerInvariant();
        }

        private static string ResolveLibraryName(Game g)
        {
            if (g != null && g.Source != null && !string.IsNullOrWhiteSpace(g.Source.Name))
            {
                return g.Source.Name;
            }
            if (g == null)
            {
                return string.Empty;
            }
            string pid = g.PluginId.ToString().ToLowerInvariant();
            if (pid == "cb91dfc9-b977-43bf-8e70-55f46e410fab") return "Steam";
            if (pid == "e4ac81cb-1b1a-4ec9-8639-9a9633989a71") return "PlayStation";
            if (pid == "7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287") return "Xbox";
            if (pid == "00000002-dbd1-46c6-b5d0-b1ba559d10e4") return "Epic";
            if (pid == "aebe8b7c-6dc3-4a66-af31-e7375c6b5e9e") return "GOG";
            return string.Empty;
        }
    }
}
