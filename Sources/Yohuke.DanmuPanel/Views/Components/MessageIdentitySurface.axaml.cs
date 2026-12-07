using Avalonia;
using Avalonia.Controls;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class MessageIdentitySurface : DockPanel
{
    protected override Type StyleKeyOverride => typeof(DockPanel);

    public MessageIdentitySurface()
    {
        InitializeComponent();
    }

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var metadataWidth = UserName.FontSize > MessageFeedColumnLayout.MIN_COLUMN_WIDTH
            ? Math.Max(0, availableSize.Width - UserName.FontSize)
            : double.PositiveInfinity;
        var avatarSizeLimit = Math.Max(0, metadataWidth - UserAvatar.Margin.Left - UserAvatar.Margin.Right);
        UserAvatar.SetCurrentValue(MaxWidthProperty, avatarSizeLimit);
        UserAvatar.SetCurrentValue(MaxHeightProperty, avatarSizeLimit);
        var timestampWidthLimit = double.PositiveInfinity;
        if (double.IsFinite(metadataWidth))
        {
            UserAvatar.Measure(availableSize);
            timestampWidthLimit = Math.Max(0, metadataWidth - UserAvatar.DesiredSize.Width);
        }
        Timestamp.SetCurrentValue(MaxWidthProperty, timestampWidthLimit);
        return base.MeasureOverride(availableSize);
    }
}
