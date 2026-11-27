//
//  MainWindow.xaml.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace Hayami;

public partial class MainWindow : Window
{
    public static readonly Thickness GridPaddingThickness = new(FolderModel.GridPadding);

    private readonly FolderModel model = new();

    public MainWindow()
    {
        InitializeComponent();
        App.ApplyTheme(model.Theme); // 前回の外観
        SetActiveLook(true);
        DataContext = model;
        model.ScrollRequested += ScrollToSelected;
        // 選び直したら、そのタイルが見えるところまでスクロール
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FolderModel.Selected))
            {
                ScrollToSelected();
                if (model.IsZoomed) LoadZoomImage();
            }
            else if (e.PropertyName == nameof(FolderModel.IsZoomed))
            {
                if (model.IsZoomed) LoadZoomImage();
                else ZoomImage.Source = null; // 大きな画像を持ちっぱなしにしない
                // 拡大中は後ろの一覧を見えなくする（Fluent の窓は背景が透けるので、上に色を塗るのではなく隠す）。
                // Visibility で隠すとキーを受け取れなくなるので、透明にしてクリックも通さない
                RowsView.Opacity = model.IsZoomed ? 0 : 1;
                RowsView.IsHitTestVisible = !model.IsZoomed;
                RowsView.Focus();
            }
        };
        Loaded += async (_, _) =>
        {
            UpdateLayoutInfo();
            model.Start();
            RowsView.Focus();
            if (await model.CheckForUpdate() is { } found) ShowUpdate(found);
        };
    }

    // MARK: - 窓が前にあるか（選択の色と拡大中の縁）

    private void Window_Activated(object? sender, EventArgs e) => SetActiveLook(true);
    private void Window_Deactivated(object? sender, EventArgs e) => SetActiveLook(false);

    /// <summary>
    /// 窓が前にあるときは選択をアクセントカラーに、ほかのアプリが前のときは灰色に（エクスプローラーと同じ）。
    /// 「いまキーを押したら Hayami に届くか」がひと目でわかるように
    /// </summary>
    private void SetActiveLook(bool active)
    {
        var accent = TryFindResource(SystemColors.AccentColorBrushKey) as Brush ?? SystemColors.HighlightBrush;
        Resources["SelectionBrush"] = active ? accent : new SolidColorBrush(Color.FromRgb(0x99, 0x99, 0x99));
        Resources["ZoomFrameBrush"] = active ? accent : Brushes.Transparent;
    }

    // MARK: - 並べ方

    private void RowsView_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateLayoutInfo();

    protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
    {
        base.OnDpiChanged(oldDpi, newDpi);
        UpdateLayoutInfo();
    }

    /// <summary>スクロールバーの分を引いた幅で、1 行に並べる数を決め直す</summary>
    private void UpdateLayoutInfo()
    {
        var width = RowsView.ActualWidth - SystemParameters.VerticalScrollBarWidth;
        model.SetLayout(width, VisualTreeHelper.GetDpi(this).DpiScaleX);
    }

    // MARK: - タイル（画面に出ている間だけ縮小画像を持つ）

    private void Tile_Loaded(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as TileViewModel)?.Attach();

    private void Tile_Unloaded(object sender, RoutedEventArgs e) =>
        ((sender as FrameworkElement)?.DataContext as TileViewModel)?.Detach();

    /// <summary>行の使い回しでタイルの中身が入れ替わったとき</summary>
    private void Tile_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement { IsLoaded: true }) return;
        (e.OldValue as TileViewModel)?.Detach();
        (e.NewValue as TileViewModel)?.Attach();
    }

    // MARK: - クリック

    /// <summary>右クリックしたタイルを選んでからメニューを出す（エクスプローラーと同じ）</summary>
    private void Tile_MouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TileViewModel tile) return;
        RowsView.Focus();
        // Ctrl を押したまま右クリックとして届いたら、メニューは出さずに Ctrl＋クリックとして扱う
        // （Mac の仮想マシンでは Ctrl＋クリックが右クリックに変わることがある）
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
        {
            model.Click(tile, ctrl: true, shift: false);
            suppressMenu = true;
            e.Handled = true;
            return;
        }
        model.RightClick(tile);
    }

    private bool suppressMenu;

    /// <summary>上で Ctrl＋クリックとして扱ったときは、右クリックのメニューを出さない</summary>
    private void Tile_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        // フォルダはごみ箱に入れないので、その項目を隠す
        if (sender is FrameworkElement { ContextMenu: { } menu, DataContext: TileViewModel tile })
        {
            foreach (var item in menu.Items.OfType<FrameworkElement>().Where(i => Equals(i.Tag, "trash")))
                item.Visibility = tile.IsFolder ? Visibility.Collapsed : Visibility.Visible;
        }
        if (!suppressMenu) return;
        suppressMenu = false;
        e.Handled = true;
    }

    /// <summary>Ctrl＋ホイールでタイルの大きさを変える（エクスプローラーと同じ）</summary>
    private void RowsView_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        model.StepTileSize(larger: e.Delta > 0);
        e.Handled = true;
    }

    private void CopyImage_Click(object sender, RoutedEventArgs e) => model.CopyImage();
    private void CopyFile_Click(object sender, RoutedEventArgs e) => model.CopyFile();
    private void CopyPath_Click(object sender, RoutedEventArgs e) => model.CopyPath();
    private void OpenDefault_Click(object sender, RoutedEventArgs e) => model.OpenInDefaultApp();
    private void Reveal_Click(object sender, RoutedEventArgs e) => model.RevealInExplorer();
    private void Recycle_Click(object sender, RoutedEventArgs e) => MoveToRecycleBin();
    private void Rename_Click(object sender, RoutedEventArgs e) => Rename();

    private void NewFolder() =>
        model.NewFolder(name => NameDialog.Ask(this, L.T("新しいフォルダー"), L.T("フォルダーの名前を入れてください。"), name, name.Length));

    private void Rename() =>
        model.Rename((name, isFolder) =>
        {
            var ext = isFolder ? "" : Path.GetExtension(name);
            return NameDialog.Ask(this, L.T("名前の変更"), L.T("新しい名前を入れてください。"), name, name.Length - ext.Length);
        });

    // MARK: - フォルダのタイルへドラッグ（Hayami の中で移動）

    /// <summary>Hayami の中から始めたドラッグか（ほかのアプリからのドラッグでは移さない）</summary>
    private bool draggingInside;

    private static TileViewModel? FolderTile(object sender) =>
        (sender as FrameworkElement)?.DataContext is TileViewModel { IsFolder: true } tile ? tile : null;

    private void Tile_DragOver(object sender, DragEventArgs e)
    {
        var tile = FolderTile(sender);
        if (tile == null || !draggingInside || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
        }
        else
        {
            e.Effects = (e.AllowedEffects & DragDropEffects.Move) != 0 ? DragDropEffects.Move : DragDropEffects.Copy;
            tile.IsDropTarget = true;
        }
        e.Handled = true;
    }

    private void Tile_DragLeave(object sender, DragEventArgs e)
    {
        if (FolderTile(sender) is { } tile) tile.IsDropTarget = false;
    }

    private void Tile_Drop(object sender, DragEventArgs e)
    {
        var tile = FolderTile(sender);
        if (tile == null) return;
        tile.IsDropTarget = false;
        if (!draggingInside || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        var destination = tile.Item.Path;
        // ドラッグが終わってから移す（DoDragDrop の中でファイルを動かさない）
        Dispatcher.BeginInvoke(() => model.MoveInto(paths, destination));
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    /// <summary>ごみ箱へ（Delete・右クリック）。ごみ箱のない場所では、すぐに消してよいかを聞く（「いいえ」が既定）</summary>
    private void MoveToRecycleBin()
    {
        model.MoveToRecycleBin(list =>
        {
            var message = list.Count == 1
                ? L.F("“{0}” を完全に削除しますか？", Path.GetFileName(list[0].Path))
                : L.F("{0} 個の項目を完全に削除しますか？", list.Count);
            message += "\n\n" + L.T("この場所にはごみ箱がありません。削除すると元に戻せません。");
            return MessageBox.Show(this, message, "Hayami", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                                   MessageBoxResult.No) == MessageBoxResult.Yes;
        });
    }

    private void Tile_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not TileViewModel tile) return;
        var mods = Keyboard.Modifiers;
        var ctrl = (mods & ModifierKeys.Control) != 0;
        var shift = (mods & ModifierKeys.Shift) != 0;
        RowsView.Focus();
        dragOrigin = e.GetPosition(this);
        dragTile = tile;
        deferredClick = null;
        if (e.ClickCount == 2 && !ctrl && !shift)
        {
            model.Select(tile);
            model.Zoom(); // ダブルクリックで拡大
        }
        else if (!ctrl && !shift && model.IsMarked(tile) && model.MarkedCount > 1)
        {
            // 何枚か選んでいる中の 1 枚をつかんだときは、まとめてドラッグできるよう、
            // 選び直すのはドラッグせずに離したときにする（エクスプローラーと同じ）
            deferredClick = tile;
        }
        else
        {
            model.Click(tile, ctrl, shift);
        }
        e.Handled = true;
    }

    // MARK: - ドラッグ（ほかのアプリへ）

    private Point? dragOrigin;
    private TileViewModel? dragTile;
    private TileViewModel? deferredClick;

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (deferredClick != null && (sender as FrameworkElement)?.DataContext == deferredClick)
        {
            model.Click(deferredClick, ctrl: false, shift: false);
        }
        deferredClick = null;
        dragOrigin = null;
    }

    private void Tile_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (dragOrigin is not { } origin || dragTile == null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            dragOrigin = null;
            return;
        }
        var now = e.GetPosition(this);
        if (Math.Abs(now.X - origin.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(now.Y - origin.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        var tile = dragTile;
        dragOrigin = null;
        dragTile = null;
        deferredClick = null;
        StartDrag((DependencyObject)sender, tile);
    }

    /// <summary>
    /// ほかのアプリへはふだん「コピー」（エクスプローラーの同じドライブでも移動にしない。元の画像を残すため）。
    /// Shift を押しながらドラッグを始めたときだけ「移動」（エクスプローラーの Shift ドラッグと同じ）。
    /// Windows はこれをドラッグを始めたときに決めるので、途中で Shift を押しても切り替わらない
    /// </summary>
    private void StartDrag(DependencyObject source, TileViewModel grabbed)
    {
        var targets = model.DragTargets(grabbed);
        var move = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        var data = new DataObject(DataFormats.FileDrop, targets.Select(t => t.Item.Path).ToArray());
        data.SetData("Preferred DropEffect", new System.IO.MemoryStream(BitConverter.GetBytes(move ? 2 : 1)));
        DragImage.Attach(data, targets.Select(t => t.Thumbnail).OfType<BitmapSource>().ToList(),
                         VisualTreeHelper.GetDpi(this).DpiScaleX);
        draggingInside = true;
        try
        {
            DragDrop.DoDragDrop(source, data, move ? DragDropEffects.Move : DragDropEffects.Copy);
        }
        catch
        {
            // 受け取る側のアプリでエラーになっても、Hayami は止めない
        }
        finally
        {
            draggingInside = false;
        }
    }

    // MARK: - 拡大

    /// <summary>倍率。null なら窓に合わせる（TUI 版の f）、1 なら等倍（TUI 版の 0）</summary>
    private double? zoomScale;
    /// <summary>窓に合わせたときの倍率（＋ − の基準）</summary>
    private double fitScale = 1;
    private BitmapSource? zoomSource;
    private int zoomLoadId;

    /// <summary>元の画像を裏で読み込む（大きな画像でも画面が固まらないように）</summary>
    private async void LoadZoomImage()
    {
        var tile = model.Selected;
        if (tile == null) return;
        var id = ++zoomLoadId;
        var path = tile.Item.Path;
        BitmapSource? image = null;
        try
        {
            image = await Task.Run(() => ClipboardCopy.LoadOriented(path));
        }
        catch
        {
            // 下で「画像を開けません」
        }
        if (id != zoomLoadId || !model.IsZoomed) return; // 読んでいる間に次の画像へ移った
        zoomSource = image;
        ZoomImage.Source = image;
        ZoomMessage.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        zoomScale = null; // 画像を変えたら窓に合わせる（Mac 版と同じ）
        zoomRotation = 0; // 回した向きも元に戻す
        ApplyZoom();
    }

    /// <summary>
    /// 等倍＝画素を画面の拡大率で割った大きさ（スクショが撮ったときと同じ大きさに見える）。
    /// 窓に合わせるときは、それより大きくはしない
    /// </summary>
    private void ApplyZoom(Point? keepCenter = null)
    {
        if (zoomSource == null)
        {
            model.ZoomStatus = null;
            return;
        }
        var dpi = VisualTreeHelper.GetDpi(this);
        double w = zoomSource.PixelWidth / dpi.DpiScaleX, h = zoomSource.PixelHeight / dpi.DpiScaleY;
        // 縁（2 × 2）の分を引く
        double vw = Math.Max(ZoomPanel.ActualWidth - 4, 1), vh = Math.Max(ZoomPanel.ActualHeight - 4, 1);
        // 横に回しているときは、縦と横を入れ替えて窓に合わせる
        var sideways = zoomRotation % 2 != 0;
        double fw = sideways ? h : w, fh = sideways ? w : h;
        fitScale = Math.Min(1, Math.Min(vw / fw, vh / fh));
        ZoomImage.LayoutTransform = zoomRotation == 0 ? Transform.Identity : new RotateTransform(90 * zoomRotation);
        var scale = zoomScale ?? fitScale;

        // 拡大・縮小しても、見ていた場所が真ん中に来るように
        var ratio = keepCenter ?? new Point(0.5, 0.5);
        ZoomImage.Width = w * scale;
        ZoomImage.Height = h * scale;
        var scroll = zoomScale == null ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
        ZoomScroll.HorizontalScrollBarVisibility = scroll;
        ZoomScroll.VerticalScrollBarVisibility = scroll;
        ZoomScroll.UpdateLayout();
        ZoomScroll.ScrollToHorizontalOffset(ratio.X * ZoomScroll.ExtentWidth - ZoomScroll.ViewportWidth / 2);
        ZoomScroll.ScrollToVerticalOffset(ratio.Y * ZoomScroll.ExtentHeight - ZoomScroll.ViewportHeight / 2);
        model.ZoomStatus = zoomRotation == 0
            ? $"{Math.Round(scale * 100)}%"
            : $"{Math.Round(scale * 100)}%・{90 * zoomRotation}°";
    }

    /// <summary>いま真ん中に見えている場所（画像全体に対する割合）</summary>
    private Point ViewCenter() => new(
        ZoomScroll.ExtentWidth > 0 ? (ZoomScroll.HorizontalOffset + ZoomScroll.ViewportWidth / 2) / ZoomScroll.ExtentWidth : 0.5,
        ZoomScroll.ExtentHeight > 0 ? (ZoomScroll.VerticalOffset + ZoomScroll.ViewportHeight / 2) / ZoomScroll.ExtentHeight : 0.5);

    /// <summary>見るだけの回転（0〜3 × 90°）。ファイルは変えない</summary>
    private int zoomRotation;

    private void Rotate(bool clockwise)
    {
        if (zoomSource == null) return;
        zoomRotation = (zoomRotation + (clockwise ? 1 : 3)) % 4;
        ApplyZoom();
    }

    private void ZoomBy(double factor)
    {
        if (zoomSource == null) return;
        var center = ViewCenter();
        zoomScale = Math.Clamp((zoomScale ?? fitScale) * factor, 0.05, 8);
        ApplyZoom(center);
    }

    private void SetZoom(double? scale)
    {
        zoomScale = scale;
        ApplyZoom();
    }

    private void ZoomScroll_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (model.IsZoomed && zoomScale == null) ApplyZoom();
    }

    /// <summary>Ctrl＋ホイールで拡大・縮小（ホイールだけならスクロール）</summary>
    private void ZoomScroll_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        ZoomBy(e.Delta > 0 ? 1.25 : 1 / 1.25);
        e.Handled = true;
    }

    // つかんで動かす（拡大して画像が窓より大きいとき）・ダブルクリックで一覧に戻る
    private Point? dragStart;
    private Point dragOffset;

    private void ZoomScroll_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // スクロールバーをつかんだときは、ふつうに任せる
        if (e.OriginalSource is DependencyObject source && FindParent<System.Windows.Controls.Primitives.ScrollBar>(source) != null) return;
        if (e.ClickCount == 2)
        {
            model.CloseZoom();
            e.Handled = true;
            return;
        }
        dragStart = e.GetPosition(ZoomScroll);
        dragOffset = new Point(ZoomScroll.HorizontalOffset, ZoomScroll.VerticalOffset);
        ZoomScroll.CaptureMouse();
        e.Handled = true;
    }

    private void ZoomScroll_MouseMove(object sender, MouseEventArgs e)
    {
        if (dragStart is not { } start) return;
        var now = e.GetPosition(ZoomScroll);
        ZoomScroll.ScrollToHorizontalOffset(dragOffset.X - (now.X - start.X));
        ZoomScroll.ScrollToVerticalOffset(dragOffset.Y - (now.Y - start.Y));
    }

    private void ZoomScroll_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (dragStart == null) return;
        dragStart = null;
        ZoomScroll.ReleaseMouseCapture();
        RowsView.Focus();
    }

    private static T? FindParent<T>(DependencyObject child) where T : DependencyObject
    {
        for (var node = child; node != null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is T found) return found;
        }
        return null;
    }

    /// <summary>すき間をクリックしたら選択を外す（Ctrl・Shift を押しているときは外さない）</summary>
    private void RowsView_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Shift)) != 0) return;
        model.Select(null);
        RowsView.Focus();
    }

    // MARK: - キー（TUI 版 tilev・Mac 版と同じ）

    /// <summary>gg の 1 回目の g を押した時刻</summary>
    private DateTime lastG = DateTime.MinValue;

    /// <summary>
    /// キーは窓のどこにフォーカスがあっても受け取る（一覧から外れていても効くように）。
    /// ただし詳細の欄の文字を選んでいるときと、並び順のメニューを開いているときは、そちらに任せる
    /// </summary>
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox)
        {
            if (e.Key == Key.Escape)
            {
                RowsView.Focus(); // Esc で一覧に戻る
                e.Handled = true;
            }
            return;
        }
        if (Keyboard.FocusedElement is DependencyObject focused && FindParent<ComboBox>(focused) is { IsDropDownOpen: true }) return;
        if (Keyboard.FocusedElement is ComboBoxItem) return;
        HandleKey(e);
    }

    private void HandleKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var shift = (mods & ModifierKeys.Shift) != 0;
        // Alt を押しているときは e.Key が System になり、本当のキーは SystemKey に入る
        var key = e.Key == Key.System ? e.SystemKey : e.Key;

        if ((mods & ModifierKeys.Control) != 0)
        {
            var rest = mods & ~ModifierKeys.Control;
            // Ctrl＋＋ − 0：拡大中は画像の倍率、一覧ではタイルの大きさ（JIS 配列の ; のキーも＋）
            if (rest is ModifierKeys.None or ModifierKeys.Shift)
            {
                var handled = true;
                switch (key)
                {
                    case Key.OemPlus or Key.Add:
                        if (model.IsZoomed) ZoomBy(1.25); else model.StepTileSize(larger: true);
                        break;
                    case Key.OemMinus or Key.Subtract:
                        if (model.IsZoomed) ZoomBy(1 / 1.25); else model.StepTileSize(larger: false);
                        break;
                    case Key.D0 or Key.NumPad0:
                        if (model.IsZoomed) SetZoom(null); else model.ResetTileSize();
                        break;
                    default:
                        handled = false;
                        break;
                }
                if (handled)
                {
                    e.Handled = true;
                    return;
                }
            }
            if (e.IsRepeat) return;
            // コピー（キーはエクスプローラーに合わせる。Ctrl+Shift+C がパス）・すべてを選択
            switch (key, rest)
            {
                case (Key.C, ModifierKeys.None): model.CopyImage(); break;
                case (Key.C, ModifierKeys.Shift): model.CopyPath(); break;
                case (Key.C, ModifierKeys.Alt): model.CopyFile(); break;
                case (Key.A, ModifierKeys.None): model.SelectAll(); break;
                case (Key.Z, ModifierKeys.None): model.Undo(); break; // ごみ箱に入れた・移した・名前を変えたのを戻す
                case (Key.N, ModifierKeys.Shift): NewFolder(); break; // 新しいフォルダ（エクスプローラーと同じ）
                case (Key.D, ModifierKeys.None): model.ToggleFavorite(); break; // お気に入りに足す / 外す（ブラウザと同じ）
                case (Key.R, ModifierKeys.None) when model.IsZoomed: Rotate(clockwise: true); break;
                case (Key.L, ModifierKeys.None) when model.IsZoomed: Rotate(clockwise: false); break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        if (mods == ModifierKeys.Alt && key == Key.Up && !e.IsRepeat)
        {
            model.GoUp(); // エクスプローラーと同じ
            e.Handled = true;
            return;
        }
        if ((mods & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return;

        // 押しっぱなしでくり返すのは移動だけ（あとで入れるコピーなどが何回も起きないように）
        var isMove = key is Key.Left or Key.Right or Key.Up or Key.Down or Key.H or Key.J or Key.K or Key.L
                         or Key.N or Key.P or Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.Z;
        if (e.IsRepeat && !isMove)
        {
            e.Handled = true;
            return;
        }

        // vim と同じ：gg で先頭、G で最後（g を 2 回すばやく）。Home・End も（Shift なら範囲を広げる。拡大中は 1 枚ずつ）
        if (key == Key.G && !shift)
        {
            var now = DateTime.UtcNow;
            if (now - lastG < TimeSpan.FromMilliseconds(600))
            {
                model.SelectEdge(last: false);
                lastG = DateTime.MinValue;
            }
            else
            {
                lastG = now;
            }
            e.Handled = true;
            return;
        }
        lastG = DateTime.MinValue;
        switch (key)
        {
            case Key.G when shift: model.SelectEdge(last: true); e.Handled = true; return;
            case Key.Home: model.SelectEdge(last: false, extend: shift && !model.IsZoomed); e.Handled = true; return;
            case Key.End: model.SelectEdge(last: true, extend: shift && !model.IsZoomed); e.Handled = true; return;
        }

        // どちらの画面でも使うキー
        switch (key)
        {
            case Key.Y when shift: model.CopyFile(); e.Handled = true; return;
            case Key.Y: model.CopyImage(); e.Handled = true; return;
            case Key.C when !shift: model.CopyPath(); e.Handled = true; return;
            case Key.O: model.OpenInDefaultApp(); e.Handled = true; return;
            case Key.S: model.CycleSortOrder(forward: !shift); e.Handled = true; return;
            case Key.I: model.ShowInfo = !model.ShowInfo; e.Handled = true; return;
            // ごみ箱へ（エクスプローラーと同じ Delete。Backspace は今までどおり上のフォルダへ・一覧に戻る）
            case Key.Delete when !shift: MoveToRecycleBin(); e.Handled = true; return;
            case Key.F2: Rename(); e.Handled = true; return; // 名前の変更（エクスプローラーと同じ）
            // お気に入りのフォルダへ（1〜9 番目）
            case >= Key.D1 and <= Key.D9 when !shift: model.OpenFavorite(key - Key.D1); e.Handled = true; return;
            // Shift＋1〜9：選んでいる画像を、その番号のお気に入りのフォルダへ移す（見ながら振り分ける）
            case >= Key.D1 and <= Key.D9: model.MoveToFavorite(key - Key.D1); e.Handled = true; return;
            case >= Key.NumPad1 and <= Key.NumPad9: model.OpenFavorite(key - Key.NumPad1); e.Handled = true; return;
        }

        if (model.IsZoomed)
        {
            switch (key)
            {
                case Key.Left or Key.Up or Key.H or Key.K or Key.P: model.MoveImage(-1); break;
                case Key.Right or Key.Down or Key.L or Key.J or Key.N: model.MoveImage(1); break;
                case Key.R: Rotate(clockwise: !shift); break; // 見るだけの回転（r で右、R で左）
                // Space はクイックルック（Mac の Finder）と同じく、開く・閉じるのくり返し
                case Key.Escape or Key.Enter or Key.Back or Key.Q or Key.Space: model.CloseZoom(); break;
                // ＋ は US 配列の = ・JIS 配列の ; のキー（Mac 版の + = ; と同じ）
                case Key.OemPlus or Key.Add: ZoomBy(1.25); break;
                case Key.OemMinus or Key.Subtract: ZoomBy(1 / 1.25); break;
                case Key.D0 or Key.NumPad0: SetZoom(1); break;
                case Key.F: SetZoom(null); break;
                default: return;
            }
            e.Handled = true;
            return;
        }

        var columns = model.Columns;
        switch (key)
        {
            // Shift＋矢印で範囲を広げる（h j k l は Mac 版と同じく広げない）
            case Key.Left: model.MoveSelection(-1, extend: shift); break;
            case Key.Right: model.MoveSelection(1, extend: shift); break;
            case Key.Up: model.MoveSelection(-columns, extend: shift); break;
            case Key.Down: model.MoveSelection(columns, extend: shift); break;
            case Key.H: model.MoveSelection(-1); break;
            case Key.L: model.MoveSelection(1); break;
            case Key.K: model.MoveSelection(-columns); break;
            case Key.J: model.MoveSelection(columns); break;
            case Key.Enter or Key.Space: model.Zoom(); break;
            case Key.Escape: model.ClearSelection(); break;
            case Key.R: model.Reload(); break;
            case Key.Back: model.GoUp(); break;
            case Key.Z: model.StepTileSize(larger: !shift); break;
            default: return; // ほかのキーは ScrollViewer などに任せる（PageUp・Home など）
        }
        e.Handled = true;
    }

    /// <summary>選んでいるタイルの行が見えるところまで、最小限だけスクロールする</summary>
    private void ScrollToSelected()
    {
        if (model.Selected == null) return;
        var row = model.RowIndexOf(model.Selected);
        if (row < 0) return;
        Dispatcher.BeginInvoke(() =>
        {
            // まだ作られていない（画面の外の）行なら、先に作らせる
            if (RowsView.ItemContainerGenerator.ContainerFromIndex(row) is not FrameworkElement container)
            {
                FindRowsPanel()?.BringIndexIntoViewPublic(row);
                RowsView.UpdateLayout();
                container = (FrameworkElement)RowsView.ItemContainerGenerator.ContainerFromIndex(row);
            }
            container?.BringIntoView();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private VirtualizingStackPanel? FindRowsPanel() => FindChild<VirtualizingStackPanel>(RowsView);

    private static T? FindChild<T>(DependencyObject parent) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
        {
            var child = VisualTreeHelper.GetChild(parent, i);
            if (child is T found) return found;
            if (FindChild<T>(child) is { } deeper) return deeper;
        }
        return null;
    }

    // MARK: - 上の操作

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = L.T("フォルダを開く"), InitialDirectory = model.Folder ?? "" };
        if (dialog.ShowDialog(this) == true) model.Open(dialog.FolderName);
    }

    private void Reload_Click(object sender, RoutedEventArgs e) => model.Reload();

    private void GoUp_Click(object sender, RoutedEventArgs e) => model.GoUp();

    private void Crumb_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is Crumb crumb) model.OpenCrumb(crumb.Path);
    }

    /// <summary>道すじが長いときは、右端（いまいる場所）が見えるように</summary>
    private void Breadcrumbs_SizeChanged(object sender, SizeChangedEventArgs e) => BreadcrumbScroll.ScrollToRightEnd();
    private void Info_Click(object sender, RoutedEventArgs e) => model.ShowInfo = !model.ShowInfo;

    // MARK: - 新しい版のお知らせ

    private UpdateInfo? update;

    private void ShowUpdate(UpdateInfo info)
    {
        update = info;
        UpdateText.Text = "✨ " + L.F("新しい版 Hayami {0} が出ています", info.Version);
        UpdateBar.Visibility = Visibility.Visible;
    }

    private void UpdateOpen_Click(object sender, RoutedEventArgs e)
    {
        if (update != null) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(update.Url) { UseShellExecute = true });
    }

    private void UpdateSkip_Click(object sender, RoutedEventArgs e)
    {
        if (update != null) model.SkipVersion(update.Version);
        UpdateBar.Visibility = Visibility.Collapsed;
        RowsView.Focus();
    }

    private void UpdateClose_Click(object sender, RoutedEventArgs e)
    {
        UpdateBar.Visibility = Visibility.Collapsed;
        RowsView.Focus();
    }

    /// <summary>外観のボタン：3 つから選ぶメニューを出す（いま選んでいるものに印）。下に新しい版の確かめ方も</summary>
    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = (UIElement)sender,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        foreach (var (theme, title) in new[] { ("System", "システムに合わせる"), ("Light", "ライト"), ("Dark", "ダーク") })
        {
            var item = new MenuItem { Header = L.T(title), IsCheckable = true, IsChecked = model.Theme == theme };
            item.Click += (_, _) => model.Theme = theme;
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var auto = new MenuItem { Header = L.T("新しい版を確かめる（1 日 1 回）"), IsCheckable = true, IsChecked = model.CheckUpdates };
        auto.Click += (_, _) => model.CheckUpdates = auto.IsChecked;
        menu.Items.Add(auto);
        var now = new MenuItem { Header = L.T("今すぐ新しい版を確かめる") };
        now.Click += async (_, _) =>
        {
            if (await model.CheckForUpdate(force: true) is { } found) ShowUpdate(found);
            else MessageBox.Show(this, L.T("いまの版がいちばん新しい版です（または GitHub につながりませんでした）"), "Hayami");
        };
        menu.Items.Add(now);
        menu.Closed += (_, _) => RowsView.Focus();
        menu.IsOpen = true;
    }
    private void OpenMap_Click(object sender, RoutedEventArgs e) => model.OpenMap();

    /// <summary>お気に入りのボタン：足す / 外すと、お気に入りのフォルダの一覧（1〜9 の番号つき）</summary>
    private void Favorites_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = (UIElement)sender,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        var toggle = new MenuItem
        {
            Header = L.T(model.IsFavorite ? "このフォルダをお気に入りから外す" : "このフォルダをお気に入りに追加"),
            InputGestureText = "Ctrl+D",
            IsEnabled = model.Folder != null,
        };
        toggle.Click += (_, _) => model.ToggleFavorite();
        menu.Items.Add(toggle);
        if (model.Favorites.Count > 0) menu.Items.Add(new Separator());
        for (var i = 0; i < model.Favorites.Count; i++)
        {
            var index = i;
            var item = new MenuItem
            {
                Header = KnownFolders.DisplayName(model.Favorites[i]),
                InputGestureText = i < 9 ? (i + 1).ToString() : "",
                ToolTip = model.Favorites[i],
            };
            item.Click += (_, _) => model.OpenFavorite(index);
            menu.Items.Add(item);
        }
        if (model.Favorites.Count > 0)
        {
            // 見ながら振り分ける（Shift＋1〜9）
            menu.Items.Add(new Separator());
            var move = new MenuItem { Header = L.T("選んでいる画像を移す"), IsEnabled = model.Targets().Count > 0 };
            for (var i = 0; i < model.Favorites.Count; i++)
            {
                var index = i;
                var sub = new MenuItem
                {
                    Header = KnownFolders.DisplayName(model.Favorites[i]),
                    InputGestureText = i < 9 ? $"Shift+{i + 1}" : "",
                    ToolTip = model.Favorites[i],
                };
                sub.Click += (_, _) => model.MoveToFavorite(index);
                move.Items.Add(sub);
            }
            menu.Items.Add(move);
        }
        menu.Closed += (_, _) => RowsView.Focus();
        menu.IsOpen = true;
    }

    /// <summary>並び順のボタン：4 つから選ぶメニューを出す（いまの並び順に印）</summary>
    private void Sort_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu
        {
            PlacementTarget = (UIElement)sender,
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom,
        };
        foreach (var option in model.SortOptions)
        {
            var item = new MenuItem { Header = option.Title, IsCheckable = true, IsChecked = model.SortOrder == option.Order };
            item.Click += (_, _) => model.SortOrder = option.Order;
            menu.Items.Add(item);
        }
        menu.Closed += (_, _) => RowsView.Focus();
        menu.IsOpen = true;
    }
}
