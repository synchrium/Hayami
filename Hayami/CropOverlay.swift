//
//  CropOverlay.swift
//  Hayami
//
//  Created by synchrium on 2026/12/02
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// トリミングの枠（拡大表示の画像の上に重ねる）。Windows 版の CropOverlay.cs と同じ動き：
/// 枠の中をドラッグで動かす、取っ手（四隅・四辺）で大きさを変える、枠の外をドラッグで引き直す。
/// 範囲は ZoomState.crop に、見えている画像に対する割合（0〜1）で持つ
struct CropOverlay: View {
    let zoom: ZoomState

    private enum Grip { case move, new, left, top, right, bottom, topLeft, topRight, bottomLeft, bottomRight }

    @State private var grip: Grip?
    @State private var startRect: CGRect = .zero

    private let handle: CGFloat = 9
    private let minSize: CGFloat = 6

    var body: some View {
        GeometryReader { geo in
            let size = geo.size
            let r = rect(in: size)
            ZStack {
                // 外側を暗く
                Path { p in
                    p.addRect(CGRect(origin: .zero, size: size))
                    p.addRect(r)
                }
                .fill(Color.black.opacity(0.47), style: FillStyle(eoFill: true))
                // 3 分割の線（構図の目安）
                Path { p in
                    for i in 1...2 {
                        let x = r.minX + r.width * CGFloat(i) / 3
                        let y = r.minY + r.height * CGFloat(i) / 3
                        p.move(to: CGPoint(x: x, y: r.minY)); p.addLine(to: CGPoint(x: x, y: r.maxY))
                        p.move(to: CGPoint(x: r.minX, y: y)); p.addLine(to: CGPoint(x: r.maxX, y: y))
                    }
                }
                .stroke(Color.white.opacity(0.35), lineWidth: 1)
                // 枠（どんな画像の上でも見えるように、黒い太線の上に白い細線）
                Path { $0.addRect(r) }.stroke(Color.black.opacity(0.6), lineWidth: 3)
                Path { $0.addRect(r) }.stroke(Color.white, lineWidth: 1)
                ForEach(Array(handles(r).enumerated()), id: \.offset) { _, h in
                    Rectangle()
                        .fill(Color.white)
                        .overlay(Rectangle().stroke(Color.black.opacity(0.8), lineWidth: 1))
                        .frame(width: handle, height: handle)
                        .position(h.point)
                }
            }
            .contentShape(Rectangle())
            .gesture(
                DragGesture(minimumDistance: 0)
                    .onChanged { value in drag(value, size: size) }
                    .onEnded { _ in endDrag(size: size) }
            )
            .onContinuousHover { phase in
                switch phase {
                case .active(let p): cursor(for: hitTest(p, r)).set()
                case .ended: NSCursor.arrow.set()
                }
            }
        }
    }

    private func rect(in size: CGSize) -> CGRect {
        CGRect(x: zoom.crop.minX * size.width, y: zoom.crop.minY * size.height,
               width: zoom.crop.width * size.width, height: zoom.crop.height * size.height)
    }

    private func handles(_ r: CGRect) -> [(grip: Grip, point: CGPoint)] {
        [(.topLeft, CGPoint(x: r.minX, y: r.minY)), (.topRight, CGPoint(x: r.maxX, y: r.minY)),
         (.bottomLeft, CGPoint(x: r.minX, y: r.maxY)), (.bottomRight, CGPoint(x: r.maxX, y: r.maxY)),
         (.top, CGPoint(x: r.midX, y: r.minY)), (.bottom, CGPoint(x: r.midX, y: r.maxY)),
         (.left, CGPoint(x: r.minX, y: r.midY)), (.right, CGPoint(x: r.maxX, y: r.midY))]
    }

    private func hitTest(_ p: CGPoint, _ r: CGRect) -> Grip {
        for h in handles(r) {
            // 小さい取っ手でもつかみやすく、少し広めに
            if abs(p.x - h.point.x) <= handle / 2 + 4, abs(p.y - h.point.y) <= handle / 2 + 4 { return h.grip }
        }
        return r.contains(p) ? .move : .new
    }

    private func cursor(for g: Grip) -> NSCursor {
        switch g {
        case .left, .right: .resizeLeftRight
        case .top, .bottom: .resizeUpDown
        case .move: .openHand
        default: .crosshair
        }
    }

    private func drag(_ value: DragGesture.Value, size: CGSize) {
        guard size.width > 0, size.height > 0 else { return }
        func clamp(_ p: CGPoint) -> CGPoint { CGPoint(x: min(max(p.x, 0), size.width), y: min(max(p.y, 0), size.height)) }
        let start = clamp(value.startLocation)
        let now = clamp(value.location)
        if grip == nil {
            startRect = rect(in: size)
            grip = hitTest(start, startRect)
        }
        let dx = now.x - start.x, dy = now.y - start.y
        var next: CGRect
        switch grip! {
        case .new:
            next = CGRect(x: min(start.x, now.x), y: min(start.y, now.y), width: abs(now.x - start.x), height: abs(now.y - start.y))
        case .move:
            let x = min(max(startRect.minX + dx, 0), size.width - startRect.width)
            let y = min(max(startRect.minY + dy, 0), size.height - startRect.height)
            next = CGRect(x: x, y: y, width: startRect.width, height: startRect.height)
        default:
            var l = startRect.minX, t = startRect.minY, r = startRect.maxX, b = startRect.maxY
            switch grip! {
            case .left, .topLeft, .bottomLeft: l += dx
            default: break
            }
            switch grip! {
            case .right, .topRight, .bottomRight: r += dx
            default: break
            }
            switch grip! {
            case .top, .topLeft, .topRight: t += dy
            default: break
            }
            switch grip! {
            case .bottom, .bottomLeft, .bottomRight: b += dy
            default: break
            }
            // 逆向きに引っぱっても、左上と右下を入れ替えて続けられる
            let p1 = clamp(CGPoint(x: l, y: t)), p2 = clamp(CGPoint(x: r, y: b))
            next = CGRect(x: min(p1.x, p2.x), y: min(p1.y, p2.y), width: abs(p2.x - p1.x), height: abs(p2.y - p1.y))
        }
        zoom.crop = CGRect(x: next.minX / size.width, y: next.minY / size.height,
                           width: next.width / size.width, height: next.height / size.height)
    }

    private func endDrag(size: CGSize) {
        // 小さすぎる（クリックしただけ）なら、前の範囲に戻す
        let r = rect(in: size)
        if r.width < minSize || r.height < minSize, size.width > 0, size.height > 0 {
            zoom.crop = CGRect(x: startRect.minX / size.width, y: startRect.minY / size.height,
                               width: startRect.width / size.width, height: startRect.height / size.height)
        }
        grip = nil
    }
}
