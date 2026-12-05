using System.ComponentModel;
using System.Runtime.InteropServices;
using SnipRec.Native;

namespace SnipRec.Capture;

internal sealed unsafe class RegionGrabber : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapHeader
    {
        public uint Size;
        public int Width, Height;
        public ushort Planes, BitCount;
        public uint Compression, ImageSize;
        public int XPels, YPels;
        public uint Colors, Important;
    }

    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint obj);
    [DllImport("gdi32.dll")] private static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern nint CreateDIBSection(nint dc, in BitmapHeader info, uint usage, out nint bits, nint section, uint offset);
    [DllImport("gdi32.dll", SetLastError = true)] private static extern bool BitBlt(nint dest, int x, int y, int w, int h, nint src, int sx, int sy, uint op);
    [DllImport("gdi32.dll")] private static extern bool GdiFlush();

    private nint _dc, _dib, _original, _bits;

    private nint _screen;
    internal PhysicalRect Rect { get; }
    internal nint Bits => _bits;

    internal RegionGrabber(PhysicalRect rect)
    {
        if (rect.IsEmpty) throw new ArgumentOutOfRangeException(nameof(rect));
        Rect = rect;
        try
        {
            _screen = GetDC(0);
            if (_screen == 0) throw new Win32Exception();
            _dc = CreateCompatibleDC(_screen);
            if (_dc == 0) throw new Win32Exception();
            var header = new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = rect.Width,
                Height = -rect.Height, Planes = 1, BitCount = 32 };
            _dib = CreateDIBSection(_screen, in header, 0, out _bits, 0, 0);
            if (_dib == 0) throw new Win32Exception();
            _original = SelectObject(_dc, _dib);
            if (_original == 0 || _original == -1) throw new Win32Exception();
        }
        catch { Dispose(); throw; }
    }

    // Valid until the next grab or disposal on the owning thread.
    internal ReadOnlySpan<byte> Grab()
    {
        ObjectDisposedException.ThrowIf(_dc == 0, this);
        if (!BitBlt(_dc, 0, 0, Rect.Width, Rect.Height, _screen, Rect.X, Rect.Y, 0x00CC0020))
            throw new Win32Exception();
        if (!GdiFlush()) throw new Win32Exception();
        return new ReadOnlySpan<byte>((void*)_bits, checked(Rect.Width * Rect.Height * 4));
    }

    public void Dispose()
    {
        if (_original != 0 && _original != -1) SelectObject(_dc, _original);
        if (_dib != 0) DeleteObject(_dib);
        if (_dc != 0) DeleteDC(_dc);
        if (_screen != 0) ReleaseDC(0, _screen);
        _screen = _dc = _original = _dib = _bits = 0;
    }
}
