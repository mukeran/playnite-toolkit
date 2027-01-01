using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Markup;
using Xunit;

namespace PlayniteToolkit.Tests
{
    public sealed class LocalizationTests
    {
        private static readonly string[] ExpectedPlayniteLocales = new[]
        {
            "en_US",
            "ar_SA", "bg_BG", "ca_ES", "cs_CZ", "da_DK", "de_DE", "el_GR", "es_ES", "et_EE",
            "fa_IR", "fi_FI", "fr_FR", "gl_ES", "he_IL", "hr_HR", "hu_HU", "id_ID", "it_IT",
            "ja_JP", "ko_KR", "lt_LT", "mr_IN", "nl_NL", "no_NO", "pl_PL", "pt_BR", "pt_PT",
            "ro_RO", "ru_RU", "sk_SK", "sr_SP", "sv_SE", "tr_TR", "uk_UA", "vi_VN", "zh_CN", "zh_TW"
        };

        private static readonly Regex LocKeyUsageRx = new Regex(
            @"Loc\.(?:Get|Format)\(\s*""(LOCPlayniteToolkit_[A-Za-z0-9_]+)""",
            RegexOptions.Compiled);

        private static readonly Regex ThemeLocKeyUsageRx = new Regex(
            @"DynamicResource\s+(LOCPlayniteToolkit_[A-Za-z0-9_]+)",
            RegexOptions.Compiled);

        private static readonly Regex FormatPlaceholderRx = new Regex(
            @"\{(\d+)(?:[^}]*)\}",
            RegexOptions.Compiled);

        private static string FindPluginRoot()
        {
            DirectoryInfo dir = new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory);
            while (dir != null)
            {
                string candidate = Path.Combine(dir.FullName, "plugins", "PlayniteToolkit");
                if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "extension.yaml")))
                {
                    return candidate;
                }
                dir = dir.Parent;
            }
            throw new DirectoryNotFoundException("Could not locate plugins/PlayniteToolkit from " + AppDomain.CurrentDomain.BaseDirectory);
        }

        private static Dictionary<string, string> LoadXamlDict(string path)
        {
            string xml = File.ReadAllText(path);
            ResourceDictionary rd = (ResourceDictionary)XamlReader.Parse(xml);
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in rd)
            {
                string k = entry.Key as string;
                string v = entry.Value as string;
                Assert.False(string.IsNullOrWhiteSpace(k), "Empty localization key in " + path);
                Assert.False(string.IsNullOrWhiteSpace(v), "Empty localization value for " + k + " in " + path);
                map[k] = v;
            }
            return map;
        }

        private static HashSet<string> ExtractPlaceholderIndices(string value)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (Match m in FormatPlaceholderRx.Matches(value ?? string.Empty))
            {
                set.Add(m.Groups[1].Value);
            }
            return set;
        }

        [Fact]
        public void AllPlayniteLocalizationDictionaries_HaveExactKeyParity_ValidPlaceholders_AndCoverAllCodeUsages()
        {
            StaTestRunner.Run(() =>
            {
                string pluginRoot = FindPluginRoot();
                string locDir = Path.Combine(pluginRoot, "Localization");
                string enPath = Path.Combine(locDir, "en_US.xaml");
                Assert.True(File.Exists(enPath), "Missing en_US.xaml");

                Dictionary<string, string> en = LoadXamlDict(enPath);

                // 1. All 38 official Playnite locales exist and have exact key & placeholder parity
                var errors = new List<string>();
                foreach (string locale in ExpectedPlayniteLocales)
                {
                    string path = Path.Combine(locDir, locale + ".xaml");
                    if (!File.Exists(path))
                    {
                        errors.Add("Missing locale file: " + locale + ".xaml");
                        continue;
                    }
                    if (locale == "en_US") continue;

                    Dictionary<string, string> dict;
                    try
                    {
                        dict = LoadXamlDict(path);
                    }
                    catch (Exception ex)
                    {
                        errors.Add(locale + ".xaml XAML parse error: " + ex.Message);
                        continue;
                    }

                    var missing = en.Keys.Except(dict.Keys, StringComparer.Ordinal).OrderBy(k => k).ToList();
                    var extra = dict.Keys.Except(en.Keys, StringComparer.Ordinal).OrderBy(k => k).ToList();
                    if (missing.Count > 0) errors.Add(locale + " missing keys (" + missing.Count + "): " + string.Join(", ", missing.Take(5)));
                    if (extra.Count > 0) errors.Add(locale + " extra keys (" + extra.Count + "): " + string.Join(", ", extra.Take(5)));

                    foreach (KeyValuePair<string, string> kv in en)
                    {
                        string translated;
                        if (!dict.TryGetValue(kv.Key, out translated)) continue;
                        HashSet<string> enSlots = ExtractPlaceholderIndices(kv.Value);
                        HashSet<string> trSlots = ExtractPlaceholderIndices(translated);
                        if (!enSlots.SetEquals(trSlots))
                        {
                            errors.Add(locale + " placeholder mismatch on " + kv.Key);
                        }
                    }
                }
                Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));

                // 2. Every Loc.Get / Loc.Format key in C# and DynamicResource key in theme XAML exists in en_US.xaml
                var usedKeys = new HashSet<string>(StringComparer.Ordinal);
                foreach (string csFile in Directory.GetFiles(pluginRoot, "*.cs", SearchOption.AllDirectories))
                {
                    if (csFile.IndexOf(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0 ||
                        csFile.IndexOf(Path.DirectorySeparatorChar + "bin" + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }
                    string text = File.ReadAllText(csFile);
                    foreach (Match m in LocKeyUsageRx.Matches(text))
                    {
                        usedKeys.Add(m.Groups[1].Value);
                    }
                }

                string repoRoot = Directory.GetParent(Directory.GetParent(pluginRoot).FullName).FullName;
                string themesRoot = Path.Combine(repoRoot, "themes");
                if (Directory.Exists(themesRoot))
                {
                    foreach (string xamlFile in Directory.GetFiles(themesRoot, "*.xaml", SearchOption.AllDirectories))
                    {
                        string text = File.ReadAllText(xamlFile);
                        foreach (Match m in ThemeLocKeyUsageRx.Matches(text))
                        {
                            usedKeys.Add(m.Groups[1].Value);
                        }
                    }
                }

                Assert.True(usedKeys.Count > 100, "Expected extensive localization coverage; found " + usedKeys.Count + " keys.");
                var missingKeys = usedKeys.Where(k => !en.ContainsKey(k)).OrderBy(k => k).ToList();
                Assert.True(missingKeys.Count == 0, "Undefined LOC keys referenced in code/theme: " + string.Join(", ", missingKeys));

                var unusedKeys = en.Keys.Except(usedKeys, StringComparer.Ordinal).OrderBy(k => k).ToList();
                Assert.True(unusedKeys.Count == 0, "Unused LOC keys in en_US.xaml: " + string.Join(", ", unusedKeys));
            });
        }

        [Fact]
        public void LocHelper_FallsBackToEnglish_AndResolvesLoadedLanguageDictionaries()
        {
            StaTestRunner.Run(() =>
            {
                string pluginRoot = FindPluginRoot();
                try
                {
                    Assert.Equal("Fallback Value", Loc.Get("LOCPlayniteToolkit_NonExistent_TestKey", "Fallback Value"));
                    Assert.Equal("Count: 42", Loc.Format("LOCPlayniteToolkit_NonExistent_FmtKey", "Count: {0}", 42));

                    Loc.Initialize(pluginRoot, "zh_CN");
                    Assert.Equal("跨平台合并管理", Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Cross-Platform Merge"));
                    Assert.Equal("神话", Loc.Get("LOCPlayniteToolkit_Theme_MythicBadge", "Mythic"));
                    Assert.Equal("白金", Loc.Get("LOCPlayniteToolkit_Theme_PlatinumBadge", "Platinum"));
                    Assert.Equal("完成", Loc.Get("LOCPlayniteToolkit_Theme_PerfectGame", "Completed"));

                    Loc.Initialize(pluginRoot, "zh_TW");
                    Assert.NotEqual("Cross-Platform Merge", Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Cross-Platform Merge"));
                    Assert.Equal("神話", Loc.Get("LOCPlayniteToolkit_Theme_MythicBadge", "Mythic"));
                    Assert.Equal("白金", Loc.Get("LOCPlayniteToolkit_Theme_PlatinumBadge", "Platinum"));
                    Assert.Equal("完成", Loc.Get("LOCPlayniteToolkit_Theme_PerfectGame", "Completed"));

                    Loc.Initialize(pluginRoot, "ja_JP");
                    Assert.NotEqual("Cross-Platform Merge", Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Cross-Platform Merge"));

                    Loc.Initialize(pluginRoot, "en_US");
                    Assert.Equal("Cross-Platform Merge", Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Fallback"));
                    Assert.Equal("Mythic", Loc.Get("LOCPlayniteToolkit_Theme_MythicBadge", "Fallback"));
                    Assert.Equal("Completed", Loc.Get("LOCPlayniteToolkit_Theme_PerfectGame", "Fallback"));
                }
                finally
                {
                    typeof(Loc).GetMethod("ResetForTesting", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)
                        .Invoke(null, null);
                }
            });
        }
    }
}
