using System;
using System.Collections.Generic;
using System.ComponentModel;
using Playnite.SDK;

namespace PlayniteToolkit
{
    public sealed class ToolkitSettings
    {
        // Module 1: Multilingual Names & Search
        public bool EnableMultilingualDisplay { get; set; }
        public bool EnableMultilingualAutoFetch { get; set; }
        public bool EnableAutoNormalizeCjkNames { get; set; }
        public bool EnableMultilingualSearch { get; set; }

        // Module 2: Cross-Platform Merge Manager
        public bool EnableCrossPlatformMerge { get; set; }
        public bool ShowMergeSidebarItem { get; set; }
        public bool AutoMergeOnLibraryUpdate { get; set; }
        public int AutoMergeThreshold { get; set; }
        public int CandidateThreshold { get; set; }
        public string MergeSortMode { get; set; }

        // UI Display Preferences
        public bool CompactManagerRows { get; set; }
        public bool Ps5InstalledOnlyInLibrary { get; set; }
        public string Ps5InstalledSortMode { get; set; }
        public bool Ps5UninstalledDownloadableOnly { get; set; }

        // Module 3: PSN Trophy Strict Match
        public bool EnablePsnTrophyStrictMatch { get; set; }

        // Module 4: WinCondition Auto Beaten Tracker & Badge
        public bool EnableAutoBeatenTracker { get; set; }
        public bool AutoBeatenAutoApply { get; set; }
        public bool AutoBeatenAllowProgressionFallback { get; set; }
        public bool AutoBeatenSyncAcrossGroups { get; set; }
        public bool ShowBeatenBadge { get; set; }
        public Guid TargetBeatenStatusId { get; set; }

        // Module 5: CompletionStatus Custom Group Ordering
        public bool EnableCustomGroupOrder { get; set; }
        public List<Guid> CompletionStatusOrder { get; set; }

        // Module 6: TrueGaming Request Throttling & Scope Filter
        public bool EnableTrueGamingThrottle { get; set; }
        public int TrueGamingMinIntervalMs { get; set; }
        public int TrueGamingMax429Retries { get; set; }
        public int TrueGamingCooldownMinutes { get; set; }
        public bool TrueGamingSkipZeroUnlocked { get; set; }
        public bool TrueGamingSkipCompleted { get; set; }
        public bool TrueGamingSkipTrueAchievements { get; set; }
        public bool TrueGamingPreferTrueTrophies { get; set; }

        // Module 7: Demo/Bonus Auto Exclusion, Same-Platform Copy Diff, Group PS Plus Badge & Platform Icon Grouping
        public bool EnableAutoExcludeDemos { get; set; }
        public bool ShowCopyDiffBadge { get; set; }
        public bool ShowGroupPsPlusBadge { get; set; }
        public bool GroupSamePlatformIcons { get; set; }
        public bool DisableSourceIconDoubleClickLaunch { get; set; }

        // Module 8: PS5 Remote Control, SSD Installed Sync & LAN Wake
        public bool EnablePs5RemoteControl { get; set; }
        public bool AutoSyncPs5InstalledOnStartup { get; set; }
        public bool AutoSyncPs5InstalledOnLibraryUpdate { get; set; }
        public bool ShowPs5SidebarItem { get; set; }
        public string SelectedPs5DeviceDuid { get; set; }
        public string SelectedPs5DeviceName { get; set; }
        public string Ps5LanHostIp { get; set; }
        public string Ps5PlayMode { get; set; }
        public string Ps5RemotePlayExePath { get; set; }
        public string Ps5RemotePlayArgs { get; set; }
        public bool Ps5WakeBeforeRemotePlay { get; set; }

        public ToolkitSettings()
        {
            EnableMultilingualDisplay = true;
            EnableMultilingualAutoFetch = true;
            EnableAutoNormalizeCjkNames = true;
            EnableMultilingualSearch = true;

            EnableCrossPlatformMerge = true;
            ShowMergeSidebarItem = true;
            AutoMergeOnLibraryUpdate = true;
            AutoMergeThreshold = 95;
            CandidateThreshold = 75;
            MergeSortMode = "Playtime";

            CompactManagerRows = false;
            Ps5InstalledOnlyInLibrary = false;
            Ps5InstalledSortMode = "Size";
            Ps5UninstalledDownloadableOnly = false;

            EnablePsnTrophyStrictMatch = true;

            EnableAutoBeatenTracker = true;
            AutoBeatenAutoApply = true;
            AutoBeatenAllowProgressionFallback = true;
            AutoBeatenSyncAcrossGroups = true;
            ShowBeatenBadge = true;
            TargetBeatenStatusId = Guid.Empty;

            EnableCustomGroupOrder = true;
            CompletionStatusOrder = new List<Guid>();

            EnableTrueGamingThrottle = true;
            TrueGamingMinIntervalMs = 1500;
            TrueGamingMax429Retries = 3;
            TrueGamingCooldownMinutes = 3;
            TrueGamingSkipZeroUnlocked = true;
            TrueGamingSkipCompleted = false;
            TrueGamingSkipTrueAchievements = true;
            TrueGamingPreferTrueTrophies = true;

            EnableAutoExcludeDemos = true;
            ShowCopyDiffBadge = true;
            ShowGroupPsPlusBadge = true;
            GroupSamePlatformIcons = true;
            DisableSourceIconDoubleClickLaunch = true;

            EnablePs5RemoteControl = true;
            AutoSyncPs5InstalledOnStartup = true;
            AutoSyncPs5InstalledOnLibraryUpdate = true;
            ShowPs5SidebarItem = true;
            SelectedPs5DeviceDuid = string.Empty;
            SelectedPs5DeviceName = string.Empty;
            Ps5LanHostIp = string.Empty;
            Ps5PlayMode = "Ask";
            Ps5RemotePlayExePath = string.Empty;
            Ps5RemotePlayArgs = string.Empty;
            Ps5WakeBeforeRemotePlay = true;
        }

        public ToolkitSettings Clone()
        {
            var copy = new ToolkitSettings();
            copy.EnableMultilingualDisplay = EnableMultilingualDisplay;
            copy.EnableMultilingualAutoFetch = EnableMultilingualAutoFetch;
            copy.EnableAutoNormalizeCjkNames = EnableAutoNormalizeCjkNames;
            copy.EnableMultilingualSearch = EnableMultilingualSearch;

            copy.EnableCrossPlatformMerge = EnableCrossPlatformMerge;
            copy.ShowMergeSidebarItem = ShowMergeSidebarItem;
            copy.AutoMergeOnLibraryUpdate = AutoMergeOnLibraryUpdate;
            copy.AutoMergeThreshold = AutoMergeThreshold;
            copy.CandidateThreshold = CandidateThreshold;
            copy.MergeSortMode = MergeSortMode;

            copy.CompactManagerRows = CompactManagerRows;
            copy.Ps5InstalledOnlyInLibrary = Ps5InstalledOnlyInLibrary;
            copy.Ps5InstalledSortMode = Ps5InstalledSortMode;
            copy.Ps5UninstalledDownloadableOnly = Ps5UninstalledDownloadableOnly;

            copy.EnablePsnTrophyStrictMatch = EnablePsnTrophyStrictMatch;

            copy.EnableAutoBeatenTracker = EnableAutoBeatenTracker;
            copy.AutoBeatenAutoApply = AutoBeatenAutoApply;
            copy.AutoBeatenAllowProgressionFallback = AutoBeatenAllowProgressionFallback;
            copy.AutoBeatenSyncAcrossGroups = AutoBeatenSyncAcrossGroups;
            copy.ShowBeatenBadge = ShowBeatenBadge;
            copy.TargetBeatenStatusId = TargetBeatenStatusId;

            copy.EnableCustomGroupOrder = EnableCustomGroupOrder;
            copy.CompletionStatusOrder = CompletionStatusOrder != null
                ? new List<Guid>(CompletionStatusOrder)
                : new List<Guid>();

            copy.EnableTrueGamingThrottle = EnableTrueGamingThrottle;
            copy.TrueGamingMinIntervalMs = TrueGamingMinIntervalMs;
            copy.TrueGamingMax429Retries = TrueGamingMax429Retries;
            copy.TrueGamingCooldownMinutes = TrueGamingCooldownMinutes;
            copy.TrueGamingSkipZeroUnlocked = TrueGamingSkipZeroUnlocked;
            copy.TrueGamingSkipCompleted = TrueGamingSkipCompleted;
            copy.TrueGamingSkipTrueAchievements = TrueGamingSkipTrueAchievements;
            copy.TrueGamingPreferTrueTrophies = TrueGamingPreferTrueTrophies;

            copy.EnableAutoExcludeDemos = EnableAutoExcludeDemos;
            copy.ShowCopyDiffBadge = ShowCopyDiffBadge;
            copy.ShowGroupPsPlusBadge = ShowGroupPsPlusBadge;
            copy.GroupSamePlatformIcons = GroupSamePlatformIcons;
            copy.DisableSourceIconDoubleClickLaunch = DisableSourceIconDoubleClickLaunch;

            copy.EnablePs5RemoteControl = EnablePs5RemoteControl;
            copy.AutoSyncPs5InstalledOnStartup = AutoSyncPs5InstalledOnStartup;
            copy.AutoSyncPs5InstalledOnLibraryUpdate = AutoSyncPs5InstalledOnLibraryUpdate;
            copy.ShowPs5SidebarItem = ShowPs5SidebarItem;
            copy.SelectedPs5DeviceDuid = SelectedPs5DeviceDuid;
            copy.SelectedPs5DeviceName = SelectedPs5DeviceName;
            copy.Ps5LanHostIp = Ps5LanHostIp;
            copy.Ps5PlayMode = Ps5PlayMode;
            copy.Ps5RemotePlayExePath = Ps5RemotePlayExePath;
            copy.Ps5RemotePlayArgs = Ps5RemotePlayArgs;
            copy.Ps5WakeBeforeRemotePlay = Ps5WakeBeforeRemotePlay;
            return copy;
        }

        public void Normalize()
        {
            if (AutoMergeThreshold < 80 || AutoMergeThreshold > 100)
            {
                AutoMergeThreshold = 95;
            }
            if (CandidateThreshold < 60 || CandidateThreshold > 95)
            {
                CandidateThreshold = 75;
            }
            if (CompletionStatusOrder == null)
            {
                CompletionStatusOrder = new List<Guid>();
            }
            if (TrueGamingMinIntervalMs < 300 || TrueGamingMinIntervalMs > 15000)
            {
                TrueGamingMinIntervalMs = 1500;
            }
            if (TrueGamingMax429Retries < 0 || TrueGamingMax429Retries > 5)
            {
                TrueGamingMax429Retries = 3;
            }
            if (TrueGamingCooldownMinutes < 1 || TrueGamingCooldownMinutes > 15)
            {
                TrueGamingCooldownMinutes = 3;
            }
            if (string.IsNullOrWhiteSpace(Ps5PlayMode) ||
                (!string.Equals(Ps5PlayMode, "Ask", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(Ps5PlayMode, "CloudLaunch", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(Ps5PlayMode, "WakeLan", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(Ps5PlayMode, "RemotePlay", StringComparison.OrdinalIgnoreCase)))
            {
                Ps5PlayMode = "Ask";
            }
            if (string.IsNullOrWhiteSpace(MergeSortMode)) MergeSortMode = "Playtime";
            if (string.IsNullOrWhiteSpace(Ps5InstalledSortMode)) Ps5InstalledSortMode = "Size";
            if (SelectedPs5DeviceDuid == null) SelectedPs5DeviceDuid = string.Empty;
            if (SelectedPs5DeviceName == null) SelectedPs5DeviceName = string.Empty;
            if (Ps5LanHostIp == null) Ps5LanHostIp = string.Empty;
            if (Ps5RemotePlayExePath == null) Ps5RemotePlayExePath = string.Empty;
            if (Ps5RemotePlayArgs == null) Ps5RemotePlayArgs = string.Empty;
        }
    }

    public sealed class ToolkitSettingsViewModel : ISettings, INotifyPropertyChanged
    {
        private readonly PlayniteToolkitPlugin _plugin;
        private ToolkitSettings _settings;
        private ToolkitSettings _editingClone;

        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler SettingsReloaded;

        public ToolkitSettings Settings
        {
            get { return _settings; }
            private set
            {
                _settings = value ?? new ToolkitSettings();
                _settings.Normalize();
                OnPropertyChanged("Settings");
                RaiseSettingsReloaded();
            }
        }

        public PlayniteToolkitPlugin Plugin
        {
            get { return _plugin; }
        }

        public ToolkitSettingsViewModel(PlayniteToolkitPlugin plugin, ToolkitSettings initialSettings)
        {
            _plugin = plugin;
            _settings = initialSettings != null ? initialSettings : new ToolkitSettings();
            _settings.Normalize();
        }

        public void ReplaceFromExternal(ToolkitSettings updated)
        {
            if (updated == null)
            {
                return;
            }
            Settings = updated.Clone();
        }

        public void BeginEdit()
        {
            if (_plugin != null)
            {
                _plugin.PullSubStoresIntoSettings(_settings);
            }
            _settings.Normalize();
            _editingClone = _settings.Clone();
            RaiseSettingsReloaded();
        }

        public void CancelEdit()
        {
            if (_editingClone != null)
            {
                Settings = _editingClone.Clone();
            }
        }

        public void EndEdit()
        {
            _settings.Normalize();
            if (_plugin != null)
            {
                _plugin.SaveAndApplySettings(_settings);
            }
            _editingClone = null;
            RaiseSettingsReloaded();
        }

        public bool VerifySettings(out List<string> errors)
        {
            errors = new List<string>();
            if (_settings == null)
            {
                errors.Add(Loc.Get("LOCPlayniteToolkit_Settings_ErrNull", "Settings object is null."));
                return false;
            }
            if (_settings.AutoMergeThreshold < 80 || _settings.AutoMergeThreshold > 100)
            {
                errors.Add(Loc.Get("LOCPlayniteToolkit_Settings_ErrAutoMergeRange", "Auto-merge confidence threshold must be between 80% and 100%."));
            }
            if (_settings.CandidateThreshold < 60 || _settings.CandidateThreshold > 95)
            {
                errors.Add(Loc.Get("LOCPlayniteToolkit_Settings_ErrCandidateRange", "Candidate match threshold must be between 60% and 95%."));
            }
            return errors.Count == 0;
        }

        private void OnPropertyChanged(string propertyName)
        {
            PropertyChangedEventHandler handler = PropertyChanged;
            if (handler != null)
            {
                handler(this, new PropertyChangedEventArgs(propertyName));
            }
        }

        private void RaiseSettingsReloaded()
        {
            EventHandler handler = SettingsReloaded;
            if (handler != null)
            {
                try { handler(this, EventArgs.Empty); } catch { }
            }
        }
    }
}
