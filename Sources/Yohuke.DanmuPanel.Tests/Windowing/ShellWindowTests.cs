using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Yohuke.DanmuPanel.Layouts;
using Yohuke.DanmuPanel.Views;
using Yohuke.DanmuPanel.Views.Components;
using Yohuke.DanmuPanel.Windowing;
using Xunit;

namespace Yohuke.DanmuPanel.Tests.Windowing;

/// <summary>验证五面板工作台的真实 Dock 布局、浮窗置顶及退出持久化。</summary>
public sealed class ShellWindowTests
{
    /// <summary>五个面板唯一注册，主窗取消置顶后仍保留浮窗独立选择。</summary>
    [AvaloniaFact]
    public async Task FivePanelsFloatAndKeepIndependentTopmostState()
    {
        var directory = CreateDirectory();
        var shell = CreateShell(directory);
        try
        {
            await shell.InitializeLayoutAsync();
            shell.Show();
            Pump(shell);
            Assert.Equal(8, shell.Layouts.PanelAdapters.Count);
            Assert.False(shell.Layouts.IsVisible(WorkbenchPanelIds.TEST_MESSAGES));
            Assert.True(WorkspaceLayoutValidator.TryValidate(shell.Layouts.CaptureFile(), out _));
            shell.FloatPanel(WorkbenchPanelIds.GIFT);
            Pump(shell);
            var gift = Assert.Single(shell.Layouts.FloatingWindows);
            WorkbenchWindowTopmost.SetIsIndependentlyTopmost(gift, true);
            shell.FloatPanel(WorkbenchPanelIds.GUARD);
            Pump(shell);
            var guard = shell.Layouts.FloatingWindows.Single(window => !ReferenceEquals(window, gift));
            Assert.True(gift.Topmost);
            Assert.False(guard.Topmost);
            shell.Topmost = true;
            Assert.True(gift.Topmost);
            Assert.True(guard.Topmost);
            shell.Topmost = false;
            Assert.True(gift.Topmost);
            Assert.False(guard.Topmost);
        }
        finally
        {
            await shell.CloseAsync();
            Assert.Empty(shell.Layouts.FloatingWindows);
            Directory.Delete(directory, true);
        }
    }

    /// <summary>隐藏状态与命名布局跨启动恢复，恢复默认后重新显示全部面板。</summary>
    [AvaloniaFact]
    public async Task CustomLayoutAndHiddenPanelSurviveRestart()
    {
        var directory = CreateDirectory();
        var first = CreateShell(directory);
        string presetId;
        try
        {
            await first.InitializeLayoutAsync();
            first.Show();
            Pump(first);
            first.Layouts.HidePanel(WorkbenchPanelIds.GIFT);
            presetId = first.Layouts.SaveAs("测试布局");
            await first.CloseAsync();
        }
        catch
        {
            await first.CloseAsync();
            Directory.Delete(directory, true);
            throw;
        }

        var second = CreateShell(directory);
        try
        {
            await second.InitializeLayoutAsync();
            second.Show();
            Pump(second);
            Assert.Equal(presetId, second.Layouts.CurrentPresetId);
            Assert.False(second.Layouts.IsVisible(WorkbenchPanelIds.GIFT));
            Assert.Equal("测试布局", second.Layouts.Presets.Single(preset => preset.Id == presetId).Name);
            second.Layouts.RestoreDefault();
            Assert.All(WorkbenchPanelIds.ForVersion(1), id => Assert.True(second.Layouts.IsVisible(id)));
            Assert.False(second.Layouts.IsVisible(WorkbenchPanelIds.TEST_MESSAGES));
        }
        finally
        {
            await second.CloseAsync();
            Directory.Delete(directory, true);
        }
    }

    /// <summary>应用保存失败时窗口保持可用，后续关闭能重新执行保存。</summary>
    [AvaloniaFact]
    public async Task FailedShutdownCanRetryWithoutLosingTheWindow()
    {
        var directory = CreateDirectory();
        var shell = CreateShell(directory);
        var attempts = 0;
        try
        {
            await shell.InitializeLayoutAsync();
            shell.Show();
            shell.BeforeCloseAsync = () =>
            {
                attempts++;
                return attempts == 1 ? Task.FromException(new IOException("storage failure")) : Task.CompletedTask;
            };
            await Assert.ThrowsAsync<IOException>(shell.CloseAsync);
            Assert.True(shell.IsVisible);
            Assert.True(shell.IsEnabled);
            Assert.False(shell.CanClose);
            await shell.CloseAsync();
            Assert.Equal(2, attempts);
            Assert.True(shell.CanClose);
            Assert.False(shell.IsVisible);
        }
        finally
        {
            shell.BeforeCloseAsync = null;
            await shell.CloseAsync();
            Directory.Delete(directory, true);
        }
    }

    /// <summary>损坏布局被保留，并从最近有效备份恢复。</summary>
    [Fact]
    public async Task LayoutCorruptionRestoresTheLatestValidBackup()
    {
        var directory = CreateDirectory();
        try
        {
            var store = new WorkspaceLayoutStore(directory);
            var original = await store.LoadAsync();
            await store.SaveAsync(original);
            await File.WriteAllTextAsync(store.FilePath, "{not valid json");
            var recovered = await store.LoadAsync();
            Assert.Equal(WorkspaceLayoutSerializer.Serialize(original), WorkspaceLayoutSerializer.Serialize(recovered));
            Assert.Single(Directory.GetFiles(store.CorruptDirectory));
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>macOS 标题栏保留确认框按内容定高，尺寸变化后取消按钮仍在客户区内。</summary>
    [AvaloniaFact]
    public void MacChromeKeepsConfirmationSizedToContent()
    {
        if (!OperatingSystem.IsMacOS())
        {
            Assert.Skip("需要 macOS 窗口装饰。");
        }

        var detail = string.Concat(Enumerable.Repeat("长房间名的清空确认说明", 20));
        var dialog = new ConfirmationWindow("清空该面板", detail);
        try
        {
            var frame = Assert.IsType<WindowFrameSurface>(dialog.Content);
            using var chrome = new MacOsWindowChrome(dialog, frame.TitleBar);
            Assert.Equal(SizeToContent.Height, dialog.SizeToContent);
            dialog.Show();
            Pump(dialog);
            var initialHeight = dialog.ClientSize.Height;
            dialog.Width = 360;
            Pump(dialog);

            Assert.True(dialog.ClientSize.Height > initialHeight);
            var cancel = Assert.Single(dialog.GetVisualDescendants().OfType<Button>(), button => button.Name == "CancelDeleteButton");
            var position = cancel.TranslatePoint(default, dialog)!.Value;
            Assert.InRange(position.Y + cancel.Bounds.Height, cancel.Bounds.Height, dialog.ClientSize.Height);
        }
        finally
        {
            dialog.Close();
        }
    }

    /// <summary>原生红绿灯位置较高时，实际标题栏仍为监听和置顶按钮留出完整边框。</summary>
    [AvaloniaTheory]
    [InlineData(14, 18)]
    [InlineData(19, 19)]
    [InlineData(27, 27)]
    public async Task MacCaptionLayoutKeepsTitleBarActionBordersVisible(double nativeCenter, double contentCenter)
    {
        var directory = CreateDirectory();
        var toolbar = new WorkspaceToolbarSurface();
        var shell = CreateShell(directory, toolbar);
        try
        {
            await shell.InitializeLayoutAsync();
            shell.Show();
            var titleBar = Assert.Single(shell.GetVisualDescendants().OfType<WindowTitleBar>());
            var caption = new Rect(10, nativeCenter - 7, 52, 14);
            titleBar.Height = MacOsCaptionGeometry.GetTitleBarHeight(WindowTitleBar.DEFAULT_HEIGHT, caption);
            titleBar.CaptionInsets = MacOsCaptionGeometry.GetCaptionInsets(caption, titleBar.Height, 36);
            Pump(shell);

            var listen = Assert.Single(toolbar.GetVisualDescendants().OfType<Button>());
            var pin = Assert.IsType<WindowPinButton>(titleBar.RightContent);
            foreach (var action in new[] { listen, pin })
            {
                var origin = action.TranslatePoint(default, titleBar)!.Value;
                Assert.Equal(32, action.Bounds.Height);
                Assert.InRange(origin.Y, 2, titleBar.Bounds.Height);
                Assert.InRange(origin.Y + action.Bounds.Height, 0, titleBar.Bounds.Height - titleBar.CaptionInsets.Bottom - 2);
                Assert.InRange(Math.Abs(origin.Y + action.Bounds.Height / 2 - contentCenter), 0, 0.5 / shell.RenderScaling);
            }
        }
        finally
        {
            await shell.CloseAsync();
            Directory.Delete(directory, true);
        }
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "danmu-panel-shell-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static ShellWindow CreateShell(string directory, Control? toolbar = null)
    {
        var panels = WorkbenchPanelIds.All.ToDictionary(id => id, id => (Control)new TextBlock { Text = id });
        return new(panels, toolbar ?? new Button { Content = "Listen" }, directory);
    }

    private static void Pump(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }
}
