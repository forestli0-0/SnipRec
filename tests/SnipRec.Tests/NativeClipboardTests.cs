using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using SnipRec.Native;
using Xunit;

namespace SnipRec.Tests;

public sealed class NativeClipboardTests
{
    [Fact]
    public void BuildDibBytesProducesValidBottomUp32BppHeaderAndFlippedRows()
    {
        // 2x2 image: top row red (B=0,G=0,R=255,A=255), bottom row blue (B=255,G=0,R=0,A=255)
        byte[] pixels =
        [
            0, 0, 255, 255,   0, 0, 255, 255,
            255, 0, 0, 255,   255, 0, 0, 255
        ];
        var bmp = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, pixels, 8);
        bmp.Freeze();

        byte[] dib = NativeClipboard.BuildDibBytes(bmp);

        Assert.Equal(40 + 16, dib.Length);
        Assert.Equal(40, BitConverter.ToInt32(dib, 0));   // biSize
        Assert.Equal(2, BitConverter.ToInt32(dib, 4));    // biWidth
        Assert.Equal(2, BitConverter.ToInt32(dib, 8));    // biHeight (positive = bottom-up)
        Assert.Equal(32, BitConverter.ToUInt16(dib, 14)); // biBitCount
        // First row in bottom-up DIB must be the bottom row (blue)
        Assert.Equal((byte)255, dib[40]);
        Assert.Equal((byte)0, dib[42]);
        // Second row in bottom-up DIB must be the top row (red)
        Assert.Equal((byte)0, dib[48]);
        Assert.Equal((byte)255, dib[50]);
    }

    [Fact]
    public void BuildDropFilesBytesProducesWideNullTerminatedDropFiles()
    {
        const string path = @"C:\Temp\demo.mp4";
        byte[] bytes = NativeClipboard.BuildDropFilesBytes(path);

        Assert.Equal(20, BitConverter.ToInt32(bytes, 0));  // pFiles offset
        Assert.Equal(1, BitConverter.ToInt32(bytes, 16));  // fWide = 1
        string decoded = Encoding.Unicode.GetString(bytes, 20, bytes.Length - 20);
        Assert.Equal(path + "\0\0", decoded);
    }
}
