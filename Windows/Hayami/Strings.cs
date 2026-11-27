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
        ["ごみ箱へ移動"] = "Move to Recycle Bin",
        ["新しいフォルダー"] = "New folder",
        ["フォルダーの名前を入れてください。"] = "Enter a name for the folder.",
        ["名前の変更"] = "Rename",
        ["新しい名前を入れてください。"] = "Enter a new name.",
        ["OK"] = "OK",
        ["キャンセル"] = "Cancel",
        ["この名前は使えません"] = "This name can’t be used",
        ["フォルダを作成できませんでした"] = "Couldn’t create the folder",
        ["“{0}” を作成しました"] = "Created “{0}”",
        ["同じ名前のものがあります"] = "An item with that name already exists",
        ["名前を変更できませんでした"] = "Couldn’t rename",
        ["移動できませんでした"] = "Couldn’t move",
        ["“{0}” に移動しました"] = "Moved to “{0}”",
        ["{0} 個を “{1}” に移動しました"] = "Moved {0} items to “{1}”",
        ["お気に入りのフォルダ（1〜9 のキーで開く）"] = "Favorite folders (open with keys 1–9)",
        ["このフォルダをお気に入りに追加"] = "Add this folder to Favorites",
        ["このフォルダをお気に入りから外す"] = "Remove this folder from Favorites",
        ["“{0}” をお気に入りに追加しました"] = "Added “{0}” to Favorites",
        ["“{0}” をお気に入りから外しました"] = "Removed “{0}” from Favorites",
        ["フォルダが見つかりません"] = "Folder not found",
        ["ごみ箱へ移動しました"] = "Moved to the Recycle Bin",
        ["{0} 個をごみ箱へ移動しました"] = "Moved {0} items to the Recycle Bin",
        ["ごみ箱へ移動できませんでした"] = "Couldn’t move to the Recycle Bin",
        ["削除しました"] = "Deleted",
        ["{0} 個を削除しました"] = "Deleted {0} items",
        ["元に戻しました"] = "Restored",
        ["元に戻せませんでした"] = "Couldn’t restore",
        ["“{0}” を完全に削除しますか？"] = "Permanently delete “{0}”?",
        ["{0} 個の項目を完全に削除しますか？"] = "Permanently delete {0} items?",
        ["この場所にはごみ箱がありません。削除すると元に戻せません。"] = "This location doesn’t have a Recycle Bin. You can’t undo this.",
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
        ["お気に入りの {0} 番はまだありません"] = "There's no favorite folder {0} yet",
        ["いま開いているフォルダです"] = "That's the folder you have open",
        ["選んでいる画像を移す"] = "Move Selected Images To",
        ["新しい版 Hayami {0} が出ています"] = "Hayami {0} is available",
        ["見る"] = "View",
        ["この版は知らせない"] = "Skip This Version",
        ["閉じる（次に起動したときにまた知らせます）"] = "Close (you'll be reminded next time Hayami starts)",
        ["新しい版を確かめる（1 日 1 回）"] = "Check for Updates Automatically (once a day)",
        ["今すぐ新しい版を確かめる"] = "Check for Updates Now",
        ["いまの版がいちばん新しい版です（または GitHub につながりませんでした）"] = "You're up to date (or GitHub couldn't be reached).",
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
