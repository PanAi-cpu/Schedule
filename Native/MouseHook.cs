using System.Runtime.InteropServices;
using System.Windows;
using TodayPanel.Services;

namespace TodayPanel.Native;

/// <summary>
/// WH_MOUSE_LL 全局低层鼠标钩子：只观察、不拦截。
/// 回调里只做坐标计算与计时器启停，绝不阻塞（系统有 LowLevelHooksTimeout）。
/// </summary>
public sealed class MouseHook : IDisposable
{
    readonly NativeMethods.HookProc _proc;
    IntPtr _hook;

    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>鼠标移动（屏幕物理像素）</summary>
    public event Action<Point>? MouseMove;
    public event Action<Point>? LeftReleased;

    public MouseHook()
    {
        _proc = HookCallback;
    }

    public bool Install()
    {
        if (_hook != IntPtr.Zero) return true;
        _hook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _proc, NativeMethods.GetModuleHandle(null), 0);
        if (_hook == IntPtr.Zero) Diag.Log("hook install failed: " + Marshal.GetLastWin32Error());
        return _hook != IntPtr.Zero;
    }

    public void Uninstall()
    {
        if (_hook == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
    }

    IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        const int LeftButtonUp = 0x0202;
        if (nCode >= 0 && wParam.ToInt64() is NativeMethods.WM_MOUSEMOVE or LeftButtonUp)
        {
            var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);
            var point = new Point(data.pt.X, data.pt.Y);
            if (wParam.ToInt64() == LeftButtonUp) LeftReleased?.Invoke(point);
            else MouseMove?.Invoke(point);
        }
        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose() => Uninstall();
}
