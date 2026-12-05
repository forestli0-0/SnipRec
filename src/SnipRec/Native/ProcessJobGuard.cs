using System.ComponentModel;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SnipRec.Native;

internal sealed class ProcessJobGuard : IDisposable
{
    private readonly SafeFileHandle _job;
    private static readonly Lazy<ProcessJobGuard> LifetimeJob = new(() => new());
    internal static ProcessJobGuard Shared => LifetimeJob.Value;

    internal ProcessJobGuard()
    {
        _job = CreateJobObjectW(0, null);
        if (_job.IsInvalid) throw new Win32Exception();
        var limits = new ExtendedLimits { Basic = new BasicLimits { LimitFlags = 0x2000 } };
        if (!SetInformationJobObject(_job, 9, in limits, Marshal.SizeOf<ExtendedLimits>()))
        {
            var error = new Win32Exception();
            _job.Dispose();
            throw error;
        }
    }

    internal void Attach(Process process)
    {
        if (!AssignProcessToJobObject(_job, process.SafeHandle)) throw new Win32Exception();
    }

    // The job and handle list attributes take effect atomically inside CreateProcessW.
    // Only this child's pipe ends are inherited, even during parallel encoder probes.
    internal unsafe Process Start(string executable, IEnumerable<string> arguments,
        AnonymousPipeServerStream input, AnonymousPipeServerStream output, AnonymousPipeServerStream error)
    {
        var command = new StringBuilder();
        foreach (string argument in arguments.Prepend(executable))
        {
            if (argument.Contains('\0')) throw new ArgumentException("Invalid process argument.");
            if (command.Length > 0) command.Append(' ');
            AppendQuoted(command, argument);
        }

        nuint bytes = 0;
        InitializeProcThreadAttributeList(0, 2, 0, ref bytes);
        var list = Marshal.AllocHGlobal(checked((nint)bytes));
        bool initialized = false, referenced = false;
        try
        {
            if (!InitializeProcThreadAttributeList(list, 2, 0, ref bytes)) throw new Win32Exception();
            initialized = true;
            _job.DangerousAddRef(ref referenced);
            nint job = _job.DangerousGetHandle();
            nint* pipes = stackalloc nint[] { input.ClientSafePipeHandle.DangerousGetHandle(),
                output.ClientSafePipeHandle.DangerousGetHandle(), error.ClientSafePipeHandle.DangerousGetHandle() };
            if (!UpdateProcThreadAttribute(list, 0, 0x2000D, &job, (nuint)sizeof(nint), 0, 0) ||
                !UpdateProcThreadAttribute(list, 0, 0x20002, pipes, (nuint)(3 * sizeof(nint)), 0, 0))
                throw new Win32Exception();

            var startup = new StartupInfoEx { Size = sizeof(StartupInfoEx), Flags = 0x100,
                Input = pipes[0], Output = pipes[1], Error = pipes[2], Attributes = list };
            const uint extendedStartupInfo = 0x80000, noWindow = 0x08000000, suspended = 4;
            if (!CreateProcessW(executable, command, 0, 0, true, extendedStartupInfo | noWindow | suspended,
                0, null, ref startup, out var child)) throw new Win32Exception();
            try
            {
                // Acquire the managed process handle before even a short-lived probe can exit.
                var process = Process.GetProcessById(child.ProcessId);
                try
                {
                    _ = process.SafeHandle;
                    if (ResumeThread(child.Thread) == uint.MaxValue) throw new Win32Exception();
                    return process;
                }
                catch { process.Dispose(); throw; }
            }
            catch { TerminateProcess(child.Process, 1); throw; }
            finally { CloseHandle(child.Thread); CloseHandle(child.Process); }
        }
        finally
        {
            if (initialized) DeleteProcThreadAttributeList(list);
            if (referenced) _job.DangerousRelease();
            Marshal.FreeHGlobal(list);
            GC.KeepAlive(input);
            GC.KeepAlive(output);
            GC.KeepAlive(error);
        }
    }

    // Windows argv quoting doubles backslashes before a quote or the closing delimiter.
    private static void AppendQuoted(StringBuilder command, string value)
    {
        command.Append('"');
        int slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\') { slashes++; continue; }
            command.Append('\\', c == '"' ? 2 * slashes + 1 : slashes).Append(c);
            slashes = 0;
        }
        command.Append('\\', 2 * slashes).Append('"');
    }

    public void Dispose() => _job.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct BasicLimits
    {
        internal long ProcessTime, JobTime;
        internal uint LimitFlags;
        internal nuint MinWorkingSet, MaxWorkingSet;
        internal uint ActiveProcesses;
        internal nuint Affinity;
        internal uint Priority, Scheduling;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ExtendedLimits
    {
        internal BasicLimits Basic;
        internal ulong ReadOps, WriteOps, OtherOps, ReadBytes, WriteBytes, OtherBytes;
        internal nuint ProcessMemory, JobMemory, PeakProcessMemory, PeakJobMemory;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        internal int Size;
        internal nint Reserved, Desktop, Title;
        internal uint X, Y, Width, Height, XChars, YChars, Fill, Flags;
        internal ushort ShowWindow, ReservedSize;
        internal nint ReservedData, Input, Output, Error, Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        internal nint Process, Thread;
        internal int ProcessId, ThreadId;
    }

    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool SetInformationJobObject(SafeFileHandle job, int infoClass, in ExtendedLimits info, int size);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
    [DllImport("kernel32", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(nint list, int count, uint flags, ref nuint bytes);
    [DllImport("kernel32", SetLastError = true)]
    private static extern unsafe bool UpdateProcThreadAttribute(nint list, uint flags, nuint attribute, void* value, nuint bytes, nint previous, nint returned);
    [DllImport("kernel32")]
    private static extern void DeleteProcThreadAttributeList(nint list);
    [DllImport("kernel32", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    private static extern bool CreateProcessW(string executable, StringBuilder command, nint processAttributes,
        nint threadAttributes, bool inheritHandles, uint flags, nint environment, string? directory,
        ref StartupInfoEx startup, out ProcessInfo process);
    [DllImport("kernel32", SetLastError = true)]
    private static extern uint ResumeThread(nint thread);
    [DllImport("kernel32")]
    private static extern bool TerminateProcess(nint process, uint code);
    [DllImport("kernel32")]
    private static extern bool CloseHandle(nint handle);
}
