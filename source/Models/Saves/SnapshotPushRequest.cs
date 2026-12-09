namespace Graviton.Models.Saves
{
    public class SnapshotPushRequest
    {
        public int RomId { get; set; }
        public Guid LocalPlaythroughId { get; set; }
        public string? ChannelId { get; set; } = Guid.NewGuid().ToString();
        public string ChannelLabel { get; set; } = "";
        public bool ChannelPendingCreate { get; set; } = false;

        public Guid Id { get; set; } = Guid.NewGuid();
        public int? ExpectedCurrentId { get; set; }
        public int? ParentSnapshotId { get; set; }

        public string StagedPath { get; set; } = "";
        public string BackupPath { get; set; } = "";
        public string ContentHash { get; set; } = "";
        public string Shape { get; set; } = "SINGLE";  
        public string Format { get; set; } = "native";  
        public string? ScreenshotPath { get; set; }
        
        // public string? SaveStatePath { get; set; }

        public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
        
        // public string? LastError { get; set; }
        // public int? tries { get; set; }

    }

    public enum SnapshotPushResult
    {
        Success,
        Unchanged,
        Branched,
        TimedOut,
        LocalStoreFailed,
        ChannelMissing,
        HashMismatch,
        ServerError,
        ServerOffline,
        Rejected,
        Failed
    }
}