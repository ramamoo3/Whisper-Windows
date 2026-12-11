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

    public static bool Apply(IntPtr window, bool lightTheme)
    {
        var modernWindows = OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621);
        SetAttribute(window, DisableSystemTransitions, 1); // This overlay animates its own visible bounds.
        if (modernWindows)
        {
            SetAttribute(window, WindowCorners, 2); // DWMWCP_ROUND
            SetAttribute(window, BorderColor, unchecked((int)0xFFFFFFFE)); // Suppress the native frame outline.
        }

        if (TransparencyAllowed())
        {
            var glass = new Margins(-1, -1, -1, -1);
            if (DwmExtendFrameIntoClientArea(window, in glass) >= 0)
            {
                // The system backdrop can turn solid on an inactive HWND. Try the window's blur
                // accent first so the overlay can keep its glass without taking keyboard focus.
                if (modernWindows) SetAttribute(window, SystemBackdrop, NoBackdrop);
                var tint = lightTheme ? 0x70FFF8F5u : 0x64291E19u; // AABBGGRR
                if (TryApplyAccent(window, new AccentPolicy(4, modernWindows ? 2 : 0, tint, 0)))
                    return true;
                if (modernWindows && SetAttribute(window, SystemBackdrop, DesktopAcrylic)) return true;
            }
        }

        TryApplyAccent(window, default);
        if (modernWindows) SetAttribute(window, SystemBackdrop, NoBackdrop);
        var normal = default(Margins);
        DwmExtendFrameIntoClientArea(window, in normal);
        return false;
    }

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

    [DllImport("user32.dll")]
    private static extern bool SetWindowCompositionAttribute(IntPtr window, in CompositionAttribute attribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, in int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr window, in Margins margins);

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
