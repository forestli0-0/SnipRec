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
    private RegionGrabber? _grabber;
    private nint Bits => _grabber!.Bits;
    private WriteableBitmap? _background;
    private PhysicalRect _desktop;
    private int Stride => _desktop.Width * 4;
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(10) };

    internal ScreenSnapshotBuffer() => _idle.Tick += (_, _) => Dispose();

    internal BitmapSource Capture(PhysicalRect desktop)
    {
        if (desktop.IsEmpty) throw new ArgumentOutOfRangeException(nameof(desktop));
        _idle.Stop();
        try
        {
            if (_grabber?.Rect != desktop)
            {
                Dispose();
                _grabber = new RegionGrabber(desktop);
            }
            _desktop = desktop;
            _grabber.Grab();
            _background ??= new WriteableBitmap(desktop.Width, desktop.Height, 96, 96, PixelFormats.Bgr32, null);
            _background.WritePixels(new Int32Rect(0, 0, desktop.Width, desktop.Height), Bits,
                checked(desktop.Height * Stride), Stride);
            return _background;
        }
        catch { Dispose(); throw; }
    }

    private uint* Address(int x, int y) => (uint*)Bits + (y - _desktop.Y) * _desktop.Width + x - _desktop.X;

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
        _grabber?.Dispose();
        _grabber = null;
        _desktop = default;
        _background = null;
    }
}
