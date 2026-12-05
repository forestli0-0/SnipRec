using SnipRec.Localization;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Text;
using SnipRec.Native;

namespace SnipRec.Recording;

// Probe failures can be cached across language changes. Resolve their text when shown.
internal sealed class RecordingException(Func<string> describe) : IOException
{
    public override string Message => describe();
}

internal sealed class FfmpegProcess : IDisposable
{
    private readonly Process _process;
    private readonly StreamWriter _input;
    private readonly StreamReader _output, _error;
    private string _diagnostic = "";
    public string Output { get; private set; } = "";
    public string Diagnostic => _diagnostic;
    private readonly TaskCompletionSource _firstFrame = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public Task FirstFrame => _firstFrame.Task;
    public Task Completion { get; }

    public FfmpegProcess(string executable, IEnumerable<string> arguments, bool readOutput = false, bool progress = false)
    {
        AnonymousPipeServerStream? input = null, output = null, error = null;
        try
        {
            input = new(PipeDirection.Out, HandleInheritability.Inheritable);
            output = new(PipeDirection.In, HandleInheritability.Inheritable);
            error = new(PipeDirection.In, HandleInheritability.Inheritable);
            _input = new StreamWriter(input, new UTF8Encoding(false));
            _output = new StreamReader(output);
            _error = new StreamReader(error);
            _process = ProcessJobGuard.Shared.Start(executable, arguments, input, output, error);
            input.DisposeLocalCopyOfClientHandle();
            output.DisposeLocalCopyOfClientHandle();
            error.DisposeLocalCopyOfClientHandle();
        }
        catch
        {
            input?.Dispose();
            output?.Dispose();
            error?.Dispose();
            throw;
        }
        Completion = Task.WhenAll(MonitorAsync(), ReadOutputAsync(readOutput, progress));
    }

    private async Task ReadOutputAsync(bool readOutput, bool progress)
    {
        if (readOutput)
            Output = await _output.ReadToEndAsync().ConfigureAwait(false);
        else if (progress)
        {
            while (await _output.ReadLineAsync().ConfigureAwait(false) is string line)
                if (line.StartsWith("frame=", StringComparison.Ordinal) && int.TryParse(line.AsSpan(6), out int frames) && frames > 0)
                    _firstFrame.TrySetResult();
        }
        else await _output.BaseStream.CopyToAsync(Stream.Null).ConfigureAwait(false);
    }

    private async Task MonitorAsync()
    {
        // Count characters rather than lines: FFmpeg progress can be one long line.
        var tail = new char[8192];
        var chunk = new char[1024];
        int cursor = 0, count = 0, read;
        while ((read = await _error.ReadAsync(chunk.AsMemory()).ConfigureAwait(false)) > 0)
        {
            foreach (var c in chunk.AsSpan(0, read))
            {
                tail[cursor] = c;
                cursor = (cursor + 1) % tail.Length;
            }
            count = Math.Min(count + read, tail.Length);
        }
        await _process.WaitForExitAsync().ConfigureAwait(false);
        _diagnostic = count < tail.Length ? new string(tail, 0, count)
            : new string(tail, cursor, count - cursor) + new string(tail, 0, cursor);
    }

    public void CheckSuccess()
    {
        int code = _process.ExitCode;
        if (code != 0)
        {
            string diagnostic = _diagnostic.Trim();
            throw new RecordingException(() => $"{L10n.FfmpegExit(code)} {diagnostic}");
        }
    }

    public async Task StopAsync(CancellationToken token)
    {
        if (!_process.HasExited)
        {
            try
            {
                await _input.WriteAsync("q\n").ConfigureAwait(false);
                await _input.FlushAsync().ConfigureAwait(false);
            }
            catch (IOException) { /* Already closing its input. Read the exit diagnostic below. */ }
        }
        try { await Completion.WaitAsync(TimeSpan.FromSeconds(8), token).ConfigureAwait(false); }
        catch (TimeoutException)
        {
            Kill();
            await Completion.ConfigureAwait(false);
            throw new IOException($"{L10n.StopTimeout} {_diagnostic.Trim()}");
        }
        CheckSuccess();
    }

    private void Kill()
    {
        if (_process.HasExited) return;
        try { _process.Kill(entireProcessTree: true); }
        catch (InvalidOperationException) when (_process.HasExited) { }
    }

    public void Dispose()
    {
        try { Kill(); Completion.GetAwaiter().GetResult(); }
        finally
        {
            _input.Dispose();
            _output.Dispose();
            _error.Dispose();
            _process.Dispose();
        }
    }
}
