using System;
using System.Collections.Generic;

namespace PlayniteToolkit
{
    public sealed class WinConditionHit
    {
        public Guid PlayniteGameId { get; set; }
        public string ProviderKey { get; set; }
        public string ApiName { get; set; }
        public string DisplayName { get; set; }
        public string Description { get; set; }
        public string TagSource { get; set; }
        public string UnlockTimeUtc { get; set; }
        public bool IsProgressionFallback { get; set; }
        public Guid SyncedFromGameId { get; set; }
        public string SyncedFromGameName { get; set; }

        public WinConditionHit CloneWithSyncSource(Guid targetGameId, Guid sourceGameId, string sourceGameName)
        {
            return new WinConditionHit
            {
                PlayniteGameId = targetGameId,
                ProviderKey = ProviderKey,
                ApiName = ApiName,
                DisplayName = DisplayName,
                Description = Description,
                TagSource = TagSource,
                UnlockTimeUtc = UnlockTimeUtc,
                IsProgressionFallback = IsProgressionFallback,
                SyncedFromGameId = sourceGameId,
                SyncedFromGameName = sourceGameName
            };
        }
    }

    public sealed class WinConditionScanResult
    {
        public bool DatabaseFound { get; set; }
        public string DatabasePath { get; set; }
        public string ErrorMessage { get; set; }
        public int GamesWithWinConditionMetadata { get; set; }
        public int GamesWithProgressionFallbackCount { get; set; }
        public Dictionary<Guid, List<WinConditionHit>> UnlockedHitsByGame { get; set; }

        public WinConditionScanResult()
        {
            UnlockedHitsByGame = new Dictionary<Guid, List<WinConditionHit>>();
        }
    }

    public sealed class AutoMarkedRecord
    {
        public Guid GameId { get; set; }
        public string GameName { get; set; }
        public Guid PreviousStatusId { get; set; }
        public string PreviousStatusName { get; set; }
        public Guid AppliedStatusId { get; set; }
        public string AppliedStatusName { get; set; }
        public string TriggerAchievementName { get; set; }
        public string TriggerDescription { get; set; }
        public string ProviderKey { get; set; }
        public string TagSource { get; set; }
        public Guid SyncedFromGameId { get; set; }
        public string SyncedFromGameName { get; set; }
        public DateTime MarkedUtc { get; set; }
    }

    public sealed class AutoBeatenState
    {
        public bool AutoApplyEnabled { get; set; }
        public bool AllowProgressionFallback { get; set; }
        public bool SyncAcrossDuplicateHiderGroups { get; set; }
        public bool CustomGroupOrderEnabled { get; set; }
        public List<Guid> CompletionStatusOrder { get; set; }
        public Guid TargetBeatenStatusId { get; set; }
        public List<Guid> ExcludedGameIds { get; set; }
        public Dictionary<string, AutoMarkedRecord> AutoMarkedRecords { get; set; }

        public AutoBeatenState()
        {
            AutoApplyEnabled = true;
            AllowProgressionFallback = true;
            SyncAcrossDuplicateHiderGroups = true;
            CustomGroupOrderEnabled = true;
            CompletionStatusOrder = new List<Guid>();
            TargetBeatenStatusId = Guid.Empty;
            ExcludedGameIds = new List<Guid>();
            AutoMarkedRecords = new Dictionary<string, AutoMarkedRecord>(StringComparer.OrdinalIgnoreCase);
        }

        public bool IsExcluded(Guid gameId)
        {
            return ExcludedGameIds != null && ExcludedGameIds.Contains(gameId);
        }

        public void SetExcluded(Guid gameId, bool excluded)
        {
            if (ExcludedGameIds == null)
            {
                ExcludedGameIds = new List<Guid>();
            }

            if (excluded)
            {
                if (!ExcludedGameIds.Contains(gameId))
                {
                    ExcludedGameIds.Add(gameId);
                }
            }
            else
            {
                ExcludedGameIds.Remove(gameId);
            }
        }

        public AutoMarkedRecord GetRecord(Guid gameId)
        {
            if (AutoMarkedRecords == null)
            {
                return null;
            }
            AutoMarkedRecord rec;
            return AutoMarkedRecords.TryGetValue(gameId.ToString(), out rec) ? rec : null;
        }

        public void PutRecord(AutoMarkedRecord record)
        {
            if (record == null)
            {
                return;
            }
            if (AutoMarkedRecords == null)
            {
                AutoMarkedRecords = new Dictionary<string, AutoMarkedRecord>(StringComparer.OrdinalIgnoreCase);
            }
            AutoMarkedRecords[record.GameId.ToString()] = record;
        }

        public bool RemoveRecord(Guid gameId)
        {
            if (AutoMarkedRecords == null)
            {
                return false;
            }
            return AutoMarkedRecords.Remove(gameId.ToString());
        }
    }

    public sealed class EvaluatedBeatenCandidate
    {
        public Guid GameId { get; set; }
        public string GameName { get; set; }
        public string CurrentStatusName { get; set; }
        public Guid CurrentStatusId { get; set; }
        public WinConditionHit PrimaryHit { get; set; }
        public string ActionState { get; set; }
        public bool CanApplyNow { get; set; }
        public bool IsExcluded { get; set; }
        public bool IsProtectedCompleted { get; set; }
        public bool IsAlreadyBeaten { get; set; }
    }

    public sealed class SyncRunSummary
    {
        public bool DatabaseFound { get; set; }
        public string ErrorMessage { get; set; }
        public int GamesWithWinConditionMetadata { get; set; }
        public int GamesWithProgressionFallbackCount { get; set; }
        public int TotalMatchedGames { get; set; }
        public int NewlyMarkedCount { get; set; }
        public int SkippedCompletedCount { get; set; }
        public int SkippedAlreadyBeatenCount { get; set; }
        public int SkippedExcludedCount { get; set; }
        public int PendingManualCount { get; set; }
        public List<EvaluatedBeatenCandidate> Candidates { get; set; }

        public SyncRunSummary()
        {
            Candidates = new List<EvaluatedBeatenCandidate>();
        }
    }
}
