using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class FoldedDanmuDetailsSurface : UserControl
{
    internal ContentControl ListHost { get; }
    internal Button CloseButton { get; }

    public FoldedDanmuDetailsSurface()
    {
        AvaloniaXamlLoader.Load(this);
        ListHost = this.FindControl<ContentControl>("DetailsListHost")!;
        CloseButton = this.FindControl<Button>("CloseDetailsButton")!;
    }
}
