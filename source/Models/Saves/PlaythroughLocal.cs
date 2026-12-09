using CommunityToolkit.Mvvm.ComponentModel;

using Playnite;

using System.Collections.ObjectModel;
using System.Text.Json.Serialization;

namespace Graviton.Models.Saves
{
    public enum ChannelStatus
    {
        Unknown,
        PendingCreate,
        Available,
        Deleted,
        Detached
    }

    public partial class PlaythroughLocal : ObservableObject
    {
        public Guid LocalID { get; set; } = Guid.NewGuid();

        public string ChannelId { get; set; } = Guid.NewGuid().ToString();
        [ObservableProperty] private string _name = "default";
        [ObservableProperty] private bool _isActive;
        [ObservableProperty] private bool _isPublic;

        public ChannelStatus Status { get; set; } = ChannelStatus.PendingCreate;

        public ObservableCollection<SnapshotLocal> Snapshots { get; set; } = new();
        [JsonIgnore] public SnapshotLocal? CurrentSnapshot => Snapshots.FirstOrDefault(x => x.IsCurrent);

        public int? HeldSnapshotId { get; set; }
        public string? HeldHash { get; set; }

        public string? OwnerName { get; set; }

        public List<string> SavePaths { get; set; } = new();

        // [JsonIgnore]
        // public string? FullScreenshotPath => $"{GravitonPlugin.Instance.Settings.Host}{ScreenshotPath}"

        // public string? ScreenshotPath { get; set; } 

        public int? LastSeenRemoteCurrentId { get; set; }
        public DateTimeOffset? LastSeenRemoteCurrentCreatedAt { get; set; }
        public DateTimeOffset? LastSeenRemoteUpdatedAt { get; set; }
        public DateTimeOffset? LastSeenRemoteAt { get; set; }


        [JsonIgnore]
        public string FormattedLastUpdated
        {
            get
            {
                if (LastSeenRemoteUpdatedAt == null)
                    return Loc.GetString("Unknown");

                var difference = DateTime.Now - (LastSeenRemoteUpdatedAt ?? DateTime.MinValue);

                if (difference.TotalSeconds < 60)
                    return Playnite.Loc.GetString("TimeSecondsAgo", ("Count", difference.TotalSeconds.ToString("F0")));

                if (difference.TotalMinutes < 60)
                    return Playnite.Loc.GetString("TimeMinutesAgo", ("Count", difference.TotalMinutes.ToString("F0")));

                var daysAgo = (DateTime.Today - LastSeenRemoteUpdatedAt!.Value.ToLocalTime().Date).Days;

                if (daysAgo == 0)
                    return Playnite.Loc.GetString("TimeHoursAgo", ("Count", difference.TotalHours.ToString("F0")));

                if (daysAgo == 1)
                    return Playnite.Loc.GetString("TimeYesterday", ("Time", LastSeenRemoteUpdatedAt!.Value.ToLocalTime().ToString("t")));

                return Playnite.Loc.GetString("TimeDaysAgo", ("Count", daysAgo));
            }
        }
    }
}