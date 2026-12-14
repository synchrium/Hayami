//
//  VideoThumbs.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import AVFoundation
import CryptoKit

/// 同時に動かす数を絞る。待っている中では、あとから来たもの（いま画面に出たもの）が先
private actor Gate {
    private var free = 2
    private var waiting: [CheckedContinuation<Void, Never>] = []

    func enter() async {
        if free > 0 { free -= 1; return }
        await withCheckedContinuation { waiting.append($0) }
    }

    func leave() {
        if let next = waiting.popLast() { next.resume() } else { free += 1 }
    }
}

/// 動画の 1 コマと長さ。一度作ったら Mac のキャッシュに保存する（動画の側には何も書かない）
final class VideoThumbs {
    static let shared = VideoThumbs()
    private let gate = Gate()
    private let folder: URL = {
        let url = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent(Bundle.main.bundleIdentifier ?? "Hayami")
            .appendingPathComponent("VideoThumbs", isDirectory: true)
        try? FileManager.default.createDirectory(at: url, withIntermediateDirectories: true)
        return url
    }()

    /// 場所と更新時刻が同じなら、同じ動画とみなす
    private func file(_ url: URL, _ modified: Date, _ ext: String) -> URL {
        let key = "\(url.path)|\(modified.timeIntervalSince1970)"
        let hash = SHA256.hash(data: Data(key.utf8)).map { String(format: "%02x", $0) }.joined()
        return folder.appendingPathComponent("\(hash).\(ext)")
    }

    func duration(_ url: URL, modified: Date) -> Double? {
        (try? String(contentsOf: file(url, modified, "txt"), encoding: .utf8)).flatMap(Double.init)
    }

    func load(_ url: URL, modified: Date) async -> NSImage? {
        let jpg = file(url, modified, "jpg")
        if let saved = NSImage(contentsOf: jpg) { return saved }
        await gate.enter()
        // 順番が来る前に画面から外れたものは作らない
        let data = Task.isCancelled ? nil : await make(url, modified: modified)
        await gate.leave()
        guard let data else { return nil }
        try? data.write(to: jpg, options: .atomic)
        return NSImage(data: data)
    }

    private func make(_ url: URL, modified: Date) async -> Data? {
        let asset = AVURLAsset(url: url)
        var seconds = (try? await asset.load(.duration))?.seconds
        var data: Data?
        if seconds != nil {
            let generator = AVAssetImageGenerator(asset: asset)
            generator.appliesPreferredTrackTransform = true
            generator.maximumSize = CGSize(width: 640, height: 640)
            generator.requestedTimeToleranceBefore = .positiveInfinity
            generator.requestedTimeToleranceAfter = .positiveInfinity
            for second in [1.0, 0.0] {
                if let result = try? await generator.image(at: CMTime(seconds: second, preferredTimescale: 600)) {
                    data = NSBitmapImageRep(cgImage: result.image)
                        .representation(using: .jpeg, properties: [.compressionFactor: 0.8])
                    break
                }
            }
        } else {
            seconds = await FFmpegFallback.duration(url)
        }
        if data == nil { data = await FFmpegFallback.frame(url) }
        // VOB の長さは全部読まないと分からないので、出さない
        if let seconds, seconds.isFinite, url.pathExtension.lowercased() != "vob" {
            try? String(seconds).write(to: file(url, modified, "txt"), atomically: true, encoding: .utf8)
        }
        return data
    }
}
