//
//  Thumbnails.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Hayami;

/// <summary>
/// 縮小画像を後ろで作る。最後に頼まれたものから作る（スクロールした先の、いま見えているタイルが先）。
/// エクスプローラーの縮小画像の仕組みは STA のスレッドで呼ぶのが安全なので、専用のスレッドを使う
/// </summary>
public sealed class ThumbnailLoader
{
    public static readonly ThumbnailLoader Shared = new();

    private sealed record Request(string Path, int Size, Func<bool> StillWanted, Action<BitmapSource?, bool> Done);

    private readonly ConcurrentStack<Request> requests = new();
    private readonly SemaphoreSlim signal = new(0);
    private readonly Dispatcher dispatcher = Application.Current.Dispatcher;

    private ThumbnailLoader()
    {
        for (var i = 0; i < 2; i++)
        {
            var thread = new Thread(Run) { IsBackground = true, Name = $"Thumbnail {i}" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    /// <summary>done(画像, 飛ばしたか) は画面のスレッドで呼ばれる</summary>
    public void Enqueue(string path, int size, Func<bool> stillWanted, Action<BitmapSource?, bool> done)
    {
        requests.Push(new Request(path, size, stillWanted, done));
        signal.Release();
    }

    private void Run()
    {
        while (true)
        {
            signal.Wait();
            if (!requests.TryPop(out var r)) continue;
            // スクロールで見えなくなったタイルの分は作らない
            if (!r.StillWanted())
            {
                dispatcher.BeginInvoke(() => r.Done(null, true));
                continue;
            }
            var image = ShellThumbnail.Get(r.Path, r.Size)
                        ?? (Directory.Exists(r.Path) ? null : DecodedThumbnail.Get(r.Path, r.Size));
            dispatcher.BeginInvoke(() => r.Done(image, false));
        }
    }
}

/// <summary>エクスプローラーと同じ縮小画像（作り置きがあればそれを使うので速い）</summary>
public static class ShellThumbnail
{
    public static BitmapSource? Get(string path, int size)
    {
        IShellItemImageFactory? factory = null;
        var hbitmap = IntPtr.Zero;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
            // フォルダは、中身をのぞかせた絵だと透明な部分が黒くなるので、ふつうのフォルダのアイコンにする
            var flags = Directory.Exists(path) ? SIIGBF_ICONONLY : SIIGBF_THUMBNAILONLY;
            var hr = factory.GetImage(new SIZE { cx = size, cy = size }, flags, out hbitmap);
            if (hr != 0 || hbitmap == IntPtr.Zero) return null;
            return ToBitmapSource(hbitmap);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (hbitmap != IntPtr.Zero) DeleteObject(hbitmap);
            if (factory != null) Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>HBITMAP を、透明な部分も保ったまま WPF の画像に</summary>
    private static BitmapSource? ToBitmapSource(IntPtr hbitmap)
    {
        if (GetObject(hbitmap, Marshal.SizeOf<BITMAP>(), out var bm) == 0) return null;
        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        if (w <= 0 || h <= 0) return null;

        // 高さを負にすると、上の行から順に受け取れる
        var info = new BITMAPINFOHEADER
        {
            biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = w, biHeight = -h,
            biPlanes = 1, biBitCount = 32, biCompression = 0,
        };
        var pixels = new byte[w * h * 4];
        var hdc = GetDC(IntPtr.Zero);
        try
        {
            if (GetDIBits(hdc, hbitmap, 0, (uint)h, pixels, ref info, 0) == 0) return null;
        }
        finally
        {
            ReleaseDC(IntPtr.Zero, hdc);
        }

        // JPEG などは透明度が全部 0 で来ることがあるので、そのときは透明度を使わない
        var hasAlpha = false;
        for (var i = 3; i < pixels.Length; i += 4)
        {
            if (pixels[i] != 0) { hasAlpha = true; break; }
        }
        var image = BitmapSource.Create(w, h, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32,
                                        null, pixels, w * 4);
        image.Freeze();
        return image;
    }

    private const int SIIGBF_ICONONLY = 0x04;
    private const int SIIGBF_THUMBNAILONLY = 0x08;

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP
    {
        public int bmType, bmWidth, bmHeight, bmWidthBytes;
        public ushort bmPlanes, bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER
    {
        public int biSize, biWidth, biHeight;
        public ushort biPlanes, biBitCount;
        public int biCompression, biSizeImage, biXPelsPerMeter, biYPelsPerMeter, biClrUsed, biClrImportant;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string path, IntPtr bindContext, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory factory);

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll")] private static extern int GetObject(IntPtr obj, int size, out BITMAP bitmap);
    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hdc, IntPtr hbitmap, uint start, uint lines, [Out] byte[] bits,
                                        ref BITMAPINFOHEADER info, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
}

/// <summary>エクスプローラーの仕組みで作れなかったときの予備：画像を縮めて読む</summary>
public static class DecodedThumbnail
{
    public static BitmapSource? Get(string path, int size)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                                              FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.None).Frames[0];
            int w = frame.PixelWidth, h = frame.PixelHeight;
            stream.Position = 0;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource = stream;
            // 縦横の比を保つため、長いほうだけ指定する
            if (w >= h) image.DecodePixelWidth = Math.Min(size, w);
            else image.DecodePixelHeight = Math.Min(size, h);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch
        {
            return null;
        }
    }
}
