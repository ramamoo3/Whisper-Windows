using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace WhisperWindows;

internal static class OverlayBackdrop
{
    private const int WindowCorners = 33;
    private const int BorderColor = 34;
    private const int DisableSystemTransitions = 3;
    private const int SystemBackdrop = 38;
    private const int NoBackdrop = 1;
    private const int DesktopAcrylic = 3;
    private const int AccentPolicyAttribute = 19;

    public static bool Apply(IntPtr window, bool lightTheme, uint? tintOverride = null, bool blur = true)
    {
        var win11Corners = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000);
        var modernBackdrop = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        SetAttribute(window, DisableSystemTransitions, 1); // This overlay animates its own visible bounds.
        if (win11Corners)
        {
            // Vector capsule pills (Studio, Halo, Island) render their own rounded silhouette with
            // per-pixel alpha, so disable DWM's 8px rounded frame/shadow box behind them.
            SetAttribute(window, WindowCorners, blur ? 2 : 1); // DWMWCP_ROUND : DWMWCP_DONOTROUND
            SetAttribute(window, BorderColor, unchecked((int)0xFFFFFFFE)); // Suppress the native frame outline.
        }

        if (!blur)
        {
            TryApplyAccent(window, default);
            if (modernBackdrop) SetAttribute(window, SystemBackdrop, NoBackdrop);
            if (SystemParameters.HighContrast)
            {
                var opaque = default(Margins);
                DwmExtendFrameIntoClientArea(window, in opaque);
                RefreshFrame(window);
                return false;
            }
            var sheet = new Margins(-1, -1, -1, -1);
            bool ok = DwmExtendFrameIntoClientArea(window, in sheet) >= 0;
            RefreshFrame(window);
            return ok;
        }

        if (TransparencyAllowed())
        {
            var glass = new Margins(-1, -1, -1, -1);
            if (DwmExtendFrameIntoClientArea(window, in glass) >= 0)
            {
                // The system backdrop can turn solid on an inactive HWND. Try the window's blur
                // accent first so the overlay can keep its glass without taking keyboard focus.
                if (modernBackdrop) SetAttribute(window, SystemBackdrop, NoBackdrop);
                var tint = tintOverride ?? (lightTheme ? 0x62FBF9F6u : 0x58241C16u); // AABBGGRR neutral cool glass
                if (TryApplyAccent(window, new AccentPolicy(4, win11Corners ? 2 : 0, tint, 0)))
                {
                    RefreshFrame(window);
                    return true;
                }
                if (modernBackdrop && SetAttribute(window, SystemBackdrop, DesktopAcrylic))
                {
                    RefreshFrame(window);
                    return true;
                }
            }
        }

        TryApplyAccent(window, default);
        if (modernBackdrop) SetAttribute(window, SystemBackdrop, NoBackdrop);
        var normal = default(Margins);
        DwmExtendFrameIntoClientArea(window, in normal);
        RefreshFrame(window);
        return false;
    }

    private static void RefreshFrame(IntPtr window) =>
        SetWindowPos(window, IntPtr.Zero, 0, 0, 0, 0, 0x0037); // NOSIZE | NOMOVE | NOZORDER | NOACTIVATE | FRAMECHANGED

    internal static bool ApplyWindow(IntPtr handle, bool dark)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10,0,22621)) return false;
        SetAttribute(handle,20,dark ? 1 : 0);
        var glass = new Margins(-1,-1,-1,-1);
        if (TransparencyAllowed() && DwmExtendFrameIntoClientArea(handle,in glass) >= 0 &&
            SetAttribute(handle,SystemBackdrop,DesktopAcrylic)) return true;
        SetAttribute(handle,SystemBackdrop,NoBackdrop);
        var normal = default(Margins);
        DwmExtendFrameIntoClientArea(handle,in normal);
        return false;
    }

    private static bool TransparencyAllowed()
    {
        if (SystemParameters.HighContrast || WinForms.SystemInformation.TerminalServerSession)
            return false;
        if (GetSystemPowerStatus(out var power) && power.BatterySaver != 0)
            return false;

        try
        {
            return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize",
                "EnableTransparency", 1) is not 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryApplyAccent(IntPtr window, AccentPolicy policy)
    {
        var size = Marshal.SizeOf<AccentPolicy>();
        var storage = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, storage, false);
            var attribute = new CompositionAttribute(AccentPolicyAttribute, storage, (nuint)size);
            return SetWindowCompositionAttribute(window, in attribute);
        }
        catch (EntryPointNotFoundException) { return false; }
        finally { Marshal.FreeHGlobal(storage); }
    }

    private static bool SetAttribute(IntPtr window, int attribute, int value) =>
        DwmSetWindowAttribute(window, attribute, in value, sizeof(int)) >= 0;

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern bool SetWindowCompositionAttribute(IntPtr window, in CompositionAttribute attribute);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, in Margins margins);

    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out PowerStatus status);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct AccentPolicy(int State, int Flags, uint Tint, int AnimationId);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct CompositionAttribute(int Attribute, IntPtr Data, nuint Size);

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Margins(int Left, int Right, int Top, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct PowerStatus
    {
        public byte ACLineStatus, BatteryFlag, ChargePercent, BatterySaver;
        public uint BatteryLifeTime, BatteryFullLifeTime;
    }
}
