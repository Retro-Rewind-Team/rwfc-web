using Shouldly;
using TrackSync;
using Xunit;

namespace TrackSync.Tests;

public class DiffEngineTests
{
    private static DbTrack Db(int id, string name, short courseId, long? reportId, int sortOrder = 1, bool isHidden = false) =>
        new(id, name, courseId, reportId, "custom", sortOrder, isHidden);

    private static PackTrack Pack(string name, long reportId, int sortOrder = 1) =>
        new(name, "custom", $"CT/{reportId}.szs", reportId, sortOrder);

    private static DiffResult Compute(List<PackTrack> pack, List<DbTrack> db, bool? isRename = null) =>
        DiffEngine.Compute(pack, db, 9046, (_, _) => isRename ?? throw new ShouldAssertException("should not ask"));

    [Fact]
    public void Compute_NoChanges_ReturnsEmptyDiff()
    {
        var diff = Compute([Pack("A", 1)], [Db(1, "A", 256, 1), Db(2, "Gone", 9000, null, isHidden: true)]);

        diff.Updates.ShouldBeEmpty();
        diff.NewTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_KnownTrack_TakesThePacksValuesButKeepsItsCourseId()
    {
        var before = Db(1, "A", 256, null);
        var diff = Compute([new PackTrack("A", "retro", "RT/1.szs", 7, 5)], [before]);

        diff.Updates.ShouldBe([new TrackUpdate(before, before with { Category = "retro", ReportId = 7, SortOrder = 5 })]);
    }

    [Fact]
    public void Compute_NewTracks_EachGetTheirOwnUnusedCourseId()
    {
        // Two variants of one track share a position, but not a CourseId.
        var diff = Compute([Pack("A", 1), Pack("A variant", 2)], []);

        diff.NewTracks.Select(t => t.CourseId).ShouldBe([(short)9046, (short)9047]);
    }

    [Fact]
    public void Compute_RemovedTrack_IsHiddenAndGivesUpItsReportId()
    {
        var before = Db(1, "A", 256, 1);

        Compute([], [before]).Updates.ShouldBe([new TrackUpdate(before, before with { ReportId = null, IsHidden = true })]);
    }

    [Fact]
    public void Compute_NewTrackTookOverAFile_StartsWithItsOwnCourseId()
    {
        var dreamer = Db(1, "Dreamer", 541, 109);
        var diff = Compute([Pack("Glacier Mine", 109)], [dreamer], isRename: false);

        diff.Updates.ShouldBe([new TrackUpdate(dreamer, dreamer with { ReportId = null, IsHidden = true })]);
        diff.NewTracks.ShouldBe([new NewTrack(Pack("Glacier Mine", 109), 9046)]);
    }

    [Fact]
    public void Compute_RenamedTrack_KeepsItsCourseId()
    {
        var before = Db(1, "Old Name", 541, 109);
        var diff = Compute([Pack("New Name", 109)], [before], isRename: true);

        diff.Updates.ShouldBe([new TrackUpdate(before, before with { Name = "New Name" })]);
        diff.NewTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_KnownTracksSwappedFiles_AreMatchedByNameWithoutAsking()
    {
        var diff = Compute([Pack("A", 2), Pack("B", 1)], [Db(1, "A", 256, 1), Db(2, "B", 257, 2)]);

        diff.Updates.Select(u => (u.After.Name, u.After.CourseId, u.After.ReportId))
            .ShouldBe([("A", (short)256, 2L), ("B", (short)257, 1L)]);
        diff.NewTracks.ShouldBeEmpty();
    }

    [Fact]
    public void Compute_HiddenTrackReturns_KeepsItsCourseId()
    {
        var before = Db(1, "A", 9001, null, isHidden: true);

        Compute([Pack("A", 1)], [before]).Updates.ShouldBe([new TrackUpdate(before, before with { ReportId = 1, IsHidden = false })]);
    }

    [Fact]
    public void Compute_HiddenTrackReturnsOnACourseIdInUse_GetsItsOwn()
    {
        var diff = Compute(
            [Pack("Funky Kongdom", 105), Pack("Reflective Ruins", 200)],
            [Db(1, "Funky Kongdom", 541, 105), Db(2, "Reflective Ruins", 541, null, isHidden: true)]);

        diff.Updates.Single().After.ShouldBe(Db(2, "Reflective Ruins", 9046, 200));
    }

    [Fact]
    public void Compute_VariantsSharingACourseId_AreSplitWithTheFirstInThePackKeepingIt()
    {
        var first   = Db(2, "SNES Mario Circuit 1", 256, 1);
        var variant = Db(1, "SW2 Mario Circuit 1", 256, 2);
        var diff = Compute([Pack("SNES Mario Circuit 1", 1), Pack("SW2 Mario Circuit 1", 2)], [variant, first]);

        diff.Updates.ShouldBe([new TrackUpdate(variant, variant with { CourseId = 9046 })]);
    }

    [Fact]
    public void Compute_OnlyTheVariantRemains_ItKeepsTheCourseId()
    {
        var diff = Compute([Pack("SW2 Mario Circuit 1", 2)],
            [Db(1, "SNES Mario Circuit 1", 256, 1), Db(2, "SW2 Mario Circuit 1", 256, 2)]);

        diff.Updates.Single().After.ShouldBe(Db(1, "SNES Mario Circuit 1", 256, null, isHidden: true));
    }

    [Fact]
    public void Compute_Duplicates_Throw()
    {
        Should.Throw<InvalidOperationException>(() => Compute([], [Db(1, "A", 256, 1), Db(2, "A", 257, 2)]));
        Should.Throw<InvalidOperationException>(() => Compute([Pack("A", 1), Pack("A", 2)], []));
        Should.Throw<InvalidOperationException>(() => Compute([Pack("A", 1), Pack("B", 1)], []));
    }
}
