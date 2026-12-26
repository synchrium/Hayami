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

    func rotate(clockwise: Bool) {
        rotation = (rotation + (clockwise ? 1 : 3)) % 4
        crop = Self.whole   // 向きが変わったら、枠は全体から
    }
    /// 画像を変えたら、倍率も向きも元に戻し、トリミングもやめる
    func reset() {
        scale = nil
        rotation = 0
        cropping = false
    }

    // MARK: トリミング（元のファイルは変えない。切り取った分をコピーするか、別のファイルに保存する）

    static let whole = CGRect(x: 0, y: 0, width: 1, height: 1)
    /// トリミング中か（T・右クリックの「トリミング」）
    var cropping = false
    /// 枠：見えている向きの画像に対する割合（0〜1、左上が 0）。拡大・縮小しても同じ場所を指す
    var crop = whole

    func startCrop() {
        crop = Self.whole
        cropping = true
    }
    func endCrop() { cropping = false }

    /// 窓に合わせたときの倍率（拡大・縮小の基準。ZoomView が窓の大きさから決める）
    var fit: CGFloat = 1
    /// いまの倍率
    var current: CGFloat { scale ?? fit }

    func zoomIn() { setScale(current * 1.25) }
    func zoomOut() { setScale(current / 1.25) }
    /// 倍率を決める（5%〜800%）。ピンチ・⌘＋ホイールからも
    func setScale(_ s: CGFloat) { scale = min(max(s, 0.05), 8) }
    func actualSize() { scale = 1 }
    func fitToWindow() { scale = nil }
}

/// 1 枚を大きく見る（TUI 版の Enter）
struct ZoomView: View {
    let item: ImageItem
    let zoom: ZoomState
    let model: FolderModel

    @State private var image: NSImage?
    @State private var failed = false
    /// ピンチを始めたときの倍率
    @State private var pinchBase: CGFloat?
    /// ⌘＋ホイールで拡大・縮小するための見張り
    @State private var wheelMonitor: Any?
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
                            // トリミングの枠（見えている向きの画像の上に重ねる）
                            .overlay { if zoom.cropping { CropOverlay(zoom: zoom) } }
                            .padding(2)
                            .border(isFront ? Color.accentColor : .clear, width: 2)
                            // 一覧と同じく、つかんでほかのアプリへドラッグ（ふだんはコピー、⌘ を押しながらで移動）。
                            // トリミング中は、ドラッグは枠のために使う
                            .simultaneousGesture(DragGesture(minimumDistance: 4).onChanged { _ in
                                DragSource.shared.begin(urls: [item.url], images: [image])
                            }, including: zoom.cropping ? .subviews : .all)
                            .contextMenu { menu }
                            .frame(minWidth: geo.size.width, minHeight: geo.size.height)
                    }
                    .scrollIndicators(zoom.scale == nil ? .hidden : .automatic)
                    // トラックパッドのピンチで拡大・縮小（プレビューと同じ）
                    .simultaneousGesture(
                        MagnifyGesture()
                            .onChanged { value in
                                if pinchBase == nil { pinchBase = zoom.current }
                                zoom.setScale((pinchBase ?? 1) * value.magnification)
                            }
                            .onEnded { _ in pinchBase = nil }
                    )
                    .onAppear { zoom.fit = fit }
                    .onChange(of: fit) { _, new in zoom.fit = new }
                    // トリミング中の案内（切り取る大きさとキー）
                    .overlay(alignment: .top) {
                        if zoom.cropping {
                            Text(cropHint(image))
                                .uiFont(.callout, weight: .medium)
                                .padding(.horizontal, 14).padding(.vertical, 6)
                                .background(.regularMaterial, in: Capsule())
                                .padding(.top, 12)
                                .allowsHitTesting(false)
                        }
                    }
                } else if failed {
                    ContentUnavailableView("画像を開けません", systemImage: "exclamationmark.triangle")
                } else {
                    ProgressView()
                }
            }
        }
        // ⌘ を押しながらホイール（またはトラックパッドの 2 本指）で拡大・縮小（Windows 版の Ctrl＋ホイールと同じ）
        .onAppear {
            wheelMonitor = NSEvent.addLocalMonitorForEvents(matching: .scrollWheel) { event in
                guard event.modifierFlags.contains(.command), image != nil else { return event }
                let step = event.hasPreciseScrollingDeltas ? 0.01 : 0.1
                zoom.setScale(zoom.current * exp(event.scrollingDeltaY * step))
                return nil
            }
        }
        .onDisappear {
            if let wheelMonitor { NSEvent.removeMonitor(wheelMonitor) }
            wheelMonitor = nil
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

    /// 「1280 × 720　Return：コピー…」（大きさは、見えている向きで切り取る画素）
    private func cropHint(_ image: NSImage) -> String {
        let sideways = zoom.rotation % 2 != 0
        let w = sideways ? image.size.height : image.size.width
        let h = sideways ? image.size.width : image.size.height
        let cw = Int((zoom.crop.width * w).rounded()), ch = Int((zoom.crop.height * h).rounded())
        return String(localized: "\(cw) × \(ch)　Return：コピー　⇧Return：影を付けてコピー　⌘S：保存　⇧⌘S：影を付けて保存　esc：やめる")
    }

    /// 拡大表示の右クリック：ふだんは「トリミング」とコピー、トリミング中は切り取ったものをどうするか
    @ViewBuilder private var menu: some View {
        if zoom.cropping {
            Button("切り取ってコピー") { model.copyCrop(shadow: false) }
            Button("切り取って影を付けてコピー") { model.copyCrop(shadow: true) }
            Button("切り取って保存") { model.saveCrop(shadow: false) }
            Button("切り取って影を付けて保存") { model.saveCrop(shadow: true) }
            Divider()
            Button("トリミングをやめる") { zoom.endCrop() }
        } else {
            Button("書き込み") { model.startMarkup() }
            Button("トリミング") { zoom.startCrop() }
            Divider()
            Button("画像をコピー") { model.copyImage() }
            Button("影を付けてコピー") { model.copyImageWithShadow() }
            Button("JPEG に変えてコピー") { model.makeJPEG(copy: true) }
            Button("JPEG に変えて保存") { model.makeJPEG(copy: false) }
        }
    }

    /// 等倍＝画素を Retina の倍率で割った大きさ（スクショが撮ったときと同じ大きさに見える）
    private func pointSize(of image: NSImage) -> CGSize {
        let backing = NSScreen.main?.backingScaleFactor ?? 2
        return CGSize(width: max(image.size.width / backing, 1), height: max(image.size.height / backing, 1))
    }
}
