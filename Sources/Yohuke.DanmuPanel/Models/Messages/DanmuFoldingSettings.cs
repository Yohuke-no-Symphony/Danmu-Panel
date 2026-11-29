namespace Yohuke.DanmuPanel.Models.Messages;

/// <summary>普通弹幕按相同正文折叠的显示设置。</summary>
public sealed record DanmuFoldingSettings
{
    public bool Enabled { get; init; } = true;
    public int WindowSeconds { get; init; } = 5;
    public int MinimumCount { get; init; } = 3;
}
