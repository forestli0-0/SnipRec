using NAudio.Wave;

namespace SnipRec.Recording;

internal sealed class WasapiAudioRecorder : IDisposable
{
    private readonly WasapiLoopbackCapture _capture = new();
    private readonly WaveFileWriter _writer;
    private readonly TaskCompletionSource _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private long _bytes;

    // Construct on a worker thread so RecordingStopped never needs the WPF dispatcher.
    public WasapiAudioRecorder(string path)
    {
        try
        {
            _writer = new WaveFileWriter(path, _capture.WaveFormat);
            _capture.DataAvailable += WriteSamples;
            _capture.RecordingStopped += (_, e) =>
            {
                if (e.Exception != null) _stopped.TrySetException(e.Exception);
                else _stopped.TrySetResult();
            };
            _capture.StartRecording();
        }
        catch
        {
            _writer?.Dispose();
            _capture.Dispose();
            throw;
        }
    }

    private void WriteSamples(object? sender, WaveInEventArgs e)
    {
        _writer.Write(e.Buffer, 0, e.BytesRecorded);
        _bytes += e.BytesRecorded;
    }

    public bool HasSamples => _bytes >= _writer.WaveFormat.BlockAlign;

    public void Dispose()
    {
        try
        {
            _capture.StopRecording();
            _stopped.Task.GetAwaiter().GetResult();
        }
        finally
        {
            _capture.Dispose();
            _writer.Dispose();
        }
    }
}
