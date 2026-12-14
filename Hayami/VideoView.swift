//
//  VideoView.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AVKit
import SwiftUI

/// 動画を大きく見る。見るだけで、ファイルは変えない
struct VideoView: View {
    let url: URL
    @Environment(FolderModel.self) private var model
    @State private var playable: URL?
    @State private var failed = false

    var body: some View {
        ZStack {
            Color.black
            if let playable {
                PlayerPane(url: playable, source: url) { player, resumed in
                    model.videoPlayer = player
                    if let resumed { Task { model.videoResumed(at: resumed) } }
                }
            } else if failed {
                if FFmpegFallback.isAvailable {
                    ContentUnavailableView("動画を開けません", systemImage: "exclamationmark.triangle")
                } else {
                    ContentUnavailableView {
                        Label("ffmpeg を入れると、ここで再生できます", systemImage: "film")
                    } description: {
                        Text("Homebrew を使っている場合は brew install ffmpeg")
                    } actions: {
                        Button("既定のアプリで開く（O）") { NSWorkspace.shared.open(url) }
                    }
                }
            } else {
                ProgressView("準備しています…").controlSize(.large)
            }
        }
        .environment(\.colorScheme, .dark)
        .task {
            // VOB は撮影の区切りごとに時刻が戻り、そのままだと冒頭しか再生されないので、必ず詰め替える
            if url.pathExtension.lowercased() != "vob", await FFmpegFallback.readable(url) {
                playable = url
            } else if let copy = await FFmpegFallback.repackage(url) {
                playable = copy
            } else if !Task.isCancelled {
                failed = true
            }
        }
        // 詰め替えたコピーは大きいので、閉じたら消す
        .onDisappear {
            if let playable, playable != url { try? FileManager.default.removeItem(at: playable) }
        }
    }
}

/// 音量とオン／オフは、次の動画や次の起動でも覚えておく
enum VideoSound {
    static func apply(to player: AVPlayer) {
        player.volume = UserDefaults.standard.object(forKey: "videoVolume") as? Float ?? 1
        player.isMuted = UserDefaults.standard.bool(forKey: "videoMuted")
    }

    static func save(_ player: AVPlayer) {
        UserDefaults.standard.set(player.volume, forKey: "videoVolume")
        UserDefaults.standard.set(player.isMuted, forKey: "videoMuted")
    }
}

/// 長い動画は、途中でやめた位置を覚えて続きから再生する。覚えるのは Hayami の設定の中だけ（動画は変えない）
enum VideoResume {
    private static let key = "videoPositions"
    private static let limit = 200            // 新しい順。古いものから忘れる
    private static let minimumLength = 60.0   // これより短い動画は覚えない

    private static var list: [[String: Any]] {
        UserDefaults.standard.array(forKey: key) as? [[String: Any]] ?? []
    }

    static func position(of url: URL) -> Double? {
        list.first { $0["path"] as? String == url.path }?["seconds"] as? Double
    }

    static func save(_ url: URL, seconds: Double, length: Double) {
        // 長さがまだ分からないときは、前に覚えた位置を消さない
        guard length.isFinite, length > 0, seconds.isFinite else { return }
        var new = list.filter { $0["path"] as? String != url.path }
        // 始めの 5 秒と、最後の 10 秒は「続き」にしない（次は最初から）
        if length >= minimumLength, seconds > 5, seconds < length - 10 {
            new.insert(["path": url.path, "seconds": seconds], at: 0)
        }
        UserDefaults.standard.set(Array(new.prefix(limit)), forKey: key)
    }

    static func save(_ player: AVPlayer, for url: URL) {
        guard let item = player.currentItem, item.status == .readyToPlay else { return }
        save(url, seconds: player.currentTime().seconds, length: item.duration.seconds)
    }
}

private struct PlayerPane: NSViewRepresentable {
    let url: URL
    /// 元の動画（詰め替えて再生しているときも、位置は元の名前で覚える）
    let source: URL
    let onPlayer: (AVPlayer, Double?) -> Void

    final class Coordinator {
        var source: URL?
        var observer: Any?
    }

    func makeCoordinator() -> Coordinator { Coordinator() }

    /// キーは一覧と同じく Hayami が受けるので、フォーカスは取らない
    final class PlayerView: AVPlayerView {
        override var acceptsFirstResponder: Bool { false }
    }

    func makeNSView(context: Context) -> PlayerView {
        let view = PlayerView()
        view.controlsStyle = .inline
        view.player = AVPlayer(url: url)
        guard let player = view.player else { return view }
        VideoSound.apply(to: player)
        let resume = VideoResume.position(of: source)
        if let resume { player.seek(to: CMTime(seconds: resume, preferredTimescale: 600)) }
        player.play()
        // 閉じずに Hayami を終了しても残るように、ときどき覚える
        context.coordinator.source = source
        context.coordinator.observer = player.addPeriodicTimeObserver(
            forInterval: CMTime(seconds: 3, preferredTimescale: 1), queue: .main
        ) { [weak player, source] _ in
            MainActor.assumeIsolated {
                if let player, player.rate != 0 { VideoResume.save(player, for: source) }
            }
        }
        onPlayer(player, resume)
        return view
    }

    func updateNSView(_ view: PlayerView, context: Context) {}

    static func dismantleNSView(_ view: PlayerView, coordinator: Coordinator) {
        // 再生の画面のつまみで変えた音量も覚える
        if let player = view.player {
            VideoSound.save(player)
            if let source = coordinator.source { VideoResume.save(player, for: source) }
            if let observer = coordinator.observer { player.removeTimeObserver(observer) }
        }
        view.player?.pause()
        view.player = nil
    }
}
