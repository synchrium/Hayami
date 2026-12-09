//
//  SingleInstance.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace Hayami;

/// <summary>
/// 2 つ起動できないようにする。同じ画像の書き込みや設定を、2 つの Hayami が上書きし合わないように。
/// 2 つ目を起動したら、先に開いている窓を手前に出して終わる。
/// </summary>
internal static class SingleInstance
{
    // Local\ なので、同じ PC でもログインしているユーザーごとに 1 つ
    private const string MutexName = @"Local\synchrium.Hayami.instance";
    private const string ShowName = @"Local\synchrium.Hayami.show";

    // 起動している間は持ち続ける（手放すと次の起動が 1 つ目になってしまう）
    private static Mutex? mutex;
    private static EventWaitHandle? show;

    /// <summary>1 つ目なら true。2 つ目なら、先の窓を呼んで false</summary>
    public static bool Claim(Application app)
    {
        mutex = new Mutex(false, MutexName, out var first);
        show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName);
        if (!first)
        {
            // 手前に出す権利は今起動した側にあるので、先の側に渡してから呼ぶ
            AllowSetForegroundWindow(-1);
            show.Set();
            return false;
        }
        ThreadPool.RegisterWaitForSingleObject(show,
            (_, _) => app.Dispatcher.BeginInvoke(new Action(() => BringToFront(app.MainWindow))),
            null, Timeout.Infinite, false);
        return true;
    }

    private static void BringToFront(Window? window)
    {
        if (window == null) return;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        // 最小化していたら元の大きさ（最大化していたなら最大化）に戻す
        if (IsIconic(handle)) ShowWindow(handle, 9 /* SW_RESTORE */);
        // 設定などの窓を開いているときは、そちらを手前に
        SetForegroundWindow(GetLastActivePopup(handle));
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hWnd, int command);
    [DllImport("user32.dll")] private static extern IntPtr GetLastActivePopup(IntPtr hWnd);
}
