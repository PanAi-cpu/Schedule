using System.Runtime.InteropServices;
using System.Text;

namespace TodayPanel.Native;

/// <summary>
/// 全屏 / 游戏 / 演示模式检测（进入热区时即时判定，不轮询）：
/// - 以 Shell 的 SHQueryUserNotificationState 为准（QUNS_BUSY / QUNS_RUNNING_D3D_FULL_SCREEN / QUNS_PRESENTATION_MODE），
///   它覆盖 F11 全屏、独占全屏游戏与演示模式，也不会把“无边框最大化”的普通窗口误判为全屏；
/// - 仅当 Shell 查询失败时，退回几何判断（前台窗口覆盖整个主屏，排除桌面/任务栏外壳）。
/// </summary>
public static class FullscreenWatcher
{
    public static bool IsBlockingFullscreen()
    {
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out int q) == 0)
            {
                // 2 = QUNS_BUSY, 3 = QUNS_RUNNING_D3D_FULL_SCREEN, 4 = QUNS_PRESENTATION_MODE
                return q == 2 || q == 3 || q == 4;
            }

            var fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && NativeMethods.IsWindowVisible(fg))
            {
                var cls = new StringBuilder(128);
                NativeMethods.GetClassName(fg, cls, cls.Capacity);
                var name = cls.ToString();
                if (name is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd"
                    or "MultitaskingViewFrame" or "ForegroundStaging") return false;

                var mi = new NativeMethods.MONITORINFO { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFO>() };
                var mon = NativeMethods.MonitorFromWindow(fg, NativeMethods.MONITOR_DEFAULTTOPRIMARY);
                if (NativeMethods.GetMonitorInfo(mon, ref mi) && NativeMethods.GetWindowRect(fg, out var r))
                {
                    if (r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                        r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom)
                        return true;
                }
            }
        }
        catch
        {
            // 检测失败时按“不拦截”处理
        }
        return false;
    }
}
