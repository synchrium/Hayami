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
        ["サブフォルダも表示"] = "Include Subfolders",
        ["すべて"] = "All",
        ["写真"] = "Photos",
        ["動画"] = "Videos",
        ["動画 {0} 本"] = "Videos: {0}",
        ["長さ"] = "Duration",
        ["このフォルダには動画がありません。"] = "There are no videos in this folder.",
        ["この動画はここでは再生できません"] = "This video can’t be played here",
        ["{0}版の VLC を入れると、ここで再生できます（videolan.org）"] = "Install VLC ({0}) to play videos here (videolan.org)",
        ["64 ビット（x64）"] = "64-bit x64",
        ["オフ"] = "Off",
        ["続きから {0}（0 で最初から）"] = "Resumed at {0} (press 0 to start over)",
        ["音のオン / オフ"] = "Sound on / off",
        ["入っている VLC の種類が合いません（{0} 版の VLC を入れてください）"] = "The installed VLC doesn’t match. Please install the {0} version of VLC",
        ["フォルダの見出しで区切る"] = "Group by Folder",
        ["読み込み中…"] = "Loading…",
        ["多すぎるので一部だけ表示"] = "Too many items; showing some",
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
        ["既定のアプリで開く（O）"] = "Open in Default App (O)",
        ["エクスプローラーで表示"] = "Show in File Explorer",
        ["地図で開く"] = "Open in Maps",

        // ステータスバー
        ["{0} 枚を選択"] = "{0} selected",

        // 知らせ
        ["このフォルダには画像がありません。"] = "This folder has no images.",
        ["フォルダを開けません。\n{0}"] = "Can’t open the folder.\n{0}",
        ["画像を開けません"] = "Can’t Open Image",
        ["画像を選んでください"] = "Select an Image",
        ["画像をコピーしました"] = "Image copied",
        ["画像をコピーできませんでした"] = "Couldn’t copy the image",
        ["ファイルをコピーしました"] = "File copied",
        ["ファイルを {0} 個コピーしました"] = "Copied {0} files",
        ["ファイルをコピーできませんでした"] = "Couldn’t copy the files",
        ["パスをコピーしました"] = "Path copied",
        ["パスを {0} 個コピーしました"] = "Copied {0} paths",
        ["影を付けてコピー"] = "Copy with Shadow",
        ["トリミング"] = "Crop",
        ["切り取ってコピー"] = "Copy Crop",
        ["切り取って影を付けてコピー"] = "Copy Crop with Shadow",
        ["切り取って保存"] = "Save Crop",
        ["トリミングをやめる"] = "Cancel Crop",
        ["{0} × {1}　Enter：コピー　Shift+Enter：影を付けてコピー　Ctrl+S：保存　Ctrl+Shift+S：影を付けて保存　Esc：やめる"] = "{0} × {1}   Enter: Copy   Shift+Enter: Copy with Shadow   Ctrl+S: Save   Ctrl+Shift+S: Save with Shadow   Esc: Cancel",
        ["切り取って影を付けて保存"] = "Save Crop with Shadow",
        ["切り取ってコピーしました"] = "Copied the crop",
        ["切り取って影を付けてコピーしました"] = "Copied the crop with shadow",
        ["コピーできませんでした"] = "Couldn’t copy",
        ["切り取って保存しました：{0}"] = "Saved the crop: {0}",
        ["保存できませんでした"] = "Couldn’t save",
        ["問題が起きたので、その操作をやめました。\n理由を次のファイルに記録しました：\n{0}"] = "Something went wrong, so Hayami stopped that action.\nThe details were saved to:\n{0}",
        ["影を付けて保存"] = "Save with Shadow",
        ["影を付けてコピーしました"] = "Copied with shadow",
        ["もう影が付いているので、そのままコピーしました"] = "Already has a shadow, copied as is",
        ["影を付けられませんでした"] = "Couldn’t add a shadow",
        ["影を付けて保存しました：{0}"] = "Saved with shadow: {0}",
        ["影を付けて {0} 枚保存しました"] = "Saved {0} images with shadow",
        ["（{0} 枚は失敗）"] = " ({0} failed)",
        ["もう影が付いているので、保存しませんでした"] = "Already has a shadow, not saved",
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
        ["スクリーンショットを撮る（X）"] = "Take a screenshot (X)",
        ["お気に入り"] = "Favorites",
        ["動画の拡大中は使えません（Esc で戻ってから）"] = "Not available while a video is open (press Esc first)",
        ["j k ↑↓ 選ぶ   Enter 開く   Shift+Enter 画像を移す   0〜9 すぐ行く   / 絞り込み   Esc やめる"] = "j k ↑↓ choose   Enter open   Shift+Enter move images   0–9 jump   / filter   Esc close",
        ["スクリーンショットの保存先を見張れません"] = "Can't watch the screenshots folder",
        ["Windows の「切り取り」を開けませんでした"] = "Couldn't open the Windows snipping screen",
        ["撮った画像は増えていません（保存されない場合は、切り取りツールの自動保存をオンに）"] = "No new screenshot (if captures aren't saved, turn on auto-save in Snipping Tool)",
        ["撮影の保存先へ移せませんでした"] = "Couldn't move it to the capture folder",
        ["撮影の保存先：{0}"] = "Capture folder: {0}",
        ["撮影の保存先"] = "Capture folder",
        ["元に戻す"] = "Reset",
        ["変更…"] = "Change…",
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
        ["設定（Ctrl+,）"] = "Settings (Ctrl+,)",
        ["設定"] = "Settings",
        ["キーの一覧"] = "Keyboard Shortcuts",
        ["キーの一覧（F1）"] = "Keyboard Shortcuts (F1)",
        ["絞り込む（例：コピー）"] = "Filter (e.g. copy)",
        ["見つかりません"] = "Nothing found",
        ["Hayami のページ（GitHub）"] = "Hayami on GitHub",
        ["お気に入り"] = "Favorites",
        ["お気に入りを並べ替える…"] = "Reorder Favorites…",
        ["上へ"] = "Move Up",
        ["下へ"] = "Move Down",
        ["お気に入りから外す（フォルダは消えません）"] = "Remove from Favorites (the folder is not deleted)",
        ["お気に入りはまだありません。フォルダを開いて Ctrl+D で追加できます。"] = "No favorites yet. Open a folder and press Ctrl+D to add it.",
        ["ドラッグか ↑ ↓（Alt+↑ ↓）で並べ替えると、番号（1〜9 で開く・Shift+1〜9 で移す）も並んだ順になります。"] = "Drag or use ↑ ↓ (Alt+↑ ↓) to reorder. The numbers (1–9 to open, Shift+1–9 to move) follow the new order.",
        ["見た目"] = "Appearance",
        ["一覧"] = "List",
        ["その他"] = "Other",
        ["閉じる"] = "Close",
        ["画面の大きさ"] = "Screen size",
        ["画面の大きさ {0}%"] = "Screen size {0}%",
        ["標準に戻す"] = "Reset",
        ["詳細の欄・ツールバー・ステータスバー・タイルの名前が大きくなります（Ctrl+Alt+＋ − 0）。画像とタイルの大きさは今までどおり Ctrl+＋ − 0 で。"] = "Makes the info panel, toolbar, status bar and tile names bigger (Ctrl+Alt+Plus / Minus / 0). Images and tiles still use Ctrl+Plus / Minus / 0.",
        ["タイルの大きさ"] = "Tile size",
        ["詳細の欄を出す"] = "Show the info panel",
        ["新しい版を自動で確かめる（1 日 1 回）"] = "Check for new versions automatically (once a day)",
        ["今すぐ確かめる"] = "Check now",
        ["ライト"] = "Light",
        ["ダーク"] = "Dark",
        ["上のフォルダへ（Backspace・Alt＋↑）"] = "Up to the enclosing folder (Backspace, Alt+↑)",

        // 書き込み
        ["書き込み"] = "Mark Up",
        ["① 番号"] = "① Number",
        ["□ 四角"] = "□ Box",
        ["○ 丸"] = "○ Oval",
        ["↗ 矢印"] = "↗ Arrow",
        ["あ 文字"] = "A Text",
        ["文字"] = "Text",
        ["小"] = "S",
        ["中"] = "M",
        ["大"] = "L",
        ["番号を詰める"] = "Renumber",
        ["次は"] = "Next",
        ["実線"] = "Solid",
        ["点線"] = "Dashed",
        ["書き込みあり（大きく表示して E で直せます）"] = "Has markup (open it large and press E to edit)",
        ["ふち"] = "Outline",
        ["コピー"] = "Copy",
        ["終わる"] = "Done",
        ["Esc（直していれば保存）"] = "Esc (saves your changes)",
        ["Enter で決定・Shift+Enter で改行"] = "Enter to confirm, Shift+Enter for a new line",
        ["保存しました：{0}"] = "Saved: {0}",
        ["元のフォルダーに保存できなかったので、こちらに保存しました：\n{0}"] = "Couldn’t save next to the original, so it was saved here:\n{0}",
        ["書き込みを保存できませんでした。"] = "Couldn’t save your markup.",
    };
}

/// <summary>XAML で {local:T 日本語の文} と書くと、いまの言語の文になる</summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class TExtension(string text) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider serviceProvider) => L.T(text);
}
