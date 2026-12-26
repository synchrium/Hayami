//
//  ImageItem.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Runtime.InteropServices;

namespace Hayami;

/// <summary>一覧に並べる 1 枚の画像</summary>
public sealed record ImageItem(string Path, DateTime Modified, bool IsFolder = false)
{
    public string Name => System.IO.Path.GetFileName(Path);

    /// <summary>サブフォルダも出すときの見出し（開いたフォルダからの道すじ。直下は空）</summary>
    public string Group { get; init; } = "";

    public bool IsVideo => !IsFolder && VideoExtensions.Contains(System.IO.Path.GetExtension(Path));

    /// <summary>一覧に出せる画像か動画か（受け取るときに見る）</summary>
    public static bool IsMedia(string path) =>
        System.IO.Path.GetExtension(path) is var ext && (Extensions.Contains(ext) || VideoExtensions.Contains(ext));

    private static readonly HashSet<string> VideoExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".m4v", ".mov", ".avi", ".wmv", ".mkv", ".webm", ".mpg", ".mpeg", ".mts", ".m2ts", ".vob", ".3gp",
    };

    /// <summary>画像か動画で、いまの絞り込みに合うか（DVD のメニュー用のファイルは出さない）</summary>
    private static bool Wanted(FileSystemInfo file, MediaFilter filter)
    {
        if (string.Equals(file.Name, "VIDEO_TS.VOB", StringComparison.OrdinalIgnoreCase)) return false;
        if (VideoExtensions.Contains(file.Extension)) return filter != MediaFilter.Photos;
        return filter != MediaFilter.Videos && Extensions.Contains(file.Extension);
    }

    /// <summary>動画の横にある「名前.mpg.files」（編集ソフトが作るサムネイル置き場）か</summary>
    private static bool IsCompanionFolder(DirectoryInfo dir) =>
        dir.Extension.Equals(".files", StringComparison.OrdinalIgnoreCase)
        && dir.Parent is { } parent
        && System.IO.Path.GetFileNameWithoutExtension(dir.Name) is var video
        && VideoExtensions.Contains(System.IO.Path.GetExtension(video))
        && File.Exists(System.IO.Path.Combine(parent.FullName, video));

    /// <summary>画像として並べる拡張子（Windows が読めるもの）</summary>
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".gif", ".bmp", ".dib", ".tif", ".tiff",
        ".webp", ".heic", ".heif", ".avif", ".ico", ".jxr", ".wdp",
    };

    /// <summary>フォルダの中のフォルダと画像（隠しファイル・システムファイルは除く）</summary>
    public static List<ImageItem> List(string folder, MediaFilter filter = MediaFilter.All)
    {
        var dir = new DirectoryInfo(folder);
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System;
        var folders = dir.EnumerateDirectories()
            .Where(d => (d.Attributes & skip) == 0 && !IsCompanionFolder(d))
            .Select(d => new ImageItem(d.FullName, d.LastWriteTimeUtc, IsFolder: true));
        var images = dir.EnumerateFiles()
            .Where(f => (f.Attributes & skip) == 0 && Wanted(f, filter))
            .Select(f => new ImageItem(f.FullName, f.LastWriteTimeUtc));
        return folders.Concat(images).ToList();
    }

    /// <summary>大きすぎるフォルダは途中でやめる</summary>
    private const int MaxImages = 5000, MaxSeen = 50000;

    /// <summary>
    /// サブフォルダの中もまとめた一覧。フォルダはタイルにせず、見出し（Group）にする。
    /// 中に何もないフォルダは empty に入れる（空の見出しとして出す）。裏のスレッドで呼ぶ
    /// </summary>
    public static TreeListing ListTree(string root, MediaFilter filter, CancellationToken cancel)
    {
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System;
        var items = new List<ImageItem>();
        var empty = new List<EmptyFolder>();
        var seen = 0;
        var truncated = false;
        // 開いたフォルダが読めないときはここでエラーになる
        var stack = new Stack<(FileSystemInfo[] Entries, string Group)>();
        stack.Push((new DirectoryInfo(root).GetFileSystemInfos(), ""));
        while (stack.Count > 0 && !truncated)
        {
            cancel.ThrowIfCancellationRequested();
            var (entries, group) = stack.Pop();
            foreach (var entry in entries)
            {
                if ((entry.Attributes & skip) != 0) continue;
                if (items.Count >= MaxImages || ++seen > MaxSeen)
                {
                    truncated = true;
                    break;
                }
                if (entry is DirectoryInfo dir)
                {
                    // ショートカットのようなフォルダ（ジャンクションなど）の中は見ない（ぐるぐる回らないように）
                    if ((dir.Attributes & FileAttributes.ReparsePoint) != 0 || IsCompanionFolder(dir)) continue;
                    var name = group.Length == 0 ? dir.Name : group + " / " + dir.Name;
                    try
                    {
                        var inside = dir.GetFileSystemInfos();
                        // 空の見出しは「すべて」のときだけ
                        if (inside.All(i => (i.Attributes & skip) != 0))
                        {
                            if (filter == MediaFilter.All) empty.Add(new EmptyFolder(name, dir.FullName));
                        }
                        else stack.Push((inside, name));
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // 読めないフォルダは飛ばす
                    }
                }
                else if (Wanted(entry, filter))
                {
                    items.Add(new ImageItem(entry.FullName, entry.LastWriteTimeUtc) { Group = group });
                }
            }
        }
        return new TreeListing(items, empty, truncated);
    }
}

/// <summary>一覧に出すもの</summary>
public enum MediaFilter { All, Photos, Videos }

public sealed record EmptyFolder(string Group, string Path);

public sealed record TreeListing(List<ImageItem> Items, List<EmptyFolder> Empty, bool Truncated);

/// <summary>道すじの 1 つ（表示名とフォルダの場所）。IsFirst なら前に「›」を付けない</summary>
public sealed record Crumb(string Name, string Path, bool IsFirst)
{
    /// <summary>前に付ける「›」（Segoe Fluent Icons の ChevronRight）。先頭は空</summary>
    public string Separator => IsFirst ? "" : "\uE76C";
}

/// <summary>並び順（TUI 版 tilev の s / S と同じ 4 つ）</summary>
public enum SortOrder { Newest, Oldest, Name, NameReversed }

public sealed record SortOption(SortOrder Order, string Title)
{
    public static readonly IReadOnlyList<SortOption> All =
    [
        new(SortOrder.Newest, L.T("新しい順")),
        new(SortOrder.Oldest, L.T("古い順")),
        new(SortOrder.Name, L.T("名前順")),
        new(SortOrder.NameReversed, L.T("名前の逆順")),
    ];
}

public static class Sorting
{
    /// <summary>フォルダを先に（エクスプローラーと同じ）、その中と画像の中をそれぞれ並び順で</summary>
    public static List<T> Sorted<T>(IEnumerable<T> items, Func<T, ImageItem> key, SortOrder order)
    {
        var folderFirst = items.OrderBy(x => key(x).IsFolder ? 0 : 1);
        return (order switch
        {
            SortOrder.Newest => folderFirst.ThenByDescending(x => key(x).Modified),
            SortOrder.Oldest => folderFirst.ThenBy(x => key(x).Modified),
            SortOrder.Name => folderFirst.ThenBy(x => key(x).Name, NaturalComparer.Instance),
            _ => folderFirst.ThenByDescending(x => key(x).Name, NaturalComparer.Instance),
        }).ToList();
    }
}

/// <summary>名前はエクスプローラーと同じ比べ方（「画像2」が「画像10」より前）</summary>
public sealed class NaturalComparer : IComparer<string>
{
    public static readonly NaturalComparer Instance = new();

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int StrCmpLogicalW(string a, string b);

    public int Compare(string? x, string? y) => StrCmpLogicalW(x ?? "", y ?? "");
}
