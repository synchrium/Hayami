//
//  MarkupSession.swift
//  Hayami
//
//  Created by synchrium on 2026/12/08
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import Observation

/// 書き込み中の状態（開いている画像・道具・選んでいるもの・取り消し）。
/// 元のファイルは変えず、横の「名前.hayami.png」に残す
@Observable
final class MarkupSession {
    /// 開いたファイル
    let url: URL
    /// 保存する先
    private(set) var target: URL
    /// 元の画像のファイルの中身
    let original: Data
    let image: CGImage
    /// 画面に出す、回した後の画像
    let shown: CGImage
    private(set) var doc: MarkDocument
    /// 開いてから（保存してから）直したか
    private(set) var dirty = false

    private(set) var tool: MarkKind = .number
    private var color = 0
    private var lineSize = 0        // 線の太さ（四角・丸・矢印）
    private var textSize = 1        // 番号と文字の大きさ
    private var dashed = false
    private var edged = true        // 白いふち
    private var style = 0           // 番号の種類
    private var next = [1, 1, 1, 1] // 種類ごとの、次に置く番号
    private(set) var selected: Int?
    /// 見ている倍率（％）
    var percent = 100

    /// 編集の画面（描き直し・拡大縮小を頼む）
    @ObservationIgnored weak var view: MarkupCanvas?
    @ObservationIgnored private var undoStack: [MarkDocument] = []
    @ObservationIgnored private var redoStack: [MarkDocument] = []
    @ObservationIgnored private var dragBase: MarkDocument?

    init?(url: URL, rotation: Int) {
        guard let data = try? Data(contentsOf: url) else { return nil }
        let own = HayamiPNG.read(data)
        let original = own?.original ?? data
        guard let image = Self.oriented(original) else { return nil }
        var target = url
        var doc = own?.doc
        if own == nil {
            // 前にこの画像に書き込んでいれば、その続きから
            (target, doc) = Self.findTarget(url, original: original)
        }
        var d = doc ?? MarkDocument(unit: max(Double(NSScreen.main?.backingScaleFactor ?? 2),
                                              Double(max(image.width, image.height)) / 1600))
        // 回して見ている向きのまま書き込む（保存した絵は、もう回っている）
        let turn = rotation == 0 ? 0 : own != nil ? rotation : rotation - d.rotation
        let turned = ((turn % 4) + 4) % 4 != 0
        if turned { MarkPainter.rotate(&d, width: image.width, height: image.height, times: turn) }
        guard let shown = ShadowImage.rotated(image, quarterTurns: d.rotation) else { return nil }
        self.url = url
        self.target = target
        self.original = original
        self.image = image
        self.shown = shown
        self.doc = d
        self.dirty = turned && !d.marks.isEmpty
        resetNext()
    }

    private static func oriented(_ data: Data) -> CGImage? {
        guard let source = CGImageSourceCreateWithData(data as CFData, nil),
              let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
              let width = props[kCGImagePropertyPixelWidth] as? Int,
              let height = props[kCGImagePropertyPixelHeight] as? Int
        else { return nil }
        let options: [CFString: Any] = [
            kCGImageSourceCreateThumbnailFromImageAlways: true,
            kCGImageSourceCreateThumbnailWithTransform: true,
            kCGImageSourceThumbnailMaxPixelSize: max(width, height),
        ]
        return CGImageSourceCreateThumbnailAtIndex(source, 0, options as CFDictionary)
    }

    /// 「名前.hayami.png」。別の画像のものがあれば「名前.hayami (2).png」
    private static func findTarget(_ url: URL, original: Data) -> (URL, MarkDocument?) {
        let dir = url.deletingLastPathComponent()
        var stem = url.deletingPathExtension().lastPathComponent
        if stem.lowercased().hasSuffix(".hayami") { stem.removeLast(7) }
        var n = 1
        while true {
            let target = dir.appending(path: n == 1 ? stem + HayamiPNG.suffix : "\(stem).hayami (\(n)).png")
            if !FileManager.default.fileExists(atPath: target.path) { return (target, nil) }
            if let own = HayamiPNG.read(contentsOf: target), PhotoTags.sameExceptTags(own.original, original) { return (target, own.doc) }
            n += 1
        }
    }

    // MARK: - 帯に出すもの

    var mark: Mark? { selected.flatMap { doc.marks.indices.contains($0) ? doc.marks[$0] : nil } }
    private var lineTool: Bool { tool == .rect || tool == .ellipse || tool == .arrow }
    var colorIndex: Int { mark?.color ?? color }
    var sizeIndex: Int { mark?.size ?? (lineTool ? lineSize : textSize) }
    var forLines: Bool { mark?.isLine ?? lineTool }
    var forNumbers: Bool { (mark?.kind ?? tool) == .number }
    var isDashed: Bool { mark?.dashed ?? dashed }
    var hasEdge: Bool { mark.map { !$0.noEdge } ?? edged }
    /// 番号のふちはいつもある
    var canEdge: Bool { (mark?.kind ?? tool) != .number }
    var styleIndex: Int { mark.flatMap { $0.kind == .number ? $0.style : nil } ?? style }
    var nextLabel: String { Numbering.label(style, next[style]) }

    // MARK: - 取り消し

    private func redraw() { view?.needsDisplay = true }

    private func remember(_ before: MarkDocument) {
        guard before != doc else { return }
        undoStack.append(before)
        redoStack.removeAll()
        dirty = true
    }

    private func change(_ edit: (inout MarkDocument) -> Void) {
        let before = doc
        edit(&doc)
        remember(before)
        redraw()
    }

    private func changeSelected(_ edit: (inout Mark) -> Void) {
        guard let i = selected, doc.marks.indices.contains(i) else { return }
        change { edit(&$0.marks[i]) }
    }

    func undo() { step(from: &undoStack, to: &redoStack) }
    func redo() { step(from: &redoStack, to: &undoStack) }

    private func step(from: inout [MarkDocument], to: inout [MarkDocument]) {
        guard dragBase == nil, let previous = from.popLast() else { return }
        to.append(doc)
        doc = previous
        selected = nil
        resetNext()
        dirty = true
        redraw()
    }

    // MARK: - 道具・色・大きさ

    func setTool(_ kind: MarkKind) {
        tool = kind
        selected = nil
        redraw()
    }

    func setColor(_ index: Int) {
        color = index
        changeSelected { $0.color = index }
        redraw()
    }

    func setSize(_ index: Int) {
        if forLines { lineSize = index } else { textSize = index }
        changeSelected { $0.size = index }
        redraw()
    }

    func setDashed(_ value: Bool) {
        dashed = value
        if mark?.isLine == true { changeSelected { $0.dashed = value } }
    }

    func toggleEdge() {
        guard canEdge else { return }
        let value = !hasEdge
        edged = value
        changeSelected { $0.noEdge = !value }
    }

    func setStyle(_ index: Int) {
        style = index
        if mark?.kind == .number {
            changeSelected {
                $0.style = index
                $0.number = min($0.number, Numbering.max(index))
            }
            resetNext()
        }
        redraw()
    }

    func newMark(at p: CGPoint) -> Mark {
        var m = Mark()
        m.kind = tool
        (m.x1, m.y1, m.x2, m.y2) = (p.x, p.y, p.x, p.y)
        m.color = color
        m.size = lineTool ? lineSize : textSize
        m.dashed = lineTool && dashed
        m.noEdge = tool != .number && !edged
        if tool == .number {
            m.style = style
            m.number = next[style]
        }
        return m
    }

    // MARK: - 番号

    private func used(_ s: Int) -> Set<Int> {
        Set(doc.marks.filter { $0.kind == .number && $0.style == s }.map(\.number))
    }

    /// from 以上で、まだ使っていないいちばん小さい番号
    private func free(_ s: Int, from: Int) -> Int {
        let set = used(s)
        var n = from
        while set.contains(n) { n += 1 }
        return min(n, Numbering.max(s))
    }

    private func resetNext() {
        for s in next.indices { next[s] = free(s, from: used(s).min() ?? 1) }
    }

    /// 抜けを詰める。いちばん小さい番号はそのまま、種類ごとに（同じ番号どうしは同じまま）
    func renumber() {
        change { doc in
            for s in 0..<4 {
                let indices = doc.marks.indices.filter { doc.marks[$0].kind == .number && doc.marks[$0].style == s }
                let values = Set(indices.map { doc.marks[$0].number }).sorted()
                guard let first = values.first else { continue }
                for i in indices { doc.marks[i].number = first + values.firstIndex(of: doc.marks[i].number)! }
            }
        }
        resetNext()
    }

    @ObservationIgnored private var lastDigit = Date.distantPast

    /// 数字を打つと、選んでいる番号（なければ次に置く番号）がその番号に。続けて打てば 2 けた
    func typeDigit(_ digit: Int) {
        guard forNumbers else { return }
        let now = mark?.number ?? next[style]
        let joined = Date.now.timeIntervalSince(lastDigit) < 1
        lastDigit = .now
        let n = joined && now < 10 ? now * 10 + digit : digit
        if n > 0 { setNumber(n) }
    }

    func addToNumber(_ delta: Int) {
        if forNumbers { setNumber((mark?.number ?? next[style]) + delta) }
    }

    private func setNumber(_ n: Int) {
        if let m = mark {
            changeSelected { $0.number = min(max(n, 1), Numbering.max(m.style)) }
            resetNext()
        } else {
            next[style] = min(max(n, 1), Numbering.max(style))
        }
        redraw()
    }

    // MARK: - 選んでいるもの・つかんで動かす

    func select(_ index: Int?) {
        selected = index
        redraw()
    }

    func delete() {
        guard dragBase == nil, let i = selected, let m = mark else { return }
        selected = nil
        change { $0.marks.remove(at: i) }
        // 消した番号を、次にまた置けるように
        if m.kind == .number { next[m.style] = free(m.style, from: min(used(m.style).min() ?? m.number, m.number)) }
    }

    func nudge(_ dx: Double, _ dy: Double) {
        changeSelected {
            $0.x1 += dx; $0.y1 += dy
            $0.x2 += dx; $0.y2 += dy
        }
    }

    func setText(_ text: String) { changeSelected { $0.text = text } }

    /// 新しく置いて選ぶ。ドラッグが続くときは endDrag で履歴に入る
    func add(_ m: Mark) {
        beginDrag()
        doc.marks.append(m)
        selected = doc.marks.count - 1
        if m.kind == .number { next[m.style] = free(m.style, from: m.number + 1) }
        redraw()
    }

    func beginDrag() {
        if dragBase == nil { dragBase = doc }
    }

    /// つかんでいる間の変更（履歴は endDrag でまとめて 1 回）
    func drag(_ edit: (inout Mark) -> Void) {
        guard let i = selected, doc.marks.indices.contains(i) else { return }
        edit(&doc.marks[i])
        redraw()
    }

    /// remove なら、いま選んでいるもの（小さすぎる図形）を取り消す。deselect なら選択を外す
    func endDrag(remove: Bool = false, deselect: Bool = false) {
        guard let before = dragBase else { return }
        dragBase = nil
        if remove, let i = selected, doc.marks.indices.contains(i) {
            doc.marks.remove(at: i)
            selected = nil
        }
        if deselect { selected = nil }
        remember(before)
        redraw()
    }

    // MARK: - コピーと保存

    func composed(shadow: Bool) -> CGImage? { MarkPainter.compose(image, doc, shadow: shadow) }

    /// 保存（shadow を省くと前と同じ）。書いてから置き換えるので、途中で失敗しても前のものは残る
    @discardableResult
    func save(shadow: Bool? = nil) -> Bool {
        if let shadow { doc.shadow = shadow }
        guard let out = composed(shadow: doc.shadow), let data = HayamiPNG.build(out, doc, original: original),
              (try? withTags(data).write(to: target, options: .atomic)) != nil
        else { return false }
        dirty = false
        return true
    }

    /// 付いていたタグを引き継ぐ（初めて保存するときは、元の写真のタグ）
    private func withTags(_ data: Data) -> Data {
        let tags = PhotoTags.read(FileManager.default.fileExists(atPath: target.path) ? target : url)
        guard !tags.isEmpty, let made = try? PhotoTags.transform([UInt8](data), { try PhotoTags.edited($0, add: tags, remove: []) }) else { return data }
        return Data(made.bytes)
    }

    /// 元のフォルダに書けないときに、書き込みをなくさないようにピクチャへ
    func saveToPictures() -> Bool {
        let stamp = Date.now.formatted(.verbatim("\(year: .defaultDigits)\(month: .twoDigits)\(day: .twoDigits)_\(hour: .twoDigits(clock: .twentyFourHour, hourCycle: .zeroBased))\(minute: .twoDigits)\(second: .twoDigits)",
                                                 timeZone: .current, calendar: Calendar(identifier: .gregorian)))
        guard let pictures = FileManager.default.urls(for: .picturesDirectory, in: .userDomainMask).first else { return false }
        target = pictures.appending(path: "Hayami_\(stamp)\(HayamiPNG.suffix)")
        return save()
    }
}
