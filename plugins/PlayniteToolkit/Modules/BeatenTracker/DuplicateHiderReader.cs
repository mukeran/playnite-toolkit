using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    public sealed class DuplicateHiderReader
    {
        public static readonly Guid DuplicateHiderId = new Guid("382f8003-8ed0-4e47-ae93-05b43c9c6c32");
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly IPlayniteAPI _api;

        public DuplicateHiderReader(IPlayniteAPI api)
        {
            _api = api;
        }

        public Dictionary<Guid, List<Guid>> GetMergedGroupSiblings()
        {
            var result = new Dictionary<Guid, List<Guid>>();
            if (_api == null || _api.Addons == null || _api.Addons.Plugins == null)
            {
                return result;
            }

            try
            {
                Plugin dh = null;
                foreach (Plugin p in _api.Addons.Plugins)
                {
                    if (p != null && p.Id == DuplicateHiderId)
                    {
                        dh = p;
                        break;
                    }
                }
                if (dh == null)
                {
                    return result;
                }

                Type dhType = dh.GetType();
                PropertyInfo indexProp = dhType.GetProperty("Index", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                FieldInfo indexField = dhType.GetField("Index", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                object indexObj = indexProp != null ? indexProp.GetValue(dh, null) : (indexField != null ? indexField.GetValue(dh) : null);

                IDictionary dict = indexObj as IDictionary;
                if (dict != null)
                {
                    foreach (DictionaryEntry entry in dict)
                    {
                        IEnumerable valEnum = entry.Value as IEnumerable;
                        if (valEnum == null)
                        {
                            continue;
                        }
                        var groupIds = new List<Guid>();
                        foreach (object item in valEnum)
                        {
                            if (item is Guid)
                            {
                                Guid gid = (Guid)item;
                                if (!groupIds.Contains(gid))
                                {
                                    groupIds.Add(gid);
                                }
                            }
                        }

                        if (groupIds.Count > 1)
                        {
                            for (int i = 0; i < groupIds.Count; i++)
                            {
                                Guid member = groupIds[i];
                                List<Guid> existing;
                                if (!result.TryGetValue(member, out existing))
                                {
                                    existing = new List<Guid>();
                                    result[member] = existing;
                                }
                                for (int j = 0; j < groupIds.Count; j++)
                                {
                                    if (!existing.Contains(groupIds[j]))
                                    {
                                        existing.Add(groupIds[j]);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[AutoBeatenTracker] Failed reading DuplicateHider groups.");
            }

            return result;
        }
    }
}
