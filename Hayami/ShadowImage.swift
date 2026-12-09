//
//  ShadowImage.swift
//  Hayami
//
//  Created by synchrium on 2026/12/02
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import ImageIO
import UniformTypeIdentifiers

/// スクショに、Mac で窓を撮ったときのような影を付ける（角を丸めて、ぼかした影を下に敷く）。
/// ⇧⌘4 の範囲のスクショにも、あとから付けられる。元のファイルは書き換えない。影のまわりは透明（PNG）。
/// 見た目は Windows 版（ShadowImage.cs）とそろえる
nonisolated enum ShadowImage {
    enum Result {
        case done
        /// 四隅が透明＝もう影が付いている（⇧⌘4 → Space で窓を撮ったスクショなど）。二重に付けない
        case alreadyShadowed
        case failed
    }

    /// 影を付けてクリップボードへ。もう影が付いているものはそのままコピーする
    static func copy(_ url: URL) -> Result {
        if let marked = fromMarkup(url) { return copyImage(marked, shadow: false) ? .done : .failed }
        guard let image = ImageLoader.orientedImage(at: url) else { return .failed }
        if hasTransparentCorners(image) {
            return Clipboard.copyImage(url) ? .alreadyShadowed : .failed
        }
        return copyImage(image, shadow: true) ? .done : .failed
    }

    /// 書き込みのあるファイル（.hayami.png）は、広げた余白ごとではなく、元の画像だけに影を付けて、書き込みを重ね直す。
    /// 書き込みのないふつうの画像なら nil
    private static func fromMarkup(_ url: URL) -> CGImage? {
        guard let own = HayamiPNG.read(contentsOf: url),
              let source = CGImageSourceCreateWithData(own.original as CFData, nil),
              let original = CGImageSourceCreateImageAtIndex(source, 0, nil)
        else { return nil }
        return MarkPainter.compose(original, own.doc, shadow: true)
    }

    /// 影を付けた画像の中で、元の画像の左上が来る場所
    static func offset(width: Int, height: Int) -> CGPoint {
        let scale = min(max(CGFloat(min(width, height)) / 600, 1), 2)
        return CGPoint(x: ceil(30 * scale + 12 * scale + 4), y: ceil(30 * scale - 12 * scale + 4))
    }

    /// 手元の画像（トリミングしたものなど）をクリップボードへ。shadow なら影を付けて
    static func copyImage(_ image: CGImage, shadow: Bool) -> Bool {
        guard let out = shadow ? render(image) : image, let png = pngData(out) else { return false }
        let pb = NSPasteboard.general
        pb.clearContents()
        pb.declareTypes([.png, .tiff], owner: nil)
        pb.setData(png, forType: .png)
        // PNG を受け取れないアプリ向けに TIFF も（Mac のアプリは TIFF でも透明を扱える）
        if let tiff = NSBitmapImageRep(cgImage: out).tiffRepresentation {
            pb.setData(tiff, forType: .tiff)
        }
        return true
    }

    /// 画像を PNG で新しいファイルに保存（同じフォルダの「名前＋suffix.png」、上書きはしない）。保存した場所、失敗したら nil
    static func saveNew(_ image: CGImage, original: URL, suffix: String) -> URL? {
        guard let png = pngData(image) else { return nil }
        let dest = freeName(original, suffix: suffix)
        return (try? png.write(to: dest, options: .withoutOverwriting)) != nil ? dest : nil
    }

    /// 時計回りに 90°×n 回した画像（拡大表示の見るだけの回転と同じ向き）
    static func rotated(_ image: CGImage, quarterTurns n: Int) -> CGImage? {
        let t = ((n % 4) + 4) % 4
        if t == 0 { return image }
        let w = image.width, h = image.height
        let (nw, nh) = t % 2 == 1 ? (h, w) : (w, h)
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: nw, height: nh, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        ctx.interpolationQuality = .high
        // Core Graphics は下が 0。時計回りに回すと、左上の角が右上へ行く
        switch t {
        case 1: ctx.translateBy(x: 0, y: CGFloat(nh)); ctx.rotate(by: -.pi / 2)
        case 2: ctx.translateBy(x: CGFloat(nw), y: CGFloat(nh)); ctx.rotate(by: .pi)
        default: ctx.translateBy(x: CGFloat(nw), y: 0); ctx.rotate(by: .pi / 2)
        }
        ctx.draw(image, in: CGRect(x: 0, y: 0, width: w, height: h))
        return ctx.makeImage()
    }

    /// 影を付けて、同じフォルダに「名前_shadow.png」として保存（同じ名前があれば「名前_shadow (2).png」）。上書きはしない
    static func save(_ url: URL) -> (result: Result, saved: URL?) {
        var shadowed = fromMarkup(url)
        if shadowed == nil {
            guard let image = ImageLoader.orientedImage(at: url) else { return (.failed, nil) }
            if hasTransparentCorners(image) { return (.alreadyShadowed, nil) }
            shadowed = render(image)
        }
        guard let shadowed, let png = pngData(shadowed) else { return (.failed, nil) }
        let dest = freeName(url, suffix: "_shadow")
        // withoutOverwriting：その間に同じ名前ができていたら失敗にする
        guard (try? png.write(to: dest, options: .withoutOverwriting)) != nil else { return (.failed, nil) }
        return (.done, dest)
    }

    /// 同じフォルダの「名前＋suffix.png」。同じ名前があれば「名前＋suffix (2).png」
    private static func freeName(_ url: URL, suffix: String) -> URL {
        let dir = url.deletingLastPathComponent()
        let stem = url.deletingPathExtension().lastPathComponent
        var dest = dir.appending(path: stem + suffix + ".png")
        var n = 2
        while FileManager.default.fileExists(atPath: dest.path) {
            dest = dir.appending(path: "\(stem)\(suffix) (\(n)).png")
            n += 1
        }
        return dest
    }

    /// 影を付けた画像（元の画像は 1:1 のまま、まわりに影の分の透明な余白）。
    /// Retina のスクショ（大きい画像）ほど、影・角の丸み・余白も大きくする
    static func render(_ image: CGImage) -> CGImage? {
        let w = CGFloat(image.width), h = CGFloat(image.height)
        let scale = min(max(min(w, h) / 600, 1), 2)
        let blur = 30 * scale
        let offsetY = 12 * scale
        let radius = 8 * scale
        // 影は下へずれるので、上の余白は少なくてよい（ぼかしの広がり − ずらした分）。左右・下は今までどおり
        let pad = ceil(blur + offsetY + 4)
        let top = ceil(blur - offsetY + 4)
        let width = Int(w + pad * 2), height = Int(h + top + pad)
        guard let space = CGColorSpace(name: CGColorSpace.sRGB),
              let ctx = CGContext(data: nil, width: width, height: height, bitsPerComponent: 8, bytesPerRow: 0, space: space,
                                  bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
        else { return nil }
        ctx.interpolationQuality = .high
        // Core Graphics は下が 0。本体の下に pad、上に top の余白を取り、影だけを下へずらす
        let body = CGRect(x: pad, y: pad, width: w, height: h)
        let path = CGPath(roundedRect: body, cornerWidth: radius, cornerHeight: radius, transform: nil)

        // 影：角丸に切り抜いた画像ごと影を落とす（透明の層にまとめて、その形の影にする）
        ctx.saveGState()
        ctx.setShadow(offset: CGSize(width: 0, height: -offsetY), blur: blur,
                      color: CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 0.45))
        ctx.beginTransparencyLayer(auxiliaryInfo: nil)
        ctx.addPath(path)
        ctx.clip()
        ctx.draw(image, in: body)
        ctx.endTransparencyLayer()
        ctx.restoreGState()

        // 縁にうっすら線（白い画面のスクショでも形がわかるように。Mac の窓の縁と同じ考え方）
        ctx.setStrokeColor(CGColor(srgbRed: 0, green: 0, blue: 0, alpha: 40.0 / 255))
        ctx.setLineWidth(1)
        ctx.addPath(CGPath(roundedRect: body.insetBy(dx: 0.5, dy: 0.5), cornerWidth: radius, cornerHeight: radius, transform: nil))
        ctx.strokePath()
        return ctx.makeImage()
    }

    private static func pngData(_ image: CGImage) -> Data? {
        let data = NSMutableData()
        guard let dest = CGImageDestinationCreateWithData(data, UTType.png.identifier as CFString, 1, nil) else { return nil }
        CGImageDestinationAddImage(dest, image, nil)
        return CGImageDestinationFinalize(dest) ? data as Data : nil
    }

    /// 四隅がどれも（ほぼ）透明か。透明を持たない画像（JPEG・範囲のスクショ）は false
    static func hasTransparentCorners(_ image: CGImage) -> Bool {
        switch image.alphaInfo {
        case .none, .noneSkipFirst, .noneSkipLast: return false
        default: break
        }
        guard image.width >= 2, image.height >= 2 else { return false }
        let corners = [(0, 0), (image.width - 1, 0), (0, image.height - 1), (image.width - 1, image.height - 1)]
        for (x, y) in corners {
            guard let pixel = image.cropping(to: CGRect(x: x, y: y, width: 1, height: 1)) else { return false }
            var rgba = [UInt8](repeating: 0, count: 4)
            let drawn = rgba.withUnsafeMutableBytes { buffer -> Bool in
                guard let ctx = CGContext(data: buffer.baseAddress, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4,
                                          space: CGColorSpace(name: CGColorSpace.sRGB)!,
                                          bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)
                else { return false }
                ctx.draw(pixel, in: CGRect(x: 0, y: 0, width: 1, height: 1))
                return true
            }
            if !drawn || rgba[3] > 16 { return false }
        }
        return true
    }
}
