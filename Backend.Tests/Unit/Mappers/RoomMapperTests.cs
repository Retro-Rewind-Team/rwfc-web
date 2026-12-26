using RetroRewindWebsite.Mappers;
using RetroRewindWebsite.Models.External;
using Shouldly;
using Xunit;

namespace RetroRewindWebsite.Tests.Unit.Mappers;

[Trait("Category", "Unit")]
public class RoomMapperTests
{
    private const long KnownReportId = 4175845101;

    private static readonly Dictionary<long, (short CourseId, string Name)> Tracks = new()
    {
        [300] = (300, "Main / Variant"),
        [KnownReportId] = (300, "Variant")
    };

    [Theory]
    [InlineData(300, 300, "Main / Variant")]
    [InlineData(KnownReportId, 300, "Variant")]
    // Standard Wii tracks are not in Tracks and keep their small ID.
    [InlineData(14, 14, null)]
    // An unknown report ID that wraps to 300 when cast to short: it must not borrow that track's name.
    [InlineData(2147483948, -1, null)]
    public void ToDto_ResolvesTheReportedCourse(long reported, int expectedCourse, string? expectedName)
    {
        var group = new Group
        {
            Id = "A",
            Game = "mariokartwii",
            Type = "anybody",
            Players = [],
            Race = new Race { Num = 1, Course = reported, Cc = 1 }
        };

        var race = RoomMapper.ToDto(group, Tracks).Race!;

        race.Course.ShouldBe(expectedCourse);
        race.TrackName.ShouldBe(expectedName);
    }
}
