using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public static class PsnTrophyStrictMatchPatcher
    {
        private const string HarmonyId = "io.playnitetoolkit.psntrophystrictmatch";
        private const string TargetAssemblyName = "PlayniteAchievements";
        private const string TargetTypeName = "PlayniteAchievements.Providers.PSN.PsnScanner";
        private const string TargetMethodName = "ResolveByNameAsync";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly object PatchLock = new object();

        private static Harmony _harmony;
        private static object _cachedNullResultTask;
        private static bool _patched;
        private static volatile bool _enabled = true;
        private static string _patchedAssemblyInfo;
        private static string _lastError;
        private static int _blockedCount;

        public static bool Enabled
        {
            get { return _enabled; }
        }

        public static void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            if (enabled)
            {
                TryPatchLoadedAssemblies();
            }
        }

        public static void OnAssemblyLoaded(Assembly loadedAssembly)
        {
            if (loadedAssembly == null || !_enabled)
            {
                return;
            }

            try
            {
                string name = loadedAssembly.GetName().Name;
                if (string.Equals(name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    TryPatchAssembly(loadedAssembly);
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[PlayniteToolkit:PsnStrict] OnAssemblyLoaded error.");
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

            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                Assembly asm = loaded[i];
                try
                {
                    if (string.Equals(asm.GetName().Name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        return TryPatchAssembly(asm);
                    }
                }
                catch
                {
                    // Ignore dynamic or inaccessible assemblies.
                }
            }

            return false;
        }

        public static bool TryPatchAssembly(Assembly paAsm)
        {
            if (paAsm == null)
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
                    Type scannerType = paAsm.GetType(TargetTypeName, false);
                    if (scannerType == null)
                    {
                        Logger.Info("[PlayniteToolkit:PsnStrict] Type '" + TargetTypeName + "' not found; skipping patch safely.");
                        return false;
                    }

                    MethodInfo targetMethod = scannerType.GetMethod(
                        TargetMethodName,
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    if (targetMethod == null)
                    {
                        Logger.Info("[PlayniteToolkit:PsnStrict] Method '" + TargetMethodName + "' not found; skipping patch safely.");
                        return false;
                    }

                    Type returnType = targetMethod.ReturnType;
                    if (!returnType.IsGenericType || returnType.GetGenericTypeDefinition() != typeof(Task<>))
                    {
                        _lastError = "Unexpected return type on " + TargetMethodName + ": " + returnType.FullName;
                        Logger.Warn("[PlayniteToolkit:PsnStrict] " + _lastError);
                        return false;
                    }

                    Type innerResultType = returnType.GetGenericArguments()[0];
                    MethodInfo fromResultMethod = typeof(Task)
                        .GetMethod("FromResult", BindingFlags.Public | BindingFlags.Static)
                        .MakeGenericMethod(innerResultType);
                    _cachedNullResultTask = fromResultMethod.Invoke(null, new object[] { null });

                    MethodInfo prefixMethod = typeof(PsnTrophyStrictMatchPatcher)
                        .GetMethod("ResolveByNamePrefix", BindingFlags.Static | BindingFlags.NonPublic);

                    _harmony = new Harmony(HarmonyId);
                    _harmony.Patch(targetMethod, new HarmonyMethod(prefixMethod));

                    _patched = true;
                    _lastError = null;
                    _patchedAssemblyInfo = paAsm.GetName().Name + " (" + paAsm.Location + ")";
                    Logger.Info("[PlayniteToolkit:PsnStrict] Patched " + TargetTypeName + "." + TargetMethodName + " (enabled=" + _enabled + ").");
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Logger.Error(ex, "[PlayniteToolkit:PsnStrict] Failed to apply Harmony patch to " + TargetTypeName + "." + TargetMethodName);
                    return false;
                }
            }
        }

        private static bool ResolveByNamePrefix(object[] __args, ref object __result)
        {
            if (!_enabled)
            {
                return true;
            }

            Interlocked.Increment(ref _blockedCount);
            string gameName = string.Empty;
            if (__args != null)
            {
                for (int i = 0; i < __args.Length; i++)
                {
                    string s = __args[i] as string;
                    if (s != null)
                    {
                        gameName = s;
                        break;
                    }
                }
            }

            Logger.Info("[PlayniteToolkit:PsnStrict] Blocked PSN name-search fallback for '" + gameName + "' (strict npTitleId matching active).");
            __result = _cachedNullResultTask;
            return false;
        }

        public static int GetBlockedCount()
        {
            return Thread.VolatileRead(ref _blockedCount);
        }

        public static bool IsPatched()
        {
            lock (PatchLock)
            {
                return _patched;
            }
        }

        public static string GetStatusSummary(bool detailed)
        {
            lock (PatchLock)
            {
                if (!_enabled)
                {
                    return detailed
                        ? Loc.Get("LOCPlayniteToolkit_Patcher_DisabledDetail", "Status: Disabled (re-enable in Playnite Settings → Extensions → Playnite Toolkit)")
                        : Loc.Get("LOCPlayniteToolkit_Patcher_DisabledShort", "Disabled");
                }

                if (_patched)
                {
                    int blocked = Thread.VolatileRead(ref _blockedCount);
                    if (!detailed)
                    {
                        return Loc.Format("LOCPlayniteToolkit_Patcher_PsnShort", "Active · Blocked {0} name fallback(s)", blocked);
                    }
                    return Loc.Format(
                        "LOCPlayniteToolkit_Patcher_PsnDetail",
                        "Status: Active\nTarget method: {0}\nTarget assembly: {1}\nName fallbacks blocked this session: {2}\n\nOnly exact PSN npTitleId lookups and manual NPWR overrides are allowed.",
                        TargetTypeName + "." + TargetMethodName,
                        _patchedAssemblyInfo ?? TargetAssemblyName,
                        blocked);
                }

                if (!string.IsNullOrEmpty(_lastError))
                {
                    return Loc.Format("LOCPlayniteToolkit_Patcher_ErrorFormat", "Inactive (error): {0}", _lastError);
                }

                return detailed
                    ? Loc.Get("LOCPlayniteToolkit_Patcher_NotDetectedDetail", "Status: PlayniteAchievements not detected or target method changed (safely skipped).")
                    : Loc.Get("LOCPlayniteToolkit_Patcher_NotDetectedShort", "Waiting / PlayniteAchievements not detected");
            }
        }

        public static void Unpatch()
        {
            lock (PatchLock)
            {
                if (_harmony != null)
                {
                    try
                    {
                        _harmony.UnpatchAll(HarmonyId);
                    }
                    catch (Exception ex)
                    {
                        Logger.Debug(ex, "[PlayniteToolkit:PsnStrict] Error during UnpatchAll.");
                    }
                    _harmony = null;
                }
                _patched = false;
                _cachedNullResultTask = null;
            }
        }
    }
}
