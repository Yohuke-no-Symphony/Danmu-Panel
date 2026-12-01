using Avalonia;
using Avalonia.Controls;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed class OverlappingAvatarPanel : Panel
{
    private const double AVATAR_STEP_RATIO = 0.65;

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var left = 0d;
        var width = 0d;
        var height = 0d;
        foreach (var child in Children)
        {
            child.Measure(new(double.PositiveInfinity, availableSize.Height));
            var size = child.DesiredSize;
            if (left + size.Width <= availableSize.Width)
            {
                width = left + size.Width;
                height = Math.Max(height, size.Height);
                left += Math.Round(size.Width * AVATAR_STEP_RATIO);
            }
        }
        return new(width, height);
    }

    /// <inheritdoc />
    protected override Size ArrangeOverride(Size finalSize)
    {
        var left = 0d;
        foreach (var child in Children)
        {
            var size = child.DesiredSize;
            if (left + size.Width > finalSize.Width)
            {
                child.Arrange(new(finalSize.Width, 0, 0, 0));
                continue;
            }
            var height = Math.Min(size.Height, finalSize.Height);
            child.Arrange(new(left, (finalSize.Height - height) / 2, size.Width, height));
            left += Math.Round(size.Width * AVATAR_STEP_RATIO);
        }
        return finalSize;
    }
}
