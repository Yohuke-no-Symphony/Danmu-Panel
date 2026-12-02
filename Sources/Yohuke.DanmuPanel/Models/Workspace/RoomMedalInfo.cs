namespace Yohuke.DanmuPanel.Models.Workspace;

/// <summary>直播间接口确认的真实房号、短号、主播 UID 及完整粉丝牌名称。</summary>
public sealed record RoomMedalInfo(long RoomId, long ShortRoomId, long OwnerUid, string MedalName);
