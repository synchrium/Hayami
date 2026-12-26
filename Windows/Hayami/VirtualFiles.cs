//
//  VirtualFiles.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using IComDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Hayami;

/// <summary>
/// まだファイルになっていない中身（ブラウザーの画像・メールの添付など）を、一時フォルダのファイルにする。
/// 名前の一覧（FileGroupDescriptorW）と、何番目かを指定して受け取る中身（FileContents）の組で渡ってくる。
/// 渡す側がドロップの間しか中身を持っていないことがあるので、Drop の中で呼ぶ
/// </summary>
public static class VirtualFiles
{
    public const string Descriptor = "FileGroupDescriptorW";
    private const string Contents = "FileContents";
    private const int EntrySize = 592, NameOffset = 72; // FILEDESCRIPTORW の大きさと、名前の位置

    public static List<string> SaveTo(System.Windows.IDataObject data, string folder, out int failed)
    {
        failed = 0;
        var saved = new List<string>();
        if (data is not IComDataObject com || data.GetData(Descriptor) is not MemoryStream stream) return saved;
        var names = ReadNames(stream.ToArray());
        for (var i = 0; i < names.Count; i++)
        {
            var path = Importer.FreePath(Path.Combine(folder, Importer.SafeName(names[i])));
            try
            {
                Save(com, i, path);
                if (new FileInfo(path).Length == 0) throw new IOException("empty");
                saved.Add(path);
            }
            catch
            {
                failed++;
                try { File.Delete(path); } catch { /* 一時フォルダごと後で消す */ }
            }
        }
        return saved;
    }

    public static List<string> ReadNames(byte[] bytes)
    {
        var names = new List<string>();
        if (bytes.Length < 4) return names;
        var count = Math.Min(BitConverter.ToInt32(bytes, 0), (bytes.Length - 4) / EntrySize);
        for (var i = 0; i < count; i++)
        {
            var name = Encoding.Unicode.GetString(bytes, 4 + i * EntrySize + NameOffset, 260 * 2);
            var end = name.IndexOf('\0');
            names.Add(end >= 0 ? name[..end] : name);
        }
        return names;
    }

    private static void Save(IComDataObject com, int index, string path)
    {
        var format = new FORMATETC
        {
            cfFormat = unchecked((short)System.Windows.DataFormats.GetDataFormat(Contents).Id),
            dwAspect = DVASPECT.DVASPECT_CONTENT,
            lindex = index,
            tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL,
        };
        com.GetData(ref format, out var medium);
        try
        {
            using var file = File.Create(path);
            if (medium.tymed == TYMED.TYMED_ISTREAM)
            {
                var source = (IStream)Marshal.GetObjectForIUnknown(medium.unionmember);
                var buffer = new byte[81920];
                var readCount = Marshal.AllocHGlobal(sizeof(int));
                try
                {
                    while (true)
                    {
                        source.Read(buffer, buffer.Length, readCount);
                        var n = Marshal.ReadInt32(readCount);
                        if (n <= 0) break;
                        file.Write(buffer, 0, n);
                    }
                }
                finally
                {
                    Marshal.FreeHGlobal(readCount);
                    Marshal.ReleaseComObject(source);
                }
            }
            else if (medium.tymed == TYMED.TYMED_HGLOBAL)
            {
                var size = checked((int)GlobalSize(medium.unionmember));
                var pointer = GlobalLock(medium.unionmember);
                if (pointer == IntPtr.Zero) throw new IOException("no data");
                try
                {
                    var buffer = new byte[size];
                    Marshal.Copy(pointer, buffer, 0, size);
                    file.Write(buffer);
                }
                finally
                {
                    GlobalUnlock(medium.unionmember);
                }
            }
            else
            {
                throw new IOException("unsupported");
            }
        }
        finally
        {
            ReleaseStgMedium(ref medium);
        }
    }

    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM medium);
    [DllImport("kernel32.dll")] private static extern UIntPtr GlobalSize(IntPtr handle);
    [DllImport("kernel32.dll")] private static extern IntPtr GlobalLock(IntPtr handle);
    [DllImport("kernel32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool GlobalUnlock(IntPtr handle);
}
