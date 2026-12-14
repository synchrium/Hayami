//
//  VideoInfo.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Runtime.InteropServices;

namespace Hayami;

/// <summary>動画の長さと画素（エクスプローラーの「プロパティ」と同じ仕組みで読む）</summary>
public static class VideoInfo
{
    public static string? DurationText(string path)
    {
        // 長さの単位は 100 ナノ秒
        if (Read(path, Media, 3) is not { } ticks || ticks == 0) return null;
        var time = TimeSpan.FromTicks((long)ticks);
        return Format(time);
    }

    public static string Format(TimeSpan time) =>
        time.TotalHours >= 1 ? time.ToString(@"h\:mm\:ss") : time.ToString(@"m\:ss");

    public static string? SizeText(string path)
    {
        var width = Read(path, Video, 3);
        var height = Read(path, Video, 4);
        return width > 0 && height > 0 ? $"{width} × {height}" : null;
    }

    private static readonly Guid Media = new("64440490-4C8B-11D1-8B70-080036B11A03");
    private static readonly Guid Video = new("64440491-4C8B-11D1-8B70-080036B11A03");

    private static ulong? Read(string path, Guid format, int id)
    {
        IPropertyStore? store = null;
        try
        {
            var iid = typeof(IPropertyStore).GUID;
            if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, ref iid, out store) != 0) return null;
            var key = new PropertyKey { Format = format, Id = id };
            if (store.GetValue(ref key, out var value) != 0) return null;
            return value.Type switch
            {
                19 => (uint)value.Value,  // VT_UI4
                21 => value.Value,        // VT_UI8
                _ => null,
            };
        }
        catch
        {
            return null;
        }
        finally
        {
            if (store != null) Marshal.ReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid Format;
        public int Id;
    }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public ulong Value;
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint count);
        [PreserveSig] int GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, out PropVariant value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(
        string path, IntPtr bindContext, int flags, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IPropertyStore store);
}
