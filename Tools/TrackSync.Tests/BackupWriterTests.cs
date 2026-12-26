using Shouldly;
using TrackSync;
using Xunit;

namespace TrackSync.Tests;

public class BackupWriterTests
{
    [Fact]
    public void Write_ThenRead_RoundtripsAllFields()
    {
        var data = new BackupData(
            Timestamp: new DateTime(2026, 6, 3, 14, 30, 22, 123, DateTimeKind.Utc),
            Tracks:
            [
                new DbTrack(42, "GCN Waluigi Stadium", 319, 4175845101, "retro", 63, false),
                new DbTrack(43, "Dreamer", 9046, null, "custom", 312, true)
            ]);

        var path = BackupWriter.Write(data, Path.GetTempPath());
        try
        {
            Path.GetFileName(path).ShouldBe("track_sync_backup_20260603_143022123Z.json");
            var loaded = BackupWriter.Read(path);
            loaded.Timestamp.ShouldBe(data.Timestamp);
            loaded.Tracks.ShouldBe(data.Tracks);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_BackupFromBeforeCourseIdsWerePermanent_Throws()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,
                """
                {
                  "Timestamp": "2026-06-03T14:30:22Z",
                  "UpdateCutoff": "2026-06-03T18:00:00Z",
                  "Tracks": [{ "Id": 42, "Name": "GCN Waluigi Stadium", "CourseId": 319, "SortOrder": 63, "IsHidden": false }],
                  "RaceResultCourseMappings": [{ "OldCourseId": 319, "NewCourseId": 321 }]
                }
                """);
            Should.Throw<InvalidDataException>(() => BackupWriter.Read(path));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Read_MissingFile_ThrowsFileNotFound()
    {
        Should.Throw<FileNotFoundException>(() => BackupWriter.Read("does_not_exist_xyz.json"));
    }
}
