using System.Diagnostics;
using System.IO.Pipes;
using SnipRec.Native;
using SnipRec.Recording;

namespace SnipRec.Tests;

public class ProcessJobGuardTests
{
    private static string Cmd => Path.Combine(Environment.SystemDirectory, "cmd.exe");

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ClosingLastJobHandleTerminatesChild(bool assignDuringCreation)
    {
        using var guard = new ProcessJobGuard();
        using var input = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
        using var output = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var error = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
        using var child = assignDuringCreation
            ? guard.Start(Cmd, ["/d", "/q"], input, output, error)
            : Process.Start(new ProcessStartInfo(Cmd, "/d /q") { UseShellExecute = false,
                CreateNoWindow = true, RedirectStandardInput = true })!;
        try
        {
            if (!assignDuringCreation) guard.Attach(child);
            Assert.False(child.HasExited);
            guard.Dispose();
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { if (!child.HasExited) child.Kill(); }
    }

    [Fact]
    public async Task ManagedWrapperReadsRedirectedProbeOutput()
    {
        using var probe = new FfmpegProcess(Path.Combine(Environment.SystemDirectory, "where.exe"),
            ["/?"], readOutput: true);
        await probe.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        probe.CheckSuccess();
        Assert.False(string.IsNullOrWhiteSpace(probe.Output));
    }
}
