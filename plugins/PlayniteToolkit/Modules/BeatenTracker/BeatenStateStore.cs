using System;
using System.IO;
using System.Text;
using Newtonsoft.Json;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public sealed class BeatenStateStore
    {
        private static readonly ILogger Logger = LogManager.GetLogger();
        private readonly object _sync = new object();
        private readonly string _stateFilePath;
        private AutoBeatenState _state;

        public BeatenStateStore(string userDataDir)
        {
            if (string.IsNullOrEmpty(userDataDir))
            {
                userDataDir = Path.GetTempPath();
            }
            if (!Directory.Exists(userDataDir))
            {
                Directory.CreateDirectory(userDataDir);
            }
            _stateFilePath = Path.Combine(userDataDir, "auto_beaten_state.json");
            _state = LoadInternal();
        }

        public string StateFilePath
        {
            get { return _stateFilePath; }
        }

        public AutoBeatenState GetState()
        {
            lock (_sync)
            {
                return _state;
            }
        }

        public void Save()
        {
            lock (_sync)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_stateFilePath);
                    if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    {
                        Directory.CreateDirectory(dir);
                    }

                    string json = JsonConvert.SerializeObject(_state, Formatting.Indented);
                    string tmp = _stateFilePath + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(_stateFilePath))
                    {
                        File.Copy(tmp, _stateFilePath, true);
                        File.Delete(tmp);
                    }
                    else
                    {
                        File.Move(tmp, _stateFilePath);
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error(ex, "[AutoBeatenTracker] Failed to save state file: " + _stateFilePath);
                }
            }
        }

        private AutoBeatenState LoadInternal()
        {
            try
            {
                if (File.Exists(_stateFilePath))
                {
                    string json = File.ReadAllText(_stateFilePath, Encoding.UTF8);
                    AutoBeatenState loaded = JsonConvert.DeserializeObject<AutoBeatenState>(json);
                    if (loaded != null)
                    {
                        if (loaded.CompletionStatusOrder == null)
                        {
                            loaded.CompletionStatusOrder = new System.Collections.Generic.List<Guid>();
                        }
                        if (loaded.ExcludedGameIds == null)
                        {
                            loaded.ExcludedGameIds = new System.Collections.Generic.List<Guid>();
                        }
                        if (loaded.AutoMarkedRecords == null)
                        {
                            loaded.AutoMarkedRecords = new System.Collections.Generic.Dictionary<string, AutoMarkedRecord>(StringComparer.OrdinalIgnoreCase);
                        }
                        return loaded;
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error(ex, "[AutoBeatenTracker] Failed to load state file; starting fresh.");
            }

            return new AutoBeatenState();
        }
    }
}
