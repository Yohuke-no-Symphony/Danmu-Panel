using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Yohuke.DanmuPanel.Windowing;

[SupportedOSPlatform("windows")]
internal sealed class WindowsInputMethodRecovery : IDisposable
{
    private readonly Window window;
    private readonly nint handle;
    private readonly Win32Properties.CustomWndProcHookCallback callback;
    private bool disposed;
    private bool inputMethodRecoveryQueued;
    private TextBox? invalidatedCompositionInput;
    private TextBox? deferredCompositionInput;

    internal WindowsInputMethodRecovery(Window window, nint handle)
    {
        this.window = window;
        this.handle = handle;
        callback = WindowProcedure;
        Win32Properties.AddWndProcHookCallback(window, callback);
        window.Activated += OnActivated;
        window.AddHandler(InputElement.GotFocusEvent, OnInputGotFocus, RoutingStrategies.Bubble);
        InputMethod.AddTextInputMethodClientRequeryRequestedHandler(window, OnInputMethodRequeryRequested);
        window.AddHandler(WorkbenchTextInput.NativeContextInvalidatedEvent, OnNativeInputContextInvalidated, RoutingStrategies.Bubble);
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }

        disposed = true;
        Win32Properties.RemoveWndProcHookCallback(window, callback);
        window.Activated -= OnActivated;
        window.RemoveHandler(InputElement.GotFocusEvent, OnInputGotFocus);
        InputMethod.RemoveTextInputMethodClientRequeryRequestedHandler(window, OnInputMethodRequeryRequested);
        window.RemoveHandler(WorkbenchTextInput.NativeContextInvalidatedEvent, OnNativeInputContextInvalidated);
        invalidatedCompositionInput = null;
        deferredCompositionInput = null;
    }

    private nint WindowProcedure(nint nativeWindow, uint message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == WindowsNativeMethods.WM_SETFOCUS)
        {
            QueueInputMethodRecovery();
        }
        else if (message == WindowsNativeMethods.WM_IME_ENDCOMPOSITION && deferredCompositionInput is not null)
        {
            deferredCompositionInput = null;
            QueueInputMethodRecovery();
        }

        return 0;
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        QueueInputMethodRecovery();
    }

    private void OnInputGotFocus(object? sender, FocusChangedEventArgs e)
    {
        if (e.Source is TextBox)
        {
            QueueInputMethodRecovery();
        }
    }

    private void OnInputMethodRequeryRequested(object? sender, RoutedEventArgs e)
    {
        QueueInputMethodRecovery();
    }

    private void OnNativeInputContextInvalidated(object? sender, RoutedEventArgs e)
    {
        if (window.FocusManager?.GetFocusedElement() is TextBox input &&
            ReferenceEquals(TopLevel.GetTopLevel(input), window) && WorkbenchTextInput.IsComposing(input))
        {
            invalidatedCompositionInput = input;
        }

        QueueInputMethodRecovery();
    }

    private void QueueInputMethodRecovery()
    {
        if (disposed || inputMethodRecoveryQueued)
        {
            return;
        }

        inputMethodRecoveryQueued = true;
        Dispatcher.UIThread.Post(() =>
        {
            inputMethodRecoveryQueued = false;
            if (!disposed)
            {
                var focused = window.FocusManager?.GetFocusedElement();
                var cancelComposition = invalidatedCompositionInput is not null &&
                                        ReferenceEquals(invalidatedCompositionInput, focused);
                deferredCompositionInput = !cancelComposition && WorkbenchTextInput.IsComposing(focused)
                    ? focused as TextBox
                    : null;
                if (WorkbenchTextInput.RestoreInputMethod(window, () => RestoreNativeInputWindow(cancelComposition), cancelComposition) ||
                    !ReferenceEquals(invalidatedCompositionInput, focused))
                {
                    invalidatedCompositionInput = null;
                }
            }
        }, DispatcherPriority.Background);
    }

    private bool RestoreNativeInputWindow(bool cancelComposition)
    {
        if (WindowsNativeMethods.GetActiveWindow() != handle || WindowsNativeMethods.GetFocus() != handle)
        {
            return false;
        }

        var keyboardLayout = WindowsNativeMethods.GetKeyboardLayout(0);
        if (keyboardLayout == 0)
        {
            return false;
        }

        if (cancelComposition && !CancelNativeComposition())
        {
            return false;
        }

        WindowsNativeMethods.SendMessage(handle, WindowsNativeMethods.WM_INPUTLANGCHANGE, 0, keyboardLayout);
        return true;
    }

    private bool CancelNativeComposition()
    {
        var context = WindowsNativeMethods.ImmGetContext(handle);
        if (context == 0)
        {
            return true;
        }

        try
        {
            var length = WindowsNativeMethods.ImmGetCompositionString(context, WindowsNativeMethods.GCS_COMPSTR, 0, 0);
            return WindowsNativeMethods.ImmNotifyIME(context, WindowsNativeMethods.NI_COMPOSITIONSTR, WindowsNativeMethods.CPS_CANCEL, 0) != 0 ||
                   length is 0 or WindowsNativeMethods.IMM_ERROR_NODATA;
        }
        finally
        {
            WindowsNativeMethods.ImmReleaseContext(handle, context);
        }
    }
}
