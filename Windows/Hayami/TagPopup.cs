//
//  TagPopup.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Globalization;

namespace Hayami;

/// <summary>タグを付ける窓の中身（画面の部品には触らない）</summary>
public sealed class TagPopup(List<string> targets, List<string> convert, List<string> order)
{
    public sealed record Row(string Tag, bool IsNew);

    /// <summary>付ける写真（JPEG・PNG）</summary>
    public List<string> Targets { get; } = targets;
    /// <summary>先に JPEG に変えるもの（HEIC など。元の写真はそのまま残す）</summary>
    public List<string> Convert { get; } = convert;
    /// <summary>候補の並び（窓を開いている間は動かさない）</summary>
    public List<string> Order { get; } = order;
    public int Count => Targets.Count + Convert.Count;

    private string query = "";
    public string Query
    {
        get => query;
        set
        {
            if (query == value) return;
            query = value;
            Index = 0;
        }
    }

    public int Index { get; set; }

    public List<Row> Rows()
    {
        var word = PhotoTags.Clean(Query);
        if (word.Length == 0) return Order.Select(t => new Row(t, false)).ToList();
        // ぴったり同じものを先頭に（大文字と小文字・全角と半角は区別しない）
        const CompareOptions options = CompareOptions.IgnoreCase | CompareOptions.IgnoreWidth;
        var compare = CultureInfo.InvariantCulture.CompareInfo;
        var exact = Order.Where(t => compare.Compare(t, word, options) == 0).ToList();
        var found = Order.Where(t => !exact.Contains(t) && compare.IndexOf(t, word, options) >= 0);
        var rows = exact.Concat(found).Select(t => new Row(t, false)).ToList();
        if (exact.Count == 0) rows.Add(new Row(word, true));
        return rows;
    }

    public void Move(int delta)
    {
        var count = Rows().Count;
        if (count > 0) Index = Math.Clamp(Index + delta, 0, count - 1);
    }
}
