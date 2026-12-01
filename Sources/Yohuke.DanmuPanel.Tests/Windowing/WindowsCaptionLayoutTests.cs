using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Yohuke.DanmuPanel.Views.Components;
using Yohuke.DanmuPanel.Windowing;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Windowing;

/// <summary>验证 Windows 装饰预留按钮空间时保留一整块可自定义的标题栏。</summary>
public sealed class WindowsCaptionLayoutTests
{
    /// <summary>按钮预留区只影响标题内容的排列，半透明背景贯穿整个窗口。</summary>
    [AvaloniaFact]
    public void SharedTitleBarPaintsItsBackgroundOnceAcrossTheButtonArea()
    {
        var window = new Window { Width = 640, Height = 320, Content = new Border() };
        var titleBar = WindowChrome.AttachFrame(window, new Button());
        var chrome = new WindowsCaptionLayout(window, titleBar);
        var brush = new SolidColorBrush(Color.Parse("#8054A0E8"));
        window.Resources["AppTitleBarBrush"] = brush;
        try
        {
            window.Show();
            chrome.UseFallback(180);
            window.UpdateLayout();

            var surface = titleBar.FindControl<Border>("TitleBarSurface")!;
            var content = Assert.IsType<Grid>(surface.Child);
            Assert.Same(brush, surface.Background);
            Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(content.Background).Color);
            Assert.Equal(window.ClientSize.Width, surface.Bounds.Width);
            Assert.Equal(surface.Bounds.Width - surface.Padding.Left - surface.Padding.Right, content.Bounds.Width);
            Assert.Equal(180 / window.RenderScaling, titleBar.CaptionInsets.Right);
            Assert.Null(window.Clip);
            Assert.NotNull(window.WindowDecorationsTheme);
            Assert.Equal(WindowDecorationsElementRole.TitleBar, WindowDecorationProperties.GetElementRole(titleBar));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>原生测量不可用时按窗口允许的操作预留空间，全屏后收回空间。</summary>
    [AvaloniaTheory]
    [InlineData(true, true, 138)]
    [InlineData(true, false, 92)]
    [InlineData(false, false, 46)]
    public void MissingNativeBoundsUseTheWindowCapabilities(bool canMinimize, bool canMaximize, double expectedWidth)
    {
        var window = new Window { CanMinimize = canMinimize, CanMaximize = canMaximize };
        var titleBar = WindowChrome.AttachFrame(window);
        var chrome = new WindowsCaptionLayout(window, titleBar);
        try
        {
            window.Show();
            chrome.UseFallback(0);
            Assert.Equal(new Thickness(0, 0, expectedWidth, 0), titleBar.CaptionInsets);
            window.WindowState = WindowState.FullScreen;
            Dispatcher.UIThread.RunJobs();
            Assert.True(chrome.UpdateFromDecorations());
            Assert.Equal(default, titleBar.CaptionInsets);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>分数缩放下将客户区像素换算为逻辑单位再恢复，尺寸不累积误差。</summary>
    [Theory]
    [InlineData(1.25, 83)]
    [InlineData(1.75, 9)]
    [InlineData(2.5, 166)]
    public void ContentSizingPreservesMeasuredPixels(double scaling, int pixels)
    {
        Assert.Equal(pixels, WindowSizingGeometry.ToPixels(pixels / scaling, scaling));
    }
}
