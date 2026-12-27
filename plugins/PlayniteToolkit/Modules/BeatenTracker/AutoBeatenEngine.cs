using System;
using System.Collections.Generic;
using System.Linq;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public sealed class AutoBeatenEngine
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly IPlayniteAPI _api;
        private readonly BeatenStateStore _store;
        private readonly DuplicateHiderReader _dhReader;
        private readonly object _runLock = new object();
        private readonly object _cacheLock = new object();
        private Dictionary<Guid, WinConditionHit> _latestHits = new Dictionary<Guid, WinConditionHit>();

        public event EventHandler HitsUpdated;

        public AutoBeatenEngine(IPlayniteAPI api, BeatenStateStore store)
        {
            _api = api;
            _store = store;
            _dhReader = new DuplicateHiderReader(api);
        }

        public WinConditionHit GetHitForGame(Guid gameId)
        {
            if (gameId == Guid.Empty)
            {
                return null;
            }

            AutoBeatenState state = _store != null ? _store.GetState() : null;
            if (state != null && state.IsExcluded(gameId))
            {
                return null;
            }

            lock (_cacheLock)
            {
                WinConditionHit hit;
                return _latestHits.TryGetValue(gameId, out hit) ? hit : null;
            }
        }

        public WinConditionHit GetDirectHitForGame(Guid gameId)
        {
            WinConditionHit hit = GetHitForGame(gameId);
            if (hit == null)
            {
                return null;
            }
            if (hit.SyncedFromGameId != Guid.Empty || !string.IsNullOrEmpty(hit.SyncedFromGameName))
            {
                return null;
            }
            return hit;
        }

        public int RevertSyncedSiblingRecords()
        {
            lock (_runLock)
            {
                if (_api == null || _api.Database == null || _store == null)
                {
                    return 0;
                }

                AutoBeatenState state = _store.GetState();
                if (state == null || state.AutoMarkedRecords == null || state.AutoMarkedRecords.Count == 0)
                {
                    return 0;
                }

                var syncedKeys = new List<string>();
                foreach (KeyValuePair<string, AutoMarkedRecord> kv in state.AutoMarkedRecords)
                {
                    AutoMarkedRecord rec = kv.Value;
                    if (rec != null && (rec.SyncedFromGameId != Guid.Empty || !string.IsNullOrEmpty(rec.SyncedFromGameName)))
                    {
                        syncedKeys.Add(kv.Key);
                    }
                }

                if (syncedKeys.Count == 0)
                {
                    return 0;
                }

                var toUpdate = new List<Game>();
                for (int i = 0; i < syncedKeys.Count; i++)
                {
                    AutoMarkedRecord rec;
                    if (!state.AutoMarkedRecords.TryGetValue(syncedKeys[i], out rec) || rec == null)
                    {
                        continue;
                    }

                    Game game = _api.Database.Games.Get(rec.GameId);
                    if (game != null)
                    {
                        CompletionStatus curStatus = game.CompletionStatusId != Guid.Empty
                            ? _api.Database.CompletionStatuses.Get(game.CompletionStatusId)
                            : null;
                        if (!IsProtectedCompletedStatus(curStatus) && game.CompletionStatusId == rec.AppliedStatusId)
                        {
                            Guid restoreId = rec.PreviousStatusId;
                            if (restoreId != Guid.Empty && _api.Database.CompletionStatuses.Get(restoreId) == null)
                            {
                                restoreId = _api.ApplicationSettings != null && _api.ApplicationSettings.CompletionStatus != null
                                    ? _api.ApplicationSettings.CompletionStatus.PlayedStatus
                                    : Guid.Empty;
                            }
                            game.CompletionStatusId = restoreId;
                            toUpdate.Add(game);
                        }
                    }

                    state.AutoMarkedRecords.Remove(syncedKeys[i]);
                }

                if (toUpdate.Count > 0)
                {
                    using (_api.Database.BufferedUpdate())
                    {
                        for (int i = 0; i < toUpdate.Count; i++)
                        {
                            _api.Database.Games.Update(toUpdate[i]);
                        }
                    }
                    Logger.Info("[PlayniteToolkit:AutoBeaten] Reverted " + toUpdate.Count + " cross-platform synced sibling record(s) back to their per-platform status.");
                }

                _store.Save();
                RaiseHitsUpdated();
                return toUpdate.Count;
            }
        }

        internal void SetCachedHitsForTesting(Dictionary<Guid, WinConditionHit> hits)
        {
            lock (_cacheLock)
            {
                _latestHits = hits != null
                    ? new Dictionary<Guid, WinConditionHit>(hits)
                    : new Dictionary<Guid, WinConditionHit>();
            }
            RaiseHitsUpdated();
        }

        public void NotifyVisualChanged()
        {
            RaiseHitsUpdated();
        }

        private void RaiseHitsUpdated()
        {
            EventHandler handler = HitsUpdated;
            if (handler != null)
            {
                try { handler(this, EventArgs.Empty); } catch { }
            }
        }

        public CompletionStatus ResolveTargetBeatenStatus()
        {
            if (_api == null || _api.Database == null || _api.Database.CompletionStatuses == null)
            {
                return null;
            }

            AutoBeatenState state = _store.GetState();
            if (state.TargetBeatenStatusId != Guid.Empty)
            {
                CompletionStatus explicitStatus = _api.Database.CompletionStatuses.Get(state.TargetBeatenStatusId);
                if (explicitStatus != null)
                {
                    return explicitStatus;
                }
            }

            string[] exactMatches = new string[] { "Beaten", "已通关", "已通關", "通关", "通關" };
            foreach (string targetName in exactMatches)
            {
                foreach (CompletionStatus cs in _api.Database.CompletionStatuses)
                {
                    if (cs != null && string.Equals((cs.Name ?? string.Empty).Trim(), targetName, StringComparison.OrdinalIgnoreCase))
                    {
                        return cs;
                    }
                }
            }

            foreach (CompletionStatus cs in _api.Database.CompletionStatuses)
            {
                if (cs == null || string.IsNullOrEmpty(cs.Name))
                {
                    continue;
                }
                string n = cs.Name.Trim().ToLowerInvariant();
                if (n.Contains("beaten") || n.Contains("通关") || n.Contains("通關"))
                {
                    return cs;
                }
            }

            return null;
        }

        public static bool IsProtectedCompletedStatus(CompletionStatus status)
        {
            if (status == null || string.IsNullOrWhiteSpace(status.Name))
            {
                return false;
            }

            string n = status.Name.Trim().ToLowerInvariant();
            return n == "completed" ||
                   n == "已完成" ||
                   n == "完美" ||
                   n == "全成就" ||
                   n == "白金" ||
                   n == "100%" ||
                   n.Contains("completed") ||
                   n.Contains("已完成");
        }

        public SyncRunSummary EvaluateAndSync(bool allowAutoApply, string overrideDbPath, string overridePlayniteDir)
        {
            lock (_runLock)
            {
                var summary = new SyncRunSummary();
                if (_api == null || _api.Database == null || _api.Database.Games == null)
                {
                    summary.ErrorMessage = "Playnite database is unavailable.";
                    return summary;
                }

                string dbPath = !string.IsNullOrEmpty(overrideDbPath)
                    ? overrideDbPath
                    : SqliteWinConditionReader.ResolveAchievementCachePath(_api.Paths.ExtensionsDataPath);

                AutoBeatenState state = _store.GetState();
                WinConditionScanResult scan = SqliteWinConditionReader.ScanDatabase(dbPath, overridePlayniteDir, state.AllowProgressionFallback);
                summary.DatabaseFound = scan.DatabaseFound;
                summary.ErrorMessage = scan.ErrorMessage;
                summary.GamesWithWinConditionMetadata = scan.GamesWithWinConditionMetadata;
                summary.GamesWithProgressionFallbackCount = scan.GamesWithProgressionFallbackCount;

                if (!scan.DatabaseFound || !string.IsNullOrEmpty(scan.ErrorMessage))
                {
                    return summary;
                }

                if (!state.SyncAcrossDuplicateHiderGroups)
                {
                    RevertSyncedSiblingRecords();
                }

                CompletionStatus beatenStatus = ResolveTargetBeatenStatus();
                if (beatenStatus == null)
                {
                    summary.ErrorMessage = "Could not find a 'Beaten' / '已通关' completion status in Playnite.";
                    return summary;
                }

                // Expand hits across DuplicateHider merged groups if enabled
                Dictionary<Guid, WinConditionHit> effectiveHits = BuildEffectiveHits(scan.UnlockedHitsByGame, state.SyncAcrossDuplicateHiderGroups);
                lock (_cacheLock)
                {
                    _latestHits = new Dictionary<Guid, WinConditionHit>(effectiveHits);
                }
                summary.TotalMatchedGames = effectiveHits.Count;

                var toUpdate = new List<Game>();
                var pendingRecords = new List<AutoMarkedRecord>();

                foreach (KeyValuePair<Guid, WinConditionHit> kv in effectiveHits)
                {
                    Guid gameId = kv.Key;
                    WinConditionHit hit = kv.Value;
                    Game game = _api.Database.Games.Get(gameId);
                    if (game == null)
                    {
                        continue;
                    }

                    CompletionStatus curStatus = game.CompletionStatusId != Guid.Empty
                        ? _api.Database.CompletionStatuses.Get(game.CompletionStatusId)
                        : null;
                    string curName = curStatus != null ? (curStatus.Name ?? string.Empty) : Loc.Get("LOCPlayniteToolkit_Beaten_StatusNotSet", "(None)");

                    bool excluded = state.IsExcluded(gameId);
                    bool isCompleted = IsProtectedCompletedStatus(curStatus);
                    bool isAlreadyBeaten = game.CompletionStatusId == beatenStatus.Id;

                    var cand = new EvaluatedBeatenCandidate
                    {
                        GameId = gameId,
                        GameName = game.Name ?? gameId.ToString(),
                        CurrentStatusId = game.CompletionStatusId,
                        CurrentStatusName = curName,
                        PrimaryHit = hit,
                        IsExcluded = excluded,
                        IsProtectedCompleted = isCompleted,
                        IsAlreadyBeaten = isAlreadyBeaten
                    };

                    if (excluded)
                    {
                        cand.ActionState = Loc.Get("LOCPlayniteToolkit_Beaten_StateExcluded", "Excluded");
                        cand.CanApplyNow = false;
                        summary.SkippedExcludedCount++;
                    }
                    else if (isCompleted)
                    {
                        cand.ActionState = Loc.Get("LOCPlayniteToolkit_Beaten_StateProtectedCompleted", "Completed (protected)");
                        cand.CanApplyNow = false;
                        summary.SkippedCompletedCount++;
                    }
                    else if (isAlreadyBeaten)
                    {
                        cand.ActionState = Loc.Get("LOCPlayniteToolkit_Beaten_StateAlreadyBeaten", "Already Beaten");
                        cand.CanApplyNow = false;
                        summary.SkippedAlreadyBeatenCount++;
                    }
                    else if (allowAutoApply && state.AutoApplyEnabled)
                    {
                        var record = new AutoMarkedRecord
                        {
                            GameId = game.Id,
                            GameName = game.Name ?? game.Id.ToString(),
                            PreviousStatusId = game.CompletionStatusId,
                            PreviousStatusName = curName,
                            AppliedStatusId = beatenStatus.Id,
                            AppliedStatusName = beatenStatus.Name ?? "Beaten",
                            TriggerAchievementName = hit.DisplayName ?? hit.ApiName,
                            TriggerDescription = hit.Description ?? string.Empty,
                            ProviderKey = hit.ProviderKey ?? string.Empty,
                            TagSource = hit.TagSource ?? string.Empty,
                            SyncedFromGameId = hit.SyncedFromGameId,
                            SyncedFromGameName = hit.SyncedFromGameName ?? string.Empty,
                            MarkedUtc = DateTime.UtcNow
                        };

                        game.CompletionStatusId = beatenStatus.Id;
                        toUpdate.Add(game);
                        pendingRecords.Add(record);

                        cand.CurrentStatusId = beatenStatus.Id;
                        cand.CurrentStatusName = beatenStatus.Name ?? "Beaten";
                        cand.IsAlreadyBeaten = true;
                        cand.ActionState = Loc.Get("LOCPlayniteToolkit_Beaten_StateMarkedNow", "Marked just now");
                        cand.CanApplyNow = false;
                        summary.NewlyMarkedCount++;
                    }
                    else
                    {
                        cand.ActionState = Loc.Get("LOCPlayniteToolkit_Beaten_StateCanApply", "Ready to mark");
                        cand.CanApplyNow = true;
                        summary.PendingManualCount++;
                    }

                    summary.Candidates.Add(cand);
                }

                if (toUpdate.Count > 0)
                {
                    using (_api.Database.BufferedUpdate())
                    {
                        for (int i = 0; i < toUpdate.Count; i++)
                        {
                            _api.Database.Games.Update(toUpdate[i]);
                        }
                    }

                    for (int i = 0; i < pendingRecords.Count; i++)
                    {
                        state.PutRecord(pendingRecords[i]);
                    }
                    _store.Save();
                    Logger.Info("[AutoBeatenTracker] Automatically marked " + toUpdate.Count + " game(s) as '" + beatenStatus.Name + "' via WinCondition tags.");
                }

                summary.Candidates.Sort(delegate(EvaluatedBeatenCandidate a, EvaluatedBeatenCandidate b)
                {
                    return string.Compare(a.GameName, b.GameName, StringComparison.CurrentCultureIgnoreCase);
                });

                RaiseHitsUpdated();
                return summary;
            }
        }

        public bool ManualApplyGame(Guid gameId, WinConditionHit hit)
        {
            lock (_runLock)
            {
                if (_api == null || _api.Database == null)
                {
                    return false;
                }
                Game game = _api.Database.Games.Get(gameId);
                CompletionStatus beatenStatus = ResolveTargetBeatenStatus();
                if (game == null || beatenStatus == null)
                {
                    return false;
                }

                CompletionStatus curStatus = game.CompletionStatusId != Guid.Empty
                    ? _api.Database.CompletionStatuses.Get(game.CompletionStatusId)
                    : null;
                if (IsProtectedCompletedStatus(curStatus) || game.CompletionStatusId == beatenStatus.Id)
                {
                    return false;
                }

                AutoBeatenState state = _store.GetState();
                state.SetExcluded(gameId, false);
                var record = new AutoMarkedRecord
                {
                    GameId = game.Id,
                    GameName = game.Name ?? game.Id.ToString(),
                    PreviousStatusId = game.CompletionStatusId,
                    PreviousStatusName = curStatus != null ? (curStatus.Name ?? string.Empty) : Loc.Get("LOCPlayniteToolkit_Beaten_StatusNotSet", "(None)"),
                    AppliedStatusId = beatenStatus.Id,
                    AppliedStatusName = beatenStatus.Name ?? "Beaten",
                    TriggerAchievementName = hit != null ? (hit.DisplayName ?? hit.ApiName) : "WinCondition",
                    TriggerDescription = hit != null ? (hit.Description ?? string.Empty) : string.Empty,
                    ProviderKey = hit != null ? (hit.ProviderKey ?? string.Empty) : string.Empty,
                    TagSource = hit != null ? (hit.TagSource ?? string.Empty) : string.Empty,
                    SyncedFromGameId = hit != null ? hit.SyncedFromGameId : Guid.Empty,
                    SyncedFromGameName = hit != null ? (hit.SyncedFromGameName ?? string.Empty) : string.Empty,
                    MarkedUtc = DateTime.UtcNow
                };

                game.CompletionStatusId = beatenStatus.Id;
                _api.Database.Games.Update(game);
                state.PutRecord(record);
                _store.Save();
                return true;
            }
        }

        public bool UndoAndExclude(Guid gameId, bool alsoExclude)
        {
            lock (_runLock)
            {
                if (_api == null || _api.Database == null)
                {
                    return false;
                }

                AutoBeatenState state = _store.GetState();
                AutoMarkedRecord record = state.GetRecord(gameId);
                Game game = _api.Database.Games.Get(gameId);

                if (game != null && record != null)
                {
                    CompletionStatus curStatus = game.CompletionStatusId != Guid.Empty
                        ? _api.Database.CompletionStatuses.Get(game.CompletionStatusId)
                        : null;

                    // Only restore if game is still at the status we applied (never downgrade if user later reached Completed!)
                    if (!IsProtectedCompletedStatus(curStatus) && game.CompletionStatusId == record.AppliedStatusId)
                    {
                        Guid restoreId = record.PreviousStatusId;
                        if (restoreId != Guid.Empty && _api.Database.CompletionStatuses.Get(restoreId) == null)
                        {
                            restoreId = _api.ApplicationSettings != null && _api.ApplicationSettings.CompletionStatus != null
                                ? _api.ApplicationSettings.CompletionStatus.PlayedStatus
                                : Guid.Empty;
                        }
                        game.CompletionStatusId = restoreId;
                        _api.Database.Games.Update(game);
                    }
                }

                state.RemoveRecord(gameId);
                if (alsoExclude)
                {
                    state.SetExcluded(gameId, true);
                }
                _store.Save();
                RaiseHitsUpdated();
                return true;
            }
        }

        public void UnexcludeGame(Guid gameId)
        {
            lock (_runLock)
            {
                AutoBeatenState state = _store.GetState();
                state.SetExcluded(gameId, false);
                _store.Save();
                RaiseHitsUpdated();
            }
        }

        private Dictionary<Guid, WinConditionHit> BuildEffectiveHits(
            Dictionary<Guid, List<WinConditionHit>> directHits,
            bool syncAcrossGroups)
        {
            var effective = new Dictionary<Guid, WinConditionHit>();
            if (directHits == null)
            {
                return effective;
            }

            foreach (KeyValuePair<Guid, List<WinConditionHit>> kv in directHits)
            {
                if (kv.Value != null && kv.Value.Count > 0)
                {
                    effective[kv.Key] = PickBestHit(kv.Value);
                }
            }

            if (!syncAcrossGroups || effective.Count == 0)
            {
                return effective;
            }

            Dictionary<Guid, List<Guid>> groups = _dhReader.GetMergedGroupSiblings();
            if (groups.Count == 0)
            {
                return effective;
            }

            var additions = new Dictionary<Guid, WinConditionHit>();
            foreach (KeyValuePair<Guid, WinConditionHit> kv in effective)
            {
                Guid sourceId = kv.Key;
                List<Guid> siblings;
                if (!groups.TryGetValue(sourceId, out siblings) || siblings == null)
                {
                    continue;
                }

                Game srcGame = _api.Database.Games.Get(sourceId);
                string srcName = srcGame != null ? (srcGame.Name ?? sourceId.ToString()) : sourceId.ToString();
                if (!string.IsNullOrEmpty(kv.Value.ProviderKey))
                {
                    srcName = srcName + " [" + kv.Value.ProviderKey + "]";
                }

                for (int i = 0; i < siblings.Count; i++)
                {
                    Guid siblingId = siblings[i];
                    if (siblingId == sourceId || effective.ContainsKey(siblingId) || additions.ContainsKey(siblingId))
                    {
                        continue;
                    }
                    additions[siblingId] = kv.Value.CloneWithSyncSource(siblingId, sourceId, srcName);
                }
            }

            foreach (KeyValuePair<Guid, WinConditionHit> add in additions)
            {
                effective[add.Key] = add.Value;
            }

            return effective;
        }

        private static WinConditionHit PickBestHit(List<WinConditionHit> hits)
        {
            WinConditionHit best = hits[0];
            for (int i = 1; i < hits.Count; i++)
            {
                if (string.Compare(hits[i].UnlockTimeUtc ?? string.Empty, best.UnlockTimeUtc ?? string.Empty, StringComparison.Ordinal) > 0)
                {
                    best = hits[i];
                }
            }
            return best;
        }
    }
}
