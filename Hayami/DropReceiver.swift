//
//  DropReceiver.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI
import UniformTypeIdentifiers

/// ドラッグを受け取る。Hayami の中のドラッグはフォルダへの移動（⌥ を押しながらならコピー）、
/// ほかのアプリ（Finder・写真・ブラウザー）からは、ふだんはコピー（元を残す）、⌘ を押しながらなら移動
struct DropReceiver: DropDelegate {
    /// 表示している間に出す、行き先（nil なら出さない）
    struct Hint: Equatable {
        var folder: URL
        var move: Bool
        /// Hayami の中のドラッグ（窓全体の枠は出さず、行き先の名前だけ）
        var inside = false
    }

    static let types: [UTType] = [.fileURL, .image, .movie]

    let model: FolderModel
    let folder: URL?
    /// フォルダのタイル・見出しか（Hayami の中のドラッグは、ここだけで受け取る）
    var isFolderItem = false
    /// 左のお気に入りか（拡大中でも受け取る）
    var isSidebar = false
    @Binding var hint: Hint?
    /// タイルや見出しの枠
    var highlight: (Bool) -> Void = { _ in }

    private var inside: Bool { DragSource.shared.isDragging }
    private var wantsMove: Bool {
        inside ? !NSEvent.modifierFlags.contains(.option) : NSEvent.modifierFlags.contains(.command)
    }

    func validateDrop(info: DropInfo) -> Bool {
        guard folder != nil, isSidebar || !model.isZoomed, model.markup == nil, !model.showFavoritePopup, model.tagPopup == nil else { return false }
        return inside ? isFolderItem : info.hasItemsConforming(to: Self.types)
    }

    func dropEntered(info: DropInfo) {
        highlight(true)
        update()
    }

    func dropUpdated(info: DropInfo) -> DropProposal? {
        update()
        return DropProposal(operation: wantsMove ? .move : .copy)
    }

    func dropExited(info: DropInfo) {
        highlight(false)
        // 先に隣へ入っていたら、そちらの行き先を残す
        if hint?.folder == folder { hint = nil }
    }

    private func update() {
        guard let folder else { return }
        let now = Hint(folder: folder, move: wantsMove, inside: inside)
        if hint != now { hint = now }
    }

    func performDrop(info: DropInfo) -> Bool {
        highlight(false)
        hint = nil
        guard let folder else { return false }
        if isSidebar, !model.isDirectory(folder) {   // つながっていない NAS など
            model.showToast(String(localized: "フォルダが見つかりません"))
            return false
        }
        if inside {
            guard isFolderItem else { return false }
            let urls = DragSource.shared.urls
            if wantsMove { return model.move(urls, into: folder) }
            Task { await model.finishImport(files: urls, made: [], failed: 0, into: folder, move: false) }
            return true
        }
        let providers = info.itemProviders(for: Self.types)
        guard !providers.isEmpty else { return false }
        let move = wantsMove
        Task { await model.receive(providers, into: folder, move: move) }
        return true
    }
}

/// 受け取ったファイルをフォルダに入れる（画面に触らないので、裏で呼べる）。
/// 上書きは絶対にしない。書き終わるまでは一覧に出ない名前にしておき、途中で失敗したら片付ける
nonisolated enum FileImporter {
    struct Result: Sendable {
        var added: [(from: URL, to: URL)] = []
        var already = 0, unsupported = 0, failed = 0
    }

    /// 続けて何回もドロップされたとき、同じ名前を取り合わないように
    private static let naming = NSLock()

    static func run(_ urls: [URL], into folder: URL, move: Bool) -> Result {
        var result = Result()
        let dest = folder.standardizedFileURL.resolvingSymlinksInPath()
        var seen: Set<String> = []
        for url in urls where seen.insert(url.standardizedFileURL.path).inserted {
            guard FileManager.default.fileExists(atPath: url.path) else { result.failed += 1; continue }
            guard isMedia(url) else { result.unsupported += 1; continue }
            if url.standardizedFileURL.deletingLastPathComponent().resolvingSymlinksInPath().path == dest.path {
                result.already += 1
                continue
            }
            do {
                result.added.append((url, try put(url, into: folder, move: move)))
            } catch {
                result.failed += 1 // 読めない・書けない・空きがないなど。ほかのファイルは続ける
            }
        }
        return result
    }

    static func isMedia(_ url: URL) -> Bool {
        guard let values = try? url.resourceValues(forKeys: [.isRegularFileKey, .contentTypeKey]),
              values.isRegularFile == true, let type = values.contentType else { return false }
        return type.conforms(to: .image) || type.conforms(to: .movie)
    }

    private static func put(_ source: URL, into folder: URL, move: Bool) throws -> URL {
        let name = source.lastPathComponent
        // 同じディスクの中の移動は、名前を変えるだけなので一瞬
        if move, sameVolume(source, folder) { return try moveToFreeName(source, folder, name) }
        let part = folder.appendingPathComponent(".hayami-part-\(UUID().uuidString)")
        let target: URL
        do {
            try FileManager.default.copyItem(at: source, to: part)
            target = try moveToFreeName(part, folder, name)
        } catch {
            try? FileManager.default.removeItem(at: part)
            throw error
        }
        // コピーし終えてから元を消す。消せなければ元を残す
        if move { try? FileManager.default.removeItem(at: source) }
        return target
    }

    private static func moveToFreeName(_ source: URL, _ folder: URL, _ name: String) throws -> URL {
        naming.lock()
        defer { naming.unlock() }
        let target = FolderModel.uniqueURL(folder.appendingPathComponent(name))
        try FileManager.default.moveItem(at: source, to: target) // 同じ名前があればエラーになる
        return target
    }

    private static func sameVolume(_ a: URL, _ b: URL) -> Bool {
        let id = { (url: URL) in try? url.resourceValues(forKeys: [.volumeIdentifierKey]).volumeIdentifier as? NSObject }
        guard let x = id(a), let y = id(b) else { return false }
        return x == y
    }

    // MARK: - 渡されたものをファイルにする

    /// Finder などのファイルはその場所を、写真アプリやブラウザーの画像は box に書き出したファイルを返す
    static func file(from provider: NSItemProvider, box: URL) async -> URL? {
        if provider.hasItemConformingToTypeIdentifier(UTType.fileURL.identifier),
           let url = await fileURL(provider) { return url }
        // 元の形（JPEG・HEIC など）を先に。TIFF はブラウザーが作り直したものが多いので後に
        let types = provider.registeredTypeIdentifiers.compactMap { UTType($0) }
            .filter { $0.conforms(to: .image) || $0.conforms(to: .movie) }
        for type in types.filter({ $0 != .tiff }) + types.filter({ $0 == .tiff }) {
            if let url = await saved(provider, type, box) { return url }
        }
        return nil
    }

    private static func fileURL(_ provider: NSItemProvider) async -> URL? {
        await withCheckedContinuation { done in
            _ = provider.loadDataRepresentation(forTypeIdentifier: UTType.fileURL.identifier) { data, _ in
                let url = data.flatMap { URL(dataRepresentation: $0, relativeTo: nil) }
                done.resume(returning: url?.isFileURL == true ? url?.standardizedFileURL : nil)
            }
        }
    }

    private static func saved(_ provider: NSItemProvider, _ type: UTType, _ box: URL) async -> URL? {
        let suggested = provider.suggestedName
        return await withCheckedContinuation { done in
            // 渡されたファイルは、この中を抜けると消えるので、すぐ写す
            _ = provider.loadFileRepresentation(forTypeIdentifier: type.identifier) { url, _ in
                guard let url else { done.resume(returning: nil); return }
                let ext = url.pathExtension.isEmpty ? (type.preferredFilenameExtension ?? "png") : url.pathExtension
                var name = safeName(suggested ?? url.deletingPathExtension().lastPathComponent)
                if UTType(filenameExtension: (name as NSString).pathExtension).map({ $0.conforms(to: .image) || $0.conforms(to: .movie) }) != true {
                    name += ".\(ext)"
                }
                let place = box.appendingPathComponent(UUID().uuidString, isDirectory: true)
                let target = place.appendingPathComponent(name)
                do {
                    try FileManager.default.createDirectory(at: place, withIntermediateDirectories: true)
                    try FileManager.default.copyItem(at: url, to: target)
                    done.resume(returning: target)
                } catch {
                    done.resume(returning: nil)
                }
            }
        }
    }

    /// 渡された名前を、ファイル名だけにする
    static func safeName(_ raw: String) -> String {
        let last = raw.split(separator: "/").last.map(String.init) ?? ""
        let name = String(last.replacingOccurrences(of: ":", with: "_").unicodeScalars.filter { $0.value >= 32 })
            .trimmingCharacters(in: .whitespaces)
        let trimmed = String(name.drop { $0 == "." }) // 先頭の . は隠しファイルになる
        return trimmed.isEmpty ? "image" : String(trimmed.prefix(80))
    }
}

extension FolderModel {
    /// ほかのアプリから渡されたものを folder に入れて、入れたものを選ぶ
    func receive(_ providers: [NSItemProvider], into folder: URL, move: Bool) async {
        showToast(move ? String(localized: "移動しています…") : String(localized: "コピーしています…"))
        let box = FileManager.default.temporaryDirectory
            .appendingPathComponent("Hayami-drop-\(UUID().uuidString)", isDirectory: true)
        defer { try? FileManager.default.removeItem(at: box) }
        var files: [URL] = [], made: [URL] = [], failed = 0
        for provider in providers {
            guard let url = await FileImporter.file(from: provider, box: box) else { failed += 1; continue }
            if url.path.hasPrefix(box.path + "/") { made.append(url) } else { files.append(url) }
        }
        await finishImport(files: files, made: made, failed: failed, into: folder, move: move)
    }

    /// files は元の場所にあるファイル、made は受け取って一時フォルダに書き出したもの（いつもコピー扱い）
    func finishImport(files: [URL], made: [URL], failed: Int, into folder: URL, move: Bool) async {
        let (a, b) = await Task.detached(priority: .userInitiated) {
            (FileImporter.run(files, into: folder, move: move), FileImporter.run(made, into: folder, move: true))
        }.value
        let count = a.added.count + b.added.count
        let left = failed + a.failed + b.failed + a.unsupported + b.unsupported + a.already
        let name = FileManager.default.displayName(atPath: folder.path)
        if count > 0 {
            let copied = b.added + (move ? [] : a.added)
            noteImported(moved: move ? a.added : [], copied: copied.map(\.to))
            var text = switch (count, move && b.added.isEmpty) {
            case (1, true): String(localized: "“\(name)” に移動しました")
            case (1, false): String(localized: "“\(name)” にコピーしました")
            case (_, true): String(localized: "\(count) 個を “\(name)” に移動しました")
            case (_, false): String(localized: "\(count) 個を “\(name)” にコピーしました")
            }
            if left > 0 { text += String(localized: "（\(left) 個は入れませんでした）") }
            showToast(text)
        } else if failed + a.failed + b.failed > 0 {
            showToast(move ? String(localized: "移動できませんでした") : String(localized: "コピーできませんでした"))
        } else if a.unsupported + b.unsupported > 0 {
            showToast(String(localized: "写真と動画だけ入れられます"))
        } else if a.already > 0 {
            showToast(String(localized: "もうこのフォルダにあります"))
        }
    }

    /// いま表示しているフォルダを Finder で開く（O）
    func openFolderInFinder(_ url: URL? = nil) {
        guard let url = url ?? folder else { return }
        guard isDirectory(url) else { showToast(String(localized: "フォルダが見つかりません")); return }
        NSWorkspace.shared.open(url)
    }
}
