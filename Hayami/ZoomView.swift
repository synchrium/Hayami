//
//  ZoomView.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// 拡大の倍率。nil なら窓に合わせる（TUI 版の f）、1 なら等倍（TUI 版の 0）
@Observable
final class ZoomState {
    var scale: CGFloat?
    /// 見るだけの回転（0〜3 × 90°）。ファイルは変えない
    var rotation = 0

    func rotate(clockwise: Bool) { rotation = (rotation + (clockwise ? 1 : 3)) % 4 }
    /// 画像を変えたら、倍率も向きも元に戻す
    func reset() {
        scale = nil
        rotation = 0
    }

    func zoomIn(fit: CGFloat) { scale = min((scale ?? fit) * 1.25, 8) }
    func zoomOut(fit: CGFloat) { scale = max((scale ?? fit) / 1.25, 0.05) }
    func actualSize() { scale = 1 }
    func fitToWindow() { scale = nil }
}

/// 1 枚を大きく見る（TUI 版の Enter）
struct ZoomView: View {
    let item: ImageItem
    let zoom: ZoomState
    /// 窓に合わせたときの倍率を、＋ − の基準にするため親に知らせる
    var onFitScaleChange: (CGFloat) -> Void = { _ in }

    @State private var image: NSImage?
    @State private var failed = false
    /// 窓が前にあるか（前にあるときだけ縁を出す。キーが Hayami に届く目印）
    @Environment(\.controlActiveState) private var activeState

    var body: some View {
        GeometryReader { geo in
            ZStack {
                Color(nsColor: .windowBackgroundColor)
                if let image {
                    let size = pointSize(of: image)
                    // 横に回しているときは、縦と横を入れ替えて窓に合わせる（縁の 2 × 2 の分を引く）
                    let sideways = zoom.rotation % 2 != 0
                    let shown = sideways ? CGSize(width: size.height, height: size.width) : size
                    let fit = min((geo.size.width - 4) / shown.width, (geo.size.height - 4) / shown.height, 1)
                    let scale = zoom.scale ?? fit
                    ScrollView([.horizontal, .vertical]) {
                        Image(nsImage: image)
                            .resizable()
                            .interpolation(.high)
                            .frame(width: size.width * scale, height: size.height * scale)
                            .rotationEffect(.degrees(Double(zoom.rotation) * 90))
                            .frame(width: shown.width * scale, height: shown.height * scale)
                            .padding(2)
                            .border(isFront ? Color.accentColor : .clear, width: 2)
                            .frame(minWidth: geo.size.width, minHeight: geo.size.height)
                    }
                    .scrollIndicators(zoom.scale == nil ? .hidden : .automatic)
                    .onAppear { onFitScaleChange(fit) }
                    .onChange(of: fit) { _, new in onFitScaleChange(new) }
                } else if failed {
                    ContentUnavailableView("画像を開けません", systemImage: "exclamationmark.triangle")
                } else {
                    ProgressView()
                }
            }
        }
        .task(id: item) {
            failed = false
            let url = item.url
            // 大きな画像でも画面が固まらないよう、読み込みは裏で
            let cg = await Task.detached(priority: .userInitiated) { ImageLoader.orientedImage(at: url) }.value
            if let cg {
                image = NSImage(cgImage: cg, size: NSSize(width: cg.width, height: cg.height))
            } else {
                image = nil
                failed = true
            }
        }
    }

    private var isFront: Bool { activeState != .inactive }

    /// 等倍＝画素を Retina の倍率で割った大きさ（スクショが撮ったときと同じ大きさに見える）
    private func pointSize(of image: NSImage) -> CGSize {
        let backing = NSScreen.main?.backingScaleFactor ?? 2
        return CGSize(width: max(image.size.width / backing, 1), height: max(image.size.height / backing, 1))
    }
}
