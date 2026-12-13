using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.IO.Compression;

namespace WhisperWindows.Setup;

internal static class Payload
{
    // Map the outer installer as data only. No second copy of the app ZIP
    // is written to disk, and the host checks its build-time digest first.
    internal static unsafe void Extract(string path, string destination)
    {
        const uint LoadLibraryAsDatafileExclusive = 0x40;
        var module = LoadLibraryExW(path, 0, LoadLibraryAsDatafileExclusive);
        if (module == 0) throw new IOException("Could not read the installer. Please download it again.");
        try
        {
            var resource = FindResourceW(module, 102, 10); // RT_RCDATA
            var size = checked((int)SizeofResource(module, resource));
            var data = (byte*)LockResource(LoadResource(module, resource));
            var expected = typeof(Payload).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "PackageSha256").Value;
            if (size == 0 || data == null || Convert.ToHexString(SHA256.HashData(new ReadOnlySpan<byte>(data, size))) != expected)
                throw new InvalidDataException("The app package is damaged. Download the installer again.");
            using var stream = new UnmanagedMemoryStream(data, size);
            ZipFile.ExtractToDirectory(stream, destination);
        }
        finally { FreeLibrary(module); }
    }

    [DllImport("kernel32", CharSet=CharSet.Unicode, ExactSpelling=true)]
    private static extern nint LoadLibraryExW(string path, nint file, uint flags);
    [DllImport("kernel32", ExactSpelling=true)]
    private static extern nint FindResourceW(nint module, nint name, nint type);
    [DllImport("kernel32")]
    private static extern uint SizeofResource(nint module, nint resource);
    [DllImport("kernel32")]
    private static extern nint LoadResource(nint module, nint resource);
    [DllImport("kernel32")]
    private static extern nint LockResource(nint resource);
    [DllImport("kernel32")]
    private static extern bool FreeLibrary(nint module);
}
