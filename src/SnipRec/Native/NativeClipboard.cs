using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SnipRec.Native;

internal static class NativeClipboard
{
    private const uint CfDib = 8;
    private const uint CfHDrop = 15;
    private const uint GmemMoveable = 0x0002;
    private static readonly int[] RetryDelaysMs = [20, 40, 60, 100, 150, 200, 250, 300, 400];
    private static readonly uint CfPng = RegisterClipboardFormatW("PNG");

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(nint hWndNewOwner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern nint SetClipboardData(uint uFormat, nint hMem);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterClipboardFormatW(string lpszFormat);

    [DllImport("user32.dll")]
    private static extern nint GetOpenClipboardWindow();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalAlloc(uint uFlags, nuint dwBytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalLock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(nint hMem);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern nint GlobalFree(nint hMem);

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public uint BiSize;
        public int BiWidth;
        public int BiHeight;
        public ushort BiPlanes;
        public ushort BiBitCount;
        public uint BiCompression;
        public uint BiSizeImage;
        public int BiXPelsPerMeter;
        public int BiYPelsPerMeter;
        public uint BiClrUsed;
        public uint BiClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DropFiles
    {
        public uint PFiles;
        public int PtX;
        public int PtY;
        public int FNc;
        public int FWide;
    }

    internal static async Task<(bool Ok, string? Blocker)> SetImageAsync(BitmapSource image, nint ownerHwnd)
    {
        byte[] dib = BuildDibBytes(image);
        byte[]? png = CfPng != 0 ? BuildPngBytes(image) : null;
        return await WriteWithRetryAsync(ownerHwnd, () =>
        {
            SetBytes(CfDib, dib);
            if (png is not null) SetBytes(CfPng, png);
        }).ConfigureAwait(false);
    }

    internal static async Task<(bool Ok, string? Blocker)> SetFileDropAsync(string path, nint ownerHwnd)
    {
        byte[] hdrop = BuildDropFilesBytes(path);
        return await WriteWithRetryAsync(ownerHwnd, () => SetBytes(CfHDrop, hdrop)).ConfigureAwait(false);
    }

    private static async Task<(bool Ok, string? Blocker)> WriteWithRetryAsync(nint ownerHwnd, Action write)
    {
        string? blocker = null;
        for (int attempt = 0; ; attempt++)
        {
            if (OpenClipboard(ownerHwnd))
            {
                try
                {
                    if (!EmptyClipboard())
                        throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
                    write();
                    return (true, null);
                }
                finally
                {
                    CloseClipboard();
                }
            }

            blocker = DescribeLockHolder();
            if (attempt >= RetryDelaysMs.Length)
                return (false, blocker);

            await Task.Delay(RetryDelaysMs[attempt]).ConfigureAwait(false);
        }
    }

    private static void SetBytes(uint format, byte[] data)
    {
        nint hGlobal = GlobalAlloc(GmemMoveable, (nuint)data.Length);
        if (hGlobal == 0) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        nint ptr = GlobalLock(hGlobal);
        if (ptr == 0)
        {
            GlobalFree(hGlobal);
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
        try { Marshal.Copy(data, 0, ptr, data.Length); }
        finally { GlobalUnlock(hGlobal); }

        if (SetClipboardData(format, hGlobal) == 0)
        {
            GlobalFree(hGlobal);
            throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        }
    }

    internal static byte[] BuildDibBytes(BitmapSource source)
    {
        BitmapSource bgra = source.Format == PixelFormats.Bgra32
            ? source
            : new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        int width = bgra.PixelWidth;
        int height = bgra.PixelHeight;
        int stride = checked(width * 4);
        int imageBytes = checked(stride * height);
        byte[] pixels = new byte[imageBytes];
        bgra.CopyPixels(pixels, stride, 0);

        int headerSize = Marshal.SizeOf<BitmapInfoHeader>();
        byte[] result = new byte[checked(headerSize + imageBytes)];
        var header = new BitmapInfoHeader
        {
            BiSize = (uint)headerSize,
            BiWidth = width,
            BiHeight = height, // Positive = bottom-up DIB for maximum compatibility.
            BiPlanes = 1,
            BiBitCount = 32,
            BiCompression = 0, // BI_RGB
            BiSizeImage = (uint)imageBytes
        };

        nint headerPtr = Marshal.AllocHGlobal(headerSize);
        try
        {
            Marshal.StructureToPtr(header, headerPtr, false);
            Marshal.Copy(headerPtr, result, 0, headerSize);
        }
        finally { Marshal.FreeHGlobal(headerPtr); }

        // Flip rows to bottom-up for standard CF_DIB consumers (WeChat, Paint, Office, etc.).
        for (int y = 0; y < height; y++)
        {
            int srcOffset = y * stride;
            int dstOffset = headerSize + (height - 1 - y) * stride;
            Buffer.BlockCopy(pixels, srcOffset, result, dstOffset, stride);
        }
        return result;
    }

    private static byte[] BuildPngBytes(BitmapSource source)
    {
        using var stream = new MemoryStream();
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        encoder.Save(stream);
        return stream.ToArray();
    }

    internal static byte[] BuildDropFilesBytes(string path)
    {
        byte[] pathBytes = Encoding.Unicode.GetBytes(path + "\0\0");
        int headerSize = Marshal.SizeOf<DropFiles>();
        byte[] result = new byte[checked(headerSize + pathBytes.Length)];
        var drop = new DropFiles { PFiles = (uint)headerSize, FWide = 1 };
        nint headerPtr = Marshal.AllocHGlobal(headerSize);
        try
        {
            Marshal.StructureToPtr(drop, headerPtr, false);
            Marshal.Copy(headerPtr, result, 0, headerSize);
        }
        finally { Marshal.FreeHGlobal(headerPtr); }

        Buffer.BlockCopy(pathBytes, 0, result, headerSize, pathBytes.Length);
        return result;
    }

    private static string? DescribeLockHolder()
    {
        nint hwnd = GetOpenClipboardWindow();
        if (hwnd == 0) return null;
        Win32Api.GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == 0) return null;
        try { return Process.GetProcessById((int)pid).ProcessName; }
        catch { return $"PID {pid}"; }
    }
}
