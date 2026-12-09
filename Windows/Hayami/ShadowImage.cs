//
//  ShadowImage.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

namespace Hayami;

public enum ShadowResult
{
    Done,
    /// <summary>四隅が透明＝もう影が付いている（Mac で窓を撮ったスクショなど）。二重に付けない</summary>
    AlreadyShadowed,
    Failed,
}

/// <summary>
/// スクショに、Mac で窓を撮ったときのような影を付ける（角を丸めて、ぼかした影を下に敷く）。
/// 元のファイルは書き換えない。影のまわりは透明（PNG）。ImageMagick などは使わず WPF だけで描く
/// </summary>
public static class ShadowImage
{
    /// <summary>影を付けてクリップボードへ。もう影が付いているものはそのままコピーする</summary>
    public static ShadowResult Copy(string path)
    {
        try
        {
            if (FromMarkup(path) is { } marked)
                return CopyTransparent(marked) ? ShadowResult.Done : ShadowResult.Failed;
            var image = ClipboardCopy.LoadOriented(path);
            if (image == null) return ShadowResult.Failed;
            if (HasTransparentCorners(image))
                return ClipboardCopy.CopyImage(path) ? ShadowResult.AlreadyShadowed : ShadowResult.Failed;
            return CopyBitmap(image) ? ShadowResult.Done : ShadowResult.Failed;
        }
        catch
        {
            return ShadowResult.Failed;
        }
    }

    /// <summary>
    /// 書き込みのあるファイル（.hayami.png）は、広げた余白ごとではなく、元の画像だけに影を付けて、書き込みを重ね直す。
    /// 書き込みのないふつうの画像なら null
    /// </summary>
    private static BitmapSource? FromMarkup(string path)
    {
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return null;
        if (HayamiPng.Read(File.ReadAllBytes(path)) is not { } own) return null;
        var original = ClipboardCopy.LoadOriented(new MemoryStream(own.Original));
        return original == null ? null : MarkPainter.Compose(original, own.Doc, shadow: true);
    }

    /// <summary>手元の画像（トリミングしたものなど）に影を付けてクリップボードへ</summary>
    public static bool CopyBitmap(BitmapSource image)
    {
        try
        {
            return CopyTransparent(Render(image));
        }
        catch
        {
            return false;
        }
    }

    /// <summary>まわりが透明な画像をクリップボードへ</summary>
    public static bool CopyTransparent(BitmapSource image)
    {
        try
        {
            var data = new DataObject();
            // ペイントなど透明を扱えないアプリはビットマップを読むので、そちらは白い背景で埋める（黒くならないように）。
            // ブラウザ・Office・Teams などは PNG を読むので、透明のまま貼れる
            data.SetImage(OnWhite(image));
            data.SetData("PNG", new MemoryStream(Png(image)));
            return ClipboardCopy.Set(data);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>画像を PNG で新しいファイルに保存（上書きはしない）。保存した場所、失敗したら null</summary>
    public static string? SaveNew(BitmapSource image, string original, string suffix)
    {
        try
        {
            var bytes = Png(image);
            var dest = FreeName(original, suffix);
            using var stream = new FileStream(dest, FileMode.CreateNew, FileAccess.Write);
            stream.Write(bytes);
            return dest;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>影を付けて、同じフォルダに「名前_shadow.png」として保存（同じ名前があれば「名前_shadow (2).png」）</summary>
    public static (ShadowResult Result, string? Saved) Save(string path)
    {
        try
        {
            var shadowed = FromMarkup(path);
            if (shadowed == null)
            {
                var image = ClipboardCopy.LoadOriented(path);
                if (image == null) return (ShadowResult.Failed, null);
                if (HasTransparentCorners(image)) return (ShadowResult.AlreadyShadowed, null);
                shadowed = Render(image);
            }
            var bytes = Png(shadowed);
            var dest = FreeName(path, "_shadow");
            // 上書きはしない（CreateNew）
            using (var stream = new FileStream(dest, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(bytes);
            }
            return (ShadowResult.Done, dest);
        }
        catch
        {
            return (ShadowResult.Failed, null);
        }
    }

    /// <summary>同じフォルダの「名前＋suffix.png」。同じ名前があれば「名前＋suffix (2).png」</summary>
    private static string FreeName(string path, string suffix)
    {
        var dir = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        var dest = Path.Combine(dir, stem + suffix + ".png");
        for (var n = 2; File.Exists(dest); n++) dest = Path.Combine(dir, $"{stem}{suffix} ({n}).png");
        return dest;
    }

    /// <summary>
    /// 影を付けた画像（元の画像は 1:1 のまま、まわりに影の分の透明な余白）。
    /// 高解像度の画面のスクショ（大きい画像）ほど、影・角の丸み・余白も大きくする
    /// </summary>
    /// <summary>影を付けた画像の中で、元の画像の左上が来る場所</summary>
    public static Point Offset(int w, int h)
    {
        var scale = Math.Clamp(Math.Min(w, h) / 600.0, 1.0, 2.0);
        return new Point(Math.Ceiling(30 * scale + 12 * scale + 4), Math.Ceiling(30 * scale - 12 * scale + 4));
    }

    public static BitmapSource Render(BitmapSource image)
    {
        int w = image.PixelWidth, h = image.PixelHeight;
        var scale = Math.Clamp(Math.Min(w, h) / 600.0, 1.0, 2.0);
        var blur = 30 * scale;
        var offsetY = 12 * scale;
        var radius = 8 * scale; // Windows 11 の窓の角くらい
        // 影は下へずれるので、上の余白は少なくてよい（ぼかしの広がり − ずらした分）。左右・下は今までどおり
        var (pad, top) = (Offset(w, h).X, Offset(w, h).Y);
        var body = new Rect(pad, top, w, h);

        // 影：同じ形の黒い角丸をぼかして、少し下にずらす
        var shadow = new DrawingVisual
        {
            Effect = new BlurEffect { Radius = blur, KernelType = KernelType.Gaussian, RenderingBias = RenderingBias.Quality },
        };
        using (var dc = shadow.RenderOpen())
        {
            var brush = new SolidColorBrush(Color.FromArgb(115, 0, 0, 0)); // 45%
            brush.Freeze();
            dc.DrawRoundedRectangle(brush, null, new Rect(pad, top + offsetY, w, h), radius, radius);
        }

        // 本体：角を丸めて切り抜き、縁にうっすら線（白い画面のスクショでも形がわかるように。Mac の窓の縁と同じ考え方）
        var front = new DrawingVisual();
        using (var dc = front.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(body, radius, radius));
            dc.DrawImage(image, body);
            dc.Pop();
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(40, 0, 0, 0)), 1);
            edge.Freeze();
            dc.DrawRoundedRectangle(null, edge, new Rect(pad + 0.5, top + 0.5, w - 1, h - 1), radius, radius);
        }

        var root = new ContainerVisual();
        root.Children.Add(shadow);
        root.Children.Add(front);
        var bitmap = new RenderTargetBitmap((int)(w + pad * 2), (int)(h + top + pad), 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(root);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>透明なところを白で埋めた画像（透明を扱えないアプリ向け）</summary>
    private static BitmapSource OnWhite(BitmapSource image)
    {
        var rect = new Rect(0, 0, image.PixelWidth, image.PixelHeight);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, rect);
            dc.DrawImage(image, rect);
        }
        var bitmap = new RenderTargetBitmap(image.PixelWidth, image.PixelHeight, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static byte[] Png(BitmapSource image)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>四隅がどれも（ほぼ）透明か。透明を持たない形式（JPEG・ふつうのスクショ）は false</summary>
    public static bool HasTransparentCorners(BitmapSource image)
    {
        var f = image.Format;
        if (f != PixelFormats.Bgra32 && f != PixelFormats.Pbgra32 && f != PixelFormats.Rgba64 && f != PixelFormats.Prgba64
            && f != PixelFormats.Rgba128Float && f != PixelFormats.Prgba128Float)
            return false;
        int w = image.PixelWidth, h = image.PixelHeight;
        if (w < 2 || h < 2) return false;
        var bgra = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        var pixel = new byte[4];
        foreach (var (x, y) in new[] { (0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1) })
        {
            bgra.CopyPixels(new Int32Rect(x, y, 1, 1), pixel, 4, 0);
            if (pixel[3] > 16) return false;
        }
        return true;
    }
}
