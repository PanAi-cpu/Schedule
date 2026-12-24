using System.Runtime.InteropServices;

namespace TodayPanel.Native;

/// <summary>
/// 毛玻璃：SetWindowCompositionAttribute(ACCENT_ENABLE_ACRYLICBLURBEHIND)。
/// 不可用/失败时调用方降级为纯色半透明。
/// </summary>
public static class Acrylic
{
    public static bool TryEnable(IntPtr hwnd, bool dark)
    {
        try
        {
            uint tint = dark ? Abgr(0xCC, 0x20, 0x21, 0x24) : Abgr(0xCC, 0xF6, 0xF6, 0xF8);
            return Set(hwnd, 4 /* ACCENT_ENABLE_ACRYLICBLURBEHIND */, tint);
        }
        catch
        {
            return false;
        }
    }

    public static void Disable(IntPtr hwnd)
    {
        try { Set(hwnd, 0 /* ACCENT_DISABLED */, 0); } catch { /* ignore */ }
    }

    static bool Set(IntPtr hwnd, int state, uint gradientColor)
    {
        var accent = new NativeMethods.AccentPolicy
        {
            AccentState = state,
            AccentFlags = 2,
            GradientColor = gradientColor,
            AnimationId = 0,
        };
        int size = Marshal.SizeOf<NativeMethods.AccentPolicy>();
        IntPtr ptr = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, ptr, false);
            var data = new NativeMethods.WINDOWCOMPOSITIONATTRIBDATA { Attribute = 19 /* WCA_ACCENT_POLICY */, Data = ptr, Size = size };
            return NativeMethods.SetWindowCompositionAttribute(hwnd, ref data) != 0;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    static uint Abgr(byte a, byte r, byte g, byte b)
        => ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;
}
