using System.Runtime.InteropServices;
using Whisper.net;
using Whisper.net.LibraryLoader;
using Whisper.net.Logger;

namespace WhisperWindows;

internal record SpeechDevice(string Id, string Name, int Index, bool Dedicated, ulong Bytes, string Backend,ulong? Available=null)
{
    internal ulong Budget => Index>=0 && Dedicated ? Math.Min(Bytes,Available??Bytes) : 0;

    // Match the live registry by backend name. Ordinals can change between launches.
    internal ulong CurrentBudget()
    {
        if(Index<0 || !Dedicated || RuntimeOptions.LoadedLibrary!=RuntimeLibrary.Vulkan) return 0;
        try
        {
            for(nuint i=0,n=ggml_backend_dev_count();i<n;i++)
            {
                var device=ggml_backend_dev_get(i);
                if(device==IntPtr.Zero || Marshal.PtrToStringUTF8(ggml_backend_dev_name(device))!=Backend) continue;
                ggml_backend_dev_memory(device,out var free,out var total);
                return Math.Min(Bytes,Math.Min(free,total));
            }
        }
        catch(Exception ex) when(ex is EntryPointNotFoundException or DllNotFoundException) { }
        return 0;
    }

    internal static readonly SpeechDevice Auto = new("auto","Automatic · prefer dedicated GPU",-1,false,0,"");
    internal static readonly SpeechDevice Cpu = new("cpu","CPU only",-1,false,0,"CPU");
    public override string ToString() => Index < 0 ? Name :
        $"{Name} · {(Dedicated ? "Dedicated" : "Integrated")}";

    // Use the device registry from the loaded Whisper.net 1.9.1 backend itself.
    // Its GPU ordinals include both GPU (1) and integrated GPU (2), skipping CPU.
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern nuint ggml_backend_dev_count();
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr ggml_backend_dev_get(nuint i);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-base-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern int ggml_backend_dev_type(IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-base-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr ggml_backend_dev_name(IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-base-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern IntPtr ggml_backend_dev_description(IntPtr device);
    [DefaultDllImportSearchPaths(DllImportSearchPath.AssemblyDirectory | DllImportSearchPath.SafeDirectories)]
    [DllImport("ggml-base-whisper.dll", CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]
    private static extern void ggml_backend_dev_memory(IntPtr device,out nuint free,out nuint total);

    internal static List<SpeechDevice> Discover(bool cpuOnly=false)
    {
        if (cpuOnly && RuntimeOptions.LoadedLibrary != RuntimeLibrary.Vulkan)
        {
            if (RuntimeOptions.LoadedLibrary==null) RuntimeOptions.RuntimeLibraryOrder=[RuntimeLibrary.Cpu];
            return [Auto,Cpu];
        }
        if (!cpuOnly)
        {
            RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
            try { _ = WhisperFactory.GetRuntimeInfo(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { return [Auto, Cpu]; }
        }
        var devices = new List<SpeechDevice> { Auto };
        if (RuntimeOptions.LoadedLibrary == RuntimeLibrary.Vulkan)
        {
            try
            {
                int index = 0;
                for (nuint i=0, count=ggml_backend_dev_count(); i<count; i++)
                {
                    var device = ggml_backend_dev_get(i);
                    if (device == IntPtr.Zero) continue;
                    int type = ggml_backend_dev_type(device);
                    if (type is not (1 or 2)) continue;
                    string backend = Marshal.PtrToStringUTF8(ggml_backend_dev_name(device)) ?? $"Vulkan{index}";
                    string name = Marshal.PtrToStringUTF8(ggml_backend_dev_description(device)) ?? backend;
                    ggml_backend_dev_memory(device,out var free,out var total);
                    // Store a description, since driver updates can reorder the cards.
                    int duplicate = devices.Count(d => d.Name == name);
                    devices.Add(new($"gpu:{name}:{duplicate}",name,index++,type == 1,total,backend,free));
                }
            }
            catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException or BadImageFormatException or ExternalException or InvalidOperationException)
            {
                devices.RemoveAll(d => d.Index >= 0);
            }
        }
        devices.Add(Cpu);
        return devices;
    }

    internal static IEnumerable<SpeechDevice> Candidates(IEnumerable<SpeechDevice> devices,string preference)
    {
        if (preference != Cpu.Id)
        {
            foreach (var device in devices.Where(d => d.Index >= 0)
                .OrderByDescending(d => d.Id == preference)
                .ThenByDescending(d => d.Dedicated).ThenByDescending(d => d.Bytes))
                yield return device;
        }
        yield return Cpu;
    }

    internal static (WhisperFactory Model, SpeechDevice Active, string Warning) Load(
        string path, List<SpeechDevice> devices, string preference, CancellationToken token)
    {
        var warning = devices.Any(d=>d.Id==preference) ? "" : "Saved GPU unavailable. ";
        foreach (var device in Candidates(devices,preference))
        {
            token.ThrowIfCancellationRequested();
            var options = WhisperFactoryOptions.Default;
            options.UseGpu = device.Index >= 0;
            options.GpuDevice = Math.Max(0,device.Index);
            options.DelayInitialization = false;
            if (!options.UseGpu)
            {
                if (preference != Cpu.Id)
                    warning += "Running on CPU. Check your graphics driver and restart, or choose Base or Tiny for faster transcription.";
                return (WhisperFactory.FromPath(path,options),Cpu,warning);
            }

            // The Vulkan library alone is not proof of offload. Require the
            // native model allocation message for this specific device.
            int allocated = 0;
            using var logger = LogProvider.AddLogger((_,line) =>
            {
                if (line != null && line.Contains("whisper_model_load:") && line.Contains(device.Backend+" total size ="))
                    Volatile.Write(ref allocated, 1);
            });
            try
            {
                var model = SpeechStartup.Allocate(device,path,()=>WhisperFactory.FromPath(path,options));
                if (Volatile.Read(ref allocated) != 0) return (model,device,warning);
                model.Dispose();
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { }
            warning = $"Could not load Whisper on {device.Name}. ";
        }
        throw new InvalidOperationException("No transcription device available.");
    }
}
