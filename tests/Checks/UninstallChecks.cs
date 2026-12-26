using System.Security.Cryptography;
using WhisperWindows;

internal static class UninstallChecks
{
    internal static void Run(Action<bool,string> check)
    {
        var dir=Directory.CreateTempSubdirectory("Uninstall check ");
        string script=Path.Combine(dir.FullName,"Uninstall-WhisperWindows.ps1");
        try
        {
            string executable=Path.Combine(dir.FullName,"WhisperWindows.exe");
            check(UninstallAction.Matches(dir.FullName,dir.FullName,executable) &&
                !UninstallAction.Matches(dir.FullName,null,executable) &&
                !UninstallAction.Matches(dir.FullName,dir.FullName,Path.Combine(dir.FullName,"Checks.exe")) &&
                !UninstallAction.Matches(dir.FullName,dir.FullName+"-other",executable),"removal requires matching registered installation and app");
            File.WriteAllText(script,"# Inert fixture");
            var hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(script)));
            var info=UninstallAction.Prepare(dir.FullName,hash,1234,out var locked);
            using(locked)
            {
                check(!info.UseShellExecute && info.CreateNoWindow && Path.IsPathFullyQualified(info.FileName) &&
                    info.ArgumentList.TakeLast(4).SequenceEqual(new[]{"-File",script,"-WaitForExit","1234"}) &&
                    !info.ArgumentList.Contains("-Silent"),"interactive removal uses the pinned script, individual arguments and current process");
                try { File.AppendAllText(script,"!"); throw new Exception("Uninstaller could change before handoff"); }
                catch(IOException) { check(true,"uninstaller locked until launch"); }
            }
            File.AppendAllText(script,"# changed");
            try { UninstallAction.Prepare(dir.FullName,hash,1234,out var bad); bad.Dispose(); throw new Exception("Invalid removal digest accepted"); }
            catch(InvalidDataException) { check(true,"refuse a modified removal script"); }
        }
        finally { File.Delete(script); dir.Delete(); }
    }
}
