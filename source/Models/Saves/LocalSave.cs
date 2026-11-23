namespace Graviton.Models.Saves
{
    public partial class LocalSave
    {
        public int Id { get; set; }

        public string? FileName { get; set; }
        public long? FileSize { get; set; }
        public List<string> SourcePaths { get; set; } = new();

        public string? Format { get; set; } // Do we need this?   
        public SaveLayoutTypes Type { get; set; } = SaveLayoutTypes.Single;
        public SaveMatchStyle MatchedBy { get; set; } = SaveMatchStyle.None; 

        public DateTimeOffset LastWriteUtc { get; set; }
        public string? Hash { get; set; }                              

    }

    public partial class LocalCardSave : LocalSave
    {
        public List<int> LinkedROMs { get; set; } = new();
    }
}