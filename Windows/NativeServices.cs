#if NATIVE_PREVIEW
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

static class NativeServices
{
    [DllImport("NativeServices",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int RenderSheet(string sheet,string xml,out IntPtr output);
    [DllImport("NativeServices",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int ExecuteTask(string name,SafeWaitHandle cancel,out int result);

    public static string Render(string sheet,string xml)
    {
        var hr=RenderSheet(sheet,xml,out var output);
        try
        {
            if(hr<0 || output==IntPtr.Zero) throw new InvalidDataException($"Windows XML transform failed (0x{hr:X8}).");
            return Marshal.PtrToStringBSTR(output);
        }
        finally { Marshal.FreeBSTR(output); }
    }
    public static int Run(string name,CancellationToken stop)
    {
        int hr=ExecuteTask(name,stop.WaitHandle.SafeWaitHandle,out int result);
        stop.ThrowIfCancellationRequested();
        if(hr<0) throw new IOException($"Windows Task Scheduler failed (0x{hr:X8}).");
        return result;
    }
}
#endif
