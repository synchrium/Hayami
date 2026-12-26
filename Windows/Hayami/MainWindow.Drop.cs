//
//  MainWindow.Drop.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hayami;

/// <summary>
/// ほかのアプリからのドロップ（エクスプローラー・ブラウザーの画像・メールの添付）を受け取る。
/// 表示中のフォルダへ、フォルダのタイルや見出しの上ならそのフォルダへ入れる。
/// ふだんはコピー（元を残す）、Shift を押しながらなら移動
/// </summary>
public partial class MainWindow
{
    private DispatcherTimer? dropHintTimer;

    /// <summary>外からのファイルで、いま受け取れるか（Hayami の中のドラッグは除く。拡大中は左のお気に入りだけ）</summary>
    private bool CanReceive(DragEventArgs e, bool whileZoomed) =>
        !draggingInside && (whileZoomed || !model.IsZoomed) && !IsMarking && !IsFavoritePopupOpen && !IsTagWindowOpen
        && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(VirtualFiles.Descriptor));

    private static bool WantsMove(DragEventArgs e) =>
        (e.KeyStates & DragDropKeyStates.ShiftKey) != 0 && (e.KeyStates & DragDropKeyStates.ControlKey) == 0
        && (e.AllowedEffects & DragDropEffects.Move) != 0 && e.Data.GetDataPresent(DataFormats.FileDrop);

    /// <summary>行き先を出して、カーソルをコピーか移動にする。受け取れないものなら false</summary>
    private bool ReceiveDragOver(DragEventArgs e, string? folder, bool whileZoomed = false)
    {
        if (folder == null || !CanReceive(e, whileZoomed)) return false;
        var move = WantsMove(e);
        e.Effects = move ? DragDropEffects.Move : e.AllowedEffects & DragDropEffects.Copy;
        e.Handled = true;
        if (e.Effects == DragDropEffects.None) return true;
        ShowDropHint(folder, move, inside: false);
        return true;
    }

    /// <summary>いま出している行き先</summary>
    private (string Folder, bool Move, bool Inside)? shownHint;

    /// <summary>行き先を出す。inside（Hayami の中のドラッグ）なら、窓を囲む枠は出さない</summary>
    private void ShowDropHint(string folder, bool move, bool inside)
    {
        dropHintTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Normal,
                                              (_, _) => HideDropHint(), Dispatcher);
        dropHintTimer.Stop();
        dropHintTimer.Start(); // DragOver はマウスを止めていても来るので、来なくなったら出ていった・やめたとみなして消す
        if (shownHint == (folder, move, inside)) return; // 何度も来るので、変わったときだけ
        shownHint = (folder, move, inside);
        var name = KnownFolders.DisplayName(Path.TrimEndingDirectorySeparator(folder));
        DropFrame.Visibility = inside ? Visibility.Hidden : Visibility.Visible;
        DropHintText.Text = L.F(move ? "“{0}” に移動" : "“{0}” にコピー", name);
        DropHint.Visibility = Visibility.Visible;
    }

    private void HideDropHint()
    {
        dropHintTimer?.Stop();
        shownHint = null;
        DropHint.Visibility = Visibility.Collapsed;
    }

    private bool ReceiveDrop(DragEventArgs e, string? folder, bool whileZoomed = false)
    {
        HideDropHint();
        if (folder == null || !CanReceive(e, whileZoomed)) return false;
        var move = WantsMove(e);
        e.Handled = true;
        // 移すのは Hayami が自分でする。「移動した」と返すと、渡した側が元のファイルを消しにくることがあるので、
        // いつも「コピー」と返す
        e.Effects = e.AllowedEffects & DragDropEffects.Copy;
        try
        {
            if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } paths)
            {
                // 圧縮ソフトなどは、一時フォルダに出したファイルをドロップのあとすぐ消すので、その場でコピーし終える
                var temp = Path.GetTempPath();
                var wait = paths.Any(p => p.StartsWith(temp, StringComparison.OrdinalIgnoreCase));
                _ = model.Import(paths, folder, move, wait);
            }
            else
            {
                var box = Directory.CreateTempSubdirectory("Hayami-drop-").FullName;
                var saved = VirtualFiles.SaveTo(e.Data, box, out var failed);
                _ = model.Import(saved, folder, move: true, cleanUp: box, alreadyFailed: failed);
            }
        }
        catch
        {
            model.ShowToast(L.T("コピーできませんでした"));
        }
        Activate(); // 続けてキーで操作できるように
        RowsView.Focus();
        return true;
    }

    /// <summary>タイルや見出しで受け取らなかったもの（何もないところ・画像の上）は、表示中のフォルダへ</summary>
    private void Window_DragOver(object sender, DragEventArgs e)
    {
        if (ReceiveDragOver(e, model.Folder)) return;
        e.Effects = DragDropEffects.None;
        e.Handled = true;
    }

    private void Window_Drop(object sender, DragEventArgs e) => ReceiveDrop(e, model.Folder);

    private void OpenInExplorer_Click(object sender, RoutedEventArgs e) => model.OpenFolderInExplorer();

    private void CrumbReveal_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Crumb crumb) model.OpenInExplorer(crumb.Path);
    }
}
