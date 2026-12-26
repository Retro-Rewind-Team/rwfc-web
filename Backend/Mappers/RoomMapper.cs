using RetroRewindWebsite.Helpers;
using RetroRewindWebsite.Models.DTOs.Player;
using RetroRewindWebsite.Models.DTOs.Room;
using RetroRewindWebsite.Models.Entities.Room;
using RetroRewindWebsite.Models.External;

namespace RetroRewindWebsite.Mappers;

/// <summary>
/// Maps WFC API room data and persisted snapshot entities to their DTO forms.
/// </summary>
public static class RoomMapper
{
    /// <summary>
    /// Maps a raw RWFC API <see cref="Group"/> to <see cref="RoomDto"/>, resolving the reported
    /// course to a course ID and display name via <paramref name="tracks"/>, keyed by reported value.
    /// </summary>
    public static RoomDto ToDto(Group group, Dictionary<long, (short CourseId, string Name)> tracks)
    {
        var players = group.Players.Select(kvp => ToPlayerDto(kvp.Value, kvp.Key)).ToList();

        var playersWithVR = players.Where(p => p.VR is > 0).ToList();
        int? averageVR = playersWithVR.Count > 0
            ? (int)Math.Round(playersWithVR.Average(p => p.VR!.Value))
            : null;

        // An unknown ReportId becomes -1: casting it would wrap onto another track's course ID.
        var reported = group.Race?.Course ?? -1;
        var courseId = tracks.TryGetValue(reported, out var track) ? track.CourseId
            : reported is >= 0 and <= short.MaxValue ? (short)reported
            : (short)-1;

        return new RoomDto(
            Id: group.Id,
            Type: group.Type,
            Created: group.Created,
            Host: group.Host ?? string.Empty,
            Rk: group.Rk,
            Players: players,
            AverageVR: averageVR,
            Race: group.Race != null
                ? new RaceDto(group.Race.Num, courseId, group.Race.Cc, track.Name)
                : null,
            Suspend: group.Suspend
        );
    }

    /// <summary>
    /// Maps a persisted room snapshot entity to the response DTO served by history endpoints.
    /// Note: <c>MinimumId</c> and <c>MaximumId</c> are left at 0, callers populate them
    /// from separate min/max queries when needed.
    /// </summary>
    public static RoomStatusResponseDto ToResponseDto(RoomSnapshotEntity entity) =>
        new(
            Rooms: entity.Rooms.Select(ToRoomDto).ToList(),
            Timestamp: entity.Timestamp,
            Id: entity.Id,
            MinimumId: 0,
            MaximumId: 0,
            TotalPlayers: entity.TotalPlayers
        );

    /// <summary>
    /// Maps a live-cache entry (room list + metadata) to the response DTO served by the
    /// current-status endpoint.
    /// </summary>
    public static RoomStatusResponseDto ToResponseDto(List<RoomDto> rooms, int id, DateTime timestamp) =>
        new(
            Rooms: rooms,
            Timestamp: timestamp,
            Id: id,
            MinimumId: 0,
            MaximumId: 0,
            TotalPlayers: rooms.Sum(r => r.Players.Count)
        );

    /// <summary>
    /// Maps a room snapshot entity to the summary DTO used by the history list endpoint.
    /// </summary>
    public static RoomSnapshotDto ToSnapshotDto(RoomSnapshotEntity entity) =>
        new(
            Id: entity.Id,
            Timestamp: entity.Timestamp,
            TotalPlayers: entity.TotalPlayers,
            TotalRooms: entity.TotalRooms,
            PublicRooms: entity.PublicRooms,
            PrivateRooms: entity.PrivateRooms,
            Rooms: [.. entity.Rooms.Select(r => new RoomSnapshotRoomDto(
                RoomId: r.Id,
                Type: r.Type,
                Rk: r.Rk,
                PlayerCount: r.Players.Count,
                CourseId: r.Race?.Course,
                TrackName: r.Race?.TrackName,
                TrackId: null
            ))]
        );

    /// <summary>
    /// Converts a <see cref="RoomDto"/> to its persisted entity representation.
    /// </summary>
    public static RoomData ToRoomData(RoomDto dto) =>
        new(
            Id: dto.Id,
            Type: dto.Type,
            Created: dto.Created,
            Host: dto.Host,
            Rk: dto.Rk,
            Players: dto.Players.Select(p => new RoomPlayerData(
                Pid: p.Pid,
                Name: p.Name,
                FriendCode: p.FriendCode,
                VR: p.VR,
                BR: p.BR,
                IsOpenHost: p.IsOpenHost,
                IsSuspended: p.IsSuspended,
                Mii: p.Mii != null ? new MiiData(p.Mii.Data, p.Mii.Name) : null,
                ConnectionMap: p.ConnectionMap,
                SlotId: p.SlotId,
                CountryAlpha2: p.CountryAlpha2,
                CountryName: p.CountryName
            )).ToList(),
            AverageVR: dto.AverageVR,
            Race: dto.Race != null ? new RaceData(dto.Race.Num, dto.Race.Course, dto.Race.Cc, dto.Race.TrackName) : null,
            Suspend: dto.Suspend
        );

    /// <summary>
    /// Converts a persisted <see cref="RoomData"/> back to its DTO representation for API responses.
    /// </summary>
    public static RoomDto ToRoomDto(RoomData data) =>
        new(
            Id: data.Id,
            Type: data.Type,
            Created: data.Created,
            Host: data.Host,
            Rk: data.Rk,
            Players: data.Players.Select(p => new RoomPlayerDto(
                Pid: p.Pid,
                Name: p.Name,
                FriendCode: p.FriendCode,
                VR: p.VR,
                BR: p.BR,
                IsOpenHost: p.IsOpenHost,
                IsSuspended: p.IsSuspended,
                Mii: p.Mii != null ? new MiiDto(p.Mii.Data, p.Mii.Name) : null,
                ConnectionMap: p.ConnectionMap,
                SlotId: p.SlotId,
                CountryAlpha2: p.CountryAlpha2,
                CountryName: p.CountryName
            )).ToList(),
            AverageVR: data.AverageVR,
            Race: data.Race != null ? new RaceDto(data.Race.Num, data.Race.Course, data.Race.Cc, data.Race.TrackName) : null,
            Suspend: data.Suspend
        );

    /// <summary>
    /// Maps an external WFC player to the room player DTO, normalising empty VR/BR strings to null.
    /// </summary>
    private static RoomPlayerDto ToPlayerDto(ExternalPlayer player, string slotId)
    {
        List<string> connectionMap = string.IsNullOrEmpty(player.Conn_map)
            ? []
            : [.. player.Conn_map.Select(c => c.ToString())];

        var mii = player.Mii?.FirstOrDefault() is { } firstMii
            ? new MiiDto(firstMii.Data, firstMii.Name)
            : null;

        return new RoomPlayerDto(
            Pid: player.Pid,
            Name: player.Name,
            FriendCode: player.Fc,
            VR: string.IsNullOrEmpty(player.Ev) ? null : player.VR,
            BR: string.IsNullOrEmpty(player.Eb) ? null : player.BR,
            IsOpenHost: player.IsOpenHost,
            IsSuspended: player.IsSuspended,
            Mii: mii,
            ConnectionMap: connectionMap,
            SlotId: slotId,
            CountryAlpha2: WiiCountryHelper.GetFlag(player.WiiCountryCode),
            CountryName: WiiCountryHelper.GetName(player.WiiCountryCode)
        );
    }
}
