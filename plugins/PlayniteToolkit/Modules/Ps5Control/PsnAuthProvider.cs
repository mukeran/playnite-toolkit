using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public sealed class Ps5SecretPayload
    {
        public string LanUserCredential { get; set; }
        public string ManualNpsso { get; set; }
    }

    public sealed class Ps5SecretStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly byte[] StoreEntropy = Encoding.UTF8.GetBytes("PlayniteToolkit.Ps5Secrets.v1.DPAPI");
        private readonly string _filePath;
        private readonly object _lock = new object();

        public Ps5SecretStore(string userDataDir)
        {
            string dir = string.IsNullOrEmpty(userDataDir) ? Path.GetTempPath() : userDataDir;
            _filePath = Path.Combine(dir, "ps5_secrets.dat");
        }

        public Ps5SecretPayload Load()
        {
            lock (_lock)
            {
                try
                {
                    if (!File.Exists(_filePath))
                    {
                        return new Ps5SecretPayload();
                    }
                    byte[] encrypted = File.ReadAllBytes(_filePath);
                    if (encrypted == null || encrypted.Length == 0)
                    {
                        return new Ps5SecretPayload();
                    }
                    byte[] plain = ProtectedData.Unprotect(encrypted, StoreEntropy, DataProtectionScope.CurrentUser);
                    string json = Encoding.UTF8.GetString(plain);
                    Ps5SecretPayload payload = JsonConvert.DeserializeObject<Ps5SecretPayload>(json);
                    return payload ?? new Ps5SecretPayload();
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "[PlayniteToolkit:PS5] Failed to read DPAPI-protected ps5_secrets.dat.");
                    return new Ps5SecretPayload();
                }
            }
        }

        public void Save(Ps5SecretPayload payload)
        {
            lock (_lock)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_filePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }
                    string json = JsonConvert.SerializeObject(payload ?? new Ps5SecretPayload(), Formatting.None);
                    byte[] plain = Encoding.UTF8.GetBytes(json);
                    byte[] encrypted = ProtectedData.Protect(plain, StoreEntropy, DataProtectionScope.CurrentUser);
                    File.WriteAllBytes(_filePath, encrypted);
                }
                catch (Exception ex)
                {
                    Logger.Warn(ex, "[PlayniteToolkit:PS5] Failed to write DPAPI-protected ps5_secrets.dat.");
                }
            }
        }

        public string GetLanUserCredential()
        {
            Ps5SecretPayload p = Load();
            return p != null ? (p.LanUserCredential ?? string.Empty).Trim() : string.Empty;
        }

        public void SetLanUserCredential(string credential)
        {
            Ps5SecretPayload p = Load();
            p.LanUserCredential = (credential ?? string.Empty).Trim();
            Save(p);
        }

        public string GetManualNpsso()
        {
            Ps5SecretPayload p = Load();
            return p != null ? (p.ManualNpsso ?? string.Empty).Trim() : string.Empty;
        }

        public void SetManualNpsso(string npsso)
        {
            Ps5SecretPayload p = Load();
            p.ManualNpsso = (npsso ?? string.Empty).Trim();
            Save(p);
        }
    }

    public sealed class PsnAuthProvider
    {
        public static readonly Guid PsnLibraryPluginId = new Guid("e4ac81cb-1b1a-4ec9-8639-9a9633989a71");

        private const string FallbackMobileCodeUrl =
            "https://ca.account.sony.com/api/authz/v3/oauth/authorize?access_type=offline&client_id=09515159-7237-4370-9b40-3806e67c0891&redirect_uri=com.scee.psxandroid.scecompcall://redirect&response_type=code&scope=psn:mobile.v2.core%20psn:clientapp";
        private const string FallbackMobileTokenUrl = "https://ca.account.sony.com/api/authz/v3/oauth/token";
        private const string FallbackMobileTokenAuth = "MDk1MTUxNTktNzIzNy00MzcwLTliNDAtMzgwNmU2N2MwODkxOnVjUGprYTV0bnRCMktxc1A=";
        private const string RedirectUri = "com.scee.psxandroid.scecompcall://redirect";
        private const string WebAppsClientDuidPrefix = "0000000700090000";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly string StableClientDuid = BuildStableClientDuid();

        private readonly string _extensionsDataRoot;
        private readonly Ps5SecretStore _secretStore;
        private readonly SemaphoreSlim _tokenLock = new SemaphoreSlim(1, 1);

        private string _cachedAccessToken;
        private DateTime _tokenExpiryUtc = DateTime.MinValue;
        private string _lastAuthSource = string.Empty;

        public string LastAuthSource
        {
            get { return _lastAuthSource; }
        }

        public PsnAuthProvider(string extensionsDataRoot, Ps5SecretStore secretStore)
        {
            _extensionsDataRoot = extensionsDataRoot ?? string.Empty;
            _secretStore = secretStore;
            try
            {
                ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public string GetPsnCookiesFilePath()
        {
            if (string.IsNullOrEmpty(_extensionsDataRoot))
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                return Path.Combine(appData, "Playnite", "ExtensionsData", PsnLibraryPluginId.ToString(), "cookies.dat");
            }
            return Path.Combine(_extensionsDataRoot, PsnLibraryPluginId.ToString(), "cookies.dat");
        }

        public bool HasCredentialSource()
        {
            if (_secretStore != null && !string.IsNullOrWhiteSpace(_secretStore.GetManualNpsso()))
            {
                return true;
            }
            return File.Exists(GetPsnCookiesFilePath());
        }

        public void InvalidateToken()
        {
            _cachedAccessToken = null;
            _tokenExpiryUtc = DateTime.MinValue;
        }

        public async Task<string> GetAccessTokenAsync(bool forceRefresh, CancellationToken ct)
        {
            if (!forceRefresh && !string.IsNullOrEmpty(_cachedAccessToken) && DateTime.UtcNow < _tokenExpiryUtc)
            {
                return _cachedAccessToken;
            }

            await _tokenLock.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (!forceRefresh && !string.IsNullOrEmpty(_cachedAccessToken) && DateTime.UtcNow < _tokenExpiryUtc)
                {
                    return _cachedAccessToken;
                }

                CookieContainer jar = BuildAuthCookieContainer();
                if (jar == null)
                {
                    throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrNoCredSource", "No PSN credentials found. Sign in via the official PlayStation plugin or configure NPSSO in PS5 settings."));
                }

                string codeUrl;
                string tokenUrl;
                string tokenAuth;
                ResolvePsnOAuthConstants(out codeUrl, out tokenUrl, out tokenAuth);
                codeUrl = AppendClientDuidToAuthorizeUrl(codeUrl, StableClientDuid);

                using (var handler = new HttpClientHandler())
                {
                    handler.CookieContainer = jar;
                    handler.AllowAutoRedirect = false;
                    using (var client = new HttpClient(handler))
                    {
                        client.Timeout = TimeSpan.FromSeconds(20);

                        string authCode;
                        using (HttpResponseMessage resp1 = await client.GetAsync(codeUrl, ct).ConfigureAwait(false))
                        {
                            Uri loc = resp1.Headers != null ? resp1.Headers.Location : null;
                            if (loc == null)
                            {
                                throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrOAuthNoRedirect", "PSN OAuth did not return a redirect (session may have expired; sign in again in PlayStation plugin). HTTP {0}", (int)resp1.StatusCode));
                            }
                            authCode = ExtractQueryParam(loc.Query, "code");
                            if (string.IsNullOrEmpty(authCode))
                            {
                                string errCode = ExtractQueryParam(loc.Query, "error_code");
                                string errDesc = ExtractQueryParam(loc.Query, "error_description");
                                string detail = string.IsNullOrEmpty(errDesc) ? errCode : errDesc;
                                string detailSuffix = string.IsNullOrEmpty(detail) ? string.Empty : (" (" + detail + ")");
                                throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrOAuthExpired", "PSN session expired or requires re-verification{0}. Sign in again in the PlayStation plugin.", detailSuffix));
                            }
                        }

                        var form = new Dictionary<string, string>
                        {
                            { "code", authCode },
                            { "redirect_uri", RedirectUri },
                            { "grant_type", "authorization_code" },
                            { "token_format", "jwt" }
                        };

                        using (var req2 = new HttpRequestMessage(HttpMethod.Post, tokenUrl))
                        {
                            req2.Headers.TryAddWithoutValidation("Authorization", "Basic " + tokenAuth);
                            req2.Content = new FormUrlEncodedContent(form);

                            using (HttpResponseMessage resp2 = await client.SendAsync(req2, ct).ConfigureAwait(false))
                            {
                                string body = await resp2.Content.ReadAsStringAsync().ConfigureAwait(false);
                                if (!resp2.IsSuccessStatusCode)
                                {
                                    throw new InvalidOperationException(Loc.Format("LOCPlayniteToolkit_Ps5_ErrOAuthTokenHttp", "PSN OAuth token exchange failed (HTTP {0}).", (int)resp2.StatusCode));
                                }

                                JObject jo = JObject.Parse(body);
                                string accessToken = jo["access_token"] != null ? jo["access_token"].ToString() : null;
                                int expiresIn = jo["expires_in"] != null ? jo["expires_in"].Value<int>() : 3600;
                                if (string.IsNullOrEmpty(accessToken))
                                {
                                    throw new InvalidOperationException(Loc.Get("LOCPlayniteToolkit_Ps5_ErrOAuthNoToken", "PSN OAuth response is missing access_token."));
                                }

                                _cachedAccessToken = accessToken;
                                int safeSeconds = expiresIn > 180 ? (expiresIn - 120) : Math.Max(30, expiresIn / 2);
                                _tokenExpiryUtc = DateTime.UtcNow.AddSeconds(safeSeconds);
                                return _cachedAccessToken;
                            }
                        }
                    }
                }
            }
            finally
            {
                _tokenLock.Release();
            }
        }

        private CookieContainer BuildAuthCookieContainer()
        {
            // 1. Prefer manual NPSSO if explicitly set by user in DPAPI secret store
            string manualNpsso = _secretStore != null ? _secretStore.GetManualNpsso() : string.Empty;
            if (!string.IsNullOrWhiteSpace(manualNpsso))
            {
                var manualJar = new CookieContainer();
                manualJar.Add(new Cookie("npsso", manualNpsso.Trim(), "/", "ca.account.sony.com"));
                _lastAuthSource = Loc.Get("LOCPlayniteToolkit_Ps5_AuthSourceManual", "Manual NPSSO (DPAPI)");
                return manualJar;
            }

            // 2. Reuse official PlayStationLibrary_Builtin DPAPI cookies.dat (zero extra login)
            string cookiesPath = GetPsnCookiesFilePath();
            if (!File.Exists(cookiesPath))
            {
                return null;
            }

            byte[] entropy = ResolvePsnCookieEntropy();
            if (entropy == null)
            {
                Logger.Warn("[PlayniteToolkit:PS5] Could not locate PSNLibrary cookie entropy.");
                return null;
            }

            byte[] encrypted = File.ReadAllBytes(cookiesPath);
            byte[] plain = ProtectedData.Unprotect(encrypted, entropy, DataProtectionScope.CurrentUser);
            string json = Encoding.UTF8.GetString(plain);
            JArray arr = JArray.Parse(json);

            var jar = new CookieContainer();
            int added = 0;
            for (int i = 0; i < arr.Count; i++)
            {
                JObject c = arr[i] as JObject;
                if (c == null) continue;
                string name = c["Name"] != null ? c["Name"].ToString() : null;
                string val = c["Value"] != null ? c["Value"].ToString() : null;
                string dom = c["Domain"] != null ? c["Domain"].ToString() : null;
                string pth = c["Path"] != null ? c["Path"].ToString() : "/";
                if (string.IsNullOrEmpty(pth)) pth = "/";
                if (string.IsNullOrEmpty(name) || string.IsNullOrEmpty(dom)) continue;
                if (dom.IndexOf("sony.com", StringComparison.OrdinalIgnoreCase) < 0) continue;

                try
                {
                    jar.Add(new Cookie(name, val ?? string.Empty, pth, dom));
                    added++;
                }
                catch { }
            }

            if (added == 0)
            {
                return null;
            }

            _lastAuthSource = Loc.Get("LOCPlayniteToolkit_Ps5_AuthSourceOfficial", "Official PlayStation Plugin");
            return jar;
        }

        private static Type FindPsnClientType()
        {
            Assembly[] loaded = AppDomain.CurrentDomain.GetAssemblies();
            for (int i = 0; i < loaded.Length; i++)
            {
                try
                {
                    AssemblyName an = loaded[i].GetName();
                    if (an != null && string.Equals(an.Name, "PSNLibrary", StringComparison.OrdinalIgnoreCase))
                    {
                        Type t = loaded[i].GetType("PSNLibrary.Services.PSNClient", false);
                        if (t != null) return t;
                    }
                }
                catch { }
            }

            // Fallback: try loading from Playnite's PlayStationLibrary_Builtin folder if not yet loaded
            try
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                string dllPath = Path.Combine(appData, "Playnite", "Extensions", "PlayStationLibrary_Builtin", "PSNLibrary.dll");
                if (File.Exists(dllPath))
                {
                    Assembly asm = Assembly.LoadFrom(dllPath);
                    return asm.GetType("PSNLibrary.Services.PSNClient", false);
                }
            }
            catch { }

            return null;
        }

        private static byte[] ResolvePsnCookieEntropy()
        {
            try
            {
                Type clientType = FindPsnClientType();
                if (clientType != null)
                {
                    FieldInfo fi = clientType.GetField("cookieEncryptionEntropy", BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                    if (fi != null)
                    {
                        byte[] val = fi.GetValue(null) as byte[];
                        if (val != null && val.Length > 0)
                        {
                            return val;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:PS5] Failed reading PSNClient.cookieEncryptionEntropy via reflection.");
            }
            return null;
        }

        private static void ResolvePsnOAuthConstants(out string codeUrl, out string tokenUrl, out string tokenAuth)
        {
            codeUrl = FallbackMobileCodeUrl;
            tokenUrl = FallbackMobileTokenUrl;
            tokenAuth = FallbackMobileTokenAuth;

            try
            {
                Type clientType = FindPsnClientType();
                if (clientType == null) return;
                const BindingFlags bf = BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;

                FieldInfo fCode = clientType.GetField("mobileCodeUrl", bf);
                FieldInfo fToken = clientType.GetField("mobileTokenUrl", bf);
                FieldInfo fAuth = clientType.GetField("mobileTokenAuth", bf);

                string vCode = fCode != null ? fCode.GetValue(null) as string : null;
                string vToken = fToken != null ? fToken.GetValue(null) as string : null;
                string vAuth = fAuth != null ? fAuth.GetValue(null) as string : null;

                if (!string.IsNullOrWhiteSpace(vCode)) codeUrl = vCode;
                if (!string.IsNullOrWhiteSpace(vToken)) tokenUrl = vToken;
                if (!string.IsNullOrWhiteSpace(vAuth)) tokenAuth = vAuth;
            }
            catch { }
        }

        public static string BuildStableClientDuid()
        {
            string seed = "PlayniteToolkit:PSN:WebApps:" + (Environment.MachineName ?? "PC") + ":" + (Environment.UserName ?? "User");
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(seed));
                var sb = new StringBuilder(64);
                sb.Append(WebAppsClientDuidPrefix);
                // 24 bytes = 48 hex chars -> total 64 hex chars (32 bytes)
                for (int i = 0; i < 24 && i < hash.Length; i++)
                {
                    sb.Append(hash[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        public static string AppendClientDuidToAuthorizeUrl(string authorizeUrl, string clientDuid)
        {
            if (string.IsNullOrWhiteSpace(authorizeUrl) || string.IsNullOrWhiteSpace(clientDuid))
            {
                return authorizeUrl;
            }
            if (authorizeUrl.IndexOf("duid=", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return authorizeUrl;
            }
            string sep = authorizeUrl.IndexOf('?') >= 0 ? "&" : "?";
            return authorizeUrl + sep + "duid=" + Uri.EscapeDataString(clientDuid.Trim());
        }

        public static string ExtractQueryParam(string query, string key)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(key))
            {
                return null;
            }

            string q = query[0] == '?' ? query.Substring(1) : query;
            string[] parts = q.Split('&');
            for (int i = 0; i < parts.Length; i++)
            {
                string part = parts[i];
                if (string.IsNullOrEmpty(part)) continue;
                int eq = part.IndexOf('=');
                string k = eq >= 0 ? part.Substring(0, eq) : part;
                if (string.Equals(Uri.UnescapeDataString(k), key, StringComparison.OrdinalIgnoreCase))
                {
                    string rawVal = eq >= 0 ? part.Substring(eq + 1) : string.Empty;
                    return Uri.UnescapeDataString(rawVal.Replace('+', ' '));
                }
            }
            return null;
        }
    }
}
