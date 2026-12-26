//
//  MainWindow.FullScreen.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Media;

namespace Hayami;

/// <summary>
/// F11 で全画面。拡大中はバーや詳細を隠して、黒い背景に写真・動画だけを出す。
/// 一覧では窓が全画面になるだけ。もう一度 F11（拡大中は Esc でも）で元に戻る
/// </summary>
public partial class MainWindow
{
    private bool isFullScreen;
    private WindowState stateBeforeFullScreen;
    private ResizeMode resizeBeforeFullScreen;

    private void ToggleFullScreen()
    {
        if (!isFullScreen)
        {
            stateBeforeFullScreen = WindowState;
            resizeBeforeFullScreen = ResizeMode;
            isFullScreen = true;
            // 最大化したままだとタスクバーの分が残るので、いったん戻してから枠なしで最大化する
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
        }
        else
        {
            isFullScreen = false;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = resizeBeforeFullScreen;
            WindowState = stateBeforeFullScreen;
        }
        ApplyFullScreenLook();
        RowsView.Focus();
    }

    /// <summary>全画面で拡大中のときだけ、写真・動画のほかを隠す（表示の切り替えの設定は変えないよう、大きさを 0 にする）</summary>
    private void ApplyFullScreenLook()
    {
        var only = isFullScreen && model.IsZoomed;
        var max = only ? 0 : double.PositiveInfinity;
        foreach (var bar in new FrameworkElement[] { TopBar, StatusBar, UpdateBar, VideoBar }) bar.MaxHeight = max;
        TopBar.Visibility = only ? Visibility.Collapsed : Visibility.Visible;
        InfoPanel.MaxWidth = max;
        Sidebar.MaxWidth = max;
        ZoomPanel.Background = only ? Brushes.Black : Brushes.Transparent;
        SetActiveLook(IsActive);
    }
}
