//
//  Settings.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hayami;

/// <summary>次の起動でも覚えておく設定（Mac 版の UserDefaults に当たる）。%APPDATA%\Hayami\settings.json</summary>
public sealed record VideoPosition(string Path, double Seconds);

public sealed class Settings
{
    public string? LastFolder { get; set; }
    public SortOrder SortOrder { get; set; } = SortOrder.Newest;
    public double TileSize { get; set; } = 180;
    public bool ShowInfo { get; set; }
    /// <summary>サブフォルダも出すとき、フォルダの見出しで区切る</summary>
    public bool SeparatesFolders { get; set; } = true;
    /// <summary>動画の音量（0〜100）と、音を消しているか</summary>
    public int VideoVolume { get; set; } = 100;
    public bool VideoMuted { get; set; }
    /// <summary>長い動画の、途中でやめた位置（新しい順）</summary>
    public List<VideoPosition> VideoPositions { get; set; } = [];
    /// <summary>外観：System（Windows に合わせる）・Light・Dark</summary>
    public string Theme { get; set; } = "System";
    /// <summary>画面の大きさ（詳細の欄・ツールバー・ステータスバー・タイルの名前。Ctrl+Alt+＋ − 0）</summary>
    public double UiScale { get; set; } = 1;
    /// <summary>お気に入りのフォルダ（null ならまだ決めていない＝スクショのフォルダだけ）</summary>
    public List<string>? Favorites { get; set; }
    /// <summary>「撮る」で撮った画像の保存先（お気に入りの 0 番。null なら Windows の保存先のまま）</summary>
    public string? CaptureFolder { get; set; }
    /// <summary>左にお気に入りを出しているか（Shift+B）と、その幅</summary>
    public bool ShowSidebar { get; set; }
    public double SidebarWidth { get; set; } = 190;
    /// <summary>前に使ったタグ（新しい順。ほかのフォルダで付けたものも候補に出す）</summary>
    public List<string> RecentTags { get; set; } = [];
    /// <summary>新しい版を確かめる（1 日 1 回、GitHub の Release を見るだけ）</summary>
    public bool CheckUpdates { get; set; } = true;
    public DateTime? UpdateCheckedAt { get; set; }
    /// <summary>「この版は知らせない」を押した版</summary>
    public string? SkippedVersion { get; set; }

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hayami", "settings.json");

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Settings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath), Options) ?? new();
        }
        catch
        {
            // 壊れていたら最初の状態から
        }
        return new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Options));
        }
        catch
        {
            // 保存できなくても使うのには困らない
        }
    }
}
