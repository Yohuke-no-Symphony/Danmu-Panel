using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.Workspace;

namespace Yohuke.DanmuPanel.ViewModels;

public sealed partial class FeedViewModel
{
    private RoomMedalInfo? roomMedal;
    private CancellationTokenSource? roomMedalRequest;

    private void UpdateRoomMedalLookup()
    {
        if (room is null || kind != MessageKind.Danmu || !ShowFanMedals || !HideFanMedalName)
        {
            ClearRoomMedalLookup();
            return;
        }
        if (roomMedalRequest is not null)
        {
            return;
        }

        var roomId = room.RoomId;
        roomMedal = runtime.RoomMedals.GetCached(roomId);
        roomMedalRequest = new();
        TrackBackground(RefreshRoomMedalAsync(roomId, roomMedalRequest.Token));
    }

    private async Task RefreshRoomMedalAsync(string roomId, CancellationToken cancellationToken)
    {
        try
        {
            var result = await runtime.RoomMedals.RefreshAsync(roomId, cancellationToken);
            if (cancellationToken.IsCancellationRequested || room?.RoomId != roomId)
            {
                return;
            }
            if (string.IsNullOrEmpty(result?.MedalName))
            {
                roomMedalRequest?.Dispose();
                roomMedalRequest = null;
            }
            if (result is null || result == roomMedal)
            {
                return;
            }

            roomMedal = result;
            Interlocked.Increment(ref projectionOptionsRevision);
            if (hasLoadedRoom)
            {
                RequestSnapshotRefresh();
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private void ClearRoomMedalLookup()
    {
        roomMedalRequest?.Cancel();
        roomMedalRequest?.Dispose();
        roomMedalRequest = null;
        roomMedal = null;
    }
}
