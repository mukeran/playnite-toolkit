using System;
using System.Collections.Generic;
using System.IO;
using Playnite.SDK.Models;
using Xunit;

namespace PlayniteToolkit.Tests
{
    public sealed class Ps5ControlTests : IDisposable
    {
        private readonly string _tempDir;

        public Ps5ControlTests()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "PlayniteToolkit_Ps5Tests_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_tempDir)) Directory.Delete(_tempDir, true);
            }
            catch { }
        }

        [Fact]
        public void SupportedConsoleGameFilter_AndPlatformInference()
        {
            Guid psnId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71");
            Guid steamId = new Guid("cb91dfc9-b977-43bf-8e70-55f46e410fab");

            var gPs5 = new Game("PS5") { PluginId = psnId, GameId = "PPSA06020_00" };
            var gPs4 = new Game("PS4") { PluginId = psnId, GameId = "CUSA01363_00" };
            var gPs3 = new Game("PS3") { PluginId = psnId, GameId = "NPUB30123_00" };
            var gSteam = new Game("Steam") { PluginId = steamId, GameId = "1091500" };

            Assert.True(Ps5Service.IsSupportedPsnConsoleGame(gPs5));
            Assert.True(Ps5Service.IsSupportedPsnConsoleGame(gPs4));
            Assert.False(Ps5Service.IsSupportedPsnConsoleGame(gPs3));
            Assert.False(Ps5Service.IsSupportedPsnConsoleGame(gSteam));

            Assert.Equal("PS5", Ps5Service.InferPlatformForGame(gPs5, null));
            Assert.Equal("PS4", Ps5Service.InferPlatformForGame(gPs4, null));
        }

        [Fact]
        public void SecretStore_UsesDpapi_NeverWritesPlaintext()
        {
            var store = new Ps5SecretStore(_tempDir);
            store.SetLanUserCredential("a1b2c3d4");
            Assert.Equal("a1b2c3d4", store.GetLanUserCredential());

            string rawDisk = File.ReadAllText(Path.Combine(_tempDir, "ps5_secrets.dat"));
            Assert.DoesNotContain("a1b2c3d4", rawDisk);
        }

        [Fact]
        public void PsnAuthProvider_InjectsStableWebAppsClientDuid()
        {
            string duid = PsnAuthProvider.BuildStableClientDuid();
            Assert.Equal(64, duid.Length);
            Assert.StartsWith("0000000700090000", duid);

            string url = PsnAuthProvider.AppendClientDuidToAuthorizeUrl(
                "https://ca.account.sony.com/api/authz/v3/oauth/authorize?response_type=code",
                duid);
            Assert.Contains("&duid=" + duid, url);

            // Idempotent if duid already exists
            Assert.Equal(url, PsnAuthProvider.AppendClientDuidToAuthorizeUrl(url, duid));
        }

        [Fact]
        public void Ps5LanClient_ParsesDdpAndBuildsWakeupPacket()
        {
            const string sample =
                "HTTP/1.1 620 Server Standby\n" +
                "host-id:001122334455\n" +
                "host-type:PS5\n" +
                "host-name:PS5-Example\n" +
                "host-request-port:997\n" +
                "device-discovery-protocol-version:00030010\n" +
                "system-version:14420001\n";

            Ps5LanHostInfo parsed = Ps5LanClient.ParseDdpResponse(sample, "192.0.2.10");
            Assert.Equal(620, parsed.StatusCode);
            Assert.True(parsed.IsStandby);
            Assert.False(parsed.IsAwake);
            Assert.Equal("PS5-Example", parsed.HostName);

            Assert.Equal("2712847316", Ps5LanClient.NormalizeWakeCredential("a1b2c3d4"));
            Assert.Equal("-987654321", Ps5LanClient.NormalizeWakeCredential("-987654321"));

            string pkt = Ps5LanClient.BuildWakeupPacket("a1b2c3d4");
            Assert.Contains("WAKEUP * HTTP/1.1", pkt);
            Assert.Contains("user-credential:2712847316", pkt);
            Assert.Contains("device-discovery-protocol-version:00030010", pkt);
        }

        [Fact]
        public void Ps5CloudClient_GraphQlAndCanV2PayloadsAndParsers()
        {
            string dlPayload = Ps5CloudClient.BuildInitiateDownloadPayload(
                "TEST_DUID",
                "HP9000-PPSA06020_00-TESTAMENT0000000",
                "PS5",
                Ps5HashConfig.DefaultInitiateDownloadHash);
            Assert.Contains("\"downloadSchedules\"", dlPayload);
            Assert.Contains("\"entitlementId\":\"HP9000-PPSA06020_00-TESTAMENT0000000\"", dlPayload);
            Assert.Contains("\"platform\":\"PS5\"", dlPayload);
            Assert.Contains("\"duid\":\"TEST_DUID\"", dlPayload);

            Ps5ScheduleResult ok = Ps5CloudClient.ParseScheduleResponse(
                "{\"data\":{\"remoteDownloadSchedule\":[{\"entitlementId\":\"X\",\"errorCode\":\"\",\"reasonCode\":\"00\"}]}}",
                "X");
            Assert.True(ok.Success);

            Ps5ScheduleResult err = Ps5CloudClient.ParseScheduleResponse(
                "{\"data\":{\"remoteDownloadSchedule\":[{\"entitlementId\":\"X\",\"errorCode\":\"999\",\"reasonCode\":\"05\"}]}}",
                "X");
            Assert.False(err.Success);

            Assert.Equal("PPSA06020", Ps5FormatHelper.ToShortTitleId("PPSA06020_00"));

            string launchBody = Ps5CloudClient.BuildLaunchTitleCommandBody("00001234", "PPSA06020_00");
            Assert.Contains("\"commandType\":\"launchTitle\"", launchBody);
            Assert.Contains("\"titleIds\":[\"PPSA06020\"]", launchBody);

            var targets = new List<Ps5DeleteTitleTarget>
            {
                new Ps5DeleteTitleTarget { TitleId = "PPSA06020_00", Storage = "m2Extended" }
            };
            string delBody = Ps5CloudClient.BuildDeleteTitlesCommandBody("00001234", targets);
            Assert.Contains("\"commandType\":\"storageManagement\"", delBody);
            Assert.Contains("\"operation\":\"delete\"", delBody);
            Assert.Contains("\"storage\":\"m2Extended\"", delBody);

            Assert.Contains("\"commandType\":\"enterWorkingMode\"", Ps5CloudClient.BuildPowerModeCommandBody("00001234", false));
            Assert.Contains("\"commandType\":\"enterRestMode\"", Ps5CloudClient.BuildPowerModeCommandBody("00001234", true));

            Ps5CanCommandStatus st = Ps5CloudClient.ParseCanCommandStatusResponse(
                "{\"commands\":[{\"commandId\":\"c1\",\"commandStatus\":\"COMPLETED\",\"commandResult\":\"SUCCEEDED\",\"actions\":[{\"actionProcessingDetail\":{\"titles\":[{\"titleId\":\"PPSA06020\",\"status\":\"complete\"}]}}]}]}",
                "c1");
            Assert.True(st.IsCompleted);
            Assert.True(st.IsSucceeded);
            Assert.Single(st.CompletedTitleIds);
            Assert.Equal("PPSA06020", st.CompletedTitleIds[0]);
        }
    }
}
