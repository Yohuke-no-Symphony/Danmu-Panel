using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;

namespace Yohuke.DanmuPanel.Windowing;

internal sealed class WindowsCaptionLayout
{
    private const double FALLBACK_BUTTON_WIDTH = 46;

    private readonly Window window;
    private readonly IWindowTitleBar titleBar;
    private Control? overlay;
    private StackPanel? buttons;

    internal WindowsCaptionLayout(Window window, IWindowTitleBar titleBar)
    {
        this.window = window;
        this.titleBar = titleBar;
        window.Classes.Add("integratedWindowsFrame");
        WindowDecorationProperties.SetElementRole(titleBar.View, WindowDecorationsElementRole.TitleBar);
    }

    internal bool UpdateFromDecorations()
    {
        if (window.WindowState == WindowState.FullScreen)
        {
            titleBar.CaptionInsets = default;
            return true;
        }

        var host = window.GetVisualParent() as StyledElement;
        var decorations = host?.GetLogicalChildren().OfType<WindowDrawnDecorations>().FirstOrDefault();
        var currentOverlay = decorations?.Content?.Overlay;
        if (buttons is null || !ReferenceEquals(overlay, currentOverlay))
        {
            overlay = currentOverlay;
            buttons = overlay?.GetVisualDescendants().OfType<StackPanel>()
                .FirstOrDefault(panel => panel.Name == "PART_OverlayPanel");
        }

        if (buttons is not { IsEffectivelyVisible: true, IsArrangeValid: true } || buttons.Bounds.Width <= 0 ||
            buttons.TranslatePoint(default, window) is not { } origin)
        {
            return false;
        }

        titleBar.CaptionInsets = new(0, 0, Math.Clamp(window.Bounds.Width - origin.X, 0, window.Bounds.Width), 0);
        return true;
    }

    internal void UseFallback(int measuredWidth)
    {
        var width = measuredWidth > 0
            ? measuredWidth / window.RenderScaling
            : FALLBACK_BUTTON_WIDTH * (1 + (window.CanMinimize ? 1 : 0) + (window.CanMaximize ? 1 : 0));
        titleBar.CaptionInsets = new(0, 0, width, 0);
    }
}
