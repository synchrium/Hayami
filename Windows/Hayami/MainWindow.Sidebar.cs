//
//  MainWindow.Sidebar.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Hayami;

/// <summary>
/// 左のお気に入り（Shift+B）。クリックで開く。行を上下にドラッグすると並べ替え。
/// 写真を落とすと移動、Ctrl を押しながらならコピー（エクスプローラーと同じ）
/// </summary>
public partial class MainWindow
{
    // MARK: - Hayami の中のドラッグ（フォルダのタイル・見出し・左のお気に入り）

    /// <summary>いま移動として受け取る所の上にいるか（カーソルに「＋」を出さない）</summary>
    private bool movingInside;

    private static bool WantsCopyInside(DragEventArgs e) => (e.KeyStates & DragDropKeyStates.ControlKey) != 0;

    private void InsideDragOver(DragEventArgs e, string folder)
    {
        var copy = WantsCopyInside(e);
        // ほかのアプリで「移動」にならないよう、ふだんはコピーだけを許してある。ここでの効果は印だけで、することは copy で決める
        var wanted = copy ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Effects = (e.AllowedEffects & wanted) != 0 ? wanted : e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Move);
        e.Handled = true;
        movingInside = !copy;
        ShowDropHint(folder, move: !copy, inside: true);
    }

    private void InsideDrop(DragEventArgs e, string folder)
    {
        HideDropHint();
        e.Handled = true;
        if (draggedPaths is not { } paths) return;
        var copy = WantsCopyInside(e);
        // ドラッグが終わってから動かす（DoDragDrop の中でファイルを動かさない）
        Dispatcher.BeginInvoke(() => model.Send(paths, folder, copy));
    }

    /// <summary>移動のときは、コピーの「＋」が付いたカーソルを出さない</summary>
    private void Inside_GiveFeedback(object sender, GiveFeedbackEventArgs e)
    {
        if (!draggingInside || !movingInside) return;
        e.UseDefaultCursors = false;
        Mouse.SetCursor(Cursors.Arrow);
        e.Handled = true;
    }

    // MARK: - 行に落とす

    private static FavoriteRow? Favorite(object sender) => (sender as FrameworkElement)?.DataContext as FavoriteRow;

    private void Favorite_DragOver(object sender, DragEventArgs e)
    {
        if (Favorite(sender) is not { } row) return;
        if (draggingInside)
        {
            InsideDragOver(e, row.Path);
            row.IsDropTarget = true;
        }
        else if (ReceiveDragOver(e, row.Path, whileZoomed: true)) row.IsDropTarget = e.Effects != DragDropEffects.None;
    }

    private void Favorite_DragLeave(object sender, DragEventArgs e)
    {
        movingInside = false;
        if (Favorite(sender) is { } row) row.IsDropTarget = false;
    }

    private void Favorite_Drop(object sender, DragEventArgs e)
    {
        if (Favorite(sender) is not { } row) return;
        row.IsDropTarget = false;
        if (draggingInside)
        {
            InsideDrop(e, row.Path);
            return;
        }
        if (!Directory.Exists(row.Path)) // つながっていない NAS など
        {
            HideDropHint();
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            model.ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        ReceiveDrop(e, row.Path, whileZoomed: true);
    }

    // MARK: - クリックと並べ替え

    private FavoriteRow? pressedFavorite;
    private double pressedY;
    private int reorderTo = -1;

    private void Favorite_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Favorite(sender) is not { } row) return;
        pressedFavorite = row;
        pressedY = e.GetPosition(FavoriteList).Y;
        reorderTo = -1;
        ((UIElement)sender).CaptureMouse();
        e.Handled = true;
    }

    private void Favorite_MouseMove(object sender, MouseEventArgs e)
    {
        if (pressedFavorite is not { IsCapture: false } row || e.LeftButton != MouseButtonState.Pressed) return;
        var moved = e.GetPosition(FavoriteList).Y - pressedY;
        if (!row.IsDragged && Math.Abs(moved) < 6) return;
        row.IsDragged = true;
        var height = ((FrameworkElement)sender).ActualHeight;
        reorderTo = Math.Clamp(row.Index + (int)Math.Round(moved / height), 0, model.Favorites.Count - 1);
        foreach (var other in model.FavoriteRows)
        {
            other.LineAbove = other.Index == reorderTo && reorderTo < row.Index;
            other.LineBelow = other.Index == reorderTo && reorderTo > row.Index;
        }
    }

    private void Favorite_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var (row, to) = (pressedFavorite, reorderTo);
        var dragged = row?.IsDragged == true;
        var inside = ((UIElement)sender).IsMouseOver;
        ((UIElement)sender).ReleaseMouseCapture(); // 印は LostMouseCapture で消える
        e.Handled = true;
        if (row == null) return;
        if (dragged) model.MoveFavorite(row.Index, to);
        else if (inside)
        {
            if (IsFavoritePopupOpen) CloseFavoritePopup();
            model.OpenFavorite(row);
        }
        if (!IsMarking) RowsView.Focus();
    }

    private void Favorite_LostMouseCapture(object sender, MouseEventArgs e)
    {
        pressedFavorite = null;
        reorderTo = -1;
        foreach (var row in model.FavoriteRows) row.IsDragged = row.LineAbove = row.LineBelow = false;
    }

    // MARK: - 右クリック・ボタン・幅

    private void FavoriteExplorer_Click(object sender, RoutedEventArgs e) => model.OpenInExplorer(Favorite(sender)?.Path);
    private void FavoriteMoveHere_Click(object sender, RoutedEventArgs e) => SendSelected(sender, copy: false);
    private void FavoriteCopyHere_Click(object sender, RoutedEventArgs e) => SendSelected(sender, copy: true);

    private void SendSelected(object sender, bool copy)
    {
        if (Favorite(sender) is { } row && !IsMarking) model.Send(model.Targets().Select(t => t.Path).ToList(), row.Path, copy);
    }

    private void FavoriteRemove_Click(object sender, RoutedEventArgs e)
    {
        if (Favorite(sender) is { IsCapture: false } row) model.RemoveFavorite(row.Index);
    }

    private void Sidebar_Click(object sender, RoutedEventArgs e) => model.ShowSidebar = !model.ShowSidebar;
    private void AddFavorite_Click(object sender, RoutedEventArgs e) => model.ToggleFavorite();
    private void SidebarEdge_DragDelta(object sender, DragDeltaEventArgs e) => model.SidebarWidth += e.HorizontalChange;
}
