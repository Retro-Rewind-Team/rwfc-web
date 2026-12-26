using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using RetroRewindWebsite.Services.External;
using Shouldly;
using Xunit;

namespace RetroRewindWebsite.Tests.Unit.External;

/// <summary>
/// WFC only creates a room's race results URL once its first race finishes, so a 404 is the normal
/// answer for a new room or one that closed without racing. Logging it as an error put thousands of
/// stack traces a day into the error log.
/// </summary>
[Trait("Category", "Unit")]
public class RetroWFCApiClientTests
{
    [Fact]
    public async Task TreatsANotFoundRoomAsHavingNoResultsYet()
    {
        var logger = new RecordingLogger();
        var client = CreateClient(HttpStatusCode.NotFound, logger);

        var results = await client.GetRoomRaceResultsAsync("ABCDEF", TestContext.Current.CancellationToken);

        results.ShouldBeEmpty();
        logger.Levels.ShouldNotContain(level => level >= LogLevel.Warning);
    }

    [Fact]
    public async Task StillLogsOtherHttpFailuresAsErrors()
    {
        var logger = new RecordingLogger();
        var client = CreateClient(HttpStatusCode.InternalServerError, logger);

        var results = await client.GetRoomRaceResultsAsync("ABCDEF", TestContext.Current.CancellationToken);

        results.ShouldBeEmpty();
        logger.Levels.ShouldContain(LogLevel.Error);
    }

    // CRC32 of "RT/0.szs"-style filenames, above the range of an int.
    private const long FilenameHash = 4175845101;

    [Fact]
    public async Task OneRoomOnAFilenameHashDoesNotEmptyTheRoomList()
    {
        var client = CreateClient(HttpStatusCode.OK, new RecordingLogger(), $$$"""
            [
              {"id":"A","game":"mariokartwii","type":"anybody","players":{},"race":{"num":1,"course":300,"cc":1}},
              {"id":"B","game":"mariokartwii","type":"anybody","players":{},"race":{"num":4,"course":{{{FilenameHash}}},"cc":1}}
            ]
            """);

        var groups = await client.GetActiveGroupsAsync(TestContext.Current.CancellationToken);

        groups.Select(g => g.Race!.Course).ShouldBe([300, FilenameHash]);
    }

    [Fact]
    public async Task ReadsRaceResultsWithAFilenameHash()
    {
        var client = CreateClient(HttpStatusCode.OK, new RecordingLogger(), $$$"""
            {"results":{"1":[{"ProfileID":1,"CourseID":{{{FilenameHash}}}}]}}
            """);

        var results = await client.GetRoomRaceResultsAsync("ABCDEF", TestContext.Current.CancellationToken);

        results[1].ShouldHaveSingleItem().CourseID.ShouldBe(FilenameHash);
    }

    private static RetroWFCApiClient CreateClient(HttpStatusCode status, RecordingLogger logger, string body = "") =>
        new(new HttpClient(new StubHandler(status, body)), new ConfigurationBuilder().Build(), logger);

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private sealed class RecordingLogger : ILogger<RetroWFCApiClient>
    {
        public List<LogLevel> Levels { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Levels.Add(logLevel);
    }
}
