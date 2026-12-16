//
//  MainWindow.FavoritePopup.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hayami;

/// <summary>
/// b：お気に入りの一覧を真ん中に出して、j k（↑ ↓）で選び、Enter で開く。
/// Shift+Enter は選んでいる画像をそこへ移す。1〜9・0 はその番号へすぐ行く。/ で絞り込み。Esc でやめる
/// </summary>
public partial class MainWindow
{
    private sealed record FavoriteEntry(string Number, string Name, string Path, Action Open, Action Move);

    private List<FavoriteEntry> favoriteEntries = [];

    private bool IsFavoritePopupOpen => FavPopup.Visibility == Visibility.Visible;

    private void OpenFavoritePopup()
    {
        // 動画の再生面は上に重ねられないので、動画の拡大中は出さない
        if (model.IsZoomed && model.Selected is { IsVideo: true })
        {
            model.ShowToast(L.T("動画の拡大中は使えません（Esc で戻ってから）"));
            return;
        }
        favoriteEntries = [];
        if (Directory.Exists(model.CaptureFolder))
            favoriteEntries.Add(new("0", L.T("撮影の保存先"), model.CaptureFolder, model.OpenCaptureFolder, model.MoveToCaptureFolder));
        for (var i = 0; i < model.Favorites.Count; i++)
        {
            var index = i;
            var path = model.Favorites[i];
            favoriteEntries.Add(new(i < 9 ? (i + 1).ToString() : "", KnownFolders.DisplayName(path), path,
                () => model.OpenFavorite(index), () => model.MoveToFavorite(index)));
        }
        FavFilter.Text = "";
        FavFilter.Visibility = Visibility.Collapsed;
        FillFavoriteList("");
        FavPopup.Visibility = Visibility.Visible;
        Keyboard.ClearFocus();
        Focus();
    }

    private void CloseFavoritePopup()
    {
        FavPopup.Visibility = Visibility.Collapsed;
        FavFilter.Visibility = Visibility.Collapsed;
        RowsView.Focus();
    }

    private void FillFavoriteList(string filter)
    {
        FavList.Items.Clear();
        foreach (var entry in favoriteEntries)
        {
            if (filter.Length > 0
                && !entry.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                && !entry.Path.Contains(filter, StringComparison.CurrentCultureIgnoreCase)) continue;
            var row = new DockPanel { Margin = new Thickness(2, 3, 2, 3) };
            row.Children.Add(new TextBlock { Text = entry.Number, Width = 22, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center });
            var texts = new StackPanel();
            texts.Children.Add(new TextBlock { Text = entry.Name });
            texts.Children.Add(new TextBlock { Text = entry.Path, FontSize = 11, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 520 });
            row.Children.Add(texts);
            var item = new ListBoxItem { Content = row, Tag = entry };
            item.MouseDoubleClick += (_, _) => ChooseFavorite(entry, move: false);
            FavList.Items.Add(item);
        }
        FavList.SelectedIndex = FavList.Items.Count > 0 ? 0 : -1;
        FavHint.Text = L.T("j k ↑↓ 選ぶ   Enter 開く   Shift+Enter 画像を移す   0〜9 すぐ行く   / 絞り込み   Esc やめる");
    }

    private void MoveFavoriteSelection(int delta)
    {
        if (FavList.Items.Count == 0) return;
        FavList.SelectedIndex = Math.Clamp(FavList.SelectedIndex + delta, 0, FavList.Items.Count - 1);
        FavList.ScrollIntoView(FavList.SelectedItem);
    }

    private void ChooseFavorite(FavoriteEntry entry, bool move)
    {
        CloseFavoritePopup();
        if (move) entry.Move(); else entry.Open();
    }

    private void ChooseSelectedFavorite(bool move)
    {
        if (FavList.SelectedItem is ListBoxItem { Tag: FavoriteEntry entry }) ChooseFavorite(entry, move);
    }

    /// <summary>お気に入りの一覧が出ているときのキー。ほかのキーは全部ここで止める（後ろの画面を動かさない）</summary>
    private void HandleFavoriteKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var filtering = FavFilter.Visibility == Visibility.Visible;
        e.Handled = true;
        switch (key)
        {
            case Key.Escape:
                if (filtering) EndFavoriteFilter(); else CloseFavoritePopup(); // 絞り込み中の Esc は、絞り込みだけやめる
                return;
            case Key.Enter: ChooseSelectedFavorite(move: shift); return;
            case Key.Down: MoveFavoriteSelection(1); return;
            case Key.Up: MoveFavoriteSelection(-1); return;
        }
        if (filtering)
        {
            e.Handled = false; // 文字は絞り込みの入力欄へ
            return;
        }
        switch (key)
        {
            case Key.J: MoveFavoriteSelection(1); return;
            case Key.K: MoveFavoriteSelection(-1); return;
            case Key.OemQuestion or Key.Divide: // / で絞り込み
                FavFilter.Visibility = Visibility.Visible;
                FavFilter.Focus();
                return;
            case >= Key.D0 and <= Key.D9:
            case >= Key.NumPad0 and <= Key.NumPad9:
                var number = key >= Key.NumPad0 ? (key - Key.NumPad0).ToString() : (key - Key.D0).ToString();
                if (favoriteEntries.FirstOrDefault(x => x.Number == number) is { } entry) ChooseFavorite(entry, move: shift);
                return;
        }
    }

    /// <summary>絞り込みをやめて、全部の一覧に戻る（一覧は開いたまま）</summary>
    private void EndFavoriteFilter()
    {
        FavFilter.Text = "";
        FavFilter.Visibility = Visibility.Collapsed;
        FillFavoriteList("");
        Keyboard.ClearFocus();
        Focus();
    }

    private void FavFilter_TextChanged(object sender, TextChangedEventArgs e) => FillFavoriteList(FavFilter.Text.Trim());

    /// <summary>一覧の外（後ろ）をクリックしたら閉じる</summary>
    private void FavPopupBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => CloseFavoritePopup();

    /// <summary>一覧の中のクリックは、後ろ（閉じる処理）へ伝えない</summary>
    private void FavPopupCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
}
