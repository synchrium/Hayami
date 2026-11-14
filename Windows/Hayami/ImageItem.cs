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

    /// <summary>画像として並べる拡張子（Windows が読めるもの）</summary>
    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jpe", ".jfif", ".gif", ".bmp", ".dib", ".tif", ".tiff",
        ".webp", ".heic", ".heif", ".avif", ".ico", ".jxr", ".wdp",
    };

    /// <summary>フォルダの中のフォルダと画像（隠しファイル・システムファイルは除く）</summary>
    public static List<ImageItem> List(string folder)
    {
        var dir = new DirectoryInfo(folder);
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System;
        var folders = dir.EnumerateDirectories()
            .Where(d => (d.Attributes & skip) == 0)
            .Select(d => new ImageItem(d.FullName, d.LastWriteTimeUtc, IsFolder: true));
        var images = dir.EnumerateFiles()
            .Where(f => Extensions.Contains(f.Extension) && (f.Attributes & skip) == 0)
            .Select(f => new ImageItem(f.FullName, f.LastWriteTimeUtc));
        return folders.Concat(images).ToList();
    }
}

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
