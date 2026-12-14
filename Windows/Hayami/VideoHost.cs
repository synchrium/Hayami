//
//  VideoHost.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace Hayami;

/// <summary>VLC が映像を描く、黒い小さな子の窓（WPF の部品はこの上に重ねて描けない）</summary>
public sealed class VideoHost : HwndHost
{
    private IntPtr window;

    public IntPtr Window => window;

    protected override HandleRef BuildWindowCore(HandleRef parent)
    {
        window = CreateWindowEx(0, "static", "", WsChild | WsVisible | WsClipChildren | SsBlackRect,
                                0, 0, 0, 0, parent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        return new HandleRef(this, window);
    }

    /// <summary>
    /// 映像のない上下・左右の帯を黒く塗る。Hayami の窓は背景が透けるので、ふつうに黒で塗ると透けて白っぽく見える。
    /// 不透明（アルファ 255）にして塗る
    /// </summary>
    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case WmEraseBackground:
                handled = true;
                return 1;
            case WmPaint:
                var target = BeginPaint(hwnd, out var paint);
                var buffer = BeginBufferedPaint(target, ref paint.Area, BufferTopDownDib, IntPtr.Zero, out var memory);
                if (buffer != IntPtr.Zero)
                {
                    FillRect(memory, ref paint.Area, GetStockObject(BlackBrush));
                    BufferedPaintSetAlpha(buffer, IntPtr.Zero, 255);
                    EndBufferedPaint(buffer, true);
                }
                else
                {
                    FillRect(target, ref paint.Area, GetStockObject(BlackBrush));
                }
                EndPaint(hwnd, ref paint);
                handled = true;
                return IntPtr.Zero;
            default:
                return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
        window = IntPtr.Zero;
    }

    private const int WsChild = 0x40000000;
    private const int WsVisible = 0x10000000;
    private const int WsClipChildren = 0x02000000;
    private const int SsBlackRect = 0x00000004;
    private const int WmPaint = 0x000F;
    private const int WmEraseBackground = 0x0014;
    private const int BufferTopDownDib = 2;
    private const int BlackBrush = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PaintInfo
    {
        public IntPtr Context;
        public int Erase;
        public Rect Area;
        public int Restore, IncUpdate;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
    }

    [DllImport("user32.dll")] private static extern IntPtr BeginPaint(IntPtr window, out PaintInfo paint);
    [DllImport("user32.dll")] private static extern bool EndPaint(IntPtr window, ref PaintInfo paint);
    [DllImport("user32.dll")] private static extern int FillRect(IntPtr context, ref Rect area, IntPtr brush);
    [DllImport("gdi32.dll")] private static extern IntPtr GetStockObject(int index);

    [DllImport("uxtheme.dll")]
    private static extern IntPtr BeginBufferedPaint(IntPtr target, ref Rect area, int format, IntPtr parameters, out IntPtr context);
    [DllImport("uxtheme.dll")] private static extern int BufferedPaintSetAlpha(IntPtr buffer, IntPtr area, byte alpha);
    [DllImport("uxtheme.dll")] private static extern int EndBufferedPaint(IntPtr buffer, bool update);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style,
        int x, int y, int width, int height, IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    private static extern bool DestroyWindow(IntPtr window);
}
