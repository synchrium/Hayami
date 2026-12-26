//
//  FolderModel.Tags.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

/// <summary>一覧の上のタグ 1 つ（Count は、押すと何枚になるか）</summary>
public sealed record TagChip(string Tag, int Count, bool IsOn)
{
    public bool IsEnabled => IsOn || Count > 0;
}

/// <summary>写真のタグ：読む・付ける・外す・絞り込む（Mac 版の FolderModel+Tags と同じ）</summary>
public partial class FolderModel
{
    /// <summary>タグの付いている写真だけ</summary>
    private Dictionary<string, IReadOnlyList<string>> tags = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> tagFilter = [];
    private bool showsUntagged;
    private CancellationTokenSource? tagLoad;
    /// <summary>タグの書き込みは 1 つずつ順に</summary>
    private Task tagWork = Task.CompletedTask;

    /// <summary>タグの窓を描き直してほしいとき</summary>
    public event Action? TagsChanged;

    /// <summary>ボタンで選んでもらう窓（題・文・ボタンの名前 → 選んだ番号。やめたら −1）。画面の側から入れる</summary>
    public Func<string, string, string[], int>? AskChoice { get; set; }

    public IReadOnlyList<string> TagsOf(string path) => tags.GetValueOrDefault(path) ?? [];

    private static HashSet<string> PathSet(IEnumerable<string> paths) => new(paths, StringComparer.OrdinalIgnoreCase);

    // MARK: - 読む

    private async void LoadTags()
    {
        tagLoad?.Cancel();
        var source = tagLoad = new CancellationTokenSource();
        var paths = allTiles.Where(t => !t.IsFolder && PhotoTags.CanTag(t.Item.Path)).Select(t => t.Item.Path).ToList();
        Dictionary<string, IReadOnlyList<string>> found = new(StringComparer.OrdinalIgnoreCase);
        if (paths.Count > 0)
        {
            try { found = await Task.Run(() => TagCache.Tags(paths, source.Token)); }
            catch { return; }
        }
        if (source.IsCancellationRequested) return;
        var same = found.Count == tags.Count && found.All(f => tags.TryGetValue(f.Key, out var t) && t.SequenceEqual(f.Value));
        if (same) return;
        tags = found;
        AfterTagsChanged();
    }

    /// <summary>絞り込んでいる最中に増えたもの（名前を変えたものなど）は、消えて見えないように先に読む</summary>
    private void ReadNewTagsIfFiltering()
    {
        if (!IsTagFiltering) return;
        foreach (var t in allTiles.Where(t => !t.IsFolder && !tags.ContainsKey(t.Item.Path) && PhotoTags.CanTag(t.Item.Path)).Take(50))
            if (TagCache.Tags(t.Item.Path) is { Count: > 0 } found) tags[t.Item.Path] = found;
    }

    private void SetTags(string path, IReadOnlyList<string> list)
    {
        TagCache.Forget(path);
        if (list.Count == 0) tags.Remove(path);
        else tags[path] = list;
    }

    /// <summary>タグが変わったあと：窓を開いていなければ絞り込みもやり直し、画面に出す</summary>
    private void AfterTagsChanged()
    {
        if (TagPopup == null && IsTagFiltering)
        {
            tagFilter.IntersectWith(tags.Values.SelectMany(x => x)); // もう付いている写真のないタグでは絞り込まない
            Refilter();
        }
        else RefreshTagLook();
    }

    // MARK: - 絞り込み

    public bool IsTagFiltering => showsUntagged || tagFilter.Count > 0;
    public bool ShowsTagBar => !IsZoomed && (IsTagFiltering || tags.Count > 0);
    public bool ShowsUntagged => showsUntagged;
    public bool ShowsEveryTag => !IsTagFiltering;
    public int EveryCount => allTiles.Count(t => !t.IsFolder);
    public int UntaggedCount => allTiles.Count(IsUntagged);
    /// <summary>絞り込んだら 1 枚もない</summary>
    public bool HasNoMatch => IsTagFiltering && tiles.Count == 0 && allTiles.Count > 0;

    private IReadOnlyList<TagChip> tagChips = [];
    /// <summary>フォルダの中のタグ（多い順）</summary>
    public IReadOnlyList<TagChip> TagChips { get => tagChips; private set => Set(ref tagChips, value); }

    /// <summary>詳細の欄に出すタグ</summary>
    public IReadOnlyList<string> SelectedTags => Selected == null ? [] : TagsOf(Selected.Item.Path);
    public bool CanTagSelected => Selected is { IsFolder: false, IsVideo: false };

    private bool IsUntagged(TileViewModel t) => !t.IsFolder && !t.IsVideo && !tags.ContainsKey(t.Item.Path);

    private List<TileViewModel> Filtered(List<TileViewModel> list)
    {
        if (!IsTagFiltering) return list;
        // タグの窓で直している写真は、窓を閉じるまで消さない
        var editing = PathSet(TagPopup == null ? [] : TagPopup.Targets.Concat(TagPopup.Convert));
        return list.Where(t => !t.IsFolder
            && (editing.Contains(t.Item.Path) || (showsUntagged ? IsUntagged(t) : tagFilter.IsSubsetOf(TagsOf(t.Item.Path))))).ToList();
    }

    /// <summary>絞り込みを当て直す。見えなくなった写真は選択から外す（見えないものを動かさないように）</summary>
    private void Refilter()
    {
        tiles = Filtered(allTiles);
        var visible = tiles.ToHashSet();
        foreach (var t in marked.Where(t => !visible.Contains(t)).ToList())
        {
            marked.Remove(t);
            t.IsSelected = false;
        }
        if (anchor != null && !visible.Contains(anchor)) anchor = null;
        if (selected == null || !visible.Contains(selected))
        {
            if (tiles.FirstOrDefault(marked.Contains) is { } still) SetSelection(still, keepMarks: true);
            else
            {
                // 見えている中で、いまの場所のすぐ後ろ（なければ前）
                var at = selected == null ? 0 : allTiles.IndexOf(selected);
                Selected = allTiles.Skip(Math.Max(at, 0)).FirstOrDefault(visible.Contains) ?? tiles.LastOrDefault();
            }
        }
        UpdateCurrent();
        RebuildRows();
        Notify(nameof(Count));
        NotifyTitle();
        RefreshTagLook();
        ScrollRequested?.Invoke();
    }

    /// <summary>タグの列・タイルの下のタグ・詳細の欄・窓を、いまのタグに合わせる</summary>
    private void RefreshTagLook()
    {
        foreach (var t in allTiles) t.TagText = tags.Count == 0 ? null : string.Join("・", TagsOf(t.Item.Path));
        var totals = tags.Values.SelectMany(x => x).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var seen = showsUntagged ? totals
            : tiles.SelectMany(t => TagsOf(t.Item.Path)).GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
        var chips = totals.OrderByDescending(x => x.Value).ThenBy(x => x.Key, NaturalComparer.Instance)
            .Select(x => new TagChip(x.Key, seen.GetValueOrDefault(x.Key), tagFilter.Contains(x.Key))).ToList();
        if (!chips.SequenceEqual(tagChips)) TagChips = chips;
        foreach (var name in new[] { nameof(ShowsTagBar), nameof(ShowsUntagged), nameof(ShowsEveryTag), nameof(EveryCount),
                                     nameof(UntaggedCount), nameof(HasNoMatch), nameof(SelectedTags), nameof(CanTagSelected) }) Notify(name);
        TagsChanged?.Invoke();
    }

    /// <summary>押すたびに足す / 外す（2 つ押すと、両方付いた写真だけ）</summary>
    public void ToggleTagFilter(string tag)
    {
        showsUntagged = false;
        if (!tagFilter.Remove(tag)) tagFilter.Add(tag);
        Refilter();
    }

    public void ToggleUntagged()
    {
        tagFilter.Clear();
        showsUntagged = !showsUntagged;
        Refilter();
    }

    public void ClearTagFilter()
    {
        if (!IsTagFiltering) return;
        tagFilter.Clear();
        showsUntagged = false;
        Refilter();
    }

    /// <summary>これから選ぶものが絞り込みで隠れているなら、絞り込みをやめる</summary>
    private void Reveal(HashSet<string> paths)
    {
        if (!IsTagFiltering) return;
        var visible = PathSet(tiles.Select(t => t.Item.Path));
        if (allTiles.Any(t => paths.Contains(t.Item.Path) && !visible.Contains(t.Item.Path))) ClearTagFilter();
    }

    /// <summary>別のフォルダを開くとき</summary>
    private void ResetTags()
    {
        tagLoad?.Cancel();
        TagPopup = null;
        tags = new(StringComparer.OrdinalIgnoreCase);
        tagFilter.Clear();
        showsUntagged = false;
    }

    // MARK: - 付ける窓

    public TagPopup? TagPopup { get; private set; }

    private List<string> RecentTags => settings.RecentTags;

    private void Remember(string tag)
    {
        RecentTags.Remove(tag);
        RecentTags.Insert(0, tag);
        if (RecentTags.Count > 30) RecentTags.RemoveRange(30, RecentTags.Count - 30);
        settings.Save();
    }

    /// <summary>選んでいる写真（拡大中・only なら、いま見ている 1 枚）にタグを付ける窓を出す</summary>
    public void OpenTagPopup(bool only = false)
    {
        if (IsEditing || TagPopup != null) return;
        var all = only || IsZoomed ? (Selected == null ? [] : [Selected.Item]) : Targets();
        if (all.Count == 0)
        {
            ShowToast(L.T("写真を選んでから押してください"));
            return;
        }
        var photos = all.Where(i => !i.IsFolder && !i.IsVideo).Select(i => i.Path).ToList();
        if (photos.Count == 0)
        {
            ShowToast(L.T("タグを付けられるのは写真だけです"));
            return;
        }
        var ready = photos.Where(PhotoTags.CanTag).ToList();
        var convert = photos.Where(p => !PhotoTags.CanTag(p)).ToList();
        if (convert.Count > 0)
        {
            var heic = convert.All(p => Path.GetExtension(p).ToLowerInvariant() is ".heic" or ".heif");
            List<string> buttons = [L.T("JPEG にして付ける")];
            if (ready.Count > 0) buttons.Add(L.F("ほかの {0} 枚だけに付ける", ready.Count));
            var answer = AskChoice?.Invoke(heic ? L.T("HEIC にはタグを付けられません") : L.T("タグを付けられるのは JPEG と PNG だけです"),
                L.F("{0} 枚を JPEG に変えてから付けますか？元の写真は、そのまま残ります。", convert.Count), [.. buttons]) ?? -1;
            if (answer < 0) return;
            if (answer == 1) convert = [];
        }
        var here = tags.Values.SelectMany(x => x).GroupBy(x => x).OrderByDescending(g => g.Count())
            .ThenBy(g => g.Key, NaturalComparer.Instance).Select(g => g.Key).ToList();
        TagPopup = new TagPopup(ready, convert, [.. here, .. RecentTags.Where(t => !here.Contains(t))]);
        TagsChanged?.Invoke();
    }

    public void CloseTagPopup()
    {
        if (TagPopup == null) return;
        TagPopup = null;
        AfterTagsChanged();
    }

    /// <summary>選んでいる写真のうち、このタグが付いている枚数</summary>
    public int TaggedCount(string tag, TagPopup popup) => popup.Targets.Count(p => TagsOf(p).Contains(tag));
    /// <summary>フォルダの中で、このタグが付いている枚数</summary>
    public int TotalCount(string tag) => tags.Values.Count(x => x.Contains(tag));
    /// <summary>選んでいる中に、タグの付いた写真があるか</summary>
    public bool HasTags() => Targets().Any(t => tags.ContainsKey(t.Path));

    /// <summary>候補から外す（前に使ったタグ。写真に付いているタグは変えない）</summary>
    public void ForgetTag(string tag)
    {
        RecentTags.Remove(tag);
        settings.Save();
        TagPopup?.Order.Remove(tag);
        TagsChanged?.Invoke();
    }

    private void Enqueue(Func<Task> work)
    {
        var before = tagWork;
        tagWork = Run();
        async Task Run()
        {
            await before;
            try { await work(); }
            catch (Exception e)
            {
                App.WriteCrashLog(e);
                ShowToast(L.T("タグを変えられませんでした（書き込めない場所か、写真の形が合いません）"));
            }
        }
    }

    /// <summary>Enter・クリック：全部に付いていれば外し、そうでなければ付ける。すぐに書き込む</summary>
    public void ToggleTag(TagPopup.Row row)
    {
        if (TagPopup is not { } popup) return;
        if (row.IsNew && !popup.Order.Contains(row.Tag)) popup.Order.Insert(0, row.Tag);
        popup.Query = "";
        popup.Index = Math.Max(popup.Order.IndexOf(row.Tag), 0);
        TagsChanged?.Invoke();
        // 前の書き換えが終わったあとの、いまの姿で決める（JPEG に変えたものも入る）
        Enqueue(() => ChangeTags([.. popup.Targets], [.. popup.Convert], row.Tag,
            add: popup.Convert.Count > 0 || TaggedCount(row.Tag, popup) < popup.Targets.Count, popup));
    }

    /// <summary>詳細の欄の ×</summary>
    public void RemoveTag(string tag)
    {
        if (Selected == null || IsEditing) return;
        var path = Selected.Item.Path;
        Enqueue(() => ChangeTags([path], [], tag, add: false, popup: null));
    }

    private async Task ChangeTags(List<string> targets, List<string> convert, string tag, bool add, TagPopup? popup)
    {
        if (convert.Count > 0) ShowToast(L.T("JPEG に変えています…"));
        var (changes, created, failed) = await Task.Run(() =>
        {
            var changed = new List<TagChange>();
            // 1 枚ずつ（大きい写真を同時に開くと、メモリをたくさん使う）
            var made = convert.Select(p => JpegCopy.Save(p).Path).OfType<string>().ToList();
            var missed = 0;
            foreach (var path in targets.Concat(made))
            {
                try
                {
                    if (PhotoTags.Update(path, add ? [tag] : [], add ? [] : [tag]) is { } change) changed.Add(change);
                }
                catch { missed++; }
            }
            return (changed, made, missed);
        });

        foreach (var change in changes) SetTags(change.Path, change.Tags);
        if (convert.Count > 0 && popup != null)
        {
            popup.Targets.AddRange(created);
            popup.Convert.Clear();
        }
        if (changes.Count > 0 || created.Count > 0) Record(new UndoAction.Tagged(changes, created));
        if (add && changes.Count > 0) Remember(tag);
        var here = PathSet(targets.Concat(created));
        if (created.Count == 0) AfterTagsChanged();
        else Reload(selectNew: false, () => SelectAllOf(here));

        var done = targets.Count + created.Count - failed;
        if (done <= 0)
        {
            ShowToast(L.T("タグを変えられませんでした（書き込めない場所か、写真の形が合いません）"));
            return;
        }
        var text = L.F(add ? "{0} 枚に「{1}」を付けました" : "{0} 枚から「{1}」を外しました", done, tag);
        var bad = failed + convert.Count - created.Count;
        ShowToast(bad > 0 ? text + L.F("（{0} 枚は失敗）", bad) : text);
    }

    /// <summary>選んでいる写真（窓を開いていれば、その窓の写真）のタグを全部外す（Ctrl+Z で戻せる）</summary>
    public void RemoveAllTags()
    {
        if (IsEditing) return;
        var paths = TagPopup != null ? TagPopup.Targets.ToList()
            : IsZoomed ? (Selected == null ? [] : [Selected.Item.Path]) : Targets().Select(t => t.Path).ToList();
        Enqueue(async () =>
        {
            var tagged = paths.Where(tags.ContainsKey).ToList();
            if (tagged.Count == 0)
            {
                ShowToast(L.T("タグは付いていません"));
                return;
            }
            var (changes, failed) = await Task.Run(() =>
            {
                var changed = new List<TagChange>();
                var missed = 0;
                foreach (var path in tagged)
                {
                    try { if (PhotoTags.RemoveAll(path) is { } change) changed.Add(change); }
                    catch { missed++; }
                }
                return (changed, missed);
            });
            foreach (var change in changes) SetTags(change.Path, []);
            if (changes.Count > 0) Record(new UndoAction.Tagged(changes, []));
            AfterTagsChanged();
            ShowToast(changes.Count == 0 ? L.T("タグを変えられませんでした（書き込めない場所か、写真の形が合いません）")
                : L.F("{0} 枚のタグをすべて外しました", changes.Count) + (failed > 0 ? L.F("（{0} 枚は失敗）", failed) : ""));
        });
    }

    // MARK: - 取り消す

    private void UndoTags(UndoAction.Tagged action) => Enqueue(async () =>
    {
        var made = PathSet(action.Created);
        var back = await Task.Run(() =>
        {
            var restored = new List<TagChange>();
            foreach (var change in action.Changes.Where(c => !made.Contains(c.Path)))
            {
                try { if (PhotoTags.Revert(change) is { } done) restored.Add(done); }
                catch { /* ほかで変わったもの・消えたものは飛ばす */ }
            }
            return restored;
        });
        foreach (var change in back) SetTags(change.Path, change.Tags);
        // タグのために作った JPEG はごみ箱へ（ごみ箱のない場所では残す）
        var recycled = 0;
        foreach (var path in action.Created.Where(File.Exists))
        {
            if (!RecycleBin.IsAvailable(path) || !RecycleBin.Recycle(path, out _)) continue;
            recycled++;
            SetTags(path, []);
            TagPopup?.Targets.Remove(path);
        }
        if (TagPopup is { Count: 0 }) TagPopup = null;
        if (recycled > 0) Reload();
        AfterTagsChanged();
        ShowToast(back.Count == 0 && recycled == 0 ? L.T("元に戻せませんでした") : L.T("タグを元に戻しました"));
    });
}
