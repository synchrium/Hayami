//
//  ImageLoader.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AVFoundation
import AppKit
import CoreLocation
import ImageIO
import UniformTypeIdentifiers

/// 元の画像の読み込みと、画像の詳細（EXIF・GPS・PNG の埋め込み情報）
enum ImageLoader {
    /// 大きさはそのままで、EXIF の向きだけ直した画像（スマホの縦の写真も正しい向きに）
    nonisolated static func orientedImage(at url: URL) -> CGImage? {
        guard let source = CGImageSourceCreateWithURL(url as CFURL, nil),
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

    /// 詳細の 1 行
    nonisolated struct Row: Identifiable, Sendable {
        let label: String
        let value: String
        var id: String { label }
    }

    /// 詳細のまとまり（ファイル・撮影・GPS・PNG）
    nonisolated struct Section: Identifiable, Sendable {
        let title: String
        let rows: [Row]
        var id: String { title }
    }

    nonisolated struct Info: Sendable {
        var sections: [Section] = []
        var coordinate: CLLocationCoordinate2D?
    }

    /// ステータスバーの右に出す「1280 × 752・899 KB」（フォルダは「フォルダ」）
    nonisolated static func summary(for url: URL, isFolder: Bool) -> String {
        if isFolder { return String(localized: "フォルダ") }
        var parts: [String] = []
        if let source = CGImageSourceCreateWithURL(url as CFURL, nil),
           let props = CGImageSourceCopyPropertiesAtIndex(source, 0, nil) as? [CFString: Any],
           let w = props[kCGImagePropertyPixelWidth] as? Int, let h = props[kCGImagePropertyPixelHeight] as? Int {
            parts.append("\(w) × \(h)")
        }
        if let size = try? url.resourceValues(forKeys: [.fileSizeKey]).fileSize {
            parts.append(ByteCountFormatter.string(fromByteCount: Int64(size), countStyle: .file))
        }
        return parts.joined(separator: "・")
    }

    /// 動画の長さと画素。VOB の長さは全部読まないと分からないので出さない
    nonisolated static func videoSection(for url: URL) async -> Section? {
        let asset = AVURLAsset(url: url)
        var seconds = (try? await asset.load(.duration))?.seconds
        if seconds == nil { seconds = await FFmpegFallback.duration(url) }
        var rows: [Row] = []
        if let seconds, seconds.isFinite, url.pathExtension.lowercased() != "vob" {
            let s = Int(seconds.rounded())
            let text = s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s / 60 % 60, s % 60)
                                 : String(format: "%d:%02d", s / 60, s % 60)
            rows.append(Row(label: String(localized: "長さ"), value: text))
        }
        if let track = try? await asset.loadTracks(withMediaType: .video).first,
           let size = try? await track.load(.naturalSize) {
            rows.append(Row(label: String(localized: "画素"), value: "\(Int(size.width)) × \(Int(size.height))"))
        }
        return rows.isEmpty ? nil : Section(title: String(localized: "動画"), rows: rows)
    }

    nonisolated static func info(for url: URL) -> Info {
        var info = Info()
        let date = Date.FormatStyle(date: .numeric, time: .standard)

        // フォルダは名前・種類・日付・場所だけ
        if (try? url.resourceValues(forKeys: [.isDirectoryKey]))?.isDirectory == true {
            let values = try? url.resourceValues(forKeys: [.creationDateKey, .contentModificationDateKey, .localizedTypeDescriptionKey])
            var rows = [Row(label: String(localized: "名前"), value: url.lastPathComponent)]
            if let kind = values?.localizedTypeDescription { rows.append(Row(label: String(localized: "種類"), value: kind)) }
            if let created = values?.creationDate {
                rows.append(Row(label: String(localized: "作成日"), value: created.formatted(date)))
            }
            if let modified = values?.contentModificationDate {
                rows.append(Row(label: String(localized: "変更日"), value: modified.formatted(date)))
            }
            rows.append(Row(label: String(localized: "場所"), value: url.deletingLastPathComponent().path))
            info.sections.append(Section(title: String(localized: "フォルダ"), rows: rows))
            return info
        }

        // ファイル
        var file: [Row] = [Row(label: String(localized: "名前"), value: url.lastPathComponent)]
        let values = try? url.resourceValues(forKeys: [.fileSizeKey, .creationDateKey, .contentModificationDateKey, .contentTypeKey])
        if let type = values?.contentType {
            file.append(Row(label: String(localized: "種類"), value: type.localizedDescription ?? type.identifier))
        }
        if let size = values?.fileSize {
            file.append(Row(label: String(localized: "ファイルの大きさ"),
                            value: ByteCountFormatter.string(fromByteCount: Int64(size), countStyle: .file)))
        }

        let source = CGImageSourceCreateWithURL(url as CFURL, nil)
        let props = source.flatMap { CGImageSourceCopyPropertiesAtIndex($0, 0, nil) as? [CFString: Any] } ?? [:]
        if let w = props[kCGImagePropertyPixelWidth] as? Int, let h = props[kCGImagePropertyPixelHeight] as? Int {
            file.append(Row(label: String(localized: "画素"), value: "\(w) × \(h)"))
        }
        if let created = values?.creationDate {
            file.append(Row(label: String(localized: "作成日"), value: created.formatted(date)))
        }
        if let modified = values?.contentModificationDate {
            file.append(Row(label: String(localized: "変更日"), value: modified.formatted(date)))
        }
        file.append(Row(label: String(localized: "場所"), value: url.deletingLastPathComponent().path))
        info.sections.append(Section(title: String(localized: "ファイル"), rows: file))

        // 撮影（カメラ・スマホの写真）
        let exif = props[kCGImagePropertyExifDictionary] as? [CFString: Any] ?? [:]
        let tiff = props[kCGImagePropertyTIFFDictionary] as? [CFString: Any] ?? [:]
        var shot: [Row] = []
        if let taken = exif[kCGImagePropertyExifDateTimeOriginal] as? String {
            shot.append(Row(label: String(localized: "撮影日"), value: taken))
        }
        let camera = [tiff[kCGImagePropertyTIFFMake] as? String, tiff[kCGImagePropertyTIFFModel] as? String]
            .compactMap { $0?.trimmingCharacters(in: .whitespaces) }.joined(separator: " ")
        if !camera.isEmpty { shot.append(Row(label: String(localized: "カメラ"), value: camera)) }
        if let lens = exif[kCGImagePropertyExifLensModel] as? String {
            shot.append(Row(label: String(localized: "レンズ"), value: lens))
        }
        if let f = exif[kCGImagePropertyExifFNumber] as? Double {
            shot.append(Row(label: String(localized: "絞り"), value: "f/\(f.formatted(.number.precision(.fractionLength(0...1))))"))
        }
        if let t = exif[kCGImagePropertyExifExposureTime] as? Double, t > 0 {
            shot.append(Row(label: String(localized: "シャッター"), value: t < 1 ? "1/\(Int((1 / t).rounded())) s" : "\(t) s"))
        }
        if let iso = (exif[kCGImagePropertyExifISOSpeedRatings] as? [Int])?.first {
            shot.append(Row(label: "ISO", value: "\(iso)"))
        }
        if let focal = exif[kCGImagePropertyExifFocalLength] as? Double {
            shot.append(Row(label: String(localized: "焦点距離"), value: "\(focal.formatted(.number.precision(.fractionLength(0...1)))) mm"))
        }
        if let software = tiff[kCGImagePropertyTIFFSoftware] as? String {
            shot.append(Row(label: String(localized: "ソフト"), value: software))
        }
        if !shot.isEmpty { info.sections.append(Section(title: String(localized: "撮影"), rows: shot)) }

        // GPS
        if let gps = props[kCGImagePropertyGPSDictionary] as? [CFString: Any],
           var lat = gps[kCGImagePropertyGPSLatitude] as? Double,
           var lon = gps[kCGImagePropertyGPSLongitude] as? Double {
            if (gps[kCGImagePropertyGPSLatitudeRef] as? String) == "S" { lat = -lat }
            if (gps[kCGImagePropertyGPSLongitudeRef] as? String) == "W" { lon = -lon }
            info.coordinate = CLLocationCoordinate2D(latitude: lat, longitude: lon)
            var rows = [
                Row(label: String(localized: "緯度"), value: lat.formatted(.number.precision(.fractionLength(6)))),
                Row(label: String(localized: "経度"), value: lon.formatted(.number.precision(.fractionLength(6)))),
            ]
            if let alt = gps[kCGImagePropertyGPSAltitude] as? Double {
                rows.append(Row(label: String(localized: "高さ"), value: "\(Int(alt.rounded())) m"))
            }
            info.sections.append(Section(title: "GPS", rows: rows))
        }

        // PNG の埋め込み情報（画像生成 AI の設定など、文字のものだけ）
        if let png = props[kCGImagePropertyPNGDictionary] as? [CFString: Any] {
            let rows = png.compactMap { key, value -> Row? in
                guard let text = value as? String, !text.isEmpty else { return nil }
                return Row(label: key as String, value: text)
            }
            .sorted { $0.label < $1.label }
            // iPhone のスクリーンショットなどのコメント（XMP の UserComment）も出す。Windows と同じ見え方
            var all = rows
            if let comment = exif[kCGImagePropertyExifUserComment] as? String, !comment.isEmpty,
               !all.contains(where: { $0.label == "Comment" }) {
                all.append(Row(label: "Comment", value: comment))
                all.sort { $0.label < $1.label }
            }
            if !all.isEmpty { info.sections.append(Section(title: String(localized: "PNG の情報"), rows: all)) }
        }
        return info
    }
}
