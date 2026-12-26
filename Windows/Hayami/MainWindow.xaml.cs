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
        ApplyUiScale();
        model.ScrollRequested += ScrollToSelected;
        model.TagsChanged += UpdateTagWindow;
        model.AskChoice = (title, message, choices) => ChoiceDialog.Ask(this, title, message, choices);
        GiveFeedback += Inside_GiveFeedback;
        Crop.SelectionChanged += UpdateCropHint;
        Markup.StateChanged += UpdateMarkBar;
        // 選び直したら、そのタイルが見えるところまでスクロール
        model.FilesChanging += StopVideo;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(FolderModel.UiScale)) ApplyUiScale();
            else if (e.PropertyName == nameof(FolderModel.Selected))
            {
                ScrollToSelected();
                if (model.IsZoomed) LoadZoomImage();
            }
            else if (e.PropertyName == nameof(FolderModel.IsZoomed))
            {
                EndCrop();
                ApplyFullScreenLook();
                if (!model.IsZoomed) EndMarkup();
                if (model.IsZoomed) LoadZoomImage();
                else
                {
                    ZoomImage.Source = null; // 大きな画像を持ちっぱなしにしない
                    zoomSource = null;
                    zoomPath = null;
                    zoomCache.Clear();
                    StopVideo();
                }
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
        Resources["ZoomFrameBrush"] = active && !isFullScreen ? accent : Brushes.Transparent;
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
        // フォルダはごみ箱に入れない・影も付けないので、その項目を隠す
        if (sender is FrameworkElement { ContextMenu: { } menu, DataContext: TileViewModel tile })
        {
            foreach (var item in menu.Items.OfType<FrameworkElement>().Where(i => Equals(i.Tag, "trash") || Equals(i.Tag, "image")))
                item.Visibility = tile.IsFolder || (tile.IsVideo && Equals(item.Tag, "image"))
                    ? Visibility.Collapsed : Visibility.Visible;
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
    private void CopyShadow_Click(object sender, RoutedEventArgs e) => model.CopyImageWithShadow();
    private void SaveShadow_Click(object sender, RoutedEventArgs e) => model.SaveWithShadow();
    private async void CopyJpeg_Click(object sender, RoutedEventArgs e) => await model.CopyAsJpeg();
    private async void SaveJpeg_Click(object sender, RoutedEventArgs e) => await model.SaveAsJpeg();
    private void OpenDefault_Click(object sender, RoutedEventArgs e) => model.OpenInDefaultApp();
    private void Reveal_Click(object sender, RoutedEventArgs e) => model.RevealInExplorer();
    private void Recycle_Click(object sender, RoutedEventArgs e) => MoveToRecycleBin();
    private void Rename_Click(object sender, RoutedEventArgs e) => Rename();

    private void NewFolder() =>
        model.NewFolder(name => NameDialog.Ask(this, L.T("新しいフォルダー"), L.T("フォルダーの名前を入れてください。"), name, name.Length));

    private void Rename()
    {
       
        model.Rename((name, isFolder) =>
        {
            var ext = isFolder ? "" : Path.GetExtension(name);
            return NameDialog.Ask(this, L.T("名前の変更"), L.T("新しい名前を入れてください。"), name, name.Length - ext.Length);
        });
        ResumeVideo();
    }

    // MARK: - フォルダのタイルへドラッグ（Hayami の中で移動）

    /// <summary>Hayami の中から始めたドラッグか（ほかのアプリからのドラッグでは移さない）</summary>
    private bool draggingInside;
    private string[]? draggedPaths;

    private static TileViewModel? FolderTile(object sender) =>
        (sender as FrameworkElement)?.DataContext is TileViewModel { IsFolder: true } tile ? tile : null;

    private void Tile_DragOver(object sender, DragEventArgs e)
    {
        var tile = FolderTile(sender);
        if (!draggingInside)
        {
            // 外から：フォルダの上ならそのフォルダへ。それ以外は窓（Window_DragOver）に任せる
            if (tile != null && ReceiveDragOver(e, tile.Item.Path)) tile.IsDropTarget = e.Effects != DragDropEffects.None;
            return;
        }
        if (tile == null || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        InsideDragOver(e, tile.Item.Path);
        tile.IsDropTarget = true;
    }

    private void Tile_DragLeave(object sender, DragEventArgs e)
    {
        movingInside = false;
        if (FolderTile(sender) is { } tile) tile.IsDropTarget = false;
    }

    private void Tile_Drop(object sender, DragEventArgs e)
    {
        var tile = FolderTile(sender);
        if (tile == null) return;
        tile.IsDropTarget = false;
        if (!draggingInside && ReceiveDrop(e, tile.Item.Path)) return;
        if (draggingInside) InsideDrop(e, tile.Item.Path);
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
            var yes = MessageBox.Show(this, message, "Hayami", MessageBoxButton.YesNo, MessageBoxImage.Warning,
                                      MessageBoxResult.No) == MessageBoxResult.Yes;
            StopVideo();
            return yes;
        });
        ResumeVideo();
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
        else if (!shift && model.IsMarked(tile) && (ctrl || model.MarkedCount > 1))
        {
            // 何枚か選んでいる中の 1 枚をつかんだときは、まとめてドラッグできるよう、
            // 選び直す（Ctrl なら外す）のは、ドラッグせずに離したときにする（エクスプローラーと同じ）
            deferredClick = tile;
            deferredCtrl = ctrl;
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
    private bool deferredCtrl;

    private void Tile_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (deferredClick != null && (sender as FrameworkElement)?.DataContext == deferredClick)
        {
            model.Click(deferredClick, ctrl: deferredCtrl, shift: false);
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
        draggedPaths = targets.Select(t => t.Item.Path).ToArray();
        var outside = move ? draggedPaths : draggedPaths.Select(HayamiPng.ForSharing).OfType<string>().ToArray();
        if (outside.Length == 0) return;
        var data = new DataObject(DataFormats.FileDrop, outside);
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
            draggingInside = movingInside = false;
            HideDropHint();
        }
    }

    // MARK: - 見出しへのドロップと、端での自動スクロール

    private static HeaderViewModel? Header(object sender) => (sender as FrameworkElement)?.DataContext as HeaderViewModel;

    private void Header_DragOver(object sender, DragEventArgs e)
    {
        if (!draggingInside)
        {
            if (Header(sender) is { } target && ReceiveDragOver(e, target.Folder)) target.IsDropTarget = e.Effects != DragDropEffects.None;
            return;
        }
        if (Header(sender) is not { } header || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        InsideDragOver(e, header.Folder);
        header.IsDropTarget = true;
    }

    private void Header_DragLeave(object sender, DragEventArgs e)
    {
        movingInside = false;
        if (Header(sender) is { } header) header.IsDropTarget = false;
    }

    private void Header_Drop(object sender, DragEventArgs e)
    {
        if (Header(sender) is not { } header) return;
        header.IsDropTarget = false;
        if (!draggingInside && ReceiveDrop(e, header.Folder)) return;
        if (draggingInside) InsideDrop(e, header.Folder);
    }

    /// <summary>端から何ピクセルで送り始めるか・いちばん端での速さ（1 秒あたり）</summary>
    private const double ScrollZone = 60, ScrollSpeed = 1200;
    private DateTime lastAutoScroll;

    /// <summary>
    /// ドラッグ中、一覧の上下の端にあるあいだスクロールする（エクスプローラーと同じ動き）。
    /// DragOver はマウスを止めていても繰り返し来るので、前回からの時間で送る量を決める
    /// </summary>
    private void RowsView_PreviewDragOver(object sender, DragEventArgs e)
    {
        if (FindChild<ScrollViewer>(RowsView) is not { } scroll) return;
        var y = e.GetPosition(RowsView).Y;
        var fromBottom = RowsView.ActualHeight - y;
        var direction = y < ScrollZone ? -(ScrollZone - y) / ScrollZone
            : fromBottom < ScrollZone ? (ScrollZone - fromBottom) / ScrollZone
            : 0;
        var now = DateTime.UtcNow;
        var seconds = Math.Min((now - lastAutoScroll).TotalSeconds, 0.05);
        lastAutoScroll = now;
        if (direction != 0) scroll.ScrollToVerticalOffset(scroll.VerticalOffset + direction * ScrollSpeed * seconds);
    }

    // MARK: - 拡大

    /// <summary>倍率。null なら窓に合わせる（TUI 版の f）、1 なら等倍（TUI 版の 0）</summary>
    private double? zoomScale;
    /// <summary>窓に合わせたときの倍率（＋ − の基準）</summary>
    private double fitScale = 1;
    private BitmapSource? zoomSource;
    private int zoomLoadId;
    /// <summary>いま出している画像のファイル</summary>
    private string? zoomPath;
    private readonly ZoomCache zoomCache = new();

    /// <summary>元の画像を裏で読み込む（大きな画像でも画面が固まらないように）</summary>
    private async void LoadZoomImage()
    {
        var tile = model.Selected;
        if (tile == null) return;
        // 書き込みを保存すると読み直しが来る。同じファイルなら編集を続ける
        if (IsMarking && tile.Item.Path == markPath) return;
        EndMarkup();
        var id = ++zoomLoadId;
        var path = tile.Item.Path;
        if (tile.IsVideo)
        {
            EndCrop();
            zoomSource = null;
            zoomPath = null;
            zoomCache.Clear();
            ZoomImage.Source = null;
            ZoomMessage.Visibility = Visibility.Collapsed;
            zoomRotation = 0;
            model.ZoomStatus = null;
            StartVideo(path);
            return;
        }
        StopVideo();
        string? next = model.NeighborImage(1), previous = model.NeighborImage(-1);
        var loading = zoomCache.Get(path, next, previous);
        // すぐ読めなければ、一覧の縮小画像を先に出しておく（HEIC は読み解くのに時間がかかる）
        if (path != zoomPath && await Task.WhenAny(loading, Task.Delay(60)) != loading) await ShowPreview(tile, loading, id);
        var image = await loading;
        if (id != zoomLoadId || !model.IsZoomed) return; // 読んでいる間に次の画像へ移った
        EndCrop(); // 次の画像へ移ったら、トリミングはやめる
        zoomSource = image;
        zoomPath = path;
        ZoomImage.Source = image;
        ZoomMessage.Visibility = image == null ? Visibility.Visible : Visibility.Collapsed;
        zoomScale = null; // 画像を変えたら窓に合わせる（Mac 版と同じ）
        zoomRotation = 0; // 回した向きも元に戻す
        ApplyZoom();
        // 見ている間に、次と前の画像を読んでおく
        await zoomCache.Prefetch(next);
        if (id == zoomLoadId && model.IsZoomed) await zoomCache.Prefetch(previous);
    }

    /// <summary>読み終わるまでの間、縮小画像を本物と同じ大きさ・場所に出す（読めたら差し替わる）</summary>
    private async Task ShowPreview(TileViewModel tile, Task loading, int id)
    {
        var path = tile.Item.Path;
        var ready = tile.Thumbnail;
        var (thumbnail, size) = await Task.Run(() => (ready ?? ShellThumbnail.Get(path, 256), ImageInfo.PixelSize(path)));
        if (id != zoomLoadId || !model.IsZoomed || loading.IsCompleted || thumbnail == null || size is not { } pixels) return;
        double w = pixels.Width, h = pixels.Height;
        // 縦横が縮小画像と逆なら、向きの情報で回して見せる写真
        if (w > h != thumbnail.PixelWidth > thumbnail.PixelHeight && w != h && thumbnail.PixelWidth != thumbnail.PixelHeight) (w, h) = (h, w);
        EndCrop();
        zoomSource = null; // 本物が来るまで、拡大・トリミングなどはしない
        zoomPath = null;
        zoomScale = null;
        zoomRotation = 0;
        model.ZoomStatus = null;
        ZoomMessage.Visibility = Visibility.Collapsed;
        var dpi = VisualTreeHelper.GetDpi(this);
        w /= dpi.DpiScaleX;
        h /= dpi.DpiScaleY;
        double vw = Math.Max(ZoomPanel.ActualWidth - 4, 1), vh = Math.Max(ZoomPanel.ActualHeight - 4, 1);
        var fit = Math.Min(1, Math.Min(vw / w, vh / h));
        ZoomScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        ZoomScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
        ZoomImage.LayoutTransform = Transform.Identity;
        ZoomImage.Width = w * fit;
        ZoomImage.Height = h * fit;
        ZoomImage.Source = thumbnail;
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

    // MARK: - トリミング（元のファイルは変えない。切り取った分をコピーするか、別のファイルに保存する）

    private bool IsCropping => Crop.Visibility == Visibility.Visible;

    /// <summary>
    /// 切り取る元の画像。拡大表示の画像（zoomSource）は裏のスレッドで読んでいて、こちらのスレッドからは切り取れない
    /// （Freeze で「別のスレッドに所有されている」と落ちた）ので、トリミングを始めるときにこちらで読み直す
    /// </summary>
    private BitmapSource? cropSource;

    private void StartCrop()
    {
        if (zoomSource == null || IsCropping || model.Selected is not { } tile) return;
        cropSource = ClipboardCopy.LoadOriented(tile.Item.Path);
        if (cropSource == null)
        {
            model.ShowToast(L.T("画像を開けません"));
            return;
        }
        Crop.Visibility = Visibility.Visible;
        CropHint.Visibility = Visibility.Visible;
        Crop.UpdateLayout();
        Crop.Reset();
    }

    private void EndCrop()
    {
        if (!IsCropping) return;
        Crop.Visibility = Visibility.Collapsed;
        CropHint.Visibility = Visibility.Collapsed;
        cropSource = null; // 大きな画像を持ちっぱなしにしない
    }

    /// <summary>見えている向き（回して見ているならその向き）の画像</summary>
    private BitmapSource? ShownSource()
    {
        if (cropSource == null) return null;
        if (zoomRotation == 0) return cropSource;
        return new TransformedBitmap(cropSource, new RotateTransform(90 * zoomRotation));
    }

    /// <summary>枠の範囲を、画像の画素の範囲に</summary>
    private Int32Rect CropPixels(BitmapSource shown)
    {
        var f = Crop.Fraction;
        int w = shown.PixelWidth, h = shown.PixelHeight;
        var x = Math.Clamp((int)Math.Round(f.X * w), 0, w - 1);
        var y = Math.Clamp((int)Math.Round(f.Y * h), 0, h - 1);
        var cw = Math.Clamp((int)Math.Round(f.Width * w), 1, w - x);
        var ch = Math.Clamp((int)Math.Round(f.Height * h), 1, h - y);
        return new Int32Rect(x, y, cw, ch);
    }

    private BitmapSource? Cropped()
    {
        if (ShownSource() is not { } shown) return null;
        return new CroppedBitmap(shown, CropPixels(shown));
    }

    private void UpdateCropHint()
    {
        if (!IsCropping || ShownSource() is not { } shown) return;
        var r = CropPixels(shown);
        CropHintText.Text = L.F("{0} × {1}　Enter：コピー　Shift+Enter：影を付けてコピー　Ctrl+S：保存　Ctrl+Shift+S：影を付けて保存　Esc：やめる", r.Width, r.Height);
    }

    private void CropCopy(bool shadow)
    {
        BitmapSource? image;
        try
        {
            image = Cropped();
        }
        catch
        {
            image = null;
        }
        if (image == null)
        {
            model.ShowToast(L.T("コピーできませんでした"));
            return;
        }
        var ok = shadow ? ShadowImage.CopyBitmap(image) : ClipboardCopy.CopyBitmap(image);
        model.ShowToast(ok
            ? (shadow ? L.T("切り取って影を付けてコピーしました") : L.T("切り取ってコピーしました"))
            : L.T("コピーできませんでした"));
        // 枠はそのまま（影なし・影ありを続けてコピーしたり、少し直してもう一度コピーしたりできるように）。やめるのは Esc
    }

    /// <summary>切り取って保存（「名前_crop.png」）。shadow なら影も付けて「名前_crop_shadow.png」</summary>
    private void CropSave(bool shadow)
    {
        if (model.Selected is not { } tile) return;
        BitmapSource? image;
        try
        {
            image = Cropped();
        }
        catch
        {
            image = null;
        }
        string? saved = null;
        try
        {
            if (image != null)
                saved = shadow ? ShadowImage.SaveNew(ShadowImage.Render(image), tile.Item.Path, "_crop_shadow")
                               : ShadowImage.SaveNew(image, tile.Item.Path, "_crop");
        }
        catch
        {
            saved = null;
        }
        model.ShowToast(saved != null ? L.F("切り取って保存しました：{0}", System.IO.Path.GetFileName(saved)) : L.T("保存できませんでした"));
        // 保存のあとも枠はそのまま（コピーと同じ）
    }

    private void StartCrop_Click(object sender, RoutedEventArgs e) => StartCrop();
    private void CropCopy_Click(object sender, RoutedEventArgs e) => CropCopy(shadow: false);
    private void CropCopyShadow_Click(object sender, RoutedEventArgs e) => CropCopy(shadow: true);
    private void CropSave_Click(object sender, RoutedEventArgs e) => CropSave(shadow: false);
    private void CropSaveShadow_Click(object sender, RoutedEventArgs e) => CropSave(shadow: true);
    private void CancelCrop_Click(object sender, RoutedEventArgs e) => EndCrop();

    /// <summary>拡大表示の右クリック：ふだんは「トリミング」とコピー、トリミング中は切り取ったものをどうするか</summary>
    private void ZoomPanel_ContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (zoomSource == null)
        {
            e.Handled = true;
            return;
        }
        if (IsMarking)
        {
            e.Handled = true;
            return;
        }
        if (sender is FrameworkElement { ContextMenu: { } menu })
        {
            foreach (var item in menu.Items.OfType<FrameworkElement>())
            {
                var show = Equals(item.Tag, IsCropping ? "crop" : "view");
                item.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            }
        }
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
        if (IsCropping) return; // トリミング中のドラッグは枠（CropOverlay）に任せる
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
        if (IsFavoritePopupOpen)
        {
            HandleFavoriteKey(e);
            return;
        }
        if (IsTagWindowOpen)
        {
            HandleTagKey(e);
            return;
        }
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

        // F11：全画面（どの画面でも）。拡大中の Esc は、まず全画面をやめる（トリミング・書き込み中の Esc はそれぞれの意味のまま）
        if (key == Key.F11 && mods == ModifierKeys.None)
        {
            if (!e.IsRepeat) ToggleFullScreen();
            e.Handled = true;
            return;
        }
        if (key == Key.Escape && isFullScreen && model.IsZoomed && !IsMarking && Crop.Visibility != Visibility.Visible)
        {
            if (!e.IsRepeat) ToggleFullScreen();
            e.Handled = true;
            return;
        }

        if (IsMarking)
        {
            if (HandleMarkKey(e)) e.Handled = true;
            return;
        }

        // トリミング中：Enter でコピー（Shift なら影も）・Ctrl+S で保存・Esc でやめる。
        // Ctrl+C・Ctrl+Shift+Alt+C も切り取った分に。ほかのキー（拡大・縮小など）はいつもどおり
        if (IsCropping && !e.IsRepeat)
        {
            var handled = true;
            switch (key, mods)
            {
                case (Key.Enter, ModifierKeys.None): CropCopy(shadow: false); break;
                case (Key.Enter, ModifierKeys.Shift): CropCopy(shadow: true); break;
                case (Key.C, ModifierKeys.Control): CropCopy(shadow: false); break;
                case (Key.C, ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt): CropCopy(shadow: true); break;
                case (Key.S, ModifierKeys.Control): CropSave(shadow: false); break;
                case (Key.S, ModifierKeys.Control | ModifierKeys.Shift): CropSave(shadow: true); break; // マニュアル用の画像に
                case (Key.Escape, _) or (Key.T, ModifierKeys.None): EndCrop(); break;
                default: handled = false; break;
            }
            if (handled)
            {
                e.Handled = true;
                return;
            }
        }

        if ((mods & ModifierKeys.Control) != 0)
        {
            var rest = mods & ~ModifierKeys.Control;
            // Ctrl+Alt＋＋ − 0：画面の大きさ（詳細の欄・ツールバーなど。Mac 版の ⌃⌘＋ に当たる。JIS 配列の＋は Shift も付く）
            if (rest is ModifierKeys.Alt or (ModifierKeys.Alt | ModifierKeys.Shift))
            {
                var done = true;
                switch (key)
                {
                    case Key.OemPlus or Key.Add: model.StepUiScale(larger: true); break;
                    case Key.OemMinus or Key.Subtract: model.StepUiScale(larger: false); break;
                    case Key.D0 or Key.NumPad0: model.ResetUiScale(); break;
                    default: done = false; break;
                }
                if (done)
                {
                    e.Handled = true;
                    return;
                }
            }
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
                case (Key.C, ModifierKeys.Shift | ModifierKeys.Alt): model.CopyImageWithShadow(); break; // 影を付けてコピー
                case (Key.A, ModifierKeys.None): model.SelectAll(); break;
                case (Key.OemComma, ModifierKeys.None): OpenSettings(); break; // 設定（Mac 版の ⌘, と同じ）
                case (Key.OemQuestion, ModifierKeys.None): OpenKeyHelp(); break; // キーの一覧（Mac 版の ⌘/ と同じ）
                case (Key.Z, ModifierKeys.None): model.Undo(); break; // ごみ箱に入れた・移した・名前を変えたのを戻す
                case (Key.N, ModifierKeys.Shift): NewFolder(); break; // 新しいフォルダ（エクスプローラーと同じ）
                case (Key.O, ModifierKeys.None): OpenFolder_Click(this, new RoutedEventArgs()); break; // 見るフォルダを選ぶ（Mac 版の ⌘O と同じ）
                case (Key.E, ModifierKeys.None): model.OpenFolderInExplorer(); break; // 表示中のフォルダをエクスプローラーで（Shift+O と同じ）
                case (Key.D, ModifierKeys.None): model.ToggleFavorite(); break; // お気に入りに足す / 外す（ブラウザと同じ）
                case (Key.R, ModifierKeys.None) when model.IsZoomed: Rotate(clockwise: true); break;
                case (Key.L, ModifierKeys.None) when model.IsZoomed: Rotate(clockwise: false); break;
                default: return;
            }
            e.Handled = true;
            return;
        }
        // キーの一覧：F1・?（Shift+/）
        if (!e.IsRepeat && ((key == Key.F1 && mods == ModifierKeys.None) || (key == Key.OemQuestion && mods == ModifierKeys.Shift)))
        {
            OpenKeyHelp();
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
            case Key.O when shift: model.OpenFolderInExplorer(); e.Handled = true; return; // 表示中のフォルダをエクスプローラーで
            case Key.O: model.OpenInDefaultApp(); e.Handled = true; return;
            case Key.S: model.CycleSortOrder(forward: !shift); e.Handled = true; return;
            case Key.V: model.CycleMediaFilter(forward: !shift); e.Handled = true; return; // すべて → 写真 → 動画
            case Key.U when !shift: model.IncludesSubfolders = !model.IncludesSubfolders; e.Handled = true; return; // サブフォルダも表示
            case Key.I: model.ShowInfo = !model.ShowInfo; e.Handled = true; return;
            // ごみ箱へ（エクスプローラーと同じ Delete。Backspace は今までどおり上のフォルダへ・一覧に戻る）
            case Key.Delete when !shift: MoveToRecycleBin(); e.Handled = true; return;
            case Key.F2: Rename(); e.Handled = true; return; // 名前の変更（エクスプローラーと同じ）
            case Key.X: StartCapture(here: shift); e.Handled = true; return; // 撮る（Shift なら、開いているフォルダへ）
            case Key.B when shift: model.ShowSidebar = !model.ShowSidebar; e.Handled = true; return; // 左のお気に入り
            // タグ（拡大中の t はトリミングなので Shift+T）
            case Key.T when (shift || !model.IsZoomed) && !IsCropping: model.OpenTagPopup(); e.Handled = true; return;
            case Key.B when !shift && (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0:
                OpenFavoritePopup(); e.Handled = true; return; // お気に入りの一覧
            // 0 は撮影の保存先（拡大中の 0 は「実際のサイズ」「最初から」なので、開くのは一覧のときだけ）
            case Key.D0 or Key.NumPad0 when !shift && !model.IsZoomed: model.OpenCaptureFolder(); e.Handled = true; return;
            case Key.D0 when shift: model.MoveToCaptureFolder(); e.Handled = true; return;
            // お気に入りのフォルダへ（1〜9 番目）
            case >= Key.D1 and <= Key.D9 when !shift: model.OpenFavorite(key - Key.D1); e.Handled = true; return;
            // Shift＋1〜9：選んでいる画像を、その番号のお気に入りのフォルダへ移す（見ながら振り分ける）
            case >= Key.D1 and <= Key.D9: model.MoveToFavorite(key - Key.D1); e.Handled = true; return;
            case >= Key.NumPad1 and <= Key.NumPad9: model.OpenFavorite(key - Key.NumPad1); e.Handled = true; return;
        }

        // 動画の拡大中：Shift+Space で再生 / 一時停止、Shift+← → で 10 秒。画像だけのキーは何もしない
        if (model.IsZoomed && model.Selected is { IsVideo: true })
        {
            // ↑↓ で音量、m で音のオン / オフ。再生していないときの ↑↓ は、いつもどおり前後へ
            if (player != null && !shift && key is Key.D0 or Key.NumPad0)
            {
                RestartVideo();
                e.Handled = true;
                return;
            }
            if (player != null && !shift && key is Key.Up or Key.Down or Key.M)
            {
                if (key == Key.M) ToggleMute();
                else ChangeVolume(key == Key.Up ? 10 : -10);
                e.Handled = true;
                return;
            }
            if (shift && key is Key.Space or Key.Left or Key.Right)
            {
                if (key == Key.Space) TogglePlay();
                else SeekVideo(key == Key.Left ? -10 : 10);
                e.Handled = true;
                return;
            }
            if (key is Key.R or Key.T or Key.E or Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract or Key.D0 or Key.NumPad0)
            {
                e.Handled = true;
                return;
            }
        }

        if (model.IsZoomed)
        {
            switch (key)
            {
                case Key.Left or Key.Up or Key.H or Key.K or Key.P: model.MoveImage(-1); break;
                case Key.Right or Key.Down or Key.L or Key.J or Key.N: model.MoveImage(1); break;
                case Key.R: Rotate(clockwise: !shift); break; // 見るだけの回転（r で右、R で左）
                case Key.T when !shift: StartCrop(); break; // トリミング
                case Key.E when !shift: StartMarkup(); break; // 書き込み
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

        switch (key)
        {
            // Shift＋矢印で範囲を広げる（h j k l は Mac 版と同じく広げない）
            case Key.Left: model.MoveSelection(-1, extend: shift); break;
            case Key.Right: model.MoveSelection(1, extend: shift); break;
            case Key.Up: model.MoveRow(down: false, extend: shift); break;
            case Key.Down: model.MoveRow(down: true, extend: shift); break;
            case Key.H: model.MoveSelection(-1); break;
            case Key.L: model.MoveSelection(1); break;
            case Key.K: model.MoveRow(down: false); break;
            case Key.J: model.MoveRow(down: true); break;
            case Key.Enter or Key.Space: model.Zoom(); break;
            // Esc：タグで絞り込んでいれば、まず絞り込みをやめる
            case Key.Escape when model.IsTagFiltering: model.ClearTagFilter(); break;
            case Key.Escape: model.ClearSelection(); break;
            case Key.R: model.ReloadAll(); break;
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
            if (row > 0 && model.Rows[row - 1] is HeaderViewModel) BringRowIntoView(row - 1);
            BringRowIntoView(row);
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void BringRowIntoView(int row)
    {
        if (row >= model.Rows.Count) return;
        // まだ作られていない（画面の外の）行なら、先に作らせる
        if (RowsView.ItemContainerGenerator.ContainerFromIndex(row) is not FrameworkElement container)
        {
            FindRowsPanel()?.BringIndexIntoViewPublic(row);
            RowsView.UpdateLayout();
            container = (FrameworkElement)RowsView.ItemContainerGenerator.ContainerFromIndex(row);
        }
        container?.BringIntoView();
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

    private void Reload_Click(object sender, RoutedEventArgs e) => model.ReloadAll();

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

    /// <summary>設定のボタン・Ctrl+,：設定の窓（外観・画面の大きさ・一覧・新しい版のお知らせ）</summary>
    private void Settings_Click(object sender, RoutedEventArgs e) => OpenSettings();

    private void OpenSettings(int tab = 0)
    {
        SettingsWindow.Show(this, model, tab, async () =>
        {
            if (await model.CheckForUpdate(force: true) is { } found) ShowUpdate(found);
            else MessageBox.Show(this, L.T("いまの版がいちばん新しい版です（または GitHub につながりませんでした）"), "Hayami");
        });
        RowsView.Focus();
    }

    /// <summary>? のボタン・F1・Ctrl+/・?：キーの一覧</summary>
    private void KeyHelp_Click(object sender, RoutedEventArgs e) => OpenKeyHelp();

    private void OpenKeyHelp()
    {
        KeyHelpWindow.Show(this, model);
    }

    /// <summary>画面の大きさ：ツールバー・ステータスバー・詳細の欄・お知らせをまとめて大きくする（画像とタイルはそれぞれの倍率のまま）</summary>
    private void ApplyUiScale()
    {
        var s = model.UiScale;
        Transform t = Math.Abs(s - 1) < 0.001 ? Transform.Identity : new ScaleTransform(s, s);
        foreach (var el in new FrameworkElement[] { TopBar, StatusBar, InfoPanel, Sidebar, TagBar, UpdateBar, ToastBox, CropHint, MarkBar }) el.LayoutTransform = t;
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
        menu.Items.Add(new Separator());
        var capture = new MenuItem
        {
            Header = L.F("撮影の保存先：{0}", KnownFolders.DisplayName(model.CaptureFolder)),
            InputGestureText = "0",
            ToolTip = model.CaptureFolder,
        };
        capture.Click += (_, _) => model.OpenCaptureFolder();
        menu.Items.Add(capture);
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
            menu.Items.Add(new Separator());
            var reorder = new MenuItem { Header = L.T("お気に入りを並べ替える…") };
            reorder.Click += (_, _) => OpenSettings(SettingsWindow.FavoritesTab);
            menu.Items.Add(reorder);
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
        if (model.IncludesSubfolders)
        {
            menu.Items.Add(new Separator());
            var separate = new MenuItem { Header = L.T("フォルダの見出しで区切る"), IsCheckable = true, IsChecked = model.SeparatesFolders };
            separate.Click += (_, _) => model.SeparatesFolders = !model.SeparatesFolders;
            menu.Items.Add(separate);
        }
        menu.Closed += (_, _) => RowsView.Focus();
        menu.IsOpen = true;
    }
}
