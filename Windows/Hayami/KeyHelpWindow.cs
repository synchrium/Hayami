//
//  KeyHelpWindow.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Hayami;

/// <summary>
/// キーの一覧（F1・Ctrl+/・?・ツールバーの ? のボタン）。Mac 版の ⌘/ と同じ。
/// キーを変えたら、ここも合わせて直す（MainWindow.xaml.cs の HandleKey）
/// </summary>
public static class KeyHelpWindow
{
    private record Row(string Keys, string Ja, string En);
    private record Section(string Ja, string En, Row[] Rows);

    private static readonly Section[] Sections =
    [
        new("一覧", "Grid",
        [
            new("← → ↑ ↓   h l k j", "画像を選ぶ（Shift＋矢印で範囲を広げる）", "Select an image (Shift+arrows to extend)"),
            new("g g   G   Home   End", "最初 / 最後の画像へ", "Go to the first / last image"),
            new("Enter   Space", "拡大する", "Open the image large"),
            new("Esc", "タグの絞り込みをやめる・選ぶのをやめる", "Clear the tag filter, then deselect"),
            new("Backspace   Alt+↑", "上のフォルダへ", "Go to the parent folder"),
            new("r", "読み直す", "Reload"),
            new("z   Z   Ctrl+ホイール", "タイルを大きく / 小さく", "Bigger / smaller tiles"),
            new("Ctrl+A", "すべてを選ぶ", "Select all"),
            new("t", "タグを付ける / 外す（Enter ですぐ反映）", "Add / remove tags (Enter applies right away)"),
            new("s   S", "並び順を変える", "Change the sort order"),
            new("i", "詳細の欄を出す / 隠す", "Show / hide the info panel"),
            new("o", "いつものアプリで開く", "Open in the default app"),
        ]),
        new("拡大中", "Large view",
        [
            new("← → ↑ ↓   h l k j   p n", "前 / 次の画像", "Previous / next image"),
            new("Enter   Space   Esc   Backspace   q", "一覧に戻る", "Back to the grid"),
            new("+ ;   -   Ctrl++   Ctrl+-", "拡大 / 縮小", "Zoom in / out"),
            new("0", "実際のサイズ", "Actual size"),
            new("f   Ctrl+0", "窓に合わせる", "Fit to window"),
            new("r   R   Ctrl+R   Ctrl+L", "右 / 左に回転（見るだけ、ファイルは変えない）", "Rotate right / left (view only, the file is not changed)"),
            new("t", "トリミングを始める", "Start cropping"),
            new("e", "書き込みを始める", "Start marking up"),
            new("Shift+T", "タグを付ける / 外す", "Add / remove tags"),
        ]),
        new("動画の拡大中", "Playing a video",
        [
            new("Shift+Space", "再生 / 一時停止", "Play / pause"),
            new("Shift+←   Shift+→", "10 秒戻る / 進む", "Back / forward 10 seconds"),
            new("↑   ↓", "音量を上げる / 下げる", "Volume up / down"),
            new("m", "音のオン / オフ", "Sound on / off"),
            new("0", "最初から", "Start over"),
        ]),
        new("書き込み中", "Marking up",
        [
            new("n   r   o   a   t", "番号 / 四角 / 丸 / 矢印 / 文字", "Number / box / oval / arrow / text"),
            new("0-9   +   -", "選んだ番号（なければ次の番号）を変える", "Change the selected (or next) number"),
            new("Ctrl++   Ctrl+-   Ctrl+0", "拡大 / 縮小 / 画面に合わせる（Ctrl＋ホイールでも）", "Zoom in / out / fit (also Ctrl+Wheel)"),
            new("Space + drag", "画面を動かす（中ボタンのドラッグ・ホイールでも）", "Move the view (also middle drag or the wheel)"),
            new("d", "実線 / 点線", "Solid / dashed"),
            new("f", "白いふちを付ける / 付けない", "White outline on / off"),
            new("← → ↑ ↓", "選んだものを少し動かす（Shift で大きく）", "Nudge the selection (Shift: further)"),
            new("Delete", "選んだものを消す", "Delete the selection"),
            new("Ctrl+Z   Ctrl+Y", "取り消し / やり直し", "Undo / redo"),
            new("Enter   Shift+Enter", "合成した画像をコピー / 影を付けてコピー", "Copy the result / with a shadow"),
            new("Ctrl+S   Ctrl+Shift+S", "保存 / 影を付けて保存", "Save / save with a shadow"),
            new("Esc", "終わる（直していれば保存）", "Done (saves your changes)"),
        ]),
        new("トリミング中", "Cropping",
        [
            new("Enter   Shift+Enter", "切り取った分をコピー / 影を付けてコピー", "Copy the crop / copy with a shadow"),
            new("Ctrl+S   Ctrl+Shift+S", "切り取って保存 / 影を付けて保存", "Save the crop / save with a shadow"),
            new("Esc   t", "トリミングをやめる", "Stop cropping"),
        ]),
        new("コピー", "Copy",
        [
            new("Ctrl+C   y", "画像をコピー", "Copy the image"),
            new("Ctrl+Alt+C   Y", "ファイルをコピー", "Copy the file"),
            new("Ctrl+Shift+C   c", "パスをコピー", "Copy the path"),
            new("Ctrl+Shift+Alt+C", "影を付けてコピー", "Copy with a shadow"),
        ]),
        new("ファイル", "Files",
        [
            new("Ctrl+O", "見るフォルダを選ぶ", "Choose a folder to view"),
            new("Ctrl+E   Shift+O", "このフォルダをエクスプローラーで開く（O は英字のオー）", "Open this folder in File Explorer (O is the letter)"),
            new("Ctrl+Shift+N", "新しいフォルダ", "New folder"),
            new("F2", "名前を変更", "Rename"),
            new("Delete", "ごみ箱に入れる", "Move to the Recycle Bin"),
            new("Drag & drop", "写真・動画をこのフォルダにコピー（Shift を押しながらで移動）", "Copy photos and videos into this folder (hold Shift to move)"),
            new("Ctrl+Z", "取り消す（ごみ箱・移動・コピー・名前の変更・タグ。続けて押すと、その前も）", "Undo (recycle bin, move, copy, rename, tags; press again to go further back)"),
        ]),
        new("お気に入り", "Favorites",
        [
            new("b", "お気に入りの一覧を出す（j k ↑↓ で選ぶ・Enter で開く・Shift+Enter で画像を移す・/ で絞り込み）", "Show the favorites list (j k / ↑↓ to choose, Enter to open, Shift+Enter to move images, / to filter)"),
            new("Shift+B", "お気に入りを左に表示 / 隠す（写真を落とすと移動・Ctrl でコピー）", "Show / hide favorites on the left (drop photos to move, Ctrl to copy)"),
            new("1 〜 9", "お気に入りのフォルダを開く", "Open a favorite folder"),
            new("Shift+1 〜 Shift+9", "選んでいる画像をお気に入りのフォルダへ移す", "Move the selected images to a favorite folder"),
            new("Ctrl+D", "このフォルダをお気に入りに追加 / 外す", "Add / remove this folder"),
            new("v   Shift+V", "すべて・写真・動画を切り替える（順に / 逆に）", "Cycle All / Photos / Videos (forward / back)"),
            new("u", "サブフォルダも表示 / やめる", "Include / exclude subfolders"),
            new("x", "スクリーンショットを撮る", "Take a screenshot"),
            new("Shift+X", "撮って、開いているフォルダに入れる", "Take a screenshot into the open folder"),
            new("F11", "全画面（拡大中は写真・動画だけ。Esc でも戻る）", "Full screen (photo or video only in the large view; Esc also leaves)"),
            new("0", "撮影の保存先を開く", "Open the capture folder"),
            new("Shift+0", "選んでいる画像を撮影の保存先へ移す", "Move the selected images to the capture folder"),
        ]),
        new("見た目・そのほか", "View & more",
        [
            new("Ctrl++   Ctrl+-   Ctrl+0", "タイルの大きさ（拡大中は画像の倍率）", "Tile size (image zoom in the large view)"),
            new("Ctrl+Alt+;   Ctrl+Alt+-   Ctrl+Alt+0", "画面の大きさ（詳細の欄・ツールバーなど）", "Screen size (info panel, toolbar and more)"),
            new("Ctrl+,", "設定", "Settings"),
            new("F1   Ctrl+/   ?", "キーの一覧（この窓）", "Keyboard shortcuts (this window)"),
            new("Esc", "この窓・設定の窓を閉じる", "Close this window or Settings"),
        ]),
    ];

    /// <summary>開いているキーの一覧（2 つ目は開かず、前に出す）</summary>
    private static Window? current;

    /// <summary>モーダルにせず、メインの窓より手前に出したままにする（見ながらキーを試せるように。Owner を付けると後ろに隠れない）</summary>
    public static void Show(Window owner, FolderModel model)
    {
        if (current != null)
        {
            current.Activate();
            return;
        }
        var search = new TextBox { Margin = new Thickness(12), Padding = new Thickness(6, 4, 6, 4) };
        var placeholder = new TextBlock
        {
            Text = L.T("絞り込む（例：コピー）"),
            Opacity = 0.5,
            IsHitTestVisible = false,
            Margin = new Thickness(22, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var top = new Grid();
        top.Children.Add(search);
        top.Children.Add(placeholder);

        var body = new StackPanel { Margin = new Thickness(16, 4, 16, 16) };
        var scroll = new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

        void Fill()
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            var q = search.Text.Trim().ToLowerInvariant();
            body.Children.Clear();
            foreach (var section in Sections)
            {
                var rows = q.Length == 0 ? section.Rows
                    : section.Rows.Where(r => r.Keys.ToLowerInvariant().Contains(q) || r.Ja.Contains(q) || r.En.ToLowerInvariant().Contains(q)).ToArray();
                if (rows.Length == 0) continue;
                body.Children.Add(new TextBlock
                {
                    Text = L.IsJapanese ? section.Ja : section.En,
                    FontWeight = FontWeights.Bold,
                    FontSize = 15,
                    Margin = new Thickness(0, body.Children.Count == 0 ? 0 : 14, 0, 6),
                });
                foreach (var row in rows)
                {
                    var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(250) });
                    g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    g.Children.Add(new TextBlock { Text = row.Keys, FontFamily = new FontFamily("Consolas, Yu Gothic UI"), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
                    var desc = new TextBlock { Text = L.IsJapanese ? row.Ja : row.En, Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
                    Grid.SetColumn(desc, 1);
                    g.Children.Add(desc);
                    body.Children.Add(g);
                }
            }
            if (body.Children.Count == 0)
                body.Children.Add(new TextBlock { Text = L.T("見つかりません"), Opacity = 0.7 });
        }
        search.TextChanged += (_, _) => Fill();
        Fill();

        // 下：Hayami のページ（GitHub）
        var link = new Hyperlink(new Run(L.T("Hayami のページ（GitHub）"))) { NavigateUri = new Uri("https://github.com/synchrium/Hayami") };
        link.RequestNavigate += (_, e) =>
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true });
            e.Handled = true;
        };
        var bottom = new TextBlock(link) { Margin = new Thickness(16, 10, 16, 12) };

        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(bottom);
        root.Children.Add(scroll);

        var window = new Window
        {
            Title = L.T("キーの一覧"),
            Content = root,
            Owner = owner,
            Width = 680,
            Height = 720,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        window.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { window.Close(); e.Handled = true; }
        };

        // 画面の大きさに合わせて、窓の中身をまとめて大きくする（開いたまま変えても追従）
        void ApplyScale()
        {
            var k = model.UiScale;
            root.LayoutTransform = Math.Abs(k - 1) < 0.001 ? Transform.Identity : new ScaleTransform(k, k);
            window.Width = 680 * k;
            window.Height = Math.Min(720 * k, SystemParameters.WorkArea.Height);
        }
        PropertyChangedEventHandler onScale = (_, e) => { if (e.PropertyName == nameof(FolderModel.UiScale)) ApplyScale(); };
        model.PropertyChanged += onScale;
        window.Closed += (_, _) => model.PropertyChanged -= onScale;
        ApplyScale();

        window.Loaded += (_, _) => search.Focus();
        window.Closed += (_, _) => current = null;
        current = window;
        window.Show();
    }
}
