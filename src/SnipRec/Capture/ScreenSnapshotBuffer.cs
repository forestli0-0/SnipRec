using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using SnipRec.Native;
using Color = System.Windows.Media.Color;

namespace SnipRec.Capture;

// Owned by the overlay's STA. The dispatcher timer cannot race a pixel read.
internal sealed unsafe class ScreenSnapshotBuffer : IDisposable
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
    private WriteableBitmap? _background;
    private PhysicalRect _desktop;
    private int Stride => _desktop.Width * 4;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(10) };

    internal ScreenSnapshotBuffer() => _idle.Tick += (_, _) => Dispose();

    internal BitmapSource Capture(PhysicalRect desktop)
    {
        if (desktop.IsEmpty) throw new ArgumentOutOfRangeException(nameof(desktop));
        _idle.Stop();
        var screen = GetDC(0);
        try
        {
            if (screen == 0) throw new Win32Exception();
            if (_dib == 0 || desktop.Width != _desktop.Width || desktop.Height != _desktop.Height)
            {
                Dispose();
                _dc = CreateCompatibleDC(screen);
                if (_dc == 0) throw new Win32Exception();
                var header = new BitmapHeader { Size = (uint)sizeof(BitmapHeader), Width = desktop.Width,
                    Height = -desktop.Height, Planes = 1, BitCount = 32 };
                _dib = CreateDIBSection(screen, in header, 0, out _bits, 0, 0);
                if (_dib == 0) throw new Win32Exception();
                _original = SelectObject(_dc, _dib);
                if (_original == 0) throw new Win32Exception();
            }
            _desktop = desktop;
            if (!BitBlt(_dc, 0, 0, desktop.Width, desktop.Height, screen, desktop.X, desktop.Y, 0x00CC0020))
                throw new Win32Exception();
            GdiFlush();
            _background ??= new WriteableBitmap(desktop.Width, desktop.Height, 96, 96, PixelFormats.Bgr32, null);
            _background.WritePixels(new Int32Rect(0, 0, desktop.Width, desktop.Height), _bits,
                checked(desktop.Height * Stride), Stride);
            return _background;
        }
        catch { Dispose(); throw; }
        finally { if (screen != 0) ReleaseDC(0, screen); }
    }

    private uint* Address(int x, int y) => (uint*)_bits + (y - _desktop.Y) * _desktop.Width + x - _desktop.X;

    internal Color GetPixel(int physicalX, int physicalY)
    {
        if (!_desktop.Contains(physicalX, physicalY)) throw new ArgumentOutOfRangeException();
        var rgb = *Address(physicalX, physicalY);
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    internal Color Average(PhysicalRect rect)
    {
        if (rect.IsEmpty || rect.ClampTo(_desktop) != rect) throw new ArgumentOutOfRangeException(nameof(rect));
        long red = 0, green = 0, blue = 0;
        for (int y = rect.Y; y < rect.Bottom; y++)
        {
            var row = Address(rect.X, y);
            for (int x = 0; x < rect.Width; x++)
            {
                uint rgb = row[x];
                red += (byte)(rgb >> 16); green += (byte)(rgb >> 8); blue += (byte)rgb;
            }
        }
        int count = rect.Width * rect.Height;
        return Color.FromRgb((byte)(red / count), (byte)(green / count), (byte)(blue / count));
    }

    internal BitmapSource CopyRegion(PhysicalRect rect)
    {
        if (rect.IsEmpty || rect.ClampTo(_desktop) != rect) throw new ArgumentOutOfRangeException(nameof(rect));
        var image = new WriteableBitmap(rect.Width, rect.Height, 96, 96, PixelFormats.Bgr32, null);
        image.WritePixels(new Int32Rect(0, 0, rect.Width, rect.Height), (nint)Address(rect.X, rect.Y),
            checked((rect.Height - 1) * Stride + rect.Width * 4), Stride);
        image.Freeze();
        return image;
    }

    internal void CopyMagnifierPatch(int centerX, int centerY, int patchSize, WriteableBitmap target)
    {
        if (_desktop.IsEmpty || patchSize <= 0 || target.PixelWidth != patchSize ||
            target.PixelHeight != patchSize || target.Format != PixelFormats.Bgr32) throw new ArgumentException();
        target.Lock();
        try
        {
            for (int y = 0; y < patchSize; y++)
            {
                int sy = Math.Clamp(centerY + y - patchSize / 2, _desktop.Y, _desktop.Bottom - 1);
                var row = (uint*)((byte*)target.BackBuffer + y * target.BackBufferStride);
                for (int x = 0; x < patchSize; x++)
                    row[x] = *Address(Math.Clamp(centerX + x - patchSize / 2, _desktop.X, _desktop.Right - 1), sy);
            }
            target.AddDirtyRect(new Int32Rect(0, 0, patchSize, patchSize));
        }
        finally { target.Unlock(); }
    }

    internal void EndSession() { _idle.Stop(); _idle.Start(); }

    public void Dispose()
    {
        _idle.Stop();
        if (_original != 0) SelectObject(_dc, _original);
        if (_dib != 0) DeleteObject(_dib);
        if (_dc != 0) DeleteDC(_dc);
        _dc = _original = _dib = _bits = 0;
        _desktop = default;
        _background = null;
    }
}
