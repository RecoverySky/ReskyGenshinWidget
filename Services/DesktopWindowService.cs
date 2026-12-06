using System.Runtime.InteropServices;

namespace ReskyGenshinWidget.Services;

/// <summary>
/// Win32 桌面层与透明效果。把窗口的 owner 设为 Explorer 的 SHELLDLL_DefView，
/// 再压到 HWND_BOTTOM，窗口就会像桌面图标一样留在壁纸层，而不是普通应用窗口。
/// </summary>
internal static class DesktopWindowService
{
    private const int GwlExstyle = -20;
    private const int GwlpHwndParent = -8;
    private const long WsExToolWindow = 0x00000080;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private const int SwShowNoActivate = 4;
    private const int SwRestore = 9;
    private const int AccentEnableTransparentGradient = 2;
    private const int AccentEnableBlurBehind = 3;
    private const int AccentEnableAcrylicBlurBehind = 4;
    private const int WcaAccentPolicy = 19;
    private const uint GwOwner = 4;
    private const int WsExNoActivate = 0x08000000;
    private const int DwmBbEnable = 0x00000001;
    private static readonly IntPtr HwndBottom = new(1);
    private static readonly IntPtr HwndTopmost = new(-1);

    private static IntPtr _desktopIconView;
    private static IntPtr _originalOwner;
    private static bool _desktopTopmost;
    private static bool _restoringDesktop;

    internal static bool IsAttached => _desktopIconView != IntPtr.Zero;

    internal static bool AttachToDesktop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var defView = FindDesktopIconView();
        var shell = FindWindow("Progman", null);
        foreach (var target in new[] { defView, shell })
        {
            if (target == IntPtr.Zero)
            {
                continue;
            }

            if (_desktopIconView == IntPtr.Zero)
            {
                _originalOwner = GetWindowLongPtr(hwnd, GwlpHwndParent);
            }

            // 顶层的 GWLP_HWNDPARENT 实际是 owner，不是 parent：坐标、输入和
            // WinUI 合成都不受影响，只把窗口绑进 Explorer 的桌面 owner band。
            SetWindowLongPtr(hwnd, GwlpHwndParent, target);
            var actual = GetWindowLongPtr(hwnd, GwlpHwndParent);
            var ownerViaGetWindow = GetWindow(hwnd, GwOwner);
            Log($"attach hwnd=0x{hwnd.ToInt64():X} target=0x{target.ToInt64():X} actual=0x{actual.ToInt64():X} owner=0x{ownerViaGetWindow.ToInt64():X}");
            if (actual != target && ownerViaGetWindow != target)
            {
                continue;
            }

            var exStyle = GetWindowLongPtr(hwnd, GwlExstyle).ToInt64();
            SetWindowLongPtr(hwnd, GwlExstyle, new IntPtr(exStyle | WsExToolWindow));
            var transitionsDisabled = 1;
            _ = DwmSetWindowAttribute(hwnd, 3, ref transitionsDisabled, sizeof(int));
            SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);

            _desktopIconView = target;
            return true;
        }

        Log($"attach failed hwnd=0x{hwnd.ToInt64():X} def=0x{defView.ToInt64():X} shell=0x{shell.ToInt64():X}");
        return false;
    }

    internal static void DetachFromDesktop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero || _desktopIconView == IntPtr.Zero)
        {
            return;
        }

        SetWindowLongPtr(hwnd, GwlpHwndParent, _originalOwner);
        var exStyle = GetWindowLongPtr(hwnd, GwlExstyle).ToInt64();
        SetWindowLongPtr(hwnd, GwlExstyle, new IntPtr(exStyle & ~WsExToolWindow));
        _desktopIconView = IntPtr.Zero;
    }

    internal static void SendToDesktopBottom(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoActivate);
    }

    /// <summary>
    /// Win+D 会把窗口压到桌面后面；检测到桌面在前台时临时置顶，
    /// 普通应用在前台时再回到桌面底部，避免挡住其他软件。
    /// </summary>
    internal static void KeepOnDesktop(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var shell = GetShellWindow();
        var desktopActive = foreground == IntPtr.Zero || foreground == shell || foreground == hwnd;
        var hidden = !IsWindowVisible(hwnd) || IsIconic(hwnd);

        if (desktopActive || hidden)
        {
            if (hidden)
            {
                _ = ShowWindow(hwnd, SwShowNoActivate);
            }

            if (!_desktopTopmost)
            {
                SetWindowPos(hwnd, HwndTopmost, 0, 0, 0, 0,
                    SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
                _desktopTopmost = true;
            }
        }
        else if (_desktopTopmost)
        {
            SetWindowPos(hwnd, HwndBottom, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate);
            _desktopTopmost = false;
        }
    }

    internal static void SetNoActivate(IntPtr hwnd, bool enabled)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var exStyle = GetWindowLongPtr(hwnd, GwlExstyle).ToInt64();
        var updated = enabled
            ? exStyle | WsExNoActivate
            : exStyle & ~WsExNoActivate;
        if (updated == exStyle)
        {
            return;
        }

        SetWindowLongPtr(hwnd, GwlExstyle, new IntPtr(updated));
        SetWindowPos(hwnd, IntPtr.Zero, 0, 0, 0, 0,
            SwpNoMove | SwpNoSize | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    internal static bool TryEnableBlur(IntPtr hwnd, byte tintAlpha, bool liquid)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        // 液态玻璃只开逐像素 alpha；高斯模糊模式把整个客户区作为 blur region。
        IntPtr region;
        if (liquid)
        {
            region = CreateRectRgn(-2, -2, -1, -1);
        }
        else
        {
            _ = GetClientRect(hwnd, out var client);
            region = CreateRectRgn(0, 0, Math.Max(1, client.Right), Math.Max(1, client.Bottom));
        }
        try
        {
            var blur = new DwmBlurBehind
            {
                Flags = DwmBbEnable | DwmBbBlurRegion,
                Enable = true,
                RegionBlur = region,
                TransitionOnMaximized = false,
            };
            var result = DwmEnableBlurBehindWindow(hwnd, ref blur) == 0;
            SetWindowSubclass(hwnd, TransparentHostProc, TransparentHostSubclassId, IntPtr.Zero);
            var transitionsDisabled = 1;
            _ = DwmSetWindowAttribute(hwnd, 3, ref transitionsDisabled, sizeof(int));
            InvalidateRect(hwnd, IntPtr.Zero, true);
            return result;
        }
        finally
        {
            if (region != IntPtr.Zero)
            {
                DeleteObject(region);
            }
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DwmBlurBehind
    {
        public int Flags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool Enable;
        public IntPtr RegionBlur;
        [MarshalAs(UnmanagedType.Bool)]
        public bool TransitionOnMaximized;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPos
    {
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    private delegate IntPtr SubclassProc(
        IntPtr hWnd, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data);

    private static readonly SubclassProc TransparentHostProc = TransparentHostSubclass;

    private static IntPtr TransparentHostSubclass(
        IntPtr hWnd, uint message, UIntPtr wParam, IntPtr lParam, UIntPtr id, IntPtr data)
    {
        const uint WmEraseBkgnd = 0x0014;
        const uint WmSize = 0x0005;
        const uint WmWindowPosChanging = 0x0046;
        const uint WmSysCommand = 0x0112;
        const uint ScMinimize = 0xF020;
        const int SizeMinimized = 1;
        const uint SwpHideWindow = 0x0080;

        if (message == WmSysCommand && ((uint)wParam.ToUInt64() & 0xFFF0) == ScMinimize)
        {
            return IntPtr.Zero;
        }

        if (message == WmWindowPosChanging && lParam != IntPtr.Zero)
        {
            var pos = Marshal.PtrToStructure<WindowPos>(lParam);
            if ((pos.flags & SwpHideWindow) != 0)
            {
                pos.flags = (pos.flags & ~SwpHideWindow) | SwpShowWindow;
                pos.flags &= ~SwpNoZOrder;
                pos.hwndInsertAfter = HwndTopmost;
                Marshal.StructureToPtr(pos, lParam, false);
                _desktopTopmost = true;
            }
        }
        else if (message == WmSize && wParam == (UIntPtr)SizeMinimized && !_restoringDesktop)
        {
            _restoringDesktop = true;
            _ = ShowWindow(hWnd, SwShowNoActivate);
            SetWindowPos(hWnd, HwndTopmost, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpShowWindow);
            _desktopTopmost = true;
            _restoringDesktop = false;
            return IntPtr.Zero;
        }
        else if (message == WmEraseBkgnd && wParam != UIntPtr.Zero && GetClientRect(hWnd, out var rect))
        {
            var blackBrush = GetStockObject(BlackBrush);
            if (blackBrush != IntPtr.Zero)
            {
                _ = FillRect((nint)wParam, ref rect, blackBrush);
            }

            return (IntPtr)1;
        }

        return DefSubclassProc(hWnd, message, wParam, lParam);
    }

    private const int DwmBbBlurRegion = 0x00000002;
    private const int BlackBrush = 4;
    private static readonly UIntPtr TransparentHostSubclassId = new(0x4757);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmEnableBlurBehindWindow(IntPtr hwnd, ref DwmBlurBehind blurBehind);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern IntPtr GetStockObject(int index);

    [DllImport("user32.dll")]
    private static extern int FillRect(IntPtr hdc, ref NativeRect rect, IntPtr brush);

    [DllImport("user32.dll")]
    private static extern bool GetClientRect(IntPtr hwnd, out NativeRect rect);

    [DllImport("user32.dll")]
    private static extern bool InvalidateRect(IntPtr hwnd, IntPtr rect, bool erase);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(
        IntPtr hwnd, SubclassProc proc, UIntPtr id, IntPtr data);

    [DllImport("comctl32.dll")]
    private static extern IntPtr DefSubclassProc(IntPtr hwnd, uint message, UIntPtr wParam, IntPtr lParam);

    internal static void DisableBlur(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var policy = new AccentPolicy { AccentState = 0, AccentFlags = 0, GradientColor = 0, AnimationId = 0 };
        var data = new WindowCompositionAttributeData
        {
            Attribute = WcaAccentPolicy,
            Data = Marshal.AllocHGlobal(Marshal.SizeOf<AccentPolicy>()),
            SizeOfData = Marshal.SizeOf<AccentPolicy>(),
        };
        try
        {
            Marshal.StructureToPtr(policy, data.Data, false);
            _ = SetWindowCompositionAttribute(hwnd, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(data.Data);
        }
    }

    private static IntPtr FindDesktopIconView()
    {        if (_desktopIconView != IntPtr.Zero && IsWindow(_desktopIconView))
        {
            return _desktopIconView;
        }

        var progman = FindWindow("Progman", null);
        var defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (defView != IntPtr.Zero)
        {
            return defView;
        }

        IntPtr found = IntPtr.Zero;
        EnumWindows((hWnd, _) =>
        {
            var child = FindWindowEx(hWnd, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (child != IntPtr.Zero)
            {
                found = child;
                return false;
            }

            var worker = FindWindowEx(hWnd, IntPtr.Zero, "WorkerW", null);
            while (worker != IntPtr.Zero)
            {
                child = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (child != IntPtr.Zero)
                {
                    found = child;
                    return false;
                }

                worker = FindWindowEx(hWnd, worker, "WorkerW", null);
            }

            return true;
        }, IntPtr.Zero);

        return found;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string? className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint command);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong32(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hWnd, int index, int value);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int index, IntPtr value);

    private static IntPtr GetWindowLongPtr(IntPtr hWnd, int index)
        => IntPtr.Size == 8
            ? GetWindowLongPtr64(hWnd, index)
            : new IntPtr(GetWindowLong32(hWnd, index));

    private static IntPtr SetWindowLongPtr(IntPtr hWnd, int index, IntPtr value)
        => IntPtr.Size == 8
            ? SetWindowLongPtr64(hWnd, index, value)
            : new IntPtr(SetWindowLong32(hWnd, index, value.ToInt32()));

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int command);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hWnd, ref WindowCompositionAttributeData data);

    private static void Log(string message)
    {
        try
        {
            File.AppendAllText(
                Path.Combine(AppContext.BaseDirectory, "desktop-layer.log"),
                $"{DateTime.Now:HH:mm:ss} {message}{Environment.NewLine}");
        }
        catch
        {
            // 诊断日志失败不影响窗口。
        }
    }
}
