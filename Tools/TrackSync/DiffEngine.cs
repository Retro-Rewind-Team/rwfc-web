namespace TrackSync;

public record DbTrack(
    int Id, string Name, short CourseId, int SortOrder,
    bool IsHidden, string Category, short Laps, bool SupportsGlitch);

public record CourseIdChange(int TrackId, string Name, short OldCourseId, short NewCourseId);
public record SortOrderChange(int TrackId, string Name, int OldSortOrder, int NewSortOrder);
public record NewTrack(string Name, short CourseId, int SortOrder);
public record HiddenTrack(int TrackId, string Name);
public record ReactivatedTrack(int TrackId, string Name);

public record DiffResult(
    List<CourseIdChange> CourseIdChanges,
    List<SortOrderChange> SortOrderChanges,
    List<NewTrack> NewTracks,
    List<HiddenTrack> HiddenTracks,
    List<ReactivatedTrack> ReactivatedTracks,
    List<string> Warnings);

public static class DiffEngine
{
    // Far above any real Pulsar id. Tracks retired before this tool existed already sit on 9000 and up.
    private const int FirstParkedCourseId = 9000;

    public static DiffResult Compute(List<CsvTrackEntry> csvEntries, List<DbTrack> dbTracks)
    {
        var dbDuplicates = dbTracks.GroupBy(t => t.Name).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (dbDuplicates.Count > 0)
            throw new InvalidOperationException($"Duplicate track names in DB: {string.Join(", ", dbDuplicates)}");

        // SortOrder is the 1-based data row, so the file line is SortOrder + 1 (header is line 1).
        var csvDuplicates = csvEntries.GroupBy(e => e.Name).Where(g => g.Count() > 1)
            .Select(g => $"{g.Key} (lines {string.Join(", ", g.Select(e => e.SortOrder + 1).Distinct())})").ToList();
        if (csvDuplicates.Count > 0)
            throw new InvalidOperationException($"Duplicate track names in CSV: {string.Join("; ", csvDuplicates)}");

        var csvByName = csvEntries.ToDictionary(e => e.Name);
        var dbByName  = dbTracks.ToDictionary(t => t.Name);

        var courseIdChanges   = new List<CourseIdChange>();
        var sortOrderChanges  = new List<SortOrderChange>();
        var newTracks         = new List<NewTrack>();
        var hiddenTracks      = new List<HiddenTrack>();
        var reactivatedTracks = new List<ReactivatedTrack>();
        var warnings          = new List<string>();

        foreach (var csv in csvEntries)
        {
            if (!dbByName.TryGetValue(csv.Name, out var db))
            {
                newTracks.Add(new NewTrack(csv.Name, csv.CourseId, csv.SortOrder));
                continue;
            }

            if (db.IsHidden)
                reactivatedTracks.Add(new ReactivatedTrack(db.Id, db.Name));

            if (db.CourseId != csv.CourseId)
                courseIdChanges.Add(new CourseIdChange(db.Id, db.Name, db.CourseId, csv.CourseId));

            if (db.SortOrder != csv.SortOrder)
                sortOrderChanges.Add(new SortOrderChange(db.Id, db.Name, db.SortOrder, csv.SortOrder));
        }

        // RaceResults only stores a CourseId, so a retired track that kept its id would hand its race
        // history to whichever track takes that id next. Park it on an unused id instead, unless a
        // remaining track shares the id and so owns that history.
        var keptCourseIds = dbTracks.Where(t => csvByName.ContainsKey(t.Name)).Select(t => t.CourseId).ToHashSet();
        var nextParkedId  = Math.Max(FirstParkedCourseId, dbTracks.Select(t => t.CourseId + 1).DefaultIfEmpty().Max());

        foreach (var group in dbTracks.Where(t => !t.IsHidden && !csvByName.ContainsKey(t.Name)).GroupBy(t => t.CourseId))
        {
            hiddenTracks.AddRange(group.Select(t => new HiddenTrack(t.Id, t.Name)));
            if (keptCourseIds.Contains(group.Key)) continue;

            var parkedId = checked((short)nextParkedId++);
            courseIdChanges.AddRange(group.Select(t => new CourseIdChange(t.Id, t.Name, t.CourseId, parkedId)));
        }

        // Warn if tracks sharing an old CourseId get different new CourseIds
        foreach (var group in courseIdChanges.GroupBy(c => c.OldCourseId))
        {
            var distinctNew = group.Select(c => c.NewCourseId).Distinct().ToList();
            if (distinctNew.Count > 1)
                warnings.Add(
                    $"WARNING: CourseId {group.Key} is shared by multiple tracks but they have inconsistent new CourseIds: " +
                    string.Join(", ", group.Select(c => $"{c.Name}→{c.NewCourseId}")));
        }

        return new DiffResult(courseIdChanges, sortOrderChanges, newTracks, hiddenTracks, reactivatedTracks, warnings);
    }

    public static List<(short OldCourseId, short NewCourseId)> GetDistinctCourseMappings(DiffResult diff) =>
        diff.CourseIdChanges
            .Select(c => (c.OldCourseId, c.NewCourseId))
            .DistinctBy(m => m.OldCourseId)
            .ToList();
}

public static class CategoryInferrer
{
    private static readonly string[] RetroPrefixes =
        ["Wii U ", "SW2 ", "3DS ", "SNES ", "N64 ", "GBA ", "GCN ", "DS ", "Wii ", "SW ", "Tour ", "RMX ", "GP ", "Beta "];

    public static string Infer(string trackName) =>
        RetroPrefixes.Any(p => trackName.StartsWith(p, StringComparison.Ordinal))
            ? "retro"
            : "custom";
}
