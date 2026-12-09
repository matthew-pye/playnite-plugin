using CommunityToolkit.Mvvm.ComponentModel;

using Graviton.Models.RomM.Saves;

using Playnite;

using System.Text.Json.Serialization;

namespace Graviton.Models.Saves
{
    public partial class SnapshotLocal : ObservableObject
    {
        public int Id { get; set; }
        public int? ParentId { get; set; }

        [ObservableProperty] private bool _isCurrent;
        [ObservableProperty] private bool _isPinned;
        [ObservableProperty] private bool _isPublic;
        [ObservableProperty] private bool _isHardcore;

        [ObservableProperty] private string? _kind;

        [ObservableProperty] private string? _deviceName;

        [ObservableProperty] private DateTimeOffset? _createdAt;

        public int? SaveID { get; set; }
        public string? SaveShape { get; set; }
        public string? SaveFormat { get; set; }
        public string? SaveHash { get; set; }
        public string? SaveDownloadURL { get; set; }

        [JsonIgnore]
        public string FormattedCreatedAt
        {
            get
            {
                if (CreatedAt == null)
                    return Loc.GetString("Unknown");

                var difference = DateTime.Now - (CreatedAt ?? DateTime.MinValue);

                if (difference.TotalSeconds < 60)
                    return Playnite.Loc.GetString("TimeSecondsAgo", ("Count", difference.TotalSeconds.ToString("F0")));

                if (difference.TotalMinutes < 60)
                    return Playnite.Loc.GetString("TimeMinutesAgo", ("Count", difference.TotalMinutes.ToString("F0")));

                var daysAgo = (DateTime.Today - CreatedAt!.Value.ToLocalTime().Date).Days;

                if (daysAgo == 0)
                    return Playnite.Loc.GetString("TimeHoursAgo", ("Count", difference.TotalHours.ToString("F0")));

                if (daysAgo == 1)
                    return Playnite.Loc.GetString("TimeYesterday", ("Time", CreatedAt!.Value.ToLocalTime().ToString("t")));

                return Playnite.Loc.GetString("TimeDaysAgo", ("Count", daysAgo));
            }
        }

        public void Update(RomMSnapshot snapshot)
        {
            Id = snapshot.Id;
            ParentId = snapshot.ParentSnapshotId;
            IsPinned = snapshot.IsPinned;
            IsPublic = snapshot.IsPublic;
            IsHardcore = snapshot.IsHardcore;

            Kind = snapshot.Kind;

            CreatedAt = snapshot.CreatedAt;

            SaveID = snapshot.Save?.Id;
            SaveShape = snapshot.Save?.Shape;
            SaveFormat = snapshot.Save?.Format;
            SaveHash = snapshot.Save?.ContentHash;
            SaveDownloadURL = snapshot.Save?.DownloadPath;

            DeviceName = snapshot.Device?.Name;

        }

        public static SnapshotLocal Build(RomMSnapshot snapshot)
        {
            return new SnapshotLocal
            {
                Id = snapshot.Id,
                ParentId = snapshot.ParentSnapshotId,

                IsPinned = snapshot.IsPinned,
                IsPublic = snapshot.IsPublic,
                IsHardcore = snapshot.IsHardcore,

                Kind = snapshot.Kind,

                CreatedAt = snapshot.CreatedAt,

                SaveID = snapshot.Save?.Id,
                SaveShape = snapshot.Save?.Shape,
                SaveFormat = snapshot.Save?.Format,
                SaveHash = snapshot.Save?.ContentHash,
                SaveDownloadURL = snapshot.Save?.DownloadPath,

                DeviceName = snapshot.Device?.Name
            };
        }
    }
}