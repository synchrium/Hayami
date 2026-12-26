//
//  ImageInfo.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>詳細の 1 行</summary>
public sealed record InfoRow(string Label, string Value);

/// <summary>詳細のまとまり（ファイル・撮影・GPS・PNG）</summary>
public sealed record InfoSection(string Title, IReadOnlyList<InfoRow> Rows);

/// <summary>画像の詳細（Mac 版の ImageLoader.info に当たる）</summary>
public sealed class ImageInfo
{
    public List<InfoSection> Sections { get; } = [];
    /// <summary>GPS があれば緯度・経度（「地図で開く」のため）</summary>
    public (double Latitude, double Longitude)? Coordinate { get; private set; }


    public static ImageInfo Load(string path)
    {
        var info = new ImageInfo();
        if (Directory.Exists(path))
        {
            // フォルダは名前・種類・日付・場所だけ
            var dir = new DirectoryInfo(path);
            var folderRows = new List<InfoRow> { new(L.T("名前"), dir.Name) };
            var folderType = TypeName(path);
            if (folderType != null) folderRows.Add(new(L.T("種類"), folderType));
            folderRows.Add(new(L.T("作成日"), dir.CreationTime.ToString("G", CultureInfo.CurrentCulture)));
            folderRows.Add(new(L.T("変更日"), dir.LastWriteTime.ToString("G", CultureInfo.CurrentCulture)));
            folderRows.Add(new(L.T("場所"), dir.Parent?.FullName ?? ""));
            info.Sections.Add(new(L.T("フォルダ"), folderRows));
            return info;
        }
        var file = new FileInfo(path);

        // ファイル
        var rows = new List<InfoRow> { new(L.T("名前"), file.Name) };
        var type = TypeName(path);
        if (type != null) rows.Add(new(L.T("種類"), type));
        rows.Add(new(L.T("ファイルの大きさ"), ByteSize(file.Length)));

        BitmapMetadata? meta = null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.OnLoad).Frames[0];
            rows.Add(new(L.T("画素"), $"{frame.PixelWidth} × {frame.PixelHeight}"));
            meta = frame.Metadata as BitmapMetadata;
        }
        catch
        {
            // 読めない画像でも、ファイルの情報は出す
        }
        rows.Add(new(L.T("作成日"), file.CreationTime.ToString("G", CultureInfo.CurrentCulture)));
        rows.Add(new(L.T("変更日"), file.LastWriteTime.ToString("G", CultureInfo.CurrentCulture)));
        rows.Add(new(L.T("場所"), file.DirectoryName ?? ""));
        info.Sections.Add(new(L.T("ファイル"), rows));

        if (new ImageItem(path, default).IsVideo)
        {
            var video = new List<InfoRow>();
            if (VideoInfo.DurationText(path) is { } length) video.Add(new(L.T("長さ"), length));
            if (VideoInfo.SizeText(path) is { } pixels) video.Add(new(L.T("画素"), pixels));
            if (video.Count > 0) info.Sections.Add(new(L.T("動画"), video));
        }

        if (meta != null)
        {
            info.AddPhoto(meta);
            info.AddGps(meta);
        }
        if (string.Equals(file.Extension, ".png", StringComparison.OrdinalIgnoreCase))
        {
            info.AddPngText(path);
        }
        return info;
    }

    /// <summary>画像の画素の大きさだけ（中身は読み解かないので速い）</summary>
    public static (int Width, int Height)? PixelSize(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.None).Frames[0];
            return (frame.PixelWidth, frame.PixelHeight);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>ステータスバーの右に出す「1280 × 752・899 KB」（フォルダは種類だけ）</summary>
    public static string? Summary(string path, bool isFolder)
    {
        if (isFolder) return TypeName(path);
        var parts = new List<string>();
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var frame = BitmapDecoder.Create(stream, BitmapCreateOptions.DelayCreation | BitmapCreateOptions.IgnoreColorProfile,
                                             BitmapCacheOption.None).Frames[0];
            parts.Add($"{frame.PixelWidth} × {frame.PixelHeight}");
        }
        catch
        {
            // 読めない画像は大きさだけ
        }
        parts.Add(ByteSize(new FileInfo(path).Length));
        return string.Join("・", parts);
    }

    // MARK: - 撮影（カメラ・スマホの写真）

    private void AddPhoto(BitmapMetadata meta)
    {
        var rows = new List<InfoRow>();
        var taken = Try(() => meta.DateTaken);
        if (!string.IsNullOrEmpty(taken)) rows.Add(new(L.T("撮影日"), taken));

        var camera = string.Join(" ", new[] { Try(() => meta.CameraManufacturer), Try(() => meta.CameraModel) }
            .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!.Trim()));
        if (camera.Length > 0) rows.Add(new(L.T("カメラ"), camera));

        if (Query(meta, "System.Photo.LensModel") is string lens && lens.Length > 0) rows.Add(new(L.T("レンズ"), lens));
        if (Number(meta, "System.Photo.FNumber") is double f && f > 0) rows.Add(new(L.T("絞り"), $"f/{f.ToString("0.#", CultureInfo.InvariantCulture)}"));
        if (Number(meta, "System.Photo.ExposureTime") is double t && t > 0)
            rows.Add(new(L.T("シャッター"), t < 1 ? $"1/{Math.Round(1 / t)} s" : $"{t.ToString("0.#", CultureInfo.InvariantCulture)} s"));
        if (Number(meta, "System.Photo.ISOSpeed") is double iso && iso > 0) rows.Add(new("ISO", $"{iso}"));
        if (Number(meta, "System.Photo.FocalLength") is double focal && focal > 0)
            rows.Add(new(L.T("焦点距離"), $"{focal.ToString("0.#", CultureInfo.InvariantCulture)} mm"));
        var software = Try(() => meta.ApplicationName);
        if (!string.IsNullOrWhiteSpace(software)) rows.Add(new(L.T("ソフト"), software.Trim()));

        if (rows.Count > 0) Sections.Add(new(L.T("撮影"), rows));
    }

    // MARK: - GPS

    private void AddGps(BitmapMetadata meta)
    {
        // 読み方は 2 通り：Windows の名前（System.GPS.*）と、JPEG の EXIF の場所をじかに
        var lat = Degrees(Query(meta, "System.GPS.Latitude")) ?? Degrees(Query(meta, "/app1/ifd/gps/{ushort=2}"));
        var lon = Degrees(Query(meta, "System.GPS.Longitude")) ?? Degrees(Query(meta, "/app1/ifd/gps/{ushort=4}"));
        if (lat == null || lon == null) return;
        var latRef = Text(Query(meta, "System.GPS.LatitudeRef")) ?? Text(Query(meta, "/app1/ifd/gps/{ushort=1}"));
        var lonRef = Text(Query(meta, "System.GPS.LongitudeRef")) ?? Text(Query(meta, "/app1/ifd/gps/{ushort=3}"));
        if (latRef?.StartsWith('S') == true) lat = -lat;
        if (lonRef?.StartsWith('W') == true) lon = -lon;
        Coordinate = (lat.Value, lon.Value);

        var rows = new List<InfoRow>
        {
            new(L.T("緯度"), lat.Value.ToString("0.000000", CultureInfo.InvariantCulture)),
            new(L.T("経度"), lon.Value.ToString("0.000000", CultureInfo.InvariantCulture)),
        };
        var alt = Degrees(Query(meta, "System.GPS.Altitude")) ?? Degrees(Query(meta, "/app1/ifd/gps/{ushort=6}"));
        if (alt is double a) rows.Add(new(L.T("高さ"), $"{Math.Round(a)} m"));
        Sections.Add(new("GPS", rows));
    }

    /// <summary>
    /// 度・分・秒の 3 つ（または 1 つ）を度にまとめる。
    /// 小数で来ることも、EXIF のままの分数（下位 32 ビットが分子・上位 32 ビットが分母）で来ることもある
    /// </summary>
    private static double? Degrees(object? value)
    {
        double[]? parts = value switch
        {
            double[] d => d,
            double d => [d],
            ulong[] r => r.Select(Rational).ToArray(),
            ulong r => [Rational(r)],
            long[] r => r.Select(x => Rational((ulong)x)).ToArray(),
            long r => [Rational((ulong)r)],
            _ => null,
        };
        if (parts == null || parts.Length == 0 || parts.Any(double.IsNaN)) return null;
        return parts.Length >= 3 ? parts[0] + parts[1] / 60 + parts[2] / 3600 : parts[0];
    }

    private static double Rational(ulong v)
    {
        var numerator = (uint)(v & 0xFFFFFFFF);
        var denominator = (uint)(v >> 32);
        return denominator == 0 ? double.NaN : (double)numerator / denominator;
    }

    private static string? Text(object? value) => value switch
    {
        string s => s,
        char[] c => new string(c),
        _ => null,
    };

    // MARK: - PNG の埋め込み情報（画像生成 AI の設定など、文字のものだけ）

    private void AddPngText(string path)
    {
        var rows = new List<InfoRow>();
        try
        {
            foreach (var (key, text) in PngText.Read(path))
            {
                if (PngText.IsOnlyTags(key, text)) continue; // タグは上に出している
                if (text.Length == 0) continue;
                // XMP（iPhone のスクリーンショットなどに入っている XML）は、読みやすい項目にする（Mac と同じ見え方）
                if (key == "XML:com.adobe.xmp") rows.AddRange(XmpRows.Read(text).Select(x => new InfoRow(x.Label, x.Value)));
                else rows.Add(new(key, text));
            }
        }
        catch
        {
            // 壊れた PNG など
        }
        if (rows.Count > 0) Sections.Add(new(L.T("PNG の情報"), rows.OrderBy(r => r.Label, StringComparer.Ordinal).ToList()));
    }

    // MARK: - 小さな道具

    private static string? Try(Func<string?> get)
    {
        try { return get(); } catch { return null; }
    }

    private static object? Query(BitmapMetadata meta, string query)
    {
        try { return meta.GetQuery(query); } catch { return null; }
    }

    private static double? Number(BitmapMetadata meta, string query) => Query(meta, query) switch
    {
        double d => d,
        float f => f,
        ushort u => u,
        uint u => u,
        int i => i,
        ushort[] { Length: > 0 } a => a[0],
        _ => null,
    };

    /// <summary>エクスプローラーと同じ書き方（「1.23 MB」など）</summary>
    private static string ByteSize(long bytes)
    {
        var sb = new StringBuilder(32);
        return StrFormatByteSizeW(bytes, sb, sb.Capacity) != IntPtr.Zero ? sb.ToString() : L.F("{0} バイト", bytes);
    }

    /// <summary>エクスプローラーに出る種類（「PNG ファイル」など）</summary>
    private static string? TypeName(string path)
    {
        var info = new SHFILEINFO();
        var attributes = Directory.Exists(path) ? 0x10u /* FILE_ATTRIBUTE_DIRECTORY */ : 0x80u /* FILE_ATTRIBUTE_NORMAL */;
        var ok = SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(),
                               0x400 /* SHGFI_TYPENAME */ | 0x10 /* SHGFI_USEFILEATTRIBUTES */);
        return ok != IntPtr.Zero && !string.IsNullOrEmpty(info.szTypeName) ? info.szTypeName : null;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr StrFormatByteSizeW(long size, StringBuilder buffer, int bufferSize);
}

/// <summary>
/// XMP（XML）から、人が読む項目だけを取り出す。Mac の詳細の欄と同じ名前（Title・Author・Software・Description・Copyright・Comment）にそろえる。
/// 知らない項目は出さない（XML そのものも出さない）
/// </summary>
public static class XmpRows
{
    private static readonly (string Ns, string Name, string Label)[] Known =
    [
        ("http://purl.org/dc/elements/1.1/", "title", "Title"),
        ("http://purl.org/dc/elements/1.1/", "creator", "Author"),
        ("http://ns.adobe.com/xap/1.0/", "CreatorTool", "Software"),
        ("http://purl.org/dc/elements/1.1/", "description", "Description"),
        ("http://purl.org/dc/elements/1.1/", "rights", "Copyright"),
        ("http://ns.adobe.com/exif/1.0/", "UserComment", "Comment"),
    ];

    public static IEnumerable<(string Label, string Value)> Read(string xml)
    {
        System.Xml.Linq.XDocument doc;
        try { doc = System.Xml.Linq.XDocument.Parse(xml); }
        catch { yield break; } // 読めない XML は出さない
        var results = new List<(string, string)>();
        foreach (var (ns, name, label) in Known)
        {
            var value = Find(doc, ns, name);
            if (!string.IsNullOrWhiteSpace(value)) results.Add((label, value));
        }
        foreach (var r in results) yield return r;
    }

    /// <summary>項目を、<c>&lt;ns:name&gt;文字&lt;/ns:name&gt;</c> と <c>ns:name="文字"</c> の両方から探す。リスト（Alt・Seq・Bag）は「, 」でつなぐ</summary>
    private static string? Find(System.Xml.Linq.XDocument doc, string ns, string name)
    {
        var element = doc.Descendants(System.Xml.Linq.XName.Get(name, ns)).FirstOrDefault();
        if (element != null)
        {
            var items = element.Descendants().Where(e => e.Name.LocalName == "li").Select(e => e.Value.Trim())
                .Where(v => v.Length > 0).ToList();
            return items.Count > 0 ? string.Join(", ", items) : element.Value.Trim();
        }
        return doc.Descendants().Select(e => e.Attribute(System.Xml.Linq.XName.Get(name, ns))?.Value).FirstOrDefault(v => v != null)?.Trim();
    }
}

/// <summary>PNG の tEXt・zTXt・iTXt を読む（WPF の仕組みでは一覧にしにくいので、じかに読む）</summary>
public static class PngText
{
    private static readonly byte[] Signature = [137, 80, 78, 71, 13, 10, 26, 10];

    public static IEnumerable<(string Key, string Text)> Read(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new BinaryReader(stream);
        if (!reader.ReadBytes(8).AsSpan().SequenceEqual(Signature)) yield break;

        var latin1 = Encoding.Latin1;
        while (stream.Position + 8 <= stream.Length)
        {
            var length = BigEndian(reader.ReadBytes(4));
            var type = Encoding.ASCII.GetString(reader.ReadBytes(4));
            if (length < 0 || stream.Position + length + 4 > stream.Length) yield break;
            if (type == "IEND") yield break;
            if (type is not ("tEXt" or "zTXt" or "iTXt"))
            {
                stream.Seek(length + 4, SeekOrigin.Current); // 中身と CRC を飛ばす
                continue;
            }
            var data = reader.ReadBytes(length);
            stream.Seek(4, SeekOrigin.Current); // CRC

            var zero = Array.IndexOf(data, (byte)0);
            if (zero <= 0) continue;
            var key = latin1.GetString(data, 0, zero);
            string? text = null;
            try
            {
                switch (type)
                {
                    case "tEXt":
                        text = latin1.GetString(data, zero + 1, data.Length - zero - 1);
                        break;
                    case "zTXt": // キーワード \0 圧縮方式 圧縮した文字
                        text = latin1.GetString(Inflate(data, zero + 2));
                        break;
                    case "iTXt": // キーワード \0 圧縮あり 圧縮方式 言語 \0 訳したキーワード \0 文字（UTF-8）
                        var compressed = data[zero + 1] == 1;
                        var p = Array.IndexOf(data, (byte)0, zero + 3);
                        if (p < 0) break;
                        p = Array.IndexOf(data, (byte)0, p + 1);
                        if (p < 0) break;
                        var bytes = compressed ? Inflate(data, p + 1) : data[(p + 1)..];
                        text = Encoding.UTF8.GetString(bytes);
                        break;
                }
            }
            catch
            {
                // この 1 つだけ読めなかった
            }
            if (text != null) yield return (key, text);
        }
    }

    /// <summary>Hayami が付けたタグだけの情報か（ほかに失う情報はない）</summary>
    public static bool IsOnlyTags(string key, string text)
    {
        try { return key == PhotoTags.PngKey && PhotoTags.WithoutTags(Encoding.UTF8.GetBytes(text)) == null; }
        catch { return false; }
    }

    private static byte[] Inflate(byte[] data, int offset)
    {
        using var input = new MemoryStream(data, offset, data.Length - offset);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        z.CopyTo(output);
        return output.ToArray();
    }

    private static int BigEndian(byte[] b) => b.Length < 4 ? -1 : (b[0] << 24) | (b[1] << 16) | (b[2] << 8) | b[3];
}
