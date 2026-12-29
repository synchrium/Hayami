//
//  FolderModel.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

/// <summary>開いているフォルダと、その中の画像の一覧</summary>
public sealed partial class FolderModel : ObservableObject
{
    private readonly Settings settings = Settings.Load();
    /// <summary>画面の側で覚える設定（動画の音量）</summary>
    public Settings Settings => settings;
    /// <summary>フォルダの中の全部と、そのうち見えている分（タグで絞り込んでいなければ同じ）</summary>
    private List<TileViewModel> allTiles = [], tiles = [];

    /// <summary>タイル 1 枚が使う横幅のうち、画像以外の分（内側の余白 8×2・枠 2×2・すき間 6×2）</summary>
    public const double TileExtra = 8 * 2 + 2 * 2 + 6 * 2;
    /// <summary>一覧の外側の余白</summary>
    public const double GridPadding = 10;

    private int columns = 1;
    private double viewportWidth;

    private IReadOnlyList<object> rows = [];
    /// <summary>一覧の行：タイルの行（RowViewModel）と、見出し（HeaderViewModel）</summary>
    public IReadOnlyList<object> Rows { get => rows; private set => Set(ref rows, value); }

    // MARK: - サブフォルダもまとめて表示

    private bool includesSubfolders;
    /// <summary>サブフォルダの中もまとめて一覧にする（起動し直すとオフ）</summary>
    public bool IncludesSubfolders
    {
        get => includesSubfolders;
        set
        {
            if (!Set(ref includesSubfolders, value) || Folder == null) return;
            var path = Selected?.Item.Path;
            Reload(selectNew: false, () =>
            {
                Selected = tiles.FirstOrDefault(t => t.Item.Path == path) ?? tiles.FirstOrDefault();
                ScrollRequested?.Invoke();
            });
            StartWatching(Folder);
        }
    }

    /// <summary>サブフォルダも出すとき、フォルダの見出しで区切る（false なら全部を混ぜて並べる）</summary>
    public bool SeparatesFolders
    {
        get => settings.SeparatesFolders;
        set
        {
            if (settings.SeparatesFolders == value) return;
            settings.SeparatesFolders = value;
            settings.Save();
            Notify();
            allTiles = Arranged(allTiles);
            tiles = Filtered(allTiles);
            RebuildRows();
            NotifyTitle();
            ScrollRequested?.Invoke();
        }
    }

    private bool isLoading;
    /// <summary>裏でフォルダを読んでいる</summary>
    public bool IsLoading
    {
        get => isLoading;
        private set { if (Set(ref isLoading, value)) Notify(nameof(StatusLeft)); }
    }

    private MediaFilter mediaFilter = MediaFilter.All;
    /// <summary>すべて・写真・動画（起動し直すと「すべて」）</summary>
    public MediaFilter MediaFilter
    {
        get => mediaFilter;
        set
        {
            if (mediaFilter == value) return;
            mediaFilter = value;
            Notify();
            Notify(nameof(ShowsAll));
            Notify(nameof(ShowsPhotos));
            Notify(nameof(ShowsVideos));
            Reload(selectNew: false, () =>
            {
                Selected ??= tiles.FirstOrDefault();
                ScrollRequested?.Invoke();
            });
        }
    }

    /// <summary>すべて → 写真 → 動画 を順に切り替える（v キー）</summary>
    public void CycleMediaFilter(bool forward)
    {
        var all = Enum.GetValues<MediaFilter>();
        var index = Array.IndexOf(all, MediaFilter);
        MediaFilter = all[(index + (forward ? 1 : all.Length - 1)) % all.Length];
    }

    public bool ShowsAll => MediaFilter == MediaFilter.All;
    public bool ShowsPhotos => MediaFilter == MediaFilter.Photos;
    public bool ShowsVideos => MediaFilter == MediaFilter.Videos;

    /// <summary>ファイルを動かす前に呼ぶ（再生中の動画は、つかんだままだと動かせない）</summary>
    public event Action? FilesChanging;

    private CancellationTokenSource? scan;
    private List<EmptyFolder> emptyFolders = [];
    private bool truncated;
    /// <summary>タイル → 何行目か（見出しの行も数える）</summary>
    private Dictionary<TileViewModel, int> rowOfTile = [];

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
            Notify(nameof(IsFavorite));
            Notify(nameof(CanAddFavorite));
            MarkCurrentFavorite();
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
    public int Count => tiles.Count(t => !t.IsFolder && !t.IsVideo);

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
                return $"{Images.ToList().IndexOf(Selected) + 1} / {Images.Count()}　{Selected.Name}";
            var parts = new List<string> { L.Images(Count) };
            var videos = tiles.Count(t => t.IsVideo);
            if (videos > 0)
            {
                if (Count == 0) parts.Clear(); // 動画だけのときに「0 枚」は出さない
                parts.Add(L.F("動画 {0} 本", videos));
            }
            var folders = tiles.Count(t => t.IsFolder);
            if (folders > 0) parts.Add(L.Folders(folders));
            if (marked.Count > 1) parts.Add(L.F("{0} 枚を選択", marked.Count));
            if (IsLoading) parts.Add(L.T("読み込み中…"));
            if (IncludesSubfolders && truncated) parts.Add(L.T("多すぎるので一部だけ表示"));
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
    public static readonly double[] TileSizeSteps = [80, 120, 180, 240, 320, 400, 480];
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
            foreach (var t in allTiles) t.Side = value;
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
            allTiles = Arranged(allTiles);
            tiles = Filtered(allTiles);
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
            Notify(nameof(SelectedTags));
            Notify(nameof(CanTagSelected));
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
        ResetTags(); // 絞り込みは、フォルダごとに
        Selected = null;
        // 裏で読むときは、前のフォルダの中身を残さない
        if (IncludesSubfolders)
        {
            allTiles = tiles = [];
            emptyFolders = [];
            Message = null;
            RebuildRows();
        }
        // 開いたらすぐキーで動けるよう、先頭の画像を選んでおく
        Reload(selectNew: false, () => Selected ??= tiles.FirstOrDefault());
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
                IncludeSubdirectories = IncludesSubfolders,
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

    /// <summary>「読み直す」（r）。タグも初めから読む</summary>
    public void ReloadAll()
    {
        TagCache.Clear();
        Reload();
    }

    /// <summary>
    /// selectNew なら、増えた画像のうち一番新しいものを選ぶ（撮ったスクショがすぐ選ばれる）。
    /// サブフォルダも出すときは裏で読み、終わってから then を呼ぶ（それ以外はその場で）
    /// </summary>
    private async void Reload(bool selectNew, Action? then = null)
    {
        if (Folder is not { } folder) return;
        scan?.Cancel();
        scan = null;
        if (!IncludesSubfolders)
        {
            IsLoading = false;
            try
            {
                Apply(ImageItem.List(folder, MediaFilter), [], false, null, selectNew);
            }
            catch (Exception e)
            {
                Apply([], [], false, e.Message, selectNew);
            }
            then?.Invoke();
            return;
        }
        var filter = MediaFilter;
        var source = new CancellationTokenSource();
        scan = source;
        IsLoading = true;
        TreeListing listing = new([], [], false);
        string? error = null;
        try
        {
            listing = await Task.Run(() => ImageItem.ListTree(folder, filter, source.Token), source.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            error = e.Message;
        }
        // あとから別の読み直しが始まっていたら、そちらに任せる
        if (source.IsCancellationRequested) return;
        IsLoading = false;
        Apply(listing.Items, listing.Empty, listing.Truncated, error, selectNew);
        then?.Invoke();
    }

    private void Apply(List<ImageItem> items, List<EmptyFolder> empty, bool cut, string? error, bool selectNew)
    {
        if (recycling.Count > 0) items = items.Where(t => !recycling.Contains(t.Path)).ToList();
        var before = new HashSet<string>(allTiles.Select(t => t.Item.Path), StringComparer.OrdinalIgnoreCase);
        emptyFolders = empty;
        truncated = cut;
        Message = error != null ? L.F("フォルダを開けません。\n{0}", error)
            : items.Count == 0 && empty.Count == 0 // フォルダがあれば出さない
                ? L.T(MediaFilter == MediaFilter.Videos ? "このフォルダには動画がありません。" : "このフォルダには画像がありません。")
            : null;

        var old = allTiles.ToDictionary(t => t.Item.Path, StringComparer.OrdinalIgnoreCase);
        var next = items.Select(item =>
            old.TryGetValue(item.Path, out var t) && t.Item == item ? t : new TileViewModel(item, TileSize));
        allTiles = Arranged(next);
        ReadNewTagsIfFiltering();
        tiles = Filtered(allTiles);

        // 選んでいる全部を新しい一覧に付け替える（消えた画像は外す。上書きされた画像は新しいタイルへ）
        var byPath = tiles.ToDictionary(t => t.Item.Path, StringComparer.OrdinalIgnoreCase);
        var stillMarked = marked.Select(t => byPath.GetValueOrDefault(t.Item.Path)).OfType<TileViewModel>().ToList();
        ClearMarks();
        foreach (var t in stillMarked) Mark(t);
        if (anchor != null) anchor = byPath.GetValueOrDefault(anchor.Item.Path);

        // 増えた画像（フォルダは選ばない。撮ったスクショだけ）
        var added = selectNew && !IsEditing // 書き込み中は、増えた画像へ移らない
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
        RefreshTagLook();
        LoadTags();
        // 行を作り直したので、選んでいるタイルが見えるところまでスクロールし直す
        if (added != null) ScrollRequested?.Invoke();
    }

    /// <summary>並び順に並べる。見出しで区切るときは、フォルダ順（名前）→ その中を並び順</summary>
    private List<TileViewModel> Arranged(IEnumerable<TileViewModel> list)
    {
        var sorted = Sorting.Sorted(list, t => t.Item, SortOrder);
        return IncludesSubfolders && SeparatesFolders
            ? sorted.OrderBy(t => t.Item.Group, NaturalComparer.Instance).ToList() // OrderBy は中の順を保つ
            : sorted;
    }

    public void Select(TileViewModel? tile) => Selected = tile;

    /// <summary>書き込み中</summary>
    public bool IsEditing { get; set; }

    /// <summary>読み直して、そのファイルを選ぶ（保存した書き込みを表示する）</summary>
    public void ShowFile(string path) => Reload(selectNew: false, () =>
    {
        Reveal(PathSet([path]));
        if (tiles.FirstOrDefault(t => string.Equals(t.Item.Path, path, StringComparison.OrdinalIgnoreCase)) is { } tile)
        {
            Selected = tile;
            ScrollRequested?.Invoke();
        }
    });

    public void ClearSelection() => Selected = null;

    // MARK: - 外観（ライト / ダーク）

    /// <summary>外観：System（Windows に合わせる）・Light・Dark。次の起動でも覚えておく</summary>
    // MARK: - 新しい版のお知らせ（Soroe と同じ部品 UpdateCheck）

    public bool CheckUpdates
    {
        get => settings.CheckUpdates;
        set
        {
            if (settings.CheckUpdates == value) return;
            settings.CheckUpdates = value;
            settings.Save();
            Notify();
        }
    }

    /// <summary>
    /// 設定がオンで、前に確かめてから 1 日たっていれば GitHub に聞く。新しい版があって「知らせない」にしていなければ返す。
    /// force は「今すぐ確かめる」（1 日たっていなくても・知らせないにした版でも聞く）
    /// </summary>
    public async Task<UpdateInfo?> CheckForUpdate(bool force = false)
    {
        if (Environment.GetEnvironmentVariable("HAYAMI_UPDATE_TEST") is { Length: > 0 } test)   // 見た目を確かめるとき
            return new UpdateInfo(test, "https://github.com/synchrium/Hayami/releases");
        if (!force && (!settings.CheckUpdates || !UpdateCheck.IsDue(settings.UpdateCheckedAt, DateTime.Now))) return null;
        var v = typeof(FolderModel).Assembly.GetName().Version;
        var current = v == null ? "0" : $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}";
        var found = await UpdateCheck.FetchAsync("synchrium", "Hayami", "Hayami", current);
        settings.UpdateCheckedAt = DateTime.Now;
        settings.Save();
        return found != null && (force || found.Version != settings.SkippedVersion) ? found : null;
    }

    public void SkipVersion(string version)
    {
        settings.SkippedVersion = version;
        settings.Save();
    }

    // MARK: - 画面の大きさ（画像・タイルの Ctrl＋＋ とは別。Mac 版の ⌃⌘＋ に当たる）

    public static readonly double[] UiScaleSteps = [0.85, 1, 1.15, 1.3, 1.5, 1.75, 2];

    /// <summary>画面の大きさ。詳細の欄・ツールバー・ステータスバーなどをまとめて大きくする。次の起動でも覚えておく</summary>
    public double UiScale
    {
        get => Math.Clamp(settings.UiScale <= 0 ? 1 : settings.UiScale, UiScaleSteps[0], UiScaleSteps[^1]);
        set
        {
            value = Math.Clamp(value, UiScaleSteps[0], UiScaleSteps[^1]);
            if (Math.Abs(settings.UiScale - value) < 0.001) return;
            settings.UiScale = value;
            settings.Save();
            Notify();
            Notify(nameof(TileFontSize));
        }
    }

    /// <summary>タイルの名前の文字の大きさ（画面の大きさに合わせる）</summary>
    public double TileFontSize => 12 * UiScale;

    public void StepUiScale(bool larger)
    {
        var s = UiScale;
        UiScale = larger ? UiScaleSteps.FirstOrDefault(x => x > s + 0.001, UiScaleSteps[^1])
                         : UiScaleSteps.LastOrDefault(x => x < s - 0.001, UiScaleSteps[0]);
        ShowToast(L.F("画面の大きさ {0}%", (int)Math.Round(UiScale * 100)));
    }

    public void ResetUiScale()
    {
        UiScale = 1;
        ShowToast(L.F("画面の大きさ {0}%", 100));
    }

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
        private set
        {
            if (!Set(ref isZoomed, value)) return;
            NotifyTitle();
            Notify(nameof(ShowsTagBar));
        }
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

    /// <summary>拡大中の画像の前後の画像（先読みのため）。端・動画なら null</summary>
    public string? NeighborImage(int offset)
    {
        var images = Images.ToList();
        var i = Selected == null ? -1 : images.IndexOf(Selected);
        if (i < 0 || i + offset < 0 || i + offset >= images.Count) return null;
        var tile = images[i + offset];
        return tile.IsVideo ? null : tile.Item.Path;
    }

    public void CloseZoom() => IsZoomed = false;

    /// <summary>1 行に並べている数（↑ ↓ で 1 行ぶん動くため）</summary>
    public int Columns => columns;

    /// <summary>このタイルが何行目にあるか（スクロールのため）</summary>
    public int RowIndexOf(TileViewModel tile)
    {
        return rowOfTile.GetValueOrDefault(tile, -1);
    }

    /// <summary>↑ ↓。見出しがあると行の長さがまちまちなので、行と列で動く</summary>
    public void MoveRow(bool down, bool extend = false)
    {
        if (!IncludesSubfolders || !SeparatesFolders)
        {
            MoveSelection(down ? columns : -columns, extend);
            return;
        }
        var tileRows = Rows.OfType<RowViewModel>().ToList();
        var r = Selected == null ? -1 : tileRows.FindIndex(row => row.Tiles.Contains(Selected));
        if (r < 0)
        {
            Selected = tiles.FirstOrDefault();
            return;
        }
        var c = tileRows[r].Tiles.ToList().IndexOf(Selected!);
        var target = tileRows[Math.Clamp(r + (down ? 1 : -1), 0, tileRows.Count - 1)].Tiles;
        var next = target[Math.Min(c, target.Count - 1)];
        if (extend) ExtendSelection(next);
        else Selected = next;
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

    /// <summary>stays なら、終わるまで出しておく（次の知らせで入れ替わる）</summary>
    public void ShowToast(string message, bool stays = false)
    {
        Toast = message;
        toastTimer?.Stop();
        if (stays) return;
        toastTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        toastTimer.Tick += (_, _) =>
        {
            toastTimer?.Stop();
            Toast = null;
        };
        toastTimer.Start();
    }

    /// <summary>コピーなどの対象：選んでいる全部（一覧の順）。なければいま見ている 1 枚</summary>
    public List<ImageItem> Targets()
    {
        var all = tiles.Where(marked.Contains).Select(t => t.Item).ToList();
        if (all.Count > 0) return all;
        return Selected == null ? [] : [Selected.Item];
    }

    /// <summary>画像そのものは、受け取れるアプリが少ないので 1 枚だけ（Mac 版と同じ）</summary>
    public void CopyImage()
    {
        if (Selected == null || Selected.IsFolder) return;
        if (Selected.IsVideo)
        {
            CopyFile(); // 動画は「画像」としては貼れないので、ファイルをコピー
            return;
        }
        ShowToast(ClipboardCopy.CopyImage(Selected.Item.Path) ? L.T("画像をコピーしました") : L.T("画像をコピーできませんでした"));
    }

    /// <summary>影を付けてコピー（画像そのものと同じく 1 枚だけ）</summary>
    public void CopyImageWithShadow()
    {
        if (Selected == null || Selected.IsFolder || Selected.IsVideo) return;
        ShowToast(ShadowImage.Copy(Selected.Item.Path) switch
        {
            ShadowResult.Done => L.T("影を付けてコピーしました"),
            ShadowResult.AlreadyShadowed => L.T("もう影が付いているので、そのままコピーしました"),
            _ => L.T("影を付けられませんでした"),
        });
    }

    /// <summary>影を付けて保存（選んでいる全部。同じフォルダに「名前_shadow.png」、元のファイルはそのまま）</summary>
    public void SaveWithShadow()
    {
        var targets = Targets().Where(t => !t.IsFolder && !t.IsVideo).ToList();
        if (targets.Count == 0) return;
        int saved = 0, skipped = 0;
        string? last = null;
        foreach (var t in targets)
        {
            var (result, path) = ShadowImage.Save(t.Path);
            if (result == ShadowResult.Done) { saved++; last = path; }
            else if (result == ShadowResult.AlreadyShadowed) skipped++;
        }
        var failed = targets.Count - saved - skipped;
        if (saved == 1 && targets.Count == 1) ShowToast(L.F("影を付けて保存しました：{0}", Path.GetFileName(last!)));
        else if (saved > 0) ShowToast(L.F("影を付けて {0} 枚保存しました", saved) + (failed > 0 ? L.F("（{0} 枚は失敗）", failed) : ""));
        else if (skipped > 0 && failed == 0) ShowToast(L.T("もう影が付いているので、保存しませんでした"));
        else ShowToast(L.T("影を付けられませんでした"));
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

    // MARK: - お気に入りのフォルダ

    /// <summary>お気に入りのフォルダ（☆ のメニュー・1〜9 のキー）。次の起動でも覚えておく。はじめはスクショのフォルダだけ</summary>
    public IReadOnlyList<string> Favorites => settings.Favorites ??= [KnownFolders.Screenshots()];

    private static bool SamePath(string a, string b)
    {
        static string Normalize(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p));
        try
        {
            return string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>いまのフォルダがお気に入りに入っているか（☆ を塗りつぶす）</summary>
    public bool IsFavorite => Folder != null && Favorites.Any(f => SamePath(f, Folder));

    /// <summary>いまのフォルダをお気に入りに足す / 外す（Ctrl+D）</summary>
    public void ToggleFavorite()
    {
        if (Folder == null) return;
        var list = settings.Favorites ??= [KnownFolders.Screenshots()];
        var name = KnownFolders.DisplayName(Folder);
        if (IsFavorite)
        {
            list.RemoveAll(f => SamePath(f, Folder));
            ShowToast(L.F("“{0}” をお気に入りから外しました", name));
        }
        else
        {
            list.Add(Folder);
            ShowToast(L.F("“{0}” をお気に入りに追加しました", name));
        }
        settings.Save();
        RebuildFavorites();
    }

    /// <summary>設定の窓の「お気に入り」タブ：from 番目を to 番目へ（ドラッグ・↑ ↓）。番号 1〜9 は並んだ順に振り直される</summary>
    public void MoveFavorite(int from, int to)
    {
        var list = settings.Favorites ??= [KnownFolders.Screenshots()];
        if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return;
        var path = list[from];
        list.RemoveAt(from);
        list.Insert(to, path);
        settings.Save();
        RebuildFavorites();
    }

    /// <summary>設定の窓の − のボタン（フォルダは消さない。お気に入りから外すだけ）</summary>
    public void RemoveFavorite(int index)
    {
        var list = settings.Favorites ??= [KnownFolders.Screenshots()];
        if (index < 0 || index >= list.Count) return;
        var name = KnownFolders.DisplayName(list[index]);
        list.RemoveAt(index);
        settings.Save();
        RebuildFavorites();
        ShowToast(L.F("“{0}” をお気に入りから外しました", name));
    }

    // MARK: - 撮る（お気に入りの 0 番＝撮った画像の保存先）

    public string CaptureFolder => settings.CaptureFolder ?? KnownFolders.Screenshots();

    /// <summary>撮影の保存先を変える（null で Windows の保存先に戻す）</summary>
    public void SetCaptureFolder(string? path)
    {
        settings.CaptureFolder = path == null || SamePath(path, KnownFolders.Screenshots()) ? null : path;
        settings.Save();
        RebuildFavorites();
    }

    /// <summary>0 のキー：撮影の保存先を開く</summary>
    public void OpenCaptureFolder()
    {
        var path = CaptureFolder;
        if (!Directory.Exists(path))
        {
            ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        if (Folder != null && SamePath(Folder, path)) return;
        Open(path);
    }

    /// <summary>Shift＋0：選んでいる画像を、撮影の保存先へ移す</summary>
    public void MoveToCaptureFolder()
    {
        var path = CaptureFolder;
        if (!Directory.Exists(path))
        {
            ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        if (Folder != null && SamePath(Folder, path))
        {
            ShowToast(L.T("いま開いているフォルダです"));
            return;
        }
        var paths = Targets().Select(t => t.Path).ToList();
        if (paths.Count == 0) return;
        MoveInto(paths, path);
    }

    /// <summary>撮れた画像を撮影の保存先へ移して、そのフォルダを開いて選ぶ。移せなければ元の場所で選ぶ</summary>
    public void ReceiveCapture(string path, string? into = null)
    {
        if (into != null && PlaceCapture(path, into)) return;
        var target = CaptureFolder;
        if (Path.GetDirectoryName(path) is { } source && !SamePath(source, target))
        {
            try
            {
                if (!Directory.Exists(target)) throw new DirectoryNotFoundException();
                var moved = UniquePath(Path.Combine(target, Path.GetFileName(path)));
                File.Move(path, moved);
                path = moved;
            }
            catch
            {
                ShowToast(L.T("撮影の保存先へ移せませんでした"));
            }
        }
        var folder = Path.GetDirectoryName(path)!;
        IsZoomed = false;
        if (Folder == null || !SamePath(Folder, folder)) Open(folder);
        ShowFile(path);
    }

    /// <summary>Shift+X：撮れた画像を、開いていたフォルダへ入れる。入れられなければ撮影の保存先へ。どちらもだめなら false</summary>
    private bool PlaceCapture(string path, string into)
    {
        foreach (var target in new[] { into, CaptureFolder })
        {
            string placed;
            try
            {
                if (!Directory.Exists(target)) continue;
                placed = path;
                if (!SamePath(Path.GetDirectoryName(path)!, target))
                {
                    placed = UniquePath(Path.Combine(target, Path.GetFileName(path)));
                    File.Move(path, placed);
                }
            }
            catch
            {
                continue;
            }
            Record(new UndoAction.Captured(placed));
            IsZoomed = false;
            if (Folder == null || !SamePath(Folder, target)) Open(target);
            ShowFile(placed);
            var name = KnownFolders.DisplayName(target);
            ShowToast(SamePath(target, into) ? L.F("「{0}」に入れました", name) : L.F("書き込めないフォルダなので、撮影の保存先（{0}）に入れました", name));
            return true;
        }
        return false;
    }

    /// <summary>お気に入りのフォルダを開く（☆ のメニュー・1〜9 のキー）</summary>
    public void OpenFavorite(int index)
    {
        if (index < 0 || index >= Favorites.Count) return;
        var path = Favorites[index];
        if (!Directory.Exists(path))
        {
            ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        if (Folder != null && SamePath(Folder, path)) return;
        Open(path);
    }

    /// <summary>Shift＋1〜9：選んでいる画像を、その番号のお気に入りのフォルダへ移す（Ctrl+Z で戻せる。見ながら振り分ける。Mac 版と同じ）</summary>
    public void MoveToFavorite(int index)
    {
        if (index < 0 || index >= Favorites.Count)
        {
            ShowToast(L.F("お気に入りの {0} 番はまだありません", index + 1));
            return;
        }
        var path = Favorites[index];
        if (!Directory.Exists(path))
        {
            ShowToast(L.T("フォルダが見つかりません"));
            return;
        }
        if (Folder != null && SamePath(Folder, path))
        {
            ShowToast(L.T("いま開いているフォルダです"));
            return;
        }
        var paths = Targets().Select(t => t.Path).ToList();
        if (paths.Count == 0) return;
        MoveInto(paths, path);
    }

    // MARK: - ごみ箱

    /// <summary>Ctrl+Z で取り消せること</summary>
    private abstract record UndoAction
    {
        /// <summary>ごみ箱に入れた</summary>
        public sealed record Recycled(List<RecycledEntry> Entries) : UndoAction;
        /// <summary>移した・名前を変えた（From が元、To がいま）</summary>
        public sealed record Moved(List<(string From, string To)> Moves) : UndoAction;
        /// <summary>コピーして入れた（取り消すとごみ箱へ）</summary>
        public sealed record Copied(List<string> Paths) : UndoAction;
        /// <summary>タグを変えた。Created はタグのために作った JPEG</summary>
        public sealed record Tagged(List<TagChange> Changes, List<string> Created) : UndoAction;
        /// <summary>Shift+X で撮って、開いているフォルダに入れた（取り消すとごみ箱へ）</summary>
        public sealed record Captured(string Path) : UndoAction;
    }

    /// <summary>したこと（新しいものが後ろ）。Ctrl+Z を押すたびに、後ろから 1 つずつ戻す</summary>
    private readonly List<UndoAction> undoStack = [];

    private void Record(UndoAction action)
    {
        undoStack.Add(action);
        if (undoStack.Count > 50) undoStack.RemoveAt(0);
    }

    /// <summary>ごみ箱に入れられるものがあるか（フォルダは入れない）</summary>
    public bool CanRecycle => Targets().Any(t => !t.IsFolder);

    /// <summary>
    /// 選んでいる画像をごみ箱に入れる（Delete）。エクスプローラーと同じく確かめずに入れる（Ctrl+Z やごみ箱から戻せるため）。
    /// フォルダは入れない（中身ごとうっかり消さないように）。
    /// ごみ箱のない場所（ネットワークの場所など）では、confirmDelete ですぐに消してよいかを必ず聞く
    /// </summary>
    public void MoveToRecycleBin(Func<IReadOnlyList<ImageItem>, bool> confirmDelete)
    {
        FilesChanging?.Invoke();
        var targets = Targets().Where(t => !t.IsFolder).ToList();
        var noBin = targets.Where(t => !RecycleBin.IsAvailable(t.Path)).ToList();
        if (noBin.Count > 0 && !confirmDelete(noBin)) targets = targets.Except(noBin).ToList();
        if (targets.Count == 0) return;
        var wasZoomed = IsZoomed;
        var before = (wasZoomed ? Images : tiles).Select(t => t.Item.Path).ToList();
        var removing = new HashSet<string>(targets.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);
        var firstIndex = Math.Max(0, before.FindIndex(removing.Contains));
        var toDelete = new HashSet<string>(noBin.Select(t => t.Path), StringComparer.OrdinalIgnoreCase);

        // 一覧からは先に消して、次の画像へ。ごみ箱に入れるのは裏で（1 枚ずつ時間がかかり、画面が止まるため。Mac 版と同じ）
        recycling.UnionWith(removing);
        ReloadSelectingNext(before, firstIndex, wasZoomed);
        if (targets.Count > 1) ShowToast(L.F("{0} 個をごみ箱へ移動しています…", targets.Count), stays: true);
        InOrder(async () =>
        {
            var entries = new List<RecycledEntry>();
            int recycled = 0, deleted = 0;
            await RecycleBin.RunAsync(() =>
            {
                foreach (var path in targets.Select(t => t.Path))
                {
                    if (toDelete.Contains(path))
                    {
                        try
                        {
                            File.Delete(path);
                            deleted++;
                        }
                        catch
                        {
                            // 消せなかったものは、一覧に戻る
                        }
                    }
                    else if (RecycleBin.Recycle(path, out var entry))
                    {
                        recycled++;
                        if (entry != null) entries.Add(entry);
                    }
                }
            });
            if (entries.Count > 0) Record(new UndoAction.Recycled(entries));
            recycling.ExceptWith(removing);
            var count = recycled + deleted;
            if (count < targets.Count) Reload(); // 入れられなかったものは、一覧に戻す
            if (count == 0) ShowToast(L.T("ごみ箱へ移動できませんでした"));
            else if (deleted > 0) ShowToast(count == 1 ? L.T("削除しました") : L.F("{0} 個を削除しました", count));
            else ShowToast(count == 1 ? L.T("ごみ箱へ移動しました") : L.F("{0} 個をごみ箱へ移動しました", count));
        });
    }

    /// <summary>ごみ箱に入れている途中のもの（一覧には出さない）</summary>
    private readonly HashSet<string> recycling = new(StringComparer.OrdinalIgnoreCase);
    private Task fileWork = Task.CompletedTask;
    private int fileWorkCount;

    /// <summary>裏でする片付けを、頼まれた順に 1 つずつ（続けて消しても、Ctrl+Z の順番が入れ替わらないように）</summary>
    private void InOrder(Func<Task> work)
    {
        var last = fileWork;
        fileWorkCount++;
        fileWork = Run();

        async Task Run()
        {
            await last.ContinueWith(_ => { }, TaskScheduler.Default); // 前のものが失敗していても続ける
            try
            {
                await work();
            }
            finally
            {
                fileWorkCount--;
            }
        }
    }

    /// <summary>消したり移したりしたものの次（なければ前）を選んで、続けて片付けられるように。拡大中なら次の画像を拡大したまま</summary>
    private void ReloadSelectingNext(List<string> before, int firstIndex, bool wasZoomed)
    {
        Reload(selectNew: false, () =>
        {
            var now = (wasZoomed ? Images : tiles).ToDictionary(t => t.Item.Path, StringComparer.OrdinalIgnoreCase);
            var nextPath = before.Skip(firstIndex).FirstOrDefault(now.ContainsKey)
                           ?? before.Take(firstIndex).LastOrDefault(now.ContainsKey);
            Selected = nextPath == null ? null : now[nextPath];
            IsZoomed = wasZoomed && Selected != null;
            ScrollRequested?.Invoke();
        });
    }

    /// <summary>最後にしたこと（ごみ箱・移動・コピー・名前の変更・タグ）を元に戻す（Ctrl+Z）。続けて押すと、その前のことも</summary>
    public void Undo()
    {
        // ごみ箱に入れている途中なら、終わってからそれを戻す
        if (fileWorkCount == 0) UndoLast();
        else InOrder(() =>
        {
            UndoLast();
            return Task.CompletedTask;
        });
    }

    private void UndoLast()
    {
        if (undoStack.Count == 0) return;
        var action = undoStack[^1];
        undoStack.RemoveAt(undoStack.Count - 1);
        if (action is UndoAction.Tagged tagged)
        {
            UndoTags(tagged);
            return;
        }
        FilesChanging?.Invoke();
        if (action is UndoAction.Copied copied)
        {
            UndoCopied(copied.Paths);
            return;
        }
        if (action is UndoAction.Captured captured)
        {
            UndoCopied([captured.Path], "撮影を取り消しました（ごみ箱へ）");
            return;
        }
        var total = action switch
        {
            UndoAction.Recycled r => r.Entries.Count,
            UndoAction.Moved m => m.Moves.Count,
            _ => 0,
        };
        if (total > 1) ShowToast(L.F("{0} 個を元に戻しています…", total), stays: true);
        InOrder(async () => ShowRestored(await Task.Run(() => PutBack(action))));
    }

    private static HashSet<string> PutBack(UndoAction action)
    {
        var restored = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in action is UndoAction.Recycled bin ? bin.Entries : [])
        {
            if (RecycleBin.Restore(entry)) restored.Add(entry.Original);
        }
        foreach (var (from, to) in action is UndoAction.Moved moved ? moved.Moves : [])
        {
            try
            {
                if (File.Exists(from) || Directory.Exists(from)) continue;
                if (Directory.Exists(to)) Directory.Move(to, from);
                else File.Move(to, from);
                restored.Add(from);
            }
            catch
            {
                // 戻せなかったものは飛ばす
            }
        }
        return restored;
    }

    private void ShowRestored(HashSet<string> restored)
    {
        if (restored.Count == 0)
        {
            ShowToast(L.T("元に戻せませんでした"));
            return;
        }
        var wasZoomed = IsZoomed;
        Reload(selectNew: false, () =>
        {
            // 戻したものを選び直す（いまのフォルダにあれば。書き込みを始めていたら、そのまま）
            if (IsEditing) return;
            var back = tiles.Where(t => restored.Contains(t.Item.Path)).ToList();
            if (back.Count == 0) return;
            Selected = back[0];
            foreach (var t in back) Mark(t);
            UpdateCurrent();
            IsZoomed = wasZoomed && !back[0].IsFolder;
            NotifyTitle();
            ScrollRequested?.Invoke();
        });
        ShowToast(L.T("元に戻しました"));
    }

    // MARK: - 新しいフォルダ・フォルダへ移動・名前の変更

    /// <summary>同じ名前があれば「名前 (2).png」「名前 (3).png」…（エクスプローラーと同じ）</summary>
    private static string UniquePath(string path) => Importer.FreePath(path);

    /// <summary>ファイルやフォルダの名前に使えるか</summary>
    private static bool IsValidName(string name) =>
        name.Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.') && name.Trim() == name;

    private void SelectPath(string path)
    {
        Reveal(PathSet([path]));
        var tile = tiles.FirstOrDefault(t => string.Equals(t.Item.Path, path, StringComparison.OrdinalIgnoreCase));
        Selected = tile;
        ScrollRequested?.Invoke();
    }

    /// <summary>いまのフォルダの中に新しいフォルダを作る（Ctrl+Shift+N）。askName で名前を聞いて、作ったら選ぶ</summary>
    public void NewFolder(Func<string, string?> askName)
    {
        if (Folder == null) return;
        var name = askName(L.T("新しいフォルダー"))?.Trim();
        if (name == null) return;
        if (!IsValidName(name))
        {
            ShowToast(L.T("この名前は使えません"));
            return;
        }
        var path = UniquePath(Path.Combine(Folder, name));
        try
        {
            Directory.CreateDirectory(path);
        }
        catch
        {
            ShowToast(L.T("フォルダを作成できませんでした"));
            return;
        }
        IsZoomed = false;
        Reload(selectNew: false, () => SelectPath(path));
        ShowToast(L.F("“{0}” を作成しました", Path.GetFileName(path)));
    }

    /// <summary>名前を変える（F2・右クリック）。askName には今の名前を渡す（拡張子より前を選んだ状態で聞く）</summary>
    public void Rename(Func<string, bool, string?> askName)
    {
        if (Selected == null) return;
        var item = Selected.Item;
        var old = Path.GetFileName(item.Path.TrimEnd(Path.DirectorySeparatorChar));
        var name = askName(old, item.IsFolder)?.Trim();
        if (name == null || name == old) return;
        if (!IsValidName(name))
        {
            ShowToast(L.T("この名前は使えません"));
            return;
        }
        var target = Path.Combine(Path.GetDirectoryName(item.Path.TrimEnd(Path.DirectorySeparatorChar))!, name);
        var caseOnly = string.Equals(name, old, StringComparison.OrdinalIgnoreCase);
        if (!caseOnly && (File.Exists(target) || Directory.Exists(target)))
        {
            ShowToast(L.T("同じ名前のものがあります"));
            return;
        }
        FilesChanging?.Invoke();
        try
        {
            if (item.IsFolder) Directory.Move(item.Path, target);
            else File.Move(item.Path, target);
        }
        catch
        {
            ShowToast(L.T("名前を変更できませんでした"));
            return;
        }
        Record(new UndoAction.Moved([(item.Path, target)]));
        var wasZoomed = IsZoomed;
        Reload(selectNew: false, () =>
        {
            SelectPath(target);
            IsZoomed = wasZoomed && Selected != null;
        });
    }

    /// <summary>
    /// フォルダのタイルへドラッグした画像を、そのフォルダへ移す（Ctrl+Z で戻せる）。
    /// 移すのはいまのフォルダにあるものだけ（ほかのアプリからのドラッグでは動かさない）
    /// </summary>
    public bool MoveInto(IEnumerable<string> paths, string destination)
    {
        FilesChanging?.Invoke();
        var here = new HashSet<string>(tiles.Select(t => t.Item.Path), StringComparer.OrdinalIgnoreCase);
        var dest = Path.TrimEndingDirectorySeparator(destination);
        var sources = paths.Where(p => here.Contains(p)
                                       && !string.Equals(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)), dest, StringComparison.OrdinalIgnoreCase)
                                       && !string.Equals(Path.TrimEndingDirectorySeparator(p), dest, StringComparison.OrdinalIgnoreCase)
                                       && !dest.StartsWith(Path.TrimEndingDirectorySeparator(p) + Path.DirectorySeparatorChar,
                                                           StringComparison.OrdinalIgnoreCase))
                           .ToList();
        if (sources.Count == 0) return false;
        var wasZoomed = IsZoomed;
        var before = tiles.Select(t => t.Item.Path).ToList();
        var moving = new HashSet<string>(sources, StringComparer.OrdinalIgnoreCase);
        var firstIndex = Math.Max(0, before.FindIndex(moving.Contains));

        var moved = new List<(string From, string To)>();
        foreach (var source in sources)
        {
            var target = UniquePath(Path.Combine(dest, Path.GetFileName(Path.TrimEndingDirectorySeparator(source))));
            try
            {
                if (Directory.Exists(source)) Directory.Move(source, target);
                else File.Move(source, target);
                moved.Add((source, target));
            }
            catch
            {
                // 移せなかったものは飛ばす
            }
        }
        if (moved.Count == 0)
        {
            ShowToast(L.T("移動できませんでした"));
            return false;
        }
        Record(new UndoAction.Moved(moved));
        ReloadSelectingNext(before, firstIndex, wasZoomed);
        var name = KnownFolders.DisplayName(dest);
        ShowToast(moved.Count == 1 ? L.F("“{0}” に移動しました", name) : L.F("{0} 個を “{1}” に移動しました", moved.Count, name));
        return true;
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
            foreach (var t in allTiles) t.Refresh();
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
        var list = new List<object>((tiles.Count + columns - 1) / columns);
        var where = new Dictionary<TileViewModel, int>(tiles.Count);
        void AddRows(List<TileViewModel> group)
        {
            for (var i = 0; i < group.Count; i += columns)
            {
                var row = group.GetRange(i, Math.Min(columns, group.Count - i));
                foreach (var t in row) where[t] = list.Count;
                list.Add(new RowViewModel(row));
            }
        }
        if (IncludesSubfolders && SeparatesFolders && Folder is { } root)
        {
            var groups = tiles.GroupBy(t => t.Item.Group)
                .Select(g => (Name: g.Key, Tiles: g.ToList(), Folder: Path.GetDirectoryName(g.First().Item.Path)!))
                .Concat((IsTagFiltering ? [] : emptyFolders).Select(e => (Name: e.Group, Tiles: new List<TileViewModel>(), Folder: e.Path)))
                .OrderBy(g => g.Name, NaturalComparer.Instance);
            foreach (var group in groups)
            {
                list.Add(new HeaderViewModel(group.Name.Length == 0 ? KnownFolders.DisplayName(root) : group.Name,
                                             group.Tiles.Count, group.Folder));
                AddRows(group.Tiles);
            }
        }
        else
        {
            AddRows(tiles);
        }
        rowOfTile = where;
        Rows = list;
    }
}
