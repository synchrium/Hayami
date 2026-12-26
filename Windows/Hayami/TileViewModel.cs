//
//  TileViewModel.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>タイル 1 枚。縮小画像は画面に出ている間だけ持つ（たくさんあってもメモリを食わない）</summary>
public sealed class TileViewModel(ImageItem item, double side) : ObservableObject
{
    /// <summary>画面の拡大率（125% なら 1.25）。縮小画像をくっきり作るのに使う</summary>
    public static double DpiScale { get; set; } = 1;

    public ImageItem Item { get; } = item;
    /// <summary>フォルダはエクスプローラーと同じ表示名（Screenshots → スクリーンショット）</summary>
    public string Name { get; } = item.IsFolder ? KnownFolders.DisplayName(item.Path) : item.Name;
    public bool IsFolder => Item.IsFolder;
    public bool IsVideo => Item.IsVideo;

    private string? durationText;
    /// <summary>動画の長さ（「23:22」。分からなければ空）</summary>
    public string? DurationText { get => durationText; private set => Set(ref durationText, value); }

    private bool durationChecked;

    private async void CheckDuration()
    {
        if (durationChecked || !IsVideo) return;
        durationChecked = true;
        var path = Item.Path;
        DurationText = await Task.Run(() => VideoInfo.DurationText(path));
    }

    private double side = side;
    /// <summary>タイルの画像の大きさ</summary>
    public double Side
    {
        get => side;
        set { if (Set(ref side, value)) RequestIfNeeded(); }
    }

    private bool isSelected;
    public bool IsSelected { get => isSelected; set => Set(ref isSelected, value); }

    private bool isCurrent;
    /// <summary>何枚か選んでいるときの「いま見ている 1 枚」（枠を太く）</summary>
    public bool IsCurrent { get => isCurrent; set => Set(ref isCurrent, value); }

    private string? tagText;
    /// <summary>名前の下に出すタグ（フォルダの中にタグが 1 つもなければ null で、行ごと出さない）</summary>
    public string? TagText { get => tagText; set => Set(ref tagText, value); }

    private bool isDropTarget;
    /// <summary>画像をドラッグして重ねているフォルダのタイル（枠を出す）</summary>
    public bool IsDropTarget { get => isDropTarget; set => Set(ref isDropTarget, value); }

    private bool hasMarks;
    /// <summary>書き込みを直せる画像（.hayami.png の中身がある）。名前ではなく中身で見分ける</summary>
    public bool HasMarks { get => hasMarks; private set => Set(ref hasMarks, value); }

    private bool marksChecked;

    /// <summary>初めて画面に出たときに、裏で見出しだけを読む（上書きされた画像は新しいタイルになる）</summary>
    private async void CheckMarks()
    {
        if (marksChecked || IsFolder || !Item.Path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) return;
        marksChecked = true;
        var path = Item.Path;
        HasMarks = await Task.Run(() =>
        {
            try { return HayamiPng.HasData(path); }
            catch { return false; }
        });
    }

    private BitmapSource? thumbnail;
    public BitmapSource? Thumbnail { get => thumbnail; private set => Set(ref thumbnail, value); }

    private int attached;   // 画面に出ている数（0 なら見えていない）
    private int loadedSize; // いま持っている縮小画像の大きさ
    private int pendingSize; // 作っている途中の大きさ
    private int failures;    // 縮小画像を作れなかった回数

    /// <summary>大きさを変えるたびに作り直さないよう、縮小画像は 160 刻みで作る（Mac 版と同じ）</summary>
    private int WantedSize => (int)(Math.Ceiling(side / 160) * 160 * DpiScale);

    /// <summary>タイルが画面に出た</summary>
    public void Attach()
    {
        attached++;
        RequestIfNeeded();
        CheckMarks();
        CheckDuration();
    }

    /// <summary>タイルが画面から消えた。見えなくなったら縮小画像を手放す</summary>
    public void Detach()
    {
        if (--attached > 0) return;
        attached = 0;
        Thumbnail = null;
        loadedSize = 0;
    }

    /// <summary>DPI が変わったときなどに作り直す</summary>
    public void Refresh() => RequestIfNeeded();

    private void RequestIfNeeded()
    {
        if (attached == 0) return;
        var size = WantedSize;
        if (size == loadedSize || size == pendingSize) return;
        pendingSize = size;
        ThumbnailLoader.Shared.Enqueue(Item.Path, size, () => attached > 0, (image, skipped) =>
        {
            if (pendingSize == size) pendingSize = 0;
            if (skipped)
            {
                // 飛ばしたあとにまた見えるようになっていたら、頼み直す
                RequestIfNeeded();
                return;
            }
            if (attached == 0 || size != WantedSize) return;
            if (image == null && failures < 4)
            {
                // 撮った直後は書き込みが終わっていないことがあるので、少し待ってやり直す（Mac 版と同じ）
                failures++;
                var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    RequestIfNeeded();
                };
                timer.Start();
                return;
            }
            loadedSize = size;
            if (image != null) Thumbnail = image;
        });
    }
}

/// <summary>タイルの 1 行。見えている行だけを作ることで、何千枚あっても軽く動く</summary>
public sealed record RowViewModel(IReadOnlyList<TileViewModel> Tiles);

/// <summary>サブフォルダも出すときの見出しの行。画像をドロップすると、そのフォルダへ移す</summary>
public sealed class HeaderViewModel(string title, int count, string folder) : ObservableObject
{
    public string Title { get; } = title;
    public int Count { get; } = count;
    public string Folder { get; } = folder;

    private bool isDropTarget;
    public bool IsDropTarget { get => isDropTarget; set => Set(ref isDropTarget, value); }
}
