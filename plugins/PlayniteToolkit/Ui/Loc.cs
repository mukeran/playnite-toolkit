using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Markup;
using Playnite.SDK;

namespace PlayniteToolkit
{
    /// <summary>
    /// Localization helper backed by Playnite's ResourceProvider (Localization/*.xaml),
    /// with an optional direct XAML fallback for constructor-time lookups before host resource merge
    /// and an English inline fallback for headless unit tests.
    /// </summary>
    public static class Loc
    {
        private static readonly object SyncLock = new object();
        private static Dictionary<string, string> _fallbackStrings;

        public static void Initialize(string pluginDir, string language)
        {
            if (string.IsNullOrWhiteSpace(pluginDir))
            {
                return;
            }

            string locDir = Path.Combine(pluginDir, "Localization");
            if (!Directory.Exists(locDir))
            {
                return;
            }

            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            TryMergeXamlFile(Path.Combine(locDir, "en_US.xaml"), merged);

            string lang = !string.IsNullOrWhiteSpace(language) ? language.Trim() : string.Empty;
            if (!string.IsNullOrEmpty(lang) && !string.Equals(lang, "en_US", StringComparison.OrdinalIgnoreCase))
            {
                TryMergeXamlFile(Path.Combine(locDir, lang + ".xaml"), merged);
            }

            lock (SyncLock)
            {
                _fallbackStrings = merged.Count > 0 ? merged : null;
            }
        }

        internal static void ResetForTesting()
        {
            lock (SyncLock)
            {
                _fallbackStrings = null;
            }
        }

        public static string Get(string key, string fallbackEn = null)
        {
            if (string.IsNullOrEmpty(key))
            {
                return fallbackEn ?? string.Empty;
            }

            try
            {
                string val = ResourceProvider.GetString(key);
                if (IsResolved(val, key))
                {
                    return val;
                }
            }
            catch
            {
                // Ignore when Playnite ResourceProvider is not initialized (e.g. headless tests).
            }

            try
            {
                Application app = Application.Current;
                if (app != null)
                {
                    string res = app.TryFindResource(key) as string;
                    if (IsResolved(res, key))
                    {
                        return res;
                    }
                }
            }
            catch
            {
            }

            Dictionary<string, string> localMap;
            lock (SyncLock)
            {
                localMap = _fallbackStrings;
            }
            string localVal;
            if (localMap != null && localMap.TryGetValue(key, out localVal) && !string.IsNullOrEmpty(localVal))
            {
                return localVal;
            }

            return fallbackEn ?? key;
        }

        public static string Format(string key, string fallbackEn, params object[] args)
        {
            string fmt = Get(key, fallbackEn);
            if (args == null || args.Length == 0)
            {
                return fmt;
            }
            try
            {
                return string.Format(fmt, args);
            }
            catch
            {
                try { return string.Format(fallbackEn ?? fmt, args); }
                catch { return fmt; }
            }
        }

        private static void TryMergeXamlFile(string path, Dictionary<string, string> target)
        {
            if (!File.Exists(path)) return;
            try
            {
                using (FileStream fs = File.OpenRead(path))
                {
                    var rd = XamlReader.Load(fs) as ResourceDictionary;
                    if (rd == null) return;
                    foreach (DictionaryEntry entry in rd)
                    {
                        string k = entry.Key as string;
                        string v = entry.Value as string;
                        if (!string.IsNullOrEmpty(k) && v != null)
                        {
                            target[k] = v;
                        }
                    }
                }
            }
            catch
            {
                // Non-fatal: ResourceProvider or inline fallback will handle lookups.
            }
        }

        private static bool IsResolved(string value, string key)
        {
            if (string.IsNullOrEmpty(value))
            {
                return false;
            }
            if (string.Equals(value, key, StringComparison.Ordinal))
            {
                return false;
            }
            if (value.StartsWith("<!", StringComparison.Ordinal) && value.EndsWith("!>", StringComparison.Ordinal))
            {
                return false;
            }
            return true;
        }
    }
}
