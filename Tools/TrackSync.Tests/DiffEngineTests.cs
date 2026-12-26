using Shouldly;
using TrackSync;
using Xunit;

namespace TrackSync.Tests;

public class DiffEngineTests
{
    private static DbTrack Track(int id, string name, short courseId, int sortOrder, bool isHidden = false) =>
        new(id, name, courseId, sortOrder, isHidden, "retro", 3, false);

    private static CsvTrackEntry Csv(string name, short courseId, int sortOrder) =>
        new(name, courseId, sortOrder);

    [Fact]
    public void Compute_NoChanges_ReturnsEmptyDiff()
    {
        var csv = new List<CsvTrackEntry> { Csv("Track A", 256, 1) };
        var db  = new List<DbTrack>       { Track(1, "Track A", 256, 1) };
        var diff = DiffEngine.Compute(csv, db);
        diff.CourseIdChanges.ShouldBeEmpty();
        diff.SortOrderChanges.ShouldBeEmpty();
        diff.NewTracks.ShouldBeEmpty();
        diff.HiddenTracks.ShouldBeEmpty();
        diff.ReactivatedTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_CourseIdChanged_AddsToChanges()
    {
        var csv = new List<CsvTrackEntry> { Csv("Track A", 260, 1) };
        var db  = new List<DbTrack>       { Track(1, "Track A", 256, 1) };
        var diff = DiffEngine.Compute(csv, db);
        diff.CourseIdChanges.Count.ShouldBe(1);
        diff.CourseIdChanges[0].OldCourseId.ShouldBe((short)256);
        diff.CourseIdChanges[0].NewCourseId.ShouldBe((short)260);
        diff.CourseIdChanges[0].TrackId.ShouldBe(1);
    }

    [Fact]
    public void Compute_SortOrderChanged_AddsToChanges()
    {
        var csv = new List<CsvTrackEntry> { Csv("Track A", 256, 5) };
        var db  = new List<DbTrack>       { Track(1, "Track A", 256, 1) };
        var diff = DiffEngine.Compute(csv, db);
        diff.SortOrderChanges.Count.ShouldBe(1);
        diff.SortOrderChanges[0].OldSortOrder.ShouldBe(1);
        diff.SortOrderChanges[0].NewSortOrder.ShouldBe(5);
    }

    [Fact]
    public void Compute_TrackInCsvButNotDb_AddsToNewTracks()
    {
        var csv = new List<CsvTrackEntry> { Csv("New Track", 300, 1) };
        var db  = new List<DbTrack>();
        var diff = DiffEngine.Compute(csv, db);
        diff.NewTracks.Count.ShouldBe(1);
        diff.NewTracks[0].Name.ShouldBe("New Track");
        diff.NewTracks[0].CourseId.ShouldBe((short)300);
    }

    [Fact]
    public void Compute_VisibleTrackNotInCsv_AddsToHidden()
    {
        var csv = new List<CsvTrackEntry>();
        var db  = new List<DbTrack> { Track(1, "Track A", 256, 1, isHidden: false) };
        var diff = DiffEngine.Compute(csv, db);
        diff.HiddenTracks.Count.ShouldBe(1);
        diff.HiddenTracks[0].TrackId.ShouldBe(1);
    }

    [Fact]
    public void Compute_RetiredTrackWhoseIdIsReused_IsParkedOnNextFreeId()
    {
        var csv = new List<CsvTrackEntry> { Csv("Funky Kongdom", 541, 1) };
        var db  = new List<DbTrack>
        {
            Track(1, "Funky Kongdom", 537, 1),
            Track(2, "Dreamer", 541, 2),
            Track(3, "Retired Earlier", 9045, 3, isHidden: true)
        };
        var diff = DiffEngine.Compute(csv, db);
        DiffEngine.GetDistinctCourseMappings(diff).ShouldBe([((short)537, (short)541), ((short)541, (short)9046)]);
        diff.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_RetiredTracksSharingAnId_AreParkedTogether()
    {
        var db = new List<DbTrack>
        {
            Track(1, "Track A", 300, 1),
            Track(2, "Track A DX", 300, 1),
            Track(3, "Track B", 301, 2)
        };
        var diff = DiffEngine.Compute([], db);
        diff.CourseIdChanges.Select(c => c.NewCourseId).ShouldBe([(short)9000, (short)9000, (short)9001]);
        diff.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_RetiredVariantOfARemainingTrack_KeepsItsCourseId()
    {
        var csv = new List<CsvTrackEntry> { Csv("SNES Ghost Valley 1", 259, 1) };
        var db  = new List<DbTrack>
        {
            Track(1, "SNES Ghost Valley 1", 258, 1),
            Track(2, "SNES Ghost Valley 1 DX", 258, 1)
        };
        var diff = DiffEngine.Compute(csv, db);
        diff.HiddenTracks.Single().TrackId.ShouldBe(2);
        diff.CourseIdChanges.Single().TrackId.ShouldBe(1);
        diff.Warnings.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_AlreadyHiddenTrackNotInCsv_NotAddedToHidden()
    {
        var csv = new List<CsvTrackEntry>();
        var db  = new List<DbTrack> { Track(1, "Track A", 256, 1, isHidden: true) };
        var diff = DiffEngine.Compute(csv, db);
        diff.HiddenTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_HiddenTrackReappearsInCsv_AddsToReactivated()
    {
        var csv = new List<CsvTrackEntry> { Csv("Track A", 256, 1) };
        var db  = new List<DbTrack>       { Track(1, "Track A", 256, 1, isHidden: true) };
        var diff = DiffEngine.Compute(csv, db);
        diff.ReactivatedTracks.Count.ShouldBe(1);
        diff.ReactivatedTracks[0].TrackId.ShouldBe(1);
        diff.NewTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_HiddenTrackReactivatedWithCourseIdChange_AppearsInBothBuckets()
    {
        var csv = new List<CsvTrackEntry> { Csv("Track A", 260, 1) };
        var db  = new List<DbTrack>       { Track(1, "Track A", 256, 1, isHidden: true) };
        var diff = DiffEngine.Compute(csv, db);
        diff.ReactivatedTracks.Count.ShouldBe(1);
        diff.CourseIdChanges.Count.ShouldBe(1);
    }

    [Fact]
    public void Compute_SharedCourseIdConsistentChange_NoWarning()
    {
        var csv = new List<CsvTrackEntry>
        {
            Csv("DS Tick-Tock Clock", 340, 1),
            Csv("Wii U Tick-Tock Clock", 340, 1)
        };
        var db = new List<DbTrack>
        {
            Track(1, "DS Tick-Tock Clock", 337, 1),
            Track(2, "Wii U Tick-Tock Clock", 337, 1)
        };
        var diff = DiffEngine.Compute(csv, db);
        diff.Warnings.ShouldBeEmpty();
        diff.CourseIdChanges.Count.ShouldBe(2);
    }

    [Fact]
    public void Compute_SharedCourseIdInconsistentChange_AddsWarning()
    {
        var csv = new List<CsvTrackEntry>
        {
            Csv("DS Tick-Tock Clock", 340, 1),
            Csv("Wii U Tick-Tock Clock", 341, 1)
        };
        var db = new List<DbTrack>
        {
            Track(1, "DS Tick-Tock Clock", 337, 1),
            Track(2, "Wii U Tick-Tock Clock", 337, 1)
        };
        var diff = DiffEngine.Compute(csv, db);
        diff.Warnings.Count.ShouldBe(1);
        diff.Warnings[0].ShouldContain("337");
    }

    [Fact]
    public void Compute_DuplicateNamesInDb_Throws()
    {
        var csv = new List<CsvTrackEntry>();
        var db = new List<DbTrack>
        {
            Track(1, "Track A", 256, 1),
            Track(2, "Track A", 257, 2)
        };
        Should.Throw<InvalidOperationException>(() => DiffEngine.Compute(csv, db));
    }

    [Fact]
    public void Compute_DuplicateNamesInCsv_ThrowsNamingTheLines()
    {
        var csv = new List<CsvTrackEntry>
        {
            new("Track A", 256, 1),
            new("Track B", 257, 2),
            new("Track A", 573, 3)
        };
        var ex = Should.Throw<InvalidOperationException>(() => DiffEngine.Compute(csv, []));
        ex.Message.ShouldContain("Track A (lines 2, 4)");
    }

    [Fact]
    public void GetDistinctCourseMappings_DeduplicatesSharedCourseId()
    {
        var diff = new DiffResult(
            CourseIdChanges:
            [
                new(1, "DS Tick-Tock Clock", 337, 340),
                new(2, "Wii U Tick-Tock Clock", 337, 340)
            ],
            SortOrderChanges: [], NewTracks: [], HiddenTracks: [], ReactivatedTracks: [], Warnings: []);
        var mappings = DiffEngine.GetDistinctCourseMappings(diff);
        mappings.Count.ShouldBe(1);
        mappings[0].OldCourseId.ShouldBe((short)337);
        mappings[0].NewCourseId.ShouldBe((short)340);
    }

    [Theory]
    [InlineData("SNES Mario Circuit 1", "retro")]
    [InlineData("N64 Luigi Raceway", "retro")]
    [InlineData("GBA Peach Circuit", "retro")]
    [InlineData("GCN Waluigi Stadium", "retro")]
    [InlineData("DS Tick-Tock Clock", "retro")]
    [InlineData("Wii U Rainbow Road", "retro")]
    [InlineData("Wii Rainbow Road", "retro")]
    [InlineData("3DS Toad Circuit", "retro")]
    [InlineData("SW Sky-High Sundae", "retro")]
    [InlineData("SW2 Crown City", "retro")]
    [InlineData("Tour Vancouver Velocity", "retro")]
    [InlineData("RMX Mario Circuit 1", "retro")]
    [InlineData("GP Bananan Ruins", "retro")]
    [InlineData("Beta Donut Plains 1", "retro")]
    [InlineData("Moonlit Grounds", "custom")]
    [InlineData("Thunder Canyon", "custom")]
    [InlineData("Phendrana Frostbite", "custom")]
    [InlineData("Wario Circuit", "custom")]
    public void InferCategory_ReturnsExpectedCategory(string name, string expected)
    {
        CategoryInferrer.Infer(name).ShouldBe(expected);
    }
}
