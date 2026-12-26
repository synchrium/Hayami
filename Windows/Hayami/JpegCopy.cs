//
//  JpegCopy.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>HEIC などを JPEG に変える（元のファイルは変えない）。撮影日・カメラ・位置情報などは引き継ぐ</summary>
public static class JpegCopy
{
    /// <param name="Path">できた JPEG。だめなら null</param>
    /// <param name="Already">もう JPEG だった（変え直すと画質が落ちるので、そのまま）</param>
    /// <param name="HasGps">位置情報が入っている</param>
    /// <param name="InfoLost">引き継げなかった情報がある</param>
    public sealed record Result(string? Path, bool Already = false, bool HasGps = false, bool InfoLost = false);

    public static bool IsJpeg(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".jfif";

    /// <summary>同じフォルダに「名前.jpg」で保存（同じ名前があれば「名前 (2).jpg」）</summary>
    public static Result Save(string path) => IsJpeg(path)
        ? new(null, Already: true)
        : Make(path, bytes =>
        {
            var dir = Path.GetDirectoryName(path) ?? ".";
            var stem = Path.GetFileNameWithoutExtension(path);
            for (var n = 1; ; n++)
            {
                var dest = Path.Combine(dir, n == 1 ? stem + ".jpg" : $"{stem} ({n}).jpg");
                if (File.Exists(dest)) continue;
                using (var stream = new FileStream(dest, FileMode.CreateNew, FileAccess.Write)) stream.Write(bytes); // 上書きはしない
                // PNG に付けていたタグも引き継ぐ
                try { if (PhotoTags.Read(path) is { Count: > 0 } tags) PhotoTags.Update(dest, tags, []); }
                catch { /* 写真はできているので、そのまま */ }
                return dest;
            }
        });

    /// <summary>貼り付け用に、一時フォルダに作る。もう JPEG なら元のファイルをそのまま使う</summary>
    public static Result ForClipboard(string path) => IsJpeg(path)
        ? new(path, Already: true)
        : Make(path, bytes =>
        {
            var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..12];
            var dir = Path.Combine(Path.GetTempPath(), "Hayami", key);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, Path.GetFileNameWithoutExtension(path) + ".jpg");
            File.WriteAllBytes(dest, bytes);
            return dest;
        });

    private static Result Make(string path, Func<byte[], string> write)
    {
        try
        {
            var image = ClipboardCopy.LoadOriented(path);
            if (image == null) return new(null);
            var jpeg = Encode(image, Profile(path));
            var exif = PhotoExif.Read(File.ReadAllBytes(path));
            var gps = false;
            var lost = Path.GetExtension(path).ToLowerInvariant() is ".tif" or ".tiff" or ".jxr" or ".wdp" || HasPngText(path);
            if (exif != null)
            {
                if (PhotoExif.Insert(jpeg, exif, image.PixelWidth, image.PixelHeight) is { } full)
                {
                    jpeg = full;
                    gps = PhotoExif.HasGps(exif);
                }
                else lost = true;
            }
            var dest = write(jpeg);
            try
            {
                // 並び順が元の写真の隣になるように、ファイルの日付もそろえる
                File.SetCreationTimeUtc(dest, File.GetCreationTimeUtc(path));
                File.SetLastWriteTimeUtc(dest, File.GetLastWriteTimeUtc(path));
            }
            catch
            {
                // 日付を変えられない場所
            }
            return new(dest, HasGps: gps, InfoLost: lost);
        }
        catch
        {
            return new(null);
        }
    }

    private static bool HasPngText(string path)
    {
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return false;
        try { return PngText.Read(path).Any(x => x.Text.Length > 0 && !PngText.IsOnlyTags(x.Key, x.Text)); } catch { return false; }
    }

    /// <summary>色の決まり（iPhone の写真は Display P3）。ないと色がくすむので、JPEG にも入れる</summary>
    private static System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? Profile(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).ColorContexts;
        }
        catch
        {
            return null;
        }
    }

    private static byte[] Encode(BitmapSource image, System.Collections.ObjectModel.ReadOnlyCollection<ColorContext>? profile)
    {
        var flat = OnWhite(image);
        if (profile is { Count: > 0 })
        {
            try
            {
                return Encode(BitmapFrame.Create(flat, null, null, profile));
            }
            catch
            {
                // 入れられない色の決まりなら、なしで
            }
        }
        return Encode(BitmapFrame.Create(flat));
    }

    private static byte[] Encode(BitmapFrame frame)
    {
        var encoder = new JpegBitmapEncoder { QualityLevel = 92 };
        encoder.Frames.Add(frame);
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>JPEG は透明を持てないので、透明なところを白に（そのままだと黒くなる）</summary>
    private static BitmapSource OnWhite(BitmapSource image)
    {
        var source = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
        int w = source.PixelWidth, h = source.PixelHeight, stride = checked((w * 3 + 3) / 4 * 4);
        var row = new byte[checked(w * 4)];
        var all = new byte[checked(stride * h)];
        for (var y = 0; y < h; y++)
        {
            source.CopyPixels(new System.Windows.Int32Rect(0, y, w, 1), row, row.Length, 0);
            for (int x = 0, i = 0, o = y * stride; x < w; x++, i += 4, o += 3)
            {
                int a = row[i + 3];
                for (var c = 0; c < 3; c++) all[o + c] = (byte)((row[i + c] * a + 255 * (255 - a) + 127) / 255);
            }
        }
        var result = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr24, null, all, stride);
        result.Freeze();
        return result;
    }
}
