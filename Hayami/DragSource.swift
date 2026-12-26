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
    /// Hayami の中から始めたドラッグの最中か
    private(set) var isDragging = false
    /// いまドラッグしている元のファイル
    private(set) var urls: [URL] = []
    /// ドラッグ中、一覧の上下の端に寄せたら自動でスクロールする
    private var autoScroller: DragAutoScroller?
    /// ⌘ を押しながらドラッグを始めたか
    private var moveMode = false

    /// ドラッグに載せた写し → 元の場所（Hayami の中で移すときは元のファイルを）
    private var copies: [String: URL] = [:]

    /// ほかのアプリへはふだん「コピー」（Finder の同じディスクでも移動にしない。元の画像を残すため）。
    /// ⌘ を押しながらドラッグを始めたときだけ「移動」（Finder の ⌘ ドラッグと同じ）。
    /// macOS はこれを窓を出たときに 1 回だけ聞くので、ドラッグの途中で ⌘ を押しても切り替わらない
    func draggingSession(_ session: NSDraggingSession,
                         sourceOperationMaskFor context: NSDraggingContext) -> NSDragOperation {
        // Hayami の中（フォルダのタイル・左のお気に入りへ）は移動、⌥ でコピー
        guard context == .outsideApplication else { return [.move, .copy] }
        // 写しを載せているときは、移動にしない（写しだけが移ってしまう）
        return moveMode || (copies.isEmpty && NSEvent.modifierFlags.contains(.command)) ? [.move, .generic] : .copy
    }

    func draggingSession(_ session: NSDraggingSession, endedAt screenPoint: NSPoint,
                         operation: NSDragOperation) {
        isDragging = false
        autoScroller?.stop()
        autoScroller = nil
    }

    /// いまのマウスの位置からドラッグを始める。images は見た目に使う縮小画像（なければファイルのアイコン）
    func begin(urls: [URL], images: [NSImage?]) {
        guard !isDragging, !urls.isEmpty,
              let event = NSApp.currentEvent,
              let view = event.window?.contentView
        else { return }
        isDragging = true
        self.urls = urls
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
        autoScroller = DragAutoScroller(in: view, at: event.locationInWindow)
        autoScroller?.start()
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

/// ドラッグの間、マウスが一覧の上下の端にあるあいだスクロールする（Finder と同じ動き）。
/// マウスを止めていても送り続けたいので、タイマーで見る
final class DragAutoScroller {
    /// 端から何ポイントで送り始めるか
    private static let zone: CGFloat = 60
    /// 一覧の外へ少しはみ出しても（ツールバーやステータスバーの上でも）送る
    private static let overshoot: CGFloat = 80
    /// 1 回（1/60 秒）で送る最大の量
    private static let maxStep: CGFloat = 20

    let scrollView: NSScrollView
    private var timer: Timer?

    /// ドラッグを始めた場所（ウインドウの座標）の一覧。なければ nil
    init?(in root: NSView, at point: NSPoint) {
        guard let found = Self.scrollView(in: root, at: point) else { return nil }
        scrollView = found
    }

    private static func scrollView(in view: NSView, at point: NSPoint) -> NSScrollView? {
        for child in view.subviews.reversed() where !child.isHidden {
            if let found = scrollView(in: child, at: point) { return found }
        }
        guard let scroll = view as? NSScrollView, scroll.documentView != nil,
              scroll.convert(scroll.bounds, to: nil).contains(point) else { return nil }
        return scroll
    }

    func start() {
        let timer = Timer(timeInterval: 1.0 / 60, repeats: true) { [weak self] _ in
            MainActor.assumeIsolated {
                guard let self, let window = self.scrollView.window else { return }
                self.step(mouse: window.convertPoint(fromScreen: NSEvent.mouseLocation))
            }
        }
        // ドラッグ中のランループでも動くように
        RunLoop.main.add(timer, forMode: .common)
        self.timer = timer
    }

    func stop() {
        timer?.invalidate()
        timer = nil
    }

    /// mouse はウインドウの座標（下が 0）。端にあれば、近いほど速く送る
    func step(mouse: NSPoint) {
        let frame = scrollView.convert(scrollView.bounds, to: nil)
        guard mouse.x >= frame.minX, mouse.x <= frame.maxX else { return }
        let insets = scrollView.contentInsets
        let fromTop = frame.maxY - insets.top - mouse.y
        let fromBottom = mouse.y - (frame.minY + insets.bottom)
        let down: CGFloat
        if fromBottom < Self.zone, fromBottom > -Self.overshoot {
            down = Self.maxStep * min(1, (Self.zone - fromBottom) / Self.zone)
        } else if fromTop < Self.zone, fromTop > -Self.overshoot {
            down = -Self.maxStep * min(1, (Self.zone - fromTop) / Self.zone)
        } else {
            return
        }
        let clip = scrollView.contentView
        var bounds = clip.bounds
        bounds.origin.y += clip.isFlipped ? down : -down
        clip.scroll(to: clip.constrainBoundsRect(bounds).origin)
        scrollView.reflectScrolledClipView(clip)
    }
}
