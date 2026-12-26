//
//  PhotoExif.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Hayami;

/// <summary>
/// 写真の撮影情報（EXIF：撮影日・カメラ・レンズ・位置情報など）を、中身を変えずに JPEG へ移す。
/// 画面の部品には触らないので、どこでも試せる
/// </summary>
public static class PhotoExif
{
    /// <summary>JPEG の 1 つの区画に入る大きさ（65535 − 長さの 2 − "Exif\0\0" の 6）</summary>
    private const int Limit = 65527;

    /// <summary>ファイルの中の EXIF（TIFF の形）。なければ null。HEIC・HEIF・AVIF・PNG・WebP に対応</summary>
    public static byte[]? Read(byte[] file)
    {
        try
        {
            if (Is(file, 0, "\x89PNG")) return FromPng(file);
            if (Is(file, 0, "RIFF") && Is(file, 8, "WEBP")) return FromWebP(file);
            if (Is(file, 4, "ftyp")) return FromHeif(file);
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            // 壊れたファイル
        }
        return null;
    }

    /// <summary>
    /// JPEG に EXIF を入れる。画素はもう正しい向きに回してあるので、向きは「そのまま」に、大きさは今の画素に直す。
    /// 入れられなければ null
    /// </summary>
    public static byte[]? Insert(byte[] jpeg, byte[] exif, int width, int height)
    {
        if (jpeg.Length < 4 || jpeg[0] != 0xFF || jpeg[1] != 0xD8 || exif.Length > Limit) return null;
        var tiff = (byte[])exif.Clone();
        try
        {
            if (!Fix(tiff, width, height)) return null;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return null;
        }
        // JFIF（APP0）があれば、その後ろへ
        var at = 2;
        if (jpeg[2] == 0xFF && jpeg[3] == 0xE0) at = 4 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4));
        var head = new byte[10];
        head[0] = 0xFF;
        head[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(head.AsSpan(2), (ushort)(tiff.Length + 8));
        Encoding.ASCII.GetBytes("Exif").CopyTo(head, 4);
        return [.. jpeg.AsSpan(0, at), .. head, .. tiff, .. jpeg.AsSpan(at)];
    }

    /// <summary>位置情報（緯度）が入っているか</summary>
    public static bool HasGps(byte[] tiff)
    {
        try
        {
            if (!Header(tiff, out var little, out var ifd)) return false;
            var gps = Entry(tiff, little, ifd, 0x8825);
            return gps >= 0 && Entry(tiff, little, (int)U32(tiff, gps + 8, little), 2) >= 0;
        }
        catch (Exception e) when (e is ArgumentException or IndexOutOfRangeException or OverflowException)
        {
            return false;
        }
    }

    // MARK: - TIFF の形

    private static bool Header(byte[] t, out bool little, out int ifd)
    {
        little = Is(t, 0, "II");
        ifd = 0;
        if (!little && !Is(t, 0, "MM")) return false;
        if (U16(t, 2, little) != 42) return false;
        ifd = checked((int)U32(t, 4, little));
        return ifd >= 8 && ifd < t.Length;
    }

    private static bool Fix(byte[] t, int width, int height)
    {
        if (!Header(t, out var little, out var ifd)) return false;
        SetNumber(t, little, Entry(t, little, ifd, 0x0112), 1); // 向き
        var exif = Entry(t, little, ifd, 0x8769);
        if (exif >= 0)
        {
            var sub = checked((int)U32(t, exif + 8, little));
            SetNumber(t, little, Entry(t, little, sub, 0xA002), width);
            SetNumber(t, little, Entry(t, little, sub, 0xA003), height);
        }
        // 中の縮小画像は、回す前の向きのままなので使わせない
        var next = ifd + 2 + U16(t, ifd, little) * 12;
        t.AsSpan(next, 4).Clear();
        return true;
    }

    /// <summary>IFD の中の、その番号の項目の場所（なければ −1）</summary>
    private static int Entry(byte[] t, bool little, int ifd, int tag)
    {
        var count = U16(t, ifd, little);
        for (var i = 0; i < count; i++)
        {
            var at = ifd + 2 + i * 12;
            if (U16(t, at, little) == tag) return at;
        }
        return -1;
    }

    private static void SetNumber(byte[] t, bool little, int entry, int value)
    {
        if (entry < 0) return;
        var span = t.AsSpan(entry + 8, 4);
        switch (U16(t, entry + 2, little))
        {
            case 3 when value <= ushort.MaxValue:
                span.Clear();
                if (little) BinaryPrimitives.WriteUInt16LittleEndian(span, (ushort)value);
                else BinaryPrimitives.WriteUInt16BigEndian(span, (ushort)value);
                break;
            case 4:
                if (little) BinaryPrimitives.WriteUInt32LittleEndian(span, (uint)value);
                else BinaryPrimitives.WriteUInt32BigEndian(span, (uint)value);
                break;
        }
    }

    private static int U16(byte[] b, int at, bool little) => little
        ? BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt16BigEndian(b.AsSpan(at));

    private static uint U32(byte[] b, int at, bool little) => little
        ? BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at)) : BinaryPrimitives.ReadUInt32BigEndian(b.AsSpan(at));

    private static bool Is(byte[] b, int at, string text)
    {
        if (b.Length < at + text.Length) return false;
        for (var i = 0; i < text.Length; i++) if (b[at + i] != text[i]) return false;
        return true;
    }

    // MARK: - 入れ物ごとの取り出し方

    private static byte[]? FromPng(byte[] f)
    {
        for (var at = 8; at + 12 <= f.Length;)
        {
            var length = checked((int)U32(f, at, false));
            if (Is(f, at + 4, "eXIf")) return f.AsSpan(at + 8, length).ToArray();
            at = checked(at + 12 + length);
        }
        return null;
    }

    private static byte[]? FromWebP(byte[] f)
    {
        for (var at = 12; at + 8 <= f.Length;)
        {
            var length = checked((int)U32(f, at + 4, true));
            if (Is(f, at, "EXIF")) return Trim(f.AsSpan(at + 8, length).ToArray());
            at = checked(at + 8 + length + (length & 1));
        }
        return null;
    }

    /// <summary>頭に "Exif\0\0" が付いていることがあるので外す</summary>
    private static byte[] Trim(byte[] b) => Is(b, 0, "Exif\0\0") ? b[6..] : b;

    /// <summary>箱（box）の中の、その名前の箱の中身の範囲</summary>
    private static (int Start, int End)? Box(byte[] f, int start, int end, string name)
    {
        for (var at = start; at + 8 <= end;)
        {
            long size = U32(f, at, false);
            var head = 8;
            if (size == 1)
            {
                size = checked((long)BinaryPrimitives.ReadUInt64BigEndian(f.AsSpan(at + 8)));
                head = 16;
            }
            else if (size == 0) size = end - at;
            if (size < head || at + size > end) return null;
            if (Is(f, at + 4, name)) return (at + head, (int)(at + size));
            at += (int)size;
        }
        return null;
    }

    private static byte[]? FromHeif(byte[] f)
    {
        if (Box(f, 0, f.Length, "meta") is not { } meta) return null;
        var inside = meta.Start + 4; // 版と印の 4 バイト
        if (Box(f, inside, meta.End, "iinf") is not { } iinf || Box(f, inside, meta.End, "iloc") is not { } iloc) return null;

        // 名簿（iinf）から、EXIF の番号を探す
        long id = -1;
        for (var at = iinf.Start + (f[iinf.Start] == 0 ? 6 : 8); at + 8 <= iinf.End;)
        {
            var size = checked((int)U32(f, at, false));
            if (size < 8) return null;
            var version = f[at + 8];
            if (Is(f, at + 4, "infe") && version >= 2)
            {
                var wide = version == 2 ? 2 : 4;
                if (Is(f, at + 12 + wide + 2, "Exif"))
                {
                    id = Number(f, at + 12, wide);
                    break;
                }
            }
            at += size;
        }
        if (id < 0) return null;

        // 場所（iloc）から、中身をつなげて取り出す
        var v = f[iloc.Start];
        var p = iloc.Start + 4;
        int offsetSize = f[p] >> 4, lengthSize = f[p] & 15, baseSize = f[p + 1] >> 4, indexSize = v is 1 or 2 ? f[p + 1] & 15 : 0;
        p += 2;
        var idSize = v < 2 ? 2 : 4;
        var items = Number(f, p, idSize);
        p += idSize;
        for (long i = 0; i < items; i++)
        {
            var item = Number(f, p, idSize);
            p += idSize;
            var method = 0;
            if (v is 1 or 2)
            {
                method = f[p + 1] & 15;
                p += 2;
            }
            p += 2; // 参照するファイル（いつも自分）
            var origin = Number(f, p, baseSize);
            p += baseSize;
            var extents = (int)Number(f, p, 2);
            p += 2;
            var data = new List<byte>();
            for (var n = 0; n < extents; n++)
            {
                p += indexSize;
                var offset = Number(f, p, offsetSize);
                p += offsetSize;
                var length = Number(f, p, lengthSize);
                p += lengthSize;
                if (item != id) continue;
                var start = checked((int)(origin + offset));
                if (method == 1)
                {
                    if (Box(f, inside, meta.End, "idat") is not { } idat) return null;
                    start = checked(start + idat.Start);
                }
                else if (method != 0) return null;
                data.AddRange(f.AsSpan(start, checked((int)length)));
            }
            if (item != id) continue;
            // 頭の 4 バイトは、そこから TIFF の頭までの距離
            var all = data.ToArray();
            return all[checked(4 + (int)U32(all, 0, false))..];
        }
        return null;
    }

    private static long Number(byte[] f, int at, int size)
    {
        long value = 0;
        for (var i = 0; i < size; i++) value = checked(value * 256 + f[at + i]);
        return value;
    }
}
