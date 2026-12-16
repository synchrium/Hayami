//
//  SettingsWindow.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Hayami;

/// <summary>
/// 設定の窓（設定のボタン・Ctrl+,）。Mac 版の ⌘, と同じ 3 つのタブ：見た目・一覧・その他。
/// 項目が増えたらタブに足していく。変えたらすぐ効き、次の起動でも覚えておく
/// </summary>
public static class SettingsWindow
{
    /// <summary>「お気に入り」タブの番号（☆ のメニューの「お気に入りを並べ替える…」から開くとき）</summary>
    public const int FavoritesTab = 2;

    public static void Show(Window owner, FolderModel model, int tab, Func<Task> checkNow)
    {
        var tabs = new TabControl { Margin = new Thickness(12, 12, 12, 0) };
        tabs.Items.Add(new TabItem { Header = L.T("見た目"), Content = AppearanceTab(model) });
        tabs.Items.Add(new TabItem { Header = L.T("一覧"), Content = ListTab(model) });
        tabs.Items.Add(new TabItem { Header = L.T("お気に入り"), Content = FavoritesTabContent(model) });
        tabs.Items.Add(new TabItem { Header = L.T("その他"), Content = OtherTab(model, checkNow) });
        tabs.SelectedIndex = Math.Clamp(tab, 0, tabs.Items.Count - 1);

        var close = new Button { Content = L.T("閉じる"), IsCancel = true, IsDefault = true, MinWidth = 88, Margin = new Thickness(0, 12, 12, 12), HorizontalAlignment = HorizontalAlignment.Right };
        var root = new DockPanel();
        DockPanel.SetDock(close, Dock.Bottom);
        root.Children.Add(close);
        root.Children.Add(tabs);

        var window = new Window
        {
            Title = L.T("設定"),
            Content = root,
            Owner = owner,
            Width = 520,
            SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        close.Click += (_, _) => window.Close();

        // 画面の大きさに合わせて、窓の中身（タブも含めて）をまとめて大きくする。開いたまま変えてもすぐ追従
        void ApplyScale()
        {
            var k = model.UiScale;
            root.LayoutTransform = Math.Abs(k - 1) < 0.001 ? Transform.Identity : new ScaleTransform(k, k);
            window.Width = 520 * k;
        }
        PropertyChangedEventHandler onScale = (_, e) => { if (e.PropertyName == nameof(FolderModel.UiScale)) ApplyScale(); };
        model.PropertyChanged += onScale;
        window.Closed += (_, _) => model.PropertyChanged -= onScale;
        ApplyScale();
        window.ShowDialog();
    }

    // 左に名前、右に操作の 1 行
    private static Grid Row(string label, UIElement control)
    {
        var g = new Grid { Margin = new Thickness(0, 6, 0, 6) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var t = new TextBlock { Text = L.T(label), VerticalAlignment = VerticalAlignment.Center };
        g.Children.Add(t);
        Grid.SetColumn((FrameworkElement)control, 1);
        g.Children.Add(control);
        return g;
    }

    private static StackPanel Page() => new() { Margin = new Thickness(16, 12, 16, 12) };

    private static UIElement AppearanceTab(FolderModel model)
    {
        var page = Page();

        var themes = new[] { ("System", "システムに合わせる"), ("Light", "ライト"), ("Dark", "ダーク") };
        var theme = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var (_, title) in themes) theme.Items.Add(L.T(title));
        theme.SelectedIndex = Math.Max(0, Array.FindIndex(themes, x => x.Item1 == model.Theme));
        theme.SelectionChanged += (_, _) => { if (theme.SelectedIndex >= 0) model.Theme = themes[theme.SelectedIndex].Item1; };
        page.Children.Add(Row("外観", theme));

        // 画面の大きさ：− 125% ＋ 標準に戻す
        var label = new TextBlock { MinWidth = 52, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var minus = new Button { Content = "−", MinWidth = 36 };
        var plus = new Button { Content = "＋", MinWidth = 36 };
        var reset = new Button { Content = L.T("標準に戻す"), Margin = new Thickness(12, 0, 0, 0) };
        void Refresh()
        {
            label.Text = $"{(int)Math.Round(model.UiScale * 100)}%";
            minus.IsEnabled = model.UiScale > FolderModel.UiScaleSteps[0] + 0.001;
            plus.IsEnabled = model.UiScale < FolderModel.UiScaleSteps[^1] - 0.001;
            reset.IsEnabled = Math.Abs(model.UiScale - 1) > 0.001;
        }
        minus.Click += (_, _) => model.StepUiScale(larger: false);
        plus.Click += (_, _) => model.StepUiScale(larger: true);
        reset.Click += (_, _) => model.ResetUiScale();
        PropertyChangedEventHandler h = (_, e) => { if (e.PropertyName == nameof(FolderModel.UiScale)) Refresh(); };
        model.PropertyChanged += h;
        page.Unloaded += (_, _) => model.PropertyChanged -= h;
        Refresh();
        var scale = new StackPanel { Orientation = Orientation.Horizontal };
        scale.Children.Add(minus);
        scale.Children.Add(label);
        scale.Children.Add(plus);
        scale.Children.Add(reset);
        page.Children.Add(Row("画面の大きさ", scale));
        page.Children.Add(new TextBlock
        {
            Text = L.T("詳細の欄・ツールバー・ステータスバー・タイルの名前が大きくなります（Ctrl+Alt+＋ − 0）。画像とタイルの大きさは今までどおり Ctrl+＋ − 0 で。"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12,
            Margin = new Thickness(0, 4, 0, 0),
        });
        return page;
    }

    private static UIElement ListTab(FolderModel model)
    {
        var page = Page();

        var sizes = FolderModel.TileSizeSteps.ToList();
        if (!sizes.Any(x => Math.Abs(x - model.TileSize) < 0.5)) { sizes.Add(model.TileSize); sizes.Sort(); }
        var size = new ComboBox { MinWidth = 120, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var x in sizes) size.Items.Add(((int)x).ToString());
        size.SelectedIndex = sizes.FindIndex(x => Math.Abs(x - model.TileSize) < 0.5);
        size.SelectionChanged += (_, _) => { if (size.SelectedIndex >= 0) model.TileSize = sizes[size.SelectedIndex]; };
        page.Children.Add(Row("タイルの大きさ", size));

        var orders = SortOption.All;
        var order = new ComboBox { MinWidth = 200, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var o in orders) order.Items.Add(o.Title);
        order.SelectedIndex = Math.Max(0, orders.ToList().FindIndex(o => o.Order == model.SortOrder));
        order.SelectionChanged += (_, _) => { if (order.SelectedIndex >= 0) model.SortOrder = orders[order.SelectedIndex].Order; };
        page.Children.Add(Row("並び順", order));

        var info = new CheckBox { Content = L.T("詳細の欄を出す"), IsChecked = model.ShowInfo, Margin = new Thickness(0, 6, 0, 6) };
        info.Click += (_, _) => model.ShowInfo = info.IsChecked == true;
        page.Children.Add(info);
        return page;
    }

    /// <summary>お気に入り：ドラッグか ↑ ↓ で並べ替え、− で外す。番号 1〜9 は 1〜9（開く）・Shift+1〜9（移す）のキー</summary>
    private static UIElement FavoritesTabContent(FolderModel model)
    {
        var page = Page();
        var list = new ListBox { Height = 260, AllowDrop = true };
        var up = new Button { Content = "↑", MinWidth = 36, ToolTip = L.T("上へ") };
        var down = new Button { Content = "↓", MinWidth = 36, ToolTip = L.T("下へ"), Margin = new Thickness(6, 0, 0, 0) };
        var remove = new Button { Content = "−", MinWidth = 36, ToolTip = L.T("お気に入りから外す（フォルダは消えません）"), Margin = new Thickness(6, 0, 0, 0) };

        void Fill(int select)
        {
            list.Items.Clear();
            for (var i = 0; i < model.Favorites.Count; i++)
            {
                var path = model.Favorites[i];
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                row.Children.Add(new TextBlock { Text = i < 9 ? (i + 1).ToString() : "", Width = 22, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center });
                var texts = new StackPanel();
                texts.Children.Add(new TextBlock { Text = KnownFolders.DisplayName(path) });
                texts.Children.Add(new TextBlock { Text = path, FontSize = 11, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 380 });
                row.Children.Add(texts);
                list.Items.Add(new ListBoxItem { Content = row, ToolTip = path });
            }
            list.SelectedIndex = list.Items.Count == 0 ? -1 : Math.Clamp(select, 0, list.Items.Count - 1);
            Refresh();
        }
        void Refresh()
        {
            var i = list.SelectedIndex;
            up.IsEnabled = i > 0;
            down.IsEnabled = i >= 0 && i < list.Items.Count - 1;
            remove.IsEnabled = i >= 0;
        }
        void Move(int from, int to)
        {
            if (from < 0 || to < 0 || to >= model.Favorites.Count || from == to) return;
            model.MoveFavorite(from, to);
            Fill(to);
        }
        list.SelectionChanged += (_, _) => Refresh();
        up.Click += (_, _) => Move(list.SelectedIndex, list.SelectedIndex - 1);
        down.Click += (_, _) => Move(list.SelectedIndex, list.SelectedIndex + 1);
        remove.Click += (_, _) =>
        {
            var i = list.SelectedIndex;
            if (i < 0) return;
            model.RemoveFavorite(i);
            Fill(i);
        };

        // ドラッグで並べ替え：押した行を覚えて、少し動いたら DoDragDrop、落とした先の行の位置へ
        Point start = default;
        var dragFrom = -1;
        list.PreviewMouseLeftButtonDown += (_, e) =>
        {
            start = e.GetPosition(list);
            dragFrom = RowIndexAt(list, e.OriginalSource as DependencyObject);
        };
        list.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != System.Windows.Input.MouseButtonState.Pressed || dragFrom < 0) return;
            var d = e.GetPosition(list) - start;
            if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            var from = dragFrom;
            dragFrom = -1;
            DragDrop.DoDragDrop(list, new DataObject("HayamiFavorite", from), DragDropEffects.Move);
        };
        list.DragOver += (_, e) =>
        {
            e.Effects = e.Data.GetDataPresent("HayamiFavorite") ? DragDropEffects.Move : DragDropEffects.None;
            e.Handled = true;
        };
        list.Drop += (_, e) =>
        {
            if (e.Data.GetData("HayamiFavorite") is not int from) return;
            var to = RowIndexAt(list, e.OriginalSource as DependencyObject);
            if (to < 0) to = list.Items.Count - 1; // 一覧の下の空きに落としたら最後へ
            Move(from, to);
        };
        // ↑ ↓ のキーは選ぶだけ、Alt+↑ ↓ で動かす
        list.PreviewKeyDown += (_, e) =>
        {
            var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (System.Windows.Input.Keyboard.Modifiers != System.Windows.Input.ModifierKeys.Alt) return;
            if (key == System.Windows.Input.Key.Up) { Move(list.SelectedIndex, list.SelectedIndex - 1); e.Handled = true; }
            else if (key == System.Windows.Input.Key.Down) { Move(list.SelectedIndex, list.SelectedIndex + 1); e.Handled = true; }
        };

        Fill(0);
        if (model.Favorites.Count == 0)
            page.Children.Add(new TextBlock { Text = L.T("お気に入りはまだありません。フォルダを開いて Ctrl+D で追加できます。"), Opacity = 0.7, Margin = new Thickness(0, 0, 0, 8) });
        // 0 番：撮った画像の保存先（並べ替えや削除はできないので、一覧とは別に置く）
        var captureRow = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        var reset = new Button { Content = L.T("元に戻す"), Margin = new Thickness(6, 0, 0, 0) };
        var change = new Button { Content = L.T("変更…") };
        var captureText = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        void ShowCapture()
        {
            captureText.Text = L.F("撮影の保存先：{0}", KnownFolders.DisplayName(model.CaptureFolder));
            captureText.ToolTip = model.CaptureFolder;
        }
        change.Click += (_, _) =>
        {
            var dialog = new Microsoft.Win32.OpenFolderDialog { Title = L.T("撮影の保存先"), InitialDirectory = model.CaptureFolder };
            if (dialog.ShowDialog() != true) return;
            model.SetCaptureFolder(dialog.FolderName);
            ShowCapture();
        };
        reset.Click += (_, _) => { model.SetCaptureFolder(null); ShowCapture(); };
        DockPanel.SetDock(reset, Dock.Right);
        DockPanel.SetDock(change, Dock.Right);
        var zero = new TextBlock { Text = "0", Width = 22, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center };
        captureRow.Children.Add(reset);
        captureRow.Children.Add(change);
        captureRow.Children.Add(zero);
        captureRow.Children.Add(captureText);
        ShowCapture();
        page.Children.Add(captureRow);
        page.Children.Add(list);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        buttons.Children.Add(remove);
        page.Children.Add(buttons);
        page.Children.Add(new TextBlock
        {
            Text = L.T("ドラッグか ↑ ↓（Alt+↑ ↓）で並べ替えると、番号（1〜9 で開く・Shift+1〜9 で移す）も並んだ順になります。"),
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.7,
            FontSize = 12,
            Margin = new Thickness(0, 8, 0, 0),
        });
        return page;
    }

    /// <summary>クリック・ドロップした場所の行の番号（行の外なら -1）</summary>
    private static int RowIndexAt(ListBox list, DependencyObject? source)
    {
        while (source != null && source is not ListBoxItem)
            source = source is System.Windows.Media.Visual ? System.Windows.Media.VisualTreeHelper.GetParent(source) : LogicalTreeHelper.GetParent(source);
        return source is ListBoxItem item ? list.ItemContainerGenerator.IndexFromContainer(item) : -1;
    }

    private static UIElement OtherTab(FolderModel model, Func<Task> checkNow)
    {
        var page = Page();
        var auto = new CheckBox { Content = L.T("新しい版を自動で確かめる（1 日 1 回）"), IsChecked = model.CheckUpdates, Margin = new Thickness(0, 6, 0, 6) };
        auto.Click += (_, _) => model.CheckUpdates = auto.IsChecked == true;
        page.Children.Add(auto);
        var now = new Button { Content = L.T("今すぐ確かめる"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 6) };
        now.Click += async (_, _) => { now.IsEnabled = false; try { await checkNow(); } finally { now.IsEnabled = true; } };
        page.Children.Add(now);
        return page;
    }
}
