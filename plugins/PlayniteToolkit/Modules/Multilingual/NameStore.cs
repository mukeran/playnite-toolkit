using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading;
using Newtonsoft.Json;
using Playnite.SDK;
using Playnite.SDK.Models;

namespace PlayniteToolkit
{
    public class NameStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _sync = new object();
        private readonly string _filePath;
        private NameDatabase _db;
        private DateTime _lastLoadedWriteTimeUtc;

        public string FilePath
        {
            get { return _filePath; }
        }

        public NameStore(string pluginUserDataPath)
        {
            if (string.IsNullOrEmpty(pluginUserDataPath))
            {
                throw new ArgumentException("pluginUserDataPath must not be empty.", "pluginUserDataPath");
            }
            _filePath = Path.Combine(pluginUserDataPath, "names.json");
            _db = new NameDatabase();
            _lastLoadedWriteTimeUtc = DateTime.MinValue;
            LoadFromDiskLocked();
        }

        public void ReloadFromDisk()
        {
            lock (_sync)
            {
                LoadFromDiskLocked();
            }
        }

        public void GetCounts(out int byGameIdCount, out int byNormalizedNameCount)
        {
            lock (_sync)
            {
                byGameIdCount = _db.ByGameId.Count;
                byNormalizedNameCount = _db.ByNormalizedName.Count;
            }
        }

        /// <summary>
        /// Fast, clone-free display resolution for UI controls (including virtualized list items).
        /// </summary>
        public void ResolveDisplay(Game game, out string primaryName, out string subtitleName, out string tooltip)
        {
            if (game == null)
            {
                primaryName = string.Empty;
                subtitleName = null;
                tooltip = null;
                return;
            }

            string rawName = game.Name;
            string idKey = game.Id.ToString().ToLowerInvariant();
            string normKey = NameUtils.NormalizeName(rawName);

            string enName = null;
            string zhName = null;
            List<string> aliases = null;
            bool found = false;

            lock (_sync)
            {
                GameNameEntry byId;
                if (_db.ByGameId.TryGetValue(idKey, out byId) && byId != null)
                {
                    enName = byId.EnName;
                    zhName = byId.ZhName;
                    aliases = byId.Aliases;
                    found = true;
                }
                else if (!string.IsNullOrEmpty(normKey))
                {
                    NormalizedNameEntry byNorm;
                    if (_db.ByNormalizedName.TryGetValue(normKey, out byNorm) && byNorm != null)
                    {
                        enName = byNorm.EnName;
                        zhName = byNorm.ZhName;
                        aliases = byNorm.Aliases;
                        found = true;
                    }
                }

                if (found)
                {
                    primaryName = NameUtils.ResolvePrimaryName(rawName, enName);
                    subtitleName = NameUtils.ResolveSubtitleName(rawName, enName, zhName);
                    tooltip = NameUtils.BuildTooltip(enName, zhName, aliases);
                    return;
                }
            }

            primaryName = NameUtils.TrimOrNull(rawName) ?? string.Empty;
            subtitleName = null;
            tooltip = null;
        }

        public GameNameEntry ResolveEntry(Game game)
        {
            if (game == null)
            {
                return null;
            }

            string idKey = game.Id.ToString().ToLowerInvariant();
            string normKey = NameUtils.NormalizeName(game.Name);

            lock (_sync)
            {
                GameNameEntry byId;
                if (_db.ByGameId.TryGetValue(idKey, out byId) && byId != null)
                {
                    return byId.Clone();
                }

                if (!string.IsNullOrEmpty(normKey))
                {
                    NormalizedNameEntry byNorm;
                    if (_db.ByNormalizedName.TryGetValue(normKey, out byNorm) && byNorm != null)
                    {
                        var resolved = new GameNameEntry();
                        resolved.ZhName = byNorm.ZhName;
                        resolved.EnName = byNorm.EnName;
                        resolved.Aliases = byNorm.Aliases != null ? new List<string>(byNorm.Aliases) : new List<string>();
                        resolved.Source = "normalized";
                        resolved.Manual = false;
                        return resolved;
                    }
                }
            }

            return null;
        }

        public bool HasEntryForGame(Game game)
        {
            if (game == null)
            {
                return false;
            }

            string idKey = game.Id.ToString().ToLowerInvariant();
            string normKey = NameUtils.NormalizeName(game.Name);

            lock (_sync)
            {
                GameNameEntry byId;
                if (_db.ByGameId.TryGetValue(idKey, out byId) && byId != null)
                {
                    return true;
                }

                if (!string.IsNullOrEmpty(normKey))
                {
                    NormalizedNameEntry byNorm;
                    if (_db.ByNormalizedName.TryGetValue(normKey, out byNorm) && byNorm != null)
                    {
                        if (!string.IsNullOrEmpty(byNorm.ZhName) || !string.IsNullOrEmpty(byNorm.EnName))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        public bool IsManual(Guid gameId)
        {
            string idKey = gameId.ToString().ToLowerInvariant();
            lock (_sync)
            {
                GameNameEntry entry;
                if (_db.ByGameId.TryGetValue(idKey, out entry) && entry != null)
                {
                    return entry.Manual;
                }
            }
            return false;
        }

        public bool UpsertAutoEntry(Game game, GameNameEntry fetched, bool saveImmediately)
        {
            if (game == null || fetched == null)
            {
                return false;
            }

            string zh = NameUtils.TrimOrNull(fetched.ZhName);
            string en = NameUtils.TrimOrNull(fetched.EnName);
            List<string> aliases = NameUtils.MergeAliases(fetched.Aliases, null);
            if (string.IsNullOrEmpty(zh) && string.IsNullOrEmpty(en) && aliases.Count == 0)
            {
                return false;
            }

            string idKey = game.Id.ToString().ToLowerInvariant();
            string normKey = NameUtils.NormalizeName(game.Name);

            lock (_sync)
            {
                MergeExternalDiskChangesIfNeededLocked();

                GameNameEntry existing;
                if (_db.ByGameId.TryGetValue(idKey, out existing) && existing != null && existing.Manual)
                {
                    return false;
                }

                var entry = new GameNameEntry();
                entry.ZhName = zh ?? (existing != null ? existing.ZhName : null);
                entry.EnName = en ?? (existing != null ? existing.EnName : null);
                entry.Aliases = NameUtils.MergeAliases(existing != null ? existing.Aliases : null, aliases);
                entry.Source = string.IsNullOrEmpty(fetched.Source) ? "auto" : fetched.Source;
                entry.Manual = false;

                _db.ByGameId[idKey] = entry;

                UpsertNormalizedIndexLocked(normKey, entry);
                UpsertNormalizedIndexLocked(NameUtils.NormalizeName(entry.EnName), entry);
                UpsertNormalizedIndexLocked(NameUtils.NormalizeName(entry.ZhName), entry);

                if (saveImmediately)
                {
                    SaveToDiskLocked();
                }

                return true;
            }
        }

        public void SaveManualEntry(Game game, GameNameEntry manualEntry)
        {
            if (game == null || manualEntry == null)
            {
                return;
            }

            string idKey = game.Id.ToString().ToLowerInvariant();
            string normKey = NameUtils.NormalizeName(game.Name);

            var cleanEntry = new GameNameEntry();
            cleanEntry.ZhName = NameUtils.TrimOrNull(manualEntry.ZhName);
            cleanEntry.EnName = NameUtils.TrimOrNull(manualEntry.EnName);
            cleanEntry.Aliases = NameUtils.MergeAliases(manualEntry.Aliases, null);
            cleanEntry.Source = string.IsNullOrEmpty(manualEntry.Source) ? "manual" : manualEntry.Source;
            cleanEntry.Manual = true;

            lock (_sync)
            {
                MergeExternalDiskChangesIfNeededLocked();

                _db.ByGameId[idKey] = cleanEntry;

                UpsertNormalizedIndexLocked(normKey, cleanEntry, true);
                UpsertNormalizedIndexLocked(NameUtils.NormalizeName(cleanEntry.EnName), cleanEntry, false);
                UpsertNormalizedIndexLocked(NameUtils.NormalizeName(cleanEntry.ZhName), cleanEntry, false);

                SaveToDiskLocked();
            }
        }

        private void UpsertNormalizedIndexLocked(string key, GameNameEntry entry)
        {
            UpsertNormalizedIndexLocked(key, entry, false);
        }

        private void UpsertNormalizedIndexLocked(string key, GameNameEntry entry, bool overwriteExisting)
        {
            if (string.IsNullOrEmpty(key) || entry == null)
            {
                return;
            }
            if (string.IsNullOrEmpty(entry.ZhName) && string.IsNullOrEmpty(entry.EnName) && (entry.Aliases == null || entry.Aliases.Count == 0))
            {
                return;
            }

            NormalizedNameEntry existingNorm;
            _db.ByNormalizedName.TryGetValue(key, out existingNorm);

            var normEntry = new NormalizedNameEntry();
            if (overwriteExisting)
            {
                normEntry.ZhName = entry.ZhName;
                normEntry.EnName = entry.EnName;
                normEntry.Aliases = entry.Aliases != null ? new List<string>(entry.Aliases) : new List<string>();
            }
            else
            {
                normEntry.ZhName = entry.ZhName ?? (existingNorm != null ? existingNorm.ZhName : null);
                normEntry.EnName = entry.EnName ?? (existingNorm != null ? existingNorm.EnName : null);
                normEntry.Aliases = NameUtils.MergeAliases(existingNorm != null ? existingNorm.Aliases : null, entry.Aliases);
            }
            _db.ByNormalizedName[key] = normEntry;
        }

        public void FlushToDisk()
        {
            lock (_sync)
            {
                SaveToDiskLocked();
            }
        }

        private void LoadFromDiskLocked()
        {
            if (!File.Exists(_filePath))
            {
                _db = new NameDatabase();
                _lastLoadedWriteTimeUtc = DateTime.MinValue;
                return;
            }

            try
            {
                NameDatabase loaded = ReadDatabaseFile(_filePath);
                _db = NormalizeDatabase(loaded);
                _lastLoadedWriteTimeUtc = File.GetLastWriteTimeUtc(_filePath);
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "MultilingualNames: Failed to load names.json from " + _filePath);
                if (_db == null)
                {
                    _db = new NameDatabase();
                }
            }
        }

        private void MergeExternalDiskChangesIfNeededLocked()
        {
            if (!File.Exists(_filePath))
            {
                return;
            }

            try
            {
                DateTime diskWriteUtc = File.GetLastWriteTimeUtc(_filePath);
                if (diskWriteUtc <= _lastLoadedWriteTimeUtc)
                {
                    return;
                }

                NameDatabase diskDb = NormalizeDatabase(ReadDatabaseFile(_filePath));

                // Merge in-memory changes on top of fresh disk state so external pre-fetcher updates are preserved
                foreach (var kvp in _db.ByGameId)
                {
                    GameNameEntry diskEntry;
                    if (!diskDb.ByGameId.TryGetValue(kvp.Key, out diskEntry) || diskEntry == null)
                    {
                        diskDb.ByGameId[kvp.Key] = kvp.Value.Clone();
                    }
                    else if (kvp.Value.Manual && !diskEntry.Manual)
                    {
                        diskDb.ByGameId[kvp.Key] = kvp.Value.Clone();
                    }
                }

                foreach (var kvp in _db.ByNormalizedName)
                {
                    if (!diskDb.ByNormalizedName.ContainsKey(kvp.Key))
                    {
                        diskDb.ByNormalizedName[kvp.Key] = kvp.Value.Clone();
                    }
                }

                _db = diskDb;
                _lastLoadedWriteTimeUtc = diskWriteUtc;
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "MultilingualNames: Failed to merge external disk updates for names.json");
            }
        }

        private static NameDatabase ReadDatabaseFile(string path)
        {
            string json = File.ReadAllText(path, Encoding.UTF8);
            if (string.IsNullOrWhiteSpace(json))
            {
                return new NameDatabase();
            }
            NameDatabase parsed = JsonConvert.DeserializeObject<NameDatabase>(json);
            return parsed ?? new NameDatabase();
        }

        private static NameDatabase NormalizeDatabase(NameDatabase raw)
        {
            var normalized = new NameDatabase();
            if (raw == null)
            {
                return normalized;
            }

            normalized.Version = raw.Version > 0 ? raw.Version : 1;

            if (raw.ByGameId != null)
            {
                foreach (var kvp in raw.ByGameId)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null)
                    {
                        continue;
                    }
                    string lowerKey = kvp.Key.Trim().ToLowerInvariant();
                    var entry = new GameNameEntry();
                    entry.ZhName = NameUtils.TrimOrNull(kvp.Value.ZhName);
                    entry.EnName = NameUtils.TrimOrNull(kvp.Value.EnName);
                    entry.Aliases = NameUtils.MergeAliases(kvp.Value.Aliases, null);
                    entry.Source = NameUtils.TrimOrNull(kvp.Value.Source);
                    entry.Manual = kvp.Value.Manual;
                    normalized.ByGameId[lowerKey] = entry;
                }
            }

            if (raw.ByNormalizedName != null)
            {
                foreach (var kvp in raw.ByNormalizedName)
                {
                    if (string.IsNullOrWhiteSpace(kvp.Key) || kvp.Value == null)
                    {
                        continue;
                    }
                    string normKey = NameUtils.NormalizeName(kvp.Key);
                    if (string.IsNullOrEmpty(normKey))
                    {
                        continue;
                    }
                    var entry = new NormalizedNameEntry();
                    entry.ZhName = NameUtils.TrimOrNull(kvp.Value.ZhName);
                    entry.EnName = NameUtils.TrimOrNull(kvp.Value.EnName);
                    entry.Aliases = NameUtils.MergeAliases(kvp.Value.Aliases, null);
                    normalized.ByNormalizedName[normKey] = entry;
                }
            }

            return normalized;
        }

        private void SaveToDiskLocked()
        {
            string dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            _db.Version = 1;
            string json = JsonConvert.SerializeObject(_db, Formatting.Indented);
            string tmpPath = _filePath + ".tmp";

            File.WriteAllText(tmpPath, json, Utf8NoBom);

            Exception lastError = null;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    if (File.Exists(_filePath))
                    {
                        try
                        {
                            File.Replace(tmpPath, _filePath, null, true);
                        }
                        catch (IOException)
                        {
                            File.Copy(tmpPath, _filePath, true);
                            File.Delete(tmpPath);
                        }
                    }
                    else
                    {
                        File.Move(tmpPath, _filePath);
                    }

                    _lastLoadedWriteTimeUtc = File.GetLastWriteTimeUtc(_filePath);
                    return;
                }
                catch (IOException ex)
                {
                    lastError = ex;
                    Thread.Sleep(50 * (attempt + 1));
                }
            }

            if (lastError != null)
            {
                Logger.Error(lastError, "MultilingualNames: Failed to save names.json atomically.");
                throw lastError;
            }
        }
    }
}
