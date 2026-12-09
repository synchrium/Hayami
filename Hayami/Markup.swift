//
//  Markup.swift
//  Hayami
//
//  Created by synchrium on 2026/12/08
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import CoreText
import CryptoKit
import ImageIO
import UniformTypeIdentifiers

// 書き込みのデータ・描き方・ファイルの形。Windows 版（MarkDocument.cs）と同じ形にして、
// どちらで書き込んだ .hayami.png も、もう片方で直せるようにする。項目の名前も座標（元の画像の画素、左上が 0）も同じ

nonisolated enum MarkKind: Int, Codable {
    case number, rect, ellipse, arrow, text
}

/// 番号の種類（1 2 3・A B C・a b c・ア イ ウ）。番号そのものは何番目か（1 から）で持つ
nonisolated enum Numbering {
    private static let kana = Array("アイウエオカキクケコサシスセソタチツテトナニヌネノハヒフヘホマミムメモヤユヨラリルレロワヲン")

    static func max(_ style: Int) -> Int {
        switch style {
        case 1, 2: 26
        case 3: kana.count
        default: 99
        }
    }

    static func label(_ style: Int, _ number: Int) -> String {
        let n = min(Swift.max(number, 1), max(style))
        switch style {
        case 1: return String(UnicodeScalar(UInt8(64 + n)))
        case 2: return String(UnicodeScalar(UInt8(96 + n)))
        case 3: return String(kana[n - 1])
        default: return String(n)
        }
    }
}

/// 書き込み 1 つ。番号は中心、文字は左上、四角・丸は 2 つの角、矢印は根元と先
nonisolated struct Mark: Codable, Equatable {
    var kind: MarkKind = .number
    var x1 = 0.0, y1 = 0.0, x2 = 0.0, y2 = 0.0
    var color = 0
    /// 0 小・1 中・2 大
    var size = 1
    var text = ""
    var number = 0
    var style = 0
    var dashed = false
    var noEdge = false

    var isLine: Bool { kind == .rect || kind == .ellipse || kind == .arrow }

    enum CodingKeys: String, CodingKey {
        case kind = "Kind", x1 = "X1", y1 = "Y1", x2 = "X2", y2 = "Y2", color = "Color", size = "Size"
        case text = "Text", number = "Number", style = "Style", dashed = "Dashed", noEdge = "NoEdge"
    }

    init() {}

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        kind = try c.decodeIfPresent(MarkKind.self, forKey: .kind) ?? .number
        x1 = try c.decodeIfPresent(Double.self, forKey: .x1) ?? 0
        y1 = try c.decodeIfPresent(Double.self, forKey: .y1) ?? 0
        x2 = try c.decodeIfPresent(Double.self, forKey: .x2) ?? 0
        y2 = try c.decodeIfPresent(Double.self, forKey: .y2) ?? 0
        color = try c.decodeIfPresent(Int.self, forKey: .color) ?? 0
        size = try c.decodeIfPresent(Int.self, forKey: .size) ?? 1
        text = (try c.decodeIfPresent(String.self, forKey: .text) ?? "").replacingOccurrences(of: "\r\n", with: "\n")
        number = try c.decodeIfPresent(Int.self, forKey: .number) ?? 0
        style = try c.decodeIfPresent(Int.self, forKey: .style) ?? 0
        dashed = try c.decodeIfPresent(Bool.self, forKey: .dashed) ?? false
        noEdge = try c.decodeIfPresent(Bool.self, forKey: .noEdge) ?? false
    }
}

/// 書き込み全部。unit は線や文字の太さの基準（元の画像の画素で）
nonisolated struct MarkDocument: Codable, Equatable {
    var version = 2
    /// 元の画像を右へ 90° ずつ回した回数（座標は回した後のもの）
    var rotation = 0
    var shadow = false
    var unit = 1.0
    var marks: [Mark] = []

    enum CodingKeys: String, CodingKey {
        case version = "Version", rotation = "Rotation", shadow = "Shadow", unit = "Unit", marks = "Marks"
    }

    init(unit: Double) { self.unit = unit }

    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        version = try c.decodeIfPresent(Int.self, forKey: .version) ?? 1
        rotation = try c.decodeIfPresent(Int.self, forKey: .rotation) ?? 0
        shadow = try c.decodeIfPresent(Bool.self, forKey: .shadow) ?? false
        unit = try c.decodeIfPresent(Double.self, forKey: .unit) ?? 1
        marks = try c.decodeIfPresent([Mark].self, forKey: .marks) ?? []
        if version < 2 {
            // 線の太さを 1 段太くする前のものは、1 段下げて同じ見た目に
            for i in marks.indices where marks[i].isLine { marks[i].size = Swift.max(0, marks[i].size - 1) }
            version = 2
        }
    }
}

/// 書き込みを描く（編集の画面と、書き出す画像で同じもの）。座標は左上が 0、下が正
nonisolated enum MarkPainter {
    /// 保存したファイルは番号で覚えるので、順番は変えない（帯での並びは MarkupBar で）
    private static let colorValues: [UInt32] = [0xE51C23, 0x1565C0, 0x212121, 0xF57C00, 0xFFD600, 0x2E7D32, 0x039BE5, 0x7B1FA2]
    private static let black = 2, yellow = 4

    static func color(_ index: Int) -> CGColor {
        let v = colorValues[min(max(index, 0), colorValues.count - 1)]
        return CGColor(srgbRed: CGFloat((v >> 16) & 0xFF) / 255, green: CGFloat((v >> 8) & 0xFF) / 255,
                       blue: CGFloat(v & 0xFF) / 255, alpha: 1)
    }

    private static let white = CGColor(srgbRed: 1, green: 1, blue: 1, alpha: 1)
    /// ふちの色。黄色は白いふちだと見えないので、濃い色に
    private static func halo(_ index: Int) -> CGColor { index == yellow ? color(black) : white }

    private static func pick(_ values: [Double], _ size: Int) -> Double { values[min(max(size, 0), 2)] }
    private static func stroke(_ m: Mark, _ unit: Double) -> Double { pick([3.5, 6, 9], m.size) * unit }
    private static func fontSize(_ m: Mark, _ unit: Double) -> Double { pick([14, 20, 30], m.size) * unit }
    static func numberRadius(_ m: Mark, _ unit: Double) -> Double { pick([11, 15, 22], m.size) * unit }

    static func box(_ m: Mark) -> CGRect {
        CGRect(x: min(m.x1, m.x2), y: min(m.y1, m.y2), width: abs(m.x2 - m.x1), height: abs(m.y2 - m.y1))
    }

    // MARK: 文字（字の形を線にしてから描くので、どの描き先でも同じ向きになる）

    private static func line(_ text: String, _ size: Double) -> CTLine {
        let font = CTFontCreateWithName("HiraginoSans-W6" as CFString, size, nil)
        let attributed = NSAttributedString(string: text, attributes: [.init(kCTFontAttributeName as String): font])
        return CTLineCreateWithAttributedString(attributed)
    }

    /// baseline の左端を (0, 0) にした字の形
    private static func glyphPath(_ line: CTLine) -> CGPath {
        let path = CGMutablePath()
        for run in CTLineGetGlyphRuns(line) as! [CTRun] {
            let attributes = CTRunGetAttributes(run) as NSDictionary
            let font = attributes[kCTFontAttributeName as String] as! CTFont
            for i in 0..<CTRunGetGlyphCount(run) {
                var glyph = CGGlyph()
                var position = CGPoint.zero
                CTRunGetGlyphs(run, CFRange(location: i, length: 1), &glyph)
                CTRunGetPositions(run, CFRange(location: i, length: 1), &position)
                // 字の形は上が正なので、ひっくり返す
                var t = CGAffineTransform(a: 1, b: 0, c: 0, d: -1, tx: position.x, ty: -position.y)
                if let shape = CTFontCreatePathForGlyph(font, glyph, &t) { path.addPath(shape) }
            }
        }
        return path
    }

    private static func textLayout(_ m: Mark, _ unit: Double) -> (path: CGPath, size: CGSize) {
        let size = fontSize(m, unit), height = size * 1.33
        let path = CGMutablePath()
        var width = 1.0
        let lines = m.text.components(separatedBy: "\n")
        for (i, text) in lines.enumerated() {
            let l = line(text, size)
            width = max(width, CTLineGetTypographicBounds(l, nil, nil, nil))
            path.addPath(glyphPath(l), transform: CGAffineTransform(translationX: m.x1, y: m.y1 + height * Double(i) + size * 1.05))
        }
        return (path, CGSize(width: width, height: height * Double(lines.count)))
    }

    /// 描いたものが収まる範囲（白いふちの分も含む）
    static func bounds(_ m: Mark, _ unit: Double) -> CGRect {
        var r: CGRect
        switch m.kind {
        case .number:
            let n = numberRadius(m, unit)
            r = CGRect(x: m.x1 - n, y: m.y1 - n, width: n * 2, height: n * 2)
        case .text:
            r = CGRect(origin: CGPoint(x: m.x1, y: m.y1), size: textLayout(m, unit).size)
        default:
            r = box(m)
        }
        let pad = m.kind == .arrow ? stroke(m, unit) * 3 : stroke(m, unit) + 2 * unit
        return r.insetBy(dx: -pad, dy: -pad)
    }

    private static func strokePath(_ ctx: CGContext, _ path: CGPath, _ color: CGColor, _ width: Double) {
        ctx.setStrokeColor(color)
        ctx.setLineWidth(width)
        ctx.setLineJoin(.round)
        ctx.setLineCap(.round)
        ctx.addPath(path)
        ctx.strokePath()
    }

    private static func fillPath(_ ctx: CGContext, _ path: CGPath, _ color: CGColor) {
        ctx.setFillColor(color)
        ctx.addPath(path)
        ctx.fillPath()
    }

    private static func dashes(_ path: CGPath, _ width: Double) -> CGPath {
        path.copy(dashingWithPhase: 0, lengths: [width * 2.4, width * 1.6])
            .copy(strokingWithWidth: width, lineCap: .butt, lineJoin: .miter, miterLimit: 4)
    }

    static func draw(_ ctx: CGContext, _ m: Mark, _ unit: Double) {
        ctx.saveGState()
        defer { ctx.restoreGState() }
        let main = color(m.color)
        let edge: CGColor? = m.noEdge ? nil : halo(m.color)
        let width = stroke(m, unit)
        switch m.kind {
        case .rect, .ellipse:
            let r = box(m)
            let corner = min(3 * unit, r.width / 2, r.height / 2)
            let path = m.kind == .rect
                ? CGPath(roundedRect: r, cornerWidth: corner, cornerHeight: corner, transform: nil)
                : CGPath(ellipseIn: r, transform: nil)
            if m.dashed {
                let d = dashes(path, width)
                if let edge { strokePath(ctx, d, edge, 2.5 * unit) }
                fillPath(ctx, d, main)
            } else {
                if let edge { strokePath(ctx, path, edge, width + 2.5 * unit) }
                strokePath(ctx, path, main, width)
            }
        case .arrow:
            for part in arrowShapes(m, width) {
                if let edge { strokePath(ctx, part, edge, 3 * unit) }
            }
            for part in arrowShapes(m, width) { fillPath(ctx, part, main) }
        case .number:
            let radius = numberRadius(m, unit)
            let circle = CGPath(ellipseIn: CGRect(x: m.x1 - radius, y: m.y1 - radius, width: radius * 2, height: radius * 2), transform: nil)
            fillPath(ctx, circle, main)
            strokePath(ctx, circle, halo(m.color), 2 * unit)
            let label = Numbering.label(m.style, m.number)
            let shape = glyphPath(line(label, radius * (label.count < 2 ? 1.25 : 1.05)))
            let ink = shape.boundingBoxOfPath
            var center = CGAffineTransform(translationX: m.x1 - ink.midX, y: m.y1 - ink.midY)
            if let placed = shape.copy(using: &center) {
                fillPath(ctx, placed, m.color == yellow ? color(black) : white)
            }
        case .text:
            let shape = textLayout(m, unit).path
            if let edge { strokePath(ctx, shape, edge, 4 * unit) }
            fillPath(ctx, shape, main)
        }
    }

    /// 根元が細く、先に三角の付いた矢印。点線は、点線の軸と三角
    private static func arrowShapes(_ m: Mark, _ width: Double) -> [CGPath] {
        let from = CGPoint(x: m.x1, y: m.y1), to = CGPoint(x: m.x2, y: m.y2)
        let length = hypot(to.x - from.x, to.y - from.y)
        guard length >= 1 else { return [] }
        let v = CGPoint(x: (to.x - from.x) / length, y: (to.y - from.y) / length)
        let side = CGPoint(x: -v.y, y: v.x)
        let head = min(width * 5, length * 0.6)
        let neck = CGPoint(x: to.x - v.x * head, y: to.y - v.y * head)
        func at(_ p: CGPoint, _ d: Double) -> CGPoint { CGPoint(x: p.x + side.x * d, y: p.y + side.y * d) }
        let path = CGMutablePath()
        if m.dashed {
            path.addLines(between: [at(neck, head * 0.5), to, at(neck, -head * 0.5)])
            path.closeSubpath()
            let shaft = CGMutablePath()
            shaft.move(to: from)
            shaft.addLine(to: neck)
            return [dashes(shaft, width), path]
        }
        path.addLines(between: [at(from, width * 0.3), at(neck, width * 0.75), at(neck, head * 0.5), to,
                                at(neck, -head * 0.5), at(neck, -width * 0.75), at(from, -width * 0.3)])
        path.closeSubpath()
        return [path]
    }

    /// 左上が 0 の描き先に、画像を正しい向きで描く
    static func drawImage(_ ctx: CGContext, _ image: CGImage, in r: CGRect) {
        ctx.saveGState()
        ctx.translateBy(x: r.minX, y: r.maxY)
        ctx.scaleBy(x: 1, y: -1)
        ctx.draw(image, in: CGRect(origin: .zero, size: r.size))
        ctx.restoreGState()
    }

    /// 書き込みの場所を、画像と一緒に右へ 90° × times 回す（番号と文字は立てたまま）
    static func rotate(_ doc: inout MarkDocument, width: Int, height: Int, times: Int) {
        var (w, h) = doc.rotation % 2 == 0 ? (Double(width), Double(height)) : (Double(height), Double(width))
        for _ in 0..<(((times % 4) + 4) % 4) {
            for i in doc.marks.indices {
                var m = doc.marks[i]
                if m.kind == .text {
                    let b = bounds(m, doc.unit)
                    m.x1 += h - b.midY - b.midX
                    m.y1 += b.midX - b.midY
                } else {
                    (m.x1, m.y1) = (h - m.y1, m.x1)
                    (m.x2, m.y2) = (h - m.y2, m.x2)
                }
                doc.marks[i] = m
            }
            (w, h) = (h, w)
            doc.rotation = (doc.rotation + 1) % 4
        }
    }

    /// 画像と書き込みを 1 枚に。はみ出した分だけキャンバスを広げる（まわりは透明）。shadow なら画像にだけ影を付ける
    static func compose(_ original: CGImage, _ doc: MarkDocument, shadow: Bool) -> CGImage? {
        guard let image = ShadowImage.rotated(original, quarterTurns: doc.rotation) else { return nil }
        let useShadow = shadow && !ShadowImage.hasTransparentCorners(image) // もう影が付いている画像には足さない
        guard let base = useShadow ? ShadowImage.render(image) : image else { return nil }
        let offset = useShadow ? ShadowImage.offset(width: image.width, height: image.height) : .zero
        let baseRect = CGRect(x: -offset.x, y: -offset.y, width: CGFloat(base.width), height: CGFloat(base.height))
        var all = baseRect
        for m in doc.marks { all = all.union(bounds(m, doc.unit)) }
        let left = floor(all.minX), top = floor(all.minY)
        let width = Int(ceil(all.maxX) - left), height = Int(ceil(all.maxY) - top)
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        ctx.interpolationQuality = .high
        // 左上が 0 の向きにする
        ctx.translateBy(x: 0, y: CGFloat(height))
        ctx.scaleBy(x: 1, y: -1)
        ctx.translateBy(x: -left, y: -top)
        drawImage(ctx, base, in: baseRect)
        for m in doc.marks { draw(ctx, m, doc.unit) }
        return ctx.makeImage()
    }
}

/// 「名前.hayami.png」：ふつうの PNG（合成した画像）の中に、書き込みと元の画像をしまう。
/// ほかのアプリでは合成した画像として開け、Hayami では書き込みを直せる。
/// コピー・ドラッグでほかのアプリへ渡すときは、しまった分を外す（strip）
nonisolated enum HayamiPNG {
    static let suffix = ".hayami.png"
    private static let type: [UInt8] = Array("haYM".utf8)
    private static let signature: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]

    private static func uint32(_ b: [UInt8], _ at: Int) -> Int {
        Int(b[at]) << 24 | Int(b[at + 1]) << 16 | Int(b[at + 2]) << 8 | Int(b[at + 3])
    }

    private static func bytes(_ v: Int) -> [UInt8] {
        [UInt8((v >> 24) & 0xFF), UInt8((v >> 16) & 0xFF), UInt8((v >> 8) & 0xFF), UInt8(v & 0xFF)]
    }

    /// チャンク（範囲と、独自のものか）を順に
    private static func chunks(_ b: [UInt8]) -> [(range: Range<Int>, ours: Bool)] {
        var list: [(Range<Int>, Bool)] = []
        guard b.count >= 8, Array(b[0..<8]) == signature else { return [] }
        var at = 8
        while at + 12 <= b.count {
            let size = uint32(b, at)
            guard size <= b.count - at - 12 else { break }
            list.append((at..<(at + size + 12), Array(b[(at + 4)..<(at + 8)]) == type))
            at += size + 12
        }
        return list
    }

    /// しまってある書き込みと元の画像。Hayami のファイルでなければ nil
    static func read(_ data: Data) -> (doc: MarkDocument, original: Data)? {
        let b = [UInt8](data)
        guard let chunk = chunks(b).first(where: \.ours) else { return nil }
        let start = chunk.range.lowerBound + 8, end = chunk.range.upperBound - 4
        guard end - start >= 4 else { return nil }
        let length = uint32(b, start)
        guard length <= end - start - 4,
              let doc = try? JSONDecoder().decode(MarkDocument.self, from: Data(b[(start + 4)..<(start + 4 + length)]))
        else { return nil }
        return (doc, Data(b[(start + 4 + length)..<end]))
    }

    static func read(contentsOf url: URL) -> (doc: MarkDocument, original: Data)? {
        guard hasData(url), let data = try? Data(contentsOf: url) else { return nil }
        return read(data)
    }

    /// しまってある分を外した、画像だけの PNG
    static func strip(_ data: Data) -> Data {
        let b = [UInt8](data)
        let ours = chunks(b).filter(\.ours)
        guard !ours.isEmpty else { return data }
        var out: [UInt8] = []
        var at = 0
        for c in ours {
            out += b[at..<c.range.lowerBound]
            at = c.range.upperBound
        }
        out += b[at...]
        return Data(out)
    }

    /// 合成した画像に、書き込みと元の画像をしまった PNG
    static func build(_ composed: CGImage, _ doc: MarkDocument, original: Data) -> Data? {
        let png = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(png, UTType.png.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, composed, nil)
        guard CGImageDestinationFinalize(dest), let json = try? JSONEncoder().encode(doc) else { return nil }
        let b = [UInt8](png as Data)
        guard let end = chunks(b).last?.range.lowerBound else { return nil }  // IEND の前に入れる
        var body = type
        body += bytes(json.count)
        body += [UInt8](json)
        body += [UInt8](original)
        var chunk = bytes(body.count - 4)
        chunk += body
        chunk += bytes(Int(crc(body)))
        var out = Array(b[0..<end])
        out += chunk
        out += b[end...]
        return Data(out)
    }

    private static let crcTable: [UInt32] = (0..<256).map { n in
        var c = UInt32(n)
        for _ in 0..<8 { c = c & 1 != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1 }
        return c
    }

    private static func crc(_ data: [UInt8]) -> UInt32 {
        var c: UInt32 = 0xFFFFFFFF
        for byte in data { c = crcTable[Int((c ^ UInt32(byte)) & 0xFF)] ^ (c >> 8) }
        return c ^ 0xFFFFFFFF
    }

    /// しまってある分があるか。中身は読まずに、見出しだけをたどる
    static func hasData(_ url: URL) -> Bool {
        guard url.pathExtension.lowercased() == "png", let file = try? FileHandle(forReadingFrom: url) else { return false }
        defer { try? file.close() }
        guard let head = try? file.read(upToCount: 8), [UInt8](head) == signature else { return false }
        var offset: UInt64 = 8
        while let header = try? file.read(upToCount: 8), header.count == 8 {
            let b = [UInt8](header)
            if Array(b[4..<8]) == type { return true }
            offset += UInt64(uint32(b, 0)) + 12
            guard (try? file.seek(toOffset: offset)) != nil else { break }
        }
        return false
    }

    /// ほかのアプリへ渡すファイル。Hayami のファイルなら、画像だけにした写しを一時フォルダに作る。
    /// 作れなければ nil（元の画像が入ったまま渡さない）
    static func forSharing(_ url: URL) -> URL? {
        guard hasData(url) else { return url }
        guard let data = try? Data(contentsOf: url) else { return nil }
        let name = url.lastPathComponent.replacingOccurrences(
            of: #"\.hayami(?=( \(\d+\))?\.png$)"#, with: "", options: [.regularExpression, .caseInsensitive])
        // 同じ名前でも混ざらないように、元の場所ごとにフォルダを分ける
        let key = SHA256.hash(data: Data(url.path.utf8)).prefix(6).map { String(format: "%02x", $0) }.joined()
        let dir = FileManager.default.temporaryDirectory.appending(path: "Hayami/\(key)")
        let dest = dir.appending(path: name)
        do {
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            try strip(data).write(to: dest, options: .atomic)
            return dest
        } catch {
            return nil
        }
    }
}
