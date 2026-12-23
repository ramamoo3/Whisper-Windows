#nullable enable
using System.Diagnostics;
using System.Security.Cryptography;

namespace WhisperWindows.Setup;

internal static class InstallRecovery
{
    // v0.62 shipped a different .NET runtime from newer builds.
    private const string OldDac = "mscordaccore_amd64_amd64_10.0.1526.53008.dll";
    private const string OldHash = "3EB536B8BD054C0B4A19332D25FFC90787F307B0367BAE4DC222417D8107D247";

    private static string Digest(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    internal static bool IsLegacyAppFile(string relative)
    {
        var normalized = relative.Replace('/', '\\');
        if (normalized.Equals("WhisperWindows.exe", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("WhisperWindows.pdb", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("createdump.exe", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("README.md", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("THIRD-PARTY-NOTICES.md", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals("LICENSE", StringComparison.OrdinalIgnoreCase) ||
            normalized.Equals(@"Assets\whisper-windows-neon.ico", StringComparison.OrdinalIgnoreCase))
            return true;
        if (!normalized.Contains('\\'))
            return normalized.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                   normalized.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
        if (normalized.StartsWith(@"runtimes\", StringComparison.OrdinalIgnoreCase))
            return normalized.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        if (normalized.StartsWith(@"licenses\", StringComparison.OrdinalIgnoreCase))
            return normalized.EndsWith(".txt", StringComparison.OrdinalIgnoreCase);
        int slash = normalized.IndexOf('\\');
        if (slash is < 2 or > 16 || normalized.IndexOf('\\', slash + 1) >= 0 ||
            !normalized.EndsWith(".resources.dll", StringComparison.OrdinalIgnoreCase))
            return false;
        for (int i = 0; i < slash; i++)
            if (!char.IsAsciiLetter(normalized[i]) && normalized[i] != '-') return false;
        return true;
    }

    private static bool IsLegacyRelease(string folder)
    {
        var exe = Path.Combine(folder, "WhisperWindows.exe");
        if (!File.Exists(exe) || (File.GetAttributes(exe) & FileAttributes.ReparsePoint) != 0) return false;
        var info = FileVersionInfo.GetVersionInfo(exe);
        if (!string.Equals(info.ProductName, "Whisper Windows", StringComparison.Ordinal)) return false;
        return info.FileMajorPart == 0 && info.FileMinorPart < 61;
    }

    // Read the installed package list as data. Never run the previous script.
    // Walk the directory ourselves so a manifest cannot direct cleanup elsewhere.
    public static void CheckUpgrade(string folder)
    {
        const string script="Uninstall-WhisperWindows.ps1";
        var manifest=Path.Combine(folder,script);
        if((File.GetAttributes(folder)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Cannot verify the previous installation. Move the app folder to a safe location first.");
        if(!File.Exists(manifest))
        {
            if(!IsLegacyRelease(folder))
                throw new IOException("Cannot verify the previous installation. Move the app folder to a safe location first.");
            void WalkLegacy(string dir)
            {
                foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
                {
                    if((item.Attributes&FileAttributes.ReparsePoint)!=0)
                        throw new IOException("Move linked files or folders out of the app directory before updating.");
                    if(item is DirectoryInfo sub) WalkLegacy(sub.FullName);
                    else if(!IsLegacyAppFile(Path.GetRelativePath(folder,item.FullName)))
                        throw new IOException($"Move this extra file outside the app directory before updating:\n{item.FullName}");
                }
            }
            WalkLegacy(folder);
            return;
        }
        if((File.GetAttributes(manifest)&FileAttributes.ReparsePoint)!=0)
            throw new IOException("Cannot verify the previous installation. Move the app folder to a safe location first.");
        var paths=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase){script};
        bool started=false,finished=false;
        foreach(var line in File.ReadLines(manifest))
        {
            if(!started) { started=line=="$packageList = @'"; continue; }
            if(line=="'@") { finished=true; break; }
            paths.Add(line);
        }
        if(!finished || !paths.Contains("WhisperWindows.exe"))
            throw new IOException("The previous app file list is incomplete. Keep a backup before reinstalling.");
        void Walk(string dir)
        {
            foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos())
            {
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("Move linked files or folders out of the app directory before updating.");
                if(item is DirectoryInfo sub) Walk(sub.FullName);
                else if(!paths.Contains(Path.GetRelativePath(folder,item.FullName)))
                    throw new IOException($"Move this extra file outside the app directory before updating:\n{item.FullName}");
            }
        }
        Walk(folder);
    }

    public static void CleanUpgrade(string backup)
    {
        try
        {
            CheckUpgrade(backup);
            // Never recursively delete the old install. Remove only checked files.
            var files=Directory.GetFiles(backup,"*",SearchOption.AllDirectories);
            var directories=Directory.GetDirectories(backup,"*",SearchOption.AllDirectories);
            CheckUpgrade(backup);
            foreach(var file in files) File.Delete(file);
            Array.Sort(directories,(a,b)=>b.Length.CompareTo(a.Length));
            foreach(var dir in directories) Directory.Delete(dir,false);
            Directory.Delete(backup,false);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { }
    }

    // Earlier packages installed the Apache license and a loose b13146 runtime.
    // A standalone uninstaller for a different build can leave this subset behind.
    private static readonly System.Collections.Generic.Dictionary<string,string> Legacy =
        new(StringComparer.OrdinalIgnoreCase)
    {
        [@"LICENSE"] = "C71D239DF91726FC519C6EB72D318EC65820627232B2F796219E87DCF35D0AB4",
        [@"llama\LICENSE-LLVM-OpenMP"] = "FDAD1758A9E1F9D5A81E18879B3406772115EDC92C24BFA36B70C654F325E8E4",
        [@"llama\ggml-base.dll"] = "65FEDF7D3D9F40B40F1AD53628229B20F82F42F8819F4E3777F570F69EAFA228",
        [@"llama\ggml-cpu-alderlake.dll"] = "3FB5B827FAF5E868E53B904BD39450DF360F0941D6EB1146D9D54B106A43A3FD",
        [@"llama\ggml-cpu-cannonlake.dll"] = "B580C8FBE4BA17D63A9D15F2A1667FF0F93A3E5DCCF9E477A9C01E004F8F1441",
        [@"llama\ggml-cpu-cascadelake.dll"] = "85826DB857C7123E6922758428E02A822B5B6D9A960D451FA09A7F433E3056E5",
        [@"llama\ggml-cpu-cooperlake.dll"] = "51C845DC8F585C90316284EE77DDC2A74FA646A4C5D69383A3A50A7371407629",
        [@"llama\ggml-cpu-haswell.dll"] = "DA2DC2D33E0016DD25C7BA64636B9D0774B0E31DA3C737D99AA8DE8E97AC05D8",
        [@"llama\ggml-cpu-icelake.dll"] = "C0EACB789CAF529B90534C23E351CA218BF006A3A8F1666EB233E5FABA559D31",
        [@"llama\ggml-cpu-ivybridge.dll"] = "0FFCCAB660BF6102D3DE152A9ABFF934EAD270D5E11BBA5C45D25796BCF06A0D",
        [@"llama\ggml-cpu-piledriver.dll"] = "EDB93EEFAFC1AF6AC66AFA6483F1E5569ECF01C0869132D23DB943D9E4636865",
        [@"llama\ggml-cpu-sandybridge.dll"] = "520B033304673A93898D61CEE00EC94167AB258E65B5C52B219F85157571EFBD",
        [@"llama\ggml-cpu-sapphirerapids.dll"] = "4244EE68B7C02A625938C78125A30AE8AF00FFD5F7AEB4F80FEFDB9B8FCC9CFE",
        [@"llama\ggml-cpu-skylakex.dll"] = "A69E6872178788E03718448D65A214D4E236FCCA2031546454FC1B0EECB6EDFF",
        [@"llama\ggml-cpu-sse42.dll"] = "6EDDABED7AD56DD30955098BDEFF4336FFDCA09DA4B320DA15517E759FC9506C",
        [@"llama\ggml-cpu-x64.dll"] = "C4F1008793E9D279E66845581D390E18F0D29D48BCD0AB4E666903D5338F9781",
        [@"llama\ggml-cpu-zen4.dll"] = "A9EDC20B58A65621185B3209C76345F2705386470055B5AE6A340B0CB4365000",
        [@"llama\ggml-vulkan.dll"] = "A4C12FD62CDE2A5E7202F68D5D25B1189942125C6C075236AD465D8663BCBB7B",
        [@"llama\ggml.dll"] = "D05D64B556BB75D3FFD85750E997017F7B1CA00F47E67EFA8D318057B1A1D1C6",
        [@"llama\libomp.dll"] = "1E4222F195D84E7355109D778E751DFE3C085E42C947F7FE3D7853181329DD40",
        [@"llama\llama-common.dll"] = "64F369D327F4917C243F9F46D2DE19DAEB09B775EB83442C9EAC149FF0CE60E1",
        [@"llama\llama-server-impl.dll"] = "824F090D9788052FEEE6CC103A29A84D7E357C31F7C4658C8D3459633B183854",
        [@"llama\llama-server.exe"] = "122D8CB015BF735AB2E6B620209A3F1F154A123B52BA615ECFE4B20FA950C15B",
        [@"llama\llama.dll"] = "90619477D64BD278148F5B0EA02558D5C7E9C4F11F4D9E62895152D95A089F9C",
        [@"llama\mtmd.dll"] = "ACC2C97ECE62FAAF8CDA6535A8FCCC4A16A8A2B2024DA14A5BB7331CB65436B5",
    };

    public static void Validate(string folder, string payload) => CheckedFiles(folder,payload);

    private static string[] CheckedFiles(string folder,string payload)
    {
        if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0)
            throw new IOException($"Cannot install through a linked folder.\n{folder}");
        var verified=new System.Collections.Generic.List<string>();
        void Inspect(string directory)
        {
            foreach(var item in new DirectoryInfo(directory).EnumerateFileSystemInfos())
            {
                string relative=Path.GetRelativePath(folder,item.FullName);
                if((item.Attributes & FileAttributes.ReparsePoint)==0)
                {
                    if(item is DirectoryInfo && relative.Equals("llama",StringComparison.OrdinalIgnoreCase))
                    {
                        Inspect(item.FullName);
                        continue;
                    }
                    if(item is FileInfo)
                    {
                        string? expected=null;
                        if(relative==item.Name && relative.StartsWith("mscordaccore_",StringComparison.OrdinalIgnoreCase)
                            && relative.EndsWith(".dll",StringComparison.OrdinalIgnoreCase))
                        {
                            var source=Path.Combine(payload,relative);
                            if(relative==OldDac && Digest(item.FullName)==OldHash) expected=OldHash;
                            else if(File.Exists(source)) expected=Digest(source);
                        }
                        else Legacy.TryGetValue(relative,out expected);
                        if(expected!=null && Digest(item.FullName)==expected)
                        {
                            verified.Add(item.FullName);
                            continue;
                        }
                    }
                }
                throw new IOException($"Setup cannot verify this item. Move it outside the installation folder and retry.\n\n{item.FullName}");
            }
        }
        Inspect(folder);
        return verified.ToArray();
    }

    public static void Clean(string backup, string payload)
    {
        try
        {
            // Recheck after the directory swap. Never recurse through unverified paths.
            foreach(var file in CheckedFiles(backup,payload)) File.Delete(file);
            var runtime=Path.Combine(backup,"llama");
            if(Directory.Exists(runtime)) Directory.Delete(runtime,false);
            Directory.Delete(backup,false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Preserve unexpected or locked files without interrupting registration.
        }
    }
}
