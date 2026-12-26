//
//  ZoomCache.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>
/// 拡大表示の画像の先読み。HEIC は読み解くのに時間がかかるので、見ている間に前後の画像も読んでおく。
/// 画面のスレッドからだけ呼ぶ（読むのは裏）
/// </summary>
public sealed class ZoomCache
{
    private sealed record Entry(string Stamp, Task<BitmapSource?> Task);

    /// <summary>持っておく画像の合計（48 メガピクセルの写真で 1 枚およそ 190 MB）</summary>
    private const long Limit = 400L * 1024 * 1024;

    private readonly Dictionary<string, Entry> entries = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>同時に読むのは 2 枚まで（キーを押しっぱなしにしても、たまらないように）</summary>
    private readonly SemaphoreSlim gate = new(2);
    /// <summary>いま要るもの。順番を待つ間に要らなくなったら、読まない</summary>
    private volatile string[] wanted = [];

    /// <summary>この画像を読む（読んであればすぐ返る）。ほかのものは、keep にあるものだけ残す</summary>
    public Task<BitmapSource?> Get(string path, params string?[] keep)
    {
        string[] now = [path, .. keep.OfType<string>()];
        wanted = now;
        foreach (var old in entries.Keys.Where(k => !now.Contains(k, StringComparer.OrdinalIgnoreCase)).ToList()) entries.Remove(old);
        return Start(path);
    }

    /// <summary>あとで見そうな画像を読んでおく。メモリを使いすぎそうなら読まない</summary>
    public async Task Prefetch(string? path)
    {
        if (path == null || !wanted.Contains(path, StringComparer.OrdinalIgnoreCase)) return;
        var done = entries.Values.Where(e => e.Task.IsCompletedSuccessfully).Select(e => Bytes(e.Task.Result)).ToList();
        // 次の 1 枚も、いまあるものと同じくらいの大きさと見ておく
        if (!entries.ContainsKey(path) && done.Count > 0 && done.Sum() + done.Max() > Limit) return;
        await Start(path);
    }

    public void Clear()
    {
        wanted = [];
        entries.Clear();
    }

    private Task<BitmapSource?> Start(string path)
    {
        var stamp = Stamp(path);
        if (entries.TryGetValue(path, out var entry) && entry.Stamp == stamp) return entry.Task;
        var task = Task.Run(async () =>
        {
            await gate.WaitAsync();
            try
            {
                return wanted.Contains(path, StringComparer.OrdinalIgnoreCase) ? ClipboardCopy.LoadOriented(path) : null;
            }
            catch
            {
                return null; // 「画像を開けません」になる
            }
            finally
            {
                gate.Release();
            }
        });
        entries[path] = new(stamp, task);
        return task;
    }

    /// <summary>書き込みなどでファイルが変わったら、読み直す</summary>
    private static string Stamp(string path)
    {
        try
        {
            var file = new FileInfo(path);
            return $"{file.LastWriteTimeUtc.Ticks}:{file.Length}";
        }
        catch
        {
            return "";
        }
    }

    private static long Bytes(BitmapSource? image) =>
        image == null ? 0 : (long)image.PixelWidth * image.PixelHeight * Math.Max(image.Format.BitsPerPixel, 8) / 8;
}
