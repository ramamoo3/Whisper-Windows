using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WhisperWindows;

// Recording and transcription need no keyboard or mouse input, so Windows can
// put the PC to sleep in the middle of them. The screen may still turn off.
// Closing the lid or pressing the power button is the user's own choice.
internal sealed class KeepAwake : IDisposable
{
    private const int SystemRequired=1;
    private SafeFileHandle? request;
    internal bool Held {get;private set;}

    internal void Set(bool on)
    {
        if(on==Held) return;
        if(!on)
        {
            if(request is {IsInvalid:false,IsClosed:false}) PowerClearRequest(request,SystemRequired);
            Held=false;
            return;
        }
        request??=Create();
        Held=!request.IsInvalid && PowerSetRequest(request,SystemRequired);
    }

    private static SafeFileHandle Create()
    {
        var text=Marshal.StringToHGlobalUni("Whisper Windows is recording or transcribing audio.");
        try
        {
            var reason=new Reason {Flags=1,Text=text};
            return PowerCreateRequest(ref reason);
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    public void Dispose()
    {
        Set(false);
        request?.Dispose();
        request=null;
    }

    // REASON_CONTEXT ends in a union. Its larger member is two handles, an
    // integer and a pointer, so reserve the space Windows may read.
    [StructLayout(LayoutKind.Sequential)]
    private struct Reason
    {
        public uint Version;
        public uint Flags;
        public IntPtr Text;
        public IntPtr Reserved1;
        public IntPtr Reserved2;
    }

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    private static extern SafeFileHandle PowerCreateRequest(ref Reason reason);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerSetRequest(SafeFileHandle request,int type);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll",ExactSpelling=true,SetLastError=true)]
    [return:MarshalAs(UnmanagedType.Bool)]
    private static extern bool PowerClearRequest(SafeFileHandle request,int type);
}
