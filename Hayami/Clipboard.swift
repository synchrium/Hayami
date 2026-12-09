//
//  Clipboard.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import UniformTypeIdentifiers

/// クリップボードに入れる 3 つの形（TUI 版 tilev の y / Y / c に当たる）
enum Clipboard {
    /// 画像そのもの。ほかのアプリに貼ると画像になる（縮小画像ではなく元の画像）
    @discardableResult
    static func copyImage(_ url: URL) -> Bool {
        guard let png = pngData(for: url) else { return false }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.declareTypes([.png, .tiff], owner: nil)
        pb.setData(png, forType: .png)
        // PNG を受け取れないアプリ向けに TIFF も入れる
        if let tiff = NSBitmapImageRep(data: png)?.tiffRepresentation {
            pb.setData(tiff, forType: .tiff)
        }
        return true
    }

    /// ファイル。Finder に貼ると複製、メール・チャットでは添付になる（Finder の ⌘C と同じ）
    @discardableResult
    static func copyFiles(_ urls: [URL]) -> Bool {
        // Hayami の書き込みは、元の画像などを外した写しを渡す
        let shared = urls.compactMap(HayamiPNG.forSharing)
        guard shared.count == urls.count else { return false }
        let pb = NSPasteboard.general
        pb.clearContents()
        return pb.writeObjects(shared as [NSURL])
    }

    /// パス（Finder の ⌥⌘C と同じ）。何枚かなら 1 行に 1 つ
    static func copyPaths(_ urls: [URL]) {
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.setString(urls.map(\.path).joined(separator: "\n"), forType: .string)
    }

    /// 元の画像を PNG にする。PNG ならそのまま、HEIC・JPEG などは EXIF の向きに合わせて回してから PNG に
    private static func pngData(for url: URL) -> Data? {
        if let type = UTType(filenameExtension: url.pathExtension), type.conforms(to: .png) {
            return (try? Data(contentsOf: url)).map(HayamiPNG.strip)
        }
        guard let image = ImageLoader.orientedImage(at: url) else { return nil }
        return NSBitmapImageRep(cgImage: image).representation(using: .png, properties: [:])
    }
}
