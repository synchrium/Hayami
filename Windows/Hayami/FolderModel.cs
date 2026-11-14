//
//  FolderModel.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

/// <summary>開いているフォルダと、その中の画像の一覧</summary>
public sealed class FolderModel : ObservableObject
{
    private readonly Settings settings = Settings.Load();
    private List<TileViewModel> tiles = [];

    /// <summary>タイル 1 枚が使う横幅のうち、画像以外の分（内側の余白 8×2・枠 2×2・すき間 6×2）</summary>
    public const double TileExtra = 8 * 2 + 2 * 2 + 6 * 2;
    /// <summary>一覧の外側の余白</summary>
    public const double GridPadding = 10;

    private int columns = 1;
    private double viewportWidth;

    private IReadOnlyList<RowViewModel> rows = [];
    public IReadOnlyList<RowViewModel> Rows { get => rows; private set => Set(ref rows, value); }

    private string? folder;
    public string? Folder
    {
        get => folder;
        private set
        {
            if (!Set(ref folder, value)) return;
            folderName = value == null ? "" : KnownFolders.DisplayName(value);
            Breadcrumbs = MakeBreadcrumbs(value);
            NotifyTitle();
            Notify(nameof(CanGoUp));
        }
    }

    private string folderName = "";

    private IReadOnlyList<Crumb> breadcrumbs = [];
    /// <summary>いまいる場所までの道すじ（C: › ユーザー › … › スクリーンショット）。クリックでそこへ戻れる</summary>
    public IReadOnlyList<Crumb> Breadcrumbs { get => breadcrumbs; private set => Set(ref breadcrumbs, value); }

    /// <summary>1 つ上のフォルダがあるか（↑ のボタン）</summary>
    public bool CanGoUp => Folder != null && Directory.GetParent(Folder.TrimEnd(Path.DirectorySeparatorChar)) != null;

    private static List<Crumb> MakeBreadcrumbs(string? path)
    {
        var list = new List<Crumb>();
        for (var dir = path == null ? null : new DirectoryInfo(path); dir != null; dir = dir.Parent)
        {
            list.Insert(0, new Crumb(KnownFolders.DisplayName(dir.FullName), dir.FullName, IsFirst: false));
        }
        if (list.Count > 0) list[0] = list[0] with { IsFirst = true };
        return list;
    }

    /// <summary>道すじの名前をクリックしたとき。いまいる場所の中のフォルダを選んでおく（上へ戻ったときと同じ）</summary>
    public void OpenCrumb(string path)
    {
        if (Folder == null || string.Equals(path, Folder, StringComparison.OrdinalIgnoreCase)) return;
        var from = Folder.TrimEnd(Path.DirectorySeparatorChar);
        Open(path);
        // 戻った先で、いままでいた側の子フォルダを選ぶ
        var child = tiles.FirstOrDefault(t => from.StartsWith(t.Item.Path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                                                              StringComparison.OrdinalIgnoreCase)
                                              || string.Equals(t.Item.Path.TrimEnd(Path.DirectorySeparatorChar), from,
                                                               StringComparison.OrdinalIgnoreCase));
        if (child != null)
        {
            Selected = child;
            ScrollRequested?.Invoke();
        }
    }

    private string? message;
    /// <summary>画像がない・フォルダを開けないときの知らせ（あれば一覧の代わりに出す）</summary>
    public string? Message
    {
        get => message;
        private set { if (Set(ref message, value)) Notify(nameof(HasMessage)); }
    }
    public bool HasMessage => Message != null;

    /// <summary>画像の枚数（フォルダは数えない）</summary>
    public int Count => tiles.Count(t => !t.IsFolder);

    private IEnumerable<TileViewModel> Images => tiles.Where(t => !t.IsFolder);

    /// <summary>窓のタイトル（フォルダか画像の名前だけ。数などはステータスバーへ）</summary>
    public string WindowTitle
    {
        get
        {
            if (Folder == null) return $"Hayami {Version}";
            var name = IsZoomed && Selected != null ? Selected.Name : folderName;
            return $"{name} - Hayami {Version}";
        }
    }

    /// <summary>ステータスバーの左：一覧では枚数・フォルダの数・選んでいる数、拡大中は何枚目かと名前</summary>
    public string StatusLeft
    {
        get
        {
            if (Folder == null) return "";
            if (IsZoomed && Selected != null)
                return $"{Images.ToList().IndexOf(Selected) + 1} / {Count}　{Selected.Name}";
            var parts = new List<string> { L.Images(Count) };
            var folders = tiles.Count(t => t.IsFolder);
            if (folders > 0) parts.Add(L.Folders(folders));
            if (marked.Count > 1) parts.Add(L.F("{0} 枚を選択", marked.Count));
            return string.Join("・", parts);
        }
    }

    /// <summary>ステータスバーの右：選んでいる画像の画素と大きさ（拡大中は倍率と回転も）</summary>
    public string StatusRight =>
        string.Join("・", new[] { selectedSummary, IsZoomed ? ZoomStatus : null }.Where(x => !string.IsNullOrEmpty(x)));

    private string? zoomStatus;
    /// <summary>拡大中の倍率と回転（「67%・90°」）。画面の側から入れる</summary>
    public string? ZoomStatus
    {
        get => zoomStatus;
        set { if (Set(ref zoomStatus, value)) Notify(nameof(StatusRight)); }
    }

    private string? selectedSummary;
    private int summaryLoadId;

    /// <summary>選んでいる画像の「1280 × 752・899 KB」を裏で読む（画像の頭の部分だけなので速い）</summary>
    private async void LoadSummary()
    {
        var id = ++summaryLoadId;
        selectedSummary = null;
        Notify(nameof(StatusRight));
        if (Selected == null) return;
        var item = Selected.Item;
        string? text = null;
        try
        {
            text = await Task.Run(() => ImageInfo.Summary(item.Path, item.IsFolder));
        }
        catch
        {
            // 消えたファイルなど
        }
        if (id != summaryLoadId) return;
        selectedSummary = text;
        Notify(nameof(StatusRight));
    }

    /// <summary>タイトルとステータスバーを出し直す</summary>
    private void NotifyTitle()
    {
        Notify(nameof(WindowTitle));
        Notify(nameof(StatusLeft));
        Notify(nameof(StatusRight));
    }

    /// <summary>0.1.0、開発中のビルドは 0.1.0 (11-11 14:20) のようにビルドした日時つき</summary>
    public static readonly string Version = MakeVersion();

    private static string MakeVersion()
    {
        var info = typeof(FolderModel).Assembly
            .GetCustomAttributes(typeof(System.Reflection.AssemblyInformationalVersionAttribute), false)
            .OfType<System.Reflection.AssemblyInformationalVersionAttribute>().FirstOrDefault()?.InformationalVersion;
        if (string.IsNullOrEmpty(info)) return "";
        var plus = info.IndexOf('+');
        return plus < 0 ? info : $"{info[..plus]} ({info[(plus + 1)..]})";
    }

    // MARK: - タイルの大きさ

    public const double MinTileSize = 80;
    public const double MaxTileSize = 480;
    private static readonly double[] TileSizeSteps = [80, 120, 180, 240, 320, 400, 480];
    private System.Windows.Threading.DispatcherTimer? saveTimer;

    /// <summary>タイルの画像の大きさ（スライダー・Ctrl＋＋ − ・z / Z・Ctrl＋ホイール）。次の起動でも覚えておく</summary>
    public double TileSize
    {
        get => settings.TileSize;
        set
        {
            value = Math.Clamp(value, MinTileSize, MaxTileSize);
            if (Math.Abs(settings.TileSize - value) < 0.5) return;
            settings.TileSize = value;
            Notify();
            foreach (var t in tiles) t.Side = value;
            UpdateColumns(force: false);
            ScrollRequested?.Invoke();
            SaveSoon();
        }
    }

    /// <summary>決まった段階で大きく / 小さく</summary>
    public void StepTileSize(bool larger)
    {
        var size = TileSize;
        TileSize = larger
            ? TileSizeSteps.FirstOrDefault(s => s > size + 1, TileSizeSteps[^1])
            : TileSizeSteps.LastOrDefault(s => s < size - 1, TileSizeSteps[0]);
    }

    public void ResetTileSize() => TileSize = 180;

    /// <summary>スライダーを動かしている間に何十回も書き込まないよう、止まってから保存する</summary>
    private void SaveSoon()
    {
        saveTimer?.Stop();
        saveTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        saveTimer.Tick += (_, _) =>
        {
            saveTimer?.Stop();
            settings.Save();
        };
        saveTimer.Start();
    }

    /// <summary>選んでいるタイルが見えるところまでスクロールしてほしいとき（行を作り直したあとなど）</summary>
    public event Action? ScrollRequested;

    public IReadOnlyList<SortOption> SortOptions => SortOption.All;

    /// <summary>並び順。次の起動でも覚えておく</summary>
    public SortOrder SortOrder
    {
        get => settings.SortOrder;
        set
        {
            if (settings.SortOrder == value) return;
            settings.SortOrder = value;
            settings.Save();
            Notify();
            tiles = Sorting.Sorted(tiles, t => t.Item, value);
            RebuildRows();
        }
    }

    // MARK: - 選択

    private TileViewModel? selected;
    /// <summary>いま見ている 1 枚（拡大・詳細・矢印の起点）。ふつうに選び直すと、選んでいる全部もこの 1 枚になる</summary>
    public TileViewModel? Selected
    {
        get => selected;
        private set => SetSelection(value, keepMarks: false);
    }

    /// <summary>選んでいる全部（Ctrl クリック・Shift クリック・Ctrl+A）。ファイルとパスのコピーはこれが対象</summary>
    private readonly HashSet<TileViewModel> marked = [];
    /// <summary>Shift で範囲を選ぶときの起点</summary>
    private TileViewModel? anchor;

    private void SetSelection(TileViewModel? tile, bool keepMarks)
    {
        var changed = selected != tile;
        if (selected != null) selected.IsCurrent = false;
        selected = tile;
        if (!keepMarks)
        {
            ClearMarks();
            if (tile != null) Mark(tile);
            anchor = tile;
        }
        UpdateCurrent();
        if (selected == null) IsZoomed = false;
        if (changed)
        {
            Notify(nameof(Selected));
            LoadInfo();
            LoadSummary();
        }
        NotifyTitle();
    }

    private void Mark(TileViewModel t)
    {
        marked.Add(t);
        t.IsSelected = true;
    }

    private void ClearMarks()
    {
        foreach (var t in marked) t.IsSelected = false;
        marked.Clear();
    }

    /// <summary>何枚か選んでいるときは、いま見ている 1 枚の枠を太く</summary>
    private void UpdateCurrent()
    {
        if (selected != null) selected.IsCurrent = marked.Count > 1 && marked.Contains(selected);
    }

    /// <summary>クリックで選ぶ。Ctrl なら 1 枚ずつ足す / 外す、Shift なら起点からここまで</summary>
    public void Click(TileViewModel tile, bool ctrl, bool shift)
    {
        if (ctrl)
        {
            if (marked.Remove(tile))
            {
                tile.IsSelected = false;
                if (selected == tile) SetSelection(tiles.FirstOrDefault(marked.Contains), keepMarks: true);
            }
            else
            {
                Mark(tile);
                SetSelection(tile, keepMarks: true);
            }
            anchor = tile;
            UpdateCurrent();
            NotifyTitle();
        }
        else if (shift)
        {
            ExtendSelection(tile);
        }
        else
        {
            Selected = tile;
        }
    }

    /// <summary>右クリック：選んでいない画像ならその 1 枚を選び直す（選んでいる中ならそのまま。エクスプローラーと同じ）</summary>
    public void RightClick(TileViewModel tile)
    {
        if (!marked.Contains(tile)) Selected = tile;
    }

    public bool IsMarked(TileViewModel tile) => marked.Contains(tile);

    public int MarkedCount => marked.Count;

    /// <summary>
    /// ドラッグする画像。選んでいない画像をつかんだら、エクスプローラーと同じくその 1 枚だけを選び直す。
    /// つかんだ画像を先頭に（ドラッグの絵でいちばん手前に出すため）
    /// </summary>
    public List<TileViewModel> DragTargets(TileViewModel grabbed)
    {
        if (!marked.Contains(grabbed)) Selected = grabbed;
        var all = tiles.Where(marked.Contains).ToList();
        if (all.Count == 0) all.Add(grabbed);
        all.Remove(grabbed);
        all.Insert(0, grabbed);
        return all;
    }

    private void ExtendSelection(TileViewModel to)
    {
        var from = tiles.IndexOf(anchor ?? selected!);
        var end = tiles.IndexOf(to);
        if (from < 0 || end < 0)
        {
            Selected = to;
            return;
        }
        ClearMarks();
        for (var i = Math.Min(from, end); i <= Math.Max(from, end); i++) Mark(tiles[i]);
        SetSelection(to, keepMarks: true);
    }

    public void SelectAll()
    {
        if (tiles.Count == 0) return;
        ClearMarks();
        foreach (var t in tiles) Mark(t);
        SetSelection(selected ?? tiles[0], keepMarks: true);
    }

    /// <summary>前回のフォルダ → なければ Windows のスクリーンショットの保存先</summary>
    public void Start()
    {
        var last = settings.LastFolder;
        Open(last != null && Directory.Exists(last) ? last : KnownFolders.Screenshots());
    }

    public void Open(string path)
    {
        Folder = path;
        settings.LastFolder = path;
        settings.Save();
        Selected = null;
        Reload();
        // 開いたらすぐキーで動けるよう、先頭の画像を選んでおく
        Selected = tiles.FirstOrDefault();
        StartWatching(path);
    }

    // MARK: - フォルダの見張り

    private FileSystemWatcher? watcher;
    private System.Windows.Threading.DispatcherTimer? pendingReload;

    /// <summary>フォルダの中身が変わったら読み直す（ファイルの追加・削除・名前の変更・上書き）</summary>
    private void StartWatching(string path)
    {
        watcher?.Dispose();
        watcher = null;
        try
        {
            var w = new FileSystemWatcher(path)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
            };
            // 見張りの知らせは別のスレッドで来るので、画面のスレッドに渡す
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            void Changed() => dispatcher.BeginInvoke(ScheduleReload);
            w.Created += (_, _) => Changed();
            w.Deleted += (_, _) => Changed();
            w.Renamed += (_, _) => Changed();
            w.Changed += (_, _) => Changed();
            w.Error += (_, _) => Changed(); // 知らせがあふれたときも、とにかく読み直す
            w.EnableRaisingEvents = true;
            watcher = w;
        }
        catch
        {
            // 見張れないフォルダ（ネットワークの一部など）は「読み直す」で
        }
    }

    /// <summary>スクショは書き込みの途中で何回か変化が来るので、少し待ってから 1 回だけ読み直す</summary>
    private void ScheduleReload()
    {
        pendingReload?.Stop();
        pendingReload = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(300) };
        pendingReload.Tick += (_, _) =>
        {
            pendingReload?.Stop();
            Reload(selectNew: true);
        };
        pendingReload.Start();
    }

    /// <summary>フォルダの中の画像を読み直す。前からあるタイルは縮小画像ごと使い回す</summary>
    public void Reload() => Reload(selectNew: false);

    /// <summary>selectNew なら、増えた画像のうち一番新しいものを選ぶ（撮ったスクショがすぐ選ばれる）</summary>
    private void Reload(bool selectNew)
    {
        if (Folder == null) return;
        var before = new HashSet<string>(tiles.Select(t => t.Item.Path), StringComparer.OrdinalIgnoreCase);
        List<ImageItem> items;
        try
        {
            items = ImageItem.List(Folder);
            Message = items.Count == 0 ? L.T("このフォルダには画像がありません。") : null; // フォルダがあれば出さない
        }
        catch (Exception e)
        {
            items = [];
            Message = L.F("フォルダを開けません。\n{0}", e.Message);
        }

        var old = tiles.ToDictionary(t => t.Item.Path, StringComparer.OrdinalIgnoreCase);
        var next = items.Select(item =>
            old.TryGetValue(item.Path, out var t) && t.Item == item ? t : new TileViewModel(item, TileSize));
        tiles = Sorting.Sorted(next, t => t.Item, SortOrder);

        // 選んでいる全部を新しい一覧に付け替える（消えた画像は外す。上書きされた画像は新しいタイルへ）
        var byPath = tiles.ToDictionary(t => t.Item.Path, StringComparer.OrdinalIgnoreCase);
        var stillMarked = marked.Select(t => byPath.GetValueOrDefault(t.Item.Path)).OfType<TileViewModel>().ToList();
        ClearMarks();
        foreach (var t in stillMarked) Mark(t);
        if (anchor != null) anchor = byPath.GetValueOrDefault(anchor.Item.Path);

        // 増えた画像（フォルダは選ばない。撮ったスクショだけ）
        var added = selectNew
            ? Images.Where(t => !before.Contains(t.Item.Path)).MaxBy(t => t.Item.Modified)
            : null;
        if (added != null)
        {
            Selected = added;
        }
        else if (selected != null && !tiles.Contains(selected))
        {
            // 同じ名前で作り直されたものは選び直す。消えていたら外す
            var same = byPath.GetValueOrDefault(selected.Item.Path);
            if (same != null) SetSelection(same, keepMarks: true);
            else Selected = null;
        }
        RebuildRows();
        Notify(nameof(Count));
        NotifyTitle();
        // 行を作り直したので、選んでいるタイルが見えるところまでスクロールし直す
        if (added != null) ScrollRequested?.Invoke();
    }

    public void Select(TileViewModel? tile) => Selected = tile;

    public void ClearSelection() => Selected = null;

    // MARK: - 外観（ライト / ダーク）

    /// <summary>外観：System（Windows に合わせる）・Light・Dark。次の起動でも覚えておく</summary>
    public string Theme
    {
        get => settings.Theme;
        set
        {
            if (settings.Theme == value) return;
            settings.Theme = value;
            settings.Save();
            App.ApplyTheme(value);
            Notify();
        }
    }

    // MARK: - 詳細（右の欄）

    /// <summary>詳細を出しているか（TUI 版の i）。次の起動でも覚えておく</summary>
    public bool ShowInfo
    {
        get => settings.ShowInfo;
        set
        {
            if (settings.ShowInfo == value) return;
            settings.ShowInfo = value;
            settings.Save();
            Notify();
            LoadInfo();
        }
    }

    private ImageInfo? info;
    /// <summary>選んでいる画像の詳細（詳細を出しているときだけ読む）</summary>
    public ImageInfo? Info { get => info; private set { if (Set(ref info, value)) Notify(nameof(InfoPlaceholder)); } }

    /// <summary>詳細の代わりに出す文</summary>
    public string? InfoPlaceholder => Selected == null ? L.T("画像を選んでください") : Info == null ? L.T("読み込み中…") : null;

    private int infoLoadId;

    /// <summary>大きな画像でも画面が固まらないよう、裏で読む</summary>
    private async void LoadInfo()
    {
        var id = ++infoLoadId;
        Info = null;
        Notify(nameof(InfoPlaceholder));
        if (!ShowInfo || Selected == null) return;
        var path = Selected.Item.Path;
        ImageInfo? loaded = null;
        try
        {
            loaded = await Task.Run(() => ImageInfo.Load(path));
        }
        catch
        {
            // ファイルが消えたなど
        }
        if (id == infoLoadId) Info = loaded;
    }

    /// <summary>GPS の場所を Google マップで開く</summary>
    public void OpenMap()
    {
        if (Info?.Coordinate is not var (lat, lon)) return;
        var ll = FormattableString.Invariant($"{lat:0.######},{lon:0.######}");
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                $"https://www.google.com/maps/search/?api=1&query={ll}") { UseShellExecute = true });
        }
        catch
        {
            // ブラウザがないことはまずない
        }
    }

    private bool isZoomed;
    /// <summary>1 枚を大きく見ているか（TUI 版の Enter）</summary>
    public bool IsZoomed
    {
        get => isZoomed;
        private set { if (Set(ref isZoomed, value)) NotifyTitle(); }
    }

    /// <summary>選んでいる画像を拡大する（選んでいなければ先頭の画像）。フォルダなら中に入る</summary>
    public void Zoom()
    {
        if (Selected is { IsFolder: true } folderTile)
        {
            Open(folderTile.Item.Path);
            return;
        }
        Selected ??= Images.FirstOrDefault();
        IsZoomed = Selected != null;
    }

    /// <summary>1 つ上のフォルダへ。いままでいたフォルダを選んでおく（続けて別のフォルダに入りやすいように）</summary>
    public void GoUp()
    {
        if (Folder == null) return;
        var parent = Directory.GetParent(Folder.TrimEnd(Path.DirectorySeparatorChar));
        if (parent == null) return;
        var from = Folder;
        Open(parent.FullName);
        var came = tiles.FirstOrDefault(t => string.Equals(t.Item.Path.TrimEnd(Path.DirectorySeparatorChar),
                                                            from.TrimEnd(Path.DirectorySeparatorChar),
                                                            StringComparison.OrdinalIgnoreCase));
        if (came != null)
        {
            Selected = came;
            ScrollRequested?.Invoke();
        }
    }

    /// <summary>拡大中に前後の画像へ（フォルダは飛ばす）</summary>
    public void MoveImage(int offset)
    {
        var images = Images.ToList();
        if (images.Count == 0) return;
        var i = Selected == null ? -1 : images.IndexOf(Selected);
        Selected = i < 0 ? images[0] : images[Math.Clamp(i + offset, 0, images.Count - 1)];
    }

    public void CloseZoom() => IsZoomed = false;

    /// <summary>1 行に並べている数（↑ ↓ で 1 行ぶん動くため）</summary>
    public int Columns => columns;

    /// <summary>このタイルが何行目にあるか（スクロールのため）</summary>
    public int RowIndexOf(TileViewModel tile)
    {
        var i = tiles.IndexOf(tile);
        return i < 0 ? -1 : i / columns;
    }

    /// <summary>選択を前後に動かす（← → は 1 つ、↑ ↓ は 1 行ぶん）。extend なら Shift のように範囲を広げる</summary>
    public void MoveSelection(int offset, bool extend = false)
    {
        if (tiles.Count == 0) return;
        var current = Selected == null ? -1 : tiles.IndexOf(Selected);
        if (current < 0)
        {
            Selected = tiles[0];
            return;
        }
        var next = tiles[Math.Clamp(current + offset, 0, tiles.Count - 1)];
        if (extend) ExtendSelection(next);
        else Selected = next;
    }

    /// <summary>先頭 / 最後へ（gg・G・Home・End）。extend なら Shift のように範囲を広げる</summary>
    public void SelectEdge(bool last, bool extend = false)
    {
        // 拡大中は画像だけ（フォルダは飛ばす）
        var list = IsZoomed ? Images.ToList() : tiles;
        if (list.Count == 0) return;
        var edge = last ? list[^1] : list[0];
        if (extend && Selected != null) ExtendSelection(edge);
        else Selected = edge;
    }

    /// <summary>並び順を次 / 前へ（s / S）</summary>
    public void CycleSortOrder(bool forward = true)
    {
        var all = SortOption.All;
        var i = all.ToList().FindIndex(o => o.Order == SortOrder);
        SortOrder = all[(i + (forward ? 1 : all.Count - 1)) % all.Count].Order;
    }

    // MARK: - コピー

    private string? toast;
    /// <summary>コピーしたあとに少しだけ出す知らせ</summary>
    public string? Toast { get => toast; private set => Set(ref toast, value); }

    private System.Windows.Threading.DispatcherTimer? toastTimer;

    private void ShowToast(string message)
    {
        Toast = message;
        toastTimer?.Stop();
        toastTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        toastTimer.Tick += (_, _) =>
        {
            toastTimer?.Stop();
            Toast = null;
        };
        toastTimer.Start();
    }

    /// <summary>コピーなどの対象：選んでいる全部（一覧の順）。なければいま見ている 1 枚</summary>
    private List<ImageItem> Targets()
    {
        var all = tiles.Where(marked.Contains).Select(t => t.Item).ToList();
        if (all.Count > 0) return all;
        return Selected == null ? [] : [Selected.Item];
    }

    /// <summary>画像そのものは、受け取れるアプリが少ないので 1 枚だけ（Mac 版と同じ）</summary>
    public void CopyImage()
    {
        if (Selected == null || Selected.IsFolder) return;
        ShowToast(ClipboardCopy.CopyImage(Selected.Item.Path) ? L.T("画像をコピーしました") : L.T("画像をコピーできませんでした"));
    }

    public void CopyFile()
    {
        var targets = Targets();
        if (targets.Count == 0) return;
        if (!ClipboardCopy.CopyFiles(targets.Select(t => t.Path))) ShowToast(L.T("ファイルをコピーできませんでした"));
        else ShowToast(targets.Count == 1 ? L.T("ファイルをコピーしました") : L.F("ファイルを {0} 個コピーしました", targets.Count));
    }

    public void CopyPath()
    {
        var targets = Targets();
        if (targets.Count == 0) return;
        if (!ClipboardCopy.CopyPaths(targets.Select(t => t.Path))) ShowToast(L.T("パスをコピーできませんでした"));
        else ShowToast(targets.Count == 1 ? L.T("パスをコピーしました") : L.F("パスを {0} 個コピーしました", targets.Count));
    }

    /// <summary>エクスプローラーで、いま見ている画像（フォルダ）を選んだ状態で開く</summary>
    public void RevealInExplorer()
    {
        if (Selected == null) return;
        try
        {
            System.Diagnostics.Process.Start("explorer.exe", $"/select,\"{Selected.Item.Path}\"");
        }
        catch
        {
            // エクスプローラーを開けないことはまずない
        }
    }

    /// <summary>選んでいる画像を、Windows で決めてあるアプリで開く（o）</summary>
    public void OpenInDefaultApp()
    {
        if (Selected == null) return;
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Selected.Item.Path)
            {
                UseShellExecute = true,
            });
        }
        catch
        {
            // 開けるアプリがないときなど
        }
    }

    /// <summary>窓の幅と画面の拡大率から、1 行に並べる数を決める</summary>
    public void SetLayout(double width, double dpiScale)
    {
        viewportWidth = width;
        if (TileViewModel.DpiScale != dpiScale)
        {
            TileViewModel.DpiScale = dpiScale;
            foreach (var t in tiles) t.Refresh();
        }
        UpdateColumns(force: false);
    }

    private void UpdateColumns(bool force)
    {
        var count = Math.Max(1, (int)((viewportWidth - GridPadding * 2) / (TileSize + TileExtra)));
        if (count == columns && !force) return;
        columns = count;
        RebuildRows();
    }

    private void RebuildRows()
    {
        var list = new List<RowViewModel>((tiles.Count + columns - 1) / columns);
        for (var i = 0; i < tiles.Count; i += columns)
        {
            list.Add(new RowViewModel(tiles.GetRange(i, Math.Min(columns, tiles.Count - i))));
        }
        Rows = list;
    }
}
