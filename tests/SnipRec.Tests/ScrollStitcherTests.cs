using System.Windows.Media.Imaging;
using SnipRec.Capture;

namespace SnipRec.Tests;

public class ScrollStitcherTests
{
    private const int Width = 127, Height = 96;
    private const int Stride = Width * 4;

    private static byte[] Frame(int offset, int top = 0, int bottom = 0, int scrollbar = 0)
    {
        var frame = new byte[Height * Stride];
        for (int y = 0; y < Height; y++)
        for (int x = 0; x < Width; x++)
        {
            int row = y < top || y >= Height - bottom ? y - Height : y + offset;
            uint bits = unchecked((uint)(row * 73856093 ^ x * 19349663));
            bits = unchecked((bits ^ (bits >> 16)) * 2654435761);
            int p = y * Stride + x * 4;
            frame[p] = (byte)bits;
            frame[p + 1] = (byte)(bits >> 8);
            frame[p + 2] = (byte)(bits >> 16);
            frame[p + 3] = 255;
            if (scrollbar != 0 && x >= Width - Width / 10)
                frame[p] = (byte)(scrollbar + y);
        }
        return frame;
    }

    private static byte[] Pixels(BitmapSource bitmap)
    {
        Assert.True(bitmap.IsFrozen);
        var pixels = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
        bitmap.CopyPixels(pixels, bitmap.PixelWidth * 4, 0);
        return pixels;
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(19, 11, true)]
    [InlineData(0, 25, true)]
    [InlineData(12, 0, true)]
    public void VaryingOffsetsProduceExactRowsAndOneCopyOfChrome(int top, int bottom, bool bar)
    {
        var engine = new ScrollStitcher(Width, Height);
        var frame = Frame(0, top, bottom, bar ? 1 : 0);
        Assert.Equal(StitchResult.Started, engine.AddFrame(frame));
        int end = (Height - bottom) * Stride;
        var expected = frame[..end].ToList();
        int offset = 0;
        foreach (int dy in new[] { 1, 9, 44, 5, 2, 31 })
        {
            offset += dy;
            frame = Frame(offset, top, bottom, bar ? offset + 1 : 0);
            Assert.Equal(StitchResult.Appended, engine.AddFrame(frame));
            expected.AddRange(frame[(end - dy * Stride)..end]);
        }
        expected.AddRange(frame[end..]);
        Assert.Equal(top, engine.FixedTop);
        Assert.Equal(bottom, engine.FixedBottom);
        Assert.Equal(Height + offset, engine.Height);
        var image = engine.BuildFinalBitmap();
        Assert.Equal(Width, image.PixelWidth);
        Assert.Equal(Height + offset, image.PixelHeight);
        Assert.Equal(expected.ToArray(), Pixels(image));

        var preview = engine.BuildPreviewBitmap(37, 42);
        Assert.InRange(preview.PixelWidth, 1, 37);
        Assert.InRange(preview.PixelHeight, 1, 42);
        var tiny = Pixels(preview);
        for (int y = 0; y < preview.PixelHeight; y++)
        for (int x = 0; x < preview.PixelWidth; x++)
        {
            int source = (y * engine.Height / preview.PixelHeight * Width + x * Width / preview.PixelWidth) * 4;
            Assert.True(expected.GetRange(source, 4).SequenceEqual(tiny.AsSpan((y * preview.PixelWidth + x) * 4, 4).ToArray()));
        }
    }

    [Fact]
    public void DuplicateAndScrollbarOnlyFramesDoNotAdvanceReference()
    {
        var engine = new ScrollStitcher(Width, Height);
        var first = Frame(0, scrollbar: 1);
        engine.AddFrame(first);
        for (int i = 1; i <= 6; i++)
            Assert.Equal(StitchResult.Unchanged, engine.AddFrame(Frame(0, scrollbar: i)));
        Assert.Equal(first, Pixels(engine.BuildFinalBitmap()));
        Assert.Equal(StitchResult.Appended, engine.AddFrame(Frame(12, scrollbar: 7)));
        Assert.Equal(Height + 12, engine.Height);
    }

    [Fact]
    public void UnrelatedAndReverseFramesCanRecoverAtLastAcceptedPosition()
    {
        var engine = new ScrollStitcher(Width, Height);
        engine.AddFrame(Frame(0));
        engine.AddFrame(Frame(30));
        Assert.Equal(StitchResult.NoMatch, engine.AddFrame(Frame(9)));
        Assert.Equal(StitchResult.NoMatch, engine.AddFrame(Frame(999)));
        Assert.Equal(StitchResult.Appended, engine.AddFrame(Frame(37)));
        Assert.Equal(Height + 37, engine.Height);
    }

    [Fact]
    public void SmallColorChangesStillMatchButStationaryRepaintsDoNotGrow()
    {
        var engine = new ScrollStitcher(Width, Height);
        engine.AddFrame(Frame(0));
        var scrolled = Frame(21);
        for (int i = 0; i < scrolled.Length; i += 4) scrolled[i] ^= 1;
        Assert.Equal(StitchResult.Appended, engine.AddFrame(scrolled));
        Assert.Equal(Height + 21, engine.Height);

        var solid = new byte[Stride * Height];
        var blank = new ScrollStitcher(Width, Height);
        blank.AddFrame(solid);
        Array.Fill(solid, (byte)2);
        Assert.Equal(StitchResult.NoMatch, blank.AddFrame(solid));
        Assert.Equal(Height, blank.Height);
    }

    [Fact]
    public void CapKeepsEarliestNewRowsAndLatestFooter()
    {
        var engine = new ScrollStitcher(Width, Height, Height + 5);
        var first = Frame(0, 8, 7, 1);
        var next = Frame(17, 8, 7, 2);
        engine.AddFrame(first);
        Assert.Equal(StitchResult.Full, engine.AddFrame(next));
        Assert.Equal(StitchResult.Full, engine.AddFrame(Frame(30)));
        Assert.True(engine.AtLimit);
        int end = Height - 7;
        var expected = first[..(end * Stride)].Concat(next[((end - 17) * Stride)..((end - 12) * Stride)])
            .Concat(next[(end * Stride)..]).ToArray();
        Assert.Equal(expected, Pixels(engine.BuildFinalBitmap()));
    }
}
