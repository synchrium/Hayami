//
//  ThumbnailView.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import QuickLookThumbnailing
import SwiftUI

/// 縮小画像を作って覚えておく（Finder と同じ QuickLook の仕組み）
final class ThumbnailCache {
    static let shared = ThumbnailCache()
    private let cache = NSCache<NSString, NSImage>()
    /// ファイルごとに最後に作った縮小画像（ドラッグの見た目に使う）
    private let latest = NSCache<NSURL, NSImage>()

    func latestThumbnail(for url: URL) -> NSImage? { latest.object(forKey: url as NSURL) }

    func thumbnail(for item: ImageItem, side: CGFloat) async -> NSImage? {
        // フォルダは Finder と同じアイコン
        if item.isFolder {
            let icon = NSWorkspace.shared.icon(forFile: item.url.path)
            icon.size = NSSize(width: side, height: side)
            return icon
        }
        // 同じ名前で上書きされたときに古い縮小画像を出さないよう、更新時刻も鍵に入れる
        let key = "\(item.url.path)|\(item.modified.timeIntervalSince1970)|\(Int(side))" as NSString
        if let cached = cache.object(forKey: key) { return cached }
        // 動画は QuickLook が出せない形式があり、NAS では重いので、別の仕組み（保存して使い回す）
        if item.isVideo {
            guard let image = await VideoThumbs.shared.load(item.url, modified: item.modified) else {
                // 作れないものは、くるくるを続けずに印を出す（画面から外れただけなら何もしない）
                return Task.isCancelled ? nil : NSImage(systemSymbolName: "film", accessibilityDescription: nil)
            }
            cache.setObject(image, forKey: key)
            latest.setObject(image, forKey: item.url as NSURL)
            return image
        }
        let scale = NSScreen.main?.backingScaleFactor ?? 2
        let request = QLThumbnailGenerator.Request(
            fileAt: item.url, size: CGSize(width: side, height: side),
            scale: scale, representationTypes: .thumbnail)
        // 撮った直後は書き込みが終わっていないことがあるので、何回かやり直す
        for attempt in 0..<4 {
            if let rep = try? await QLThumbnailGenerator.shared.generateBestRepresentation(for: request) {
                let image = rep.nsImage
                cache.setObject(image, forKey: key)
                latest.setObject(image, forKey: item.url as NSURL)
                return image
            }
            if Task.isCancelled || attempt == 3 { break }
            try? await Task.sleep(for: .milliseconds(500))
        }
        return nil
    }

}

/// タイル 1 枚
struct TileView: View {
    let item: ImageItem
    let side: CGFloat
    let isSelected: Bool
    /// 何枚か選んでいるときの「いま見ている 1 枚」（枠を太く）
    var isCurrent = false
    /// 名前の下に出すタグ（フォルダにタグがなければ nil で、行も出さない）
    var tagLine: String?
    @State private var image: NSImage?
    /// 書き込みを直せる画像（名前ではなく中身で見分ける）
    @State private var hasMarks = false
    /// 動画の長さ（0:10）
    @State private var duration = ""
    /// 窓が後ろにあるときは選択を灰色に（Finder と同じ。キーが Hayami に届くかの目印）
    @Environment(\.controlActiveState) private var activeState
    private var tint: Color { activeState == .inactive ? .gray : .accentColor }

    /// スライダーを動かすたびに作り直さないよう、縮小画像は 160 刻みの大きさで作る
    private var thumbSide: CGFloat { (side / 160).rounded(.up) * 160 }

    var body: some View {
        VStack(spacing: 6) {
            ZStack {
                if let image {
                    Image(nsImage: image)
                        .resizable()
                        .scaledToFit()
                } else {
                    ProgressView().controlSize(.small)
                }
            }
            .frame(width: side, height: side)
            .overlay(alignment: .bottomLeading) {
                if item.isVideo {
                    Label(duration, systemImage: "play.fill")
                        .font(.system(size: 11, weight: .bold))
                        .monospacedDigit()
                        .foregroundStyle(.white)
                        .padding(.horizontal, 7).padding(.vertical, 3)
                        .background(Color.black.opacity(0.75), in: Capsule())
                }
            }
            // 書き込みを直せる画像のしるし。選択の枠と重ならないように、画像の場所の右下の内側に
            .overlay(alignment: .bottomTrailing) {
                if hasMarks {
                    Image(systemName: "pencil")
                        .font(.system(size: 12, weight: .bold))
                        .foregroundStyle(.white)
                        .frame(width: 22, height: 22)
                        .background(Color.black.opacity(0.85), in: Circle())
                        .overlay(Circle().strokeBorder(.white, lineWidth: 1.5))
                        .help("書き込みあり（大きく表示して E で直せます）")
                }
            }

            // フォルダは Finder と同じ表示名（Downloads → ダウンロード、.localized を外す）
            Text(item.isFolder ? FileManager.default.displayName(atPath: item.url.path) : item.url.lastPathComponent)
                .uiFont(.caption)
                .lineLimit(1)
                .truncationMode(.middle)
                .frame(width: side)
            if let tagLine {
                Text(tagLine.isEmpty ? " " : tagLine)
                    .uiFont(.caption2)
                    .foregroundStyle(.secondary)
                    .lineLimit(1)
                    .frame(width: side)
                    .padding(.top, -4)
            }
        }
        .padding(8)
        .background(
            RoundedRectangle(cornerRadius: 10)
                .fill(isSelected ? tint.opacity(0.25) : Color.clear))
        .overlay(
            RoundedRectangle(cornerRadius: 10)
                .strokeBorder(isSelected ? tint : Color.clear, lineWidth: isCurrent ? 4 : 2))
        .contentShape(Rectangle())
        .task(id: item) {
            let url = item.url, isFolder = item.isFolder
            hasMarks = await Task.detached(priority: .utility) { !isFolder && HayamiPNG.hasData(url) }.value
        }
        .task(id: ThumbKey(item: item, side: thumbSide)) {
            if let better = await ThumbnailCache.shared.thumbnail(for: item, side: thumbSide) {
                image = better
            }
            if item.isVideo, let seconds = VideoThumbs.shared.duration(item.url, modified: item.modified) {
                let s = Int(seconds.rounded())
                duration = String(format: "%d:%02d", s / 60, s % 60)
            }
        }
    }
}

private struct ThumbKey: Hashable {
    let item: ImageItem
    let side: CGFloat
}
