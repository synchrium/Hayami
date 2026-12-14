//
//  MainWindow.Resume.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using LibVLCSharp.Shared;

namespace Hayami;

/// <summary>
/// 長い動画は、途中でやめた位置を覚えて続きから再生する。覚えるのは Hayami の設定の中だけ（動画は変えない）
/// </summary>
public partial class MainWindow
{
    private const int PositionLimit = 200;        // 新しい順。古いものから忘れる
    private const double MinimumLength = 60;      // これより短い動画は覚えない

    /// <summary>再生が始まったら移る位置（始まる前は動かせない）</summary>
    private double? pendingResume;
    private DateTime resumeNoticeUntil;

    private void PrepareResume(string path)
    {
        pendingResume = model.Settings.VideoPositions
            .FirstOrDefault(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase))?.Seconds;
        ResumeText.Visibility = Visibility.Collapsed;
    }

    private void ApplyResume()
    {
        if (ResumeText.Visibility == Visibility.Visible && DateTime.Now > resumeNoticeUntil)
            ResumeText.Visibility = Visibility.Collapsed;
        if (pendingResume is not { } seconds || player == null) return;
        if (player.State != VLCState.Playing || player.Length <= 0) return;
        pendingResume = null;
        player.Time = (long)(seconds * 1000);
        ResumeText.Text = L.F("続きから {0}（0 で最初から）", VideoInfo.Format(TimeSpan.FromSeconds(seconds)));
        ResumeText.Visibility = Visibility.Visible;
        resumeNoticeUntil = DateTime.Now.AddSeconds(4);
    }

    /// <summary>手放す前に呼ぶ</summary>
    private void SavePosition()
    {
        // 続きの位置へ移る前や、開けなかったときは、前に覚えた位置をそのままにする
        if (player == null || videoPath is not { } path || pendingResume != null) return;
        var length = player.Length / 1000.0;
        if (length <= 0 || player.State == VLCState.Error) return;
        var seconds = player.State == VLCState.Ended ? length : player.Time / 1000.0;
        var list = model.Settings.VideoPositions;
        list.RemoveAll(p => p.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        // 始めの 5 秒と、最後の 10 秒は「続き」にしない（次は最初から）
        if (length >= MinimumLength && seconds > 5 && seconds < length - 10) list.Insert(0, new VideoPosition(path, seconds));
        if (list.Count > PositionLimit) list.RemoveRange(PositionLimit, list.Count - PositionLimit);
        model.Settings.Save();
    }

    private void RestartVideo()
    {
        if (player == null) return;
        pendingResume = null;
        ResumeText.Visibility = Visibility.Collapsed;
        RestartIfEnded();
        player.Time = 0;
        player.SetPause(false);
        SetPlaying(true);
        UpdateVideoTime();
    }
}
