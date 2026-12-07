using Yohuke.DanmuPanel.Models.Messages;
using Yohuke.DanmuPanel.Models.Appearance;
using Yohuke.DanmuPanel.Models.Translation;

namespace Yohuke.DanmuPanel.Models.State;

/// <summary>阅读台的全局设置。</summary>
public sealed class PanelSettings
{
    /// <summary>消息列表默认加载的普通记录数量。</summary>
    public const int DEFAULT_MESSAGE_RETENTION_COUNT = 300;

    /// <summary>消息列表允许配置的最大普通记录数量。</summary>
    public const int MAX_MESSAGE_RETENTION_COUNT = 10000;

    internal const double DEFAULT_TEXT_SCALE = 1;
    internal const double MIN_MESSAGE_TEXT_SCALE = 0.5;
    internal const double MAX_MESSAGE_TEXT_SCALE = 5;
    internal const double MIN_PINYIN_TEXT_SCALE = DEFAULT_TEXT_SCALE;
    internal const double MAX_PINYIN_TEXT_SCALE = 2;

    public string Language { get; set; } = "system";
    public string Theme { get; set; } = "system";
    public ColorSchemeSettings ColorScheme { get; set; } = new();

    /// <summary>SC、礼物与大航海消息各自独立的边框粗细。</summary>
    public MessageBorderSettings MessageBorders { get; set; } = new();

    /// <summary>在 macOS 主窗口内显示菜单；默认使用系统菜单栏。</summary>
    public bool UseWindowMenuOnMac { get; set; }

    /// <summary>启动后后台检查 GitHub 正式发布，旧配置默认开启。</summary>
    public bool CheckForUpdatesOnStartup { get; set; } = true;

    public TranslationSettings Translation { get; set; } = new();
    public MessageReadOptions Reading { get; set; } = new();

    /// <summary>SC、礼物与大航海各自独立的未读和已读排序。</summary>
    public MessageSortSettings MessageSorting { get; set; } = new();
    public bool ShowUserPinyin { get; set; }
    public bool ShowGiftPinyin { get; set; }

    /// <summary>为弹幕正文显示带声调拼音，默认关闭。</summary>
    public bool ShowDanmuPinyin { get; set; }

    /// <summary>为 SC 正文显示带声调拼音，默认关闭。</summary>
    public bool ShowSuperChatPinyin { get; set; }

    /// <summary>用户名、礼物名、弹幕及 SC 共用的拼音排版，默认在汉字上方逐字对齐。</summary>
    public PinyinLayoutMode PinyinLayout { get; set; } = PinyinLayoutMode.Ruby;

    /// <summary>在消息面板文字缩放基础上额外应用于拼音的倍率。</summary>
    public double PinyinTextScale { get; set; } = DEFAULT_TEXT_SCALE;

    /// <summary>弹幕、SC、礼物、舰长及红包面板共用的文字缩放比例。</summary>
    public double MessageTextScale { get; set; } = DEFAULT_TEXT_SCALE;

    /// <summary>宽松与紧凑布局分别记忆消息分栏比例，粉丝牌保持固定宽度。</summary>
    public MessageColumnSettings MessageColumns { get; set; } = new();

    /// <summary>四类消息面板共用的常规窗口容量，置顶与未读优先消息额外显示。</summary>
    public int MessageRetentionCount { get; set; } = DEFAULT_MESSAGE_RETENTION_COUNT;

    /// <summary>在四类消息的用户名左侧显示圆形头像，旧配置默认开启。</summary>
    public bool ShowUserAvatars { get; set; } = true;

    /// <summary>在弹幕中显示粉丝牌及无粉丝牌占位，旧配置默认开启。</summary>
    public bool ShowFanMedals { get; set; } = true;

    /// <summary>在弹幕中只显示当前房间的粉丝牌等级，其他粉丝牌和无牌显示 0。</summary>
    public bool HideFanMedalName { get; set; }

    /// <summary>为四类消息启用 Neo 紧凑显示，旧配置默认启用。</summary>
    public bool CompactDanmuDisplay { get; set; } = true;

    /// <summary>紧凑显示时弹幕、礼物及上舰正文是否自动换行。</summary>
    public bool CompactDanmuWrap { get; set; }

    /// <summary>紧凑显示时 SC 正文是否自动换行。</summary>
    public bool CompactSuperChatWrap { get; set; } = true;

    /// <summary>自动循环滚动超出单行宽度的消息正文与译文，默认开启。</summary>
    public bool AutoScrollLongMessages { get; set; } = true;

    /// <summary>隐藏仅包含表情的普通弹幕，默认关闭。</summary>
    public bool HideEmoticonDanmu { get; set; }

    /// <summary>普通弹幕的重复内容折叠策略，旧配置默认启用。</summary>
    public DanmuFoldingSettings DanmuFolding { get; set; } = new();

    public DanmuRegexFilterSettings DanmuRegexFilter { get; set; } = new();

    /// <summary>跨直播间共用的特别关注用户，旧配置默认使用空名单。</summary>
    public SpecialAttentionSettings SpecialAttention { get; set; } = new();

    public string? DefaultAccountId { get; set; }
    public string? SelectedWorkspaceId { get; set; }
}
