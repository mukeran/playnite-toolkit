using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using HarmonyLib;
using Playnite.SDK;
using Playnite.SDK.Plugins;

namespace PlayniteToolkit
{
    /// <summary>
    /// Suppresses PlayStationLibrary_Builtin's hardcoded "This will NOT work" install popup
    /// when PlayniteToolkit's PS5 Remote Control module is enabled, allowing Playnite's native
    /// Install button to seamlessly invoke PlayniteToolkit's Ps5InstallController.
    /// </summary>
    public static class PsnLibraryInstallPatcher
    {
        private const string HarmonyId = "io.playnitetoolkit.psninstall";
        private const string TargetAssemblyName = "PSNLibrary";
        private const string TargetTypeName = "PSNLibrary.PSNLibrary";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly object PatchLock = new object();

        private static Harmony _harmony;
        private static bool _patched;
        private static volatile bool _enabled = true;
        private static int _suppressedCount;

        public static bool Enabled
        {
            get { return _enabled; }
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

        public static int SuppressedCount
        {
            get { return _suppressedCount; }
        }

        public static void SetEnabled(bool enabled)
        {
            _enabled = enabled;
            if (enabled)
            {
                TryPatchLoadedAssemblies();
            }
        }

        public static void OnAssemblyLoaded(Assembly assembly)
        {
            if (assembly == null) return;
            try
            {
                AssemblyName an = assembly.GetName();
                if (an != null && string.Equals(an.Name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                {
                    TryPatchAssembly(assembly);
                }
            }
            catch { }
        }

        public static bool TryPatchLoadedAssemblies()
        {
            lock (PatchLock)
            {
                if (_patched) return true;
            }

            Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < assemblies.Length; i++)
            {
                Assembly asm = assemblies[i];
                if (asm == null) continue;
                try
                {
                    AssemblyName an = asm.GetName();
                    if (an != null && string.Equals(an.Name, TargetAssemblyName, StringComparison.OrdinalIgnoreCase))
                    {
                        return TryPatchAssembly(asm);
                    }
                }
                catch { }
            }
            return false;
        }

        public static bool TryPatchAssembly(Assembly assembly)
        {
            if (assembly == null) return false;

            lock (PatchLock)
            {
                if (_patched) return true;

                try
                {
                    Type psnType = assembly.GetType(TargetTypeName, false);
                    if (psnType == null) return false;

                    MethodInfo target = psnType.GetMethod(
                        "GetInstallActions",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly,
                        null,
                        new Type[] { typeof(GetInstallActionsArgs) },
                        null);
                    if (target == null) return false;

                    MethodInfo prefix = typeof(PsnLibraryInstallPatcher).GetMethod(
                        "GetInstallActionsPrefix",
                        BindingFlags.Static | BindingFlags.NonPublic);
                    if (prefix == null) return false;

                    var harmony = new Harmony(HarmonyId);
                    harmony.Patch(target, new HarmonyMethod(prefix));
                    _harmony = harmony;
                    _patched = true;
                    Logger.Info("[PlayniteToolkit:PS5] Patched PSNLibrary.GetInstallActions to enable native PS5 remote installation.");
                    return true;
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[PlayniteToolkit:PS5] Failed to patch PSNLibrary.GetInstallActions.");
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

        private static bool GetInstallActionsPrefix(GetInstallActionsArgs args, ref IEnumerable<InstallController> __result)
        {
            if (!_enabled)
            {
                return true;
            }

            if (args != null && args.Game != null && Ps5Service.IsSupportedPsnConsoleGame(args.Game))
            {
                System.Threading.Interlocked.Increment(ref _suppressedCount);
                __result = Enumerable.Empty<InstallController>();
                return false;
            }

            return true;
        }
    }
}
