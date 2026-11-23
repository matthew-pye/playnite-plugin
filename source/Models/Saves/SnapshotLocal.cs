using CommunityToolkit.Mvvm.ComponentModel;

using Playnite;

using System.Text.Json.Serialization;

namespace Graviton.Models.Saves
{

    public partial class SnapshotLocal : ObservableObject
    {
        public int Id { get; set; }
        public int? ParentId { get; set; }
        [ObservableProperty] private bool _isPinned;
        [ObservableProperty] private bool _isPublic;
        [ObservableProperty] private bool _isHardcore;

        [ObservableProperty] private bool _isLocalCurrent;

        public DateTimeOffset? CreatedAt { get; set; }

        public LocalSave? Save { get; set; }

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
    }
}