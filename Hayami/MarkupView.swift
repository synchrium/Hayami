//
//  MarkupView.swift
//  Hayami
//
//  Created by synchrium on 2026/12/08
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// 書き込みの画面（上に道具の帯、下に画像）
struct MarkupView: View {
    let session: MarkupSession
    let model: FolderModel

    var body: some View {
        VStack(spacing: 0) {
            MarkupBar(session: session, model: model)
            Divider()
            MarkupCanvasView(session: session, model: model)
        }
        .background(Color(nsColor: .windowBackgroundColor))
    }
}

// MARK: - 道具の帯

private struct MarkupBar: View {
    let session: MarkupSession
    let model: FolderModel

    /// 帯に並べる色の順（番号は MarkPainter の色の番号）
    private let colors = [0, 3, 4, 5, 6, 1, 7, 2]
    private let isJapanese = (Bundle.main.preferredLocalizations.first ?? "ja").hasPrefix("ja")

    var body: some View {
        // 窓が狭いときは 2 段・3 段に
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 14) { tools; numbers; palette; sizes; lines; actions }
            VStack(spacing: 6) {
                HStack(spacing: 14) { tools; numbers }
                HStack(spacing: 14) { palette; sizes; lines; actions }
            }
            VStack(spacing: 6) {
                tools
                numbers
                HStack(spacing: 14) { palette; sizes }
                HStack(spacing: 14) { lines; actions }
            }
        }
        .padding(.horizontal, 10)
        .padding(.vertical, 6)
        .frame(maxWidth: .infinity)
    }

    private func toggle(_ title: LocalizedStringKey, on: Bool, help: String = "", action: @escaping () -> Void) -> some View {
        Button {
            action()
            session.view?.takeFocus()
        } label: {
            Text(title)
                .padding(.horizontal, 7)
                .padding(.vertical, 3)
                .background(on ? Color.accentColor.opacity(0.35) : Color.clear, in: RoundedRectangle(cornerRadius: 6))
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .help(help)
    }

    private var tools: some View {
        HStack(spacing: 2) {
            toggle("① 番号", on: session.tool == .number, help: "N") { session.setTool(.number) }
            toggle("□ 四角", on: session.tool == .rect, help: "R") { session.setTool(.rect) }
            toggle("○ 丸", on: session.tool == .ellipse, help: "O") { session.setTool(.ellipse) }
            toggle("↗ 矢印", on: session.tool == .arrow, help: "A") { session.setTool(.arrow) }
            toggle("あ 文字", on: session.tool == .text, help: "T") { session.setTool(.text) }
        }
        .fixedSize()
    }

    private var numbers: some View {
        HStack(spacing: 2) {
            toggle("123", on: session.styleIndex == 0) { session.setStyle(0) }
            toggle("ABC", on: session.styleIndex == 1) { session.setStyle(1) }
            toggle("abc", on: session.styleIndex == 2) { session.setStyle(2) }
            if isJapanese { toggle("アイウ", on: session.styleIndex == 3) { session.setStyle(3) } }
            Text("次は").padding(.leading, 6)
            toggle("−", on: false) { session.addToNumber(-1) }
            Text(verbatim: session.nextLabel).bold().frame(minWidth: 20)
            toggle("＋", on: false) { session.addToNumber(1) }
            toggle("番号を詰める", on: false) { session.renumber() }
        }
        .fixedSize()
        .disabled(!session.forNumbers)
        .opacity(session.forNumbers ? 1 : 0.4)
    }

    private var palette: some View {
        HStack(spacing: 4) {
            ForEach(colors, id: \.self) { index in
                Button {
                    session.setColor(index)
                    session.view?.takeFocus()
                } label: {
                    Circle()
                        .fill(Color(cgColor: MarkPainter.color(index)))
                        .overlay(Circle().strokeBorder(Color.primary.opacity(0.35), lineWidth: 1))
                        .frame(width: 15, height: 15)
                        .padding(3)
                        .overlay(Circle().strokeBorder(session.colorIndex == index ? Color.accentColor : .clear, lineWidth: 2))
                        .contentShape(Circle())
                }
                .buttonStyle(.plain)
            }
        }
        .fixedSize()
    }

    private var sizes: some View {
        HStack(spacing: 2) {
            toggle("小", on: session.sizeIndex == 0) { session.setSize(0) }
            toggle("中", on: session.sizeIndex == 1) { session.setSize(1) }
            toggle("大", on: session.sizeIndex == 2) { session.setSize(2) }
        }
        .fixedSize()
    }

    private var lines: some View {
        HStack(spacing: 2) {
            toggle("ふち", on: session.hasEdge, help: "F") { session.toggleEdge() }
                .disabled(!session.canEdge)
                .opacity(session.canEdge ? 1 : 0.4)
            HStack(spacing: 2) {
                toggle("実線", on: !session.isDashed) { session.setDashed(false) }
                toggle("点線", on: session.isDashed, help: "D") { session.setDashed(true) }
            }
            .disabled(!session.forLines)
            .opacity(session.forLines ? 1 : 0.4)
        }
        .fixedSize()
    }

    private var actions: some View {
        HStack(spacing: 6) {
            Button("コピー") { model.copyMarkup(shadow: false); session.view?.takeFocus() }
                .help("Return")
            Button("影を付けてコピー") { model.copyMarkup(shadow: true); session.view?.takeFocus() }
                .help("⇧Return")
            Button("終わる") { model.endMarkup(showSaved: true) }
                .help("esc")
        }
        .fixedSize()
    }
}

// MARK: - 画像の上に書く部分

private struct MarkupCanvasView: NSViewRepresentable {
    let session: MarkupSession
    let model: FolderModel

    func makeNSView(context: Context) -> MarkupCanvas {
        let view = MarkupCanvas(session: session, model: model)
        DispatchQueue.main.async { view.takeFocus() }
        return view
    }

    func updateNSView(_ view: MarkupCanvas, context: Context) { view.needsDisplay = true }
}

/// 何もないところは今の道具で描き、描いたものはつかんで動かす。画像のまわりにも置ける
final class MarkupCanvas: NSView {
    private let session: MarkupSession
    private unowned let model: FolderModel

    private var scale: CGFloat = 1      // 画像の画素 → 画面の点
    private var origin = CGPoint.zero   // 画像の左上が来る場所
    private var fit: CGFloat = 1
    private var zoomed = false
    private var ghost: CGPoint?         // 次の番号を薄く出す場所（画像の座標）

    private enum Grip { case move, start, end, create }
    private var grip: Grip?
    private var dragFrom = CGPoint.zero // 画像の座標
    private var before = Mark()
    private var placing = false         // 番号を置いた直後のドラッグ
    private var panFrom: CGPoint?
    private var spaceDown = false
    private var tracking: NSTrackingArea?

    init(session: MarkupSession, model: FolderModel) {
        self.session = session
        self.model = model
        super.init(frame: .zero)
        session.view = self
        clipsToBounds = true
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override var isFlipped: Bool { true }
    override var acceptsFirstResponder: Bool { true }
    override func acceptsFirstMouse(for event: NSEvent?) -> Bool { true }

    func takeFocus() { window?.makeFirstResponder(self) }

    override func updateTrackingAreas() {
        super.updateTrackingAreas()
        if let tracking { removeTrackingArea(tracking) }
        let area = NSTrackingArea(rect: bounds, options: [.mouseMoved, .mouseEnteredAndExited, .activeInKeyWindow], owner: self)
        addTrackingArea(area)
        tracking = area
    }

    private var backing: CGFloat { window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 2 }
    private var imageSize: CGSize { CGSize(width: session.shown.width, height: session.shown.height) }

    override func setFrameSize(_ newSize: NSSize) {
        super.setFrameSize(newSize)
        arrange()
    }

    /// 画像のまわりに余白を残して収まる倍率。小さい画像は 3 倍まで大きく見せる
    private func arrange() {
        guard bounds.width > 0, bounds.height > 0 else { return }
        let margin = 120 * session.doc.unit
        var world = CGRect(origin: .zero, size: imageSize).insetBy(dx: -margin, dy: -margin)
        for m in session.doc.marks { world = world.union(MarkPainter.bounds(m, session.doc.unit)) }
        let most: CGFloat = max(imageSize.width, imageSize.height) < 400 ? 3 : 1
        fit = min(most / backing, bounds.width / world.width, bounds.height / world.height)
        if !zoomed {
            scale = fit
            origin = CGPoint(x: (bounds.width - world.width * scale) / 2 - world.minX * scale,
                             y: (bounds.height - world.height * scale) / 2 - world.minY * scale)
        }
        moved(keepInside: false)
    }

    private func moved(keepInside: Bool = true) {
        if keepInside {
            let keep: CGFloat = 60
            let lowX = keep - imageSize.width * scale, lowY = keep - imageSize.height * scale
            origin.x = min(max(origin.x, lowX), max(bounds.width - keep, lowX))
            origin.y = min(max(origin.y, lowY), max(bounds.height - keep, lowY))
        }
        ghost = nil
        needsDisplay = true
        let percent = Int((scale * backing * 100).rounded())
        // 画面を組み立てている最中に呼ばれることがあるので、ひと呼吸おいて知らせる
        if session.percent != percent { DispatchQueue.main.async { [session] in session.percent = percent } }
    }

    // MARK: 拡大・縮小・移動（見ている画面だけ。保存する画像は変わらない）

    func zoom(by factor: CGFloat, at point: CGPoint? = nil) {
        guard grip == nil else { return }
        let next = min(max(scale * factor, min(fit, 0.25 / backing)), 8 / backing)
        let p = point ?? CGPoint(x: bounds.midX, y: bounds.midY)
        origin = CGPoint(x: p.x - (p.x - origin.x) * next / scale, y: p.y - (p.y - origin.y) * next / scale)
        scale = next
        zoomed = true
        moved()
    }

    func actualSize() { zoom(by: (1 / backing) / scale) }

    func fitToWindow() {
        guard grip == nil else { return }
        zoomed = false
        arrange()
    }

    private func pan(_ dx: CGFloat, _ dy: CGFloat) {
        origin.x += dx
        origin.y += dy
        zoomed = true
        moved()
    }

    /// ⌘＋ホイール（2 本指）で拡大・縮小、拡大中はそのままで移動
    override func scrollWheel(with event: NSEvent) {
        if event.modifierFlags.contains(.command) {
            let step = event.hasPreciseScrollingDeltas ? 0.01 : 0.1
            zoom(by: exp(event.scrollingDeltaY * step), at: convert(event.locationInWindow, from: nil))
        } else if zoomed {
            let k: CGFloat = event.hasPreciseScrollingDeltas ? 1 : 12
            pan(event.scrollingDeltaX * k, event.scrollingDeltaY * k)
        }
    }

    override func magnify(with event: NSEvent) {
        zoom(by: 1 + event.magnification, at: convert(event.locationInWindow, from: nil))
    }

    // MARK: 描く

    private func toView(_ p: CGPoint) -> CGPoint { CGPoint(x: origin.x + p.x * scale, y: origin.y + p.y * scale) }
    private func toImage(_ p: CGPoint) -> CGPoint { CGPoint(x: (p.x - origin.x) / scale, y: (p.y - origin.y) / scale) }

    override func draw(_ dirtyRect: NSRect) {
        guard let ctx = NSGraphicsContext.current?.cgContext else { return }
        let unit = session.doc.unit
        ctx.saveGState()
        ctx.translateBy(x: origin.x, y: origin.y)
        ctx.scaleBy(x: scale, y: scale)
        ctx.interpolationQuality = .high
        let frame = CGRect(origin: .zero, size: imageSize)
        MarkPainter.drawImage(ctx, session.shown, in: frame)
        // 元の画像の範囲
        ctx.setStrokeColor(CGColor(gray: 0.5, alpha: 0.5))
        ctx.setLineWidth(1 / scale)
        ctx.setLineDash(phase: 0, lengths: [4 / scale, 3 / scale])
        ctx.stroke(frame)
        ctx.setLineDash(phase: 0, lengths: [])
        for m in session.doc.marks { MarkPainter.draw(ctx, m, unit) }
        if let ghost, session.tool == .number, session.selected == nil {
            ctx.setAlpha(0.45)
            ctx.beginTransparencyLayer(auxiliaryInfo: nil)
            MarkPainter.draw(ctx, session.newMark(at: ghost), unit)
            ctx.endTransparencyLayer()
        }
        ctx.restoreGState()

        guard let m = session.mark else { return }
        if m.kind != .arrow {
            let r = MarkPainter.bounds(m, unit)
            let outline = NSBezierPath(rect: NSRect(origin: toView(r.origin),
                                                    size: NSSize(width: r.width * scale, height: r.height * scale)))
            outline.setLineDash([4, 3], count: 2, phase: 0)
            NSColor.controlAccentColor.setStroke()
            outline.stroke()
        }
        for (_, p) in handles(m) {
            let handle = NSBezierPath(rect: NSRect(x: p.x - 5, y: p.y - 5, width: 10, height: 10))
            NSColor.white.setFill()
            handle.fill()
            handle.lineWidth = 1.5
            NSColor.controlAccentColor.setStroke()
            handle.stroke()
        }
    }

    private func handles(_ m: Mark) -> [(Grip, CGPoint)] {
        guard m.isLine else { return [] }
        return [(.start, toView(CGPoint(x: m.x1, y: m.y1))), (.end, toView(CGPoint(x: m.x2, y: m.y2)))]
    }

    /// その場所にあるもの（手前から）。四角・丸は線の近くだけ（中に番号などを置けるように）
    private func find(_ point: CGPoint) -> Int? {
        let p = toImage(point)
        let slack = 8 / scale, unit = session.doc.unit
        return session.doc.marks.indices.reversed().first { i in
            let m = session.doc.marks[i]
            switch m.kind {
            case .arrow:
                let line = CGPoint(x: m.x2 - m.x1, y: m.y2 - m.y1), to = CGPoint(x: p.x - m.x1, y: p.y - m.y1)
                let length = line.x * line.x + line.y * line.y
                let t = length > 0 ? min(max((to.x * line.x + to.y * line.y) / length, 0), 1) : 0
                return hypot(to.x - line.x * t, to.y - line.y * t) <= slack + 6 * unit
            case .rect, .ellipse:
                let r = MarkPainter.box(m)
                let shape = m.kind == .rect ? CGPath(rect: r, transform: nil) : CGPath(ellipseIn: r, transform: nil)
                return shape.copy(strokingWithWidth: slack * 2, lineCap: .round, lineJoin: .round, miterLimit: 4).contains(p)
            default:
                return MarkPainter.bounds(m, unit).contains(p)
            }
        }
    }

    // MARK: マウス

    private func begin(_ kind: Grip, at p: CGPoint) {
        grip = kind
        dragFrom = p
        before = session.mark ?? Mark()
        placing = false
        session.beginDrag()
    }

    override func mouseDown(with event: NSEvent) {
        takeFocus()
        let at = convert(event.locationInWindow, from: nil)
        if spaceDown {
            panFrom = at // Space を押しながらのドラッグは、画面を動かす
            NSCursor.closedHand.set()
            return
        }
        let p = toImage(at)
        // 選んでいるものの取っ手
        if let m = session.mark {
            for (kind, h) in handles(m) where hypot(at.x - h.x, at.y - h.y) <= 9 {
                begin(kind, at: p)
                return
            }
        }
        if let i = find(at) {
            session.select(i)
            if event.clickCount == 2, session.mark?.kind == .text { editText() } else { begin(.move, at: p) }
            return
        }
        // 何かを選んでいるときの何もないところのクリックは、まず選択を外すだけ（番号がうっかり増えないように）
        if session.selected != nil {
            session.select(nil)
            if session.tool == .number { return }
        }
        ghost = nil
        var mark = session.newMark(at: p)
        switch session.tool {
        case .number:
            // 置いたまま引っぱれば場所を直せる。選んだままにはしない（続けてクリックで ②③ と置ける）
            session.add(mark)
            begin(.move, at: p)
            placing = true
        case .text:
            guard let text = MarkTextDialog.ask("") else { takeFocus(); return }
            takeFocus()
            mark.text = text
            session.add(mark)
            session.endDrag(deselect: true)
        default:
            session.add(mark)
            begin(.create, at: p)
        }
    }

    override func mouseDragged(with event: NSEvent) {
        let at = convert(event.locationInWindow, from: nil)
        if let from = panFrom {
            panFrom = at
            pan(at.x - from.x, at.y - from.y)
            return
        }
        guard let grip else { return }
        // 窓の外までは持っていけない
        let p = toImage(CGPoint(x: min(max(at.x, 0), bounds.width), y: min(max(at.y, 0), bounds.height)))
        let dx = p.x - dragFrom.x, dy = p.y - dragFrom.y
        // ⇧：矢印は 45° きざみ、四角・丸は正方形・正円
        let constrain = event.modifierFlags.contains(.shift)
        let base = before
        session.drag { m in
            switch grip {
            case .move:
                m.x1 = base.x1 + dx; m.y1 = base.y1 + dy
                m.x2 = base.x2 + dx; m.y2 = base.y2 + dy
            case .start:
                let q = constrain ? Self.constrained(m.kind, CGPoint(x: m.x2, y: m.y2), p) : p
                m.x1 = q.x; m.y1 = q.y
            case .end, .create:
                let q = constrain ? Self.constrained(m.kind, CGPoint(x: m.x1, y: m.y1), p) : p
                m.x2 = q.x; m.y2 = q.y
            }
        }
    }

    private static func constrained(_ kind: MarkKind, _ anchor: CGPoint, _ p: CGPoint) -> CGPoint {
        let dx = p.x - anchor.x, dy = p.y - anchor.y
        if kind == .arrow {
            let angle = (atan2(dy, dx) / (.pi / 4)).rounded() * (.pi / 4)
            let length = hypot(dx, dy)
            return CGPoint(x: anchor.x + cos(angle) * length, y: anchor.y + sin(angle) * length)
        }
        let side = max(abs(dx), abs(dy))
        return CGPoint(x: anchor.x + (dx < 0 ? -side : side), y: anchor.y + (dy < 0 ? -side : side))
    }

    override func mouseUp(with event: NSEvent) {
        if panFrom != nil {
            panFrom = nil
            NSCursor.crosshair.set()
            return
        }
        guard let kind = grip else { return }
        grip = nil
        // クリックしただけの小さすぎる四角などは作らない
        let small = kind == .create && session.mark.map { hypot($0.x2 - $0.x1, $0.y2 - $0.y1) * scale < 6 } == true
        session.endDrag(remove: small, deselect: placing)
        placing = false
    }

    /// 中ボタンでつかんで動かす
    override func otherMouseDown(with event: NSEvent) { panFrom = convert(event.locationInWindow, from: nil) }
    override func otherMouseDragged(with event: NSEvent) { mouseDragged(with: event) }
    override func otherMouseUp(with event: NSEvent) { panFrom = nil }

    override func mouseMoved(with event: NSEvent) {
        let at = convert(event.locationInWindow, from: nil)
        let over = find(at) != nil
        (spaceDown ? NSCursor.openHand : over ? NSCursor.openHand : NSCursor.crosshair).set()
        ghost = session.tool == .number && !over && session.selected == nil && !spaceDown ? toImage(at) : nil
        if session.tool == .number { needsDisplay = true }
    }

    override func mouseExited(with event: NSEvent) {
        NSCursor.arrow.set()
        ghost = nil
        needsDisplay = true
    }

    func editText() {
        guard let m = session.mark, m.kind == .text else { return }
        if let text = MarkTextDialog.ask(m.text) { session.setText(text) }
        takeFocus()
    }

    // MARK: キー（⌘ の付くものはメニューが受け取る）

    override func keyDown(with event: NSEvent) {
        guard event.modifierFlags.isDisjoint(with: [.command, .control, .option]) else {
            super.keyDown(with: event)
            return
        }
        let shift = event.modifierFlags.contains(.shift)
        let step = (shift ? 10.0 : 1) * session.doc.unit
        switch event.keyCode {
        case 49: spaceDown = true; NSCursor.openHand.set(); return           // Space
        case 36, 76: if !event.isARepeat { model.copyMarkup(shadow: shift) }; return // Return
        case 53:                                                              // esc
            if event.isARepeat { return }
            if session.selected != nil { session.select(nil) } else { model.endMarkup(showSaved: true) }
            return
        case 51, 117: session.delete(); return
        case 123: session.nudge(-step, 0); return
        case 124: session.nudge(step, 0); return
        case 125: session.nudge(0, step); return
        case 126: session.nudge(0, -step); return
        case 120: editText(); return                                          // F2
        default: break
        }
        let characters = event.charactersIgnoringModifiers?.lowercased() ?? ""
        switch characters {
        case "n": session.setTool(.number)
        case "r": session.setTool(.rect)
        case "o": session.setTool(.ellipse)
        case "a": session.setTool(.arrow)
        case "t": session.setTool(.text)
        case "d": session.setDashed(!session.isDashed)
        case "f": session.toggleEdge()
        case "+", "=", ";": session.addToNumber(1)
        case "-": session.addToNumber(-1)
        case "?": super.keyDown(with: event)
        default:
            if !shift, let digit = Int(characters), (0...9).contains(digit) { session.typeDigit(digit) }
        }
    }

    override func keyUp(with event: NSEvent) {
        if event.keyCode == 49 {
            spaceDown = false
            NSCursor.crosshair.set()
        }
    }
}

// MARK: - 文字を入れる窓

/// Return で決定、⇧Return で改行。日本語入力の変換の Return・esc は、入力のほうが先に受け取る
@MainActor
enum MarkTextDialog {
    private final class Keys: NSObject, NSTextViewDelegate {
        func textView(_ textView: NSTextView, doCommandBy selector: Selector) -> Bool {
            if selector == #selector(NSResponder.insertNewline(_:)) {
                if NSApp.currentEvent?.modifierFlags.contains(.shift) == true {
                    textView.insertNewlineIgnoringFieldEditor(nil)
                } else {
                    NSApp.stopModal(withCode: .alertFirstButtonReturn)
                }
                return true
            }
            if selector == #selector(NSResponder.cancelOperation(_:)) {
                NSApp.stopModal(withCode: .alertSecondButtonReturn)
                return true
            }
            return false
        }
    }

    static func ask(_ initial: String) -> String? {
        let alert = NSAlert()
        alert.messageText = String(localized: "文字")
        alert.informativeText = String(localized: "Return で決定・⇧Return で改行")
        let scroll = NSTextView.scrollableTextView()
        scroll.frame = NSRect(x: 0, y: 0, width: 300, height: 80)
        scroll.borderType = .bezelBorder
        let text = scroll.documentView as! NSTextView
        text.string = initial
        text.font = .systemFont(ofSize: 15)
        text.isRichText = false
        let keys = Keys()
        text.delegate = keys
        alert.accessoryView = scroll
        // ボタンに Return・esc を持たせると、変換中の確定でも窓が閉じてしまう
        alert.addButton(withTitle: "OK").keyEquivalent = ""
        alert.addButton(withTitle: String(localized: "キャンセル")).keyEquivalent = ""
        alert.window.initialFirstResponder = text
        text.selectAll(nil)
        let answer = alert.runModal()
        _ = keys // 窓を閉じるまで持っておく
        let result = text.string.trimmingCharacters(in: .whitespacesAndNewlines)
        return answer == .alertFirstButtonReturn && !result.isEmpty ? result : nil
    }
}
