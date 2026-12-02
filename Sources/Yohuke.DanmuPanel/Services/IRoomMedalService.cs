using Yohuke.DanmuPanel.Models.Workspace;

namespace Yohuke.DanmuPanel.Services;

/// <summary>读取指定房间公开的粉丝牌资料。</summary>
public interface IRoomMedalService
{
    /// <summary>取得最近一次确认的房间资料，可使用真实房号或短号。</summary>
    RoomMedalInfo? GetCached(string roomId);

    /// <summary>按需刷新房间资料，暂时无法查询时返回已有资料。</summary>
    Task<RoomMedalInfo?> RefreshAsync(string roomId, CancellationToken cancellationToken = default);
}
