using System.Diagnostics;
using System.Runtime.InteropServices;

namespace SnipRec.Native;

internal sealed record DxgiOutput(int Adapter, int Index, PhysicalRect Bounds);

internal static class DxgiMonitorMapper
{
    private const int NotFound = unchecked((int)0x887A0002);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct OutputDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        public int Left, Top, Right, Bottom, Attached, Rotation;
        public nint Monitor;
    }

    [DllImport("dxgi.dll", ExactSpelling = true)]
    private static extern int CreateDXGIFactory1(in Guid iid, out nint factory);

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Enumerate(nint self, uint index, out nint item);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate int Describe(nint self, out OutputDesc desc);

    private static T Method<T>(nint obj, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(obj), slot * IntPtr.Size));

    public static List<DxgiOutput> GetOutputs()
    {
        var result = new List<DxgiOutput>();
        var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
        Marshal.ThrowExceptionForHR(CreateDXGIFactory1(iid, out var factory));
        try
        {
            var adapters = Method<Enumerate>(factory, 12); // IDXGIFactory1::EnumAdapters1
            for (uint a = 0; ; a++)
            {
                int hr = adapters(factory, a, out var adapter);
                if (hr == NotFound) break;
                Marshal.ThrowExceptionForHR(hr);
                try
                {
                    var outputs = Method<Enumerate>(adapter, 7); // IDXGIAdapter::EnumOutputs
                    for (uint i = 0; ; i++)
                    {
                        hr = outputs(adapter, i, out var output);
                        if (hr == NotFound) break;
                        Marshal.ThrowExceptionForHR(hr);
                        try
                        {
                            Marshal.ThrowExceptionForHR(Method<Describe>(output, 7)(output, out var d));
                            if (d.Attached != 0)
                                result.Add(new((int)a, (int)i, new(d.Left, d.Top, d.Right - d.Left, d.Bottom - d.Top)));
                        }
                        finally { Marshal.Release(output); }
                    }
                }
                finally { Marshal.Release(adapter); }
            }
        }
        finally { Marshal.Release(factory); }
        return result;
    }

    public static DxgiOutput? Find(PhysicalRect rect)
    {
        try
        {
            var matches = GetOutputs().Where(o => !rect.IsEmpty && rect.ClampTo(o.Bounds) == rect).Take(2).ToArray();
            return matches.Length == 1 ? matches[0] : null;
        }
        catch (Exception ex) when (ex is ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            Trace.WriteLine(ex.Message);
            return null;
        }
    }
}
