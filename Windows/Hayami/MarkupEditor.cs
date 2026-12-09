//
//  MarkupEditor.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Hayami;

/// <summary>
/// 書き込みの画面。何もないところは今の道具で描き、描いたものはつかんで動かす（道具を持ち替えなくてよい）。
/// 画像のまわりにも置けるように、余白を取って見せる
/// </summary>
public sealed class MarkupEditor : FrameworkElement
{
    public MarkDocument Doc { get; private set; } = new();
    public BitmapSource? Image { get; private set; }
    /// <summary>画面に出す、回した後の画像</summary>
    private BitmapSource? shown;
    /// <summary>開いてから（保存してから）直したか</summary>
    public bool Dirty { get; set; }

    private MarkKind tool = MarkKind.Number;
    private int color;
    private int lineSize;       // 線の太さ（四角・丸・矢印）
    private int textSize = 1;   // 番号と文字の大きさ
    private bool dashed;
    private bool edged = true;  // 白いふち
    private int style;          // 番号の種類
    private readonly int[] next = [1, 1, 1, 1]; // 種類ごとの、次に置く番号
    private Point? ghost;       // 次の番号を薄く出す場所（画像の座標）
    private Mark? selected;

    /// <summary>道具・色・大きさ・選んでいるものが変わった（上の帯の見た目を直す）</summary>
    public event Action? StateChanged;

    public MarkKind Tool => tool;
    public int ColorIndex => selected?.Color ?? color;
    private bool LineTool => tool is MarkKind.Rect or MarkKind.Ellipse or MarkKind.Arrow;
    public int SizeIndex => selected?.Size ?? (LineTool ? lineSize : textSize);
    public bool ForLines => selected?.IsLine ?? LineTool;
    public bool ForNumbers => selected != null ? selected.Kind == MarkKind.Number : tool == MarkKind.Number;
    public bool IsDashed => selected?.Dashed ?? dashed;
    public bool HasEdge => selected != null ? !selected.NoEdge : edged;
    /// <summary>番号のふちはいつもある</summary>
    public bool CanEdge => (selected?.Kind ?? tool) != MarkKind.Number;
    public int StyleIndex => selected is { Kind: MarkKind.Number } m ? m.Style : style;
    public string NextLabel => Numbering.Label(style, next[style]);

    private double scale = 1;   // 画像の画素 → この部品の座標
    private Point origin;       // 画像の左上が来る場所
    private double fit = 1;     // 画面に合わせた倍率
    private bool zoomed;        // 拡大・縮小や移動をした（窓の大きさが変わっても保つ）
    private Point? panFrom;     // つかんで画面を動かしている

    /// <summary>見ている倍率（％）。100 は実際の大きさ</summary>
    public int Percent => (int)Math.Round(scale * VisualTreeHelper.GetDpi(this).DpiScaleX * 100);

    private readonly Stack<string> undo = new();
    private readonly Stack<string> redo = new();

    private enum Drag { None, Move, Start, End, Create }
    private Drag drag;
    private Point dragFrom;     // 画像の座標
    private Mark? before;
    private string? snapshot;   // つかむ前の状態（動かしたら取り消しの履歴に入れる）

    public MarkupEditor()
    {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        Cursor = Cursors.Cross;
        InputMethod.SetIsInputMethodEnabled(this, false); // 道具のキー（N R O A T）が日本語入力に取られないように
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
    }

    public void Load(BitmapSource image, MarkDocument doc)
    {
        Image = image;
        Doc = doc;
        shown = MarkPainter.Rotated(image, doc.Rotation);
        ghost = null;
        ResetNext();
        Dirty = false;
        selected = null;
        drag = Drag.None;
        zoomed = false;
        panFrom = null;
        undo.Clear();
        redo.Clear();
        Layout();
        StateChanged?.Invoke();
    }

    public void Unload()
    {
        Image = shown = null;
        Doc = new();
        selected = null;
        undo.Clear();
        redo.Clear();
    }

    /// <summary>画像のまわりに余白を残して収まる倍率。小さい画像は 3 倍まで大きく見せる</summary>
    private void Layout()
    {
        if (shown is not { } image || RenderSize.Width <= 0 || RenderSize.Height <= 0) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var margin = 120 * Doc.Unit;
        var world = new Rect(-margin, -margin, image.PixelWidth + margin * 2, image.PixelHeight + margin * 2);
        foreach (var m in Doc.Marks) world.Union(MarkPainter.Bounds(m, Doc.Unit));
        var most = Math.Max(image.PixelWidth, image.PixelHeight) < 400 ? 3.0 : 1.0;
        fit = Math.Min(most / dpi, Math.Min(RenderSize.Width / world.Width, RenderSize.Height / world.Height));
        if (!zoomed)
        {
            scale = fit;
            origin = new Point((RenderSize.Width - world.Width * scale) / 2 - world.X * scale,
                               (RenderSize.Height - world.Height * scale) / 2 - world.Y * scale);
        }
        InvalidateVisual();
    }

    // MARK: - 拡大・縮小・移動（見ている画面だけ。保存する画像は変わらない）

    /// <summary>at（なければ真ん中）の場所を動かさずに拡大・縮小</summary>
    public void ZoomBy(double factor, Point? at = null)
    {
        if (shown == null || drag != Drag.None) return;
        var dpi = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var next = Math.Clamp(scale * factor, Math.Min(fit, 0.25 / dpi), 8 / dpi);
        var p = at ?? new Point(RenderSize.Width / 2, RenderSize.Height / 2);
        origin = p - (p - origin) * (next / scale);
        scale = next;
        zoomed = true;
        Moved();
    }

    /// <summary>画面に合わせる</summary>
    public void Fit()
    {
        if (drag != Drag.None) return;
        zoomed = false;
        Layout();
        StateChanged?.Invoke();
    }

    private void Pan(Vector by)
    {
        origin += by;
        zoomed = true;
        Moved();
    }

    /// <summary>画像が画面の外へ行ってしまわないように</summary>
    private void Moved()
    {
        if (shown != null)
        {
            const double keep = 60;
            origin.X = Math.Clamp(origin.X, keep - shown.PixelWidth * scale, Math.Max(RenderSize.Width - keep, keep - shown.PixelWidth * scale));
            origin.Y = Math.Clamp(origin.Y, keep - shown.PixelHeight * scale, Math.Max(RenderSize.Height - keep, keep - shown.PixelHeight * scale));
        }
        ghost = null;
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    /// <summary>Ctrl＋ホイールで拡大・縮小、ホイールで上下（Shift で左右）に移動</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) ZoomBy(e.Delta > 0 ? 1.25 : 1 / 1.25, e.GetPosition(this));
        else if (zoomed) Pan((Keyboard.Modifiers & ModifierKeys.Shift) != 0 ? new Vector(e.Delta, 0) : new Vector(0, e.Delta));
    }

    private void BeginPan(Point at)
    {
        panFrom = at;
        Cursor = Cursors.Hand;
        CaptureMouse();
    }

    /// <summary>中ボタンでつかんで動かす</summary>
    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton != MouseButton.Middle || drag != Drag.None) return;
        BeginPan(e.GetPosition(this));
        e.Handled = true;
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton != MouseButton.Middle || panFrom == null) return;
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Layout();
        StateChanged?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (shown == null) return;
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, origin.X, origin.Y));
        var frame = new Rect(0, 0, shown.PixelWidth, shown.PixelHeight);
        dc.DrawImage(shown, frame);
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(90, 128, 128, 128)), 1 / scale) { DashStyle = DashStyles.Dash };
        dc.DrawRectangle(null, edge, frame); // 元の画像の範囲
        foreach (var m in Doc.Marks) MarkPainter.Draw(dc, m, Doc.Unit);
        if (ghost is { } g && tool == MarkKind.Number && selected == null)
        {
            dc.PushOpacity(0.45);
            MarkPainter.Draw(dc, NewMark(g), Doc.Unit);
            dc.Pop();
        }
        dc.Pop();

        if (selected == null) return;
        var outline = MarkPainter.Bounds(selected, Doc.Unit);
        if (selected.Kind != MarkKind.Arrow)
        {
            var dash = new Pen(Brushes.DodgerBlue, 1) { DashStyle = DashStyles.Dash };
            dc.DrawRectangle(null, dash, new Rect(ToView(outline.TopLeft), ToView(outline.BottomRight)));
        }
        foreach (var (_, p) in Handles(selected))
            dc.DrawRectangle(Brushes.White, new Pen(Brushes.DodgerBlue, 1.5), new Rect(p.X - 5, p.Y - 5, 10, 10));
    }

    private Point ToView(Point p) => new(origin.X + p.X * scale, origin.Y + p.Y * scale);
    private Point ToImage(Point p) => new((p.X - origin.X) / scale, (p.Y - origin.Y) / scale);

    private IEnumerable<(Drag, Point)> Handles(Mark m)
    {
        if (m.Kind is not (MarkKind.Rect or MarkKind.Ellipse or MarkKind.Arrow)) yield break;
        yield return (Drag.Start, ToView(new Point(m.X1, m.Y1)));
        yield return (Drag.End, ToView(new Point(m.X2, m.Y2)));
    }

    /// <summary>その場所にあるもの（手前から）。四角・丸は線の近くだけ（中に番号などを置けるように）</summary>
    private Mark? Find(Point view)
    {
        var p = ToImage(view);
        var slack = 8 / scale;
        for (var i = Doc.Marks.Count - 1; i >= 0; i--)
        {
            var m = Doc.Marks[i];
            bool hit;
            switch (m.Kind)
            {
                case MarkKind.Arrow:
                    Vector line = new Point(m.X2, m.Y2) - new Point(m.X1, m.Y1), to = p - new Point(m.X1, m.Y1);
                    var t = line.LengthSquared > 0 ? Math.Clamp((to.X * line.X + to.Y * line.Y) / line.LengthSquared, 0, 1) : 0;
                    hit = (to - line * t).Length <= slack + 6 * Doc.Unit;
                    break;
                case MarkKind.Rect:
                case MarkKind.Ellipse:
                    var box = MarkPainter.Box(m);
                    Geometry shape = m.Kind == MarkKind.Rect
                        ? new RectangleGeometry(box)
                        : new EllipseGeometry(box);
                    hit = shape.StrokeContains(new Pen(Brushes.Black, slack * 2), p);
                    break;
                default:
                    hit = MarkPainter.Bounds(m, Doc.Unit).Contains(p);
                    break;
            }
            if (hit) return m;
        }
        return null;
    }

    // MARK: - 取り消し

    private void Remember(string state)
    {
        undo.Push(state);
        redo.Clear();
        Dirty = true;
    }

    private void Change(Action edit)
    {
        var state = Doc.ToJson();
        edit();
        if (Doc.ToJson() == state) return;
        Remember(state);
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    public void Undo() => Step(undo, redo);
    public void Redo() => Step(redo, undo);

    private void Step(Stack<string> from, Stack<string> to)
    {
        if (from.Count == 0 || drag != Drag.None) return;
        to.Push(Doc.ToJson());
        Doc = MarkDocument.FromJson(from.Pop())!;
        selected = null;
        ResetNext();
        Dirty = true;
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    // MARK: - 道具・色・大きさ

    public void SetTool(MarkKind kind)
    {
        tool = kind;
        selected = null;
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    /// <summary>選んでいるものがあればそれを、次に描くものもその色に</summary>
    public void SetColor(int index)
    {
        color = index;
        if (selected is { } m) Change(() => m.Color = index);
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    public void SetSize(int index)
    {
        if (ForLines) lineSize = index;
        else textSize = index;
        if (selected is { } m) Change(() => m.Size = index);
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    public void SetDashed(bool value)
    {
        dashed = value;
        if (selected is { IsLine: true } m) Change(() => m.Dashed = value);
        StateChanged?.Invoke();
    }

    public void ToggleEdge()
    {
        if (!CanEdge) return;
        var value = !HasEdge;
        edged = value;
        if (selected is { } m) Change(() => m.NoEdge = !value);
        StateChanged?.Invoke();
    }

    public void SetStyle(int index)
    {
        style = index;
        if (selected is { Kind: MarkKind.Number } m)
        {
            Change(() =>
            {
                m.Style = index;
                m.Number = Math.Min(m.Number, Numbering.Max(index));
            });
            ResetNext();
        }
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    private Mark NewMark(Point p) => new()
    {
        Kind = tool, X1 = p.X, Y1 = p.Y, X2 = p.X, Y2 = p.Y, Color = color,
        Size = LineTool ? lineSize : textSize, Dashed = LineTool && dashed, NoEdge = tool != MarkKind.Number && !edged,
        Style = tool == MarkKind.Number ? style : 0, Number = tool == MarkKind.Number ? next[style] : 0,
    };

    // MARK: - 番号

    private HashSet<int> Used(int s) => Doc.Marks.Where(m => m.Kind == MarkKind.Number && m.Style == s).Select(m => m.Number).ToHashSet();

    /// <summary>from 以上で、まだ使っていないいちばん小さい番号</summary>
    private int FreeFrom(int s, int from)
    {
        var used = Used(s);
        while (used.Contains(from)) from++;
        return Math.Min(from, Numbering.Max(s));
    }

    /// <summary>いま置いてある番号の、いちばん小さいものから先の抜け（なければ 1 から）</summary>
    private void ResetNext()
    {
        for (var s = 0; s < next.Length; s++) next[s] = FreeFrom(s, Used(s).DefaultIfEmpty(1).Min());
    }

    /// <summary>番号の抜けを詰める。いちばん小さい番号はそのまま、種類ごとに（同じ番号どうしは同じまま）</summary>
    public void Renumber()
    {
        Change(() =>
        {
            foreach (var group in Doc.Marks.Where(m => m.Kind == MarkKind.Number).GroupBy(m => m.Style).ToList())
            {
                var values = group.Select(m => m.Number).Distinct().Order().ToList();
                foreach (var m in group.ToList()) m.Number = values[0] + values.IndexOf(m.Number);
            }
        });
        ResetNext();
        StateChanged?.Invoke();
    }

    private DateTime lastDigit = DateTime.MinValue;

    /// <summary>数字を打つと、選んでいる番号（何も選んでいなければ次に置く番号）がその番号に。続けて打てば 2 けた</summary>
    public void TypeDigit(int digit)
    {
        if (!ForNumbers) return;
        var now = selected?.Number ?? next[style];
        var joined = DateTime.UtcNow - lastDigit < TimeSpan.FromSeconds(1);
        lastDigit = DateTime.UtcNow;
        var n = joined && now < 10 ? now * 10 + digit : digit;
        if (n > 0) SetNumber(n);
    }

    public void AddToNumber(int delta)
    {
        if (ForNumbers) SetNumber((selected?.Number ?? next[style]) + delta);
    }

    private void SetNumber(int n)
    {
        if (selected is { } m)
        {
            Change(() => m.Number = Math.Clamp(n, 1, Numbering.Max(m.Style)));
            ResetNext();
        }
        else
        {
            next[style] = Math.Clamp(n, 1, Numbering.Max(style));
        }
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    // MARK: - 選んでいるもの

    public bool HasSelection => selected != null;

    public void ClearSelection()
    {
        selected = null;
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    public void Delete()
    {
        if (selected is not { } m || drag != Drag.None) return;
        selected = null;
        Change(() => Doc.Marks.Remove(m));
        if (m.Kind == MarkKind.Number)
        {
            // 消した番号を、次にまた置けるように
            next[m.Style] = FreeFrom(m.Style, Used(m.Style).Append(m.Number).Min());
            StateChanged?.Invoke();
        }
    }

    public void Nudge(double dx, double dy)
    {
        if (selected is not { } m) return;
        Change(() =>
        {
            m.X1 += dx; m.Y1 += dy;
            m.X2 += dx; m.Y2 += dy;
        });
    }

    public void EditText()
    {
        if (selected is not { Kind: MarkKind.Text } m) return;
        var text = MarkTextDialog.Ask(Window.GetWindow(this), m.Text);
        if (!string.IsNullOrWhiteSpace(text)) Change(() => m.Text = text);
        Focus();
    }

    // MARK: - マウス

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (Image == null) return;
        Focus();
        var at = e.GetPosition(this);
        if (Keyboard.IsKeyDown(Key.Space))
        {
            BeginPan(at); // Space を押しながらのドラッグは、画面を動かす
            return;
        }
        var p = ToImage(at);
        snapshot = Doc.ToJson();

        // 選んでいるものの取っ手
        if (selected != null)
        {
            foreach (var (kind, h) in Handles(selected))
            {
                if ((at - h).Length <= 9)
                {
                    Begin(kind, p);
                    return;
                }
            }
        }

        if (Find(at) is { } found)
        {
            selected = found;
            InvalidateVisual();
            StateChanged?.Invoke();
            if (e.ClickCount == 2 && found.Kind == MarkKind.Text) EditText();
            else Begin(Drag.Move, p);
            return;
        }

        // 何かを選んでいるときの何もないところのクリックは、まず選択を外すだけ（番号がうっかり増えないように）
        if (selected != null)
        {
            ClearSelection();
            if (tool == MarkKind.Number) return;
        }

        var mark = NewMark(p);
        ghost = null;
        switch (tool)
        {
            case MarkKind.Number:
                Doc.Marks.Add(mark);
                next[style] = FreeFrom(style, mark.Number + 1);
                Remember(snapshot);
                // 置いたまま引っぱれば、場所を直せる。選んだままにはしない（続けてクリックで ②③ と置ける）
                selected = mark;
                Begin(Drag.Move, p);
                placing = true;
                break;
            case MarkKind.Text:
                var text = MarkTextDialog.Ask(Window.GetWindow(this), "");
                Focus();
                if (string.IsNullOrWhiteSpace(text)) return;
                mark.Text = text;
                Doc.Marks.Add(mark);
                Remember(snapshot);
                break;
            default:
                Doc.Marks.Add(mark);
                selected = mark;
                Begin(Drag.Create, p);
                break;
        }
        InvalidateVisual();
        StateChanged?.Invoke();
    }

    /// <summary>番号を置いた直後のドラッグ</summary>
    private bool placing;

    private void Begin(Drag kind, Point p)
    {
        drag = kind;
        dragFrom = p;
        before = selected?.Clone();
        placing = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        if (panFrom is { } from)
        {
            panFrom = at;
            Pan(at - from);
            return;
        }
        if (drag == Drag.None || selected == null || before == null)
        {
            var over = Find(at) != null;
            Cursor = over ? Cursors.SizeAll : Cursors.Cross;
            ghost = tool == MarkKind.Number && !over && selected == null ? ToImage(at) : null;
            if (tool == MarkKind.Number) InvalidateVisual();
            return;
        }
        // 窓の外までは持っていけない
        var p = ToImage(new Point(Math.Clamp(at.X, 0, RenderSize.Width), Math.Clamp(at.Y, 0, RenderSize.Height)));
        var d = p - dragFrom;
        // Shift：矢印は 45° きざみ、四角・丸は正方形・正円
        var constrain = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        switch (drag)
        {
            case Drag.Move:
                selected.X1 = before.X1 + d.X; selected.Y1 = before.Y1 + d.Y;
                selected.X2 = before.X2 + d.X; selected.Y2 = before.Y2 + d.Y;
                break;
            case Drag.Start:
                var s = constrain ? Constrain(selected.Kind, new Point(selected.X2, selected.Y2), p) : p;
                selected.X1 = s.X; selected.Y1 = s.Y;
                break;
            default:
                var q = constrain ? Constrain(selected.Kind, new Point(selected.X1, selected.Y1), p) : p;
                selected.X2 = q.X; selected.Y2 = q.Y;
                break;
        }
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        if (ghost == null) return;
        ghost = null;
        InvalidateVisual();
    }

    private static Point Constrain(MarkKind kind, Point anchor, Point p)
    {
        var v = p - anchor;
        if (kind == MarkKind.Arrow)
        {
            var angle = Math.Round(Math.Atan2(v.Y, v.X) / (Math.PI / 4)) * (Math.PI / 4);
            return anchor + new Vector(Math.Cos(angle), Math.Sin(angle)) * v.Length;
        }
        var side = Math.Max(Math.Abs(v.X), Math.Abs(v.Y));
        return anchor + new Vector(v.X < 0 ? -side : side, v.Y < 0 ? -side : side);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (panFrom != null)
        {
            ReleaseMouseCapture();
            return;
        }
        if (drag == Drag.None) return;
        ReleaseMouseCapture();
        Finish();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (panFrom != null)
        {
            panFrom = null;
            Cursor = Cursors.Cross;
        }
        if (drag != Drag.None) Finish(); // ほかの窓に切り替わったなど
    }

    private void Finish()
    {
        var kind = drag;
        drag = Drag.None;
        if (selected is { } m)
        {
            if (kind == Drag.Create)
            {
                // クリックしただけの小さすぎる四角などは作らない
                if ((new Point(m.X2, m.Y2) - new Point(m.X1, m.Y1)).Length * scale < 6)
                {
                    Doc.Marks.Remove(m);
                    selected = null;
                }
                else Remember(snapshot!);
            }
            else if (placing)
            {
                selected = null;
            }
            else if (Doc.ToJson() != snapshot)
            {
                Remember(snapshot!);
            }
        }
        placing = false;
        InvalidateVisual();
        StateChanged?.Invoke();
    }
}

/// <summary>文字を入れる小さな窓。Enter で決定、Shift+Enter で改行</summary>
public static class MarkTextDialog
{
    public static string? Ask(Window? owner, string initial)
    {
        var box = new TextBox
        {
            Text = initial, AcceptsReturn = true, MinHeight = 80, TextWrapping = TextWrapping.NoWrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontSize = 15,
        };
        var window = new Window
        {
            Title = L.T("文字"), Owner = owner, Width = 380, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        var ok = new Button { Content = L.T("OK"), MinWidth = 90, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("キャンセル"), MinWidth = 90, IsCancel = true };
        ok.Click += (_, _) => window.DialogResult = true;
        box.PreviewKeyDown += (_, e) =>
        {
            // 日本語入力の確定の Enter は Key.ImeProcessed で来るので、ここには当たらない
            if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None)
            {
                e.Handled = true;
                window.DialogResult = true;
            }
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(16) };
        panel.Children.Add(box);
        panel.Children.Add(new TextBlock { Text = L.T("Enter で決定・Shift+Enter で改行"), Opacity = 0.65, FontSize = 12, Margin = new Thickness(0, 6, 0, 0) });
        panel.Children.Add(buttons);
        window.Content = panel;
        window.Loaded += (_, _) =>
        {
            box.Focus();
            box.SelectAll();
        };
        return window.ShowDialog() == true ? box.Text.TrimEnd() : null;
    }
}
