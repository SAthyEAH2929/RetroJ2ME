using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace RetroJ2ME.Desktop.Views;

public sealed class GameWindowHost : NativeControlHost
{
    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int WsClipSiblings = 0x04000000;
    private const long WsPopup = unchecked((long)0x80000000);
    private const long WsCaption = 0x00C00000;
    private const long WsThickFrame = 0x00040000;
    private const long WsSystemMenu = 0x00080000;
    private const long WsMinimizeBox = 0x00020000;
    private const long WsMaximizeBox = 0x00010000;
    private const int GwlStyle = -16;
    private const int GwlExStyle = -20;
    private const long WsExAppWindow = 0x00040000;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const int SwShow = 5;
    private const int SwHide = 0;

    private IntPtr _hostHandle;
    private IntPtr _gameWindowHandle;

    public bool IsNativeHostReady => _hostHandle != IntPtr.Zero;

    public GameWindowHost()
    {
        SizeChanged += (_, _) => ResizeEmbeddedWindow();
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        _hostHandle = CreateWindowEx(
            0,
            "STATIC",
            string.Empty,
            WsChild | WsVisible | WsClipChildren | WsClipSiblings,
            0, 0, 1, 1,
            parent.Handle,
            IntPtr.Zero,
            GetModuleHandle(null),
            IntPtr.Zero);

        if (_hostHandle == IntPtr.Zero)
            throw new InvalidOperationException("Could not create the native game host window.");

        return new PlatformHandle(_hostHandle, "HWND");
    }

    protected override void DestroyNativeControlCore(IPlatformHandle control)
    {
        DetachWindow();

        if (_hostHandle != IntPtr.Zero)
        {
            DestroyWindow(_hostHandle);
            _hostHandle = IntPtr.Zero;
        }

        base.DestroyNativeControlCore(control);
    }

    public static IntPtr FindVisibleWindowForProcess(int processId)
    {
        IntPtr found = IntPtr.Zero;
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out uint ownerProcessId);
            if (ownerProcessId == (uint)processId && IsWindowVisible(window))
            {
                found = window;
                return false;
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    public static System.Collections.Generic.HashSet<int> GetProcessTreeIds(int rootProcessId)
    {
        var processIds = new System.Collections.Generic.HashSet<int> { rootProcessId };
        var parentByProcess = new System.Collections.Generic.Dictionary<int, int>();
        IntPtr snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);

        if (snapshot == new IntPtr(-1))
            return processIds;

        try
        {
            var entry = new ProcessEntry32
            {
                Size = (uint)Marshal.SizeOf<ProcessEntry32>()
            };

            if (Process32First(snapshot, ref entry))
            {
                do
                {
                    parentByProcess[(int)entry.ProcessId] = (int)entry.ParentProcessId;
                }
                while (Process32Next(snapshot, ref entry));
            }
        }
        finally
        {
            CloseHandle(snapshot);
        }

        bool changed;
        do
        {
            changed = false;

            foreach (var process in parentByProcess)
            {
                if (processIds.Contains(process.Value) && processIds.Add(process.Key))
                    changed = true;
            }
        }
        while (changed);

        return processIds;
    }

    public static IntPtr FindVisibleWindowForProcessTree(int rootProcessId)
    {
        foreach (int processId in GetProcessTreeIds(rootProcessId))
        {
            IntPtr window = FindVisibleWindowForProcess(processId);
            if (window != IntPtr.Zero)
                return window;
        }

        return IntPtr.Zero;
    }
    public bool EmbedWindow(IntPtr gameWindow)
    {
        if (_hostHandle == IntPtr.Zero || gameWindow == IntPtr.Zero || !IsWindow(gameWindow))
            return false;

        ShowWindow(gameWindow, SwHide);

        long style = GetWindowLongPtr(gameWindow, GwlStyle).ToInt64();
        style &= ~(WsPopup | WsCaption | WsThickFrame | WsSystemMenu | WsMinimizeBox | WsMaximizeBox);
        style |= WsChild | WsVisible;
        SetWindowLongPtr(gameWindow, GwlStyle, new IntPtr(style));

        long exStyle = GetWindowLongPtr(gameWindow, GwlExStyle).ToInt64();
        exStyle &= ~WsExAppWindow;
        exStyle |= WsExToolWindow;
        SetWindowLongPtr(gameWindow, GwlExStyle, new IntPtr(exStyle));

        SetParent(gameWindow, _hostHandle);
        _gameWindowHandle = gameWindow;

        SetWindowPos(
            _gameWindowHandle,
            IntPtr.Zero,
            0, 0, 1, 1,
            SwpNoZOrder | SwpNoActivate | SwpFrameChanged);

        ShowWindow(_gameWindowHandle, SwShow);
        ResizeEmbeddedWindow();
        SetFocus(_gameWindowHandle);

        return true;
    }

    public void DetachWindow()
    {
        if (_gameWindowHandle != IntPtr.Zero && IsWindow(_gameWindowHandle))
        {
            ShowWindow(_gameWindowHandle, SwHide);
            SetParent(_gameWindowHandle, IntPtr.Zero);
        }

        _gameWindowHandle = IntPtr.Zero;
    }

    private void ResizeEmbeddedWindow()
    {
        if (_hostHandle == IntPtr.Zero || _gameWindowHandle == IntPtr.Zero || !IsWindow(_gameWindowHandle))
            return;

        if (!GetClientRect(_hostHandle, out var rect))
            return;

        int width = Math.Max(1, rect.Right - rect.Left);
        int height = Math.Max(1, rect.Bottom - rect.Top);

        SetWindowPos(
            _gameWindowHandle,
            IntPtr.Zero,
            0, 0, width, height,
            SwpNoZOrder | SwpNoActivate | SwpShowWindow);
    }

    private const uint Th32csSnapProcess = 0x00000002;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int BasePriority;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string ExeFile;
    }
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsCallback(IntPtr hwnd, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsCallback callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(
        int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindow(IntPtr hwnd);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetParent(IntPtr child, IntPtr newParent);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hwnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hwnd, int command);

    [DllImport("user32.dll")]
    private static extern IntPtr SetFocus(IntPtr hwnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "Process32FirstW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", EntryPoint = "Process32NextW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? moduleName);
}
