//
//  MainWindow.Capture.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace Hayami;

/// <summary>
/// 「撮る」：窓を最小化して Windows の「切り取り」（Win+Shift+S と同じ画面）を呼び、
/// スクリーンショットの保存先に新しい画像ができたら、撮影の保存先へ移して選ぶ。
/// 保存先は Windows の設定のままで、Hayami は画面そのものは読まない
/// </summary>
public partial class MainWindow
{
    private FileSystemWatcher? captureWatcher;
    private DispatcherTimer? captureTimer;
    private WindowState stateBeforeCapture;
    private DateTime captureStarted;
    private DateTime? overlayClosedAt;
    private bool overlaySeen;
    private bool captureFound;
    private uint clipboardBeforeCapture;
    private string? captureInto; // Shift+X：撮影の保存先ではなく、押したときに開いていたフォルダへ
    private DateTime? cancelledAt; // やめたと見て窓を戻した時刻（念のため、もう少しだけ見張る）

    private void Capture_Click(object sender, RoutedEventArgs e) => StartCapture();

    /// <summary>here（Shift+X）なら、撮影の保存先ではなく、いま開いているフォルダに入れる</summary>
    private async void StartCapture(bool here = false)
    {
        if (here && model.Folder == null)
        {
            model.ShowToast(L.T("先にフォルダを開いてください"));
            return;
        }
        if (captureTimer != null)
        {
            if (cancelledAt == null) return; // 撮っている途中
            EndCapture();
        }

        var source = KnownFolders.Screenshots();
        try
        {
            var w = new FileSystemWatcher(source) { NotifyFilter = NotifyFilters.FileName };
            void Found(string path) => Dispatcher.BeginInvoke(() => CaptureArrived(path));
            w.Created += (_, a) => Found(a.FullPath);
            w.Renamed += (_, a) => Found(a.FullPath); // 仮の名前で書いてから付け直す場合
            w.EnableRaisingEvents = true;
            captureWatcher = w;
        }
        catch
        {
            model.ShowToast(L.T("スクリーンショットの保存先を見張れません"));
            return;
        }

        captureStarted = DateTime.UtcNow;
        captureInto = here ? model.Folder : null;
        overlayClosedAt = null;
        overlaySeen = false;
        captureFound = false;
        cancelledAt = null;
        clipboardBeforeCapture = GetClipboardSequenceNumber();
        stateBeforeCapture = WindowState;
        captureTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
        captureTimer.Tick += CaptureTick;

        WindowState = WindowState.Minimized;
        await Task.Delay(250); // 窓が消えてから撮る画面を出す
        try
        {
            Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true });
        }
        catch
        {
            EndCapture();
            RestoreAfterCapture();
            model.ShowToast(L.T("Windows の「切り取り」を開けませんでした"));
            return;
        }
        captureTimer?.Start();
    }

    /// <summary>
    /// やめた（Esc）ときや、ファイルができないときに、最小化したままにしない。
    /// 撮ればクリップボードにも入るので、切り取りの画面が閉じてもクリップボードが変わらなければ、やめたと見てすぐ戻す
    /// </summary>
    private void CaptureTick(object? sender, EventArgs e)
    {
        var now = DateTime.UtcNow;
        if (cancelledAt is { } cancelled)
        {
            if (now - cancelled > TimeSpan.FromSeconds(5)) EndCapture();
            return;
        }
        // 自分で窓を戻したら、待つのをやめる
        if (WindowState != WindowState.Minimized)
        {
            EndCapture();
            return;
        }
        if (IsSnippingInFront())
        {
            overlaySeen = true;
            overlayClosedAt = null;
        }
        else if (overlaySeen)
        {
            overlayClosedAt ??= now;
        }
        var copied = GetClipboardSequenceNumber() != clipboardBeforeCapture;
        var closedFor = overlayClosedAt is { } closed ? now - closed : TimeSpan.Zero;
        if (!copied && closedFor > TimeSpan.FromSeconds(0.6))
        {
            cancelledAt = now;
            RestoreAfterCapture();
            return;
        }
        // 撮ったのにファイルができない（自動保存がオフ）か、1 分たった
        var noFile = copied && closedFor > TimeSpan.FromSeconds(5);
        if (!noFile && now - captureStarted < TimeSpan.FromSeconds(60)) return;
        EndCapture();
        RestoreAfterCapture();
        if (noFile) model.ShowToast(L.T("撮った画像は増えていません（保存されない場合は、切り取りツールの自動保存をオンに）"));
    }

    private async void CaptureArrived(string path)
    {
        if (captureTimer == null || captureFound) return;
        if (Path.GetExtension(path).ToLowerInvariant() is not (".png" or ".jpg" or ".jpeg")) return;
        captureFound = true;
        // 書き終わるまで待つ（最大 5 秒）
        for (var i = 0; i < 50 && !IsWritten(path); i++) await Task.Delay(100);
        EndCapture();
        RestoreAfterCapture();
        model.ReceiveCapture(path, captureInto);
        RowsView.Focus();
    }

    private static bool IsWritten(string path)
    {
        try
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return stream.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    private void EndCapture()
    {
        captureTimer?.Stop();
        captureTimer = null;
        captureWatcher?.Dispose();
        captureWatcher = null;
    }

    private void RestoreAfterCapture()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = stateBeforeCapture == WindowState.Minimized ? WindowState.Normal : stateBeforeCapture;
        Activate();
        // ほかのアプリが前にいると Activate だけでは出ないことがある
        Topmost = true;
        Topmost = false;
    }

    private static bool IsSnippingInFront()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var id);
            using var process = Process.GetProcessById((int)id);
            return process.ProcessName is "SnippingTool" or "ScreenClippingHost" or "ScreenSketch";
        }
        catch
        {
            return false;
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
}
