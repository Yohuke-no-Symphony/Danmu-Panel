using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Styling;

namespace Yohuke.DanmuPanel.Views.Components;

internal sealed partial class FoldedDanmuDetailsSurface : UserControl
{
    internal ContentControl ListHost { get; }
    internal ControlTheme PresenterTheme { get; }

    public FoldedDanmuDetailsSurface()
    {
        AvaloniaXamlLoader.Load(this);
        ListHost = this.FindControl<ContentControl>("DetailsListHost")!;
        PresenterTheme = (ControlTheme)Resources["FoldedDanmuDetailsPresenterTheme"]!;
    }
}
