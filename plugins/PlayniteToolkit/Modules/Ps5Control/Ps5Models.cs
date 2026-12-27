using System;
using System.Collections.Generic;

namespace PlayniteToolkit
{
    public sealed class Ps5HashConfig
    {
        public const string DefaultGetUserDevicesHash = "e19583f91ba05e86572d7dc6e4a0121a75d2bc23c9fa63c3c62d1eb815769756";
        public const string DefaultGetRemoteDownloadListHash = "69d2bd08d18da3efe2902d9a97a760d436469e89551486f5985f746a026e0038";
        public const string DefaultDownloadProgressHash = "309442955add106c4539030e34b10be8618ecb93283b411918a11657288bee52";
        public const string DefaultPollDownloadProgressHash = "6e99be69c9c8660297926d80e5e76d8bd8e2cc8d7f4bdaddb7c681f89234529d";
        public const string DefaultInitiateDownloadHash = "cddb5a81da705dadf59a9ea0d791fe81d7c9631ad6a34b1a8b592d61412abb39";
        public const string DefaultGetPurchasedGameListHash = "827a423f6a8ddca4107ac01395af2ec0eafd8396fc7fa204aaf9b7ed2eefa168";

        public string GetUserDevices { get; set; }
        public string GetRemoteDownloadList { get; set; }
        public string DownloadProgress { get; set; }
        public string PollDownloadProgress { get; set; }
        public string InitiateDownload { get; set; }
        public string GetPurchasedGameList { get; set; }

        public Ps5HashConfig()
        {
            GetUserDevices = DefaultGetUserDevicesHash;
            GetRemoteDownloadList = DefaultGetRemoteDownloadListHash;
            DownloadProgress = DefaultDownloadProgressHash;
            PollDownloadProgress = DefaultPollDownloadProgressHash;
            InitiateDownload = DefaultInitiateDownloadHash;
            GetPurchasedGameList = DefaultGetPurchasedGameListHash;
        }

        public void EnsureDefaults()
        {
            if (string.IsNullOrWhiteSpace(GetUserDevices)) GetUserDevices = DefaultGetUserDevicesHash;
            if (string.IsNullOrWhiteSpace(GetRemoteDownloadList)) GetRemoteDownloadList = DefaultGetRemoteDownloadListHash;
            if (string.IsNullOrWhiteSpace(DownloadProgress)) DownloadProgress = DefaultDownloadProgressHash;
            if (string.IsNullOrWhiteSpace(PollDownloadProgress)) PollDownloadProgress = DefaultPollDownloadProgressHash;
            if (string.IsNullOrWhiteSpace(InitiateDownload)) InitiateDownload = DefaultInitiateDownloadHash;
            if (string.IsNullOrWhiteSpace(GetPurchasedGameList)) GetPurchasedGameList = DefaultGetPurchasedGameListHash;
        }
    }

    public sealed class Ps5StorageDriveInfo
    {
        public string DriveKey { get; set; }
        public long FreeBytes { get; set; }
        public long TotalBytes { get; set; }

        public long UsedBytes
        {
            get { return TotalBytes > FreeBytes ? (TotalBytes - FreeBytes) : 0; }
        }

        public double UsedPercent
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                double pct = (UsedBytes * 100.0) / TotalBytes;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                return pct;
            }
        }

        public string DisplayLabel
        {
            get { return Ps5FormatHelper.TranslateStorageDrive(DriveKey); }
        }
    }

    public sealed class Ps5InstalledGame
    {
        public string TitleId { get; set; }
        public string ShortTitleId { get; set; }
        public string Name { get; set; }
        public string Title { get; set; }
        public long InstallationSizeBytes { get; set; }
        public string MediaUrl { get; set; }
        public string StorageLocation { get; set; }
        public string DisplayLocationSpace { get; set; }
        public string InstalledVersion { get; set; }
        public string DiscStatus { get; set; }
        public List<string> TargetPlatforms { get; set; }

        public Ps5InstalledGame()
        {
            TargetPlatforms = new List<string>();
        }

        public string EffectiveShortTitleId
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(ShortTitleId)) return ShortTitleId.Trim();
                return Ps5FormatHelper.ToShortTitleId(TitleId);
            }
        }

        public string EffectiveStorageLocation
        {
            get { return string.IsNullOrWhiteSpace(StorageLocation) ? "embedded" : StorageLocation.Trim(); }
        }

        public string StorageLabel
        {
            get { return Ps5FormatHelper.TranslateStorageDrive(StorageLocation); }
        }

        public string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Name)) return Name;
                if (!string.IsNullOrWhiteSpace(Title)) return Title;
                return TitleId ?? string.Empty;
            }
        }
    }

    public sealed class Ps5DeviceInfo
    {
        public string Duid { get; set; }
        public string CanDuid { get; set; }
        public string DeviceName { get; set; }
        public string DevicePlatform { get; set; }
        public long AvailableSpaceBytes { get; set; }
        public List<Ps5StorageDriveInfo> StorageDrives { get; set; }
        public List<string> WakeupEnabledPowerModes { get; set; }
        public List<string> EnabledFeatures { get; set; }
        public List<Ps5InstalledGame> InstalledGames { get; set; }

        public Ps5DeviceInfo()
        {
            StorageDrives = new List<Ps5StorageDriveInfo>();
            WakeupEnabledPowerModes = new List<string>();
            EnabledFeatures = new List<string>();
            InstalledGames = new List<Ps5InstalledGame>();
        }

        public bool SupportsCloudCommands
        {
            get { return !string.IsNullOrWhiteSpace(CanDuid); }
        }

        public long TotalFreeSpaceBytes
        {
            get
            {
                if (StorageDrives != null && StorageDrives.Count > 0)
                {
                    long sum = 0;
                    for (int i = 0; i < StorageDrives.Count; i++)
                    {
                        if (StorageDrives[i] != null && StorageDrives[i].FreeBytes > 0) sum += StorageDrives[i].FreeBytes;
                    }
                    return sum;
                }
                return AvailableSpaceBytes;
            }
        }

        public long TotalCapacityBytes
        {
            get
            {
                if (StorageDrives != null && StorageDrives.Count > 0)
                {
                    long sum = 0;
                    for (int i = 0; i < StorageDrives.Count; i++)
                    {
                        if (StorageDrives[i] != null && StorageDrives[i].TotalBytes > 0) sum += StorageDrives[i].TotalBytes;
                    }
                    return sum;
                }
                return 0;
            }
        }

        public long TotalInstalledBytes
        {
            get
            {
                long sum = 0;
                if (InstalledGames != null)
                {
                    for (int i = 0; i < InstalledGames.Count; i++)
                    {
                        if (InstalledGames[i] != null && InstalledGames[i].InstallationSizeBytes > 0)
                        {
                            sum += InstalledGames[i].InstallationSizeBytes;
                        }
                    }
                }
                return sum;
            }
        }

        public string DisplayLabel
        {
            get
            {
                string name = string.IsNullOrWhiteSpace(DeviceName) ? "PlayStation 主机" : DeviceName;
                string plat = string.IsNullOrWhiteSpace(DevicePlatform) ? "PS5" : DevicePlatform;
                return name + " [" + plat + "]";
            }
        }

        public override string ToString()
        {
            return DisplayLabel;
        }
    }

    public sealed class Ps5DeleteTitleTarget
    {
        public string TitleId { get; set; }
        public string Storage { get; set; }
    }

    public sealed class Ps5CanCommandStatus
    {
        public string CommandId { get; set; }
        public string CommandStatus { get; set; }
        public string CommandResult { get; set; }
        public int PollIntervalSeconds { get; set; }
        public string ErrorMessage { get; set; }
        public List<string> CompletedTitleIds { get; set; }

        public Ps5CanCommandStatus()
        {
            CompletedTitleIds = new List<string>();
            PollIntervalSeconds = 3;
        }

        public bool IsCompleted
        {
            get { return string.Equals(CommandStatus, "COMPLETED", StringComparison.OrdinalIgnoreCase); }
        }

        public bool IsSucceeded
        {
            get
            {
                if (!IsCompleted) return false;
                if (string.IsNullOrWhiteSpace(CommandResult)) return string.IsNullOrEmpty(ErrorMessage);
                return string.Equals(CommandResult, "SUCCEEDED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(CommandResult, "SUCCESS", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(CommandResult, "PARTIALLY_SUCCEEDED", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(CommandResult, "PARTIALLYSUCCEEDED", StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    public sealed class Ps5DownloadItem
    {
        public string EntitlementId { get; set; }
        public string TitleId { get; set; }
        public string Title { get; set; }
        public string Platform { get; set; }
        public string Status { get; set; }
        public string ReasonCode { get; set; }
        public string MediaUrl { get; set; }
    }

    public sealed class Ps5DownloadProgress
    {
        public string CommandId { get; set; }
        public long DownloadedBytes { get; set; }
        public long PlayableBytes { get; set; }
        public long TotalBytes { get; set; }
        public int RemainingSeconds { get; set; }
        public int PollIntervalSeconds { get; set; }
        public string Status { get; set; }

        public double ProgressPercent
        {
            get
            {
                if (TotalBytes <= 0) return 0;
                double pct = (DownloadedBytes * 100.0) / TotalBytes;
                if (pct < 0) pct = 0;
                if (pct > 100) pct = 100;
                return pct;
            }
        }
    }

    public sealed class Ps5ScheduleResult
    {
        public bool Success { get; set; }
        public string EntitlementId { get; set; }
        public string ErrorCode { get; set; }
        public string ReasonCode { get; set; }
        public string Message { get; set; }
    }

    public sealed class Ps5EntitlementEntry
    {
        public string TitleId { get; set; }
        public string EntitlementId { get; set; }
        public string ProductId { get; set; }
        public string Name { get; set; }
        public string Platform { get; set; }
        public bool IsDownloadable { get; set; }
        public bool IsActive { get; set; }
    }

    public sealed class Ps5LanHostInfo
    {
        public string IpAddress { get; set; }
        public int StatusCode { get; set; }
        public string StatusMessage { get; set; }
        public string HostId { get; set; }
        public string HostName { get; set; }
        public string HostType { get; set; }
        public string SystemVersion { get; set; }
        public string DdpVersion { get; set; }
        public int RequestPort { get; set; }
        public DateTime DiscoveredUtc { get; set; }

        public bool IsAwake
        {
            get { return StatusCode == 200; }
        }

        public bool IsStandby
        {
            get { return StatusCode == 620; }
        }

        public string PowerStateText
        {
            get
            {
                if (StatusCode == 200) return "已开机 (200 Ok)";
                if (StatusCode == 620) return "待机休眠 (620 Standby)";
                if (StatusCode > 0) return "状态 " + StatusCode + " " + (StatusMessage ?? string.Empty);
                return "未检测到";
            }
        }
    }

    public sealed class Ps5SyncResult
    {
        public bool Success { get; set; }
        public string ErrorMessage { get; set; }
        public string DeviceName { get; set; }
        public int DeviceInstalledTotal { get; set; }
        public long DeviceInstalledBytes { get; set; }
        public int MatchedPlayniteInstalled { get; set; }
        public int NewlyMarkedInstalled { get; set; }
        public int NewlyMarkedUninstalled { get; set; }
        public int UpdatedSizeCount { get; set; }
    }

    public sealed class Ps5ActiveDownloadState
    {
        public Guid PlayniteGameId { get; set; }
        public string GameName { get; set; }
        public string TitleId { get; set; }
        public string EntitlementId { get; set; }
        public string DeviceDuid { get; set; }
        public string DeviceName { get; set; }
        public string Status { get; set; }
        public long DownloadedBytes { get; set; }
        public long TotalBytes { get; set; }
        public int RemainingSeconds { get; set; }
        public DateTime StartedUtc { get; set; }
        public DateTime LastUpdatedUtc { get; set; }
    }

    public static class Ps5FormatHelper
    {
        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            const double kb = 1024.0;
            const double mb = kb * 1024.0;
            const double gb = mb * 1024.0;
            const double tb = gb * 1024.0;
            if (bytes >= tb) return string.Format("{0:0.00} TB", bytes / tb);
            if (bytes >= gb) return string.Format("{0:0.00} GB", bytes / gb);
            if (bytes >= mb) return string.Format("{0:0.0} MB", bytes / mb);
            if (bytes >= kb) return string.Format("{0:0.0} KB", bytes / kb);
            return bytes + " B";
        }

        public static string FormatRemainingSeconds(int seconds)
        {
            if (seconds <= 0) return "--";
            TimeSpan ts = TimeSpan.FromSeconds(seconds);
            if (ts.TotalHours >= 1.0)
            {
                return string.Format("{0} 小时 {1} 分钟", (int)ts.TotalHours, ts.Minutes);
            }
            if (ts.TotalMinutes >= 1.0)
            {
                return string.Format("{0} 分钟 {1} 秒", ts.Minutes, ts.Seconds);
            }
            return ts.Seconds + " 秒";
        }

        public static string TranslateDownloadStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return "未知";
            switch (status.Trim().ToUpperInvariant())
            {
                case "PLAYABLE": return "已可游玩 / 完成";
                case "INSTALLED": return "已安装";
                case "DOWNLOADING": return "下载中";
                case "INSTALLING": return "安装中";
                case "QUEUED": return "排队中";
                case "SCHEDULED": return "已调度（等待主机拉取）";
                case "PAUSED": return "已暂停";
                case "STOPPED": return "已停止 / 未开始";
                case "FAILED": return "失败";
                case "CANCELLED":
                case "CANCELED": return "已取消";
                default: return status;
            }
        }

        public static string ToShortTitleId(string npTitleId)
        {
            if (string.IsNullOrWhiteSpace(npTitleId)) return string.Empty;
            string s = npTitleId.Trim().ToUpperInvariant();
            if (s.EndsWith("_00", StringComparison.Ordinal))
            {
                return s.Substring(0, s.Length - 3);
            }
            return s;
        }

        public static string TranslateStorageDrive(string storageKey)
        {
            if (string.IsNullOrWhiteSpace(storageKey)) return "未知存储";
            switch (storageKey.Trim().ToLowerInvariant())
            {
                case "embedded": return "机身 SSD";
                case "m2extended": return "M.2 扩展 SSD";
                case "mounted": return "外置 USB";
                default: return storageKey;
            }
        }

        public static string TranslateDiscStatus(string disc)
        {
            if (string.IsNullOrWhiteSpace(disc)) return string.Empty;
            switch (disc.Trim().ToLowerInvariant())
            {
                case "available": return "光盘在驱";
                case "unavailable": return "需插光盘";
                case "inapplicable": return string.Empty;
                default: return string.Empty;
            }
        }
    }
}
