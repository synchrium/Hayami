//
//  FolderModel.Import.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

/// <summary>ほかのアプリからのドロップを受け取る・いまのフォルダをエクスプローラーで開く</summary>
public partial class FolderModel
{
    /// <summary>
    /// ファイルを destination に入れて、入れたものを選ぶ。
    /// cleanUp は受け取り用の一時フォルダ（終わったら消す）。wait なら終わるまで待つ
    /// （渡す側がドロップのあとすぐ消す一時ファイルのとき）
    /// </summary>
    public async Task Import(IReadOnlyList<string> paths, string destination, bool move, bool wait = false,
                             string? cleanUp = null, int alreadyFailed = 0)
    {
        ImportResult result;
        try
        {
            if (wait)
            {
                result = Importer.Run(paths, destination, move, ImageItem.IsMedia);
            }
            else
            {
                ShowToast(move ? L.T("移動しています…") : L.T("コピーしています…"));
                result = await Task.Run(() => Importer.Run(paths, destination, move, ImageItem.IsMedia));
            }
        }
        catch
        {
            result = new ImportResult([], 0, 0, paths.Count);
        }
        if (cleanUp != null)
        {
            try { Directory.Delete(cleanUp, recursive: true); } catch { /* 一時フォルダなので、残っても困らない */ }
        }
        var failed = result.Failed + alreadyFailed;
        var added = result.Added;
        var realMove = move && cleanUp == null; // ブラウザーなどから受け取ったものは、Hayami の中では「コピー」
        if (added.Count > 0)
        {
            Record(realMove ? new UndoAction.Moved(added) : new UndoAction.Copied(added.Select(a => a.To).ToList()));
            var paths2 = new HashSet<string>(added.Select(a => a.To), StringComparer.OrdinalIgnoreCase);
            // 待っている間に拡大したり書き込みを始めたりしていたら、選び直さない
            Reload(selectNew: false, () => { if (!IsZoomed && !IsEditing) SelectAllOf(paths2); });
        }

        var name = KnownFolders.DisplayName(Path.TrimEndingDirectorySeparator(destination));
        var text = added.Count switch
        {
            0 when result.Already > 0 && failed == 0 && result.Unsupported == 0 => L.T("もうこのフォルダにあります"),
            0 when failed > 0 => L.T(move && cleanUp == null ? "移動できませんでした" : "コピーできませんでした"),
            0 => L.T("写真と動画だけ入れられます"),
            1 => L.F(realMove ? "“{0}” に移動しました" : "“{0}” にコピーしました", name),
            _ => L.F(realMove ? "{0} 個を “{1}” に移動しました" : "{0} 個を “{1}” にコピーしました", added.Count, name),
        };
        var left = failed + result.Unsupported + result.Already;
        if (added.Count > 0 && left > 0) text += L.F("（{0} 個は入れませんでした）", left);
        ShowToast(text);
    }

    private void SelectAllOf(HashSet<string> paths)
    {
        Reveal(paths);
        var found = tiles.Where(t => paths.Contains(t.Item.Path)).ToList();
        if (found.Count == 0) return;
        Selected = found[0];
        foreach (var t in found) Mark(t);
        UpdateCurrent();
        NotifyTitle();
        ScrollRequested?.Invoke();
    }

    /// <summary>コピーして入れたものを取り消す（ごみ箱へ）。ごみ箱のない場所では消さずに残す</summary>
    private void UndoCopied(List<string> copied, string message = "コピーを取り消しました（ごみ箱へ）")
    {
        var before = tiles.Select(t => t.Item.Path).ToList();
        var firstIndex = Math.Max(0, before.FindIndex(p => copied.Contains(p, StringComparer.OrdinalIgnoreCase)));
        int done = 0, noBin = 0;
        foreach (var path in copied.Where(File.Exists))
        {
            if (!RecycleBin.IsAvailable(path)) noBin++;
            else if (RecycleBin.Recycle(path, out _)) done++;
        }
        if (done == 0)
        {
            ShowToast(L.T(noBin > 0 ? "この場所にはごみ箱がないので、取り消せません" : "元に戻せませんでした"));
            return;
        }
        // ほかのフォルダへコピーしたものなら、いまの選択はそのまま
        if (before.Any(p => copied.Contains(p, StringComparer.OrdinalIgnoreCase))) ReloadSelectingNext(before, firstIndex, wasZoomed: false);
        else Reload();
        ShowToast(L.T(message));
    }

    /// <summary>いま表示しているフォルダをエクスプローラーで開く（O）</summary>
    public void OpenFolderInExplorer() => OpenInExplorer(Folder);

    public void OpenInExplorer(string? folder)
    {
        if (folder == null) return;
        try
        {
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException();
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch
        {
            ShowToast(L.T("フォルダが見つかりません"));
        }
    }
}
