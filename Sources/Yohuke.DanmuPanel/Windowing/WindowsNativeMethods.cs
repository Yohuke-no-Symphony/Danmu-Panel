using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Yohuke.DanmuPanel.Windowing;

[SupportedOSPlatform("windows")]
internal static partial class WindowsNativeMethods
{
    internal const uint WM_SETFOCUS = 0x0007;
    internal const uint WM_INPUTLANGCHANGE = 0x0051;
    internal const uint WM_IME_ENDCOMPOSITION = 0x010E;
    internal const uint NI_COMPOSITIONSTR = 0x0015;
    internal const uint CPS_CANCEL = 0x0004;
    internal const uint GCS_COMPSTR = 0x0008;
    internal const int IMM_ERROR_NODATA = -1;
    internal const uint DWMWA_CAPTION_BUTTON_BOUNDS = 5;

    [LibraryImport("user32.dll")]
    internal static partial nint GetActiveWindow();

    [LibraryImport("user32.dll")]
    internal static partial nint GetFocus();

    [LibraryImport("user32.dll")]
    internal static partial nint GetKeyboardLayout(uint threadId);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    internal static partial nint SendMessage(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("imm32.dll")]
    internal static partial nint ImmGetContext(nint window);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmReleaseContext(nint window, nint context);

    [LibraryImport("imm32.dll")]
    internal static partial int ImmNotifyIME(nint context, uint action, uint index, uint value);

    [LibraryImport("imm32.dll", EntryPoint = "ImmGetCompositionStringW")]
    internal static partial int ImmGetCompositionString(nint context, uint index, nint buffer, uint bufferLength);

    [LibraryImport("dwmapi.dll")]
    internal static partial int DwmGetWindowAttribute(nint window, uint attribute, out WindowsRect rect, uint size);
}
