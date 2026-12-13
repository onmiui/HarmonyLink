using System;
using System.Runtime.InteropServices;
using Microsoft.UI.Xaml;

namespace HarmonyLink;

/// <summary>
/// A notification-area icon (Shell_NotifyIcon) plus the tray window that receives its callbacks.
/// The context menu itself is drawn by XAML (see TrayMenuFlyout): a Win32 TrackPopupMenu owned by a
/// hidden window gets cancelled by the shell as soon as the foreground changes.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const int WM_APP = 0x8000;
    private const int WM_TRAY = WM_APP + 1;
    private const int WM_SHOW = WM_APP + 2;
    private const uint NotifyIconVersion4 = 4;
    private const uint NIM_SETVERSION = 4;
    private const int WmContextMenu = 0x007B;
    private const int NinSelect = 0x0400;
    private const int NinKeySelect = 0x0401;
    private const int SwShowNoActivate = 4;
    private const int SwShow = 5;
    private const int SwHide = 0;
    private const int SwpNoActivate = 0x0010;
    private const int SwpShowWindow = 0x0040;
    private const int MfString = 0x0000;
    private const int MfSeparator = 0x0800;
    private const int TpmReturnCmd = 0x0100;
    private const int TpmRightButton = 0x0002;
    private const int TpmLeftAlign = 0x0000;
    private const int TpmBottomAlign = 0x0020;
    private const int MenuOpen = 1;
    private const int MenuSettings = 2;
    private const int MenuExit = 3;
    private const byte VkMenu = 0x12;
    private const int VkRightButton = 0x02;
    private const uint KeyEventKeyUp = 0x0002;
    private const int WM_LBUTTONUP = 0x0202;
    private const int WM_LBUTTONDBLCLK = 0x0203;
    private const int WM_RBUTTONUP = 0x0205;

    private const int NIM_ADD = 0;
    private const int NIM_MODIFY = 1;
    private const int NIM_DELETE = 2;
    private const int NIF_MESSAGE = 0x01;
    private const int NIF_ICON = 0x02;
    private const int NIF_TIP = 0x04;
    private const int NIF_INFO = 0x10;

    private static IntPtr currentWindow;
    private readonly WndProc wndProc;
    private readonly IntPtr window;
    private IntPtr icon;
    private NOTIFYICONDATAW data;
    private bool added;

    public event EventHandler? OpenRequested;
    public event EventHandler? ShowRequested;
    public event EventHandler? SettingsRequested;
    public event EventHandler<TrayMenuRequest>? MenuRequested;
    public event EventHandler? ExitRequested;

    public bool Added => added;

    public TrayIcon(string tooltip)
    {
        wndProc = HandleMessage;
        var instance = GetModuleHandle(null);
        var wc = new WNDCLASSEXW
        {
            cbSize = (uint)Marshal.SizeOf<WNDCLASSEXW>(),
            lpfnWndProc = Marshal.GetFunctionPointerForDelegate(wndProc),
            hInstance = instance,
            lpszClassName = "HarmonyLinkTray",
        };
        RegisterClassExW(ref wc);

        // A real popup window (small, hidden) is what the shell accepts as a notification-area owner.
        window = CreateWindowExW(0x00000080 /*WS_EX_TOOLWINDOW*/, "HarmonyLinkTray", "",
            unchecked((int)0x80000000) /*WS_POPUP*/, 0, 0, 0, 0,
            IntPtr.Zero, IntPtr.Zero, instance, IntPtr.Zero);
        currentWindow = window;

        icon = IconFor(Environment.ProcessPath);
        data = new NOTIFYICONDATAW
        {
            cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATAW>(),
            hWnd = window,
            uID = 1,
            uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP,
            uCallbackMessage = WM_TRAY,
            hIcon = icon,
            szTip = tooltip,
        };
        Retry();
        UseVersion4();
    }

    /// <summary>
    /// A Win32 popup menu needs its owner to be the foreground window. Our tray window is
    /// invisible, so we briefly show it 1x1 at the cursor, steal the foreground queue with
    /// AttachThreadInput (the only call Win11 still honours from a background process) and then
    /// run TrackPopupMenu.
    /// </summary>
    private void ShowNativeMenu()
    {
        GetCursorPos(out var point);
        // The owner window must be visible and foreground, but NOT under the cursor: a topmost
        // 1x1 window sitting exactly where the menu opens makes the first mouse move look like a
        // click outside, which is what dismissed the menu after 15ms.
        _ = ShowWindow(window, SwShow);
        _ = SetWindowPos(window, new IntPtr(-1) /*HWND_TOPMOST*/, 0, 0, 1, 1, SwpShowWindow);

        var foreground = GetForegroundWindow();
        var foregroundThread = GetWindowThreadProcessId(foreground, IntPtr.Zero);
        var ownThread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && AttachThreadInput(ownThread, foregroundThread, true);
        App.Log($"menu: fg=0x{foreground.ToInt64():X} fgThread={foregroundThread} own={ownThread} attached={attached}");

        // Win11 stops a background process from taking the foreground. Tapping Alt first makes
        // the shell treat this queue as the one that owns the last input, which SetForegroundWindow
        // then accepts. SwitchToThisWindow is the belt-and-braces fallback.
        KeybdEvent(VkMenu, 0, 0, 0);
        KeybdEvent(VkMenu, 0, KeyEventKeyUp, 0);
        var raised = SetForegroundWindow(window);
        if (!raised)
        {
            SwitchToThisWindow(window, true);
            raised = GetForegroundWindow() == window;
        }

        // Detach before the modal loop: a shared input queue reports the shell's still-down
        // right button, and TrackPopupMenu cancels itself immediately in that state.
        if (attached) _ = AttachThreadInput(ownThread, foregroundThread, false);
        var rightDown = (GetKeyState(VkRightButton) & 0x8000) != 0;

        var menu = CreatePopupMenu();
        AppendMenuW(menu, MfString, MenuOpen, "打开 鸿蒙星河互联");
        AppendMenuW(menu, MfString, MenuSettings, "设置");
        AppendMenuW(menu, MfSeparator, 0, null);
        AppendMenuW(menu, MfString, MenuExit, "退出");
        var command = TrackPopupMenu(menu, TpmReturnCmd | TpmRightButton | TpmLeftAlign | TpmBottomAlign, point.X, point.Y - 6, 0, window, IntPtr.Zero);
        App.Log($"menu: native at {point.X},{point.Y} attached={attached} raised={raised} rightDown={rightDown} menu=0x{menu.ToInt64():X} chosen={command} err={Marshal.GetLastWin32Error()}");
        _ = PostMessageW(window, 0, IntPtr.Zero, IntPtr.Zero);
        _ = DestroyMenu(menu);
        if (attached) _ = AttachThreadInput(foregroundThread, ownThread, false);
        _ = ShowWindow(window, SwHide);

        switch (command)
        {
            case MenuOpen:
                OpenRequested?.Invoke(this, EventArgs.Empty);
                break;
            case MenuSettings:
                SettingsRequested?.Invoke(this, EventArgs.Empty);
                break;
            case MenuExit:
                ExitRequested?.Invoke(this, EventArgs.Empty);
                break;
        }
    }

    /// <summary>Adds (or re-adds) the icon; the shell can refuse this right after login.</summary>
    public bool Retry()
    {
        var ok = ShellNotifyIcon(NIM_ADD, ref data);
        added = ok;
        App.Log($"tray: add={ok} hwnd=0x{window.ToInt64():X} icon=0x{icon.ToInt64():X} cbSize={data.cbSize} err={Marshal.GetLastWin32Error()}");
        return ok;
    }

    /// <summary>
    /// NOTIFYICON_VERSION_4 makes the shell deliver "select" and "context menu" instead of raw
    /// mouse messages, and packs the id in the high word of lParam.
    /// </summary>
    private void UseVersion4()
    {
        data.uVersion = NotifyIconVersion4;
        var ok = ShellNotifyIcon(NIM_SETVERSION, ref data);
        App.Log($"tray: version4={ok} err={Marshal.GetLastWin32Error()}");
    }

    private IntPtr HandleMessage(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
    {
        if (msg == WM_SHOW)
        {
            ShowRequested?.Invoke(this, EventArgs.Empty);
            return IntPtr.Zero;
        }

        if (msg == 0x004A)
        {
            OnCopyData(lParam);
            return IntPtr.Zero;
        }

        if (msg == WM_TRAY)
        {
            // Works for both legacy and NOTIFYICON_VERSION_4 (high word = icon id).
            var mouseMessage = (int)(lParam.ToInt64() & 0xFFFF);
            App.Log($"tray: callback lparam=0x{mouseMessage:X}");
            switch (mouseMessage)
            {
                case WM_LBUTTONUP:
                case WM_LBUTTONDBLCLK:
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    return IntPtr.Zero;
                case WM_RBUTTONUP:
                case WmContextMenu:
                case NinKeySelect:
                    ShowMenu();
                    return IntPtr.Zero;
                case NinSelect:
                    OpenRequested?.Invoke(this, EventArgs.Empty);
                    return IntPtr.Zero;
            }
        }

        return DefWindowProcW(hwnd, msg, wParam, lParam);
    }

    private void ShowMenu()
    {
        GetCursorPos(out var point);
        App.Log($"menu: flyout at {point.X},{point.Y}");
        MenuRequested?.Invoke(this, new TrayMenuRequest(point.X, point.Y));
    }

    /// <summary>Asks the already-running instance to show its window (second launch).</summary>
    /// <summary>Hands a file list to the running instance through WM_COPYDATA.</summary>
    public static bool PushFiles(string[] files)
    {
        var hwnd = FindWindowW("NekoHuaTray", null);
        if (hwnd == IntPtr.Zero || files.Length == 0) return false;
        var payload = string.Join("\n", files);
        var bytes = System.Text.Encoding.Unicode.GetBytes(payload);
        var buffer = Marshal.AllocHGlobal(bytes.Length + 2);
        try
        {
            Marshal.Copy(bytes, 0, buffer, bytes.Length);
            Marshal.WriteInt16(buffer, bytes.Length, 0);
            var data = new CopyData { dwData = 1, cbData = bytes.Length + 2, lpData = buffer };
            var ptr = Marshal.AllocHGlobal(Marshal.SizeOf<CopyData>());
            try
            {
                Marshal.StructureToPtr(data, ptr, false);
                return SendMessageW(hwnd, 0x004A, IntPtr.Zero, ptr) != IntPtr.Zero;
            }
            finally { Marshal.FreeHGlobal(ptr); }
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    private static void OnCopyData(IntPtr lParam)
    {
        var data = Marshal.PtrToStructure<CopyData>(lParam);
        if (data.dwData != 1 || data.lpData == IntPtr.Zero) return;
        var text = Marshal.PtrToStringUni(data.lpData) ?? "";
        var files = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        FilesDropped?.Invoke(files);
    }

    public static event Action<string[]>? FilesDropped;

    [StructLayout(LayoutKind.Sequential)]
    private struct ChangeFilter
    {
        public uint cbSize;
        public uint dwMessage;
        public uint dwAction;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool ChangeWindowMessageFilterEx(IntPtr hwnd, uint message, uint action, ref ChangeFilter filter);

    [StructLayout(LayoutKind.Sequential)]
    private struct CopyData
    {
        public IntPtr dwData;
        public int cbData;
        public IntPtr lpData;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageW(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    public static bool SignalExisting()
    {
        var hwnd = FindWindowW("HarmonyLinkTray", null);
        return hwnd != IntPtr.Zero && PostMessageW(hwnd, WM_SHOW, IntPtr.Zero, IntPtr.Zero);
    }

    public void ShowBalloon(string title, string text)
    {
        data.uFlags = NIF_INFO;
        data.szInfoTitle = title;
        data.szInfo = text;
        data.dwInfoFlags = 1;
        ShellNotifyIcon(NIM_MODIFY, ref data);
        data.uFlags = NIF_MESSAGE | NIF_ICON | NIF_TIP;
    }

    public void Dispose()
    {
        if (added)
        {
            ShellNotifyIcon(NIM_DELETE, ref data);
            added = false;
        }

        if (window != IntPtr.Zero) DestroyWindow(window);
    }

    // ---------- P/Invoke ----------

    private delegate IntPtr WndProc(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASSEXW
    {
        public uint cbSize;
        public uint style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string? lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATAW
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public uint uFlags;
        public uint uCallbackMessage;
        public IntPtr hIcon;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;

        public uint dwState;
        public uint dwStateMask;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;

        public uint uTimeout;
        public uint uVersion;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;

        public uint dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool ShellNotifyIcon(uint message, ref NOTIFYICONDATAW data);

    [DllImport("user32.dll", EntryPoint = "RegisterClassExW", CharSet = CharSet.Unicode)]
    private static extern ushort RegisterClassExW(ref WNDCLASSEXW windowClass);

    [DllImport("user32.dll", EntryPoint = "CreateWindowExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowExW(int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")]
    private static extern IntPtr DefWindowProcW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    private static extern IntPtr LoadIconW(IntPtr instance, IntPtr iconName);

    [DllImport("shell32.dll", EntryPoint = "ExtractIconExW", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconExW(string file, int index, IntPtr[]? large, IntPtr[]? small, int count);

    [DllImport("kernel32.dll", EntryPoint = "GetModuleHandleW", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);

    [DllImport("user32.dll", EntryPoint = "FindWindowW", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowW(string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll", EntryPoint = "AppendMenuW", CharSet = CharSet.Unicode)]
    private static extern bool AppendMenuW(IntPtr menu, int flags, int id, string? text);

    [DllImport("user32.dll")]
    private static extern int TrackPopupMenu(IntPtr menu, int flags, int x, int y, int reserved, IntPtr hwnd, IntPtr rect);

    [DllImport("user32.dll")]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, IntPtr processId);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("user32.dll", EntryPoint = "keybd_event")]
    private static extern void KeybdEvent(byte key, byte scan, uint flags, UIntPtr extra);

    [DllImport("user32.dll")]
    private static extern void SwitchToThisWindow(IntPtr hwnd, bool altTab);

    [DllImport("user32.dll")]
    private static extern short GetKeyState(int key);

    [DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachFlag);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessageW(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    private static IntPtr IconFor(string? exePath)
    {
        try
        {
            if (!string.IsNullOrEmpty(exePath) && ExtractIconExW(exePath, -1, null, null, 0) > 0)
            {
                var small = new IntPtr[1];
                if (ExtractIconExW(exePath, 0, null, small, 1) > 0 && small[0] != IntPtr.Zero) return small[0];
            }
        }
        catch
        {
            // fall through to the stock icon
        }

        return LoadIconW(IntPtr.Zero, (IntPtr)32512);
    }
}

public sealed class TrayMenuRequest
{
    public TrayMenuRequest(int x, int y)
    {
        X = x;
        Y = y;
    }

    public int X { get; }

    public int Y { get; }
}
