using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace PlayniteToolkit
{
    public static class SqliteWinConditionReader
    {
        public const string PlayniteAchievementsExtId = "e6aad2c9-6e06-4d8d-ac55-ac3b252b5f7b";
        private const int SQLITE_OPEN_READONLY = 1;
        private const int SQLITE_OK = 0;
        private const int SQLITE_ROW = 100;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr LoadLibrary(string lpFileName);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_open_v2(byte[] filename, out IntPtr db, int flags, IntPtr zVfs);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_close(IntPtr db);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_busy_timeout(IntPtr db, int ms);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_prepare_v2(IntPtr db, byte[] zSql, int nByte, out IntPtr stmt, IntPtr pzTail);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_step(IntPtr stmt);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_finalize(IntPtr stmt);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern IntPtr sqlite3_column_text(IntPtr stmt, int iCol);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_bytes(IntPtr stmt, int iCol);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_type(IntPtr stmt, int iCol);

        [DllImport("sqlite3.x86.dll", CallingConvention = CallingConvention.Cdecl)]
        private static extern int sqlite3_column_int(IntPtr stmt, int iCol);

        private static bool _nativeLoaded;
        private static readonly object NativeLock = new object();

        public static string ResolveAchievementCachePath(string extensionsDataPath)
        {
            if (string.IsNullOrEmpty(extensionsDataPath))
            {
                return string.Empty;
            }
            return Path.Combine(Path.Combine(extensionsDataPath, PlayniteAchievementsExtId), "achievement_cache.db");
        }

        private static void EnsureSqliteLoaded(string playniteAppDir)
        {
            lock (NativeLock)
            {
                if (_nativeLoaded)
                {
                    return;
                }

                string candidate = null;
                if (!string.IsNullOrEmpty(playniteAppDir))
                {
                    candidate = Path.Combine(playniteAppDir, "sqlite3.x86.dll");
                }
                if (string.IsNullOrEmpty(candidate) || !File.Exists(candidate))
                {
                    candidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sqlite3.x86.dll");
                }
                if (!File.Exists(candidate))
                {
                    string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    candidate = Path.Combine(Path.Combine(localApp, "Playnite"), "sqlite3.x86.dll");
                }

                if (File.Exists(candidate))
                {
                    LoadLibrary(candidate);
                }
                _nativeLoaded = true;
            }
        }

        private const int MinCoreProgressionCount = 3;

        private sealed class CoreProgressionAccumulator
        {
            public int TotalCore;
            public int UnlockedCore;
            public WinConditionHit BestUnlockedHit;
            public long BestSortKey;
        }

        public static bool ContainsWinConditionTag(string tags)
        {
            if (string.IsNullOrWhiteSpace(tags))
            {
                return false;
            }

            string[] parts = tags.Split(new char[] { '|', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (string.Equals(token, "WinCondition", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(token, "win_condition", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static bool IsCoreStoryProgressionAchievement(string tags, string categoryKind)
        {
            if (string.IsNullOrWhiteSpace(tags))
            {
                return false;
            }
            if (!string.IsNullOrWhiteSpace(categoryKind) &&
                string.Equals(categoryKind.Trim(), "DLC", StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            bool hasProgression = false;
            string[] parts = tags.Split(new char[] { '|', ',', ';' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (string.Equals(token, "Progression", StringComparison.OrdinalIgnoreCase))
                {
                    hasProgression = true;
                }
                else if (string.Equals(token, "ExternalContent", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "Difficulty", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "MultiplePlaythroughsRequired", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "Missable", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "TimeDate", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "Unobtainable", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "Discontinued", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "OnlineMode", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(token, "Versus", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            return hasProgression;
        }

        public static WinConditionScanResult ScanDatabase(string dbPath, string playniteAppDir)
        {
            return ScanDatabase(dbPath, playniteAppDir, true);
        }

        public static WinConditionScanResult ScanDatabase(string dbPath, string playniteAppDir, bool allowProgressionFallback)
        {
            var result = new WinConditionScanResult
            {
                DatabasePath = dbPath
            };

            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath))
            {
                result.DatabaseFound = false;
                result.ErrorMessage = "PlayniteAchievements achievement_cache.db not found.";
                return result;
            }

            result.DatabaseFound = true;
            EnsureSqliteLoaded(playniteAppDir);

            IntPtr db = IntPtr.Zero;
            try
            {
                byte[] pathUtf8 = ToNullTerminatedUtf8(dbPath);
                int rc = sqlite3_open_v2(pathUtf8, out db, SQLITE_OPEN_READONLY, IntPtr.Zero);
                if (rc != SQLITE_OK || db == IntPtr.Zero)
                {
                    result.ErrorMessage = "sqlite3_open_v2 failed (rc=" + rc + ").";
                    return result;
                }

                sqlite3_busy_timeout(db, 1500);

                // Collect distinct PlayniteGameIds that have ANY WinCondition tag defined across all layers
                HashSet<Guid> gamesWithWinCondition = CollectGamesWithWinConditionMetadata(db);
                result.GamesWithWinConditionMetadata = gamesWithWinCondition.Count;

                // Query 1: Platform achievements unlocked by current user (Users.IsCurrentUser = 1)
                // Respects exact PlayniteAchievements 3-layer tag precedence:
                // CustomLayerAchievements (IsAuthored=0) > AchievementMetadataLayer > PlatformDefinitions
                const string sqlPlatform =
                    "SELECT g.PlayniteGameId, g.ProviderKey, pd.ApiName, " +
                    "COALESCE(NULLIF(cla.DisplayName, ''), NULLIF(aml.DisplayName, ''), pd.DisplayName, pd.ApiName), " +
                    "COALESCE(NULLIF(cla.Description, ''), NULLIF(aml.Description, ''), pd.Description, ''), " +
                    "COALESCE(ua.UnlockTimeUtc, ''), " +
                    "CASE WHEN cla.Id IS NOT NULL THEN 1 ELSE 0 END, COALESCE(cla.Cleared, 0), cla.Tags, " +
                    "CASE WHEN aml.AchievementDefinitionId IS NOT NULL THEN 1 ELSE 0 END, COALESCE(aml.Cleared, 0), aml.Tags, " +
                    "pd.Tags " +
                    "FROM Games g " +
                    "JOIN UserGameProgress ugp ON ugp.GameId = g.Id " +
                    "JOIN Users usr ON usr.Id = ugp.UserId AND usr.IsCurrentUser = 1 " +
                    "JOIN UserAchievements ua ON ua.UserGameProgressId = ugp.Id AND ua.Unlocked = 1 " +
                    "JOIN PlatformDefinitions pd ON pd.Id = ua.AchievementDefinitionId " +
                    "LEFT JOIN AchievementMetadataLayer aml ON aml.AchievementDefinitionId = pd.Id " +
                    "LEFT JOIN CustomLayerAchievements cla ON lower(cla.PlayniteGameId) = lower(g.PlayniteGameId) " +
                    "  AND lower(cla.ApiName) = lower(pd.ApiName) AND cla.IsAuthored = 0 " +
                    "WHERE g.PlayniteGameId IS NOT NULL AND g.PlayniteGameId != '' " +
                    "  AND (lower(COALESCE(cla.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(cla.Tags, '')) LIKE '%win_condition%' " +
                    "    OR lower(COALESCE(aml.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(aml.Tags, '')) LIKE '%win_condition%' " +
                    "    OR lower(COALESCE(pd.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(pd.Tags, '')) LIKE '%win_condition%');";

                RunPlatformQuery(db, sqlPlatform, result);

                // Query 2: Manually authored custom achievements in CustomLayerAchievements (IsAuthored = 1)
                const string sqlAuthored =
                    "SELECT cla.PlayniteGameId, cla.ApiName, COALESCE(cla.DisplayName, cla.ApiName), " +
                    "COALESCE(cla.Description, ''), COALESCE(cla.UnlockTimeUtc, ''), cla.Tags " +
                    "FROM CustomLayerAchievements cla " +
                    "WHERE cla.IsAuthored = 1 AND cla.Unlocked = 1 AND COALESCE(cla.Cleared, 0) = 0 " +
                    "  AND cla.PlayniteGameId IS NOT NULL AND cla.PlayniteGameId != '' " +
                    "  AND (lower(COALESCE(cla.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(cla.Tags, '')) LIKE '%win_condition%');";

                RunAuthoredQuery(db, sqlAuthored, result);

                // Query 3 (pure-tag fallback): for games with NO WinCondition tag defined at all,
                // if there are >= 3 core story Progression achievements and ALL of them are unlocked, treat as Beaten.
                if (allowProgressionFallback)
                {
                    RunProgressionFallbackQuery(db, gamesWithWinCondition, result);
                }
            }
            catch (Exception ex)
            {
                result.ErrorMessage = ex.Message;
            }
            finally
            {
                if (db != IntPtr.Zero)
                {
                    sqlite3_close(db);
                }
            }

            return result;
        }

        private static HashSet<Guid> CollectGamesWithWinConditionMetadata(IntPtr db)
        {
            var set = new HashSet<Guid>();
            const string sql =
                "SELECT DISTINCT PlayniteGameId FROM (" +
                "  SELECT g.PlayniteGameId AS PlayniteGameId " +
                "  FROM Games g " +
                "  JOIN PlatformDefinitions pd ON pd.GameId = g.Id " +
                "  LEFT JOIN AchievementMetadataLayer aml ON aml.AchievementDefinitionId = pd.Id " +
                "  LEFT JOIN CustomLayerAchievements cla ON lower(cla.PlayniteGameId) = lower(g.PlayniteGameId) " +
                "    AND lower(cla.ApiName) = lower(pd.ApiName) AND cla.IsAuthored = 0 " +
                "  WHERE g.PlayniteGameId IS NOT NULL AND g.PlayniteGameId != '' " +
                "    AND (" +
                "      (cla.Id IS NOT NULL AND COALESCE(cla.Cleared, 0) = 0 AND (lower(COALESCE(cla.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(cla.Tags, '')) LIKE '%win_condition%')) " +
                "      OR ((cla.Id IS NULL OR (COALESCE(cla.Cleared, 0) = 0 AND cla.Tags IS NULL)) AND aml.AchievementDefinitionId IS NOT NULL AND COALESCE(aml.Cleared, 0) = 0 AND (lower(COALESCE(aml.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(aml.Tags, '')) LIKE '%win_condition%')) " +
                "      OR ((cla.Id IS NULL OR (COALESCE(cla.Cleared, 0) = 0 AND cla.Tags IS NULL)) AND (aml.AchievementDefinitionId IS NULL OR (COALESCE(aml.Cleared, 0) = 0 AND aml.Tags IS NULL)) AND (lower(COALESCE(pd.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(pd.Tags, '')) LIKE '%win_condition%'))" +
                "    ) " +
                "  UNION " +
                "  SELECT cla2.PlayniteGameId AS PlayniteGameId " +
                "  FROM CustomLayerAchievements cla2 " +
                "  WHERE cla2.IsAuthored = 1 AND COALESCE(cla2.Cleared, 0) = 0 " +
                "    AND cla2.PlayniteGameId IS NOT NULL AND cla2.PlayniteGameId != '' " +
                "    AND (lower(COALESCE(cla2.Tags, '')) LIKE '%wincondition%' OR lower(COALESCE(cla2.Tags, '')) LIKE '%win_condition%')" +
                ");";

            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] sqlUtf8 = ToNullTerminatedUtf8(sql);
                if (sqlite3_prepare_v2(db, sqlUtf8, -1, out stmt, IntPtr.Zero) != SQLITE_OK)
                {
                    return set;
                }
                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    Guid gid;
                    if (Guid.TryParse(GetColumnString(stmt, 0), out gid) && gid != Guid.Empty)
                    {
                        set.Add(gid);
                    }
                }
            }
            catch
            {
                // Non-fatal
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                {
                    sqlite3_finalize(stmt);
                }
            }
            return set;
        }

        private static void RunProgressionFallbackQuery(IntPtr db, HashSet<Guid> gamesWithWinCondition, WinConditionScanResult result)
        {
            const string sql =
                "SELECT g.PlayniteGameId, g.ProviderKey, pd.ApiName, " +
                "COALESCE(NULLIF(cla.DisplayName, ''), NULLIF(aml.DisplayName, ''), pd.DisplayName, pd.ApiName), " +
                "COALESCE(NULLIF(cla.Description, ''), NULLIF(aml.Description, ''), pd.Description, ''), " +
                "COALESCE(ua.UnlockTimeUtc, ''), " +
                "COALESCE(ua.Unlocked, 0), " +
                "COALESCE(NULLIF(aml.CategoryKind, ''), NULLIF(pd.CategoryKind, ''), ''), " +
                "CASE WHEN cla.Id IS NOT NULL THEN 1 ELSE 0 END, COALESCE(cla.Cleared, 0), cla.Tags, " +
                "CASE WHEN aml.AchievementDefinitionId IS NOT NULL THEN 1 ELSE 0 END, COALESCE(aml.Cleared, 0), aml.Tags, " +
                "pd.Tags, " +
                "COALESCE(aml.MetadataOrder, pd.MetadataOrder, pd.Id) " +
                "FROM Games g " +
                "JOIN UserGameProgress ugp ON ugp.GameId = g.Id " +
                "JOIN Users usr ON usr.Id = ugp.UserId AND usr.IsCurrentUser = 1 " +
                "JOIN PlatformDefinitions pd ON pd.GameId = g.Id " +
                "LEFT JOIN UserAchievements ua ON ua.UserGameProgressId = ugp.Id AND ua.AchievementDefinitionId = pd.Id " +
                "LEFT JOIN AchievementMetadataLayer aml ON aml.AchievementDefinitionId = pd.Id " +
                "LEFT JOIN CustomLayerAchievements cla ON lower(cla.PlayniteGameId) = lower(g.PlayniteGameId) " +
                "  AND lower(cla.ApiName) = lower(pd.ApiName) AND cla.IsAuthored = 0 " +
                "WHERE g.PlayniteGameId IS NOT NULL AND g.PlayniteGameId != '' " +
                "  AND ugp.AchievementsUnlocked > 0 " +
                "  AND (lower(COALESCE(cla.Tags, '')) LIKE '%progression%' " +
                "    OR lower(COALESCE(aml.Tags, '')) LIKE '%progression%' " +
                "    OR lower(COALESCE(pd.Tags, '')) LIKE '%progression%');";

            var accByGame = new Dictionary<Guid, CoreProgressionAccumulator>();
            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] sqlUtf8 = ToNullTerminatedUtf8(sql);
                if (sqlite3_prepare_v2(db, sqlUtf8, -1, out stmt, IntPtr.Zero) != SQLITE_OK)
                {
                    return;
                }

                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    Guid gameId;
                    if (!Guid.TryParse(GetColumnString(stmt, 0), out gameId) || gameId == Guid.Empty)
                    {
                        continue;
                    }
                    if (gamesWithWinCondition.Contains(gameId) || result.UnlockedHitsByGame.ContainsKey(gameId))
                    {
                        continue;
                    }

                    bool hasCustom = sqlite3_column_int(stmt, 8) == 1;
                    bool customCleared = sqlite3_column_int(stmt, 9) == 1;
                    string customTags = GetColumnNullableString(stmt, 10);

                    bool hasMeta = sqlite3_column_int(stmt, 11) == 1;
                    bool metaCleared = sqlite3_column_int(stmt, 12) == 1;
                    string metaTags = GetColumnNullableString(stmt, 13);

                    string platTags = GetColumnNullableString(stmt, 14);
                    string categoryKind = GetColumnString(stmt, 7);

                    string effectiveTags;
                    if (hasCustom && (customCleared || customTags != null))
                    {
                        effectiveTags = customCleared ? string.Empty : customTags;
                    }
                    else if (hasMeta && (metaCleared || metaTags != null))
                    {
                        effectiveTags = metaCleared ? string.Empty : metaTags;
                    }
                    else
                    {
                        effectiveTags = platTags ?? string.Empty;
                    }

                    if (!IsCoreStoryProgressionAchievement(effectiveTags, categoryKind))
                    {
                        continue;
                    }

                    CoreProgressionAccumulator acc;
                    if (!accByGame.TryGetValue(gameId, out acc))
                    {
                        acc = new CoreProgressionAccumulator();
                        accByGame[gameId] = acc;
                    }

                    acc.TotalCore++;
                    bool unlocked = sqlite3_column_int(stmt, 6) == 1;
                    if (!unlocked)
                    {
                        continue;
                    }

                    acc.UnlockedCore++;
                    string unlockTime = GetColumnString(stmt, 5);
                    long orderVal = sqlite3_column_int(stmt, 15);
                    long sortKey = orderVal;
                    DateTime parsedDt;
                    if (!string.IsNullOrWhiteSpace(unlockTime) && DateTime.TryParse(unlockTime, out parsedDt))
                    {
                        sortKey = parsedDt.ToUniversalTime().Ticks;
                    }

                    if (acc.BestUnlockedHit == null || sortKey >= acc.BestSortKey)
                    {
                        acc.BestSortKey = sortKey;
                        acc.BestUnlockedHit = new WinConditionHit
                        {
                            PlayniteGameId = gameId,
                            ProviderKey = GetColumnString(stmt, 1),
                            ApiName = GetColumnString(stmt, 2),
                            DisplayName = GetColumnString(stmt, 3),
                            Description = GetColumnString(stmt, 4),
                            UnlockTimeUtc = unlockTime,
                            IsProgressionFallback = true
                        };
                    }
                }
            }
            catch
            {
                // Non-fatal fallback error
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                {
                    sqlite3_finalize(stmt);
                }
            }

            foreach (KeyValuePair<Guid, CoreProgressionAccumulator> kv in accByGame)
            {
                CoreProgressionAccumulator acc = kv.Value;
                if (acc.TotalCore >= MinCoreProgressionCount &&
                    acc.UnlockedCore == acc.TotalCore &&
                    acc.BestUnlockedHit != null)
                {
                    acc.BestUnlockedHit.TagSource = "Progression全解锁 (" + acc.UnlockedCore + "/" + acc.TotalCore + ")";
                    AddHit(result, acc.BestUnlockedHit);
                    result.GamesWithProgressionFallbackCount++;
                }
            }
        }

        private static void RunPlatformQuery(IntPtr db, string sql, WinConditionScanResult result)
        {
            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] sqlUtf8 = ToNullTerminatedUtf8(sql);
                int rc = sqlite3_prepare_v2(db, sqlUtf8, -1, out stmt, IntPtr.Zero);
                if (rc != SQLITE_OK)
                {
                    result.ErrorMessage = "Failed to prepare platform WinCondition query (rc=" + rc + ").";
                    return;
                }

                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    string gidStr = GetColumnString(stmt, 0);
                    Guid gameId;
                    if (!Guid.TryParse(gidStr, out gameId))
                    {
                        continue;
                    }

                    bool hasCustom = sqlite3_column_int(stmt, 6) == 1;
                    bool customCleared = sqlite3_column_int(stmt, 7) == 1;
                    string customTags = GetColumnNullableString(stmt, 8);

                    bool hasMeta = sqlite3_column_int(stmt, 9) == 1;
                    bool metaCleared = sqlite3_column_int(stmt, 10) == 1;
                    string metaTags = GetColumnNullableString(stmt, 11);

                    string platTags = GetColumnNullableString(stmt, 12);

                    string effectiveTags;
                    string tagSource;
                    if (hasCustom && (customCleared || customTags != null))
                    {
                        effectiveTags = customCleared ? string.Empty : customTags;
                        tagSource = "Custom";
                    }
                    else if (hasMeta && (metaCleared || metaTags != null))
                    {
                        effectiveTags = metaCleared ? string.Empty : metaTags;
                        tagSource = "Metadata";
                    }
                    else
                    {
                        effectiveTags = platTags ?? string.Empty;
                        tagSource = "Platform";
                    }

                    if (!ContainsWinConditionTag(effectiveTags))
                    {
                        continue;
                    }

                    var hit = new WinConditionHit
                    {
                        PlayniteGameId = gameId,
                        ProviderKey = GetColumnString(stmt, 1),
                        ApiName = GetColumnString(stmt, 2),
                        DisplayName = GetColumnString(stmt, 3),
                        Description = GetColumnString(stmt, 4),
                        UnlockTimeUtc = GetColumnString(stmt, 5),
                        TagSource = tagSource
                    };
                    AddHit(result, hit);
                }
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                {
                    sqlite3_finalize(stmt);
                }
            }
        }

        private static void RunAuthoredQuery(IntPtr db, string sql, WinConditionScanResult result)
        {
            IntPtr stmt = IntPtr.Zero;
            try
            {
                byte[] sqlUtf8 = ToNullTerminatedUtf8(sql);
                int rc = sqlite3_prepare_v2(db, sqlUtf8, -1, out stmt, IntPtr.Zero);
                if (rc != SQLITE_OK)
                {
                    return;
                }

                while (sqlite3_step(stmt) == SQLITE_ROW)
                {
                    string gidStr = GetColumnString(stmt, 0);
                    Guid gameId;
                    if (!Guid.TryParse(gidStr, out gameId))
                    {
                        continue;
                    }

                    string tags = GetColumnString(stmt, 5);
                    if (!ContainsWinConditionTag(tags))
                    {
                        continue;
                    }

                    var hit = new WinConditionHit
                    {
                        PlayniteGameId = gameId,
                        ProviderKey = "Custom",
                        ApiName = GetColumnString(stmt, 1),
                        DisplayName = GetColumnString(stmt, 2),
                        Description = GetColumnString(stmt, 3),
                        UnlockTimeUtc = GetColumnString(stmt, 4),
                        TagSource = "Custom"
                    };
                    AddHit(result, hit);
                }
            }
            finally
            {
                if (stmt != IntPtr.Zero)
                {
                    sqlite3_finalize(stmt);
                }
            }
        }

        private static void AddHit(WinConditionScanResult result, WinConditionHit hit)
        {
            List<WinConditionHit> list;
            if (!result.UnlockedHitsByGame.TryGetValue(hit.PlayniteGameId, out list))
            {
                list = new List<WinConditionHit>();
                result.UnlockedHitsByGame[hit.PlayniteGameId] = list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].ApiName, hit.ApiName, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }
            }
            list.Add(hit);
        }

        private static byte[] ToNullTerminatedUtf8(string text)
        {
            byte[] raw = Encoding.UTF8.GetBytes(text ?? string.Empty);
            byte[] terminated = new byte[raw.Length + 1];
            Buffer.BlockCopy(raw, 0, terminated, 0, raw.Length);
            terminated[raw.Length] = 0;
            return terminated;
        }

        private static string GetColumnNullableString(IntPtr stmt, int col)
        {
            if (sqlite3_column_type(stmt, col) == 5) // SQLITE_NULL
            {
                return null;
            }
            return GetColumnString(stmt, col);
        }

        private static string GetColumnString(IntPtr stmt, int col)
        {
            IntPtr p = sqlite3_column_text(stmt, col);
            if (p == IntPtr.Zero)
            {
                return string.Empty;
            }
            int len = sqlite3_column_bytes(stmt, col);
            if (len <= 0)
            {
                return string.Empty;
            }
            byte[] buf = new byte[len];
            Marshal.Copy(p, buf, 0, len);
            return Encoding.UTF8.GetString(buf);
        }
    }
}
