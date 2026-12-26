//
//  PhotoTags.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import Foundation

/// 写真（JPEG・PNG）の中のタグ。標準の XMP の dc:subject に入れるので、ほかのソフトからも読める。
/// 画像は作り直さない。ファイルの中の XMP の部分だけを差し替え、残りは 1 バイトも変えない
nonisolated enum PhotoTags {
    enum Failure: Error { case unsupported, broken, tooLarge, changed, notWritable }

    /// 1 枚を書き換えた記録（⌘Z で元のバイト列に戻すため）
    struct Change: Sendable {
        let url: URL
        /// 書く前と書いたあとの XMP（なければ nil）
        let before: Data?
        let after: Data?
        let tags: [String]
    }

    // MARK: - 読む

    /// タグを読む。頭の部分だけを読むので速い。読めない形式・タグなしは空
    static func read(_ url: URL) -> [String] {
        guard let handle = try? FileHandle(forReadingFrom: url) else { return [] }
        defer { try? handle.close() }
        guard let xmp = try? headXMP(handle) else { return [] }
        return (try? tags(in: xmp)) ?? []
    }

    /// 画像の本体が始まる前までをたどって、XMP を探す
    private static func headXMP(_ handle: FileHandle) throws -> Data? {
        func bytes(_ at: UInt64, _ count: Int) throws -> [UInt8] {
            try handle.seek(toOffset: at)
            return [UInt8](try handle.read(upToCount: count) ?? Data())
        }
        let head = try bytes(0, 8)
        if head == pngSignature {
            var at: UInt64 = 8
            for _ in 0..<4096 {
                let h = try bytes(at, 8 + pngKeyword.count)
                guard h.count >= 8 else { return nil }
                let length = Int(be32(h, 0)), type = Array(h[4..<8])
                if type == Array("IDAT".utf8) || type == Array("IEND".utf8) { return nil }
                if type == Array("iTXt".utf8), Array(h[8...]) == pngKeyword, length < 16 << 20 {
                    return try pngText(try bytes(at + 8, length))
                }
                at += UInt64(length) + 12
            }
            return nil
        }
        guard head.count >= 4, head[0] == 0xFF, head[1] == 0xD8 else { return nil }
        var at: UInt64 = 2
        for _ in 0..<4096 {
            let h = try bytes(at, 4 + jpegHeader.count)
            guard h.count >= 4, h[0] == 0xFF else { return nil }
            if h[1] == 0xFF { at += 1; continue }   // 詰めもの
            if h[1] == 0xDA || h[1] == 0xD9 { return nil }
            let length = Int(h[2]) << 8 | Int(h[3])
            guard length >= 2 else { return nil }
            if h[1] == 0xE1, Array(h[4...]) == jpegHeader {
                return Data(try bytes(at + 4 + UInt64(jpegHeader.count), length - 2 - jpegHeader.count))
            }
            at += UInt64(length) + 2
        }
        return nil
    }

    // MARK: - 書く

    /// タグを足す・外す。変わらなければ nil
    static func update(_ url: URL, add: [String] = [], remove: [String] = []) throws -> Change? {
        try rewrite(url) { try edited($0, add: add, remove: remove) }
    }

    /// タグを全部外す。もともとなければ nil
    static func removeAll(_ url: URL) throws -> Change? {
        try rewrite(url) { try edited($0, add: [], remove: $0.map(tags(in:)) ?? []) }
    }

    static func edited(_ old: Data?, add: [String], remove: [String]) throws -> Data? {
        let current = try old.map(tags(in:)) ?? []
        var next = current.filter { !remove.contains($0) }
        for tag in add where !next.contains(tag) { next.append(tag) }
        return next == current ? old : try packet(old, tags: next)
    }

    /// 書いたときの形のままなら、書く前の XMP に戻す（ほかで変わっていたら何もしない）
    static func revert(_ change: Change) throws -> Change? {
        try rewrite(change.url) { old in
            guard old == change.after else { throw Failure.changed }
            return change.before
        }
    }

    private static func rewrite(_ original: URL, _ edit: (Data?) throws -> Data?) throws -> Change? {
        let url = original.resolvingSymlinksInPath()
        let fm = FileManager.default
        guard fm.isWritableFile(atPath: url.path) else { throw Failure.notWritable }
        let stamp = Stamp(url)
        guard let made = try transform([UInt8](try Data(contentsOf: url)), edit) else { return nil }

        // 同じフォルダの隠しファイルに書いてから入れ替える（途中で止まっても、元の写真は壊れない）
        let temp = url.deletingLastPathComponent().appendingPathComponent(".hayami-\(UUID().uuidString).tmp")
        defer { try? fm.removeItem(at: temp) }   // 入れ替えたあとは、もうない
        try Data(made.bytes).write(to: temp, options: .withoutOverwriting)
        guard try [UInt8](Data(contentsOf: temp)) == made.bytes else { throw Failure.broken }
        // 権限・拡張属性・日付も元のまま（日付が変わると、並び順が変わってしまう）
        copyfile(url.path, temp.path, nil, copyfile_flags_t(COPYFILE_METADATA))
        let dates = try fm.attributesOfItem(atPath: url.path).filter { $0.key == .creationDate || $0.key == .modificationDate }
        try fm.setAttributes(dates, ofItemAtPath: temp.path)
        if let handle = try? FileHandle(forWritingTo: temp) { try? handle.synchronize(); try? handle.close() }
        guard stamp != nil, Stamp(url) == stamp else { throw Failure.changed }   // 読んでから今までに、ほかで変わった
        guard rename(temp.path, url.path) == 0 else { throw Failure.notWritable }
        let (old, new) = (made.before, made.after)
        return Change(url: original, before: old, after: new, tags: try new.map(tags(in:)) ?? [])
    }

    /// 中身を書き換えたもの。変わらなければ nil。タグの部分のほかが元と違ってしまうときは失敗にする
    static func transform(_ source: [UInt8], _ edit: (Data?) throws -> Data?) throws -> (bytes: [UInt8], before: Data?, after: Data?)? {
        let file = try Container(source)
        let old = file.xmp, new = try edit(old)
        if new == old { return nil }
        let result = try file.replacing(new)
        // 確かめ：タグの部分を元に戻すと、元のファイルと完全に同じになること
        let check = try Container(result)
        guard check.xmp == new, try check.replacing(old, at: file.xmpRange == nil ? nil : file.xmpRange?.lowerBound) == source
        else { throw Failure.broken }
        return (result, old, new)
    }

    /// タグ（XMP）のほかが同じか。書き込みの元の写真に、あとからタグを付けても同じ写真とみなすため
    static func sameExceptTags(_ a: Data, _ b: Data) -> Bool {
        if a == b { return true }
        guard let x = try? Container([UInt8](a)).replacing(nil), let y = try? Container([UInt8](b)).replacing(nil) else { return false }
        return x == y
    }

    /// ファイルが変わったかの目印（日付を戻しても、変更の時刻 ctime は変わる）
    struct Stamp: Equatable, Sendable {
        let inode: UInt64, size: Int64, seconds: Int, nanoseconds: Int
        /// iCloud などで、中身がまだこの Mac にない（読むとダウンロードが始まる）
        let isDataless: Bool
        init?(_ url: URL) {
            var s = stat()
            guard stat(url.path, &s) == 0 else { return nil }
            inode = UInt64(s.st_ino); size = Int64(s.st_size)
            seconds = s.st_ctimespec.tv_sec; nanoseconds = s.st_ctimespec.tv_nsec
            isDataless = s.st_flags & UInt32(SF_DATALESS) != 0
        }
    }

    // MARK: - ファイルの形（XMP の場所を見つけて、そこだけ差し替える）

    private static let pngSignature: [UInt8] = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]
    private static let pngKeyword = Array("XML:com.adobe.xmp".utf8) + [0]
    private static let jpegHeader = Array("http://ns.adobe.com/xap/1.0/".utf8) + [0]

    private static func be32(_ b: [UInt8], _ at: Int) -> UInt32 {
        UInt32(b[at]) << 24 | UInt32(b[at + 1]) << 16 | UInt32(b[at + 2]) << 8 | UInt32(b[at + 3])
    }
    private static func bytes32(_ v: UInt32) -> [UInt8] { [UInt8(v >> 24), UInt8(v >> 16 & 0xFF), UInt8(v >> 8 & 0xFF), UInt8(v & 0xFF)] }

    /// PNG の iTXt の中身から、文字の部分を取り出す
    private static func pngText(_ body: [UInt8]) throws -> Data {
        var i = pngKeyword.count
        guard body.count >= i + 2 else { throw Failure.broken }
        guard body[i] == 0 else { throw Failure.unsupported }   // 圧縮されたもの
        i += 2
        for _ in 0..<2 {   // 言語と、訳した名前
            guard let end = body[i...].firstIndex(of: 0) else { throw Failure.broken }
            i = end + 1
        }
        return Data(body[i...])
    }

    private struct Container {
        let bytes: [UInt8]
        let isPNG: Bool
        /// XMP の入った区切り全体の場所
        private(set) var xmpRange: Range<Int>?
        private(set) var xmp: Data?
        /// 新しく入れるときの場所
        private var insertAt = 0
        /// 複数の画像が入った JPEG（iPhone の HDR など）の、ほかの画像の場所の表
        private var mpf: Int?

        init(_ b: [UInt8]) throws {
            bytes = b
            isPNG = b.starts(with: PhotoTags.pngSignature)
            if isPNG { try scanPNG() } else { try scanJPEG() }
        }

        private mutating func scanPNG() throws {
            var i = 8, ended = false
            while i + 12 <= bytes.count {
                let length = Int(PhotoTags.be32(bytes, i))
                guard i + 12 + length <= bytes.count else { throw Failure.broken }
                let type = bytes[i + 4..<i + 8]
                if type.elementsEqual("IHDR".utf8) { insertAt = i + 12 + length }
                if type.elementsEqual("iTXt".utf8), bytes[i + 8..<i + 8 + length].starts(with: PhotoTags.pngKeyword) {
                    guard xmp == nil else { throw Failure.unsupported }
                    xmp = try PhotoTags.pngText(Array(bytes[i + 8..<i + 8 + length]))
                    xmpRange = i..<i + 12 + length
                }
                i += 12 + length
                if type.elementsEqual("IEND".utf8) { ended = true; break }
            }
            guard ended, insertAt > 0 else { throw Failure.broken }
        }

        private mutating func scanJPEG() throws {
            guard bytes.count > 4, bytes[0] == 0xFF, bytes[1] == 0xD8 else { throw Failure.unsupported }
            var i = 2, leading = true
            insertAt = 2
            while true {
                guard i + 4 <= bytes.count, bytes[i] == 0xFF else { throw Failure.broken }
                let marker = bytes[i + 1]
                if marker == 0xFF { i += 1; continue }
                if marker == 0xDA { return }   // ここから先は画像の本体
                guard marker != 0xD9, marker != 0x00 else { throw Failure.broken }
                let length = Int(bytes[i + 2]) << 8 | Int(bytes[i + 3]), end = i + 2 + length
                guard length >= 2, end <= bytes.count else { throw Failure.broken }
                let body = bytes[i + 4..<end]
                if marker == 0xE1, body.starts(with: PhotoTags.jpegHeader) {
                    guard xmp == nil else { throw Failure.unsupported }
                    xmp = Data(body.dropFirst(PhotoTags.jpegHeader.count))
                    xmpRange = i..<end
                    leading = false
                } else if marker == 0xE2, body.starts(with: [0x4D, 0x50, 0x46, 0]) {
                    mpf = i + 8
                    leading = false
                } else if leading, marker == 0xE0 || (marker == 0xE1 && body.starts(with: Array("Exif".utf8))) {
                    insertAt = end   // JFIF と EXIF のすぐあと
                } else {
                    leading = false
                }
                i = end
            }
        }

        /// XMP を差し替える（nil なら外す）。at は、外したものを元の場所に戻すとき
        func replacing(_ new: Data?, at place: Int? = nil) throws -> [UInt8] {
            let range = xmpRange ?? (place ?? insertAt)..<(place ?? insertAt)
            var segment: [UInt8] = []
            if let new, isPNG {
                let typed = Array("iTXt".utf8) + PhotoTags.pngKeyword + [0, 0, 0, 0] + new
                segment = PhotoTags.bytes32(UInt32(typed.count - 4)) + typed + PhotoTags.bytes32(PhotoTags.crc32(typed))
            } else if let new {
                let length = 2 + PhotoTags.jpegHeader.count + new.count
                guard length <= 0xFFFF else { throw Failure.tooLarge }
                segment = [0xFF, 0xE1, UInt8(length >> 8), UInt8(length & 0xFF)] + PhotoTags.jpegHeader + new
            }
            var out = [UInt8]()
            out.reserveCapacity(bytes.count + segment.count)
            out += bytes[..<range.lowerBound]
            out += segment
            out += bytes[range.upperBound...]
            if let mpf { try shiftMPF(&out, mpf, by: segment.count - range.count, xmpFirst: range.lowerBound < mpf) }
            return out
        }

        /// 長さが変わった分だけ、ほかの画像の場所の表を直す（表の位置から数えるので、表より後ろで変わったときだけ場所がずれる）
        private func shiftMPF(_ out: inout [UInt8], _ old: Int, by delta: Int, xmpFirst: Bool) throws {
            guard delta != 0 else { return }
            let base = xmpFirst ? old + delta : old
            guard base + 8 <= out.count else { throw Failure.broken }
            let little = out[base] == 0x49
            func get(_ at: Int, _ n: Int) throws -> Int {
                guard at >= 0, at + n <= out.count else { throw Failure.broken }
                return (0..<n).reduce(0) { $0 << 8 | Int(out[at + (little ? n - 1 - $1 : $1)]) }
            }
            func put(_ at: Int, _ v: Int) throws {
                guard v >= 0, v <= 0xFFFF_FFFF else { throw Failure.broken }
                for k in 0..<4 { out[at + (little ? k : 3 - k)] = UInt8(v >> (8 * k) & 0xFF) }
            }
            let ifd = base + (try get(base + 4, 4))
            for n in 0..<(try get(ifd, 2)) {
                let entry = ifd + 2 + n * 12
                guard try get(entry, 2) == 0xB002 else { continue }
                let table = base + (try get(entry + 8, 4))
                for k in 0..<(try get(entry + 4, 4)) / 16 {
                    let size = try get(table + k * 16 + 4, 4), offset = try get(table + k * 16 + 8, 4)
                    if offset == 0 { try put(table + k * 16 + 4, size + delta) }   // 1 枚目（この画像）の大きさ
                    else if !xmpFirst { try put(table + k * 16 + 8, offset + delta) }
                }
            }
        }
    }

    private static let crcTable: [UInt32] = (0..<256).map { n in
        (0..<8).reduce(UInt32(n)) { c, _ in c & 1 == 1 ? 0xEDB8_8320 ^ (c >> 1) : c >> 1 }
    }
    private static func crc32(_ b: [UInt8]) -> UInt32 {
        ~b.reduce(0xFFFF_FFFF as UInt32) { crcTable[Int(($0 ^ UInt32($1)) & 0xFF)] ^ ($0 >> 8) }
    }

    // MARK: - XMP の中のタグ

    private static let rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#"
    private static let dc = "http://purl.org/dc/elements/1.1/"

    private static func parse(_ xmp: Data) throws -> XMLDocument {
        guard let text = String(data: xmp, encoding: .utf8), !text.contains("<!DOCTYPE"), !text.contains("<!ENTITY") else { throw Failure.unsupported }
        // 後ろの詰めもの（空白や 0）は読まない
        let trimmed = text.trimmingCharacters(in: CharacterSet.whitespacesAndNewlines.union(CharacterSet(charactersIn: "\0\u{FEFF}")))
        do { return try XMLDocument(xmlString: trimmed, options: [.nodePreserveAll, .nodeLoadExternalEntitiesNever]) }
        catch { throw Failure.broken }
    }

    private static func descriptions(_ doc: XMLDocument) -> [XMLElement] {
        guard let root = doc.rootElement() else { return [] }
        let top = root.localName == "RDF" ? [root] : root.elements(forLocalName: "RDF", uri: rdf)
        return top.flatMap { $0.elements(forLocalName: "Description", uri: rdf) }
    }

    static func tags(in xmp: Data) throws -> [String] {
        var found: [String] = []
        for subject in descriptions(try parse(xmp)).flatMap({ $0.elements(forLocalName: "subject", uri: dc) }) {
            for list in (subject.children ?? []).compactMap({ $0 as? XMLElement }) {
                for li in list.elements(forLocalName: "li", uri: rdf) {
                    let tag = clean(li.stringValue ?? "")
                    if !tag.isEmpty, !found.contains(tag) { found.append(tag) }
                }
            }
        }
        return found
    }

    /// 前後の空白を取り、改行などを空白にし、文字の形をそろえる（Mac と Windows で同じタグが別のものにならないように）
    static func clean(_ tag: String) -> String {
        let flat = tag.components(separatedBy: .controlCharacters.union(.newlines)).joined(separator: " ")
        return String(flat.precomposedStringWithCanonicalMapping.trimmingCharacters(in: .whitespaces).prefix(100))
    }

    /// タグを入れた XMP。ほかの情報はそのまま残す。タグだけの XMP からタグが全部なくなったら nil（元の「XMP なし」に戻す）
    private static func packet(_ old: Data?, tags: [String]) throws -> Data? {
        func escape(_ s: String) -> String {
            s.replacingOccurrences(of: "&", with: "&amp;").replacingOccurrences(of: "<", with: "&lt;").replacingOccurrences(of: ">", with: "&gt;")
        }
        let list = "<rdf:Bag xmlns:rdf=\"\(rdf)\">" + tags.map { "<rdf:li>\(escape($0))</rdf:li>" }.joined() + "</rdf:Bag>"
        let subject = "<dc:subject xmlns:dc=\"\(dc)\">\(list)</dc:subject>"
        guard let old else {
            return tags.isEmpty ? nil : Data("""
            <?xpacket begin="\u{FEFF}" id="W5M0MpCehiHzreSzNTczkc9d"?><x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="\(rdf)"><rdf:Description rdf:about="">\(subject)</rdf:Description></rdf:RDF></x:xmpmeta><?xpacket end="w"?>
            """.utf8)
        }
        let doc = try parse(old)
        let all = descriptions(doc)
        guard let first = all.first else { throw Failure.unsupported }
        var home = first
        for d in all {
            for s in d.elements(forLocalName: "subject", uri: dc) { s.detach(); home = d }
        }
        if tags.isEmpty {
            let empty = all.allSatisfy { d in
                (d.children ?? []).allSatisfy { $0.kind == .text && ($0.stringValue ?? "").allSatisfy(\.isWhitespace) }
                    && (d.attributes ?? []).allSatisfy { $0.localName == "about" }
            }
            if empty { return nil }
        } else {
            home.addChild(try XMLElement(xmlString: subject))
        }
        let result = Data(doc.xmlString(options: [.nodePreserveAll]).utf8)
        guard try self.tags(in: result) == tags else { throw Failure.broken }
        return result
    }
}
