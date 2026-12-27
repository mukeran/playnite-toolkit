using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public static class Ps5LanClient
    {
        public const int Ps5DdpPort = 9302;
        public const string Ps5DdpVersion = "00030010";

        private static readonly ILogger Logger = LogManager.GetLogger();

        public static string BuildSearchPacket()
        {
            return "SRCH * HTTP/1.1\ndevice-discovery-protocol-version:" + Ps5DdpVersion + "\n";
        }

        /// <summary>
        /// Normalizes a user-supplied PS5 wake credential into the decimal/string format expected by UDP 9302 WAKEUP.
        /// Accepts:
        /// - Signed or unsigned decimal user-credential (e.g. "1234567890" or "-1234567890")
        /// - Chiaki / chiaki-ng 8-hex-char regist_key (e.g. "a1b2c3d4" or "0xa1b2c3d4") -> converted to ulong decimal
        /// </summary>
        public static string NormalizeWakeCredential(string rawCredential)
        {
            if (string.IsNullOrWhiteSpace(rawCredential))
            {
                return string.Empty;
            }

            string trimmed = rawCredential.Trim();
            if (trimmed.StartsWith("user-credential:", StringComparison.OrdinalIgnoreCase))
            {
                trimmed = trimmed.Substring("user-credential:".Length).Trim();
            }

            // Already a signed/unsigned decimal integer
            long signedVal;
            ulong unsignedVal;
            if (long.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out signedVal))
            {
                return trimmed;
            }
            if (ulong.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out unsignedVal))
            {
                return trimmed;
            }

            // Chiaki hex regist_key (8-16 hex chars, optional 0x prefix)
            string hex = trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? trimmed.Substring(2)
                : trimmed;
            if (hex.Length >= 6 && hex.Length <= 16)
            {
                ulong hexVal;
                if (ulong.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out hexVal))
                {
                    return hexVal.ToString(CultureInfo.InvariantCulture);
                }
            }

            return trimmed;
        }

        public static string BuildWakeupPacket(string rawCredential)
        {
            string cred = NormalizeWakeCredential(rawCredential);
            if (string.IsNullOrEmpty(cred))
            {
                throw new ArgumentException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrLanCredEmpty", "PS5 wake credential (user-credential / regist_key) cannot be empty."), "rawCredential");
            }

            return "WAKEUP * HTTP/1.1\n"
                + "client-type:vr\n"
                + "auth-type:R\n"
                + "model:w\n"
                + "app-type:r\n"
                + "user-credential:" + cred + "\n"
                + "device-discovery-protocol-version:" + Ps5DdpVersion + "\n";
        }

        public static Ps5LanHostInfo ParseDdpResponse(string rawText, string senderIp)
        {
            if (string.IsNullOrWhiteSpace(rawText))
            {
                return null;
            }

            string[] lines = rawText.Replace("\r\n", "\n").Split('\n');
            if (lines.Length == 0 || !lines[0].StartsWith("HTTP/", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var info = new Ps5LanHostInfo
            {
                IpAddress = senderIp ?? string.Empty,
                DiscoveredUtc = DateTime.UtcNow
            };

            // Status line: "HTTP/1.1 620 Server Standby" or "HTTP/1.1 200 Ok"
            string[] statusParts = lines[0].Split(new char[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            if (statusParts.Length >= 2)
            {
                int code;
                if (int.TryParse(statusParts[1], out code))
                {
                    info.StatusCode = code;
                }
            }
            if (statusParts.Length >= 3)
            {
                info.StatusMessage = statusParts[2].Trim();
            }

            for (int i = 1; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;
                int colon = line.IndexOf(':');
                if (colon <= 0) continue;

                string key = line.Substring(0, colon).Trim().ToLowerInvariant();
                string val = line.Substring(colon + 1).Trim();
                switch (key)
                {
                    case "host-id": info.HostId = val; break;
                    case "host-name": info.HostName = val; break;
                    case "host-type": info.HostType = val; break;
                    case "system-version": info.SystemVersion = val; break;
                    case "device-discovery-protocol-version": info.DdpVersion = val; break;
                    case "host-request-port":
                        int port;
                        if (int.TryParse(val, out port)) info.RequestPort = port;
                        break;
                }
            }

            return info;
        }

        public static Task<List<Ps5LanHostInfo>> DiscoverAsync(string preferredHostOrIp, int timeoutMs, CancellationToken ct)
        {
            return Task.Run(delegate
            {
                return DiscoverBlocking(preferredHostOrIp, timeoutMs, ct);
            }, ct);
        }

        private static List<Ps5LanHostInfo> DiscoverBlocking(string preferredHostOrIp, int timeoutMs, CancellationToken ct)
        {
            var found = new Dictionary<string, Ps5LanHostInfo>(StringComparer.OrdinalIgnoreCase);
            if (timeoutMs < 400) timeoutMs = 400;
            if (timeoutMs > 6000) timeoutMs = 6000;

            byte[] packet = Encoding.UTF8.GetBytes(BuildSearchPacket());

            try
            {
                using (var udp = new UdpClient(0))
                {
                    udp.EnableBroadcast = true;
                    udp.Client.ReceiveTimeout = 250;

                    var targets = new List<IPEndPoint>();

                    // 1. Directed unicast to user's configured IP / hostname first (fastest & works across VLAN/routing)
                    if (!string.IsNullOrWhiteSpace(preferredHostOrIp))
                    {
                        IPAddress resolved = ResolveIpv4(preferredHostOrIp.Trim());
                        if (resolved != null)
                        {
                            targets.Add(new IPEndPoint(resolved, Ps5DdpPort));
                        }
                    }

                    // 2. Local subnet directed broadcasts + global broadcast
                    AddBroadcastTargets(targets);

                    for (int i = 0; i < targets.Count; i++)
                    {
                        try
                        {
                            udp.Send(packet, packet.Length, targets[i]);
                        }
                        catch { }
                    }

                    Stopwatch sw = Stopwatch.StartNew();
                    while (sw.ElapsedMilliseconds < timeoutMs && !ct.IsCancellationRequested)
                    {
                        try
                        {
                            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
                            byte[] data = udp.Receive(ref remote);
                            if (data != null && data.Length > 0)
                            {
                                string text = Encoding.UTF8.GetString(data);
                                Ps5LanHostInfo host = ParseDdpResponse(text, remote.Address.ToString());
                                if (host != null && !string.IsNullOrEmpty(host.IpAddress))
                                {
                                    string key = !string.IsNullOrEmpty(host.HostId) ? host.HostId : host.IpAddress;
                                    found[key] = host;
                                    // If we got an exact response from the preferred IP, return early after brief grace period
                                    if (!string.IsNullOrWhiteSpace(preferredHostOrIp) &&
                                        string.Equals(host.IpAddress, preferredHostOrIp.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                        sw.ElapsedMilliseconds > 250)
                                    {
                                        break;
                                    }
                                }
                            }
                        }
                        catch (SocketException sockEx)
                        {
                            if (sockEx.SocketErrorCode != SocketError.TimedOut)
                            {
                                break;
                            }
                        }
                        catch
                        {
                            break;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:PS5] LAN DDP discovery failed.");
            }

            return new List<Ps5LanHostInfo>(found.Values);
        }

        public static async Task<Ps5LanHostInfo> WakeUpAsync(
            string hostOrIp,
            string rawCredential,
            int waitAwakeTimeoutSeconds,
            CancellationToken ct)
        {
            string targetIp = hostOrIp;
            if (string.IsNullOrWhiteSpace(targetIp))
            {
                List<Ps5LanHostInfo> discovered = await DiscoverAsync(null, 1500, ct).ConfigureAwait(false);
                if (discovered.Count > 0)
                {
                    targetIp = discovered[0].IpAddress;
                    if (discovered[0].IsAwake)
                    {
                        return discovered[0];
                    }
                }
            }

            if (string.IsNullOrWhiteSpace(targetIp))
            {
                throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrLanNotFound", "No PS5 found on LAN. Verify the console is awake/standby or enter its LAN IP in settings."));
            }

            IPAddress ip = ResolveIpv4(targetIp.Trim());
            if (ip == null)
            {
                throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrLanResolveHost", "Unable to resolve PS5 host address: {0}", targetIp));
            }

            // Check if already awake before sending WAKEUP
            List<Ps5LanHostInfo> preCheck = await DiscoverAsync(ip.ToString(), 800, ct).ConfigureAwait(false);
            if (preCheck.Count > 0 && preCheck[0].IsAwake)
            {
                return preCheck[0];
            }

            byte[] wakeBytes = Encoding.UTF8.GetBytes(BuildWakeupPacket(rawCredential));
            using (var udp = new UdpClient(0))
            {
                udp.EnableBroadcast = true;
                var ep = new IPEndPoint(ip, Ps5DdpPort);
                // Send twice 200ms apart for UDP reliability
                udp.Send(wakeBytes, wakeBytes.Length, ep);
                await Task.Delay(200, ct).ConfigureAwait(false);
                udp.Send(wakeBytes, wakeBytes.Length, ep);
            }

            if (waitAwakeTimeoutSeconds <= 0)
            {
                return preCheck.Count > 0 ? preCheck[0] : new Ps5LanHostInfo { IpAddress = ip.ToString() };
            }

            DateTime deadline = DateTime.UtcNow.AddSeconds(waitAwakeTimeoutSeconds);
            Ps5LanHostInfo latest = preCheck.Count > 0 ? preCheck[0] : null;
            while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
            {
                await Task.Delay(1500, ct).ConfigureAwait(false);
                List<Ps5LanHostInfo> check = await DiscoverAsync(ip.ToString(), 1000, ct).ConfigureAwait(false);
                if (check.Count > 0)
                {
                    latest = check[0];
                    if (latest.IsAwake)
                    {
                        return latest;
                    }
                }
            }

            return latest;
        }

        public static string AutoDetectRemotePlayExecutable()
        {
            string progFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string progFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

            var candidates = new List<string>
            {
                Path.Combine(progFiles, "chiaki-ng", "chiaki-ng.exe"),
                Path.Combine(progFiles, "Chiaki", "chiaki.exe"),
                Path.Combine(localAppData, "Programs", "chiaki-ng", "chiaki-ng.exe"),
                Path.Combine(userProfile, "scoop", "apps", "chiaki-ng", "current", "chiaki-ng.exe"),
                Path.Combine(progFilesX86, "Sony", "PS Remote Play", "RemotePlay.exe"),
                Path.Combine(progFiles, "Sony", "PS Remote Play", "RemotePlay.exe")
            };

            for (int i = 0; i < candidates.Count; i++)
            {
                if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                {
                    return candidates[i];
                }
            }
            return string.Empty;
        }

        private static IPAddress ResolveIpv4(string hostOrIp)
        {
            IPAddress parsed;
            if (IPAddress.TryParse(hostOrIp, out parsed) && parsed.AddressFamily == AddressFamily.InterNetwork)
            {
                return parsed;
            }
            try
            {
                IPAddress[] addrs = Dns.GetHostAddresses(hostOrIp);
                for (int i = 0; i < addrs.Length; i++)
                {
                    if (addrs[i].AddressFamily == AddressFamily.InterNetwork)
                    {
                        return addrs[i];
                    }
                }
            }
            catch { }
            return null;
        }

        private static void AddBroadcastTargets(List<IPEndPoint> targets)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < targets.Count; i++)
            {
                seen.Add(targets[i].Address.ToString());
            }

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus != OperationalStatus.Up) continue;
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    IPInterfaceProperties props = nic.GetIPProperties();
                    if (props == null) continue;
                    foreach (UnicastIPAddressInformation uni in props.UnicastAddresses)
                    {
                        if (uni.Address == null || uni.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (uni.IPv4Mask == null) continue;
                        byte[] ipBytes = uni.Address.GetAddressBytes();
                        byte[] maskBytes = uni.IPv4Mask.GetAddressBytes();
                        byte[] bcast = new byte[4];
                        for (int b = 0; b < 4; b++)
                        {
                            bcast[b] = (byte)(ipBytes[b] | (byte)(~maskBytes[b]));
                        }
                        var bcastIp = new IPAddress(bcast);
                        if (seen.Add(bcastIp.ToString()))
                        {
                            targets.Add(new IPEndPoint(bcastIp, Ps5DdpPort));
                        }
                    }
                }
            }
            catch { }

            if (seen.Add("255.255.255.255"))
            {
                targets.Add(new IPEndPoint(IPAddress.Broadcast, Ps5DdpPort));
            }
        }
    }
}
