using Avalonia.Controls;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed class FoldedDanmuListBoxItem(FoldedDanmuRow row) : ListBoxItem
{
    internal FoldedDanmuRow Row { get; } = row;

    /// <inheritdoc />
    protected override Type StyleKeyOverride => typeof(ListBoxItem);
}
