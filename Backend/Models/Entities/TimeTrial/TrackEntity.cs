using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace RetroRewindWebsite.Models.Entities.TimeTrial;

[Table("Tracks")]
public class TrackEntity
{
    [Key]
    public int Id { get; set; }

    public required string Name { get; set; }
    public short CourseId { get; set; }
    public long? ReportId { get; set; } // CRC32 of the track's filename, sent by newer game versions. Null for removed tracks, whose filename can be reused
    public required string Category { get; set; } // "retro" or "custom" (lowercase, as stored and as filters compare it)
    public short Laps { get; set; }
    public bool SupportsGlitch { get; set; } = false; // Whether the track supports glitch runs, used for filtering
    public bool IsHidden { get; set; } = false; // Whether the track is hidden from all endpoints (removed tracks kept for data integrity)
    public int SortOrder { get; set; } // Used for sorting tracks in the UI, lower values appear first
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public virtual ICollection<GhostSubmissionEntity> GhostSubmissions { get; set; } = [];
}
