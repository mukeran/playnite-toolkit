using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Controls;
using System.Windows.Input;
using Newtonsoft.Json.Linq;
using Playnite.SDK.Models;
using Playnite.SDK.Plugins;
using Xunit;

namespace PlayniteToolkit.Tests
{
    /// <summary>
    /// Optional integration tests that run against locally installed Playnite add-ons and
    /// read-only local sessions when available, and return cleanly on CI / fresh machines.
    /// </summary>
    [Trait("Category", "Live")]
    public sealed class LivePlayniteIntegrationTests : IDisposable
    {
        private readonly string _playniteDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Playnite");
        private readonly string _playniteInstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Playnite");
        private readonly string _tempDir;

        public LivePlayniteIntegrationTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "PlayniteToolkit_LiveTests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            PsnTrophyStrictMatchPatcher.Unpatch();
            TrueGamingThrottlePatcher.Unpatch();
            DuplicateHiderIconOrderPatcher.Unpatch();
            PsnLibraryInstallPatcher.Unpatch();
            try
            {
                if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
            }
            catch { }
        }

        private string FindLocalExtensionDll(string dllName)
        {
            string extRoot = Path.Combine(_playniteDataDir, "Extensions");
            if (!Directory.Exists(extRoot)) return null;
            return Directory.GetFiles(extRoot, dllName, SearchOption.AllDirectories).FirstOrDefault();
        }

        [Fact]
        public async Task PsnTrophyStrictMatch_PatchesInstalledPlayniteAchievements()
        {
            string paDll = FindLocalExtensionDll("PlayniteAchievements.dll");
            if (string.IsNullOrEmpty(paDll)) return;

            Assembly paAsm = Assembly.LoadFrom(paDll);
            PsnTrophyStrictMatchPatcher.SetEnabled(true);
            Assert.True(PsnTrophyStrictMatchPatcher.TryPatchAssembly(paAsm));

            Type scannerType = paAsm.GetType("PlayniteAchievements.Providers.PSN.PsnScanner");
            object scanner = FormatterServices.GetUninitializedObject(scannerType);
            MethodInfo resolveMethod = scannerType.GetMethod("ResolveByNameAsync", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            ParameterInfo[] parms = resolveMethod.GetParameters();
            object[] args = new object[parms.Length];
            for (int i = 0; i < parms.Length; i++)
            {
                if (parms[i].ParameterType == typeof(string)) args[i] = "Cyberpunk 2077";
                else if (parms[i].ParameterType == typeof(CancellationToken)) args[i] = CancellationToken.None;
            }

            long before = PsnTrophyStrictMatchPatcher.GetBlockedCount();
            Task task = (Task)resolveMethod.Invoke(scanner, args);
            await task;
            object result = task.GetType().GetProperty("Result").GetValue(task, null);
            Assert.Null(result);
            Assert.Equal(before + 1, PsnTrophyStrictMatchPatcher.GetBlockedCount());

            PsnTrophyStrictMatchPatcher.SetEnabled(false);
            Assert.False(PsnTrophyStrictMatchPatcher.Enabled);
        }

        [Fact]
        public void TrueGamingThrottle_PatchesInstalledPlayniteAchievements()
        {
            string paDll = FindLocalExtensionDll("PlayniteAchievements.dll");
            if (string.IsNullOrEmpty(paDll)) return;

            Assembly paAsm = Assembly.LoadFrom(paDll);
            TrueGamingThrottlePatcher.Configure(true, 1500, 3, 3, true, true, true);
            Assert.True(TrueGamingThrottlePatcher.TryPatchAssembly(paAsm));

            const BindingFlags bf = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
            Type siteType = paAsm.GetType("PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingSite");
            Array lookupNow = (Array)siteType.GetField("LookupOrder", bf).GetValue(null);
            Assert.Equal(2, lookupNow.Length);

            TrueGamingThrottlePatcher.Configure(false, 1500, 3, 3, true, false, true, true);
            Array lookupRestored = (Array)siteType.GetField("LookupOrder", bf).GetValue(null);
            Assert.Equal(3, lookupRestored.Length);
        }

        [Fact]
        public void DuplicateHiderIconOrder_PatchesInstalledDuplicateHider()
        {
            string dhDll = FindLocalExtensionDll("DuplicateHider.dll");
            if (string.IsNullOrEmpty(dhDll)) return;

            StaTestRunner.Run(() =>
            {
                Assembly dhAsm = Assembly.LoadFrom(dhDll);
                DuplicateHiderIconOrderPatcher.Configure(true, true);
                Assert.True(DuplicateHiderIconOrderPatcher.TryPatchAssembly(dhAsm));

                Type ssType = dhAsm.GetType("DuplicateHider.Controls.SourceSelector");
                MethodInfo dblMethod = ssType.GetMethod("Bt_MouseDoubleClick", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                var cc = new ContentControl();
                var mArgs = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Control.MouseDoubleClickEvent,
                    Handled = false
                };
                dblMethod.Invoke(null, new object[] { cc, mArgs });
                Assert.True(mArgs.Handled);

                DuplicateHiderIconOrderPatcher.Configure(false, false);
                var mArgs2 = new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                {
                    RoutedEvent = Control.MouseDoubleClickEvent,
                    Handled = false
                };
                dblMethod.Invoke(null, new object[] { cc, mArgs2 });
                Assert.False(mArgs2.Handled);
            });
        }

        [Fact]
        public void PsnLibraryInstallPatcher_SuppressesInstalledPsnLibraryPopup()
        {
            string psnDll = FindLocalExtensionDll("PSNLibrary.dll");
            if (string.IsNullOrEmpty(psnDll)) return;

            Assembly psnAsm = Assembly.LoadFrom(psnDll);
            PsnLibraryInstallPatcher.SetEnabled(true);
            Assert.True(PsnLibraryInstallPatcher.TryPatchAssembly(psnAsm));

            Type psnLibType = psnAsm.GetType("PSNLibrary.PSNLibrary");
            object psnInst = FormatterServices.GetUninitializedObject(psnLibType);
            MethodInfo getInstM = psnLibType.GetMethod("GetInstallActions", BindingFlags.Instance | BindingFlags.Public);
            var gPs5 = new Game("Test PS5") { PluginId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71"), GameId = "PPSA06020_00" };
            var instArgs = new GetInstallActionsArgs { Game = gPs5 };

            int before = PsnLibraryInstallPatcher.SuppressedCount;
            var controllers = ((IEnumerable<InstallController>)getInstM.Invoke(psnInst, new object[] { instArgs })).ToList();
            Assert.Empty(controllers);
            Assert.Equal(before + 1, PsnLibraryInstallPatcher.SuppressedCount);
        }

        [Fact]
        public void WinConditionScanner_ReadsLocalAchievementCacheIfPresent()
        {
            string dbPath = SqliteWinConditionReader.ResolveAchievementCachePath(Path.Combine(_playniteDataDir, "ExtensionsData"));
            if (string.IsNullOrEmpty(dbPath) || !File.Exists(dbPath) || !Directory.Exists(_playniteInstallDir)) return;

            WinConditionScanResult strict = SqliteWinConditionReader.ScanDatabase(dbPath, _playniteInstallDir, false);
            WinConditionScanResult withFallback = SqliteWinConditionReader.ScanDatabase(dbPath, _playniteInstallDir, true);

            Assert.True(withFallback.DatabaseFound);
            Assert.True(string.IsNullOrEmpty(withFallback.ErrorMessage), withFallback.ErrorMessage);
            Assert.Equal(strict.UnlockedHitsByGame.Count + withFallback.GamesWithProgressionFallbackCount, withFallback.UnlockedHitsByGame.Count);
        }

        [Fact]
        public async Task Ps5Cloud_ReadOnlyLiveProbe_JwtIncludesDeviceTypeAndCanV2Works()
        {
            string extData = Path.Combine(_playniteDataDir, "ExtensionsData");
            var secStore = new Ps5SecretStore(_tempDir);
            var auth = new PsnAuthProvider(extData, secStore);
            if (!auth.HasCredentialSource()) return;

            string token = await auth.GetAccessTokenAsync(true, CancellationToken.None);
            string payloadB64 = token.Split('.')[1].Replace('-', '+').Replace('_', '/');
            while ((payloadB64.Length % 4) != 0) payloadB64 += "=";
            JObject claims = JObject.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payloadB64)));
            JToken dt = claims.GetValue("device_type");
            Assert.NotNull(dt);
            Assert.False(string.IsNullOrWhiteSpace(dt.ToString()));

            var cloud = new Ps5CloudClient(auth, _tempDir);
            List<Ps5DeviceInfo> devs = await cloud.GetDevicesAsync(CancellationToken.None);
            Assert.NotEmpty(devs);
            Assert.True(devs[0].SupportsCloudCommands);
            Assert.NotEmpty(devs[0].StorageDrives);
        }
    }
}
