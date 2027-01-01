using System.Runtime.InteropServices;
using TodayPanel.Services;

namespace TodayPanel.Native;

/// <summary>托盘图标：左键唤起/收起，右键菜单（启用热区 / 开机自启 / 退出）。</summary>
public sealed class TrayIcon : IDisposable
{
    public const uint CallbackMessage = 0x8000 + 1; // WM_APP + 1

    const int WM_LBUTTONUP = 0x0202;
    const int WM_RBUTTONUP = 0x0205;
    const int WM_CONTEXTMENU = 0x007B;

    readonly IntPtr _hwnd;
    readonly string _tip;
    IntPtr _hIcon, _progressIcon;
    string? _progressTip;

    public void SetProgress(byte[]? png, string? tip)
    {
        if (png == null && _progressIcon == IntPtr.Zero && _progressTip == null) return;
        var previous = _progressIcon;
        _progressTip = tip;
        _progressIcon = png == null ? IntPtr.Zero :
            NativeMethods.CreateIconFromResourceEx(png, (uint)png.Length, true, 0x30000, 16, 16, 0);
        var data = MakeData();
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
        if (previous != IntPtr.Zero) NativeMethods.DestroyIcon(previous);
    }

    public void Notify(string message)
    {
        var data = MakeData();
        data.uFlags = 0x10;
        data.szInfoTitle = "今日日程 · 番茄钟";
        data.szInfo = message;
        data.dwInfoFlags = 1;
        NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_MODIFY, ref data);
    }
    bool _added;

    public event Action? LeftClick;
    public event Action<bool>? ToggleHotzoneRequested;
    public event Action<bool>? ToggleAutoStartRequested;
    public event Action? ExitRequested;

    public bool HotzoneEnabled { get; set; } = true;
    public bool AutoStartEnabled { get; set; }

    public TrayIcon(IntPtr hwnd, string tip)
    {
        _hwnd = hwnd;
        _tip = tip;
        _hIcon = LoadAppIcon();
        Add();
    }

    static IntPtr LoadAppIcon()
    {
        try
        {
            var exe = AppPaths.ExePath;
            if (!string.IsNullOrEmpty(exe) && NativeMethods.ExtractIconEx(exe, 0, out var large, out var small, 1) > 0)
            {
                if (large != IntPtr.Zero) NativeMethods.DestroyIcon(large);
                if (small != IntPtr.Zero) return small;
            }
        }
        catch
        {
            // ignore
        }
        return NativeMethods.LoadIcon(IntPtr.Zero, (IntPtr)32512 /* IDI_APPLICATION */);
    }

    NativeMethods.NOTIFYICONDATA MakeData()
    {
        return new NativeMethods.NOTIFYICONDATA
        {
            cbSize = Marshal.SizeOf<NativeMethods.NOTIFYICONDATA>(),
            hWnd = _hwnd,
            uID = 1,
            uFlags = NativeMethods.NIF_MESSAGE | NativeMethods.NIF_ICON | NativeMethods.NIF_TIP,
            uCallbackMessage = CallbackMessage,
            hIcon = _progressIcon == IntPtr.Zero ? _hIcon : _progressIcon,
            szTip = _progressTip ?? _tip,
            szInfo = "",
            szInfoTitle = "",
        };
    }

    void Add()
    {
        if (_added) return;
        var d = MakeData();
        _added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref d);
        if (_added) return;
        // Explorer 尚未就绪时重试一次
        _added = NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_ADD, ref d);
    }

    public void OnTaskbarCreated()
    {
        _added = false;
        Add();
    }

    /// <summary>由消息窗口的 WndProc 转发所有消息；返回 true 表示已处理。</summary>
    public bool TryHandleMessage(int msg, IntPtr wParam, IntPtr lParam)
    {
        if ((uint)msg != CallbackMessage) return false;
        int mouseMsg = (int)(lParam.ToInt64() & 0xFFFF);
        if (mouseMsg == WM_LBUTTONUP)
        {
            LeftClick?.Invoke();
        }
        else if (mouseMsg == WM_RBUTTONUP || mouseMsg == WM_CONTEXTMENU)
        {
            ShowMenu();
        }
        return true;
    }

    void ShowMenu()
    {
        if (!NativeMethods.GetCursorPos(out var pt)) return;
        var menu = NativeMethods.CreatePopupMenu();
        try
        {
            NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING | (HotzoneEnabled ? NativeMethods.MF_CHECKED : 0), 1, "启用热区");
            NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING | (AutoStartEnabled ? NativeMethods.MF_CHECKED : 0), 2, "开机自启");
            NativeMethods.AppendMenu(menu, NativeMethods.MF_SEPARATOR, 0, null);
            NativeMethods.AppendMenu(menu, NativeMethods.MF_STRING, 3, "退出");

            NativeMethods.SetForegroundWindow(_hwnd);
            int cmd = NativeMethods.TrackPopupMenuEx(
                menu,
                NativeMethods.TPM_RETURNCMD | NativeMethods.TPM_RIGHTBUTTON | NativeMethods.TPM_BOTTOMALIGN,
                pt.X, pt.Y, _hwnd, IntPtr.Zero);
            NativeMethods.PostMessage(_hwnd, 0 /* WM_NULL */, IntPtr.Zero, IntPtr.Zero);

            switch (cmd)
            {
                case 1: ToggleHotzoneRequested?.Invoke(!HotzoneEnabled); break;
                case 2: ToggleAutoStartRequested?.Invoke(!AutoStartEnabled); break;
                case 3: ExitRequested?.Invoke(); break;
            }
        }
        finally
        {
            NativeMethods.DestroyMenu(menu);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_added)
            {
                var d = MakeData();
                NativeMethods.Shell_NotifyIconW(NativeMethods.NIM_DELETE, ref d);
                _added = false;
            }
            if (_progressIcon != IntPtr.Zero) NativeMethods.DestroyIcon(_progressIcon);
            if (_hIcon != IntPtr.Zero)
            {
                NativeMethods.DestroyIcon(_hIcon);
                _hIcon = IntPtr.Zero;
            }
        }
        catch
        {
            // ignore
        }
    }
}
