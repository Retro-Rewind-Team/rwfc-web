using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NSubstitute;
using RetroRewindWebsite.Data;
using RetroRewindWebsite.Models.Entities.TimeTrial;
using RetroRewindWebsite.Models.External;
using RetroRewindWebsite.Services.Application;
using RetroRewindWebsite.Services.Domain;
using RetroRewindWebsite.Services.External;
using RetroRewindWebsite.Tests.Integration.Fixtures;
using Shouldly;
using Xunit;

namespace RetroRewindWebsite.Tests.Integration.Services;

/// <summary>
/// Covers the ingest path into RaceResults. The position WFC reports is unreliable, so the
/// collector recomputes it from finish times, and a split room (one WFC session that fractured
/// into independent sub-races sharing a RoomId and RaceNumber) has to be ranked per sub-race.
/// Getting this wrong writes bad data into the table every statistic is derived from.
/// </summary>
[Collection("Integration")]
[Trait("Category", "Integration")]
public class RaceResultCollectionTests : IAsyncLifetime
{
    private const string RoomId = "rrc-1";
    private const string TrackPrefix = "RRC Test ";
    private const long MainReportId = 4175845101;
    private const long VariantReportId = 943216878;

    private CustomWebApplicationFactory _factory = null!;
    private readonly IRetroWFCApiClient _apiClient = Substitute.For<IRetroWFCApiClient>();

    public ValueTask InitializeAsync()
    {
        _factory = new StubbedApiFactory(_apiClient);
        return ValueTask.CompletedTask;
    }

    public async ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<LeaderboardDbContext>();
            await db.RaceResults.Where(r => r.RoomId == RoomId).ExecuteDeleteAsync();
            await db.Tracks.Where(t => t.Name.StartsWith(TrackPrefix)).ExecuteDeleteAsync();
        }

        await _factory.DisposeAsync();
    }

    [Fact]
    public async Task RecomputesFinishPositionFromFinishTimeRatherThanTrustingTheReportedValue()
    {
        // Every reported FinishPos below is deliberately wrong; only the times are meaningful.
        StubRace(
            Result(profileId: 101, seconds: 95f, playerCount: 3, reportedPos: 3),
            Result(profileId: 102, seconds: 90f, playerCount: 3, reportedPos: 1),
            Result(profileId: 103, seconds: 100f, playerCount: 3, reportedPos: 2));

        await CollectAsync();

        var byProfile = await StoredAsync();
        byProfile[102].FinishPos.ShouldBe((short)1);
        byProfile[101].FinishPos.ShouldBe((short)2);
        byProfile[103].FinishPos.ShouldBe((short)3);
    }

    [Fact]
    public async Task RanksEachSubRaceOfASplitRoomSeparately()
    {
        // One RoomId and RaceNumber, two sub-races distinguished only by PlayerCount. Ranking
        // across the whole set would give the 2-player sub-race positions 3 and 4.
        StubRace(
            Result(profileId: 201, seconds: 90f, playerCount: 3),
            Result(profileId: 202, seconds: 95f, playerCount: 3),
            Result(profileId: 203, seconds: 100f, playerCount: 3),
            Result(profileId: 204, seconds: 120f, playerCount: 2),
            Result(profileId: 205, seconds: 130f, playerCount: 2));

        await CollectAsync();

        var byProfile = await StoredAsync();

        byProfile[201].FinishPos.ShouldBe((short)1);
        byProfile[202].FinishPos.ShouldBe((short)2);
        byProfile[203].FinishPos.ShouldBe((short)3);

        // The slower sub-race starts again at 1, not 4.
        byProfile[204].FinishPos.ShouldBe((short)1);
        byProfile[205].FinishPos.ShouldBe((short)2);
    }

    [Fact]
    public async Task StoresZeroForPlayersWhoDidNotFinishAndRanksOnlyTheFinishers()
    {
        StubRace(
            Result(profileId: 301, seconds: 90f, playerCount: 3),
            RawResult(profileId: 302, finishTime: 0, playerCount: 3),
            Result(profileId: 303, seconds: 95f, playerCount: 3));

        await CollectAsync();

        var byProfile = await StoredAsync();

        byProfile[301].FinishPos.ShouldBe((short)1);
        // Second among finishers, not third overall: the non-finisher takes no position.
        byProfile[303].FinishPos.ShouldBe((short)2);
        byProfile[302].FinishPos.ShouldBe((short)0);
    }

    [Fact]
    public async Task SkipsCoopGuestsAndKeepsOnlyTheOnlineRacer()
    {
        StubRace(
            Result(profileId: 401, seconds: 90f, playerCount: 2),
            // PlayerID 1 is a local guest on the same console; never stored.
            RawResult(profileId: 401, finishTime: BitConverter.SingleToInt32Bits(85f), playerCount: 2, playerId: 1),
            Result(profileId: 402, seconds: 95f, playerCount: 2));

        await CollectAsync();

        var stored = await StoredAsync();
        stored.Count.ShouldBe(2);
        stored.Values.ShouldAllBe(r => r.PlayerId == 0);

        // The guest's faster time must not have taken the win from 401's own run.
        stored[401].FinishPos.ShouldBe((short)1);
    }

    [Fact]
    public async Task CollectingTwiceDoesNotDuplicateRows()
    {
        StubRace(
            Result(profileId: 501, seconds: 90f, playerCount: 2),
            Result(profileId: 502, seconds: 95f, playerCount: 2));

        await CollectAsync();
        await CollectAsync();

        (await StoredAsync()).Count.ShouldBe(2);
    }

    [Fact]
    public async Task CollectsTheFinalRaceOfARoomThatClosedBeforeTheNextTick()
    {
        StubOpenRoom();
        StubResults(new() { [1] = [Result(profileId: 601, seconds: 90f, playerCount: 2), Result(profileId: 602, seconds: 95f, playerCount: 2)] });
        await CollectAsync();

        // Race 2 finished and the room closed before the next tick.
        StubNoOpenRooms();
        StubResults(new()
        {
            [1] = [Result(profileId: 601, seconds: 90f, playerCount: 2), Result(profileId: 602, seconds: 95f, playerCount: 2)],
            [2] = [Result(profileId: 601, seconds: 99f, playerCount: 2), Result(profileId: 602, seconds: 92f, playerCount: 2)]
        });
        await CollectAsync();

        var race2 = await StoredRaceAsync(2);
        race2.Count.ShouldBe(2);
        race2[602].FinishPos.ShouldBe((short)1);
        race2.Values.ShouldAllBe(r => r.IsPublic == true && r.Rk == "vs_10");
    }

    [Fact]
    public async Task StopsPollingAClosedRoomAfterTheClosedRoomBudget()
    {
        StubOpenRoom();
        StubResults(new() { [1] = [Result(profileId: 701, seconds: 90f, playerCount: 1)] });
        await CollectAsync();

        StubNoOpenRooms();
        for (var i = 0; i < RecentRoomTracker.ClosedRoomPolls + 2; i++)
            await CollectAsync();

        await _apiClient.Received(1 + RecentRoomTracker.ClosedRoomPolls)
            .GetRoomRaceResultsAsync(RoomId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SkipsRacesWithAnUnknownReportIdAndStillStoresTheRest()
    {
        // Wraps to course 300 when cast to short.
        var unknown = Result(profileId: 801, seconds: 90f, playerCount: 1);
        unknown.CourseID = 2147483948;
        StubOpenRoom();
        StubResults(new() { [1] = [unknown], [2] = [Result(profileId: 801, seconds: 95f, playerCount: 1)] });

        await CollectAsync();

        (await StoredRaceAsync(1)).ShouldBeEmpty();
        (await StoredRaceAsync(2)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task StoresAReportIdAsTheCourseIdOfItsTrack()
    {
        await StoreTracksAsync();
        var newGame = Result(profileId: 901, seconds: 90f, playerCount: 1);
        newGame.CourseID = MainReportId;
        var newGameVariant = Result(profileId: 901, seconds: 91f, playerCount: 1);
        newGameVariant.CourseID = VariantReportId;
        var oldGame = Result(profileId: 901, seconds: 92f, playerCount: 1);
        oldGame.CourseID = 701;
        StubOpenRoom();
        StubResults(new() { [1] = [newGame], [2] = [newGameVariant], [3] = [oldGame] });

        await CollectAsync();

        (await StoredRaceAsync(1))[901].CourseId.ShouldBe((short)700);
        (await StoredRaceAsync(2))[901].CourseId.ShouldBe((short)701);
        (await StoredRaceAsync(3))[901].CourseId.ShouldBe((short)701);
    }

    [Fact]
    public async Task RoomBrowserNamesTheTrackBehindAReportId()
    {
        await StoreTracksAsync();
        var group = new Group
        {
            Id = RoomId,
            Game = "mariokartwii",
            Type = "anybody",
            Players = [],
            Race = new Race { Num = 1, Course = VariantReportId, Cc = 1 }
        };
        _apiClient.GetActiveGroupsAsync(Arg.Any<CancellationToken>()).Returns([group]);

        var rooms = _factory.Services.GetRequiredService<IRoomStatusService>();
        await rooms.RefreshRoomDataAsync(persistSnapshot: false);

        var race = (await rooms.GetLatestStatusAsync())!.Rooms.ShouldHaveSingleItem().Race!;
        race.Course.ShouldBe(701);
        race.TrackName.ShouldBe(TrackPrefix + "Variant");
    }

    private async Task StoreTracksAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaderboardDbContext>();
        db.Tracks.AddRange(
            new TrackEntity { Name = TrackPrefix + "Main", Category = "retro", Laps = 3, CourseId = 700, ReportId = MainReportId },
            new TrackEntity { Name = TrackPrefix + "Variant", Category = "retro", Laps = 3, CourseId = 701, ReportId = VariantReportId });
        await db.SaveChangesAsync();
    }

    private void StubOpenRoom() =>
        _apiClient.GetActiveGroupsAsync(Arg.Any<CancellationToken>()).Returns([
            new Group
            {
                Id = RoomId,
                Game = "mariokartwii",
                Type = "anybody",
                Rk = "vs_10",
                Players = [],
                Created = DateTime.UtcNow
            }
        ]);

    private void StubNoOpenRooms() =>
        _apiClient.GetActiveGroupsAsync(Arg.Any<CancellationToken>()).Returns(new List<Group>());

    private void StubResults(Dictionary<int, List<RaceResult>> resultsByRace) =>
        _apiClient.GetRoomRaceResultsAsync(RoomId, Arg.Any<CancellationToken>()).Returns(resultsByRace);

    private async Task<Dictionary<long, RetroRewindWebsite.Models.Entities.RaceResult.RaceResultEntity>> StoredRaceAsync(int raceNumber)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaderboardDbContext>();
        var rows = await db.RaceResults.AsNoTracking()
            .Where(r => r.RoomId == RoomId && r.RaceNumber == raceNumber)
            .ToListAsync(TestContext.Current.CancellationToken);
        return rows.ToDictionary(r => r.ProfileId);
    }

    private async Task CollectAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var service = scope.ServiceProvider.GetRequiredService<IRaceResultService>();
        await service.CollectRaceResultsAsync();
    }

    private async Task<Dictionary<long, RetroRewindWebsite.Models.Entities.RaceResult.RaceResultEntity>> StoredAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LeaderboardDbContext>();
        var rows = await db.RaceResults.AsNoTracking()
            .Where(r => r.RoomId == RoomId)
            .ToListAsync(TestContext.Current.CancellationToken);
        return rows.ToDictionary(r => r.ProfileId);
    }

    private void StubRace(params RaceResult[] results)
    {
        _apiClient.GetActiveGroupsAsync(Arg.Any<CancellationToken>()).Returns([
            new Group
            {
                Id = RoomId,
                Game = "mariokartwii",
                Type = "anybody",
                Rk = "vs_10",
                Players = [],
                Created = DateTime.UtcNow
            }
        ]);

        _apiClient.GetRoomRaceResultsAsync(RoomId, Arg.Any<CancellationToken>())
            .Returns(new Dictionary<int, List<RaceResult>> { [1] = [.. results] });
    }

    private static RaceResult Result(long profileId, float seconds, short playerCount, short reportedPos = 0) =>
        RawResult(profileId, BitConverter.SingleToInt32Bits(seconds), playerCount, reportedPos: reportedPos);

    private static RaceResult RawResult(
        long profileId, int finishTime, short playerCount, int playerId = 0, short reportedPos = 0) => new()
        {
            ProfileID = profileId,
            PlayerID = playerId,
            FinishTime = finishTime,
            CharacterID = 0,
            VehicleID = 0,
            PlayerCount = playerCount,
            FinishPos = reportedPos,
            FramesIn1st = 0,
            CourseID = 1,
            EngineClassID = 2
        };

    /// <summary>Swaps the WFC client for a substitute so canned race data can be fed in.</summary>
    private sealed class StubbedApiFactory(IRetroWFCApiClient apiClient) : CustomWebApplicationFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IRetroWFCApiClient>();
                services.AddSingleton(apiClient);
            });
        }
    }
}
