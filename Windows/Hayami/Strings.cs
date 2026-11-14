//
//  Strings.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Globalization;
using System.Windows.Markup;

namespace Hayami;

/// <summary>
/// 画面の文字（日本語と英語）。Mac 版の Localizable.xcstrings と同じく、日本語の文をそのまま鍵にする。
/// Windows の表示言語が日本語なら日本語、それ以外は英語。
/// 試すときは環境変数 HAYAMI_LANG=en（または ja）で切り替えられる
/// </summary>
public static class L
{
    public static readonly bool IsJapanese = DetectJapanese();

    private static bool DetectJapanese()
    {
        var forced = Environment.GetEnvironmentVariable("HAYAMI_LANG");
        if (!string.IsNullOrEmpty(forced)) return forced.StartsWith("ja", StringComparison.OrdinalIgnoreCase);
        return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "ja";
    }

    /// <summary>日本語の文を、いまの言語の文に</summary>
    public static string T(string ja) => IsJapanese ? ja : English.GetValueOrDefault(ja, ja);

    /// <summary>{0} などを埋める文</summary>
    public static string F(string ja, params object[] args) => string.Format(CultureInfo.CurrentCulture, T(ja), args);

    /// <summary>「フォルダ ○ 個」（英語は 1 folder / N folders）</summary>
    public static string Folders(int count) =>
        IsJapanese ? $"フォルダ {count} 個" : count == 1 ? "1 folder" : $"{count} folders";

    /// <summary>「○ 枚」（英語は 1 枚なら image、ほかは images）</summary>
    public static string Images(int count) =>
        IsJapanese ? $"{count} 枚" : count == 1 ? "1 image" : $"{count} images";

    /// <summary>英語の訳。Mac 版と同じ言い回しにそろえる（Windows だけのものは Windows の言い方で）</summary>
    private static readonly Dictionary<string, string> English = new()
    {
        // 上の操作・メニュー
        ["フォルダを開く…"] = "Open Folder…",
        ["フォルダを開く"] = "Open Folder",
        ["読み直す"] = "Reload",
        ["詳細"] = "Info",
        ["詳細（I）"] = "Info (I)",
        ["タイルの大きさ（Ctrl＋ホイール）"] = "Tile Size (Ctrl+Wheel)",
        ["並び順"] = "Sort By",
        ["新しい順"] = "Newest First",
        ["古い順"] = "Oldest First",
        ["名前順"] = "Name",
        ["名前の逆順"] = "Name (Reversed)",
        ["画像をコピー"] = "Copy Image",
        ["ファイルをコピー"] = "Copy File",
        ["パスをコピー"] = "Copy Path",
        ["既定のアプリで開く"] = "Open in Default App",
        ["エクスプローラーで表示"] = "Show in File Explorer",
        ["地図で開く"] = "Open in Maps",

        // ステータスバー
        ["{0} 枚を選択"] = "{0} selected",

        // 知らせ
        ["このフォルダには画像がありません。"] = "This folder has no images.",
        ["フォルダを開けません。\n{0}"] = "Can’t open the folder.\n{0}",
        ["画像を開けません"] = "Can’t Open Image",
        ["画像を選んでください"] = "Select an Image",
        ["読み込み中…"] = "Loading…",
        ["画像をコピーしました"] = "Image copied",
        ["画像をコピーできませんでした"] = "Couldn’t copy the image",
        ["ファイルをコピーしました"] = "File copied",
        ["ファイルを {0} 個コピーしました"] = "Copied {0} files",
        ["ファイルをコピーできませんでした"] = "Couldn’t copy the files",
        ["パスをコピーしました"] = "Path copied",
        ["パスを {0} 個コピーしました"] = "Copied {0} paths",
        ["パスをコピーできませんでした"] = "Couldn’t copy the paths",

        // 詳細
        ["ファイル"] = "File",
        ["名前"] = "Name",
        ["種類"] = "Kind",
        ["ファイルの大きさ"] = "File Size",
        ["{0} バイト"] = "{0} bytes",
        ["画素"] = "Dimensions",
        ["作成日"] = "Created",
        ["変更日"] = "Modified",
        ["場所"] = "Where",
        ["撮影"] = "Capture",
        ["撮影日"] = "Date Taken",
        ["カメラ"] = "Camera",
        ["レンズ"] = "Lens",
        ["絞り"] = "Aperture",
        ["シャッター"] = "Shutter",
        ["焦点距離"] = "Focal Length",
        ["ソフト"] = "Software",
        ["緯度"] = "Latitude",
        ["経度"] = "Longitude",
        ["高さ"] = "Altitude",
        ["PNG の情報"] = "PNG Info",
        ["フォルダ"] = "Folder",
        ["外観"] = "Appearance",
        ["システムに合わせる"] = "System",
        ["ライト"] = "Light",
        ["ダーク"] = "Dark",
        ["上のフォルダへ（Backspace・Alt＋↑）"] = "Up to the enclosing folder (Backspace, Alt+↑)",
    };
}

/// <summary>XAML で {local:T 日本語の文} と書くと、いまの言語の文になる</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(text);
}
