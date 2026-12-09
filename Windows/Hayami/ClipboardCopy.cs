//
//  ClipboardCopy.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Collections.Specialized;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>クリップボードに入れる 3 つの形（TUI 版 tilev の y / Y / c に当たる）</summary>
public static class ClipboardCopy
{
    /// <summary>
    /// 画像そのもの。ほかのアプリに貼ると画像になる（縮小画像ではなく元の画像）。
    /// ブラウザ・Slack・Office などは PNG を、ペイントなどはビットマップを受け取るので両方入れる
    /// </summary>
    public static bool CopyImage(string path)
    {
        try
        {
            var image = LoadOriented(path);
            if (image == null) return false;
            var data = new DataObject();
            data.SetImage(image);
            data.SetData("PNG", new MemoryStream(PngBytes(path, image)));
            return Set(data);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>手元で作った画像（トリミングしたものなど）。CopyImage と同じく PNG とビットマップの両方を入れる</summary>
    public static bool CopyBitmap(BitmapSource image)
    {
        try
        {
            var data = new DataObject();
            data.SetImage(image);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            var stream = new MemoryStream();
            encoder.Save(stream);
            stream.Position = 0;
            data.SetData("PNG", stream);
            return Set(data);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>ファイル。エクスプローラーに貼ると複製、メール・チャットでは添付になる（エクスプローラーの Ctrl+C と同じ）</summary>
    public static bool CopyFiles(IEnumerable<string> paths)
    {
        var list = new StringCollection();
        // Hayami の書き込みは、元の画像などを外した写しを渡す
        var shared = paths.Select(HayamiPng.ForSharing).ToList();
        if (shared.Any(p => p == null)) return false;
        list.AddRange(shared.OfType<string>().ToArray());
        var data = new DataObject();
        data.SetFileDropList(list);
        // 貼ったときに「移動」ではなく「コピー」になるように（エクスプローラーと同じ 5 ＝ コピー＋リンク）
        data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(5)));
        return Set(data);
    }

    /// <summary>パス。何枚かなら 1 行に 1 つ（Mac 版と同じく " " では囲まない）</summary>
    public static bool CopyPaths(IEnumerable<string> paths)
    {
        var data = new DataObject();
        data.SetText(string.Join("\r\n", paths));
        return Set(data);
    }

    /// <summary>ほかのアプリがクリップボードを使っている最中だと失敗するので、何回かやり直す</summary>
    internal static bool Set(DataObject data)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Clipboard.SetDataObject(data, copy: true);
                return true;
            }
            catch (COMException)
            {
                Thread.Sleep(50);
            }
        }
        return false;
    }

    /// <summary>PNG ならファイルのまま、ほかの形式は PNG にして入れる</summary>
    private static byte[] PngBytes(string path, BitmapSource image)
    {
        if (string.Equals(Path.GetExtension(path), ".png", StringComparison.OrdinalIgnoreCase))
            return HayamiPng.Strip(File.ReadAllBytes(path));
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(image));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>元の大きさの画像。スマホの写真などは EXIF の向きに合わせて回す</summary>
    public static BitmapSource? LoadOriented(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return LoadOriented(stream);
    }

    public static BitmapSource? LoadOriented(Stream stream)
    {
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        BitmapSource image = frame;
        var angle = Orientation(frame) switch
        {
            3 => 180,
            6 => 90,
            8 => 270,
            _ => 0,
        };
        if (angle != 0) image = new TransformedBitmap(image, new RotateTransform(angle));
        image.Freeze();
        return image;
    }

    private static int Orientation(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata meta)
            {
                foreach (var query in new[] { "/app1/ifd/{ushort=274}", "System.Photo.Orientation" })
                {
                    if (meta.ContainsQuery(query) && meta.GetQuery(query) is ushort value) return value;
                }
            }
        }
        catch
        {
            // 向きの情報がない・読めない形式
        }
        return 1;
    }
}
