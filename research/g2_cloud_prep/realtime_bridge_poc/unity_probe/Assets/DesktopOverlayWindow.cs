using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class DesktopOverlayWindow
{
    private const int Style=-16, ExtendedStyle=-20;
    internal const byte KeyR=1,KeyG=2,KeyB=3;
    private const uint ColorKey=KeyR|(KeyG<<8)|(KeyB<<16);

    [StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int left,top,right,bottom; }

    [DllImport("user32.dll")] private static extern uint GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] private static extern uint SetWindowLong(IntPtr h,int index,uint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(uint command,uint value,out Rect rect,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h,out Rect rect);

    internal static bool Configure(int width,int height,out Rect bounds)
    {
        bounds=default;
        using var process=Process.GetCurrentProcess();
        IntPtr hwnd=process.MainWindowHandle;
        if (hwnd==IntPtr.Zero || !SystemParametersInfo(0x30,0,out var work,0)) return false;
        // Same Win32 shell primitives as WindowOverlay, scoped to this trial HWND.
        SetWindowLong(hwnd,Style,(GetWindowLong(hwnd,Style)&~0x00cf0000u)|0x90000000u);
        SetWindowLong(hwnd,ExtendedStyle,(GetWindowLong(hwnd,ExtendedStyle)&~0x00040000u)|0x080800a0u);
        if (!SetLayeredWindowAttributes(hwnd,ColorKey,255,1)) return false;
        if (!SetWindowPos(hwnd,new IntPtr(-1),work.right-width-48,work.bottom-height-72,width,height,0x70))
            return false;
        return GetWindowRect(hwnd,out bounds) &&
               GetLayeredWindowAttributes(hwnd,out uint key,out _,out uint flags) &&
               key==ColorKey && (flags&1)!=0 && (GetWindowLong(hwnd,Style)&0x00c00000)==0 &&
               (GetWindowLong(hwnd,ExtendedStyle)&0x00080020)==0x00080020;
    }
}
