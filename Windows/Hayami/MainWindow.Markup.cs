//
//  MainWindow.Markup.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>
/// 書き込み（拡大表示で E）。元のファイルは変えず、横の「名前.hayami.png」に残す。
/// 終わるときは、直していれば自動で保存する
/// </summary>
public partial class MainWindow
{
    private bool IsMarking => Markup.Visibility == Visibility.Visible;

    private string? markPath;      // 開いたファイル
    private string? markTarget;    // 保存する先
    private byte[]? markOriginal;  // 元の画像のファイルの中身

    private void StartMarkup()
    {
        if (!model.IsZoomed || IsMarking || model.Selected is not { IsFolder: false, IsVideo: false } tile) return;
        EndCrop();
        var path = tile.Item.Path;
        BitmapSource? image;
        MarkDocument? doc = null;
        try
        {
            var bytes = File.ReadAllBytes(path);
            if (HayamiPng.Read(bytes) is { } own)
            {
                (doc, markOriginal) = (own.Doc, own.Original);
                markTarget = path;
            }
            else
            {
                markOriginal = bytes;
                // 前にこの画像に書き込んでいれば、その続きから
                (markTarget, doc) = FindTarget(path, bytes);
            }
            image = ClipboardCopy.LoadOriented(new MemoryStream(markOriginal));
        }
        catch
        {
            image = null;
        }
        if (image == null)
        {
            model.ShowToast(L.T("画像を開けません"));
            return;
        }
        doc ??= new MarkDocument
        {
            // 線と文字の大きさ：画面の拡大率に合わせる（大きな写真はそれに合わせて太く）
            Unit = Math.Max(VisualTreeHelper.GetDpi(this).DpiScaleX, Math.Max(image.PixelWidth, image.PixelHeight) / 1600.0),
        };
        // 回して見ている向きのまま書き込む
        var fromData = HayamiPng.Read(File.ReadAllBytes(path)) != null; // 保存した絵は、もう回っている
        var turn = zoomRotation == 0 ? 0 : fromData ? zoomRotation : zoomRotation - doc.Rotation;
        var turned = (turn % 4 + 4) % 4 != 0;
        if (turned) MarkPainter.Rotate(doc, image.PixelWidth, image.PixelHeight, turn);
        markPath = path;
        model.IsEditing = true;
        ZoomScroll.Visibility = Visibility.Collapsed;
        Markup.Visibility = Visibility.Visible;
        MarkBar.Visibility = Visibility.Visible;
        Markup.UpdateLayout();
        Markup.Load(image, doc);
        if (turned && doc.Marks.Count > 0) Markup.Dirty = true;
        Markup.Focus();
    }

    /// <summary>「名前.hayami.png」。別の画像のものがあれば「名前.hayami (2).png」</summary>
    private static (string Target, MarkDocument? Doc) FindTarget(string path, byte[] original)
    {
        var dir = Path.GetDirectoryName(path) ?? ".";
        var stem = Path.GetFileNameWithoutExtension(path);
        if (stem.EndsWith(".hayami", StringComparison.OrdinalIgnoreCase)) stem = stem[..^7];
        for (var n = 1; ; n++)
        {
            var target = Path.Combine(dir, n == 1 ? stem + HayamiPng.Suffix : $"{stem}.hayami ({n}).png");
            if (!File.Exists(target)) return (target, null);
            if (HayamiPng.Read(File.ReadAllBytes(target)) is { } own && PhotoTags.SameExceptTags(own.Original, original))
                return (target, own.Doc);
        }
    }

    /// <summary>保存（書いてから置き換えるので、途中で失敗しても前のものは残る）</summary>
    private bool SaveMarkup(bool? shadow = null)
    {
        if (Markup.Image is not { } image || markTarget == null || markOriginal == null) return false;
        var temp = markTarget + ".tmp";
        try
        {
            if (shadow is { } s) Markup.Doc.Shadow = s;
            var composed = MarkPainter.Compose(image, Markup.Doc, Markup.Doc.Shadow);
            File.WriteAllBytes(temp, WithTags(HayamiPng.Build(composed, Markup.Doc, markOriginal)));
            File.Move(temp, markTarget, overwrite: true);
            Markup.Dirty = false;
            return true;
        }
        catch (Exception ex)
        {
            App.WriteCrashLog(ex);
            try { File.Delete(temp); }
            catch { /* 残っても画像の一覧には出ない */ }
            return false;
        }
    }

    /// <summary>付いていたタグを引き継ぐ（初めて保存するときは、元の写真のタグ）</summary>
    private byte[] WithTags(byte[] png)
    {
        try
        {
            var tags = PhotoTags.Read(File.Exists(markTarget) ? markTarget : markPath!);
            return tags.Count == 0 ? png : PhotoTags.Transform(png, old => PhotoTags.Edited(old, tags, []))?.Bytes ?? png;
        }
        catch
        {
            return png;
        }
    }

    /// <summary>書き込みを終える。直していれば保存する。showSaved なら、保存した画像を表示する</summary>
    private void EndMarkup(bool showSaved = false)
    {
        if (!IsMarking) return;
        var target = markTarget!;
        if (Markup.Dirty)
        {
            if (SaveMarkup())
            {
                model.ShowToast(L.F("保存しました：{0}", Path.GetFileName(target)));
            }
            else
            {
                // そのフォルダーに書けないときは、書き込みをなくさないようにピクチャへ
                target = markTarget = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
                                                   $"Hayami_{DateTime.Now:yyyyMMdd_HHmmss}{HayamiPng.Suffix}");
                MessageBox.Show(this, SaveMarkup()
                    ? L.F("元のフォルダーに保存できなかったので、こちらに保存しました：\n{0}", target)
                    : L.T("書き込みを保存できませんでした。"), "Hayami", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        Markup.Visibility = Visibility.Collapsed;
        MarkBar.Visibility = Visibility.Collapsed;
        ZoomScroll.Visibility = Visibility.Visible;
        Markup.Unload();
        markOriginal = null;
        markPath = markTarget = null;
        model.IsEditing = false;
        RowsView.Focus();
        if (model.IsZoomed) ApplyZoom(); // 下の倍率の表示を戻す
        if (showSaved && File.Exists(target))
        {
            model.ShowFile(target);
            LoadZoomImage(); // 同じファイルを直したときも、新しい絵に
        }
    }

    private void CopyMarkup(bool shadow)
    {
        if (Markup.Image is not { } image) return;
        var ok = false;
        try
        {
            ok = ShadowImage.CopyTransparent(MarkPainter.Compose(image, Markup.Doc, shadow));
        }
        catch (Exception ex)
        {
            App.WriteCrashLog(ex);
        }
        model.ShowToast(ok ? L.T(shadow ? "影を付けてコピーしました" : "画像をコピーしました") : L.T("コピーできませんでした"));
    }

    private void SaveMarkupNow(bool shadow)
    {
        model.ShowToast(SaveMarkup(shadow)
            ? L.F("保存しました：{0}", Path.GetFileName(markTarget!))
            : L.T("保存できませんでした"));
    }

    /// <summary>書き込み中のキー。Alt の付くもの以外はここで受け止める（画像の移動などが起きないように）</summary>
    private bool HandleMarkKey(KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        // いつもの「影を付けてコピー」のキーは、書き込み中も同じ
        if (mods == (ModifierKeys.Control | ModifierKeys.Shift | ModifierKeys.Alt) && (e.Key == Key.System ? e.SystemKey : e.Key) == Key.C)
        {
            CopyMarkup(shadow: true);
            return true;
        }
        if ((mods & (ModifierKeys.Alt | ModifierKeys.Windows)) != 0) return false;
        var key = e.Key == Key.ImeProcessed ? e.ImeProcessedKey : e.Key;
        var shift = (mods & ModifierKeys.Shift) != 0;
        if ((mods & ModifierKeys.Control) != 0)
        {
            switch (key)
            {
                case Key.Z when !shift: Markup.Undo(); break;
                case Key.Y or Key.Z: Markup.Redo(); break;
                case Key.C: CopyMarkup(shadow: false); break;
                case Key.OemPlus or Key.Add: Markup.ZoomBy(1.25); break;
                case Key.OemMinus or Key.Subtract: Markup.ZoomBy(1 / 1.25); break;
                case Key.D0 or Key.NumPad0: Markup.Fit(); break;
                case Key.S: SaveMarkupNow(shadow: shift); break;
                case Key.OemComma when !e.IsRepeat: OpenSettings(); Markup.Focus(); break;
                case Key.OemQuestion when !e.IsRepeat: OpenKeyHelp(); break;
            }
            return true;
        }
        var step = (shift ? 10 : 1) * Markup.Doc.Unit;
        switch (key)
        {
            case Key.N: Markup.SetTool(MarkKind.Number); break;
            case Key.R: Markup.SetTool(MarkKind.Rect); break;
            case Key.O: Markup.SetTool(MarkKind.Ellipse); break;
            case Key.A: Markup.SetTool(MarkKind.Arrow); break;
            case Key.T: Markup.SetTool(MarkKind.Text); break;
            case Key.D: Markup.SetDashed(!Markup.IsDashed); break;
            case Key.F: Markup.ToggleEdge(); break;
            case >= Key.D0 and <= Key.D9 when !shift: Markup.TypeDigit(key - Key.D0); break;
            case >= Key.NumPad0 and <= Key.NumPad9: Markup.TypeDigit(key - Key.NumPad0); break;
            case Key.OemPlus or Key.Add: Markup.AddToNumber(1); break;
            case Key.OemMinus or Key.Subtract: Markup.AddToNumber(-1); break;
            case Key.Delete or Key.Back: Markup.Delete(); break;
            case Key.Left: Markup.Nudge(-step, 0); break;
            case Key.Right: Markup.Nudge(step, 0); break;
            case Key.Up: Markup.Nudge(0, -step); break;
            case Key.Down: Markup.Nudge(0, step); break;
            case Key.F2: Markup.EditText(); break;
            case Key.F1 when !e.IsRepeat: OpenKeyHelp(); break;
            case Key.Enter when !e.IsRepeat: CopyMarkup(shadow: shift); break;
            case Key.Escape when !e.IsRepeat:
                if (Markup.HasSelection) Markup.ClearSelection();
                else EndMarkup(showSaved: true);
                break;
        }
        return true;
    }

    private static IEnumerable<System.Windows.Controls.Primitives.ToggleButton> Toggles(DependencyObject parent)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(parent).OfType<DependencyObject>())
        {
            if (child is System.Windows.Controls.Primitives.ToggleButton toggle) yield return toggle;
            else
                foreach (var deeper in Toggles(child)) yield return deeper;
        }
    }

    /// <summary>上の帯の、いまの道具・色・大きさ・番号の種類に印。使えないものは薄く</summary>
    private void UpdateMarkBar()
    {
        foreach (var button in Toggles(MarkBar))
        {
            var parts = ((string)button.Tag).Split(':');
            var value = int.Parse(parts[1]);
            button.IsChecked = parts[0] switch
            {
                "tool" => (int)Markup.Tool == value,
                "color" => Markup.ColorIndex == value,
                "style" => Markup.StyleIndex == value,
                "dash" => Markup.IsDashed == (value == 1),
                "edge" => Markup.HasEdge,
                _ => Markup.SizeIndex == value,
            };
        }
        NumberOptions.IsEnabled = Markup.ForNumbers;
        LineOptions.IsEnabled = Markup.ForLines;
        EdgeToggle.IsEnabled = Markup.CanEdge;
        NextText.Text = Markup.NextLabel;
        if (Markup.Image != null) model.ZoomStatus = $"{Markup.Percent}%";
        KanaStyle.Visibility = L.IsJapanese ? Visibility.Visible : Visibility.Collapsed;
    }

    private void MarkOption_Click(object sender, RoutedEventArgs e)
    {
        var parts = ((string)((FrameworkElement)sender).Tag).Split(':');
        var value = int.Parse(parts[1]);
        switch (parts[0])
        {
            case "tool": Markup.SetTool((MarkKind)value); break;
            case "color": Markup.SetColor(value); break;
            case "style": Markup.SetStyle(value); break;
            case "dash": Markup.SetDashed(value == 1); break;
            case "edge": Markup.ToggleEdge(); break;
            default: Markup.SetSize(value); break;
        }
        UpdateMarkBar();
        Markup.Focus();
    }

    private void MarkPrevious_Click(object sender, RoutedEventArgs e) => Markup.AddToNumber(-1);
    private void MarkNext_Click(object sender, RoutedEventArgs e) => Markup.AddToNumber(1);

    private void StartMarkup_Click(object sender, RoutedEventArgs e) => StartMarkup();
    private void MarkRenumber_Click(object sender, RoutedEventArgs e) => Markup.Renumber();
    private void MarkCopy_Click(object sender, RoutedEventArgs e) => CopyMarkup(shadow: false);
    private void MarkCopyShadow_Click(object sender, RoutedEventArgs e) => CopyMarkup(shadow: true);
    private void MarkDone_Click(object sender, RoutedEventArgs e) => EndMarkup(showSaved: true);

    protected override void OnClosing(CancelEventArgs e)
    {
        EndMarkup();
        StopVideo();
        base.OnClosing(e);
    }
}
