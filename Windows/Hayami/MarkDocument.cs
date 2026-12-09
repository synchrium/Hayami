//
//  MarkDocument.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hayami;

public enum MarkKind { Number, Rect, Ellipse, Arrow, Text }

/// <summary>番号の種類（1 2 3・A B C・a b c・ア イ ウ）。番号そのものは何番目か（1 から）で持つ</summary>
public static class Numbering
{
    private const string Kana = "アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヲン";

    public static int Max(int style) => style switch { 1 or 2 => 26, 3 => Kana.Length, _ => 99 };

    public static string Label(int style, int n)
    {
        n = Math.Clamp(n, 1, Max(style));
        return style switch
        {
            1 => ((char)('A' + n - 1)).ToString(),
            2 => ((char)('a' + n - 1)).ToString(),
            3 => Kana[n - 1].ToString(),
            _ => n.ToString(),
        };
    }
}

/// <summary>書き込み 1 つ。座標は元の画像の画素（画像の外は負の値や、画像より大きい値）</summary>
public sealed class Mark
{
    public MarkKind Kind { get; set; }
    /// <summary>番号は中心、文字は左上、四角・丸は片方の角、矢印は根元</summary>
    public double X1 { get; set; }
    public double Y1 { get; set; }
    /// <summary>四角・丸はもう片方の角、矢印は先</summary>
    public double X2 { get; set; }
    public double Y2 { get; set; }
    public int Color { get; set; }
    /// <summary>0 小・1 中・2 大</summary>
    public int Size { get; set; } = 1;
    public string Text { get; set; } = "";
    public int Number { get; set; }
    /// <summary>番号の種類（Numbering）</summary>
    public int Style { get; set; }
    public bool Dashed { get; set; }
    /// <summary>白いふちを付けない（四角・丸・矢印・文字）</summary>
    public bool NoEdge { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsLine => Kind is MarkKind.Rect or MarkKind.Ellipse or MarkKind.Arrow;

    public Mark Clone() => (Mark)MemberwiseClone();
}

/// <summary>書き込み全部。unit は線や文字の太さの基準（元の画像の画素で）</summary>
public sealed class MarkDocument
{
    public int Version { get; set; } = 2;
    /// <summary>元の画像を右へ 90° ずつ回した回数（書き込みの座標は回した後のもの）</summary>
    public int Rotation { get; set; }
    public bool Shadow { get; set; }
    public double Unit { get; set; } = 1;
    public List<Mark> Marks { get; set; } = [];

    public string ToJson() => JsonSerializer.Serialize(this);
    public static MarkDocument? FromJson(string json)
    {
        var doc = JsonSerializer.Deserialize<MarkDocument>(json);
        if (doc is { Version: < 2 })
        {
            // 線の太さを 1 段太くしたので、前の版の線は 1 段下げて同じ見た目に
            foreach (var m in doc.Marks.Where(m => m.IsLine)) m.Size = Math.Max(0, m.Size - 1);
            doc.Version = 2;
        }
        return doc;
    }
}

/// <summary>書き込みを描く（編集中の画面と、書き出す画像で同じものを使う）</summary>
public static class MarkPainter
{
    /// <summary>保存したファイルは番号で覚えるので、順番は変えない（帯での並びは XAML で）</summary>
    public static readonly Color[] Colors =
    [
        Color.FromRgb(0xE5, 0x1C, 0x23), // 0 赤
        Color.FromRgb(0x15, 0x65, 0xC0), // 1 青
        Color.FromRgb(0x21, 0x21, 0x21), // 2 黒
        Color.FromRgb(0xF5, 0x7C, 0x00), // 3 オレンジ
        Color.FromRgb(0xFF, 0xD6, 0x00), // 4 黄
        Color.FromRgb(0x2E, 0x7D, 0x32), // 5 緑
        Color.FromRgb(0x03, 0x9B, 0xE5), // 6 水色
        Color.FromRgb(0x7B, 0x1F, 0xA2), // 7 紫
    ];

    private const int Yellow = 4;

    /// <summary>ふちの色。黄色は白いふちだと見えないので、濃い色に</summary>
    private static Brush Halo(int color) => color == Yellow ? Fill(2) : Brushes.White;

    private static readonly Typeface Font = new(new FontFamily("Yu Gothic UI, Meiryo, Segoe UI"),
        FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);

    private static Brush Fill(int color)
    {
        var b = new SolidColorBrush(Colors[Math.Clamp(color, 0, Colors.Length - 1)]);
        b.Freeze();
        return b;
    }

    private static Pen Line(Brush brush, double width)
    {
        var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static double Stroke(Mark m, double unit) => new[] { 3.5, 6.0, 9.0 }[Math.Clamp(m.Size, 0, 2)] * unit;
    private static double FontSize(Mark m, double unit) => new[] { 14.0, 20.0, 30.0 }[Math.Clamp(m.Size, 0, 2)] * unit;
    public static double NumberRadius(Mark m, double unit) => new[] { 11.0, 15.0, 22.0 }[Math.Clamp(m.Size, 0, 2)] * unit;

    private static FormattedText Format(string text, double size, Brush brush) =>
        new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Font, size, brush, 1.0);

    public static Rect Box(Mark m) => new(new Point(m.X1, m.Y1), new Point(m.X2, m.Y2));

    /// <summary>描いたものが収まる範囲（白いふちの分も含む）</summary>
    public static Rect Bounds(Mark m, double unit)
    {
        Rect r;
        switch (m.Kind)
        {
            case MarkKind.Number:
                var n = NumberRadius(m, unit);
                r = new Rect(m.X1 - n, m.Y1 - n, n * 2, n * 2);
                break;
            case MarkKind.Text:
                var t = Format(m.Text, FontSize(m, unit), Brushes.Black);
                r = new Rect(m.X1, m.Y1, Math.Max(t.Width, 1), Math.Max(t.Height, 1));
                break;
            default:
                r = Box(m);
                break;
        }
        var pad = m.Kind == MarkKind.Arrow ? Stroke(m, unit) * 3 : Stroke(m, unit) + 2 * unit;
        r.Inflate(pad, pad);
        return r;
    }

    public static void Draw(DrawingContext dc, Mark m, double unit)
    {
        var brush = Fill(m.Color);
        var width = Stroke(m, unit);
        var halo = m.NoEdge ? Brushes.Transparent : Halo(m.Color); // ふつうは、どんな画像の上でも見えるようにふちを付ける
        switch (m.Kind)
        {
            case MarkKind.Rect:
                DrawOutline(dc, new RectangleGeometry(Box(m), 3 * unit, 3 * unit), brush, halo, width, unit, m.Dashed);
                break;

            case MarkKind.Ellipse:
                DrawOutline(dc, new EllipseGeometry(Box(m)), brush, halo, width, unit, m.Dashed);
                break;

            case MarkKind.Arrow:
                var arrow = ArrowShape(new Point(m.X1, m.Y1), new Point(m.X2, m.Y2), width, m.Dashed);
                if (arrow == null) break;
                dc.DrawGeometry(null, Line(halo, 3 * unit), arrow);
                dc.DrawGeometry(brush, null, arrow);
                break;

            case MarkKind.Number:
                DrawNumber(dc, m, unit);
                break;

            case MarkKind.Text:
                var text = Format(m.Text, FontSize(m, unit), brush);
                var shape = text.BuildGeometry(new Point(m.X1, m.Y1));
                dc.DrawGeometry(null, Line(halo, 4 * unit), shape);
                dc.DrawGeometry(brush, null, shape);
                break;
        }
    }

    private static Pen Dashes(Brush brush, double width) =>
        new(brush, width) { DashStyle = new DashStyle([2.4, 1.6], 0), DashCap = PenLineCap.Flat };

    /// <summary>四角・丸の線（点線は、線の形を塗りにしてからふちを付ける）</summary>
    private static void DrawOutline(DrawingContext dc, Geometry shape, Brush brush, Brush halo, double width, double unit, bool dashed)
    {
        if (dashed)
        {
            var dashes = shape.GetWidenedPathGeometry(Dashes(brush, width));
            dc.DrawGeometry(null, Line(halo, 2.5 * unit), dashes);
            dc.DrawGeometry(brush, null, dashes);
            return;
        }
        dc.DrawGeometry(null, Line(halo, width + 2.5 * unit), shape);
        dc.DrawGeometry(null, Line(brush, width), shape);
    }

    private static void DrawNumber(DrawingContext dc, Mark m, double unit)
    {
        var radius = NumberRadius(m, unit);
        var at = new Point(m.X1, m.Y1);
        dc.DrawEllipse(Fill(m.Color), Line(Halo(m.Color), 2 * unit), at, radius, radius);
        var label = Numbering.Label(m.Style, m.Number);
        var digits = Format(label, radius * (label.Length < 2 ? 1.35 : 1.1), m.Color == Yellow ? Fill(2) : Brushes.White);
        // 字の見た目の真ん中が円の真ん中に来るように
        var ink = digits.BuildGeometry(new Point(0, 0)).Bounds;
        if (!ink.IsEmpty)
            dc.DrawText(digits, new Point(at.X - ink.X - ink.Width / 2, at.Y - ink.Y - ink.Height / 2));
    }

    /// <summary>根元が細く、先に三角の付いた矢印。点線は、点線の軸に三角</summary>
    private static Geometry? ArrowShape(Point from, Point to, double width, bool dashed)
    {
        var v = to - from;
        var length = v.Length;
        if (length < 1) return null;
        v.Normalize();
        var side = new Vector(-v.Y, v.X);
        var head = Math.Min(width * 5, length * 0.6);
        var neck = to - v * head;
        Point[] points = dashed
            ? [neck + side * head * 0.5, to, neck - side * head * 0.5]
            :
            [
                from + side * width * 0.3, neck + side * width * 0.75, neck + side * head * 0.5, to,
                neck - side * head * 0.5, neck - side * width * 0.75, from - side * width * 0.3,
            ];
        var figure = new PathFigure { StartPoint = points[0], IsClosed = true };
        foreach (var p in points.Skip(1)) figure.Segments.Add(new LineSegment(p, true));
        var g = new PathGeometry([figure]);
        if (!dashed) return g;
        var shaft = new LineGeometry(from, neck).GetWidenedPathGeometry(Dashes(Brushes.Black, width));
        return Geometry.Combine(shaft, g, GeometryCombineMode.Union, null);
    }

    /// <summary>右へ 90° × times 回した画像</summary>
    public static BitmapSource Rotated(BitmapSource image, int times)
    {
        if (times % 4 == 0) return image;
        var turned = new TransformedBitmap(image, new RotateTransform(90 * (times % 4)));
        turned.Freeze();
        return turned;
    }

    /// <summary>書き込みの場所を、画像と一緒に右へ 90° × times 回す（番号と文字は立てたまま）</summary>
    public static void Rotate(MarkDocument doc, int width, int height, int times)
    {
        if (doc.Rotation % 2 != 0) (width, height) = (height, width); // いまの向きの大きさ
        for (var i = 0; i < (times % 4 + 4) % 4; i++)
        {
            foreach (var m in doc.Marks)
            {
                if (m.Kind == MarkKind.Text)
                {
                    var box = Bounds(m, doc.Unit);
                    double cx = box.X + box.Width / 2, cy = box.Y + box.Height / 2;
                    m.X1 += height - cy - cx;
                    m.Y1 += cx - cy;
                    continue;
                }
                (m.X1, m.Y1) = (height - m.Y1, m.X1);
                (m.X2, m.Y2) = (height - m.Y2, m.X2);
            }
            (width, height) = (height, width);
            doc.Rotation = (doc.Rotation + 1) % 4;
        }
    }

    /// <summary>
    /// 画像と書き込みを 1 枚に。はみ出した分だけキャンバスを広げる（まわりは透明）。
    /// shadow なら画像に影を付けて、その上に書き込む
    /// </summary>
    public static BitmapSource Compose(BitmapSource image, MarkDocument doc, bool shadow)
    {
        image = Rotated(image, doc.Rotation);
        int w = image.PixelWidth, h = image.PixelHeight;
        if (shadow && ShadowImage.HasTransparentCorners(image)) shadow = false; // もう影が付いている画像
        var baseImage = shadow ? ShadowImage.Render(image) : image;
        var offset = shadow ? ShadowImage.Offset(w, h) : new Point(0, 0);
        var baseRect = new Rect(-offset.X, -offset.Y, baseImage.PixelWidth, baseImage.PixelHeight);
        var all = baseRect;
        foreach (var m in doc.Marks) all.Union(Bounds(m, doc.Unit));
        double left = Math.Floor(all.Left), top = Math.Floor(all.Top);
        var width = (int)(Math.Ceiling(all.Right) - left);
        var height = (int)(Math.Ceiling(all.Bottom) - top);

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-left, -top));
            dc.DrawImage(baseImage, baseRect);
            foreach (var m in doc.Marks) Draw(dc, m, doc.Unit);
            dc.Pop();
        }
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}

/// <summary>
/// 「名前.hayami.png」：ふつうの PNG（合成した画像）の中に、書き込みと元の画像をしまう。
/// ほかのアプリでは合成した画像として開け、Hayami では書き込みを直せる。
/// コピー・ドラッグでほかのアプリへ渡すときは、しまった分を外す（Strip）
/// </summary>
public static class HayamiPng
{
    public const string Suffix = ".hayami.png";

    /// <summary>補助・独自・予約・「画像を直したら捨ててよい」の順の大文字小文字（PNG の決まり）</summary>
    private static readonly byte[] ChunkType = "haYM"u8.ToArray();
    private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    public static bool HasSuffix(string path) =>
        System.Text.RegularExpressions.Regex.IsMatch(path, @"\.hayami( \(\d+\))?\.png$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>チャンク（開始位置・全体の長さ・独自のチャンクか）を順に</summary>
    private static IEnumerable<(int Start, int Length, bool Ours)> Chunks(byte[] png)
    {
        if (png.Length < 8 || !png.AsSpan(0, 8).SequenceEqual(Signature)) yield break;
        var at = 8;
        while (at + 12 <= png.Length)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at, 4));
            if (size > png.Length - at - 12) yield break;
            var total = (int)size + 12;
            yield return (at, total, png.AsSpan(at + 4, 4).SequenceEqual(ChunkType));
            at += total;
        }
    }

    /// <summary>しまってある書き込みと元の画像。Hayami のファイルでなければ null</summary>
    public static (MarkDocument Doc, byte[] Original)? Read(byte[] png)
    {
        try
        {
            foreach (var (start, length, ours) in Chunks(png))
            {
                if (!ours) continue;
                var data = png.AsSpan(start + 8, length - 12);
                var jsonLength = (int)BinaryPrimitives.ReadUInt32BigEndian(data[..4]);
                var json = System.Text.Encoding.UTF8.GetString(data.Slice(4, jsonLength));
                var doc = MarkDocument.FromJson(json);
                return doc == null ? null : (doc, data[(4 + jsonLength)..].ToArray());
            }
        }
        catch
        {
            // 壊れていたら、ふつうの画像として扱う
        }
        return null;
    }

    /// <summary>しまってある分を外した、画像だけの PNG（ほかのアプリへ渡す用）</summary>
    public static byte[] Strip(byte[] png)
    {
        var ours = Chunks(png).Where(c => c.Ours).ToList();
        if (ours.Count == 0) return png;
        using var result = new MemoryStream();
        var at = 0;
        foreach (var c in ours)
        {
            result.Write(png, at, c.Start - at);
            at = c.Start + c.Length;
        }
        result.Write(png, at, png.Length - at);
        return result.ToArray();
    }

    /// <summary>合成した画像に、書き込みと元の画像をしまった PNG</summary>
    public static byte[] Build(BitmapSource composed, MarkDocument doc, byte[] original)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(composed));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        var png = stream.ToArray();

        var json = System.Text.Encoding.UTF8.GetBytes(doc.ToJson());
        var chunk = new byte[12 + 4 + json.Length + original.Length];
        var span = chunk.AsSpan();
        BinaryPrimitives.WriteUInt32BigEndian(span, (uint)(4 + json.Length + original.Length));
        ChunkType.CopyTo(span[4..]);
        BinaryPrimitives.WriteUInt32BigEndian(span[8..], (uint)json.Length);
        json.CopyTo(span[12..]);
        original.CopyTo(span[(12 + json.Length)..]);
        BinaryPrimitives.WriteUInt32BigEndian(span[^4..], Crc(span[4..^4]));

        var end = Chunks(png).Last().Start; // IEND の前に入れる
        var result = new byte[png.Length + chunk.Length];
        png.AsSpan(0, end).CopyTo(result);
        chunk.CopyTo(result.AsSpan(end));
        png.AsSpan(end).CopyTo(result.AsSpan(end + chunk.Length));
        return result;
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    /// <summary>しまってある分があるか。中身は読まずに、見出しだけをたどる</summary>
    public static bool HasData(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        Span<byte> head = stackalloc byte[8];
        if (stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) < 8 || !head.SequenceEqual(Signature)) return false;
        while (stream.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8)
        {
            if (head[4..].SequenceEqual(ChunkType)) return true;
            stream.Seek(BinaryPrimitives.ReadUInt32BigEndian(head) + 4L, SeekOrigin.Current);
        }
        return false;
    }

    /// <summary>
    /// ほかのアプリへ渡すファイル。Hayami のファイルなら、画像だけにした写しを一時フォルダーに作って返す。
    /// 作れなければ null（元の画像が入ったまま渡さない）
    /// </summary>
    public static string? ForSharing(string path)
    {
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return path;
        try
        {
            if (!HasData(path)) return path;
            var stripped = Strip(File.ReadAllBytes(path));
            var name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(path), @"\.hayami(?=( \(\d+\))?\.png$)", "",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            // 同じ名前でも混ざらないように、元の場所ごとにフォルダーを分ける
            var key = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(path.ToLowerInvariant())))[..12];
            var dir = Path.Combine(Path.GetTempPath(), "Hayami", key);
            Directory.CreateDirectory(dir);
            var dest = Path.Combine(dir, name);
            File.WriteAllBytes(dest, stripped);
            return dest;
        }
        catch
        {
            return null;
        }
    }
}
