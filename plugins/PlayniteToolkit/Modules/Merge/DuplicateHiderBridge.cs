using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using Playnite.SDK;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    public class MergeGroupRequest
    {
        public string GroupName { get; set; }
        public IList<Guid> GameIds { get; set; }

        public MergeGroupRequest()
        {
            GameIds = new List<Guid>();
        }

        public MergeGroupRequest(string groupName, IList<Guid> gameIds)
        {
            GroupName = groupName;
            GameIds = gameIds ?? new List<Guid>();
        }
    }

    public class MergedGroupSnapshot
    {
        public string GroupKey { get; set; }
        public string DisplayName { get; set; }
        public bool IsCustomGroup { get; set; }
        public Guid? CustomGroupId { get; set; }
        public List<Guid> GameIds { get; set; }

        public MergedGroupSnapshot()
        {
            GameIds = new List<Guid>();
        }
    }

    /// <summary>
    /// Zero-hard-dependency reflection bridge to the live DuplicateHider plugin instance.
    /// Reads active merged groups, custom groups, and ignored games, and performs live
    /// Merge / Unmerge / Detach / Restore actions with immediate UI refresh (no restart needed).
    /// </summary>
    public class DuplicateHiderBridge
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        public static readonly Guid DuplicateHiderId = Guid.Parse("382f8003-8ed0-4e47-ae93-05b43c9c6c32");

        private readonly IPlayniteAPI _api;

        public DuplicateHiderBridge(IPlayniteAPI api)
        {
            _api = api;
        }

        private Plugin FindLivePlugin()
        {
            if (_api == null || _api.Addons == null || _api.Addons.Plugins == null)
            {
                return null;
            }

            IList<Plugin> plugins = _api.Addons.Plugins;
            for (int i = 0; i < plugins.Count; i++)
            {
                Plugin p = plugins[i];
                if (p != null && p.Id == DuplicateHiderId)
                {
                    return p;
                }
            }
            return null;
        }

        public bool IsAvailable
        {
            get { return FindLivePlugin() != null; }
        }

        public Delegate SubscribeGroupUpdated(Action callback)
        {
            if (callback == null) return null;
            Plugin dh = FindLivePlugin();
            if (dh == null) return null;

            try
            {
                EventInfo ev = dh.GetType().GetEvent("GroupUpdated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (ev == null) return null;

                // EventHandler<IEnumerable<Guid>>
                EventHandler<IEnumerable<Guid>> handler = delegate(object sender, IEnumerable<Guid> ids)
                {
                    try { callback(); } catch { }
                };
                ev.AddEventHandler(dh, handler);
                return handler;
            }
            catch (Exception ex)
            {
                Logger.Debug("MultilingualNames: Failed to subscribe to DuplicateHider.GroupUpdated: " + ex.Message);
                return null;
            }
        }

        public void UnsubscribeGroupUpdated(Delegate token)
        {
            if (token == null) return;
            Plugin dh = FindLivePlugin();
            if (dh == null) return;

            try
            {
                EventInfo ev = dh.GetType().GetEvent("GroupUpdated", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (ev != null)
                {
                    ev.RemoveEventHandler(dh, token);
                }
            }
            catch
            {
            }
        }

        private static object GetSettingsObject(Plugin dhPlugin)
        {
            if (dhPlugin == null) return null;
            Type t = dhPlugin.GetType();
            PropertyInfo prop = t.GetProperty("Settings", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (prop == null)
            {
                prop = t.GetProperty("settings", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            }
            return prop != null ? prop.GetValue(dhPlugin, null) : null;
        }

        public HashSet<Guid> GetIgnoredGameIds()
        {
            var result = new HashSet<Guid>();
            Plugin dh = FindLivePlugin();
            object settings = GetSettingsObject(dh);
            if (settings == null) return result;

            try
            {
                PropertyInfo prop = settings.GetType().GetProperty("IgnoredGames", BindingFlags.Public | BindingFlags.Instance);
                IEnumerable enumerable = prop != null ? prop.GetValue(settings, null) as IEnumerable : null;
                if (enumerable != null)
                {
                    foreach (object item in enumerable)
                    {
                        if (item is Guid)
                        {
                            result.Add((Guid)item);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "MultilingualNames: Failed to read DuplicateHider IgnoredGames");
            }
            return result;
        }

        public List<MergedGroupSnapshot> GetActiveGroups()
        {
            var groups = new List<MergedGroupSnapshot>();
            Plugin dh = FindLivePlugin();
            if (dh == null)
            {
                return groups;
            }

            try
            {
                Type dhType = dh.GetType();
                object settings = GetSettingsObject(dh);

                // Build lookup of CustomGroups by member GameId
                var customByGameId = new Dictionary<Guid, CustomGroupInfo>();
                if (settings != null)
                {
                    PropertyInfo cgProp = settings.GetType().GetProperty("CustomGroups", BindingFlags.Public | BindingFlags.Instance);
                    IList cgList = cgProp != null ? cgProp.GetValue(settings, null) as IList : null;
                    if (cgList != null)
                    {
                        for (int i = 0; i < cgList.Count; i++)
                        {
                            object cg = cgList[i];
                            if (cg == null) continue;
                            CustomGroupInfo info = ReadCustomGroupInfo(cg);
                            for (int g = 0; g < info.Games.Count; g++)
                            {
                                customByGameId[info.Games[g]] = info;
                            }
                        }
                    }
                }

                PropertyInfo idxProp = dhType.GetProperty("Index", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                IDictionary indexDict = idxProp != null ? idxProp.GetValue(dh, null) as IDictionary : null;
                if (indexDict == null)
                {
                    return groups;
                }

                foreach (DictionaryEntry de in indexDict)
                {
                    string key = de.Key as string;
                    IEnumerable rawIds = de.Value as IEnumerable;
                    if (rawIds == null) continue;

                    var validIds = new List<Guid>();
                    var seen = new HashSet<Guid>();
                    foreach (object idObj in rawIds)
                    {
                        if (!(idObj is Guid)) continue;
                        Guid gid = (Guid)idObj;
                        if (_api.Database != null && _api.Database.Games != null && _api.Database.Games.Get(gid) == null)
                        {
                            continue;
                        }
                        if (seen.Add(gid))
                        {
                            validIds.Add(gid);
                        }
                    }

                    if (validIds.Count < 2)
                    {
                        continue;
                    }

                    var snap = new MergedGroupSnapshot();
                    snap.GroupKey = key ?? string.Empty;
                    snap.GameIds = validIds;

                    CustomGroupInfo matchedCustom = null;
                    for (int i = 0; i < validIds.Count; i++)
                    {
                        if (customByGameId.TryGetValue(validIds[i], out matchedCustom))
                        {
                            break;
                        }
                    }

                    if (matchedCustom != null)
                    {
                        snap.IsCustomGroup = true;
                        snap.CustomGroupId = matchedCustom.Id;
                        snap.DisplayName = !string.IsNullOrEmpty(matchedCustom.Name) ? matchedCustom.Name : ResolveFallbackGroupTitle(validIds);
                    }
                    else
                    {
                        snap.IsCustomGroup = false;
                        snap.CustomGroupId = null;
                        snap.DisplayName = ResolveFallbackGroupTitle(validIds);
                    }

                    groups.Add(snap);
                }
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "MultilingualNames: Failed to read DuplicateHider active groups");
            }

            return groups;
        }

        public Dictionary<Guid, MergedGroupSnapshot> BuildGameToGroupMap(List<MergedGroupSnapshot> groups)
        {
            var map = new Dictionary<Guid, MergedGroupSnapshot>();
            if (groups == null) return map;
            for (int i = 0; i < groups.Count; i++)
            {
                MergedGroupSnapshot g = groups[i];
                for (int j = 0; j < g.GameIds.Count; j++)
                {
                    map[g.GameIds[j]] = g;
                }
            }
            return map;
        }

        public bool MergeGames(string groupName, IList<Guid> requestedGameIds, out string errorMessage)
        {
            int mergedCount;
            return MergeGameGroups(new List<MergeGroupRequest> { new MergeGroupRequest(groupName, requestedGameIds) }, out mergedCount, out errorMessage);
        }

        /// <summary>
        /// Applies multiple merge requests in a single copy-on-write batch and triggers
        /// DuplicateHider's async re-index exactly once to avoid concurrent List&lt;CustomGroup&gt;
        /// modification inside DuplicateHider.GetFilteredName().
        /// </summary>
        public bool MergeGameGroups(IList<MergeGroupRequest> requests, out int mergedCount, out string errorMessage)
        {
            mergedCount = 0;
            errorMessage = null;
            if (requests == null || requests.Count == 0)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNeedTwo", "At least 2 games are required to merge.");
                return false;
            }

            Plugin dh = FindLivePlugin();
            if (dh == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoDh", "Running DuplicateHider plugin not detected.");
                return false;
            }

            bool ok = false;
            int localMergedCount = 0;
            string err = null;
            RunOnUiThread(delegate
            {
                try
                {
                    object settings = GetSettingsObject(dh);
                    if (settings == null)
                    {
                        err = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoSettings", "Unable to read DuplicateHider settings.");
                        return;
                    }

                    Type cgType = dh.GetType().Assembly.GetType("DuplicateHider.Data.CustomGroup");
                    if (cgType == null)
                    {
                        err = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoType", "DuplicateHider.Data.CustomGroup type not found.");
                        return;
                    }

                    // Expand with existing active group siblings so merging Xbox into PS5 keeps PS4 too
                    List<MergedGroupSnapshot> activeGroups = GetActiveGroups();
                    Dictionary<Guid, MergedGroupSnapshot> activeMap = BuildGameToGroupMap(activeGroups);

                    string batchErr;
                    if (!ApplyBatchMergeCopyOnWrite(settings, cgType, activeMap, requests, ResolveFallbackGroupTitle, out localMergedCount, out batchErr))
                    {
                        err = batchErr;
                        return;
                    }

                    // Persist & trigger live DuplicateHider re-index + UI refresh EXACTLY ONCE for the whole batch
                    SaveAndRefreshDuplicateHider(dh, settings);
                    ok = true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "MultilingualNames: DuplicateHiderBridge.MergeGameGroups failed");
                    err = ex.Message;
                }
            });

            mergedCount = localMergedCount;
            errorMessage = err;
            return ok;
        }

        public static bool ApplyBatchMergeCopyOnWrite(
            object settings,
            Type cgType,
            Dictionary<Guid, MergedGroupSnapshot> activeMap,
            IList<MergeGroupRequest> requests,
            Func<IList<Guid>, string> fallbackTitleResolver,
            out int mergedCount,
            out string errorMessage)
        {
            mergedCount = 0;
            errorMessage = null;

            if (settings == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoSettings", "Unable to read DuplicateHider settings.");
                return false;
            }
            if (cgType == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoType", "DuplicateHider.Data.CustomGroup type not found.");
                return false;
            }
            if (requests == null || requests.Count == 0)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNeedTwo", "At least 2 games are required to merge.");
                return false;
            }

            PropertyInfo cgProp;
            List<object> workingGroups = SnapshotCustomGroups(settings, out cgProp);
            if (workingGroups == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoCustomGroups", "DuplicateHider CustomGroups list is unavailable.");
                return false;
            }

            var allMergedIds = new HashSet<Guid>();
            var createdObjects = new HashSet<object>();
            int appliedRequests = 0;

            for (int r = 0; r < requests.Count; r++)
            {
                MergeGroupRequest req = requests[r];
                if (req == null || req.GameIds == null || req.GameIds.Count < 2)
                {
                    continue;
                }

                var mergedIds = new List<Guid>();
                var idSet = new HashSet<Guid>();
                for (int i = 0; i < req.GameIds.Count; i++)
                {
                    Guid gid = req.GameIds[i];
                    if (idSet.Add(gid))
                    {
                        mergedIds.Add(gid);
                    }
                    MergedGroupSnapshot existingGroup;
                    if (activeMap != null && activeMap.TryGetValue(gid, out existingGroup) && existingGroup != null)
                    {
                        for (int k = 0; k < existingGroup.GameIds.Count; k++)
                        {
                            if (idSet.Add(existingGroup.GameIds[k]))
                            {
                                mergedIds.Add(existingGroup.GameIds[k]);
                            }
                        }
                    }
                }

                if (mergedIds.Count < 2)
                {
                    continue;
                }

                // Consolidate overlapping entries inside the copy-on-write snapshot (never mutates old List<CustomGroup>)
                for (int i = workingGroups.Count - 1; i >= 0; i--)
                {
                    object existingCg = workingGroups[i];
                    if (existingCg == null) continue;
                    CustomGroupInfo info = ReadCustomGroupInfo(existingCg);
                    bool overlaps = false;
                    for (int k = 0; k < info.Games.Count; k++)
                    {
                        if (idSet.Contains(info.Games[k]))
                        {
                            overlaps = true;
                            break;
                        }
                    }
                    if (overlaps)
                    {
                        for (int k = 0; k < info.Games.Count; k++)
                        {
                            if (idSet.Add(info.Games[k]))
                            {
                                mergedIds.Add(info.Games[k]);
                            }
                        }
                        createdObjects.Remove(existingCg);
                        workingGroups.RemoveAt(i);
                    }
                }

                string finalName = !string.IsNullOrWhiteSpace(req.GroupName)
                    ? req.GroupName.Trim()
                    : (fallbackTitleResolver != null ? fallbackTitleResolver(mergedIds) : "Merged Group");

                object newCg = CreateCustomGroup(cgType, Guid.NewGuid(), finalName, false, mergedIds);
                workingGroups.Add(newCg);
                createdObjects.Add(newCg);
                appliedRequests++;

                for (int i = 0; i < mergedIds.Count; i++)
                {
                    allMergedIds.Add(mergedIds[i]);
                }
            }

            if (appliedRequests == 0)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoValidTwo", "Fewer than 2 valid games selected.");
                return false;
            }

            // 1. Copy-on-write removal from IgnoredGames (in case previously unmerged)
            UpdateIgnoredGamesCopyOnWrite(settings, allMergedIds, null);

            // 2. Atomically swap CustomGroups list reference so concurrent DuplicateHider enumerators never throw
            ReplaceCustomGroups(settings, cgProp, cgType, workingGroups);

            mergedCount = createdObjects.Count;
            return true;
        }

        public bool UnmergeGroup(IList<Guid> groupGameIds, out string errorMessage)
        {
            errorMessage = null;
            if (groupGameIds == null || groupGameIds.Count == 0)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoUnmergeTarget", "No games specified to unmerge.");
                return false;
            }

            Plugin dh = FindLivePlugin();
            if (dh == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoDh", "Running DuplicateHider plugin not detected.");
                return false;
            }

            bool ok = false;
            string err = null;
            RunOnUiThread(delegate
            {
                try
                {
                    object settings = GetSettingsObject(dh);
                    if (settings == null)
                    {
                        err = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoSettings", "Unable to read DuplicateHider settings.");
                        return;
                    }

                    var targetSet = new HashSet<Guid>(groupGameIds);

                    // 1. Copy-on-write removal of any CustomGroups covering these games
                    Type cgType = dh.GetType().Assembly.GetType("DuplicateHider.Data.CustomGroup");
                    RemoveGamesFromCustomGroupsCopyOnWrite(settings, cgType, targetSet, true);

                    // 2. Check if any pair in this group still has identical auto-normalized names
                    //    (if so, add them to IgnoredGames so DuplicateHider won't immediately re-merge them!)
                    HashSet<Guid> wouldStillAutoMerge = FindGamesThatStillAutoMerge(dh, groupGameIds);
                    if (wouldStillAutoMerge.Count > 0)
                    {
                        UpdateIgnoredGamesCopyOnWrite(settings, null, wouldStillAutoMerge);
                    }

                    // 3. Persist & trigger live DuplicateHider refresh (automatically unhides & removes [DH] Hidden!)
                    SaveAndRefreshDuplicateHider(dh, settings);
                    ok = true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "MultilingualNames: DuplicateHiderBridge.UnmergeGroup failed");
                    err = ex.Message;
                }
            });

            errorMessage = err;
            return ok;
        }

        public bool DetachGameFromGroup(Guid gameId, IList<Guid> allGroupGameIds, out string errorMessage)
        {
            errorMessage = null;
            Plugin dh = FindLivePlugin();
            if (dh == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoDh", "Running DuplicateHider plugin not detected.");
                return false;
            }

            bool ok = false;
            string err = null;
            RunOnUiThread(delegate
            {
                try
                {
                    object settings = GetSettingsObject(dh);
                    if (settings == null)
                    {
                        err = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoSettings", "Unable to read DuplicateHider settings.");
                        return;
                    }

                    var singleSet = new HashSet<Guid> { gameId };
                    Type cgType = dh.GetType().Assembly.GetType("DuplicateHider.Data.CustomGroup");
                    RemoveGamesFromCustomGroupsCopyOnWrite(settings, cgType, singleSet, false);

                    // If this game still collides by auto-name with any remaining game in the group, add only this game to IgnoredGames
                    HashSet<Guid> wouldCollide = FindGamesThatStillAutoMerge(dh, allGroupGameIds);
                    if (wouldCollide.Contains(gameId))
                    {
                        UpdateIgnoredGamesCopyOnWrite(settings, null, singleSet);
                    }

                    SaveAndRefreshDuplicateHider(dh, settings);
                    ok = true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "MultilingualNames: DuplicateHiderBridge.DetachGameFromGroup failed");
                    err = ex.Message;
                }
            });

            errorMessage = err;
            return ok;
        }

        public bool RestoreIgnoredGame(Guid gameId, out string errorMessage)
        {
            errorMessage = null;
            Plugin dh = FindLivePlugin();
            if (dh == null)
            {
                errorMessage = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoDh", "Running DuplicateHider plugin not detected.");
                return false;
            }

            bool ok = false;
            string err = null;
            RunOnUiThread(delegate
            {
                try
                {
                    object settings = GetSettingsObject(dh);
                    if (settings == null)
                    {
                        err = Loc.Get("LOCPlayniteToolkit_Merge_BridgeNoSettings", "Unable to read DuplicateHider settings.");
                        return;
                    }

                    UpdateIgnoredGamesCopyOnWrite(settings, new HashSet<Guid> { gameId }, null);
                    SaveAndRefreshDuplicateHider(dh, settings);
                    ok = true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "MultilingualNames: DuplicateHiderBridge.RestoreIgnoredGame failed");
                    err = ex.Message;
                }
            });

            errorMessage = err;
            return ok;
        }

        private HashSet<Guid> FindGamesThatStillAutoMerge(Plugin dh, IList<Guid> gameIds)
        {
            var result = new HashSet<Guid>();
            if (gameIds == null || gameIds.Count < 2 || _api == null || _api.Database == null || _api.Database.Games == null)
            {
                return result;
            }

            // Compute auto-name key using DuplicateHider's own GetNameFilter + simple fallback
            var byKey = new Dictionary<string, List<Guid>>(StringComparer.OrdinalIgnoreCase);
            object nameFilter = null;
            MethodInfo applyFilterMethod = null;

            try
            {
                MethodInfo getNameFilter = dh.GetType().GetMethod("GetNameFilter", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                if (getNameFilter != null)
                {
                    nameFilter = getNameFilter.Invoke(dh, null);
                    if (nameFilter != null)
                    {
                        applyFilterMethod = nameFilter.GetType().GetMethod("Apply", BindingFlags.Public | BindingFlags.Instance);
                    }
                }
            }
            catch
            {
                nameFilter = null;
            }

            for (int i = 0; i < gameIds.Count; i++)
            {
                Game g = _api.Database.Games.Get(gameIds[i]);
                if (g == null || string.IsNullOrWhiteSpace(g.Name)) continue;

                string key = null;
                if (nameFilter != null && applyFilterMethod != null)
                {
                    try
                    {
                        key = applyFilterMethod.Invoke(nameFilter, new object[] { g.Name }) as string;
                    }
                    catch
                    {
                        key = null;
                    }
                }
                if (string.IsNullOrEmpty(key))
                {
                    key = NameUtils.NormalizeName(g.Name);
                }

                List<Guid> bucket;
                if (!byKey.TryGetValue(key, out bucket))
                {
                    bucket = new List<Guid>();
                    byKey[key] = bucket;
                }
                bucket.Add(gameIds[i]);
            }

            foreach (var kvp in byKey)
            {
                if (kvp.Value.Count >= 2)
                {
                    for (int i = 0; i < kvp.Value.Count; i++)
                    {
                        result.Add(kvp.Value[i]);
                    }
                }
            }

            return result;
        }

        public static bool RemoveGamesFromCustomGroupsCopyOnWrite(object settings, Type cgType, HashSet<Guid> gameIds, bool disbandEntireMatchingGroup)
        {
            PropertyInfo cgProp;
            List<object> workingGroups = SnapshotCustomGroups(settings, out cgProp);
            if (workingGroups == null || gameIds == null || gameIds.Count == 0)
            {
                return false;
            }

            bool changed = false;
            for (int i = workingGroups.Count - 1; i >= 0; i--)
            {
                object cg = workingGroups[i];
                if (cg == null) continue;
                CustomGroupInfo info = ReadCustomGroupInfo(cg);
                if (info.Games.Count == 0) continue;

                var remaining = new List<Guid>(info.Games.Count);
                bool hit = false;
                for (int k = 0; k < info.Games.Count; k++)
                {
                    Guid gid = info.Games[k];
                    if (gameIds.Contains(gid))
                    {
                        hit = true;
                    }
                    else
                    {
                        remaining.Add(gid);
                    }
                }

                if (!hit)
                {
                    continue;
                }

                changed = true;
                if (disbandEntireMatchingGroup || remaining.Count < 2)
                {
                    workingGroups.RemoveAt(i);
                }
                else
                {
                    // Clone into a new CustomGroup instance so existing CustomGroup.Games is never mutated in place
                    Type itemType = cgType ?? cg.GetType();
                    workingGroups[i] = CreateCustomGroup(itemType, info.Id, info.Name, info.ScoreByOrder, remaining);
                }
            }

            if (changed)
            {
                ReplaceCustomGroups(settings, cgProp, cgType, workingGroups);
            }
            return changed;
        }

        private static List<object> SnapshotCustomGroups(object settings, out PropertyInfo cgProp)
        {
            cgProp = settings.GetType().GetProperty("CustomGroups", BindingFlags.Public | BindingFlags.Instance);
            IList cgList = cgProp != null ? cgProp.GetValue(settings, null) as IList : null;
            if (cgList == null)
            {
                return null;
            }

            var snapshot = new List<object>(cgList.Count);
            for (int i = 0; i < cgList.Count; i++)
            {
                snapshot.Add(cgList[i]);
            }
            return snapshot;
        }

        private static void ReplaceCustomGroups(object settings, PropertyInfo cgProp, Type cgType, IList<object> items)
        {
            if (settings == null || cgProp == null || items == null) return;

            Type elemType = cgType;
            if (elemType == null && cgProp.PropertyType.IsGenericType)
            {
                Type[] args = cgProp.PropertyType.GetGenericArguments();
                if (args != null && args.Length == 1) elemType = args[0];
            }

            if (cgProp.CanWrite && elemType != null)
            {
                Type listType = typeof(List<>).MakeGenericType(elemType);
                if (cgProp.PropertyType.IsAssignableFrom(listType))
                {
                    IList replacement = Activator.CreateInstance(listType) as IList;
                    if (replacement != null)
                    {
                        for (int i = 0; i < items.Count; i++)
                        {
                            replacement.Add(items[i]);
                        }
                        cgProp.SetValue(settings, replacement, null);
                        return;
                    }
                }
            }

            // Fallback only if a future DuplicateHider version removes the public setter
            IList existing = cgProp.GetValue(settings, null) as IList;
            if (existing != null)
            {
                existing.Clear();
                for (int i = 0; i < items.Count; i++)
                {
                    existing.Add(items[i]);
                }
            }
        }

        private static object CreateCustomGroup(Type cgType, Guid id, string name, bool scoreByOrder, IList<Guid> games)
        {
            object newCg = Activator.CreateInstance(cgType);
            SetProp(newCg, "Id", id);
            SetProp(newCg, "Name", name);
            SetProp(newCg, "ScoreByOrder", scoreByOrder);

            IList newGamesList = GetProp(newCg, "Games") as IList;
            if (newGamesList != null)
            {
                newGamesList.Clear();
                for (int i = 0; i < games.Count; i++)
                {
                    newGamesList.Add(games[i]);
                }
            }
            else
            {
                SetProp(newCg, "Games", new List<Guid>(games));
            }
            return newCg;
        }

        public static bool UpdateIgnoredGamesCopyOnWrite(object settings, IEnumerable<Guid> toRemove, IEnumerable<Guid> toAdd)
        {
            if (settings == null) return false;
            PropertyInfo prop = settings.GetType().GetProperty("IgnoredGames", BindingFlags.Public | BindingFlags.Instance);
            if (prop == null) return false;

            object current = prop.GetValue(settings, null);
            if (current == null) return false;

            if (prop.CanWrite && prop.PropertyType.IsAssignableFrom(typeof(HashSet<Guid>)))
            {
                var nextSet = new HashSet<Guid>();
                var currentEnum = current as IEnumerable;
                if (currentEnum != null)
                {
                    foreach (object item in currentEnum)
                    {
                        if (item is Guid) nextSet.Add((Guid)item);
                    }
                }

                bool changed = false;
                if (toRemove != null)
                {
                    foreach (Guid gid in toRemove)
                    {
                        if (nextSet.Remove(gid)) changed = true;
                    }
                }
                if (toAdd != null)
                {
                    foreach (Guid gid in toAdd)
                    {
                        if (nextSet.Add(gid)) changed = true;
                    }
                }

                if (changed)
                {
                    prop.SetValue(settings, nextSet, null);
                }
                return changed;
            }

            // Fallback only if setter is absent in a future version
            bool fallbackChanged = false;
            if (toRemove != null)
            {
                MethodInfo remMethod = current.GetType().GetMethod("Remove", new Type[] { typeof(Guid) });
                if (remMethod != null)
                {
                    foreach (Guid gid in toRemove)
                    {
                        object res = remMethod.Invoke(current, new object[] { gid });
                        if (res is bool && (bool)res) fallbackChanged = true;
                    }
                }
            }
            if (toAdd != null)
            {
                MethodInfo addMethod = current.GetType().GetMethod("Add", new Type[] { typeof(Guid) });
                if (addMethod != null)
                {
                    foreach (Guid gid in toAdd)
                    {
                        object res = addMethod.Invoke(current, new object[] { gid });
                        if (res is bool && (bool)res) fallbackChanged = true;
                    }
                }
            }
            return fallbackChanged;
        }

        private static void SaveAndRefreshDuplicateHider(Plugin dh, object settings)
        {
            // 1. SavePluginSettings<T>(settings) on Plugin base class
            MethodInfo saveGeneric = typeof(Plugin).GetMethod("SavePluginSettings", BindingFlags.Public | BindingFlags.Instance);
            if (saveGeneric != null && saveGeneric.IsGenericMethodDefinition)
            {
                MethodInfo boundSave = saveGeneric.MakeGenericMethod(settings.GetType());
                boundSave.Invoke(dh, new object[] { settings });
            }

            // 2. Trigger DuplicateHider's exact live refresh pipeline: Settings_OnSettingsChanged(settings, settings)
            MethodInfo onChanged = dh.GetType().GetMethod("Settings_OnSettingsChanged", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (onChanged != null)
            {
                onChanged.Invoke(dh, new object[] { settings, settings });
                return;
            }

            // Fallback if method name changes in a future DuplicateHider version
            MethodInfo updateIndex = dh.GetType().GetMethod("UpdateIndex", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (updateIndex != null)
            {
                updateIndex.Invoke(dh, null);
            }
        }

        private string ResolveFallbackGroupTitle(IList<Guid> ids)
        {
            if (_api != null && _api.Database != null && _api.Database.Games != null)
            {
                for (int i = 0; i < ids.Count; i++)
                {
                    Game g = _api.Database.Games.Get(ids[i]);
                    if (g != null && !string.IsNullOrWhiteSpace(g.Name))
                    {
                        return g.Name.Trim();
                    }
                }
            }
            return "Merged Group";
        }

        private class CustomGroupInfo
        {
            public Guid Id;
            public string Name;
            public bool ScoreByOrder;
            public List<Guid> Games = new List<Guid>();
        }

        private static CustomGroupInfo ReadCustomGroupInfo(object cg)
        {
            var info = new CustomGroupInfo();
            object idObj = GetProp(cg, "Id");
            if (idObj is Guid) info.Id = (Guid)idObj;
            info.Name = GetProp(cg, "Name") as string;
            object sboObj = GetProp(cg, "ScoreByOrder");
            if (sboObj is bool) info.ScoreByOrder = (bool)sboObj;
            IEnumerable gamesEnum = GetProp(cg, "Games") as IEnumerable;
            if (gamesEnum != null)
            {
                foreach (object item in gamesEnum)
                {
                    if (item is Guid) info.Games.Add((Guid)item);
                }
            }
            return info;
        }

        private static object GetProp(object target, string name)
        {
            if (target == null) return null;
            PropertyInfo p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            return p != null ? p.GetValue(target, null) : null;
        }

        private static void SetProp(object target, string name, object value)
        {
            if (target == null) return;
            PropertyInfo p = target.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
            if (p != null && p.CanWrite)
            {
                p.SetValue(target, value, null);
            }
        }

        private static void RunOnUiThread(Action action)
        {
            Application app = Application.Current;
            if (app != null && app.Dispatcher != null && !app.Dispatcher.CheckAccess())
            {
                app.Dispatcher.Invoke(action);
            }
            else
            {
                action();
            }
        }
    }
}
