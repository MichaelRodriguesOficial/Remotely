using System.Runtime.InteropServices;

namespace Monitaris.Desktop.Native.Linux;

public class LibXtst
{
    [DllImport("libXtst")]
    public static extern void XTestFakeKeyEvent(nint display, uint keycode, bool is_press, ulong delay);
    [DllImport("libXtst")]
    public static extern void XTestFakeButtonEvent(nint display, uint button, bool is_press, ulong delay);
    [DllImport("libXtst")]
    public static extern void XTestFakeMotionEvent(nint display, int screen_number, int x, int y, ulong delay);
}
