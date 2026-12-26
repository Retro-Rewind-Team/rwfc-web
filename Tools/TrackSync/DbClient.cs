namespace TrackSync;

using Npgsql;
using NpgsqlTypes;

public class DbClient(string connectionString)
{
    // Far above any slot id in the game. Tracks removed by earlier syncs already sit on 9000 and up.
    private const int FirstOwnCourseId = 9000;

    public async Task<(List<DbTrack> Tracks, int NextCourseId)> LoadAsync()
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();

        var tracks = new List<DbTrack>();
        await using (var cmd = new NpgsqlCommand(
            """SELECT "Id","Name","CourseId","ReportId","Category","SortOrder","IsHidden" FROM "Tracks" """, conn))
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                tracks.Add(new DbTrack(
                    reader.GetInt32(0), reader.GetString(1), reader.GetInt16(2),
                    reader.IsDBNull(3) ? null : reader.GetInt64(3),
                    reader.GetString(4), reader.GetInt32(5), reader.GetBoolean(6)));
        }

        // Includes RaceResults, so a new track never inherits the races of a track row that was deleted.
        await using var next = new NpgsqlCommand(
            $"""
            SELECT GREATEST({FirstOwnCourseId - 1},
                (SELECT MAX("CourseId") FROM "Tracks"),
                (SELECT MAX("CourseId") FROM "RaceResults")) + 1
            """, conn);
        return (tracks, (int)(await next.ExecuteScalarAsync())!);
    }

    /// <summary>
    /// Writes <paramref name="tracks"/> over the existing rows with the same Id and inserts
    /// <paramref name="newTracks"/>, all or nothing. A restore is this same write with the backed-up rows.
    /// </summary>
    public async Task SaveAsync(List<DbTrack> tracks, List<NewTrack> newTracks)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync();
        await using var tx = await conn.BeginTransactionAsync(); // disposing without a commit rolls back

        // ReportId is unique and can move from one track to another, so free every value involved first.
        // The second condition only matters for a restore: a track the sync added may hold one of them.
        await using (var cmd = new NpgsqlCommand(
            """UPDATE "Tracks" SET "ReportId"=NULL WHERE "Id"=ANY(@ids) OR "ReportId"=ANY(@reportIds)""", conn, tx))
        {
            cmd.Parameters.AddWithValue("ids", tracks.Select(t => t.Id).ToArray());
            cmd.Parameters.AddWithValue("reportIds", tracks.Where(t => t.ReportId is not null).Select(t => t.ReportId!.Value).ToArray());
            await cmd.ExecuteNonQueryAsync();
        }

        foreach (var t in tracks)
        {
            await using var cmd = new NpgsqlCommand(
                """
                UPDATE "Tracks"
                SET "Name"=@name,"CourseId"=@courseId,"ReportId"=@reportId,"Category"=@category,"SortOrder"=@so,"IsHidden"=@hidden
                WHERE "Id"=@id
                """, conn, tx);
            cmd.Parameters.AddWithValue("id", t.Id);
            cmd.Parameters.AddWithValue("name", t.Name);
            cmd.Parameters.AddWithValue("courseId", t.CourseId);
            cmd.Parameters.Add(new NpgsqlParameter("reportId", NpgsqlDbType.Bigint) { Value = (object?)t.ReportId ?? DBNull.Value });
            cmd.Parameters.AddWithValue("category", t.Category);
            cmd.Parameters.AddWithValue("so", t.SortOrder);
            cmd.Parameters.AddWithValue("hidden", t.IsHidden);
            await cmd.ExecuteNonQueryAsync();
        }

        foreach (var t in newTracks)
        {
            await using var cmd = new NpgsqlCommand(
                """
                INSERT INTO "Tracks"
                    ("Name","CourseId","ReportId","Category","Laps","SupportsGlitch","IsHidden","SortOrder","CreatedAt")
                VALUES
                    (@name,@courseId,@reportId,@category,@laps,@sg,false,@so,@now)
                """, conn, tx);
            cmd.Parameters.AddWithValue("name", t.Track.Name);
            cmd.Parameters.AddWithValue("courseId", t.CourseId);
            cmd.Parameters.AddWithValue("reportId", t.Track.ReportId);
            cmd.Parameters.AddWithValue("category", t.Track.Category);
            cmd.Parameters.AddWithValue("laps", t.Laps);
            cmd.Parameters.AddWithValue("sg", t.SupportsGlitch);
            cmd.Parameters.AddWithValue("so", t.Track.SortOrder);
            cmd.Parameters.Add(new NpgsqlParameter("now", NpgsqlDbType.TimestampTz) { Value = DateTime.UtcNow });
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
    }
}
