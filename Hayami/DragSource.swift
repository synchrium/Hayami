//
//  DragSource.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit

/// 何枚かをまとめてほかのアプリへドラッグする（SwiftUI の onDrag は 1 つしか渡せないので AppKit で）
final class DragSource: NSObject, NSDraggingSource {
    static let shared = DragSource()
    private var isDragging = false
    /// ⌘ を押しながらドラッグを始めたか
    private var moveMode = false

    /// ドラッグに載せた写し → 元の場所（Hayami の中で移すときは元のファイルを）
    private var copies: [String: URL] = [:]

    func originals(_ urls: [URL]) -> [URL] { urls.map { copies[$0.standardizedFileURL.path] ?? $0 } }

    /// ほかのアプリへはふだん「コピー」（Finder の同じディスクでも移動にしない。元の画像を残すため）。
    /// ⌘ を押しながらドラッグを始めたときだけ「移動」（Finder の ⌘ ドラッグと同じ）。
    /// macOS はこれを窓を出たときに 1 回だけ聞くので、ドラッグの途中で ⌘ を押しても切り替わらない
    func draggingSession(_ session: NSDraggingSession,
                         sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        // Hayami の中（フォルダのタイルへ）は移動
        guard context == .outsideApplication else { return .move }
        // 写しを載せているときは、移動にしない（写しだけが移ってしまう）
        return moveMode || (copies.isEmpty && NSEvent.modifierFlags.contains(.command)) ? [.move, .generic] : .copy
    }

    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint,
                         operation: NSDragOperation) {
        isDragging = false
    }

    /// いまのマウスの位置からドラッグを始める。images は見た目に使う縮小画像（なければファイルのアイコン）
    func begin(urls: [URL], images: [NSImage?]) {
        guard !isDragging, !urls.isEmpty,
              let event = NSApp.currentEvent,
              let view = event.window?.contentView
        else { return }
        isDragging = true
        moveMode = NSEvent.modifierFlags.contains(.command)

        let point = view.convert(event.locationInWindow, from: nil)
        // ほかのアプリへコピーするときは、書き込みの中身（元の画像など）を外した写しを渡す
        copies = [:]
        var outside = urls
        if !moveMode {
            for (i, url) in urls.enumerated() {
                guard let shared = HayamiPNG.forSharing(url) else { isDragging = false; return }
                if shared != url {
                    outside[i] = shared
                    copies[shared.standardizedFileURL.path] = url
                }
            }
        }
        let items = urls.enumerated().map { index, url -> NSDraggingItem in
            let item = NSDraggingItem(pasteboardWriter: outside[index] as NSURL)
            let image = images[index] ?? NSWorkspace.shared.icon(forFile: url.path)
            let size = Self.fitted(image.size, within: 120)
            // 重ねて見せる（たくさんあっても 5 枚ぶんまでずらす）
            let shift = CGFloat(min(index, 5)) * 6
            item.setDraggingFrame(
                NSRect(x: point.x - size.width / 2 + shift, y: point.y - size.height / 2 - shift,
                       width: size.width, height: size.height),
                contents: image)
            return item
        }
        let session = view.beginDraggingSession(with: items, event: event, source: self)
        session.draggingFormation = .pile
        session.animatesToStartingPositionsOnCancelOrFail = true
    }

    private static func fitted(_ size: NSSize, within side: CGFloat) -> NSSize {
        guard size.width > 0, size.height > 0 else { return NSSize(width: side, height: side) }
        let scale = min(side / size.width, side / size.height)
        return NSSize(width: size.width * scale, height: size.height * scale)
    }
}
