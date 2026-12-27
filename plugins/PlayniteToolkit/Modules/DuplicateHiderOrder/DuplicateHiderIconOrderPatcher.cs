using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using HarmonyLib;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public static class DuplicateHiderIconOrderPatcher
    {
        private const string HarmonyId = "io.playnitetoolkit.dhiconorder";
        private const string TargetAssemblyName = "DuplicateHider";
        private const string SourceSelectorTypeName = "DuplicateHider.Controls.SourceSelector";
        private const string DhContentControlTypeName = "DuplicateHider.Controls.DHContentControl";

        private static readonly Guid PsnPluginId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71");
        private static readonly Guid XboxPluginId = new Guid("7e4fbb5e-2ae3-48d4-8ba0-6b30e7a4e287");
        private static readonly Guid SteamPluginId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");
        private static readonly Guid EpicPluginId = new Guid("00000002-dbd1-46c6-b5d0-b1ba559d10e4");
        private static readonly Guid GogPluginId = new Guid("aebe8b7c-6dc3-4a66-af31-e7375c6b5e9e");

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly object PatchLock = new object();

        private static Harmony _harmony;
        private static bool _patched;
        private static Type _sourceSelectorType;
        private static PropertyInfo _sourceSelectorCurrentProp;
        private static MethodInfo _sourceSelectorUpdateMethod;
        private static volatile bool _enabled = true;
        private static volatile bool _disableDoubleClickLaunch = true;

        public static bool Enabled
        {
            get { return _enabled; }
        }

        public static bool DisableDoubleClickLaunch
        {
            get { return _disableDoubleClickLaunch; }
        }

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

        public static void SetEnabled(bool enabled)
        {
            Configure(enabled, _disableDoubleClickLaunch);
        }

        public static void Configure(bool groupSamePlatformIcons, bool disableDoubleClickLaunch)
        {
            _enabled = groupSamePlatformIcons;
            _disableDoubleClickLaunch = disableDoubleClickLaunch;
            if (groupSamePlatformIcons || disableDoubleClickLaunch)
            {
                TryPatchLoadedAssemblies();
            }
        }

        public static void OnAssemblyLoaded(Assembly assembly)
        {
            if (assembly == null)
            {
                return;
            }

            try
            {
                AssemblyName name = assembly.GetName();
                if (name != null && string.Equals(name.Name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    TryPatchAssembly(assembly);
                }
            }
            catch
            {
            }
        }

        public static bool TryPatchLoadedAssemblies()
        {
            lock (PatchLock)
            {
                if (_patched)
                {
                    return true;
                }
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null)
                {
                    continue;
                }
                try
                {
                    AssemblyName name = asm.GetName();
                    if (name != null && string.Equals(name.Name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        return TryPatchAssembly(asm);
                    }
                }
                catch
                {
                }
            }

            return false;
        }

        public static bool TryPatchAssembly(Assembly assembly)
        {
            if (assembly == null)
            {
                return false;
            }

            lock (PatchLock)
            {
                if (_patched)
                {
                    return true;
                }

                try
                {
                    Type selectorType = assembly.GetType(SourceSelectorTypeName, false);
                    Type contentType = assembly.GetType(DhContentControlTypeName, false);
                    if (selectorType == null && contentType == null)
                    {
                        return false;
                    }

                    const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                    MethodInfo postfix = typeof(DuplicateHiderIconOrderPatcher).GetMethod(
                        "GetGamesPostfix",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (postfix == null)
                    {
                        return false;
                    }

                    var harmony = new Harmony(HarmonyId);
                    int patchedCount = 0;

                    if (selectorType != null)
                    {
                        MethodInfo getGames = selectorType.GetMethod("GetGames", flags, null, new Type[] { typeof(Game) }, null);
                        if (getGames != null)
                        {
                            harmony.Patch(getGames, null, new HarmonyMethod(postfix));
                            patchedCount++;
                            _sourceSelectorType = selectorType;
                            _sourceSelectorCurrentProp = selectorType.GetProperty("Current", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                            _sourceSelectorUpdateMethod = selectorType.GetMethod("UpdateGameSourceIcons", flags, null, new Type[] { typeof(Game) }, null);
                        }

                        const BindingFlags staticFlags = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
                        MethodInfo dblClick = selectorType.GetMethod(
                            "Bt_MouseDoubleClick",
                            staticFlags,
                            null,
                            new Type[] { typeof(object), typeof(MouseButtonEventArgs) },
                            null);
                        if (dblClick != null)
                        {
                            MethodInfo dblPrefix = typeof(DuplicateHiderIconOrderPatcher).GetMethod(
                                "BtMouseDoubleClickPrefix",
                                BindingFlags.Static | BindingFlags.NonPublic);
                            if (dblPrefix != null)
                            {
                                harmony.Patch(dblClick, new HarmonyMethod(dblPrefix));
                                patchedCount++;
                            }
                        }
                    }

                    if (contentType != null)
                    {
                        MethodInfo ccGetGames = contentType.GetMethod("GetGames", flags, null, new Type[] { typeof(Game) }, null);
                        if (ccGetGames != null)
                        {
                            harmony.Patch(ccGetGames, null, new HarmonyMethod(postfix));
                            patchedCount++;
                        }
                    }

                    if (patchedCount > 0)
                    {
                        _harmony = harmony;
                        _patched = true;
                        Logger.Info("[PlayniteToolkit:DHIconOrder] Patched " + patchedCount + " DuplicateHider GetGames method(s) for same-platform icon grouping.");
                        return true;
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit:DHIconOrder] Failed to patch DuplicateHider icon ordering.");
                }

                return false;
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
                _sourceSelectorType = null;
                _sourceSelectorCurrentProp = null;
                _sourceSelectorUpdateMethod = null;
            }
        }

        private static bool BtMouseDoubleClickPrefix(object[] __args)
        {
            if (!_disableDoubleClickLaunch)
            {
                return true;
            }

            // Swallow the double-click event completely so it neither runs ListData.LaunchCommand
            // nor bubbles up to Playnite's GameListItem double-click launch handler.
            if (__args != null && __args.Length >= 2)
            {
                RoutedEventArgs routed = __args[1] as RoutedEventArgs;
                if (routed != null)
                {
                    routed.Handled = true;
                }
            }
            return false;
        }

        private static void GetGamesPostfix(ref IEnumerable<Game> __result)
        {
            if (!_enabled || __result == null)
            {
                return;
            }

            try
            {
                __result = ClusterByPlatformFamily(__result);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:DHIconOrder] Failed clustering DuplicateHider icon order.");
            }
        }

        /// <summary>
        /// Stable O(n) clustering by platform/storefront ecosystem:
        /// - Keeps element [0] (the preferred primary copy) at index 0.
        /// - Keeps ecosystem blocks in their first-seen DuplicateHider priority order.
        /// - Keeps copies within each ecosystem in their existing DuplicateHider priority order.
        /// - Guarantees no other platform is ever inserted between copies of the same ecosystem
        ///   (e.g. [PS5, Steam, PS4] -> [PS5, PS4, Steam]; [Xbox XPA, Steam, Xbox PC] -> [Xbox XPA, Xbox PC, Steam]).
        /// </summary>
        public static List<Game> ClusterByPlatformFamily(IEnumerable<Game> games)
        {
            var list = new List<Game>();
            if (games == null)
            {
                return list;
            }

            foreach (Game g in games)
            {
                if (g != null)
                {
                    list.Add(g);
                }
            }

            if (list.Count <= 2)
            {
                return list;
            }

            var familyOrder = new List<string>();
            var buckets = new Dictionary<string, List<Game>>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < list.Count; i++)
            {
                Game g = list[i];
                string family = GetPlatformFamilyKey(g);
                List<Game> bucket;
                if (!buckets.TryGetValue(family, out bucket))
                {
                    bucket = new List<Game>();
                    buckets[family] = bucket;
                    familyOrder.Add(family);
                }
                bucket.Add(g);
            }

            var clustered = new List<Game>(list.Count);
            for (int i = 0; i < familyOrder.Count; i++)
            {
                clustered.AddRange(buckets[familyOrder[i]]);
            }
            return clustered;
        }

        public static string GetPlatformFamilyKey(Game game)
        {
            if (game == null)
            {
                return "other";
            }

            // 1. Source name first so visual icons (e.g. Xbox PC + Xbox Series, or PlayStation + PlayStation Plus) always cluster together.
            string src = (game.Source != null && !string.IsNullOrWhiteSpace(game.Source.Name))
                ? game.Source.Name.Trim().ToLowerInvariant()
                : string.Empty;

            if (!string.IsNullOrEmpty(src))
            {
                if (src.Contains("playstation") || src == "psn" || src.StartsWith("ps ") || src == "ps+" || src == "ps plus")
                {
                    return "family:playstation";
                }
                if (src.Contains("xbox") || src.Contains("microsoft store") || src.Contains("game pass"))
                {
                    return "family:xbox";
                }
                if (src == "steam" || src.Contains("steam"))
                {
                    return "family:steam";
                }
                if (src.Contains("epic"))
                {
                    return "family:epic";
                }
                if (src == "gog" || src.Contains("gog"))
                {
                    return "family:gog";
                }
                if (src.Contains("nintendo") || src.Contains("switch"))
                {
                    return "family:nintendo";
                }
                if (src.Contains("ubisoft") || src.Contains("uplay"))
                {
                    return "family:ubisoft";
                }
                if (src == "ea" || src.StartsWith("ea ") || src.Contains("ea app") || src == "origin")
                {
                    return "family:ea";
                }
            }

            // 2. Known library PluginId fallback (works even if Source was cleared or renamed)
            if (game.PluginId == PsnPluginId)
            {
                return "family:playstation";
            }
            if (game.PluginId == XboxPluginId)
            {
                return "family:xbox";
            }
            if (game.PluginId == SteamPluginId)
            {
                return "family:steam";
            }
            if (game.PluginId == EpicPluginId)
            {
                return "family:epic";
            }
            if (game.PluginId == GogPluginId)
            {
                return "family:gog";
            }

            // 3. Platform fallback (manual / emulated console entries without a library source)
            if (game.Platforms != null && game.Platforms.Count > 0)
            {
                for (int i = 0; i < game.Platforms.Count; i++)
                {
                    Platform p = game.Platforms[i];
                    if (p == null) continue;
                    string pName = (p.Name ?? string.Empty).Trim().ToLowerInvariant();
                    string pSpec = (p.SpecificationId ?? string.Empty).Trim().ToLowerInvariant();
                    if (pName.Contains("playstation") || pSpec.Contains("playstation") || pSpec.StartsWith("sony_ps"))
                    {
                        return "family:playstation";
                    }
                    if (pName.Contains("xbox") || pSpec.Contains("xbox"))
                    {
                        return "family:xbox";
                    }
                    if (pName.Contains("nintendo") || pSpec.Contains("nintendo") || pName.Contains("switch"))
                    {
                        return "family:nintendo";
                    }
                }
            }

            if (!string.IsNullOrEmpty(src))
            {
                return "source:" + src;
            }
            if (game.SourceId != Guid.Empty)
            {
                return "sourceid:" + game.SourceId.ToString("N");
            }
            if (game.PluginId != Guid.Empty)
            {
                return "plugin:" + game.PluginId.ToString("N");
            }
            if (game.Platforms != null && game.Platforms.Count > 0 && game.Platforms[0] != null)
            {
                string firstPlat = (game.Platforms[0].Name ?? game.Platforms[0].Id.ToString("N")).Trim().ToLowerInvariant();
                return "plat:" + firstPlat;
            }

            return "other";
        }

        public static void RefreshLiveSourceSelectors()
        {
            Type selectorType = _sourceSelectorType;
            PropertyInfo currentProp = _sourceSelectorCurrentProp;
            MethodInfo updateMethod = _sourceSelectorUpdateMethod;
            if (selectorType == null || currentProp == null || updateMethod == null)
            {
                return;
            }

            Application app = Application.Current;
            if (app == null || app.Dispatcher == null)
            {
                return;
            }

            Action work = delegate
            {
                try
                {
                    foreach (Window win in app.Windows)
                    {
                        if (win == null) continue;
                        RefreshSelectorsInVisualTree(win, selectorType, currentProp, updateMethod);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Debug(ex, "[PlayniteToolkit:DHIconOrder] RefreshLiveSourceSelectors failed.");
                }
            };

            if (app.Dispatcher.CheckAccess())
            {
                work();
            }
            else
            {
                app.Dispatcher.BeginInvoke(work);
            }
        }

        private static void RefreshSelectorsInVisualTree(
            DependencyObject root,
            Type selectorType,
            PropertyInfo currentProp,
            MethodInfo updateMethod)
        {
            if (root == null)
            {
                return;
            }

            if (selectorType.IsInstanceOfType(root))
            {
                try
                {
                    Game cur = currentProp.GetValue(root, null) as Game;
                    if (cur != null)
                    {
                        updateMethod.Invoke(root, new object[] { cur });
                    }
                }
                catch
                {
                }
                return;
            }

            int count = VisualTreeHelper.GetChildrenCount(root);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(root, i);
                if (child != null)
                {
                    RefreshSelectorsInVisualTree(child, selectorType, currentProp, updateMethod);
                }
            }
        }
    }
}
