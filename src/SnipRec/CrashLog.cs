using System.Diagnostics;
using System.IO;
using System.Text;

namespace SnipRec;

internal static class CrashLog
{
    private const int MaxBytes = 200 * 1024;
    private static readonly object Gate = new();

    internal static void Write(string source, Exception? exception)
    {
        try
        {
            // Exception messages, paths, arguments and clipboard data may contain private information.
            var frame = exception is null ? null : new StackTrace(exception, false).GetFrames()
                .Select(f => f.GetMethod()).FirstOrDefault(m => m?.DeclaringType?.Assembly == typeof(App).Assembly);
            string line = $"{DateTimeOffset.UtcNow:O} {source} {exception?.GetType().Name} " +
                $"0x{exception?.HResult:X8} {frame?.DeclaringType?.Name}.{frame?.Name}{Environment.NewLine}";
            var bytes = Encoding.UTF8.GetBytes(line);
            lock (Gate)
            {
                var directory = Directory.CreateDirectory(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SnipRec"));
                using var file = new FileStream(Path.Combine(directory.FullName, "crash.log"),
                    FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
                if (file.Length + bytes.Length > MaxBytes) file.SetLength(0);
                file.Seek(0, SeekOrigin.End);
                file.Write(bytes);
            }
        }
        catch (Exception) { /* Diagnostics must never mask the original fault. */ }
    }
}
