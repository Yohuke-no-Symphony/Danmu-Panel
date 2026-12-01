using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Yohuke.DanmuPanel.I18n;

namespace Yohuke.DanmuPanel.Windowing;

[SupportedOSPlatform("windows")]
internal sealed class WindowsWindowChrome : IWindowChrome
{
    private readonly Window window;
    private readonly nint handle;
    private readonly WindowsCaptionLayout captionLayout;
    private readonly WindowsInputMethodRecovery inputMethodRecovery;
    private readonly WindowContentSizing contentSizing;
    private bool disposed;
    private bool refreshQueued;
    private bool captionLayoutPending = true;
    private Size? deferredClientSize;

    internal WindowsWindowChrome(Window window, IWindowTitleBar titleBar)
    {
        if (window.TryGetPlatformHandle() is not { HandleDescriptor: "HWND", Handle: not 0 } platform)
        {
            throw new ArgumentException(Localization.Get("Window.Chrome.InvalidWindowsHandle"), nameof(window));
        }

        this.window = window;
        handle = platform.Handle;
        captionLayout = new(window, titleBar);
        inputMethodRecovery = new(window, handle);
        contentSizing = new(window, QueueRefresh, ResizeClient, () => window.ClientSize);
        window.Opened += OnOpened;
        window.ScalingChanged += OnScalingChanged;
        window.PropertyChanged += OnWindowChanged;
        window.Resized += OnResized;
        window.LayoutUpdated += OnLayoutUpdated;
        Refresh();
    }

    /// <inheritdoc />
    public void ResizeClient(Size size)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        WindowChrome.ValidateClientSize(size);
        if (window.WindowState != WindowState.Normal)
        {
            deferredClientSize = size;
            return;
        }

        window.SetCurrentValue(Window.WidthProperty, size.Width);
        window.SetCurrentValue(Window.HeightProperty, size.Height);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        window.Opened -= OnOpened;
        window.ScalingChanged -= OnScalingChanged;
        window.PropertyChanged -= OnWindowChanged;
        window.Resized -= OnResized;
        window.LayoutUpdated -= OnLayoutUpdated;
        contentSizing.Dispose();
        inputMethodRecovery.Dispose();
    }

    private void OnOpened(object? sender, EventArgs args)
    {
        QueueRefresh();
    }

    private void OnScalingChanged(object? sender, EventArgs args)
    {
        contentSizing.InvalidateMeasure();
    }

    private void OnWindowChanged(object? sender, AvaloniaPropertyChangedEventArgs args)
    {
        if (args.Property == Window.WindowStateProperty || args.Property == Window.WindowDecorationMarginProperty ||
            args.Property == Window.CanMinimizeProperty || args.Property == Window.CanMaximizeProperty ||
            args.Property == Window.WindowDecorationsThemeProperty || args.Property == TopLevel.ActualThemeVariantProperty)
        {
            QueueRefresh();
        }
    }

    private void OnResized(object? sender, WindowResizedEventArgs args)
    {
        contentSizing.OnResized(args.ClientSize, args.Reason);
        QueueRefresh();
    }

    private void OnLayoutUpdated(object? sender, EventArgs args)
    {
        if (captionLayoutPending)
        {
            captionLayoutPending = !captionLayout.UpdateFromDecorations();
        }

        if (contentSizing.CanFitToContent)
        {
            QueueRefresh();
        }
    }

    private void QueueRefresh()
    {
        if (!disposed && !refreshQueued)
        {
            refreshQueued = true;
            Dispatcher.UIThread.Post(Refresh, DispatcherPriority.Loaded);
        }
    }

    private void Refresh()
    {
        refreshQueued = false;
        if (disposed)
        {
            return;
        }

        captionLayoutPending = !captionLayout.UpdateFromDecorations();
        if (captionLayoutPending)
        {
            var status = WindowsNativeMethods.DwmGetWindowAttribute(handle, WindowsNativeMethods.DWMWA_CAPTION_BUTTON_BOUNDS,
                out var rect, (uint)Marshal.SizeOf<WindowsRect>());
            captionLayout.UseFallback(status >= 0 ? rect.Right - rect.Left : 0);
        }

        if (window.WindowState == WindowState.Normal && deferredClientSize is { } size)
        {
            deferredClientSize = null;
            ResizeClient(size);
        }

        contentSizing.FitToContent();
    }
}
