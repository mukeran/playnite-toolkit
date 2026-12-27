using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    public class MultilingualSearchContext : SearchContext
    {
        private static readonly char[] TokenSeparators = new char[] { ' ', '\t', '\r', '\n', '\u3000' };
        private readonly PlayniteToolkitPlugin _plugin;

        public MultilingualSearchContext(PlayniteToolkitPlugin plugin)
        {
            _plugin = plugin;
            Description = Loc.Get("LOCPlayniteToolkit_Search_Description", "Search your library by English title, localized title, or custom aliases");
            Label = Loc.Get("LOCPlayniteToolkit_Search_Label", "Multilingual Search");
            Hint = Loc.Get("LOCPlayniteToolkit_Search_Hint", "Enter English title, localized title, or alias...");
            Delay = 50;
            UseAutoSearch = true;
            CacheAutoSearchResults = false;
        }

        private class CandidateText
        {
            public string Raw;
            public string Lower;
            public string Norm;
            public string Initials;
            public bool IsAlias;
        }

        private class ScoredMatch
        {
            public Game Game;
            public GameNameEntry Entry;
            public int Score;
            public List<string> MatchedAliases;
        }

        public override IEnumerable<SearchItem> GetSearchResults(GetSearchResultsArgs args)
        {
            var results = new List<SearchItem>();
            if (args == null || args.CancelToken.IsCancellationRequested)
            {
                return results;
            }

            if (_plugin == null || _plugin.PlayniteApi == null || _plugin.PlayniteApi.Database == null || _plugin.PlayniteApi.Database.Games == null)
            {
                return results;
            }

            if (_plugin.Settings != null && !_plugin.Settings.EnableMultilingualSearch)
            {
                return results;
            }

            GameSearchFilterSettings filter = args.GameFilterSettings;
            string rawTerm = args.SearchTerm != null ? args.SearchTerm.Trim() : string.Empty;
            string[] tokens = string.IsNullOrEmpty(rawTerm)
                ? new string[0]
                : rawTerm.Split(TokenSeparators, StringSplitOptions.RemoveEmptyEntries);

            var visibleGames = new List<Game>();
            foreach (Game game in _plugin.PlayniteApi.Database.Games)
            {
                if (args.CancelToken.IsCancellationRequested)
                {
                    return results;
                }
                if (game == null)
                {
                    continue;
                }
                if (filter != null)
                {
                    if (!filter.Hidden && game.Hidden)
                    {
                        continue;
                    }
                    if (!filter.Uninstalled && !game.IsInstalled)
                    {
                        continue;
                    }
                }
                visibleGames.Add(game);
            }

            if (tokens.Length == 0)
            {
                List<Game> topRecent = visibleGames
                    .OrderByDescending(g => g.LastActivity ?? DateTime.MinValue)
                    .ThenByDescending(g => g.Playtime)
                    .ThenBy(g => g.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                    .Take(25)
                    .ToList();

                for (int i = 0; i < topRecent.Count; i++)
                {
                    if (args.CancelToken.IsCancellationRequested)
                    {
                        break;
                    }
                    Game g = topRecent[i];
                    GameNameEntry entry = _plugin.Store.ResolveEntry(g);
                    results.Add(CreateSearchItem(g, entry, null));
                }
                return results;
            }

            string fullLower = rawTerm.ToLowerInvariant();
            string fullNorm = NameUtils.NormalizeName(rawTerm);
            string[] tokenLowers = new string[tokens.Length];
            string[] tokenNorms = new string[tokens.Length];
            bool[] tokenIsAsciiShort = new bool[tokens.Length];

            for (int i = 0; i < tokens.Length; i++)
            {
                tokenLowers[i] = tokens[i].ToLowerInvariant();
                tokenNorms[i] = NameUtils.NormalizeName(tokens[i]);
                tokenIsAsciiShort[i] = tokenNorms[i].Length >= 2 && NameUtils.IsPureAsciiAlphaNum(tokenNorms[i]);
            }

            var matches = new List<ScoredMatch>();

            for (int gIdx = 0; gIdx < visibleGames.Count; gIdx++)
            {
                if ((gIdx & 63) == 0 && args.CancelToken.IsCancellationRequested)
                {
                    return results;
                }

                Game game = visibleGames[gIdx];
                GameNameEntry entry = _plugin.Store.ResolveEntry(game);
                List<CandidateText> candidates = BuildCandidates(game, entry);
                if (candidates.Count == 0)
                {
                    continue;
                }

                bool allMatched = true;
                bool matchedViaAlias = false;
                bool matchedViaPrimary = false;
                bool matchedOnlyInitials = true;
                var matchedAliases = new List<string>();
                var seenAliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int t = 0; t < tokens.Length; t++)
                {
                    string tLower = tokenLowers[t];
                    string tNorm = tokenNorms[t];
                    bool canUseInitials = tokenIsAsciiShort[t];

                    bool tokenHit = false;
                    bool tokenHitNonInitial = false;
                    bool tokenHitPrimary = false;

                    for (int cIdx = 0; cIdx < candidates.Count; cIdx++)
                    {
                        CandidateText c = candidates[cIdx];
                        bool directHit = c.Lower.IndexOf(tLower, StringComparison.Ordinal) >= 0 ||
                                         (!string.IsNullOrEmpty(tNorm) && c.Norm.IndexOf(tNorm, StringComparison.Ordinal) >= 0);
                        bool initialHit = !directHit && canUseInitials &&
                                          !string.IsNullOrEmpty(c.Initials) &&
                                          c.Initials.StartsWith(tNorm, StringComparison.Ordinal);

                        if (directHit || initialHit)
                        {
                            tokenHit = true;
                            if (directHit)
                            {
                                tokenHitNonInitial = true;
                            }
                            if (c.IsAlias)
                            {
                                matchedViaAlias = true;
                                if (seenAliases.Add(c.Raw))
                                {
                                    matchedAliases.Add(c.Raw);
                                }
                            }
                            else
                            {
                                tokenHitPrimary = true;
                            }
                        }
                    }

                    if (!tokenHit)
                    {
                        allMatched = false;
                        break;
                    }

                    if (tokenHitNonInitial)
                    {
                        matchedOnlyInitials = false;
                    }
                    if (tokenHitPrimary)
                    {
                        matchedViaPrimary = true;
                    }
                }

                if (!allMatched)
                {
                    continue;
                }

                int score = ComputeMatchScore(candidates, fullLower, fullNorm, tokenLowers, tokenNorms, matchedOnlyInitials, matchedViaPrimary);

                var scored = new ScoredMatch();
                scored.Game = game;
                scored.Entry = entry;
                scored.Score = score;
                scored.MatchedAliases = (matchedViaAlias && matchedAliases.Count > 0) ? matchedAliases : null;
                matches.Add(scored);
            }

            List<ScoredMatch> topMatches = matches
                .OrderByDescending(m => m.Score)
                .ThenByDescending(m => m.Game.Playtime)
                .ThenByDescending(m => m.Game.LastActivity ?? DateTime.MinValue)
                .ThenBy(m => m.Game.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .Take(50)
                .ToList();

            for (int i = 0; i < topMatches.Count; i++)
            {
                if (args.CancelToken.IsCancellationRequested)
                {
                    break;
                }
                ScoredMatch m = topMatches[i];
                results.Add(CreateSearchItem(m.Game, m.Entry, m.MatchedAliases));
            }

            return results;
        }

        private static List<CandidateText> BuildCandidates(Game game, GameNameEntry entry)
        {
            var list = new List<CandidateText>(6);
            AddCandidate(list, game.Name, false);

            if (entry != null)
            {
                AddCandidate(list, entry.ZhName, false);
                AddCandidate(list, entry.EnName, false);
                if (entry.LocalizedNames != null)
                {
                    foreach (KeyValuePair<string, string> kv in entry.LocalizedNames)
                    {
                        AddCandidate(list, kv.Value, false);
                    }
                }
                if (entry.Aliases != null)
                {
                    for (int i = 0; i < entry.Aliases.Count; i++)
                    {
                        AddCandidate(list, entry.Aliases[i], true);
                    }
                }
            }

            return list;
        }

        private static void AddCandidate(List<CandidateText> list, string raw, bool isAlias)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return;
            }
            string trimmed = raw.Trim();
            var c = new CandidateText();
            c.Raw = trimmed;
            c.Lower = trimmed.ToLowerInvariant();
            c.Norm = NameUtils.NormalizeName(trimmed);
            c.Initials = NameUtils.GetAsciiInitials(trimmed);
            c.IsAlias = isAlias;
            list.Add(c);
        }

        private static int ComputeMatchScore(
            List<CandidateText> candidates,
            string fullLower,
            string fullNorm,
            string[] tokenLowers,
            string[] tokenNorms,
            bool matchedOnlyInitials,
            bool matchedViaPrimary)
        {
            int best = matchedOnlyInitials ? 150 : 250;

            for (int i = 0; i < candidates.Count; i++)
            {
                CandidateText c = candidates[i];
                int tier = 0;

                if (c.Lower == fullLower || (!string.IsNullOrEmpty(fullNorm) && c.Norm == fullNorm))
                {
                    tier = 1000;
                }
                else if (c.Lower.StartsWith(fullLower, StringComparison.Ordinal) ||
                         (!string.IsNullOrEmpty(fullNorm) && c.Norm.StartsWith(fullNorm, StringComparison.Ordinal)))
                {
                    tier = 800;
                }
                else if (!string.IsNullOrEmpty(fullNorm) && !string.IsNullOrEmpty(c.Initials) && c.Initials == fullNorm)
                {
                    tier = 650;
                }
                else if (c.Lower.IndexOf(fullLower, StringComparison.Ordinal) >= 0 ||
                         (!string.IsNullOrEmpty(fullNorm) && c.Norm.IndexOf(fullNorm, StringComparison.Ordinal) >= 0))
                {
                    tier = 450;
                }
                else if (tokenLowers.Length > 0 &&
                         (c.Lower.StartsWith(tokenLowers[0], StringComparison.Ordinal) ||
                          (!string.IsNullOrEmpty(tokenNorms[0]) && c.Norm.StartsWith(tokenNorms[0], StringComparison.Ordinal))))
                {
                    tier = 380;
                }

                if (tier > 0 && !c.IsAlias && tier < 1000)
                {
                    tier += 20;
                }

                if (tier > best)
                {
                    best = tier;
                }
            }

            if (matchedViaPrimary && best < 400)
            {
                best += 15;
            }

            return best;
        }

        private SearchItem CreateSearchItem(Game game, GameNameEntry entry, List<string> matchedAliases)
        {
            Guid gameId = game.Id;
            string activeLang = (_plugin != null && _plugin.Store != null) ? _plugin.Store.ActiveLanguage : "en_US";
            string primaryName = NameUtils.GetPrimaryDisplayName(game.Name, entry);
            string subtitleName = NameUtils.GetSubtitleDisplayName(game.Name, entry, activeLang);
            string displayName = !string.IsNullOrEmpty(subtitleName)
                ? (primaryName + "  \u00b7  " + subtitleName)
                : primaryName;

            var descParts = new List<string>(4);
            if (game.Source != null && !string.IsNullOrEmpty(game.Source.Name))
            {
                descParts.Add(game.Source.Name);
            }

            if (game.Platforms != null && game.Platforms.Count > 0)
            {
                var platformNames = new List<string>(2);
                for (int i = 0; i < game.Platforms.Count && platformNames.Count < 2; i++)
                {
                    if (game.Platforms[i] != null && !string.IsNullOrEmpty(game.Platforms[i].Name))
                    {
                        platformNames.Add(game.Platforms[i].Name);
                    }
                }
                if (platformNames.Count > 0)
                {
                    descParts.Add(string.Join("/", platformNames.ToArray()));
                }
            }

            if (game.Playtime > 0)
            {
                double hours = game.Playtime / 3600.0;
                if (hours >= 0.1)
                {
                    descParts.Add(string.Format(CultureInfo.InvariantCulture, "{0:0.0}h", hours));
                }
                else
                {
                    int mins = Math.Max(1, (int)(game.Playtime / 60));
                    descParts.Add(string.Format(CultureInfo.InvariantCulture, "{0}m", mins));
                }
            }

            if (matchedAliases != null && matchedAliases.Count > 0)
            {
                descParts.Add(Loc.Format("LOCPlayniteToolkit_Search_AliasPrefix", "Alias: {0}", string.Join(", ", matchedAliases.ToArray())));
            }

            string description = string.Join(" \u00b7 ", descParts.ToArray());

            var primaryAction = new SearchItemAction(Loc.Get("LOCPlayniteToolkit_Search_ActionView", "View Game"), () =>
            {
                _plugin.PlayniteApi.MainView.SelectGame(gameId);
            });
            primaryAction.CloseSearch = true;

            var secondaryAction = new SearchItemAction(Loc.Get("LOCPlayniteToolkit_Search_ActionPlay", "Play Game"), () =>
            {
                _plugin.PlayniteApi.StartGame(gameId);
            });
            secondaryAction.CloseSearch = true;

            var item = new SearchItem(displayName, primaryAction);
            item.Description = description;
            item.SecondaryAction = secondaryAction;

            if (!string.IsNullOrEmpty(game.Icon))
            {
                try
                {
                    string fullPath = _plugin.PlayniteApi.Database.GetFullFilePath(game.Icon);
                    if (!string.IsNullOrEmpty(fullPath))
                    {
                        if (fullPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                            fullPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
                            File.Exists(fullPath))
                        {
                            item.Icon = fullPath;
                        }
                    }
                }
                catch
                {
                    // Ignore invalid icon paths
                }
            }

            return item;
        }
    }
}
