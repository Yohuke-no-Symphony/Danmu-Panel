using Yohuke.DanmuPanel.Models.Workspace;
using Yohuke.DanmuPanel.Services;

namespace Yohuke.DanmuPanel.Tests.Integration;

internal sealed class ControlledRoomMedalService : IRoomMedalService
{
    internal Dictionary<string, RoomMedalInfo> Cached { get; } = new();
    internal Dictionary<string, TaskCompletionSource<RoomMedalInfo?>> Pending { get; } = new();
    internal List<string> Requests { get; } = [];

    public RoomMedalInfo? GetCached(string roomId)
    {
        return Cached.GetValueOrDefault(roomId);
    }

    public Task<RoomMedalInfo?> RefreshAsync(string roomId, CancellationToken cancellationToken = default)
    {
        Requests.Add(roomId);
        return Pending.TryGetValue(roomId, out var pending) ? pending.Task : Task.FromResult(GetCached(roomId));
    }
}
