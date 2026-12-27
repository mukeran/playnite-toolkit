using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class PsPlusBadgeInfo
    {
        public bool IsDirectPsPlus { get; set; }
        public bool HasGroupPsPlus { get; set; }
        public string TooltipText { get; set; }
    }

    public sealed class PsPlusGroupService
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly Regex NormNameRx = new Regex(@"[^a-z0-9\u4e00-\u9fff]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        private readonly IPlayniteAPI _api;
        private readonly DuplicateHiderReader _dhReader;
        private readonly object _sync = new object();
        private Dictionary<Guid, PsPlusBadgeInfo> _cache = new Dictionary<Guid, PsPlusBadgeInfo>();

        public event EventHandler CacheUpdated;

        public PsPlusGroupService(IPlayniteAPI api)
        {
            _api = api;
            _dhReader = new DuplicateHiderReader(api);
        }

        public void RaiseUpdated()
        {
            EventHandler h = CacheUpdated;
            if (h != null)
            {
                try { h(this, EventArgs.Empty); } catch { }
            }
        }

        public void RebuildCache()
        {
            if (_api == null || _api.Database == null || _api.Database.Games == null)
            {
                return;
            }

            try
            {
                var allGames = new List<Game>();
                var byId = new Dictionary<Guid, Game>();
                var psPlusIds = new HashSet<Guid>();

                foreach (Game g in _api.Database.Games)
                {
                    if (g == null) continue;
                    allGames.Add(g);
                    byId[g.Id] = g;
                    if (IsDirectPsPlus(g))
                    {
                        psPlusIds.Add(g.Id);
                    }
                }

                var nextCache = new Dictionary<Guid, PsPlusBadgeInfo>();
                if (psPlusIds.Count == 0)
                {
                    lock (_sync) { _cache = nextCache; }
                    RaiseUpdated();
                    return;
                }

                // 1. Direct PS Plus games
                foreach (Guid id in psPlusIds)
                {
                    nextCache[id] = new PsPlusBadgeInfo
                    {
                        IsDirectPsPlus = true,
                        HasGroupPsPlus = true,
                        TooltipText = "PlayStation Plus"
                    };
                }

                // 2. Build merged sibling groups from DuplicateHider (both CustomGroups + exact normalized name auto-groups)
                Dictionary<Guid, List<Guid>> siblingMap = _dhReader.GetMergedGroupSiblings();

                // Also group by normalized name for DuplicateHider auto-merged groups (in case reader only returned custom groups or vice versa)
                var byNorm = new Dictionary<string, List<Guid>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < allGames.Count; i++)
                {
                    Game g = allGames[i];
                    if (string.IsNullOrWhiteSpace(g.Name)) continue;
                    string norm = NormNameRx.Replace(g.Name.ToLowerInvariant(), string.Empty).Trim();
                    if (string.IsNullOrEmpty(norm)) continue;
                    List<Guid> bucket;
                    if (!byNorm.TryGetValue(norm, out bucket))
                    {
                        bucket = new List<Guid>();
                        byNorm[norm] = bucket;
                    }
                    bucket.Add(g.Id);
                }

                foreach (Guid psId in psPlusIds)
                {
                    Game psGame;
                    if (!byId.TryGetValue(psId, out psGame)) continue;

                    var siblingIds = new HashSet<Guid>();
                    List<Guid> dhSibs;
                    if (siblingMap != null && siblingMap.TryGetValue(psId, out dhSibs) && dhSibs != null)
                    {
                        for (int i = 0; i < dhSibs.Count; i++) siblingIds.Add(dhSibs[i]);
                    }

                    if (!string.IsNullOrWhiteSpace(psGame.Name))
                    {
                        string norm = NormNameRx.Replace(psGame.Name.ToLowerInvariant(), string.Empty).Trim();
                        List<Guid> normSibs;
                        if (!string.IsNullOrEmpty(norm) && byNorm.TryGetValue(norm, out normSibs) && normSibs.Count >= 2)
                        {
                            for (int i = 0; i < normSibs.Count; i++) siblingIds.Add(normSibs[i]);
                        }
                    }

                    string psPlatLabel = GetShortPlatformLabel(psGame);
                    foreach (Guid sibId in siblingIds)
                    {
                        if (sibId == psId || psPlusIds.Contains(sibId)) continue;

                        PsPlusBadgeInfo existing;
                        if (!nextCache.TryGetValue(sibId, out existing))
                        {
                            nextCache[sibId] = new PsPlusBadgeInfo
                            {
                                IsDirectPsPlus = false,
                                HasGroupPsPlus = true,
                                TooltipText = Loc.Format("LOCPlayniteToolkit_PsPlus_GroupTooltip", "PlayStation Plus (group includes PS+ copy: {0})", psPlatLabel)
                            };
                        }
                        else if (!existing.IsDirectPsPlus &&
                                 existing.TooltipText != null &&
                                 existing.TooltipText.IndexOf(psPlatLabel, StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            char closer = existing.TooltipText.EndsWith("）", StringComparison.Ordinal) ? '）' : ')';
                            existing.TooltipText = existing.TooltipText.TrimEnd('）', ')') + " / " + psPlatLabel + closer;
                        }
                    }
                }

                lock (_sync)
                {
                    _cache = nextCache;
                }
                RaiseUpdated();
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:PsPlusGroup] Failed rebuilding PS Plus group cache.");
            }
        }

        public PsPlusBadgeInfo GetInfoForGame(Game game, bool includeGroupSiblings)
        {
            if (game == null)
            {
                return null;
            }

            if (IsDirectPsPlus(game))
            {
                return new PsPlusBadgeInfo
                {
                    IsDirectPsPlus = true,
                    HasGroupPsPlus = true,
                    TooltipText = "PlayStation Plus"
                };
            }

            if (!includeGroupSiblings)
            {
                return null;
            }

            lock (_sync)
            {
                PsPlusBadgeInfo info;
                return _cache.TryGetValue(game.Id, out info) ? info : null;
            }
        }

        internal void SetCacheForTesting(Dictionary<Guid, PsPlusBadgeInfo> testCache)
        {
            lock (_sync)
            {
                _cache = testCache != null
                    ? new Dictionary<Guid, PsPlusBadgeInfo>(testCache)
                    : new Dictionary<Guid, PsPlusBadgeInfo>();
            }
            RaiseUpdated();
        }

        public static bool IsDirectPsPlus(Game game)
        {
            if (game == null || game.Source == null || string.IsNullOrWhiteSpace(game.Source.Name))
            {
                return false;
            }
            return string.Equals(game.Source.Name.Trim(), "PlayStation Plus", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetShortPlatformLabel(Game game)
        {
            if (game != null && game.Platforms != null && game.Platforms.Count > 0 && game.Platforms[0] != null)
            {
                string p = game.Platforms[0].Name ?? string.Empty;
                if (p.IndexOf("PlayStation 5", StringComparison.OrdinalIgnoreCase) >= 0) return "PS5";
                if (p.IndexOf("PlayStation 4", StringComparison.OrdinalIgnoreCase) >= 0) return "PS4";
                if (p.IndexOf("PC", StringComparison.OrdinalIgnoreCase) >= 0) return "PS PC";
                if (!string.IsNullOrWhiteSpace(p)) return p;
            }
            return "PlayStation";
        }
    }
}
