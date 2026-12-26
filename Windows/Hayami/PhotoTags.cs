//
//  PhotoTags.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Globalization;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Hayami;

/// <summary>1 枚を書き換えた記録（Ctrl+Z で元のバイト列に戻すため）。Before・After は XMP（なければ null）</summary>
public sealed record TagChange(string Path, byte[]? Before, byte[]? After, IReadOnlyList<string> Tags);

/// <summary>
/// 写真（JPEG・PNG）の中のタグ。標準の XMP の dc:subject に入れるので、Mac 版の Hayami やほかのソフトからも読める。
/// 画像は作り直さない。ファイルの中の XMP の部分だけを差し替え、残りは 1 バイトも変えない。
/// 画面の部品には触らないので、どこでも試せる
/// </summary>
public static class PhotoTags
{
    public enum Reason { Unsupported, Broken, TooLarge, Changed, NotWritable }

    public sealed class Failure(Reason reason) : Exception(reason.ToString())
    {
        public Reason Reason { get; } = reason;
    }

    /// <summary>タグを書き込める形式か</summary>
    public static bool CanTag(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".jpg" or ".jpeg" or ".jpe" or ".jfif" or ".png";

    // MARK: - 読む

    /// <summary>タグを読む。頭の部分だけを読むので速い。読めない形式・タグなしは空</summary>
    public static IReadOnlyList<string> Read(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return HeadXmp(stream) is { } xmp ? TagsIn(xmp) : [];
        }
        catch
        {
            return [];
        }
    }

    /// <summary>画像の本体が始まる前までをたどって、XMP を探す</summary>
    private static byte[]? HeadXmp(Stream stream)
    {
        byte[] Bytes(long at, int count)
        {
            stream.Seek(at, SeekOrigin.Begin);
            var buffer = new byte[count];
            var got = stream.ReadAtLeast(buffer, count, throwOnEndOfStream: false);
            return got == count ? buffer : buffer[..got];
        }
        var head = Bytes(0, 8);
        if (head.AsSpan().SequenceEqual(PngSignature))
        {
            long at = 8;
            for (var i = 0; i < 4096; i++)
            {
                var h = Bytes(at, 8 + PngKeyword.Length);
                if (h.Length < 8) return null;
                var length = Be32(h, 0);
                var type = h.AsSpan(4, 4);
                if (type.SequenceEqual("IDAT"u8) || type.SequenceEqual("IEND"u8)) return null;
                if (type.SequenceEqual("iTXt"u8) && h.AsSpan(8).SequenceEqual(PngKeyword) && length < 16 << 20)
                    return PngBody(Bytes(at + 8, (int)length));
                at += length + 12;
            }
            return null;
        }
        if (head.Length < 4 || head[0] != 0xFF || head[1] != 0xD8) return null;
        long place = 2;
        for (var i = 0; i < 4096; i++)
        {
            var h = Bytes(place, 4 + JpegHeader.Length);
            if (h.Length < 4 || h[0] != 0xFF) return null;
            if (h[1] == 0xFF) { place++; continue; } // 詰めもの
            if (h[1] is 0xDA or 0xD9) return null;
            var length = h[2] << 8 | h[3];
            if (length < 2) return null;
            if (h[1] == 0xE1 && h.AsSpan(4).SequenceEqual(JpegHeader))
                return Bytes(place + 4 + JpegHeader.Length, length - 2 - JpegHeader.Length);
            place += length + 2;
        }
        return null;
    }

    // MARK: - 書く

    /// <summary>タグを足す・外す。変わらなければ null</summary>
    public static TagChange? Update(string path, IReadOnlyList<string> add, IReadOnlyList<string> remove) =>
        Rewrite(path, old => Edited(old, add, remove));

    /// <summary>タグを全部外す。もともとなければ null</summary>
    public static TagChange? RemoveAll(string path) => Rewrite(path, WithoutTags);

    /// <summary>タグを全部外した XMP。タグのほかに何もなければ null</summary>
    public static byte[]? WithoutTags(byte[]? xmp) => Edited(xmp, [], xmp == null ? [] : TagsIn(xmp));

    public static byte[]? Edited(byte[]? old, IReadOnlyList<string> add, IReadOnlyList<string> remove)
    {
        var current = old == null ? [] : TagsIn(old);
        var next = current.Where(t => !remove.Contains(t)).ToList();
        foreach (var tag in add) if (!next.Contains(tag)) next.Add(tag);
        return next.SequenceEqual(current) ? old : Packet(old, next);
    }

    /// <summary>書いたときの形のままなら、書く前の XMP に戻す（ほかで変わっていたら何もしない）</summary>
    public static TagChange? Revert(TagChange change) => Rewrite(change.Path, old =>
        Same(old, change.After) ? change.Before : throw new Failure(Reason.Changed));

    private static TagChange? Rewrite(string original, Func<byte[]?, byte[]?> edit)
    {
        var path = new FileInfo(original).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? original;
        var info = new FileInfo(path);
        if (!info.Exists || info.IsReadOnly) throw new Failure(Reason.NotWritable);
        var (size, created, modified) = (info.Length, info.CreationTimeUtc, info.LastWriteTimeUtc);
        byte[] source;
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete))
        {
            source = new byte[stream.Length];
            stream.ReadExactly(source);
        }
        if (Transform(source, edit) is not { } made) return null;

        // 同じフォルダに書いてから入れ替える（途中で止まっても、元の写真は壊れない）
        var temp = Path.Combine(Path.GetDirectoryName(path)!, $".hayami-{Guid.NewGuid():N}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            {
                stream.Write(made.Bytes);
                stream.Flush(flushToDisk: true);
            }
            if (!File.ReadAllBytes(temp).AsSpan().SequenceEqual(made.Bytes)) throw new Failure(Reason.Broken);
            // 日付も元のまま（変わると、並び順が変わってしまう）
            File.SetCreationTimeUtc(temp, created);
            File.SetLastWriteTimeUtc(temp, modified);
            info.Refresh();
            if (!info.Exists || info.Length != size || info.LastWriteTimeUtc != modified)
                throw new Failure(Reason.Changed); // 読んでから今までに、ほかで変わった
            Swap(temp, path);
        }
        finally
        {
            // 入れ替えたあとは、もうない。元の写真が見当たらないときは、消さずに残す
            if (File.Exists(path)) try { File.Delete(temp); } catch { /* 一覧には出ない */ }
        }
        return new TagChange(original, made.Before, made.After, made.After == null ? [] : TagsIn(made.After));
    }

    /// <summary>
    /// temp を path の中身にする。File.Replace は、権限やファイルに付いた情報を元のまま残す。
    /// 使えない場所（一部の NAS・USB メモリ）では、ふつうの上書きの移動にする
    /// </summary>
    private static void Swap(string temp, string path)
    {
        for (var tries = 0; ; tries++)
        {
            try
            {
                File.Replace(temp, path, null);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or PlatformNotSupportedException)
            {
                // まれに「元が消えて、新しいほうだけ残る」形で失敗するので、そのときは名前を付け直す
                if (!File.Exists(path) && File.Exists(temp))
                {
                    File.Move(temp, path);
                    return;
                }
                // 0x20・0x21：ほかのソフト（ウイルス対策・検索の索引など）が一瞬つかんでいる
                if ((e.HResult & 0xFFFF) is 0x20 or 0x21 && tries < 8)
                {
                    Thread.Sleep(60);
                    continue;
                }
                if (e is UnauthorizedAccessException || (e.HResult & 0xFFFF) is 0x20 or 0x21) throw new Failure(Reason.NotWritable);
                File.Move(temp, path, overwrite: true);
                return;
            }
        }
    }

    /// <summary>中身を書き換えたもの。変わらなければ null。タグの部分のほかが元と違ってしまうときは失敗にする</summary>
    public static (byte[] Bytes, byte[]? Before, byte[]? After)? Transform(byte[] source, Func<byte[]?, byte[]?> edit)
    {
        var file = new Container(source);
        var old = file.Xmp;
        var made = edit(old);
        if (Same(old, made)) return null;
        var result = file.Replacing(made);
        // 確かめ：タグの部分を元に戻すと、元のファイルと完全に同じになること
        var check = new Container(result);
        if (!Same(check.Xmp, made) || !check.Replacing(old, file.Start).AsSpan().SequenceEqual(source)) throw new Failure(Reason.Broken);
        return (result, old, made);
    }

    /// <summary>タグ（XMP）のほかが同じか。書き込みの元の写真に、あとからタグを付けても同じ写真とみなすため</summary>
    public static bool SameExceptTags(byte[] a, byte[] b)
    {
        if (a.AsSpan().SequenceEqual(b)) return true;
        try
        {
            return new Container(a).Replacing(null).AsSpan().SequenceEqual(new Container(b).Replacing(null));
        }
        catch
        {
            return false;
        }
    }

    private static bool Same(byte[]? a, byte[]? b) => a == null || b == null ? a == b : a.AsSpan().SequenceEqual(b);

    // MARK: - ファイルの形（XMP の場所を見つけて、そこだけ差し替える）

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    public const string PngKey = "XML:com.adobe.xmp";
    private static readonly byte[] PngKeyword = Encoding.ASCII.GetBytes(PngKey + "\0");
    private static readonly byte[] JpegHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();

    private static long Be32(byte[] b, int at) => (long)b[at] << 24 | (long)b[at + 1] << 16 | (long)b[at + 2] << 8 | b[at + 3];
    private static byte[] Bytes32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    /// <summary>PNG の iTXt の中身から、文字の部分を取り出す</summary>
    private static byte[] PngBody(byte[] body)
    {
        var i = PngKeyword.Length;
        if (body.Length < i + 2) throw new Failure(Reason.Broken);
        if (body[i] != 0) throw new Failure(Reason.Unsupported); // 圧縮されたもの
        i += 2;
        for (var n = 0; n < 2; n++) // 言語と、訳した名前
        {
            var end = Array.IndexOf(body, (byte)0, i);
            if (end < 0) throw new Failure(Reason.Broken);
            i = end + 1;
        }
        return body[i..];
    }

    private sealed class Container
    {
        private readonly byte[] bytes;
        private readonly bool isPng;
        /// <summary>XMP の入った区切り全体の場所（なければ Start が −1）</summary>
        private int start = -1, end;
        public byte[]? Xmp { get; private set; }
        public int? Start => start < 0 ? null : start;
        /// <summary>新しく入れるときの場所</summary>
        private int insertAt;
        /// <summary>複数の画像が入った JPEG（iPhone の HDR など）の、ほかの画像の場所の表</summary>
        private int? mpf;

        public Container(byte[] b)
        {
            bytes = b;
            isPng = b.AsSpan().StartsWith(PngSignature);
            if (isPng) ScanPng(); else ScanJpeg();
        }

        private void ScanPng()
        {
            var i = 8;
            var ended = false;
            while (i + 12 <= bytes.Length)
            {
                var size = Be32(bytes, i);
                if (i + 12 + size > bytes.Length) throw new Failure(Reason.Broken);
                var length = (int)size;
                var type = bytes.AsSpan(i + 4, 4);
                if (type.SequenceEqual("IHDR"u8)) insertAt = i + 12 + length;
                if (type.SequenceEqual("iTXt"u8) && bytes.AsSpan(i + 8, length).StartsWith(PngKeyword))
                {
                    if (Xmp != null) throw new Failure(Reason.Unsupported);
                    Xmp = PngBody(bytes[(i + 8)..(i + 8 + length)]);
                    (start, end) = (i, i + 12 + length);
                }
                i += 12 + length;
                if (type.SequenceEqual("IEND"u8)) { ended = true; break; }
            }
            if (!ended || insertAt == 0) throw new Failure(Reason.Broken);
        }

        private void ScanJpeg()
        {
            if (bytes.Length <= 4 || bytes[0] != 0xFF || bytes[1] != 0xD8) throw new Failure(Reason.Unsupported);
            var i = 2;
            var leading = true;
            insertAt = 2;
            while (true)
            {
                if (i + 4 > bytes.Length || bytes[i] != 0xFF) throw new Failure(Reason.Broken);
                var marker = bytes[i + 1];
                if (marker == 0xFF) { i++; continue; }
                if (marker == 0xDA) return; // ここから先は画像の本体
                if (marker is 0xD9 or 0x00) throw new Failure(Reason.Broken);
                int length = bytes[i + 2] << 8 | bytes[i + 3], next = i + 2 + length;
                if (length < 2 || next > bytes.Length) throw new Failure(Reason.Broken);
                var body = bytes.AsSpan((i + 4)..next);
                if (marker == 0xE1 && body.StartsWith(JpegHeader))
                {
                    if (Xmp != null) throw new Failure(Reason.Unsupported);
                    Xmp = body[JpegHeader.Length..].ToArray();
                    (start, end) = (i, next);
                    leading = false;
                }
                else if (marker == 0xE2 && body.StartsWith("MPF\0"u8))
                {
                    mpf = i + 8;
                    leading = false;
                }
                else if (leading && (marker == 0xE0 || (marker == 0xE1 && body.StartsWith("Exif"u8)))) insertAt = next; // JFIF と EXIF のすぐあと
                else leading = false;
                i = next;
            }
        }

        /// <summary>XMP を差し替える（null なら外す）。place は、外したものを元の場所に戻すとき</summary>
        public byte[] Replacing(byte[]? xmp, int? place = null)
        {
            var from = start < 0 ? place ?? insertAt : start;
            var to = start < 0 ? from : end;
            byte[] segment = [];
            if (xmp != null && isPng)
            {
                byte[] typed = [.. "iTXt"u8, .. PngKeyword, 0, 0, 0, 0, .. xmp];
                segment = [.. Bytes32((uint)typed.Length - 4), .. typed, .. Bytes32(Crc(typed))];
            }
            else if (xmp != null)
            {
                var length = 2 + JpegHeader.Length + xmp.Length;
                if (length > 0xFFFF) throw new Failure(Reason.TooLarge);
                segment = [0xFF, 0xE1, (byte)(length >> 8), (byte)length, .. JpegHeader, .. xmp];
            }
            byte[] result = [.. bytes.AsSpan(0, from), .. segment, .. bytes.AsSpan(to)];
            if (mpf is { } at) ShiftMpf(result, at, segment.Length - (to - from), from < at);
            return result;
        }

        /// <summary>長さが変わった分だけ、ほかの画像の場所の表を直す（表の位置から数えるので、表より後ろで変わったときだけ場所がずれる）</summary>
        private static void ShiftMpf(byte[] result, int old, int delta, bool xmpFirst)
        {
            if (delta == 0) return;
            long origin = xmpFirst ? old + delta : old;
            if (origin + 8 > result.Length) throw new Failure(Reason.Broken);
            var little = result[origin] == 0x49;
            long Get(long at, int n)
            {
                if (at < 0 || at + n > result.Length) throw new Failure(Reason.Broken);
                long v = 0;
                for (var k = 0; k < n; k++) v = v << 8 | result[at + (little ? n - 1 - k : k)];
                return v;
            }
            void Put(long at, long v)
            {
                if (v is < 0 or > 0xFFFF_FFFF) throw new Failure(Reason.Broken);
                for (var k = 0; k < 4; k++) result[at + (little ? k : 3 - k)] = (byte)(v >> (8 * k));
            }
            var ifd = origin + Get(origin + 4, 4);
            var entries = Get(ifd, 2);
            for (long n = 0; n < entries; n++)
            {
                var entry = ifd + 2 + n * 12;
                if (Get(entry, 2) != 0xB002) continue;
                var table = origin + Get(entry + 8, 4);
                var images = Get(entry + 4, 4) / 16;
                for (long k = 0; k < images; k++)
                {
                    long size = Get(table + k * 16 + 4, 4), offset = Get(table + k * 16 + 8, 4);
                    if (offset == 0) Put(table + k * 16 + 4, size + delta); // 1 枚目（この画像）の大きさ
                    else if (!xmpFirst) Put(table + k * 16 + 8, offset + delta);
                }
            }
        }
    }

    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(byte[] data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    // MARK: - XMP の中のタグ

    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";

    private static XDocument Parse(byte[] xmp)
    {
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(xmp); }
        catch (ArgumentException) { throw new Failure(Reason.Unsupported); }
        // 後ろの詰めもの（空白や 0）は読まない
        text = text.Trim(' ', '\t', '\r', '\n', '\0', '\uFEFF');
        try
        {
            using var reader = XmlReader.Create(new StringReader(text),
                new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            throw new Failure(Reason.Broken);
        }
    }

    private static List<XElement> Descriptions(XDocument doc)
    {
        if (doc.Root is not { } root) return [];
        var top = root.Name.LocalName == "RDF" ? [root] : root.Elements(Rdf + "RDF");
        return top.Elements(Rdf + "Description").ToList();
    }

    public static IReadOnlyList<string> TagsIn(byte[] xmp)
    {
        var found = new List<string>();
        foreach (var li in Descriptions(Parse(xmp)).Elements(Dc + "subject").Elements().Elements(Rdf + "li"))
        {
            var tag = Clean(li.Value);
            if (tag.Length > 0 && !found.Contains(tag)) found.Add(tag);
        }
        return found;
    }

    /// <summary>前後の空白を取り、改行などを空白にし、文字の形をそろえる（Mac と Windows で同じタグが別のものにならないように）</summary>
    public static string Clean(string tag)
    {
        var flat = new string(tag.Select(c => char.IsControl(c) || char.GetUnicodeCategory(c) is UnicodeCategory.Format
            or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator ? ' ' : c).ToArray());
        try { flat = flat.Normalize(NormalizationForm.FormC); }
        catch (ArgumentException) { return ""; } // 片方だけの文字（絵文字の半分など）
        var info = new StringInfo(flat.Trim());
        return info.LengthInTextElements > 100 ? info.SubstringByTextElements(0, 100) : info.String;
    }

    /// <summary>タグを入れた XMP。ほかの情報はそのまま残す。タグだけの XMP からタグが全部なくなったら null（元の「XMP なし」に戻す）</summary>
    private static byte[]? Packet(byte[]? old, List<string> tags)
    {
        XElement Subject() => new(Dc + "subject", new XAttribute(XNamespace.Xmlns + "dc", Dc.NamespaceName),
            new XElement(Rdf + "Bag", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                tags.Select(t => new XElement(Rdf + "li", t))));
        XDocument doc;
        if (old == null)
        {
            if (tags.Count == 0) return null;
            XNamespace x = "adobe:ns:meta/";
            doc = new XDocument(
                new XProcessingInstruction("xpacket", "begin=\"\uFEFF\" id=\"W5M0MpCehiHzreSzNTczkc9d\""),
                new XElement(x + "xmpmeta", new XAttribute(XNamespace.Xmlns + "x", x.NamespaceName),
                    new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf.NamespaceName),
                        new XElement(Rdf + "Description", new XAttribute(Rdf + "about", ""), Subject()))),
                new XProcessingInstruction("xpacket", "end=\"w\""));
        }
        else
        {
            doc = Parse(old);
            var all = Descriptions(doc);
            if (all.Count == 0) throw new Failure(Reason.Unsupported);
            var home = all[0];
            foreach (var d in all)
            {
                foreach (var s in d.Elements(Dc + "subject").ToList())
                {
                    s.Remove();
                    home = d;
                }
            }
            if (tags.Count > 0) home.Add(Subject());
            else if (all.All(d => d.Nodes().All(n => n is XText t && string.IsNullOrWhiteSpace(t.Value))
                                  && d.Attributes().All(a => a.IsNamespaceDeclaration || a.Name.LocalName == "about"))) return null;
        }
        using var stream = new MemoryStream();
        try
        {
            using var writer = XmlWriter.Create(stream, new XmlWriterSettings
            {
                OmitXmlDeclaration = true, Encoding = new UTF8Encoding(false), NewLineHandling = NewLineHandling.Entitize,
            });
            doc.WriteTo(writer);
        }
        catch (ArgumentException)
        {
            throw new Failure(Reason.Unsupported); // XML に入れられない文字
        }
        var result = stream.ToArray();
        return TagsIn(result).SequenceEqual(tags) ? result : throw new Failure(Reason.Broken);
    }
}

/// <summary>一度読んだタグを覚えておく（大きさと日付が変わっていなければ読み直さない）</summary>
public static class TagCache
{
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (long Size, DateTime Modified, IReadOnlyList<string> Tags)>
        Known = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>OneDrive などで、中身がまだこの PC にない（読むとダウンロードが始まる）</summary>
    private const FileAttributes NotHere = FileAttributes.Offline | (FileAttributes)0x40000 | (FileAttributes)0x400000;

    public static IReadOnlyList<string> Tags(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || (info.Attributes & NotHere) != 0) return [];
            if (Known.TryGetValue(path, out var hit) && hit.Size == info.Length && hit.Modified == info.LastWriteTimeUtc) return hit.Tags;
            var tags = PhotoTags.Read(path);
            Known[path] = (info.Length, info.LastWriteTimeUtc, tags);
            return tags;
        }
        catch
        {
            return [];
        }
    }

    /// <summary>タグの付いているものだけを返す。4 つずつ並べて読む</summary>
    public static Dictionary<string, IReadOnlyList<string>> Tags(IReadOnlyList<string> paths, CancellationToken cancel)
    {
        var found = new System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyList<string>>(StringComparer.OrdinalIgnoreCase);
        Parallel.ForEach(paths, new ParallelOptions { MaxDegreeOfParallelism = 4 }, (path, state) =>
        {
            if (cancel.IsCancellationRequested) { state.Stop(); return; }
            if (Tags(path) is { Count: > 0 } tags) found[path] = tags;
        });
        return new(found, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>タグを書いたあと（日付は変えないので、自分で忘れる）</summary>
    public static void Forget(string path) => Known.TryRemove(path, out _);
    public static void Clear() => Known.Clear();
}
