/*

Copyright 1985, 1986, 1987, 1991, 1998  The Open Group

Permission to use, copy, modify, distribute, and sell this software and its
documentation for any purpose is hereby granted without fee, provided that
the above copyright notice appear in all copies and that both that
copyright notice and this permission notice appear in supporting
documentation.

The above copyright notice and this permission notice shall be included in
all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.  IN NO EVENT SHALL THE
OPEN GROUP BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN
AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN
CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.

Except as contained in this notice, the name of The Open Group shall not be
used in advertising or otherwise to promote the sale, use or other dealings
in this Software without prior written authorization from The Open Group.

*/

using System.Runtime.InteropServices;

namespace Monitaris.Desktop.Native.Linux;

public static unsafe class LibX11
{

    [DllImport("libX11")]
    public static extern nint XGetImage(nint display, nint drawable, int x, int y, int width, int height, long plane_mask, int format);

    [DllImport("libX11")]
    public static extern int XDefaultScreen(nint display);
    [DllImport("libX11")]
    public static extern nint XOpenDisplay(string display_name);
    [DllImport("libX11")]
    public static extern void XCloseDisplay(nint display);

    [DllImport("libX11")]
    public static extern nint XDefaultRootWindow(nint display);
    [DllImport("libX11")]
    public static extern nint XStringToKeysym(string key);
    [DllImport("libX11")]
    public static extern uint XKeysymToKeycode(nint display, nint keysym);

    [DllImport("libX11")]
    public static extern void XSync(nint display, bool discard);
    [DllImport("libX11")]
    public static extern void XDestroyImage(nint ximage);

    public struct XImage
    {
        public int width;
        public int height;                 /* size of image */
        public int xoffset;               /* number of pixels offset in X direction */
        public int format;                /* XYBitmap, XYPixmap, ZPixmap */
        //public char* data;                /* pointer to image data */
        public nint data;                /* pointer to image data */
        public int byte_order;            /* data byte order, LSBFirst, MSBFirst */
        public int bitmap_unit;           /* quant. of scanline 8, 16, 32 */
        public int bitmap_bit_order;      /* LSBFirst, MSBFirst */
        public int bitmap_pad;            /* 8, 16, 32 either XY or ZPixmap */
        public int depth;                 /* depth of image */
        public int bytes_per_line;        /* accelerator to next scanline */
        public int bits_per_pixel;        /* bits per pixel (ZPixmap) */
        public ulong red_mask;    /* bits in z arrangement */
        public ulong green_mask;
        public ulong blue_mask;
        public nint obdata;           /* hook for the object routines to hang on */
    }

}
