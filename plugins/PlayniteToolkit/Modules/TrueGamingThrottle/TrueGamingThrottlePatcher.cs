using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public static class TrueGamingThrottlePatcher
    {
        private const string HarmonyId = "io.playnitetoolkit.truegamingthrottle";
        private const string TargetAssemblyName = "PlayniteAchievements";
        private const string ProviderTypeName = "PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingMetadataProvider";
        private const string SiteTypeName = "PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingSite";
        private const string LinksTypeName = "PlayniteAchievements.Providers.Metadata.TrueGaming.TrueGamingLinks";
        private static readonly Regex RegionalStackSlugRx = new Regex(@"-v[2-9]\d*$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private const string InPageFetchTypeName = "PlayniteAchievements.Common.InPageFetch";
        private const string InPageFetchResultTypeName = "PlayniteAchievements.Common.InPageFetchResult";
        private const string LinkTypeName = "PlayniteAchievements.Providers.Metadata.MetadataSourceLink";
        private const string SourceSetTypeName = "PlayniteAchievements.Providers.Metadata.AchievementSourceSet";
        private const string MetadataFieldTypeName = "PlayniteAchievements.Providers.Metadata.MetadataField";
        private const string AchievementDetailTypeName = "PlayniteAchievements.Models.Achievements.AchievementDetail";

        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly object PatchLock = new object();
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> HostGates =
            new ConcurrentDictionary<string, SemaphoreSlim>(StringComparer.OrdinalIgnoreCase);
        private static readonly ConcurrentDictionary<string, long> HostLastTickMs =
            new ConcurrentDictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private static readonly Stopwatch Clock = Stopwatch.StartNew();

        [ThreadStatic]
        private static bool _bypassReadThroughPrefix;

        [ThreadStatic]
        private static bool _bypassInPageFetchPrefix;

        private static Harmony _harmony;
        private static bool _patched;
        private static string _lastError;
        private static string _patchedAssemblyInfo;

        // Live configuration (volatile for lock-free reads)
        private static volatile bool _enabled = true;
        private static volatile int _minIntervalMs = 1500;
        private static volatile int _max429Retries = 3;
        private static volatile int _retryBaseDelayMs = 15000;
        private static volatile int _cooldownMinutes = 3;
        private static volatile bool _skipZeroUnlocked = true;
        private static volatile bool _skipCompleted = false;
        private static volatile bool _skipTrueAchievements = true;
        private static volatile bool _preferTrueTrophies = true;

        // Live runtime telemetry
        private static int _pacedRequestCount;
        private static int _skippedGameCount;
        private static int _retry429Count;
        private static int _retry429RecoveredCount;
        private static int _extendedCooldownCount;
        private static long _totalDelayMs;

        // Cached reflection members from PlayniteAchievements
        private static MethodInfo _readThroughMethod;
        private static MethodInfo _pacedInvokeOpenGeneric;
        private static MethodInfo _pacedInvokeClosed;
        private static MethodInfo _inPageFetchMethod;
        private static MethodInfo _retry429InvokeClosed;
        private static PropertyInfo _inPageStatusProp;
        private static FieldInfo _challengedField;
        private static PropertyInfo _siteHostProp;
        private static PropertyInfo _reqDataProp;
        private static PropertyInfo _reqLinkUserSetProp;
        private static PropertyInfo _dataUnlockedCountProp;
        private static PropertyInfo _dataIsFullyUnlockedProp;
        private static PropertyInfo _dataIsCompletedProp;
        private static MethodInfo _linkUnavailableMethod;
        private static MethodInfo _taskFromResultLink;
        private static ConstructorInfo _sourceSetCtor;
        private static PropertyInfo _sourceSetUnavailableFieldsProp;
        private static object _metadataFieldTagsValue;
        private static object _emptyDetailArray;
        private static MethodInfo _taskFromResultSourceSet;
        private static FieldInfo _lookupOrderField;
        private static object _siteTrueAchievements;
        private static object _siteTrueTrophies;
        private static object _siteTrueSteamAchievements;
        private static object _originalLookupOrder;
        private static object _noTaLookupOrder;
        private static object _emptySearchTask;
        private static FieldInfo _searchTupleItem1Field;

        public static bool Enabled
        {
            get { return _enabled; }
        }

        public static int MinIntervalMs
        {
            get { return _minIntervalMs; }
        }

        public static int CooldownMinutes
        {
            get { return _cooldownMinutes; }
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

        public static int GetPacedRequestCount()
        {
            return Thread.VolatileRead(ref _pacedRequestCount);
        }

        public static int GetSkippedGameCount()
        {
            return Thread.VolatileRead(ref _skippedGameCount);
        }

        public static int GetExtendedCooldownCount()
        {
            return Thread.VolatileRead(ref _extendedCooldownCount);
        }

        public static int GetRetry429Count()
        {
            return Thread.VolatileRead(ref _retry429Count);
        }

        public static int GetRetry429RecoveredCount()
        {
            return Thread.VolatileRead(ref _retry429RecoveredCount);
        }

        public static void Configure(bool enabled, int minIntervalMs, int max429Retries, int cooldownMinutes, bool skipZeroUnlocked, bool skipCompleted, bool skipTrueAchievements)
        {
            Configure(enabled, minIntervalMs, max429Retries, cooldownMinutes, skipZeroUnlocked, skipCompleted, skipTrueAchievements, _preferTrueTrophies);
        }

        public static void Configure(bool enabled, int minIntervalMs, int max429Retries, int cooldownMinutes, bool skipZeroUnlocked, bool skipCompleted, bool skipTrueAchievements, bool preferTrueTrophies)
        {
            _enabled = enabled;
            _minIntervalMs = Math.Max(300, Math.Min(15000, minIntervalMs));
            _max429Retries = Math.Max(0, Math.Min(5, max429Retries));
            _cooldownMinutes = Math.Max(1, Math.Min(15, cooldownMinutes));
            _skipZeroUnlocked = skipZeroUnlocked;
            _skipCompleted = skipCompleted;
            _skipTrueAchievements = skipTrueAchievements;
            _preferTrueTrophies = preferTrueTrophies;

            if (enabled)
            {
                TryPatchLoadedAssemblies();
            }
            SyncLookupOrderField();
        }

        private static void SyncLookupOrderField()
        {
            if (_lookupOrderField == null || _originalLookupOrder == null || _noTaLookupOrder == null)
            {
                return;
            }
            try
            {
                bool excludeTa = _enabled && _skipTrueAchievements;
                _lookupOrderField.SetValue(null, excludeTa ? _noTaLookupOrder : _originalLookupOrder);
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:TGThrottle] Failed syncing TrueGamingSite.LookupOrder.");
            }
        }

        internal static void SetRetryBaseDelayForTesting(int baseDelayMs)
        {
            _retryBaseDelayMs = Math.Max(10, baseDelayMs);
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
                Logger.Error(ex, "[PlayniteToolkit:TGThrottle] OnAssemblyLoaded error.");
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
                    // Ignore inaccessible or dynamic assemblies.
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
                    Type providerType = paAsm.GetType(ProviderTypeName, false);
                    if (providerType == null)
                    {
                        Logger.Info("[PlayniteToolkit:TGThrottle] TrueGamingMetadataProvider not found; skipping patch safely.");
                        return false;
                    }

                    BindingFlags allInst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

                    MethodInfo readThrough = providerType.GetMethod("ReadThroughFetchAsync", allInst);
                    MethodInfo markChallenged = providerType.GetMethod("MarkChallenged", allInst);
                    MethodInfo resolveLink = providerType.GetMethod("ResolveLinkAsync", allInst);
                    MethodInfo fetchAsync = providerType.GetMethod("FetchAsync", allInst);

                    if (readThrough == null)
                    {
                        Logger.Info("[PlayniteToolkit:TGThrottle] ReadThroughFetchAsync not found; skipping patch safely.");
                        return false;
                    }

                    Type rtRet = readThrough.ReturnType;
                    if (!rtRet.IsGenericType || rtRet.GetGenericTypeDefinition() != typeof(Task<>))
                    {
                        _lastError = "Unexpected ReadThroughFetchAsync return type: " + rtRet.FullName;
                        Logger.Warn("[PlayniteToolkit:TGThrottle] " + _lastError);
                        return false;
                    }

                    Type rtInnerType = rtRet.GetGenericArguments()[0];
                    _readThroughMethod = readThrough;
                    _pacedInvokeOpenGeneric = typeof(TrueGamingThrottlePatcher)
                        .GetMethod("PacedReadThroughAsync", BindingFlags.Static | BindingFlags.NonPublic);
                    _pacedInvokeClosed = _pacedInvokeOpenGeneric.MakeGenericMethod(rtInnerType);

                    _challengedField = providerType.GetField("_challenged", allInst);

                    ParameterInfo[] rtParms = readThrough.GetParameters();
                    if (rtParms.Length >= 2)
                    {
                        _siteHostProp = rtParms[1].ParameterType.GetProperty("Host", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                    }

                    // Prepare scope-filter reflection helpers
                    if (resolveLink != null)
                    {
                        ParameterInfo[] rlParms = resolveLink.GetParameters();
                        if (rlParms.Length >= 1)
                        {
                            Type reqType = rlParms[0].ParameterType;
                            _reqDataProp = reqType.GetProperty("Data", allInst);
                            _reqLinkUserSetProp = reqType.GetProperty("LinkIsUserSet", allInst);
                            if (_reqDataProp != null)
                            {
                                Type dataType = _reqDataProp.PropertyType;
                                _dataUnlockedCountProp = dataType.GetProperty("UnlockedCount", allInst);
                                _dataIsFullyUnlockedProp = dataType.GetProperty("IsFullyUnlocked", allInst);
                                _dataIsCompletedProp = dataType.GetProperty("IsCompleted", allInst);
                            }
                        }

                        Type linkType = paAsm.GetType(LinkTypeName, false);
                        if (linkType != null)
                        {
                            _linkUnavailableMethod = linkType.GetMethod(
                                "Unavailable",
                                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                                null,
                                new Type[] { typeof(string) },
                                null);
                            _taskFromResultLink = typeof(Task)
                                .GetMethod("FromResult", BindingFlags.Public | BindingFlags.Static)
                                .MakeGenericMethod(linkType);
                        }
                    }

                    if (fetchAsync != null)
                    {
                        Type setType = paAsm.GetType(SourceSetTypeName, false);
                        Type fieldEnumType = paAsm.GetType(MetadataFieldTypeName, false);
                        Type detailType = paAsm.GetType(AchievementDetailTypeName, false);
                        if (setType != null && fieldEnumType != null && detailType != null)
                        {
                            Type listDetailType = typeof(IList<>).MakeGenericType(detailType);
                            _sourceSetCtor = setType.GetConstructor(
                                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                                null,
                                new Type[] { typeof(string), typeof(string), listDetailType },
                                null);
                            _sourceSetUnavailableFieldsProp = setType.GetProperty("UnavailableFields", allInst);
                            _metadataFieldTagsValue = Enum.Parse(fieldEnumType, "Tags");
                            _emptyDetailArray = Array.CreateInstance(detailType, 0);
                            _taskFromResultSourceSet = typeof(Task)
                                .GetMethod("FromResult", BindingFlags.Public | BindingFlags.Static)
                                .MakeGenericMethod(setType);
                        }
                    }

                    _harmony = new Harmony(HarmonyId);

                    // 1. Per-host pacing on ReadThroughFetchAsync
                    MethodInfo rtPrefix = typeof(TrueGamingThrottlePatcher)
                        .GetMethod("ReadThroughFetchPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                    _harmony.Patch(readThrough, new HarmonyMethod(rtPrefix));

                    // 2. Extended 429 cooldown on MarkChallenged
                    if (markChallenged != null && _challengedField != null)
                    {
                        MethodInfo mcPostfix = typeof(TrueGamingThrottlePatcher)
                            .GetMethod("MarkChallengedPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                        _harmony.Patch(markChallenged, null, new HarmonyMethod(mcPostfix));
                    }

                    // 3. Scope filter on ResolveLinkAsync
                    if (resolveLink != null && _linkUnavailableMethod != null && _taskFromResultLink != null)
                    {
                        MethodInfo rlPrefix = typeof(TrueGamingThrottlePatcher)
                            .GetMethod("ResolveLinkPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                        _harmony.Patch(resolveLink, new HarmonyMethod(rlPrefix));
                    }

                    // 4. Scope filter on FetchAsync
                    if (fetchAsync != null && _sourceSetCtor != null && _sourceSetUnavailableFieldsProp != null && _taskFromResultSourceSet != null)
                    {
                        MethodInfo faPrefix = typeof(TrueGamingThrottlePatcher)
                            .GetMethod("FetchAsyncPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                        _harmony.Patch(fetchAsync, new HarmonyMethod(faPrefix));
                    }

                    // 5. Exponential backoff auto-retry specifically for HTTP 429 on TrueGaming URLs (NEVER 403/challenges)
                    Type inPageFetchType = paAsm.GetType(InPageFetchTypeName, false);
                    Type inPageResultType = paAsm.GetType(InPageFetchResultTypeName, false);
                    if (inPageFetchType != null && inPageResultType != null)
                    {
                        MethodInfo fetchMethod = inPageFetchType.GetMethod("FetchAsync", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                        PropertyInfo statusProp = inPageResultType.GetProperty("Status", allInst);
                        if (fetchMethod != null && statusProp != null &&
                            fetchMethod.ReturnType.IsGenericType &&
                            fetchMethod.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
                        {
                            _inPageFetchMethod = fetchMethod;
                            _inPageStatusProp = statusProp;
                            MethodInfo openRetry = typeof(TrueGamingThrottlePatcher)
                                .GetMethod("RetryOn429Async", BindingFlags.Static | BindingFlags.NonPublic);
                            _retry429InvokeClosed = openRetry.MakeGenericMethod(fetchMethod.ReturnType.GetGenericArguments()[0]);

                            MethodInfo ipfPrefix = typeof(TrueGamingThrottlePatcher)
                                .GetMethod("InPageFetchPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                            _harmony.Patch(fetchMethod, new HarmonyMethod(ipfPrefix));
                        }
                    }

                    // 6. Optional SkipTrueAchievements: exclude Cloudflare-blocked TA so TT/TSA results are saved cleanly
                    Type siteType = paAsm.GetType(SiteTypeName, false);
                    if (siteType != null)
                    {
                        BindingFlags allStatic = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
                        _siteTrueAchievements = siteType.GetField("TrueAchievements", allStatic) != null
                            ? siteType.GetField("TrueAchievements", allStatic).GetValue(null) : null;
                        _siteTrueTrophies = siteType.GetField("TrueTrophies", allStatic) != null
                            ? siteType.GetField("TrueTrophies", allStatic).GetValue(null) : null;
                        _siteTrueSteamAchievements = siteType.GetField("TrueSteamAchievements", allStatic) != null
                            ? siteType.GetField("TrueSteamAchievements", allStatic).GetValue(null) : null;

                        _lookupOrderField = siteType.GetField("LookupOrder", allStatic);
                        if (_lookupOrderField != null && _siteTrueTrophies != null && _siteTrueSteamAchievements != null)
                        {
                            _originalLookupOrder = _lookupOrderField.GetValue(null);
                            Array noTaArr = Array.CreateInstance(siteType, 2);
                            noTaArr.SetValue(_siteTrueTrophies, 0);
                            noTaArr.SetValue(_siteTrueSteamAchievements, 1);
                            _noTaLookupOrder = noTaArr;
                        }

                        MethodInfo siteOrderMethod = providerType.GetMethod("SiteOrder", allStatic);
                        if (siteOrderMethod != null && _siteTrueAchievements != null)
                        {
                            MethodInfo soPostfix = typeof(TrueGamingThrottlePatcher)
                                .GetMethod("SiteOrderPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                            _harmony.Patch(siteOrderMethod, null, new HarmonyMethod(soPostfix));
                        }

                        MethodInfo siteForMethod = siteType.GetMethod("For", allStatic);
                        if (siteForMethod != null && _siteTrueAchievements != null && _siteTrueTrophies != null)
                        {
                            MethodInfo sfPostfix = typeof(TrueGamingThrottlePatcher)
                                .GetMethod("SiteForPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                            _harmony.Patch(siteForMethod, null, new HarmonyMethod(sfPostfix));
                        }

                        MethodInfo searchAsyncMethod = providerType.GetMethod("SearchAsync", allInst);
                        if (searchAsyncMethod != null && _siteTrueAchievements != null &&
                            searchAsyncMethod.ReturnType.IsGenericType &&
                            searchAsyncMethod.ReturnType.GetGenericTypeDefinition() == typeof(Task<>))
                        {
                            Type listInterfaceType = searchAsyncMethod.ReturnType.GetGenericArguments()[0];
                            if (listInterfaceType.IsGenericType)
                            {
                                Type elemType = listInterfaceType.GetGenericArguments()[0];
                                object emptyArr = Array.CreateInstance(elemType, 0);
                                MethodInfo fromResult = typeof(Task)
                                    .GetMethod("FromResult", BindingFlags.Public | BindingFlags.Static)
                                    .MakeGenericMethod(listInterfaceType);
                                _emptySearchTask = fromResult.Invoke(null, new object[] { emptyArr });

                                MethodInfo saPrefix = typeof(TrueGamingThrottlePatcher)
                                    .GetMethod("SearchAsyncPrefix", BindingFlags.Static | BindingFlags.NonPublic);
                                _harmony.Patch(searchAsyncMethod, new HarmonyMethod(saPrefix));
                            }
                        }
                    }

                    // 7. Demote regional duplicate trophy stacks (-v2/-v3/-v4) below primary slugs in TrueGamingLinks.ParseSiteSearch
                    Type linksType = paAsm.GetType(LinksTypeName, false);
                    if (linksType != null)
                    {
                        MethodInfo parseSiteSearch = linksType.GetMethod(
                            "ParseSiteSearch",
                            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic,
                            null,
                            new Type[] { typeof(string) },
                            null);
                        if (parseSiteSearch != null)
                        {
                            MethodInfo psPostfix = typeof(TrueGamingThrottlePatcher)
                                .GetMethod("ParseSiteSearchPostfix", BindingFlags.Static | BindingFlags.NonPublic);
                            _harmony.Patch(parseSiteSearch, null, new HarmonyMethod(psPostfix));
                        }
                    }

                    _patched = true;
                    _lastError = null;
                    _patchedAssemblyInfo = paAsm.GetName().Name + " (" + paAsm.Location + ")";
                    SyncLookupOrderField();
                    Logger.Info("[PlayniteToolkit:TGThrottle] Patched TrueGamingMetadataProvider (interval=" + _minIntervalMs + "ms, max429Retries=" + _max429Retries + ", skipTA=" + _skipTrueAchievements + ", preferTT=" + _preferTrueTrophies + ", cooldown=" + _cooldownMinutes + "m).");
                    return true;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    Logger.Error(ex, "[PlayniteToolkit:TGThrottle] Failed to patch TrueGamingMetadataProvider.");
                    return false;
                }
            }
        }

        private static bool ReadThroughFetchPrefix(object __instance, object[] __args, ref object __result)
        {
            if (_bypassReadThroughPrefix || !_enabled)
            {
                return true;
            }

            string hostKey = ExtractHostKey(__args != null && __args.Length >= 2 ? __args[1] : null);
            CancellationToken ct = (__args != null && __args.Length >= 4 && __args[3] is CancellationToken)
                ? (CancellationToken)__args[3]
                : CancellationToken.None;

            object[] argsCopy = __args != null ? (object[])__args.Clone() : new object[0];
            __result = _pacedInvokeClosed.Invoke(null, new object[] { __instance, argsCopy, hostKey, ct });
            return false;
        }

        private static async Task<TResult> PacedReadThroughAsync<TResult>(
            object instance,
            object[] args,
            string hostKey,
            CancellationToken ct)
        {
            SemaphoreSlim gate = HostGates.GetOrAdd(hostKey, delegate { return new SemaphoreSlim(1, 1); });
            await gate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                int minInterval = _minIntervalMs;
                long nowMs = Clock.ElapsedMilliseconds;
                long lastMs;
                if (HostLastTickMs.TryGetValue(hostKey, out lastMs))
                {
                    long elapsed = nowMs - lastMs;
                    int remaining = minInterval - (int)elapsed;
                    if (remaining > 0)
                    {
                        Interlocked.Add(ref _totalDelayMs, remaining);
                        await Task.Delay(remaining, ct).ConfigureAwait(false);
                    }
                }

                Interlocked.Increment(ref _pacedRequestCount);
                HostLastTickMs[hostKey] = Clock.ElapsedMilliseconds;

                Task<TResult> innerTask;
                _bypassReadThroughPrefix = true;
                try
                {
                    innerTask = (Task<TResult>)_readThroughMethod.Invoke(instance, args);
                }
                finally
                {
                    _bypassReadThroughPrefix = false;
                }

                return await innerTask.ConfigureAwait(false);
            }
            finally
            {
                HostLastTickMs[hostKey] = Clock.ElapsedMilliseconds;
                gate.Release();
            }
        }

        private static bool IsTrueGamingUrl(string url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return false;
            }
            string lower = url.ToLowerInvariant();
            return lower.Contains("truetrophies.com") ||
                   lower.Contains("truesteamachievements.com") ||
                   lower.Contains("trueachievements.com");
        }

        private static bool InPageFetchPrefix(object[] __args, ref object __result)
        {
            if (_bypassInPageFetchPrefix || !_enabled || _max429Retries <= 0 || _retry429InvokeClosed == null)
            {
                return true;
            }

            if (__args == null || __args.Length < 3)
            {
                return true;
            }

            string url = __args[1] as string;
            if (!IsTrueGamingUrl(url))
            {
                return true;
            }

            CancellationToken ct = (__args[2] is CancellationToken)
                ? (CancellationToken)__args[2]
                : CancellationToken.None;

            object[] argsCopy = (object[])__args.Clone();
            __result = _retry429InvokeClosed.Invoke(null, new object[] { argsCopy, url, ct });
            return false;
        }

        private static async Task<TResult> RetryOn429Async<TResult>(object[] args, string url, CancellationToken ct)
        {
            int maxRetries = _max429Retries;
            int attempt = 0;
            while (true)
            {
                Task<TResult> innerTask;
                _bypassInPageFetchPrefix = true;
                try
                {
                    innerTask = (Task<TResult>)_inPageFetchMethod.Invoke(null, args);
                }
                finally
                {
                    _bypassInPageFetchPrefix = false;
                }

                TResult result = await innerTask.ConfigureAwait(false);
                int status = ExtractInPageStatus(result);

                // Strictly retry ONLY HTTP 429 Too Many Requests — never 403 / Cloudflare challenges
                if (status != 429 || attempt >= maxRetries || !_enabled)
                {
                    if (attempt > 0 && status >= 200 && status < 300)
                    {
                        Interlocked.Increment(ref _retry429RecoveredCount);
                        Logger.Info("[PlayniteToolkit:TGThrottle] Recovered from HTTP 429 on attempt " + (attempt + 1) + " for " + url);
                    }
                    return result;
                }

                attempt++;
                Interlocked.Increment(ref _retry429Count);
                int backoffMs = Math.Min(90000, _retryBaseDelayMs * (1 << Math.Min(3, attempt - 1)));
                Interlocked.Add(ref _totalDelayMs, backoffMs);
                Logger.Info("[PlayniteToolkit:TGThrottle] HTTP 429 on " + url + " — backing off " + (backoffMs / 1000.0).ToString("0.#") + "s before retry " + attempt + "/" + maxRetries + ".");
                await Task.Delay(backoffMs, ct).ConfigureAwait(false);
            }
        }

        private static int ExtractInPageStatus(object result)
        {
            if (result == null || _inPageStatusProp == null)
            {
                return 0;
            }
            try
            {
                object val = _inPageStatusProp.GetValue(result, null);
                if (val is int)
                {
                    return (int)val;
                }
            }
            catch { }
            return 0;
        }

        private static void SiteOrderPostfix(ref object __result)
        {
            if (!_enabled || __result == null)
            {
                return;
            }

            IList list = __result as IList;
            if (list == null)
            {
                return;
            }

            if (_skipTrueAchievements && _siteTrueAchievements != null)
            {
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (object.Equals(list[i], _siteTrueAchievements))
                    {
                        list.RemoveAt(i);
                    }
                }
            }

            // When PreferTrueTrophies is enabled, put TrueTrophies first (75% WinCondition coverage vs TSA's 28%)
            // while keeping TrueSteamAchievements right behind it as automatic fallback for PC-only titles.
            if (_preferTrueTrophies && _siteTrueTrophies != null && list.Count > 1)
            {
                int ttIdx = -1;
                for (int i = 0; i < list.Count; i++)
                {
                    if (object.Equals(list[i], _siteTrueTrophies))
                    {
                        ttIdx = i;
                        break;
                    }
                }
                if (ttIdx > 0)
                {
                    object tt = list[ttIdx];
                    list.RemoveAt(ttIdx);
                    list.Insert(0, tt);
                }
            }
        }

        private static void SiteForPostfix(ref object __result)
        {
            if (!_enabled || _siteTrueTrophies == null)
            {
                return;
            }

            if (_skipTrueAchievements && _siteTrueAchievements != null && object.Equals(__result, _siteTrueAchievements))
            {
                __result = _siteTrueTrophies;
                return;
            }

            if (_preferTrueTrophies && _siteTrueSteamAchievements != null && object.Equals(__result, _siteTrueSteamAchievements))
            {
                __result = _siteTrueTrophies;
            }
        }

        private static void ParseSiteSearchPostfix(ref object __result)
        {
            if (!_enabled || !_preferTrueTrophies || __result == null)
            {
                return;
            }

            IList list = __result as IList;
            if (list == null || list.Count < 2)
            {
                return;
            }

            try
            {
                var primary = new List<object>(list.Count);
                var regional = new List<object>();

                for (int i = 0; i < list.Count; i++)
                {
                    object item = list[i];
                    string slug = ExtractSearchTupleSlug(item);
                    if (!string.IsNullOrEmpty(slug) && RegionalStackSlugRx.IsMatch(slug))
                    {
                        regional.Add(item);
                    }
                    else
                    {
                        primary.Add(item);
                    }
                }

                if (regional.Count == 0 || primary.Count == 0)
                {
                    return;
                }

                list.Clear();
                for (int i = 0; i < primary.Count; i++)
                {
                    list.Add(primary[i]);
                }
                for (int i = 0; i < regional.Count; i++)
                {
                    list.Add(regional[i]);
                }
            }
            catch
            {
                // Leave original search results untouched on unexpected type shape.
            }
        }

        private static string ExtractSearchTupleSlug(object item)
        {
            if (item == null)
            {
                return string.Empty;
            }
            FieldInfo fi = _searchTupleItem1Field;
            if (fi == null)
            {
                fi = item.GetType().GetField("Item1", BindingFlags.Instance | BindingFlags.Public);
                _searchTupleItem1Field = fi;
            }
            return fi != null ? (fi.GetValue(item) as string ?? string.Empty) : string.Empty;
        }

        private static bool SearchAsyncPrefix(object[] __args, ref object __result)
        {
            if (!_enabled || !_skipTrueAchievements || _siteTrueAchievements == null || _emptySearchTask == null)
            {
                return true;
            }

            if (__args != null && __args.Length >= 1 && object.Equals(__args[0], _siteTrueAchievements))
            {
                __result = _emptySearchTask;
                return false;
            }
            return true;
        }

        private static void MarkChallengedPostfix(object __instance, object[] __args)
        {
            if (!_enabled || __instance == null || _challengedField == null || __args == null || __args.Length < 1)
            {
                return;
            }

            int targetMinutes = _cooldownMinutes;
            if (targetMinutes <= 1)
            {
                return;
            }

            try
            {
                object site = __args[0];
                if (site == null)
                {
                    return;
                }

                IDictionary dict = _challengedField.GetValue(__instance) as IDictionary;
                if (dict == null)
                {
                    return;
                }

                lock (dict)
                {
                    if (dict.Contains(site) && dict[site] is DateTime)
                    {
                        DateTime currentExpiry = (DateTime)dict[site];
                        DateTime extendedExpiry = currentExpiry.AddMinutes(targetMinutes - 1);
                        dict[site] = extendedExpiry;
                        Interlocked.Increment(ref _extendedCooldownCount);
                        Logger.Info("[PlayniteToolkit:TGThrottle] Extended TrueGaming cooldown for " + ExtractHostKey(site) + " to " + targetMinutes + " min (until " + extendedExpiry.ToLocalTime().ToString("HH:mm:ss") + ").");
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:TGThrottle] MarkChallengedPostfix error.");
            }
        }

        private static bool ResolveLinkPrefix(object[] __args, ref object __result)
        {
            if (!_enabled || __args == null || __args.Length < 1)
            {
                return true;
            }

            string skipReason;
            if (!ShouldSkipRequest(__args[0], out skipReason))
            {
                return true;
            }

            try
            {
                object unavailableLink = _linkUnavailableMethod.Invoke(null, new object[] { skipReason });
                __result = _taskFromResultLink.Invoke(null, new object[] { unavailableLink });
                Interlocked.Increment(ref _skippedGameCount);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:TGThrottle] ResolveLinkPrefix fallback to original.");
                return true;
            }
        }

        private static bool FetchAsyncPrefix(object[] __args, ref object __result)
        {
            if (!_enabled || __args == null || __args.Length < 2)
            {
                return true;
            }

            string skipReason;
            if (!ShouldSkipRequest(__args[0], out skipReason))
            {
                return true;
            }

            try
            {
                string linkId = __args[1] as string ?? string.Empty;
                object sourceSet = _sourceSetCtor.Invoke(new object[] { "TrueGaming", linkId, _emptyDetailArray });
                _sourceSetUnavailableFieldsProp.SetValue(sourceSet, _metadataFieldTagsValue, null);
                __result = _taskFromResultSourceSet.Invoke(null, new object[] { sourceSet });
                Interlocked.Increment(ref _skippedGameCount);
                return false;
            }
            catch (Exception ex)
            {
                Logger.Debug(ex, "[PlayniteToolkit:TGThrottle] FetchAsyncPrefix fallback to original.");
                return true;
            }
        }

        private static bool ShouldSkipRequest(object request, out string reason)
        {
            reason = null;
            if (request == null || _reqDataProp == null)
            {
                return false;
            }

            if (!_skipZeroUnlocked && !_skipCompleted)
            {
                return false;
            }

            try
            {
                // Never skip when the user explicitly bound a TrueGaming link in Manage Achievements
                if (_reqLinkUserSetProp != null)
                {
                    object userSetObj = _reqLinkUserSetProp.GetValue(request, null);
                    if (userSetObj is bool && (bool)userSetObj)
                    {
                        return false;
                    }
                }

                object data = _reqDataProp.GetValue(request, null);
                if (data == null)
                {
                    return false;
                }

                if (_skipZeroUnlocked && _dataUnlockedCountProp != null)
                {
                    object unlockedObj = _dataUnlockedCountProp.GetValue(data, null);
                    if (unlockedObj is int && (int)unlockedObj <= 0)
                    {
                        reason = "Skipped by PlayniteToolkit (0 unlocked achievements)";
                        return true;
                    }
                }

                if (_skipCompleted)
                {
                    bool fullyUnlocked = _dataIsFullyUnlockedProp != null &&
                                         _dataIsFullyUnlockedProp.GetValue(data, null) is bool &&
                                         (bool)_dataIsFullyUnlockedProp.GetValue(data, null);
                    bool completed = _dataIsCompletedProp != null &&
                                     _dataIsCompletedProp.GetValue(data, null) is bool &&
                                     (bool)_dataIsCompletedProp.GetValue(data, null);
                    if (fullyUnlocked || completed)
                    {
                        reason = "Skipped by PlayniteToolkit (100% completed; stored tags kept)";
                        return true;
                    }
                }
            }
            catch
            {
                return false;
            }

            return false;
        }

        private static string ExtractHostKey(object site)
        {
            if (site == null)
            {
                return "truegaming";
            }

            try
            {
                if (_siteHostProp != null)
                {
                    string h = _siteHostProp.GetValue(site, null) as string;
                    if (!string.IsNullOrWhiteSpace(h))
                    {
                        return h.Trim().ToLowerInvariant();
                    }
                }
            }
            catch { }

            return site.ToString() ?? "truegaming";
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
                    int paced = Thread.VolatileRead(ref _pacedRequestCount);
                    int skipped = Thread.VolatileRead(ref _skippedGameCount);
                    int retried = Thread.VolatileRead(ref _retry429Count);
                    int recovered = Thread.VolatileRead(ref _retry429RecoveredCount);
                    int cooldowns = Thread.VolatileRead(ref _extendedCooldownCount);
                    double sec = _minIntervalMs / 1000.0;

                    if (!detailed)
                    {
                        string sitesLabel = _skipTrueAchievements
                            ? Loc.Get("LOCPlayniteToolkit_Patcher_TgSitesTwo", "TT+TSA")
                            : Loc.Get("LOCPlayniteToolkit_Patcher_TgSitesThree", "3 sites");
                        string ttShort = _preferTrueTrophies ? Loc.Get("LOCPlayniteToolkit_Patcher_TgPreferTtShort", " (TT first)") : string.Empty;
                        return Loc.Format(
                            "LOCPlayniteToolkit_Patcher_TgShort",
                            "Active · {0:0.#}s · 429 retry {1}x · {2}{3} · Paced {4} · Retried {5} (ok {6}) · Skipped {7}",
                            sec, _max429Retries, sitesLabel, ttShort, paced, retried, recovered, skipped);
                    }

                    double delaySec = Interlocked.Read(ref _totalDelayMs) / 1000.0;
                    string onStr = Loc.Get("LOCPlayniteToolkit_Common_Enabled", "On");
                    string offStr = Loc.Get("LOCPlayniteToolkit_Common_Disabled", "Off");
                    string retryDesc = _max429Retries > 0
                        ? Loc.Format("LOCPlayniteToolkit_Patcher_TgRetryFormat", "Up to {0}x (15s → 30s → 60s)", _max429Retries)
                        : offStr;
                    return Loc.Format(
                        "LOCPlayniteToolkit_Patcher_TgDetail",
                        "Status: Active\nTarget assembly: {0}\nMin per-host interval: {1:0.#}s (serialized)\nHTTP 429 exponential retry: {2}\nPost-429 host cooldown: {3} min\nSkip TrueAchievements: {4}\nPrefer TrueTrophies main stack: {5}\nSkip 0 unlocked games: {6}\nSkip 100% completed games: {7}\n\nSession stats:\n• Paced requests: {8} (waited ~{9:0.0}s)\n• HTTP 429 retries: {10} (recovered {11})\n• Skipped queries: {12}\n• Cooldowns triggered: {13}",
                        _patchedAssemblyInfo ?? TargetAssemblyName,
                        sec,
                        retryDesc,
                        _cooldownMinutes,
                        _skipTrueAchievements ? Loc.Get("LOCPlayniteToolkit_Patcher_TgSkipTaOn", "On (TT + TSA only)") : offStr,
                        _preferTrueTrophies ? Loc.Get("LOCPlayniteToolkit_Patcher_TgPreferTtOn", "On (prefer TT for cross-platform)") : offStr,
                        _skipZeroUnlocked ? onStr : offStr,
                        _skipCompleted ? onStr : offStr,
                        paced,
                        delaySec,
                        retried,
                        recovered,
                        skipped,
                        cooldowns);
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
                if (_lookupOrderField != null && _originalLookupOrder != null)
                {
                    try { _lookupOrderField.SetValue(null, _originalLookupOrder); } catch { }
                }
                if (_harmony != null)
                {
                    try { _harmony.UnpatchAll(HarmonyId); } catch { }
                    _harmony = null;
                }
                _patched = false;
            }
            HostLastTickMs.Clear();
        }
    }
}
