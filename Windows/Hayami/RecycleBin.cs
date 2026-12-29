//
//  RecycleBin.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace Hayami;

/// <summary>ごみ箱に入れたものの、元の場所とごみ箱の中の場所（Ctrl+Z で戻すため）</summary>
public sealed record RecycledEntry(string Original, string BinFile, string InfoFile);

/// <summary>ごみ箱に入れる・戻す（エクスプローラーと同じごみ箱）</summary>
public static class RecycleBin
{
    /// <summary>
    /// ごみ箱を使える場所か（パソコンの中の固定ドライブ）。
    /// ネットワークの場所（\\…・ネットワークドライブ）や USB メモリなどにはごみ箱がなく、消すとすぐに消える
    /// </summary>
    public static bool IsAvailable(string path)
    {
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) return false;
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            return !string.IsNullOrEmpty(root) && new DriveInfo(root).DriveType == DriveType.Fixed;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ごみ箱に入れる。入れられたら true。entry は戻すための情報（見つからなければ null。そのときは Ctrl+Z では戻せない）
    /// </summary>
    public static bool Recycle(string path, out RecycledEntry? entry)
    {
        entry = null;
        var op = new SHFILEOPSTRUCT
        {
            wFunc = FO_DELETE,
            pFrom = path + "\0\0", // 2 つの \0 で終わる一覧
            fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI,
        };
        if (SHFileOperation(ref op) != 0 || op.fAnyOperationsAborted || File.Exists(path)) return false;
        entry = Find(path);
        return true;
    }

    /// <summary>裏でする。シェルの処理は STA のスレッドで（途中で窓を閉じても、終わるまで続く）</summary>
    public static Task RunAsync(Action work)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                work();
                done.SetResult();
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    /// <summary>ごみ箱から元の場所に戻す（同じ名前のファイルがもうあるときは戻さない）</summary>
    public static bool Restore(RecycledEntry entry)
    {
        try
        {
            if (File.Exists(entry.Original) || !File.Exists(entry.BinFile)) return false;
            File.Move(entry.BinFile, entry.Original);
            File.Delete(entry.InfoFile);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// ごみ箱の中から、いま入れたファイルを探す。
    /// ごみ箱（ドライブ\$Recycle.Bin\ユーザーの SID）には、中身の $R… と、元の場所を書いた $I… が組で入っている
    /// </summary>
    private static RecycledEntry? Find(string original)
    {
        try
        {
            var sid = WindowsIdentity.GetCurrent().User?.Value;
            var root = Path.GetPathRoot(Path.GetFullPath(original));
            if (sid == null || string.IsNullOrEmpty(root)) return null;
            var bin = new DirectoryInfo(Path.Combine(root, "$Recycle.Bin", sid));
            foreach (var info in bin.EnumerateFiles("$I*").OrderByDescending(f => f.LastWriteTimeUtc).Take(50))
            {
                if (!string.Equals(ReadOriginalPath(info.FullName), original, StringComparison.OrdinalIgnoreCase)) continue;
                var binFile = Path.Combine(bin.FullName, "$R" + info.Name[2..]);
                if (File.Exists(binFile)) return new RecycledEntry(original, binFile, info.FullName);
            }
        }
        catch
        {
            // 見つからなければ Ctrl+Z では戻せないだけ（ごみ箱からは戻せる）
        }
        return null;
    }

    /// <summary>$I… から元の場所を読む（Windows 10 以降は版 2：8 バイトの版・8 バイトの大きさ・8 バイトの日時・4 バイトの文字数・UTF-16 の場所）</summary>
    private static string? ReadOriginalPath(string infoFile)
    {
        var b = File.ReadAllBytes(infoFile);
        if (b.Length < 28) return null;
        var version = BitConverter.ToInt64(b, 0);
        if (version == 2)
        {
            var chars = BitConverter.ToInt32(b, 24);
            if (chars <= 0 || 28 + chars * 2 > b.Length) return null;
            return Encoding.Unicode.GetString(b, 28, chars * 2).TrimEnd('\0');
        }
        if (version == 1 && b.Length >= 24 + 520)
        {
            return Encoding.Unicode.GetString(b, 24, 520).TrimEnd('\0');
        }
        return null;
    }

    private const uint FO_DELETE = 3;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        public string pFrom;
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)] public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);
}
