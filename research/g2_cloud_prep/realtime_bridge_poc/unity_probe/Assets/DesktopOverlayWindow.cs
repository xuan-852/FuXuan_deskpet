using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

internal static class DesktopOverlayWindow
{
    private const int Style=-16, ExtendedStyle=-20;
    internal const byte KeyR=1,KeyG=2,KeyB=3;
    private const uint ColorKey=KeyR|(KeyG<<8)|(KeyB<<16);

    [Serializable, StructLayout(LayoutKind.Sequential)]
    internal struct Rect { public int left,top,right,bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct Point { public int x,y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int size; public Rect bounds,work; public uint flags; }
    [Serializable]
    internal struct Placement { public Rect window,work,monitor,anchor; public bool window_anchor,taskbar_edge; public int monitor_count; }

    [DllImport("user32.dll")] private static extern uint GetWindowLong(IntPtr h,int index);
    [DllImport("user32.dll")] private static extern uint SetWindowLong(IntPtr h,int index,uint value);
    [DllImport("user32.dll")] private static extern bool SetLayeredWindowAttributes(IntPtr h,uint key,byte alpha,uint flags);
    [DllImport("user32.dll")] private static extern bool GetLayeredWindowAttributes(IntPtr h,out uint key,out byte alpha,out uint flags);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr h,out Rect rect);
    [DllImport("user32.dll")] private static extern bool IsWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(Point point,uint flags);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr h,uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor,ref MonitorInfo info);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int index);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

    internal static bool Configure(int width,int height,out Rect bounds)
    {
        bounds=default;
        using var process=Process.GetCurrentProcess();
        IntPtr hwnd=process.MainWindowHandle;
        if (hwnd==IntPtr.Zero) return false;
        // Same Win32 shell primitives as WindowOverlay, scoped to this trial HWND.
        SetWindowLong(hwnd,Style,(GetWindowLong(hwnd,Style)&~0x00cf0000u)|0x90000000u);
        SetWindowLong(hwnd,ExtendedStyle,(GetWindowLong(hwnd,ExtendedStyle)&~0x00040000u)|0x080800a0u);
        if (!SetLayeredWindowAttributes(hwnd,ColorKey,255,1)) return false;
        if (!Place(width,height,IntPtr.Zero,false,out var current,force:true))
            return false;
        bounds=current.window;
        return GetWindowRect(hwnd,out bounds) &&
               GetLayeredWindowAttributes(hwnd,out uint key,out _,out uint flags) &&
               key==ColorKey && (flags&1)!=0 && (GetWindowLong(hwnd,Style)&0x00c00000)==0 &&
               (GetWindowLong(hwnd,ExtendedStyle)&0x00080020)==0x00080020;
    }

    internal static bool Place(int width,int height,IntPtr anchorWindow,bool taskbar,out Placement result,bool force=false)
    {
        result=default;
        using var process=Process.GetCurrentProcess();
        var hwnd=process.MainWindowHandle;
        if (hwnd==IntPtr.Zero) return false;
        // Use monitor-native coordinates, including negative virtual-desktop origins.
        var previous=SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            bool anchored=anchorWindow!=IntPtr.Zero && IsWindow(anchorWindow) && !IsIconic(anchorWindow) &&
                          GetWindowRect(anchorWindow,out result.anchor);
            if (!GetCursorPos(out var cursor)) return false;
            var monitor=anchored ? MonitorFromWindow(anchorWindow,2) : MonitorFromPoint(cursor,2);
            var info=new MonitorInfo {size=Marshal.SizeOf<MonitorInfo>()};
            if (!GetMonitorInfo(monitor,ref info)) return false;
            result.work=info.work;
            result.monitor=info.bounds;
            result.window_anchor=anchored;
            result.taskbar_edge=taskbar && !anchored;
            result.monitor_count=GetSystemMetrics(80);
            var desired=Calculate(info.bounds,info.work,result.anchor,anchored,taskbar,width,height);
            if (!GetWindowRect(hwnd,out result.window)) return false;
            if (!force && Same(result.window,desired)) return true;
            return SetWindowPos(hwnd,new IntPtr(-1),desired.left,desired.top,
                    desired.right-desired.left,desired.bottom-desired.top,force ? 0x70u : 0x10u)
                   && GetWindowRect(hwnd,out result.window);
        }
        finally { if(previous!=IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }

    internal static bool Same(Rect a,Rect b) =>
        a.left==b.left && a.top==b.top && a.right==b.right && a.bottom==b.bottom;

    internal static Rect Calculate(Rect monitor,Rect work,Rect anchor,bool anchored,bool taskbar,int w,int h)
    {
        w=Math.Min(w,work.right-work.left);
        h=Math.Min(h,work.bottom-work.top);
        int x=work.right-w-48,y=work.bottom-h-72;
        if (anchored)
        {
            x=anchor.right-w;
            y=anchor.top-h;
            if(y<work.top && anchor.bottom+h<=work.bottom) y=anchor.bottom;
        }
        else if (taskbar)
        {
            x=work.right-w-12;
            y=work.bottom-h;
            if(work.bottom==monitor.bottom)
            {
                if(work.top>monitor.top) y=work.top;
                else if(work.left>monitor.left) x=work.left;
                else if(work.right<monitor.right) x=work.right-w;
            }
        }
        x=Math.Max(work.left,Math.Min(work.right-w,x));
        y=Math.Max(work.top,Math.Min(work.bottom-h,y));
        return new Rect {left=x,top=y,right=x+w,bottom=y+h};
    }

    internal static bool CheckNegativeMonitorGeometry()
    {
        var secondary=new Rect {left=-1920,top=-180,right=0,bottom=900};
        var work=new Rect {left=-1920,top=-180,right=-48,bottom=900};
        var anchor=new Rect {left=-1240,top=620,right=-170,bottom=790};
        var dock=Calculate(secondary,work,default,false,true,960,720);
        var above=Calculate(secondary,work,anchor,true,false,960,720);
        var clipped=Calculate(secondary,work,anchor,true,false,4000,2200);
        return dock.right==-48 && above.bottom==620 && above.right==-170 && Same(clipped,work);
    }
}
