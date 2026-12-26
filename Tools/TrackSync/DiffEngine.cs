namespace TrackSync;

public record DbTrack(int Id, string Name, short CourseId, long? ReportId, string Category, int SortOrder, bool IsHidden);

public record TrackUpdate(DbTrack Before, DbTrack After);
public record NewTrack(PackTrack Track, short CourseId, short Laps = 3, bool SupportsGlitch = false);
public record DiffResult(List<TrackUpdate> Updates, List<NewTrack> NewTracks);

public static class DiffEngine
{
    /// <summary>
    /// Compares the pack with the database. RaceResults refer to tracks by CourseId, so a track keeps
    /// its CourseId for good and no two tracks may share one. Variants of one track did share one while the
    /// game reported slots: the first in the pack keeps it, with the races they have in common.
    /// </summary>
    /// <param name="nextCourseId">First CourseId that no track or race result has used.</param>
    /// <param name="isRename">
    /// Asked when a track is gone and a new name has its file. The data can't tell a rename from a new
    /// track that took over the file, and guessing wrong gives the new track someone else's races.
    /// </param>
    public static DiffResult Compute(
        List<PackTrack> pack, List<DbTrack> dbTracks, int nextCourseId, Func<DbTrack, PackTrack, bool> isRename)
    {
        ThrowOnDuplicates(dbTracks.Select(t => t.Name), "track names in DB");
        ThrowOnDuplicates(pack.Select(t => t.Name), "track names in pack");
        ThrowOnDuplicates(pack.Select(t => t.ReportId), "filename ids in pack");

        var dbByName    = dbTracks.ToDictionary(t => t.Name);
        var packNames   = pack.Select(t => t.Name).ToHashSet();
        var goneByFile  = dbTracks.Where(t => !t.IsHidden && t.ReportId is not null && !packNames.Contains(t.Name))
            .ToDictionary(t => t.ReportId!.Value);
        var visibleIds  = dbTracks.Where(t => !t.IsHidden).Select(t => t.CourseId).ToHashSet();

        var updates   = new List<TrackUpdate>();
        var newTracks = new List<NewTrack>();
        var kept      = new HashSet<int>();
        var claimed   = new HashSet<short>();

        foreach (var track in pack)
        {
            if (!dbByName.TryGetValue(track.Name, out var before)
                && goneByFile.TryGetValue(track.ReportId, out var gone) && isRename(gone, track))
                before = gone;

            if (before is null)
            {
                newTracks.Add(new NewTrack(track, checked((short)nextCourseId++)));
                continue;
            }

            kept.Add(before.Id);
            // Tracks hidden before CourseIds became permanent can sit on one that a visible track uses.
            var needsCourseId = (before.IsHidden && visibleIds.Contains(before.CourseId)) || !claimed.Add(before.CourseId);
            updates.Add(new TrackUpdate(before, before with
            {
                Name = track.Name,
                CourseId = needsCourseId ? checked((short)nextCourseId++) : before.CourseId,
                ReportId = track.ReportId,
                Category = track.Category,
                SortOrder = track.SortOrder,
                IsHidden = false
            }));
        }

        // The game reuses the filenames of removed tracks, so a removed track has to give up its ReportId.
        updates.AddRange(dbTracks.Where(t => !kept.Contains(t.Id))
            .Select(t => new TrackUpdate(t, t with { ReportId = null, IsHidden = true })));

        return new DiffResult([.. updates.Where(u => u.Before != u.After)], newTracks);
    }

    private static void ThrowOnDuplicates<T>(IEnumerable<T> values, string what)
    {
        var duplicates = values.GroupBy(v => v).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
            throw new InvalidOperationException($"Duplicate {what}: {string.Join(", ", duplicates)}");
    }
}
