using System.Runtime.InteropServices;

namespace Peribolos;

/// <summary>The Win32, DWM and shell calls the badge and the shortcut need.</summary>
static class Native
{
    public delegate void WinEventProc(nint hook, uint ev, nint hwnd, int idObject, int idChild, uint thread, uint time);
    delegate bool EnumProc(nint hwnd, nint lParam);

    [DllImport("kernel32")] public static extern bool AttachConsole(int pid);
    [DllImport("user32")] public static extern nint SetWinEventHook(uint min, uint max, nint mod, WinEventProc proc, uint pid, uint thread, uint flags);
    [DllImport("user32")] public static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32")] static extern bool EnumWindows(EnumProc proc, nint lParam);
    [DllImport("user32")] public static extern bool IsWindow(nint h);
    [DllImport("user32")] public static extern bool IsWindowVisible(nint h);
    [DllImport("user32")] public static extern bool IsIconic(nint h);
    [DllImport("user32")] public static extern bool ShowWindow(nint h, int cmd);
    [DllImport("user32")] public static extern nint GetWindow(nint h, uint cmd);
    [DllImport("user32")] static extern uint GetWindowThreadProcessId(nint h, out int pid);
    [DllImport("user32")] static extern nint GetWindowLongPtrW(nint h, int index);
    [DllImport("user32")] public static extern bool SetWindowPos(nint h, nint after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32")] static extern bool UpdateLayeredWindow(nint h, nint dst, nint pptDst, in Size size, nint src, in Point ptSrc, uint key, in Blend blend, uint flags);
    [DllImport("user32")] static extern nint GetDC(nint h);
    [DllImport("user32")] static extern int ReleaseDC(nint h, nint dc);
    [DllImport("gdi32")] static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32")] static extern bool DeleteDC(nint dc);
    [DllImport("gdi32")] static extern nint SelectObject(nint dc, nint obj);
    [DllImport("gdi32")] static extern bool DeleteObject(nint obj);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern nint SendMessageTimeoutW(nint h, uint msg, nint w, string l, uint flags, uint timeout, out nint result);
    [DllImport("user32")] static extern nint SendMessageTimeoutW(nint h, uint msg, nint w, nint l, uint flags, uint timeout, out nint result);
    [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetWindowTextW(nint h, char[] buf, int max);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int attr, out RECT value, int size);
    [DllImport("dwmapi")] static extern int DwmGetWindowAttribute(nint h, int attr, out int value, int size);
    [DllImport("kernel32")] static extern nint OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageNameW(nint p, int flags, char[] buf, ref int size);
    [DllImport("advapi32")] static extern bool OpenProcessToken(nint p, uint access, out nint token);
    [DllImport("advapi32")] static extern bool GetTokenInformation(nint token, int cls, out int value, int size, out int needed);
    [DllImport("shell32")] static extern int SHGetPropertyStoreForWindow(nint h, in Guid iid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);

    [StructLayout(LayoutKind.Sequential)] struct Blend { public byte Op, Flags, Alpha, Format; }
    [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }

    /// <summary>Show a premultiplied-alpha bitmap as the layered window's whole surface (keeps its position).</summary>
    public static void UpdateLayered(nint h, Bitmap bmp)
    {
        var screen = GetDC(0);
        var mem = CreateCompatibleDC(screen);
        var hbmp = bmp.GetHbitmap(Color.FromArgb(0));
        var old = SelectObject(mem, hbmp);
        UpdateLayeredWindow(h, screen, 0, bmp.Size, mem, Point.Empty, 0, new Blend { Op = 0, Alpha = 255, Format = 1 }, 2); // AC_SRC_ALPHA, ULW_ALPHA
        SelectObject(mem, old);
        DeleteObject(hbmp);
        DeleteDC(mem);
        ReleaseDC(0, screen);
    }

    public static List<nint> TopLevelWindows()
    {
        var list = new List<nint>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && !IsCloaked(h))
            {
                var r = Bounds(h);
                if (r.Width > 40 && r.Height > 40) list.Add(h);
            }
            return true;
        }, 0);
        return list;
    }

    public static int ProcessId(nint h) { GetWindowThreadProcessId(h, out var pid); return pid; }
    public static nint Owner(nint h) => GetWindow(h, 4); // GW_OWNER

    /// <summary>
    /// Helpers that get no glow: anything without a title bar, or click-through, tool or never-active
    /// windows. A custom chrome's shadow window (LINQPad's ActiproWindowChromeShadow) passed the style
    /// test alone and drew a second ring.
    /// </summary>
    public static bool IsDecoration(nint h) =>
        !HasCaption(h) || (GetWindowLongPtrW(h, -20) & (0x20 | 0x80 | 0x08000000)) != 0; // TRANSPARENT | TOOLWINDOW | NOACTIVATE

    public static bool HasCaption(nint h) => (GetWindowLongPtrW(h, -16) & 0x00C00000) == 0x00C00000;
    public static bool IsCloaked(nint h) => DwmGetWindowAttribute(h, 14, out int c, 4) == 0 && c != 0;

    public static Rectangle Bounds(nint h)
    {
        if (DwmGetWindowAttribute(h, 9, out RECT r, Marshal.SizeOf<RECT>()) != 0) return Rectangle.Empty; // EXTENDED_FRAME_BOUNDS
        return Rectangle.FromLTRB(r.L, r.T, r.R, r.B);
    }

    public static string Title(nint h)
    {
        var buf = new char[512];
        return new string(buf, 0, GetWindowTextW(h, buf, buf.Length));
    }

    public static void SetTitle(nint h, string title) => SendMessageTimeoutW(h, 0x000C, 0, title, 2, 500, out _); // WM_SETTEXT, ABORTIFHUNG

    public static void SetIcon(nint h, Icon icon)
    {
        SendMessageTimeoutW(h, 0x0080, 0, icon.Handle, 2, 500, out _); // WM_SETICON small
        SendMessageTimeoutW(h, 0x0080, 1, icon.Handle, 2, 500, out _); // big
    }

    /// <summary>Contained = the process token is an AppContainer (MXC's processcontainer uses one).</summary>
    public static bool IsContained(int pid)
    {
        var p = OpenProcess(0x1000, false, pid); // QUERY_LIMITED_INFORMATION
        if (p == 0) return false;
        try
        {
            if (!OpenProcessToken(p, 0x0008, out var t)) return false; // TOKEN_QUERY
            try { return GetTokenInformation(t, 29, out var v, 4, out _) && v != 0; } // TokenIsAppContainer
            finally { CloseHandle(t); }
        }
        finally { CloseHandle(p); }
    }

    public static string ExeName(int pid) => Path.GetFileName(ExePath(pid) ?? "?");

    public static string? ExePath(int pid)
    {
        var p = OpenProcess(0x1000, false, pid);
        if (p == 0) return null;
        try
        {
            var buf = new char[1024];
            var size = buf.Length;
            return QueryFullProcessImageNameW(p, 0, buf, ref size) ? new string(buf, 0, size) : null;
        }
        finally { CloseHandle(p); }
    }

    static readonly Guid AppUserModel = new("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3");

    /// <summary>Own taskbar button + what a pin of it relaunches. Returns the HRESULT (0 = done).</summary>
    public static int SetAppId(nint h, string id, string? relaunch, string? name, string? icon)
    {
        var hr = SHGetPropertyStoreForWindow(h, typeof(IPropertyStore).GUID, out var store);
        if (hr != 0) return hr;
        try
        {
            // Relaunch properties first: the taskbar reads them when the ID changes.
            if (relaunch is not null) hr |= Set(store, 2, relaunch);
            if (icon is not null) hr |= Set(store, 3, icon);
            if (name is not null) hr |= Set(store, 4, name);
            hr |= Set(store, 5, id);
            return hr | store.Commit();
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    static int Set(IPropertyStore store, uint pid, string value)
    {
        var key = new PropertyKey { Fmtid = AppUserModel, Pid = pid };
        var pv = new PropVariant { Vt = 31, Ptr = Marshal.StringToCoTaskMemUni(value) }; // VT_LPWSTR
        try { return store.SetValue(key, pv); }
        finally { Marshal.FreeCoTaskMem(pv.Ptr); }
    }

    public static void CreateShortcut(string lnk, string target, string args, string icon, string appId, string description)
    {
        var link = (IShellLinkW)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"))!)!;
        try
        {
            link.SetPath(target);
            link.SetArguments(args);
            link.SetDescription(description);
            link.SetIconLocation(icon, 0);
            var store = (IPropertyStore)link;
            Marshal.ThrowExceptionForHR(Set(store, 5, appId));
            Marshal.ThrowExceptionForHR(store.Commit());
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Save(lnk, true);
        }
        finally { Marshal.ReleaseComObject(link); }
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Fmtid; public uint Pid; }
    [StructLayout(LayoutKind.Explicit, Size = 24)] struct PropVariant { [FieldOffset(0)] public ushort Vt; [FieldOffset(8)] public nint Ptr; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(in PropertyKey key, out PropVariant value);
        [PreserveSig] int SetValue(in PropertyKey key, in PropVariant value);
        [PreserveSig] int Commit();
    }

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath(nint a, int b, nint c, uint d);
        void GetIDList(out nint p);
        void SetIDList(nint p);
        void GetDescription(nint a, int b);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetWorkingDirectory(nint a, int b);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetArguments(nint a, int b);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string s);
        void GetHotkey(out short k);
        void SetHotkey(short k);
        void GetShowCmd(out int c);
        void SetShowCmd(int c);
        void GetIconLocation(nint a, int b, out int c);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string s, int i);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string s, uint r);
        void Resolve(nint h, uint f);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string s);
    }
}
