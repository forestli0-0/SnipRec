using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipRec.Capture;

internal enum StitchResult { Started, Appended, Unchanged, NoMatch, Full }

internal sealed class ScrollStitcher
{
    private readonly int _width, _height, _stride, _limit, _columns;
    private readonly int[] _x;
    private sealed class Samples(int height, int columns)
    {
        internal readonly uint[] Pixels = new uint[height * columns];
        internal readonly uint[] Hash = new uint[height];
        internal readonly int[] Luma = new int[height];
    }

    private Samples _previous, _current;
    private readonly List<byte[]> _chunks = [];
    private byte[] _footer = [];
    internal int FixedTop { get; private set; }
    internal int FixedBottom { get; private set; }
    internal int Height { get; private set; }

    internal ScrollStitcher(int width, int height, int maxHeight = 30000)
    {
        if (width <= 0 || height <= 0 || height > maxHeight) throw new ArgumentOutOfRangeException();
        _width = width;
        _height = height;
        _stride = checked(width * 4);
        _limit = Math.Min(maxHeight, Array.MaxLength / _stride);
        if (_limit < height) throw new ArgumentOutOfRangeException(nameof(height));
        int usable = width - Math.Min(24, width / 10);
        _columns = Math.Min(32, usable);
        _x = Enumerable.Range(0, _columns).Select(i => (int)((2L * i + 1) * usable / (2 * _columns))).ToArray();
        _previous = new(height, _columns);
        _current = new(height, _columns);
    }

    internal bool AtLimit => Height == _limit;

    internal StitchResult AddFrame(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != _stride * _height) throw new ArgumentException("Unexpected frame size.", nameof(frame));
        if (AtLimit) return StitchResult.Full;
        Sample(System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(frame));
        if (Height == 0)
        {
            _chunks.Add(frame.ToArray());
            Height = _height;
            AcceptSamples();
            return StitchResult.Started;
        }
        if (_previous.Hash.AsSpan().SequenceEqual(_current.Hash))
        {
            if (FixedBottom > 0) frame[^_footer.Length..].CopyTo(_footer);
            return StitchResult.Unchanged;
        }

        int top = FixedTop, bottom = FixedBottom;
        if (_chunks.Count == 1)
        {
            int cap = _height * 3 / 10;
            while (top < cap && SameRow(top)) top++;
            while (bottom < cap && SameRow(_height - 1 - bottom)) bottom++;
        }
        int end = _height - bottom;
        int dy = Match(top, end);
        if (dy == 0) return StitchResult.NoMatch;
        FixedTop = top;
        FixedBottom = bottom;
        int take = Math.Min(dy, _limit - Height);
        _chunks.Add(frame.Slice((end - dy) * _stride, take * _stride).ToArray());
        if (_footer.Length != bottom * _stride) _footer = new byte[bottom * _stride];
        frame[(end * _stride)..].CopyTo(_footer);
        Height += take;
        AcceptSamples();
        return AtLimit ? StitchResult.Full : StitchResult.Appended;
    }

    private void AcceptSamples() => (_previous, _current) = (_current, _previous);
    private bool SameRow(int y) => _previous.Hash[y] == _current.Hash[y];

    private void Sample(ReadOnlySpan<uint> pixels)
    {
        for (int y = 0; y < _height; y++)
        {
            uint hash = 2166136261;
            int sum = 0;
            for (int i = 0; i < _columns; i++)
            {
                uint rgb = pixels[y * _width + _x[i]] & 0xFFFFFF;
                _current.Pixels[y * _columns + i] = rgb;
                hash = unchecked((hash ^ rgb) * 16777619);
                sum += (byte)rgb + 2 * (byte)(rgb >> 8) + (byte)(rgb >> 16);
            }
            _current.Hash[y] = hash;
            _current.Luma[y] = sum / (4 * _columns);
        }
    }

    private int Match(int top, int end)
    {
        int h = end - top;
        int minOverlap = Math.Clamp(h / 6, Math.Min(4, h), 48);
        Span<(int Offset, int Score)> best = stackalloc (int, int)[8];
        int count = 0;
        for (int dy = 1; dy <= h - minOverlap; dy++)
        {
            int overlap = h - dy, score = 0;
            for (int i = 0; i < 24; i++)
            {
                int y = top + (2 * i + 1) * overlap / 48;
                score += Math.Abs(_previous.Luma[y + dy] - _current.Luma[y]);
                if (_previous.Hash[y + dy] != _current.Hash[y]) score += 4;
            }
            int pos = count;
            while (pos > 0 && best[pos - 1].Score > score) pos--;
            if (pos == best.Length) continue;
            count = Math.Min(best.Length, count + 1);
            for (int j = count - 1; j > pos; j--) best[j] = best[j - 1];
            best[pos] = (dy, score);
        }

        double bestMad = double.PositiveInfinity;
        int offset = 0;
        for (int i = 0; i < count; i++)
        {
            int dy = best[i].Offset;
            if (bestMad == 0 && dy >= offset) continue;
            int rows = Math.Min(96, h - dy), difference = 0;
            bool moved = false, hasVerticalDetail = false;
            int stationaryDifference = 0;
            for (int r = 0; r < rows; r++)
            {
                int y = top + (2 * r + 1) * (h - dy) / (2 * rows);
                moved |= !SameRow(y);
                hasVerticalDetail |= _current.Hash[y] != _current.Hash[top];
                bool aligned = _previous.Hash[y + dy] == _current.Hash[y];
                // Exact alignment needs only evidence of movement. For approximate
                // matches compare with zero shift too, so a repaint cannot add rows.
                if (aligned && (stationaryDifference > 6 * rows * _columns * 3 || SameRow(y))) continue;
                for (int x = 0; x < _columns; x++)
                {
                    uint a = _previous.Pixels[(y + dy) * _columns + x], b = _current.Pixels[y * _columns + x];
                    if (!aligned) difference += Difference(a, b);
                    stationaryDifference += Difference(_previous.Pixels[y * _columns + x], b);
                }
            }
            double mad = (double)difference / (rows * _columns * 3);
            if (moved && hasVerticalDetail && (difference == 0 || difference < stationaryDifference)
                && mad <= 6 && (mad < bestMad || (mad == bestMad && dy < offset)))
                (offset, bestMad) = (dy, mad);
        }
        return offset;
    }

    private static int Difference(uint a, uint b) =>
        Math.Abs((byte)a - (byte)b) + Math.Abs((byte)(a >> 8) - (byte)(b >> 8))
        + Math.Abs((byte)(a >> 16) - (byte)(b >> 16));

    private IEnumerable<(byte[] Bytes, int Rows)> Strips()
    {
        if (Height == 0) throw new InvalidOperationException("No captured frame.");
        yield return (_chunks[0], _height - FixedBottom);
        for (int i = 1; i < _chunks.Count; i++) yield return (_chunks[i], _chunks[i].Length / _stride);
        if (FixedBottom > 0) yield return (_footer, FixedBottom);
    }

    internal BitmapSource BuildFinalBitmap()
    {
        var image = new WriteableBitmap(_width, Height, 96, 96, PixelFormats.Bgr32, null);
        int y = 0;
        foreach (var (bytes, rows) in Strips())
        {
            image.WritePixels(new Int32Rect(0, y, _width, rows), bytes, _stride, 0);
            y += rows;
        }
        image.Freeze();
        return image;
    }

    internal BitmapSource BuildPreviewBitmap(int maxPreviewWidth = 180, int maxPreviewHeight = 420)
    {
        if (maxPreviewWidth <= 0 || maxPreviewHeight <= 0) throw new ArgumentOutOfRangeException();
        double scale = Math.Min(1, Math.Min((double)maxPreviewWidth / _width, (double)maxPreviewHeight / Height));
        int w = Math.Max(1, (int)(_width * scale)), h = Math.Max(1, (int)(Height * scale));
        var pixels = new int[w * h];
        int start = 0, y = 0;
        foreach (var (bytes, rows) in Strips())
        {
            var src = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, int>(bytes);
            while (y < h)
            {
                int sy = (int)((long)y * Height / h) - start;
                if (sy >= rows) break;
                for (int x = 0; x < w; x++) pixels[y * w + x] = src[sy * _width + (int)((long)x * _width / w)];
                y++;
            }
            start += rows;
        }
        var image = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, pixels, w * 4);
        image.Freeze();
        return image;
    }
}
