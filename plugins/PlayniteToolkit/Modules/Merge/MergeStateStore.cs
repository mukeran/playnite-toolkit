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
    public class DismissedPairEntry
    {
        public string GameAId { get; set; }
        public string GameBId { get; set; }
        public string Label { get; set; }
        public string DismissedAtUtc { get; set; }
    }

    public class MergeStateData
    {
        public int Version { get; set; }
        public bool AutoMergeOnLibraryUpdate { get; set; }
        public int AutoMergeThreshold { get; set; }
        public int CandidateThreshold { get; set; }
        public List<DismissedPairEntry> DismissedPairs { get; set; }

        public MergeStateData()
        {
            Version = 1;
            AutoMergeOnLibraryUpdate = true;
            AutoMergeThreshold = 95;
            CandidateThreshold = 75;
            DismissedPairs = new List<DismissedPairEntry>();
        }
    }

    public class MergeStateStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        private readonly object _sync = new object();
        private readonly string _filePath;
        private MergeStateData _data;
        private HashSet<string> _dismissedKeySet;

        public string FilePath
        {
            get { return _filePath; }
        }

        public MergeStateStore(string pluginUserDataPath)
        {
            if (string.IsNullOrEmpty(pluginUserDataPath))
            {
                throw new ArgumentException("pluginUserDataPath must not be empty.", "pluginUserDataPath");
            }
            _filePath = Path.Combine(pluginUserDataPath, "merge_state.json");
            _data = new MergeStateData();
            _dismissedKeySet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            LoadFromDiskLocked();
        }

        public static string MakePairKey(Guid a, Guid b)
        {
            return MakePairKey(a.ToString().ToLowerInvariant(), b.ToString().ToLowerInvariant());
        }

        public static string MakePairKey(string a, string b)
        {
            string na = (a ?? string.Empty).Trim().ToLowerInvariant();
            string nb = (b ?? string.Empty).Trim().ToLowerInvariant();
            return string.CompareOrdinal(na, nb) <= 0 ? (na + "|" + nb) : (nb + "|" + na);
        }

        public bool AutoMergeOnLibraryUpdate
        {
            get { lock (_sync) { return _data.AutoMergeOnLibraryUpdate; } }
            set
            {
                lock (_sync)
                {
                    if (_data.AutoMergeOnLibraryUpdate != value)
                    {
                        _data.AutoMergeOnLibraryUpdate = value;
                        SaveToDiskLocked();
                    }
                }
            }
        }

        public int AutoMergeThreshold
        {
            get { lock (_sync) { return _data.AutoMergeThreshold; } }
            set
            {
                int clamped = Math.Max(80, Math.Min(100, value));
                lock (_sync)
                {
                    if (_data.AutoMergeThreshold != clamped)
                    {
                        _data.AutoMergeThreshold = clamped;
                        SaveToDiskLocked();
                    }
                }
            }
        }

        public int CandidateThreshold
        {
            get { lock (_sync) { return _data.CandidateThreshold; } }
            set
            {
                int clamped = Math.Max(60, Math.Min(95, value));
                lock (_sync)
                {
                    if (_data.CandidateThreshold != clamped)
                    {
                        _data.CandidateThreshold = clamped;
                        SaveToDiskLocked();
                    }
                }
            }
        }

        public bool IsPairDismissed(Guid a, Guid b)
        {
            string key = MakePairKey(a, b);
            lock (_sync)
            {
                return _dismissedKeySet.Contains(key);
            }
        }

        public List<DismissedPairEntry> GetDismissedPairs()
        {
            lock (_sync)
            {
                var copy = new List<DismissedPairEntry>(_data.DismissedPairs.Count);
                for (int i = 0; i < _data.DismissedPairs.Count; i++)
                {
                    DismissedPairEntry e = _data.DismissedPairs[i];
                    if (e == null) continue;
                    var clone = new DismissedPairEntry();
                    clone.GameAId = e.GameAId;
                    clone.GameBId = e.GameBId;
                    clone.Label = e.Label;
                    clone.DismissedAtUtc = e.DismissedAtUtc;
                    copy.Add(clone);
                }
                return copy;
            }
        }

        public void DismissGroup(IList<Game> games, string label)
        {
            if (games == null || games.Count < 2)
            {
                return;
            }

            string now = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
            lock (_sync)
            {
                bool changed = false;
                for (int i = 0; i < games.Count; i++)
                {
                    if (games[i] == null) continue;
                    for (int j = i + 1; j < games.Count; j++)
                    {
                        if (games[j] == null) continue;
                        string key = MakePairKey(games[i].Id, games[j].Id);
                        if (_dismissedKeySet.Add(key))
                        {
                            var entry = new DismissedPairEntry();
                            entry.GameAId = games[i].Id.ToString().ToLowerInvariant();
                            entry.GameBId = games[j].Id.ToString().ToLowerInvariant();
                            entry.Label = !string.IsNullOrEmpty(label)
                                ? label
                                : ((games[i].Name ?? string.Empty) + " <-> " + (games[j].Name ?? string.Empty));
                            entry.DismissedAtUtc = now;
                            _data.DismissedPairs.Add(entry);
                            changed = true;
                        }
                    }
                }

                if (changed)
                {
                    SaveToDiskLocked();
                }
            }
        }

        public void UndismissGames(IList<Guid> gameIds)
        {
            if (gameIds == null || gameIds.Count < 2)
            {
                return;
            }

            var targetKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < gameIds.Count; i++)
            {
                for (int j = i + 1; j < gameIds.Count; j++)
                {
                    targetKeys.Add(MakePairKey(gameIds[i], gameIds[j]));
                }
            }

            lock (_sync)
            {
                int removed = 0;
                for (int i = _data.DismissedPairs.Count - 1; i >= 0; i--)
                {
                    DismissedPairEntry e = _data.DismissedPairs[i];
                    if (e == null || targetKeys.Contains(MakePairKey(e.GameAId, e.GameBId)))
                    {
                        _data.DismissedPairs.RemoveAt(i);
                        removed++;
                    }
                }
                if (removed > 0)
                {
                    RebuildKeySetLocked();
                    SaveToDiskLocked();
                }
            }
        }

        public bool RestorePair(string gameAId, string gameBId)
        {
            string targetKey = MakePairKey(gameAId, gameBId);
            lock (_sync)
            {
                bool changed = false;
                for (int i = _data.DismissedPairs.Count - 1; i >= 0; i--)
                {
                    DismissedPairEntry e = _data.DismissedPairs[i];
                    if (e != null && string.Equals(MakePairKey(e.GameAId, e.GameBId), targetKey, StringComparison.OrdinalIgnoreCase))
                    {
                        _data.DismissedPairs.RemoveAt(i);
                        changed = true;
                    }
                }
                if (changed)
                {
                    RebuildKeySetLocked();
                    SaveToDiskLocked();
                }
                return changed;
            }
        }

        public void RestoreAllPairs()
        {
            lock (_sync)
            {
                if (_data.DismissedPairs.Count == 0)
                {
                    return;
                }
                _data.DismissedPairs.Clear();
                _dismissedKeySet.Clear();
                SaveToDiskLocked();
            }
        }

        private void RebuildKeySetLocked()
        {
            _dismissedKeySet.Clear();
            if (_data.DismissedPairs == null)
            {
                _data.DismissedPairs = new List<DismissedPairEntry>();
                return;
            }
            for (int i = 0; i < _data.DismissedPairs.Count; i++)
            {
                DismissedPairEntry e = _data.DismissedPairs[i];
                if (e != null && !string.IsNullOrEmpty(e.GameAId) && !string.IsNullOrEmpty(e.GameBId))
                {
                    _dismissedKeySet.Add(MakePairKey(e.GameAId, e.GameBId));
                }
            }
        }

        private void LoadFromDiskLocked()
        {
            if (!File.Exists(_filePath))
            {
                _data = new MergeStateData();
                RebuildKeySetLocked();
                return;
            }

            try
            {
                string json = File.ReadAllText(_filePath, Encoding.UTF8);
                MergeStateData parsed = !string.IsNullOrWhiteSpace(json)
                    ? JsonConvert.DeserializeObject<MergeStateData>(json)
                    : null;
                _data = parsed ?? new MergeStateData();
                if (_data.Version <= 0) _data.Version = 1;
                if (_data.AutoMergeThreshold < 80 || _data.AutoMergeThreshold > 100) _data.AutoMergeThreshold = 95;
                if (_data.CandidateThreshold < 60 || _data.CandidateThreshold > 95) _data.CandidateThreshold = 75;
                if (_data.DismissedPairs == null) _data.DismissedPairs = new List<DismissedPairEntry>();
                RebuildKeySetLocked();
            }
            catch (Exception ex)
            {
                Logger.Warn(ex, "MultilingualNames: Failed to load merge_state.json");
                _data = new MergeStateData();
                RebuildKeySetLocked();
            }
        }

        private void SaveToDiskLocked()
        {
            string dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            string json = JsonConvert.SerializeObject(_data, Formatting.Indented);
            string tmpPath = _filePath + ".tmp";
            File.WriteAllText(tmpPath, json, Utf8NoBom);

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
                    return;
                }
                catch (IOException)
                {
                    Thread.Sleep(40 * (attempt + 1));
                }
            }
        }
    }
}
