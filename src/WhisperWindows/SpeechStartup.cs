using System.IO;
using System.Runtime.InteropServices;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace WhisperWindows;

internal static class SpeechStartup
{
    internal const string Disable="GGML_VK_DISABLE_COOPMAT2";
    internal const string OptOut="WHISPER_WINDOWS_DEFAULT_VULKAN";
    private static readonly object Gate=new();

    // On this card the first Turbo caption took >20s with NV cooperative
    // matrix 2. Keep regular Vulkan cooperative matrices and GPU offload.
    // Recheck timing AND transcripts before extending to other configurations.
    internal static bool Applies(SpeechDevice device,string path,Version? version,bool vulkan)=>
        vulkan && version==new Version(1,9,1,0) && device.Index>=0 && device.Dedicated &&
        device.Name=="NVIDIA GeForce RTX 5070 Ti" &&
        (string.Equals(Path.GetFileName(path),"ggml-large-v3-turbo-q5_0.bin",StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetFileName(path),ModelFile.TheWhisper.Name,StringComparison.OrdinalIgnoreCase));

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ucrtbase.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    private static extern IntPtr getenv(string name);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("ucrtbase.dll",CallingConvention=CallingConvention.Cdecl,ExactSpelling=true)]
    private static extern int _putenv_s(string name,string value);

    // ggml reads the CRT environment when allocating the Vulkan device. Serialize
    // native allocations and preserve overrides in both the CRT and Win32 copies.
    private static bool TryEnable()
    {
        try
        {
            return Environment.GetEnvironmentVariable(OptOut)==null &&
                Environment.GetEnvironmentVariable(Disable)==null && getenv(Disable)==IntPtr.Zero &&
                _putenv_s(Disable,"1")==0;
        }
        catch(Exception ex) when(ex is EntryPointNotFoundException or DllNotFoundException
            or BadImageFormatException or System.Security.SecurityException) { return false; }
    }

    internal static T Allocate<T>(SpeechDevice device,string path,Func<T> open)
    {
        lock(Gate)
        {
            if(!Applies(device,path,typeof(WhisperFactory).Assembly.GetName().Version,
                       RuntimeOptions.LoadedLibrary==RuntimeLibrary.Vulkan) || !TryEnable()) return open();
            try
            {
                // _putenv_s also sets Win32's process copy. Clear that copy
                // immediately, before any model work, to avoid inheritance.
                Environment.SetEnvironmentVariable(Disable,null);
                return open();
            }
            finally { _putenv_s(Disable,""); }
        }
    }
}
