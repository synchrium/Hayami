//
//  JPEGCopy.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import CryptoKit
import ImageIO
import UniformTypeIdentifiers

/// HEIC などを JPEG に変える（元のファイルは変えない）。撮影日・カメラ・位置情報などは引き継ぐ
nonisolated enum JPEGCopy {
    struct Result: Sendable {
        /// できた JPEG。だめなら nil
        var url: URL?
        /// もう JPEG だった（変え直すと画質が落ちるので、そのまま）
        var already = false
        var hasGPS = false
        /// 引き継げなかった情報がある（PNG に埋め込まれた文字など）
        var infoLost = false
    }

    static func isJPEG(_ url: URL) -> Bool {
        UTType(filenameExtension: url.pathExtension)?.conforms(to: .jpeg) == true
    }

    /// 同じフォルダに「名前.jpg」で保存（同じ名前があれば「名前 2.jpg」）。上書きはしない
    static func save(_ url: URL) -> Result {
        if isJPEG(url) { return Result(already: true) }
        return make(url) { data in
            let dest = FolderModel.uniqueURL(url.deletingPathExtension().appendingPathExtension("jpg"))
            try data.write(to: dest, options: .withoutOverwriting)
            let tags = PhotoTags.read(url)   // PNG に付けていたタグも
            if !tags.isEmpty { _ = try? PhotoTags.update(dest, add: tags) }
            return dest
        }
    }

    /// 貼り付け用に、一時フォルダに作る。もう JPEG なら元のファイルをそのまま使う
    static func forClipboard(_ url: URL) -> Result {
        if isJPEG(url) { return Result(url: url, already: true) }
        return make(url) { data in
            let key = SHA256.hash(data: Data(url.path.utf8)).prefix(6).map { String(format: "%02x", $0) }.joined()
            let dir = FileManager.default.temporaryDirectory.appending(path: "Hayami/\(key)")
            try FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
            let dest = dir.appending(path: url.deletingPathExtension().lastPathComponent + ".jpg")
            try data.write(to: dest, options: .atomic)
            return dest
        }
    }

    private static func make(_ url: URL, write: (Data) throws -> URL) -> Result {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
              let image = ImageLoader.orientedImage(at: url).flatMap(onWhite) else { return Result() }
        var props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any] ?? [:]
        // 画素はもう正しい向きなので、向きは「そのまま」に、大きさは今の画素に直す
        props[kCGImagePropertyOrientation] = 1
        props[kCGImagePropertyPixelWidth] = nil
        props[kCGImagePropertyPixelHeight] = nil
        if var tiff = props[kCGImagePropertyTIFFDictionary] as? [CFString: Any] {
            tiff[kCGImagePropertyTIFFOrientation] = 1
            props[kCGImagePropertyTIFFDictionary] = tiff
        }
        if var exif = props[kCGImagePropertyExifDictionary] as? [CFString: Any] {
            exif[kCGImagePropertyExifPixelXDimension] = image.width
            exif[kCGImagePropertyExifPixelYDimension] = image.height
            props[kCGImagePropertyExifDictionary] = exif
        }
        let png = props[kCGImagePropertyPNGDictionary] as? [CFString: Any] ?? [:]
        props[kCGImagePropertyPNGDictionary] = nil
        props[kCGImageDestinationLossyCompressionQuality] = 0.92

        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, UTType.jpeg.identifier as CFString, 1, nil) else { return Result() }
        CGImageDestinationAddImage(dest, image, props as CFDictionary)
        guard CGImageDestinationFinalize(dest), let made = try? write(data as Data) else { return Result() }
        // 並び順が元の写真の隣になるように、ファイルの日付もそろえる
        if let old = try? FileManager.default.attributesOfItem(atPath: url.path) {
            try? FileManager.default.setAttributes(old.filter { $0.key == .creationDate || $0.key == .modificationDate }, ofItemAtPath: made.path)
        }
        let gps = props[kCGImagePropertyGPSDictionary] as? [CFString: Any]
        return Result(url: made, hasGPS: gps?[kCGImagePropertyGPSLatitude] != nil,
                      infoLost: png.values.contains { ($0 as? String)?.isEmpty == false })
    }

    /// JPEG は透明を持てないので、透明なところを白に
    private static func onWhite(_ image: CGImage) -> CGImage? {
        if [.none, .noneSkipFirst, .noneSkipLast].contains(image.alphaInfo) { return image }
        let space = image.colorSpace.flatMap { $0.model == .rgb && $0.supportsOutput ? $0 : nil } ?? CGColorSpace(name: CGColorSpace.sRGB)!
        guard let ctx = CGContext(data: nil, width: image.width, height: image.height, bitsPerComponent: 8, bytesPerRow: 0,
                                  space: space, bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return nil }
        let rect = CGRect(x: 0, y: 0, width: image.width, height: image.height)
        ctx.setFillColor(CGColor(red: 1, green: 1, blue: 1, alpha: 1))
        ctx.fill(rect)
        ctx.draw(image, in: rect)
        return ctx.makeImage()
    }
}

extension FolderModel {
    /// JPEG に変えて、同じフォルダに保存、またはファイルとしてコピー（選んでいる全部）
    func makeJPEG(_ item: ImageItem? = nil, copy: Bool) {
        let urls = targets(item).filter { !$0.isFolder && !$0.isVideo }.map(\.url)
        guard !urls.isEmpty else { return }
        showToast(String(localized: "JPEG に変えています…"))
        Task {
            let results = await Task.detached(priority: .userInitiated) {
                // 1 枚ずつ（大きい写真を同時に開くと、メモリをたくさん使う）
                urls.map { url in autoreleasepool { copy ? JPEGCopy.forClipboard(url) : JPEGCopy.save(url) } }
            }.value
            let made = results.compactMap(\.url)
            let failed = results.filter { $0.url == nil && !$0.already }.count
            guard let first = made.first else {
                showToast(failed > 0 ? String(localized: "JPEG に変えられませんでした") : String(localized: "もう JPEG なので、保存しませんでした"))
                return
            }
            if copy, !Clipboard.copyFiles(made) {
                showToast(String(localized: "コピーできませんでした"))
                return
            }
            var text = switch (copy, made.count) {
            case (true, 1): String(localized: "JPEG にしてコピーしました")
            case (true, _): String(localized: "JPEG にして \(made.count) 枚コピーしました")
            case (false, 1): String(localized: "JPEG で保存しました：\(first.lastPathComponent)")
            case (false, _): String(localized: "JPEG で \(made.count) 枚保存しました")
            }
            if failed > 0 { text += String(localized: "（\(failed) 枚は失敗）") }
            if results.contains(where: \.hasGPS) { text += String(localized: "（位置情報も入っています）") }
            if results.contains(where: \.infoLost) { text += String(localized: "（一部の情報は引き継げませんでした）") }
            showToast(text)
        }
    }
}
