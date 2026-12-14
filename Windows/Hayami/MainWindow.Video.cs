//
//  MainWindow.Video.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Threading;
using LibVLCSharp.Shared;

namespace Hayami;

/// <summary>拡大表示での動画の再生（入っている VLC の部品を使う）</summary>
public partial class MainWindow
{
    private string? videoPath;
    private MediaPlayer? player;
    private Media? media;
    /// <summary>タイマーがつまみを動かしている（人が動かしたのと分ける）</summary>
    private bool updatingSeekBar;
    private DispatcherTimer? videoTimer;

    private void ShowAll_Click(object sender, RoutedEventArgs e) => model.MediaFilter = MediaFilter.All;
    private void ShowPhotos_Click(object sender, RoutedEventArgs e) => model.MediaFilter = MediaFilter.Photos;
    private void ShowVideos_Click(object sender, RoutedEventArgs e) => model.MediaFilter = MediaFilter.Videos;

    private void StartVideo(string path)
    {
        if (videoPath == path) return;
        StopVideo();
        videoPath = path;
        PrepareResume(path);
        VideoPanel.Visibility = Visibility.Visible;
        ZoomScroll.Visibility = Visibility.Collapsed;

        var state = Vlc.Prepare();
        if (state != VlcState.Ready)
        {
            ShowVideoMessage(state switch
            {
                VlcState.NotInstalled => L.F("{0}版の VLC を入れると、ここで再生できます（videolan.org）", Vlc.ArchitectureName),
                VlcState.WrongArchitecture => L.F("入っている VLC の種類が合いません（{0} 版の VLC を入れてください）", Vlc.ArchitectureName),
                _ => L.T("この動画はここでは再生できません"),
            }, Vlc.Error);
            return;
        }

        VideoMessage.Visibility = Visibility.Collapsed;
        VideoSurface.Visibility = Visibility.Visible;
        VideoBar.Visibility = Visibility.Visible;
        VideoTime.Text = L.T("読み込み中…");
        try
        {
            VideoPanel.UpdateLayout(); // 子の窓ができてから渡す
            player = new MediaPlayer(Vlc.Library!)
            {
                Hwnd = VideoSurface.Window,
                EnableKeyInput = false, // キーとマウスは Hayami が受ける
                EnableMouseInput = false,
            };
            media = new Media(Vlc.Library!, path, FromType.FromPath);
            ApplySound();
            player.Play(media);
            SetPlaying(true);
        }
        catch (Exception error)
        {
            ShowVideoMessage(L.T("この動画はここでは再生できません"), $"{error.GetType().Name}: {error.Message}");
            return;
        }
        videoTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background,
                                           (_, _) => UpdateVideoTime(), Dispatcher);
        videoTimer.Start();
    }

    /// <summary>再生をやめて、ファイルを手放す</summary>
    private void StopVideo()
    {
        ReleasePlayer();
        videoPath = null;
        VideoPanel.Visibility = Visibility.Collapsed;
        ZoomScroll.Visibility = Visibility.Visible;
    }

    private void ReleasePlayer()
    {
        videoTimer?.Stop();
        SavePosition();
        pendingResume = null;
        if (player != null)
        {
            player.Stop();
            player.Dispose();
            player = null;
        }
        media?.Dispose();
        media = null;
    }

    private void ShowVideoMessage(string message, string detail)
    {
        ReleasePlayer();
        VideoSurface.Visibility = Visibility.Collapsed; // 子の窓があると、下の文字が隠れる
        VideoBar.Visibility = Visibility.Collapsed;
        VideoMessageText.Text = message;
        VideoError.Text = detail;
        VideoMessage.Visibility = Visibility.Visible;
    }

    /// <summary>消す・移す・名前を変えるのために手放したあと、同じ動画がまだ出ていれば、もう一度開く</summary>
    private void ResumeVideo()
    {
        if (model.IsZoomed && model.Selected is { IsVideo: true } && videoPath == null) LoadZoomImage();
    }

    private void SetPlaying(bool playing) =>
        PlayIcon.Text = playing ? "\uE769" : "\uE768"; // 一時停止 / 再生

    /// <summary>最後まで行ったあとは、止めてからでないと動かせない</summary>
    private void RestartIfEnded()
    {
        if (player == null || media == null || player.State != VLCState.Ended) return;
        player.Stop();
        player.Play(media);
    }

    private void TogglePlay()
    {
        if (player == null) return;
        if (player.State == VLCState.Ended)
        {
            RestartIfEnded();
            SetPlaying(true);
        }
        else
        {
            var playing = player.IsPlaying;
            player.SetPause(playing);
            SetPlaying(!playing);
        }
    }

    private void SeekVideo(double seconds)
    {
        if (player == null) return;
        var next = Math.Max(0, player.Time + (long)(seconds * 1000));
        if (player.Length > 0) next = Math.Min(next, player.Length);
        pendingResume = null; // 自分で動かしたら、続きへは移らない
        RestartIfEnded();
        player.Time = next;
        UpdateVideoTime();
    }

    /// <summary>VLC の知らせは別のスレッドから来るので使わず、ときどき見に行く</summary>
    private void UpdateVideoTime()
    {
        if (player == null) return;
        ApplyResume();
        // 音の出口ができる前に決めた音量は効かないことがあるので、違っていたら合わせ直す
        if (player.Volume >= 0 && (player.Volume != model.Settings.VideoVolume || player.Mute != model.Settings.VideoMuted))
            ApplySound();
        if (player.State == VLCState.Error)
        {
            ShowVideoMessage(L.T("この動画はここでは再生できません"), "");
            return;
        }
        var length = player.Length;
        if (length <= 0) return;
        var ended = player.State == VLCState.Ended;
        var time = ended ? length : Math.Clamp(player.Time, 0, length);
        updatingSeekBar = true;
        SeekBar.Maximum = length / 1000.0;
        SeekBar.Value = time / 1000.0;
        updatingSeekBar = false;
        VideoTime.Text = $"{VideoInfo.Format(TimeSpan.FromMilliseconds(time))} / {VideoInfo.Format(TimeSpan.FromMilliseconds(length))}";
        if (ended) SetPlaying(false);
    }

    private void SeekBar_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (updatingSeekBar || player == null) return;
        pendingResume = null;
        RestartIfEnded();
        player.Time = (long)(e.NewValue * 1000);
    }

    private void Play_Click(object sender, RoutedEventArgs e) => TogglePlay();

    private void ApplySound()
    {
        var volume = Math.Clamp(model.Settings.VideoVolume, 0, 100);
        var muted = model.Settings.VideoMuted;
        if (player != null)
        {
            player.Volume = volume;
            player.Mute = muted;
        }
        MuteIcon.Text = muted || volume == 0 ? "\uE74F" : "\uE767"; // 消音 / 音量
        VolumeText.Text = muted ? L.T("オフ") : $"{volume}%";
    }

    /// <summary>10% ずつ。音を消しているときに上下を押すと、音を戻す</summary>
    private void ChangeVolume(int step)
    {
        model.Settings.VideoVolume = Math.Clamp((int)Math.Round(model.Settings.VideoVolume / 10.0) * 10 + step, 0, 100);
        model.Settings.VideoMuted = false;
        model.Settings.Save();
        ApplySound();
    }

    private void ToggleMute()
    {
        model.Settings.VideoMuted = !model.Settings.VideoMuted;
        model.Settings.Save();
        ApplySound();
    }

    private void Mute_Click(object sender, RoutedEventArgs e) => ToggleMute();
}
