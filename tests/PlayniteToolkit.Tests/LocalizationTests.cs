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
        public void LocalizationDictionaries_HaveExactKeyParity_ValidPlaceholders_AndCoverAllCodeUsages()
        {
            StaTestRunner.Run(() =>
            {
                string pluginRoot = FindPluginRoot();
                string enPath = Path.Combine(pluginRoot, "Localization", "en_US.xaml");
                string zhPath = Path.Combine(pluginRoot, "Localization", "zh_CN.xaml");

                Assert.True(File.Exists(enPath), "Missing en_US.xaml");
                Assert.True(File.Exists(zhPath), "Missing zh_CN.xaml");

                Dictionary<string, string> en = LoadXamlDict(enPath);
                Dictionary<string, string> zh = LoadXamlDict(zhPath);

                // 1. Exact key parity between en_US and zh_CN
                var missingInZh = en.Keys.Except(zh.Keys, StringComparer.Ordinal).OrderBy(k => k).ToList();
                var extraInZh = zh.Keys.Except(en.Keys, StringComparer.Ordinal).OrderBy(k => k).ToList();
                Assert.True(missingInZh.Count == 0, "Keys missing in zh_CN.xaml: " + string.Join(", ", missingInZh));
                Assert.True(extraInZh.Count == 0, "Extra keys in zh_CN.xaml not in en_US.xaml: " + string.Join(", ", extraInZh));

                // 2. Placeholder index parity ({0}, {1}, ...)
                var placeholderMismatches = new List<string>();
                foreach (KeyValuePair<string, string> kv in en)
                {
                    HashSet<string> enSlots = ExtractPlaceholderIndices(kv.Value);
                    HashSet<string> zhSlots = ExtractPlaceholderIndices(zh[kv.Key]);
                    if (!enSlots.SetEquals(zhSlots))
                    {
                        placeholderMismatches.Add(kv.Key);
                    }
                }
                Assert.True(placeholderMismatches.Count == 0, "Format placeholder mismatch between en_US and zh_CN: " + string.Join(", ", placeholderMismatches));

                // 3. Every Loc.Get / Loc.Format key in C# and DynamicResource key in theme XAML exists in both dictionaries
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
                Assert.True(missingKeys.Count == 0, "Undefined LOC keys referenced in C#: " + string.Join(", ", missingKeys));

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
                    Assert.Equal("PS5 控制台与安装", Loc.Get("LOCPlayniteToolkit_Sidebar_Ps5Title", "PS5 Console & Installs"));

                    Loc.Initialize(pluginRoot, "en_US");
                    Assert.Equal("Cross-Platform Merge", Loc.Get("LOCPlayniteToolkit_Sidebar_MergeTitle", "Fallback"));
                    Assert.Equal("PS5 Console & Installs", Loc.Get("LOCPlayniteToolkit_Sidebar_Ps5Title", "Fallback"));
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
