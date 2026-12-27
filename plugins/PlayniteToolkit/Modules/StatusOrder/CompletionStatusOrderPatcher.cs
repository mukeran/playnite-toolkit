using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Windows;
using HarmonyLib;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public static class CompletionStatusOrderPatcher
    {
        private const string HarmonyId = "io.playnitetoolkit.statusorder";
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly object PatchLock = new object();

        private static Harmony _harmony;
        private static bool _patched;
        private static volatile bool _enabled = true;
        private static volatile Dictionary<Guid, int> _rankMap = new Dictionary<Guid, int>();

        public static bool IsPatched
        {
            get
            {
                lock (PatchLock)
                {
                    return _patched;
                }
            }
        }

        public static bool EnsurePatched()
        {
            lock (PatchLock)
            {
                if (_patched)
                {
                    return true;
                }

                try
                {
                    MethodInfo target = typeof(DatabaseObject).GetMethod(
                        "CompareTo",
                        BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly,
                        null,
                        new Type[] { typeof(object) },
                        null);

                    if (target == null)
                    {
                        Logger.Warn("[AutoBeatenTracker] DatabaseObject.CompareTo(object) not found; skipping group order patch.");
                        return false;
                    }

                    MethodInfo prefix = typeof(CompletionStatusOrderPatcher).GetMethod(
                        "CompareToPrefix",
                        BindingFlags.Static | BindingFlags.NonPublic);

                    _harmony = new Harmony(HarmonyId);
                    _harmony.Patch(target, new HarmonyMethod(prefix));
                    _patched = true;
                    Logger.Info("[AutoBeatenTracker] Patched DatabaseObject.CompareTo for custom CompletionStatus group ordering.");
                    return true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[AutoBeatenTracker] Failed to patch DatabaseObject.CompareTo.");
                    return false;
                }
            }
        }

        public static void Unpatch()
        {
            lock (PatchLock)
            {
                if (_harmony != null)
                {
                    try { _harmony.UnpatchAll(HarmonyId); } catch { }
                    _harmony = null;
                }
                _patched = false;
            }
        }

        public static void ApplyConfiguration(IPlayniteAPI api, AutoBeatenState state)
        {
            if (state == null)
            {
                _enabled = false;
                _rankMap = new Dictionary<Guid, int>();
                return;
            }

            _enabled = state.CustomGroupOrderEnabled;
            var map = new Dictionary<Guid, int>();

            if (api != null && api.Database != null && api.Database.CompletionStatuses != null)
            {
                List<CompletionStatus> ordered = GetEffectiveOrderedStatuses(api, state);
                for (int i = 0; i < ordered.Count; i++)
                {
                    if (ordered[i] != null && ordered[i].Id != Guid.Empty)
                    {
                        map[ordered[i].Id] = i;
                    }
                }
            }
            else if (state.CompletionStatusOrder != null)
            {
                for (int i = 0; i < state.CompletionStatusOrder.Count; i++)
                {
                    Guid id = state.CompletionStatusOrder[i];
                    if (id != Guid.Empty && !map.ContainsKey(id))
                    {
                        map[id] = i;
                    }
                }
            }

            _rankMap = map;
        }

        public static void SetTestRankMap(bool enabled, Dictionary<Guid, int> rankMap)
        {
            _enabled = enabled;
            _rankMap = rankMap != null ? new Dictionary<Guid, int>(rankMap) : new Dictionary<Guid, int>();
        }

        public static List<CompletionStatus> GetEffectiveOrderedStatuses(IPlayniteAPI api, AutoBeatenState state)
        {
            var result = new List<CompletionStatus>();
            if (api == null || api.Database == null || api.Database.CompletionStatuses == null)
            {
                return result;
            }

            List<CompletionStatus> all = api.Database.CompletionStatuses
                .Where(s => s != null && s.Id != Guid.Empty)
                .ToList();

            var byId = new Dictionary<Guid, CompletionStatus>();
            for (int i = 0; i < all.Count; i++)
            {
                byId[all[i].Id] = all[i];
            }

            var added = new HashSet<Guid>();
            if (state != null && state.CompletionStatusOrder != null && state.CompletionStatusOrder.Count > 0)
            {
                for (int i = 0; i < state.CompletionStatusOrder.Count; i++)
                {
                    Guid id = state.CompletionStatusOrder[i];
                    CompletionStatus cs;
                    if (byId.TryGetValue(id, out cs) && added.Add(id))
                    {
                        result.Add(cs);
                    }
                }
            }

            List<CompletionStatus> remaining = all
                .Where(s => !added.Contains(s.Id))
                .OrderBy(s => GetDefaultRankByName(s.Name))
                .ThenBy(s => s.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList();

            result.AddRange(remaining);
            return result;
        }

        public static List<CompletionStatus> GetRecommendedDefaultOrder(IPlayniteAPI api)
        {
            if (api == null || api.Database == null || api.Database.CompletionStatuses == null)
            {
                return new List<CompletionStatus>();
            }

            return api.Database.CompletionStatuses
                .Where(s => s != null && s.Id != Guid.Empty)
                .OrderBy(s => GetDefaultRankByName(s.Name))
                .ThenBy(s => s.Name ?? string.Empty, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }

        public static int GetDefaultRankByName(string name)
        {
            string n = (name ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(n))
            {
                return 9999;
            }

            if (n == "playing" || n == "游玩中" || n == "正在游玩" || n == "遊玩中" || n.Contains("playing") || n.Contains("游玩中"))
                return 10;
            if (n == "plan to play" || n == "计划游玩" || n == "計劃遊玩" || n.Contains("plan to play") || n.Contains("计划"))
                return 20;
            if (n == "played" || n == "已游玩" || n == "已遊玩")
                return 30;
            if (n == "beaten" || n == "已通关" || n == "已通關" || n.Contains("beaten") || n.Contains("通关") || n.Contains("通關"))
                return 40;
            if (n == "completed" || n == "已完成" || n.Contains("completed") || n.Contains("已完成") || n.Contains("完美") || n.Contains("白金"))
                return 50;
            if (n == "on hold" || n == "搁置" || n == "擱置" || n.Contains("on hold") || n.Contains("搁置"))
                return 60;
            if (n == "not played" || n == "未游玩" || n == "未遊玩" || n.Contains("not played") || n.Contains("未游玩"))
                return 70;
            if (n == "abandoned" || n == "放弃" || n == "放棄" || n.Contains("abandoned") || n.Contains("放弃"))
                return 80;

            return 500;
        }

        public static bool RefreshLiveGamesView()
        {
            try
            {
                if (Application.Current == null || Application.Current.MainWindow == null)
                {
                    return false;
                }

                bool refreshed = false;
                Action work = delegate
                {
                    try
                    {
                        object vm = Application.Current.MainWindow.DataContext;
                        if (vm == null)
                        {
                            return;
                        }

                        PropertyInfo gvProp = vm.GetType().GetProperty("GamesView", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                        object gamesView = gvProp != null ? gvProp.GetValue(vm, null) : null;
                        if (gamesView == null)
                        {
                            return;
                        }

                        MethodInfo refreshMethod = gamesView.GetType().GetMethod("RefreshView", BindingFlags.Public | BindingFlags.Instance);
                        if (refreshMethod != null)
                        {
                            refreshMethod.Invoke(gamesView, null);
                            refreshed = true;
                        }
                    }
                    catch (Exception ex)
                    {
                        Logger.Debug(ex, "[AutoBeatenTracker] RefreshLiveGamesView inner error.");
                    }
                };

                if (Application.Current.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
                {
                    Application.Current.Dispatcher.Invoke(work);
                }
                else
                {
                    work();
                }

                return refreshed;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[AutoBeatenTracker] RefreshLiveGamesView failed.");
                return false;
            }
        }

        private static bool CompareToPrefix(object __instance, object obj, ref int __result)
        {
            if (!_enabled)
            {
                return true;
            }

            CompletionStatus a = __instance as CompletionStatus;
            if (a == null)
            {
                return true;
            }

            CompletionStatus b = obj as CompletionStatus;
            if (b == null)
            {
                return true;
            }

            if (a.Id == b.Id)
            {
                __result = 0;
                return false;
            }

            int rankA = GetRank(a);
            int rankB = GetRank(b);
            if (rankA != rankB)
            {
                __result = rankA.CompareTo(rankB);
                return false;
            }

            __result = string.Compare(a.Name ?? string.Empty, b.Name ?? string.Empty, StringComparison.CurrentCultureIgnoreCase);
            return false;
        }

        private static int GetRank(CompletionStatus status)
        {
            if (status == null || status.Id == Guid.Empty)
            {
                return 999999;
            }

            Dictionary<Guid, int> map = _rankMap;
            int rank;
            if (map != null && map.TryGetValue(status.Id, out rank))
            {
                return rank;
            }

            return 10000 + GetDefaultRankByName(status.Name);
        }
    }
}
