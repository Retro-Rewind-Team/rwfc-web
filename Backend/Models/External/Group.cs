namespace RetroRewindWebsite.Models.External;

public class Group
{
    public required string Id { get; set; }
    public required string Game { get; set; }
    public DateTime Created { get; set; }
    public required string Type { get; set; }
    public bool Suspend { get; set; }
    public string? Host { get; set; }
    public string? Rk { get; set; }
    public required Dictionary<string, ExternalPlayer> Players { get; set; }
    public Race? Race { get; set; }
}

public class Race
{
    public int Num { get; set; }
    // Older game versions send TrackEntity.CourseId, newer ones TrackEntity.ReportId (standard Wii tracks
    // keep their small ID). Must be a long: one value that doesn't fit fails the whole room list.
    public long Course { get; set; }
    public int Cc { get; set; } // Engine class, same as RaceResultEntity.EngineClassId
}
