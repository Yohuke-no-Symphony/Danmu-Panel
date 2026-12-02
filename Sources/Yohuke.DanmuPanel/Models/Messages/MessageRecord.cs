using System.Text.Json.Serialization;

namespace Yohuke.DanmuPanel.Models.Messages;

/// <summary>可恢复的直播消息及其阅读与翻译状态。</summary>
public sealed record MessageRecord
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string RoomTabId { get; init; } = "";
    public string RoomId { get; init; } = "";
    public MessageKind Kind { get; init; }
    public long UserUid { get; init; }
    public string UserName { get; init; } = "";

    /// <summary>消息发送者在本直播间的大航海档位，独立于所佩戴粉丝牌的身份。</summary>
    public int RoomGuardLevel { get; init; }

    /// <summary>消息发送者是否为本直播间的房管。</summary>
    public bool IsRoomAdmin { get; init; }

    public string Content { get; init; } = "";

    /// <summary>红包专用内容，旧记录及其他消息类型为空。</summary>
    public RedPocketData? RedPocket { get; init; }

    /// <summary>被回复用户的 UID，旧记录或协议缺失时为 0。</summary>
    public long ReplyUid { get; init; }

    /// <summary>被回复用户的显示名称。</summary>
    public string ReplyUserName { get; init; } = "";

    /// <summary>协议提供的被回复用户名颜色。</summary>
    public string ReplyUserNameColor { get; init; } = "";

    /// <summary>被回复用户是否为神秘人。</summary>
    public bool ReplyIsMystery { get; init; }

    public string MessageId { get; init; } = "";
    public DateTimeOffset Time { get; init; } = DateTimeOffset.UtcNow;
    public bool HasSourceTimestamp { get; init; } = true;
    public bool IsHistory { get; init; }

    /// <summary>标识由测试面板生成的消息，供独立清理使用。</summary>
    public bool IsTest { get; init; }

    public long Generation { get; init; }
    public IReadOnlyList<MessageEmoticon> Emoticons { get; init; } = [];
    public string EmoticonUrl { get; init; } = "";
    public string MedalName { get; init; } = "";
    public int MedalLevel { get; init; }

    /// <summary>所佩戴粉丝牌所属主播的 UID，旧记录或协议缺失时为 0。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public long MedalOwnerUid { get; init; }

    public int MedalGuardLevel { get; init; }
    public string MedalColor { get; init; } = "";
    public string MedalColorStart { get; init; } = "";
    public string MedalColorEnd { get; init; } = "";
    public string MedalColorBorder { get; init; } = "";
    public bool IsMedalLighted { get; init; }
    public string GiftName { get; init; } = "";
    public string GiftId { get; init; } = "";
    public string GiftCoinType { get; init; } = "gold";
    public string GiftTransactionId { get; init; } = "";
    public int Quantity { get; init; } = 1;
    public int BatchComboCount { get; init; }
    public decimal UnitPrice { get; init; }
    public decimal TotalPrice { get; init; }
    /// <summary>标识协议或测试输入明确提供了事件金额，区分零金额与旧记录或缺失金额。</summary>
    public bool HasKnownPrice { get; init; }
    /// <summary>大航海金额是否来自实付通知。</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsGuardPricePaid { get; init; }
    public string ComboId { get; init; } = "";
    public int GuardLevel { get; init; }
    public string BorderColor { get; init; } = "";
    public bool IsRead { get; init; }
    public bool IsPinned { get; init; }
    public bool IsPriority { get; init; }
    public DateTimeOffset? PinnedAt { get; init; }
    public bool HasBeenRead { get; init; }
    public int ReadQuantity { get; init; }
    public decimal ReadTotalPrice { get; init; }
    public string? Translation { get; init; }
    public string? TranslationFingerprint { get; init; }
}
