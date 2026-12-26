//
//  MainWindow.Tags.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace Hayami;

/// <summary>一覧の上のタグの列と、タグを付ける窓（t・拡大中は Shift+T）</summary>
public partial class MainWindow
{
    // MARK: - タグの列（いつも 1 行。入りきらないタグは横にスクロール）

    private void EveryTag_Click(object sender, RoutedEventArgs e) => ClickChip(sender, model.ClearTagFilter);
    private void Untagged_Click(object sender, RoutedEventArgs e) => ClickChip(sender, model.ToggleUntagged);

    private void TagChip_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TagChip chip) ClickChip(sender, () => model.ToggleTagFilter(chip.Tag));
    }

    private void ClickChip(object sender, Action action)
    {
        action();
        // ボタンは押すと自分で色が変わるので、いまの絞り込みに合わせ直す
        (sender as ToggleButton)?.GetBindingExpression(ToggleButton.IsCheckedProperty)?.UpdateTarget();
        RowsView.Focus();
    }

    private void TagScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        TagScroll.ScrollToHorizontalOffset(TagScroll.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>続きがある側の端を薄くする</summary>
    private void TagScroll_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        var width = TagScroll.ViewportWidth;
        bool left = TagScroll.HorizontalOffset > 1, right = TagScroll.HorizontalOffset < TagScroll.ScrollableWidth - 1;
        if (width < 80 || (!left && !right))
        {
            TagScroll.OpacityMask = null;
            return;
        }
        TagScroll.OpacityMask = new LinearGradientBrush(
        [
            new GradientStop(left ? Colors.Transparent : Colors.Black, 0), new GradientStop(Colors.Black, 24 / width),
            new GradientStop(Colors.Black, 1 - 36 / width), new GradientStop(right ? Colors.Transparent : Colors.Black, 1),
        ], 0);
    }

    // MARK: - 詳細の欄・右クリック

    private void AddTag_Click(object sender, RoutedEventArgs e) => model.OpenTagPopup(only: true);
    private void TagSelected_Click(object sender, RoutedEventArgs e) => model.OpenTagPopup();
    private void RemoveAllTags_Click(object sender, RoutedEventArgs e) => model.RemoveAllTags();

    private void RemoveTag_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is string tag) model.RemoveTag(tag);
    }

    // MARK: - 付ける窓

    private bool IsTagWindowOpen => TagWindow.Visibility == Visibility.Visible;
    private TagPopup? shownPopup;

    /// <summary>窓を、モデルのいまの姿に合わせる</summary>
    private void UpdateTagWindow()
    {
        var popup = model.TagPopup;
        if (popup == null)
        {
            if (!IsTagWindowOpen) return;
            shownPopup = null;
            TagWindow.Visibility = Visibility.Collapsed;
            TagList.Items.Clear();
            RowsView.Focus();
            return;
        }
        var opening = shownPopup != popup;
        shownPopup = popup;
        TagWindow.Visibility = Visibility.Visible;
        var one = popup.Targets.Concat(popup.Convert).FirstOrDefault();
        TagTitle.Text = popup.Count == 1 && one != null ? L.F("タグ：{0}", Path.GetFileName(one)) : L.F("{0} 枚にタグを付ける", popup.Count);
        TagPartHint.Visibility = popup.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        TagClear.Visibility = popup.Targets.Any(p => model.TagsOf(p).Count > 0) ? Visibility.Visible : Visibility.Collapsed;
        if (TagInput.Text != popup.Query) TagInput.Text = popup.Query;

        var rows = popup.Rows();
        TagList.Items.Clear();
        foreach (var row in rows) TagList.Items.Add(TagLine(row, popup));
        TagEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ShowTagIndex();
        if (opening)
        {
            TagInput.Focus();
            Keyboard.Focus(TagInput);
        }
    }

    private void ShowTagIndex()
    {
        if (model.TagPopup is not { } popup || popup.Index >= TagList.Items.Count) return;
        TagList.SelectedIndex = popup.Index;
        TagList.ScrollIntoView(TagList.SelectedItem);
    }

    private ListBoxItem TagLine(TagPopup.Row row, TagPopup popup)
    {
        int tagged = model.TaggedCount(row.Tag, popup), total = model.TotalCount(row.Tag);
        var line = new DockPanel { Margin = new Thickness(2, 1, 2, 1) };
        line.Children.Add(new TextBlock
        {
            // 新しく作る「＋」・全部に付いている「✓」・一部だけ「−」
            Text = row.IsNew ? "\uE710" : tagged == 0 ? "" : tagged == popup.Count ? "\uE73E" : "\uE738",
            FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Width = 24,
            VerticalAlignment = VerticalAlignment.Center,
        });
        if (total > 0)
        {
            var count = new TextBlock { Text = total.ToString(), Opacity = 0.6, Margin = new Thickness(12, 0, 0, 0) };
            DockPanel.SetDock(count, Dock.Right);
            line.Children.Add(count);
        }
        line.Children.Add(new TextBlock { Text = row.IsNew ? L.F("「{0}」を新しく作る", row.Tag) : row.Tag, TextTrimming = TextTrimming.CharacterEllipsis });
        var item = new ListBoxItem { Content = line, Focusable = false, HorizontalContentAlignment = HorizontalAlignment.Stretch };
        item.PreviewMouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;
            model.ToggleTag(row);
            TagInput.Focus();
        };
        if (total == 0 && !row.IsNew)
        {
            var forget = new MenuItem { Header = L.T("候補から外す") };
            forget.Click += (_, _) => model.ForgetTag(row.Tag);
            item.ContextMenu = new ContextMenu { Items = { forget } };
        }
        return item;
    }

    private void TagInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (model.TagPopup is not { } popup || popup.Query == TagInput.Text) return;
        popup.Query = TagInput.Text;
        UpdateTagWindow();
    }

    /// <summary>
    /// タグの窓が出ているときのキー。文字は入力欄へ。
    /// 日本語の変換中のキーは ImeProcessed として届くので、変換を決める Enter ではタグを付けない
    /// </summary>
    private void HandleTagKey(KeyEventArgs e)
    {
        if (model.TagPopup is not { } popup) return;
        var ctrlZ = e.Key == Key.Z && Keyboard.Modifiers == ModifierKeys.Control && TagInput.Text.Length == 0;
        switch (e.Key)
        {
            case Key.Escape: model.CloseTagPopup(); break;
            case Key.Down: popup.Move(1); ShowTagIndex(); break;
            case Key.Up: popup.Move(-1); ShowTagIndex(); break;
            case Key.Enter:
                var rows = popup.Rows();
                if (!e.IsRepeat && popup.Index < rows.Count) model.ToggleTag(rows[popup.Index]);
                break;
            case Key.Tab: break; // 欄から出ない
            case Key.Z when ctrlZ: // 何も入力していないときの Ctrl+Z は、付けたタグの取り消し
                if (!e.IsRepeat) model.Undo();
                break;
            default:
                if (Keyboard.FocusedElement != TagInput) TagInput.Focus();
                return;
        }
        e.Handled = true;
    }

    private void TagWindowBackdrop_MouseDown(object sender, MouseButtonEventArgs e) => model.CloseTagPopup();
    private void TagWindowCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;
}
