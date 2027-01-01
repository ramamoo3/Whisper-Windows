using System.Runtime.InteropServices;
using WhisperWindows;

// WhatsApp draws a web page inside its own window. The page's text boxes belong to a
// separate top-level window that names the window it draws into. Stand in for both.
static class PagePasteChecks
{
    private delegate IntPtr Procedure(IntPtr window,uint message,IntPtr w,IntPtr l);
    [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
    private struct WindowClass
    {
        public uint Style;
        public Procedure Run;
        public int ClassBytes,WindowBytes;
        public IntPtr Instance,Icon,Cursor,Brush;
        public string? Menu;
        public string Name;
    }
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern ushort RegisterClassW(ref WindowClass type);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr DefWindowProcW(IntPtr window,uint message,IntPtr w,IntPtr l);
    [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)] private static extern IntPtr CreateWindowExW(uint extended,string type,string title,uint style,
        int x,int y,int width,int height,IntPtr parent,IntPtr menu,IntPtr instance,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern bool SetPropW(IntPtr window,string name,IntPtr data);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] private static extern IntPtr RemovePropW(IntPtr window,string name);
    [DllImport("user32.dll")] private static extern bool DestroyWindow(IntPtr window);

    internal static void Run(Action<bool,string> check)
    {
        const string link="CrossProcessParentHWND",type="Chrome_WidgetWin_1";
        Procedure run=DefWindowProcW;
        var page=new WindowClass{Run=run,Name=type};
        if(RegisterClassW(ref page)==0) throw new System.ComponentModel.Win32Exception();
        IntPtr Window(string kind)
        {
            var made=CreateWindowExW(0,kind,"",0x80000000,0,0,10,10,0,0,0,0); // Never shown.
            return made!=0 ? made : throw new System.ComponentModel.Win32Exception();
        }
        IntPtr host=Window("STATIC"),other=Window("STATIC"),drawn=Window(type),unlinked=Window(type);
        try
        {
            check(PasteTarget.PageDrawnIn(host)==0,"an app that draws no page is read directly");
            SetPropW(drawn,link,host);
            check(PasteTarget.PageDrawnIn(host)==drawn && PasteTarget.PageDrawnIn(other)==0 && PasteTarget.PageDrawnIn(0)==0,
                "a page drawn inside another app is matched to that app only");
            RemovePropW(drawn,link);
            check(PasteTarget.PageDrawnIn(host)==0,"a page that closes is no longer matched");
        }
        finally
        {
            RemovePropW(drawn,link);
            foreach(var window in new[]{host,other,drawn,unlinked}) DestroyWindow(window);
            GC.KeepAlive(run);
        }
    }
}
