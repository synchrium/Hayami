//
//  FolderModel.Sidebar.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Collections.Concurrent;
using System.IO;

namespace Hayami;

/// <summary>左のお気に入りの 1 行。Index は並びの番号（撮影の保存先は −1）</summary>
public sealed class FavoriteRow(int index, string path) : ObservableObject
{
    private static readonly ConcurrentDictionary<string, string> Names = new(StringComparer.OrdinalIgnoreCase);

    public int Index { get; } = index;
    public string Path { get; } = path;
    public bool IsCapture => Index < 0;
    public bool CanRemove => !IsCapture;
    public string Number => IsCapture ? "0" : Index < 9 ? (Index + 1).ToString() : "";
    public string Icon => IsCapture ? "\uE722" : "\uE8B7";
    public string Tip => L.F("{0}\nクリックで開く・写真を落とすと移動（Ctrl でコピー）", Path);

    private string name = Names.GetValueOrDefault(path) ?? KnownName(path);
    public string Name { get => name; private set => Set(ref name, value); }

    private static string KnownName(string path) =>
        System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path)) is { Length: > 0 } last ? last : path;

    /// <summary>エクスプローラーに出る名前は裏で聞く（つながっていない NAS があっても、画面が止まらないように）</summary>
    public async void LoadName()
    {
        if (Names.ContainsKey(Path)) return;
        try { Name = Names[Path] = await Task.Run(() => KnownFolders.DisplayName(Path)); }
        catch { /* フォルダの名前のまま */ }
    }

    private bool isCurrent, isDropTarget, isDragged, lineAbove, lineBelow;
    /// <summary>いま開いているフォルダ</summary>
    public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }
    public bool IsDropTarget { get => isDropTarget; set => Set(ref isDropTarget, value); }
    public bool IsDragged { get => isDragged; set => Set(ref isDragged, value); }
    /// <summary>並べ替えで入る場所の線</summary>
    public bool LineAbove { get => lineAbove; set => Set(ref lineAbove, value); }
    public bool LineBelow { get => lineBelow; set => Set(ref lineBelow, value); }
}

/// <summary>左のお気に入り（Shift+B）</summary>
public partial class FolderModel
{
    public const double MinSidebarWidth = 130, MaxSidebarWidth = 360;

    /// <summary>左にお気に入りを出しているか。次の起動でも覚えておく。はじめは隠しておく</summary>
    public bool ShowSidebar
    {
        get => settings.ShowSidebar;
        set
        {
            if (settings.ShowSidebar == value) return;
            settings.ShowSidebar = value;
            settings.Save();
            RebuildFavorites();
            Notify();
        }
    }

    public double SidebarWidth
    {
        get => Math.Clamp(settings.SidebarWidth, MinSidebarWidth, MaxSidebarWidth);
        set
        {
            settings.SidebarWidth = Math.Clamp(value, MinSidebarWidth, MaxSidebarWidth);
            Notify();
            SaveSoon();
        }
    }

    private IReadOnlyList<FavoriteRow> favoriteRows = [];
    /// <summary>撮影の保存先（0）と、お気に入り（1〜）</summary>
    public IReadOnlyList<FavoriteRow> FavoriteRows { get => favoriteRows; private set => Set(ref favoriteRows, value); }

    /// <summary>「このフォルダを追加」を出すか</summary>
    public bool CanAddFavorite => Folder != null && !IsFavorite;

    /// <summary>お気に入りが変わったとき</summary>
    private void RebuildFavorites()
    {
        Notify(nameof(IsFavorite));
        Notify(nameof(CanAddFavorite));
        if (!ShowSidebar) return;
        FavoriteRows = [new FavoriteRow(-1, CaptureFolder), .. Favorites.Select((path, i) => new FavoriteRow(i, path))];
        foreach (var row in FavoriteRows) row.LoadName();
        MarkCurrentFavorite();
    }

    private void MarkCurrentFavorite()
    {
        foreach (var row in favoriteRows) row.IsCurrent = Folder != null && SamePath(row.Path, Folder);
    }

    public void OpenFavorite(FavoriteRow row)
    {
        if (row.IsCapture) OpenCaptureFolder();
        else OpenFavorite(row.Index);
    }

    /// <summary>Hayami の中の写真を folder へ移す・コピーする（左のお気に入り・フォルダのタイル・見出しに落としたとき）</summary>
    public void Send(IReadOnlyList<string> paths, string folder, bool copy)
    {
        if (paths.Count == 0) return;
        if (!Directory.Exists(folder))
        {
            ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        if (copy) _ = Import(paths, folder, move: false);
        else if (!MoveInto(paths, folder) && Folder != null && SamePath(Folder, folder)) ShowToast(L.T("いま開いているフォルダです"));
    }
}
