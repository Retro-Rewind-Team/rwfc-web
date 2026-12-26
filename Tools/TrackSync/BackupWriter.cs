namespace TrackSync;

using System.Text.Json;
using System.Text.Json.Serialization;

public record BackupData(DateTime Timestamp, List<DbTrack> Tracks);

public static class BackupWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Backups from when a sync also rewrote RaceResults have more fields. Restoring only their tracks
        // would put those on CourseIds that no longer match their races, so refuse them.
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static string Write(BackupData data, string directory)
    {
        var ts = data.Timestamp.ToUniversalTime();
        var filename = $"track_sync_backup_{ts:yyyyMMdd_HHmmssfffZ}.json";
        var path = Path.Combine(directory, filename);
        File.WriteAllText(path, JsonSerializer.Serialize(data, Options));
        return path;
    }

    public static BackupData Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Backup file not found: {path}");
        try
        {
            return JsonSerializer.Deserialize<BackupData>(File.ReadAllText(path), Options)
                ?? throw new InvalidDataException("Failed to deserialize backup file.");
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"Not a backup this version of the tool can restore: {ex.Message}", ex);
        }
    }
}
