//
//  CropOverlay.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Hayami;

/// <summary>
/// トリミングの枠（拡大表示の画像の上に重ねる）。枠の中をドラッグで動かす、取っ手（四隅・四辺）で大きさを変える、
/// 枠の外をドラッグで引き直す。範囲はこの部品の座標（＝画面に見えている画像の大きさ）で持つ
/// </summary>
public sealed class CropOverlay : FrameworkElement
{
    /// <summary>選んでいる範囲（見えている画像の座標）</summary>
    public Rect Selection { get; private set; }

    /// <summary>範囲が変わったとき（大きさの表示を直す）</summary>
    public event Action? SelectionChanged;

    private const double HandleSize = 9;
    private const double MinSize = 6;

    private enum Grip { None, Move, Left, Top, Right, Bottom, TopLeft, TopRight, BottomLeft, BottomRight }

    private Grip grip;
    private bool drawingNew;
    private Point start;
    private Rect startRect;

    private static readonly Brush Dim = Frozen(new SolidColorBrush(Color.FromArgb(120, 0, 0, 0)));
    private static readonly Pen Outer = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(160, 0, 0, 0))), 3));
    private static readonly Pen Inner = Frozen(new Pen(Brushes.White, 1));
    private static readonly Pen Third = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(90, 255, 255, 255))), 1));
    private static readonly Pen HandlePen = Frozen(new Pen(Frozen(new SolidColorBrush(Color.FromArgb(200, 0, 0, 0))), 1));

    private static T Frozen<T>(T f) where T : Freezable
    {
        f.Freeze();
        return f;
    }

    public CropOverlay()
    {
        Focusable = false;
        Cursor = Cursors.Cross;
        SnapsToDevicePixels = true;
    }

    /// <summary>画像全体を選んだ状態から始める</summary>
    public void Reset()
    {
        Selection = new Rect(RenderSize);
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <summary>見えている大きさに対する割合（0〜1）。拡大・縮小しても同じ場所を指す</summary>
    public Rect Fraction => RenderSize.Width <= 0 || RenderSize.Height <= 0
        ? new Rect(0, 0, 1, 1)
        : new Rect(Selection.X / RenderSize.Width, Selection.Y / RenderSize.Height,
                   Selection.Width / RenderSize.Width, Selection.Height / RenderSize.Height);

    /// <summary>拡大・縮小・窓の大きさが変わったら、範囲も同じ割合で付いていく</summary>
    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        var old = info.PreviousSize;
        if (old.Width > 0 && old.Height > 0 && !Selection.IsEmpty)
        {
            double sx = info.NewSize.Width / old.Width, sy = info.NewSize.Height / old.Height;
            Selection = new Rect(Selection.X * sx, Selection.Y * sy, Selection.Width * sx, Selection.Height * sy);
        }
        else
        {
            Selection = new Rect(info.NewSize);
        }
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    protected override void OnRender(DrawingContext dc)
    {
        var full = new Rect(RenderSize);
        dc.DrawRectangle(Brushes.Transparent, null, full); // どこでもマウスを受け取る
        if (Selection.IsEmpty) return;
        // 外側を暗く
        var outside = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(full), new RectangleGeometry(Selection));
        dc.DrawGeometry(Dim, null, outside);
        // 3 分割の線（構図の目安）
        for (var i = 1; i <= 2; i++)
        {
            var x = Selection.X + Selection.Width * i / 3;
            var y = Selection.Y + Selection.Height * i / 3;
            dc.DrawLine(Third, new Point(x, Selection.Top), new Point(x, Selection.Bottom));
            dc.DrawLine(Third, new Point(Selection.Left, y), new Point(Selection.Right, y));
        }
        // 枠（どんな画像の上でも見えるように、黒い太線の上に白い細線）
        dc.DrawRectangle(null, Outer, Selection);
        dc.DrawRectangle(null, Inner, Selection);
        foreach (var (_, r) in Handles()) dc.DrawRectangle(Brushes.White, HandlePen, r);
    }

    private IEnumerable<(Grip, Rect)> Handles()
    {
        var s = Selection;
        double h = HandleSize, cx = s.X + s.Width / 2, cy = s.Y + s.Height / 2;
        Rect At(double x, double y) => new(x - h / 2, y - h / 2, h, h);
        yield return (Grip.TopLeft, At(s.Left, s.Top));
        yield return (Grip.TopRight, At(s.Right, s.Top));
        yield return (Grip.BottomLeft, At(s.Left, s.Bottom));
        yield return (Grip.BottomRight, At(s.Right, s.Bottom));
        yield return (Grip.Top, At(cx, s.Top));
        yield return (Grip.Bottom, At(cx, s.Bottom));
        yield return (Grip.Left, At(s.Left, cy));
        yield return (Grip.Right, At(s.Right, cy));
    }

    private Grip HitTest(Point p)
    {
        foreach (var (g, r) in Handles())
        {
            var near = r;
            near.Inflate(4, 4); // 小さい取っ手でもつかみやすく
            if (near.Contains(p)) return g;
        }
        return Selection.Contains(p) ? Grip.Move : Grip.None;
    }

    private static Cursor CursorFor(Grip g) => g switch
    {
        Grip.TopLeft or Grip.BottomRight => Cursors.SizeNWSE,
        Grip.TopRight or Grip.BottomLeft => Cursors.SizeNESW,
        Grip.Left or Grip.Right => Cursors.SizeWE,
        Grip.Top or Grip.Bottom => Cursors.SizeNS,
        Grip.Move => Cursors.SizeAll,
        _ => Cursors.Cross,
    };

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        start = Clamp(e.GetPosition(this));
        startRect = Selection;
        grip = HitTest(start);
        drawingNew = grip == Grip.None;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = Clamp(e.GetPosition(this));
        if (!IsMouseCaptured)
        {
            Cursor = CursorFor(HitTest(p));
            return;
        }
        double dx = p.X - start.X, dy = p.Y - start.Y;
        var full = new Rect(RenderSize);
        Rect next;
        if (drawingNew)
        {
            next = new Rect(start, p);
        }
        else if (grip == Grip.Move)
        {
            var x = Math.Clamp(startRect.X + dx, 0, full.Width - startRect.Width);
            var y = Math.Clamp(startRect.Y + dy, 0, full.Height - startRect.Height);
            next = new Rect(x, y, startRect.Width, startRect.Height);
        }
        else
        {
            double l = startRect.Left, t = startRect.Top, r = startRect.Right, b = startRect.Bottom;
            if (grip is Grip.Left or Grip.TopLeft or Grip.BottomLeft) l += dx;
            if (grip is Grip.Right or Grip.TopRight or Grip.BottomRight) r += dx;
            if (grip is Grip.Top or Grip.TopLeft or Grip.TopRight) t += dy;
            if (grip is Grip.Bottom or Grip.BottomLeft or Grip.BottomRight) b += dy;
            // 逆向きに引っぱっても、左上と右下を入れ替えて続けられる
            next = new Rect(new Point(Math.Clamp(l, 0, full.Width), Math.Clamp(t, 0, full.Height)),
                            new Point(Math.Clamp(r, 0, full.Width), Math.Clamp(b, 0, full.Height)));
        }
        Selection = next;
        InvalidateVisual();
        SelectionChanged?.Invoke();
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        // 小さすぎる（クリックしただけ）なら、前の範囲に戻す
        if (Selection.Width < MinSize || Selection.Height < MinSize)
        {
            Selection = startRect;
            InvalidateVisual();
            SelectionChanged?.Invoke();
        }
        e.Handled = true;
    }

    private Point Clamp(Point p) => new(Math.Clamp(p.X, 0, RenderSize.Width), Math.Clamp(p.Y, 0, RenderSize.Height));
}
