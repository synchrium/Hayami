//
//  DragImage.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ComTypes = System.Runtime.InteropServices.ComTypes;

namespace Hayami;

/// <summary>
/// ドラッグ中にマウスについてくる絵（縮小画像を重ねたもの）。
/// エクスプローラーと同じ仕組み（IDragSourceHelper）に絵を渡すと、ほかのアプリの上でも出る
/// </summary>
public static class DragImage
{
    /// <summary>うまくいかなくてもドラッグそのものはできるので、失敗は無視する</summary>
    public static void Attach(DataObject data, IReadOnlyList<BitmapSource> thumbnails, double dpiScale)
    {
        if (thumbnails.Count == 0) return;
        var hbitmap = IntPtr.Zero;
        try
        {
            var image = Compose(thumbnails, dpiScale);
            hbitmap = ToHBitmap(image);
            if (hbitmap == IntPtr.Zero) return;
            var helper = (IDragSourceHelper)Activator.CreateInstance(
                Type.GetTypeFromCLSID(new Guid("4657278A-411B-11D2-839A-00C04FD918D0"))!)!;
            var shdi = new SHDRAGIMAGE
            {
                sizeDragImage = new SIZE { cx = image.PixelWidth, cy = image.PixelHeight },
                ptOffset = new POINT { x = image.PixelWidth / 2, y = image.PixelHeight / 2 },
                hbmpDragImage = hbitmap,
                crColorKey = unchecked((int)0xFFFFFFFF), // 色を透明にしない（透明度はそのまま使う）
            };
            helper.InitializeFromBitmap(ref shdi, data);
            hbitmap = IntPtr.Zero; // 渡した絵は helper が持つ
            Marshal.ReleaseComObject(helper);
        }
        catch
        {
            // 絵がなくてもドラッグはできる
        }
        finally
        {
            if (hbitmap != IntPtr.Zero) DeleteObject(hbitmap);
        }
    }

    /// <summary>重ねて見せる（たくさんあっても 5 枚ぶんまでずらす。Mac 版と同じ）</summary>
    private static BitmapSource Compose(IReadOnlyList<BitmapSource> thumbnails, double dpiScale)
    {
        const double side = 120, shift = 6;
        var count = Math.Min(thumbnails.Count, 6);
        var extent = side + shift * (count - 1);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // 奥から順に描いて、先頭（つかんだもの）をいちばん手前に
            for (var i = count - 1; i >= 0; i--)
            {
                var t = thumbnails[i];
                var scale = Math.Min(side / t.Width, side / t.Height);
                double w = t.Width * scale, h = t.Height * scale;
                var x = (side - w) / 2 + shift * i;
                var y = (side - h) / 2 + shift * i;
                dc.DrawImage(t, new Rect(x, y, w, h));
            }
        }
        var px = (int)Math.Ceiling(extent * dpiScale);
        var bitmap = new RenderTargetBitmap(px, px, 96 * dpiScale, 96 * dpiScale, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>透明度つきの 32 ビットの HBITMAP（上の行から）</summary>
    private static IntPtr ToHBitmap(BitmapSource image)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var pixels = new byte[w * h * 4];
        image.CopyPixels(pixels, w * 4, 0);
        var info = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h,
            biPlanes = 1, biBitCount = 32, biCompression = 0,
        };
        var hbitmap = CreateDIBSection(IntPtr.Zero, ref info, 0, out var bits, IntPtr.Zero, 0);
        if (hbitmap == IntPtr.Zero || bits == IntPtr.Zero) return IntPtr.Zero;
        Marshal.Copy(pixels, 0, bits, pixels.Length);
        return hbitmap;
    }

    [ComImport, Guid("DE5BF786-477A-11D2-839D-00C04FD918D0"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDragSourceHelper
    {
        void InitializeFromBitmap(ref SHDRAGIMAGE drag, [MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject data);
        void InitializeFromWindow(IntPtr hwnd, ref POINT pt, [MarshalAs(UnmanagedType.Interface)] ComTypes.IDataObject data);
    }

    [StructLayout(LayoutKind.Sequential)] private struct SIZE { public int cx, cy; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int x, y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SHDRAGIMAGE
    {
        public SIZE sizeDragImage;
        public POINT ptOffset;
        public IntPtr hbmpDragImage;
        public int crColorKey;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateDIBSection(IntPtr hdc, ref BITMAPINFOHEADER info, uint usage, out IntPtr bits,
                                                  IntPtr section, uint offset);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
}
