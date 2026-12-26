//
//  FolderModel+Capture.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit

/// 「撮る」：Hayami を隠して macOS の screencapture（⇧⌘4 と同じ。Space で窓に切り替え）を呼び、
/// 撮影の保存先（お気に入りの 0 番）に保存して、そのまま選ぶ。
/// コマンドで撮ると右下の小さな画像が出ないので、撮った瞬間に一覧に出る
extension FolderModel {
    /// 撮った画像の保存先。決めていなければ macOS のスクリーンショットの保存先
    var captureFolder: URL {
        guard let path = captureFolderPath else { return Self.screenshotFolder() }
        return URL(fileURLWithPath: path, isDirectory: true)
    }

    /// 0 のキー：撮影の保存先を開く
    func openCaptureFolder() {
        let url = captureFolder
        guard isDirectory(url) else { showToast(String(localized: "フォルダが見つかりません")); return }
        if folder?.standardizedFileURL.path == url.standardizedFileURL.path { return }
        open(url)
    }

    /// ⇧＋0：選んでいる画像を、撮影の保存先へ移す
    func moveToCaptureFolder() {
        let url = captureFolder
        guard isDirectory(url) else { showToast(String(localized: "フォルダが見つかりません")); return }
        if folder?.standardizedFileURL.path == url.standardizedFileURL.path {
            showToast(String(localized: "いま開いているフォルダです"))
            return
        }
        let urls = targets().map(\.url)
        guard !urls.isEmpty else { return }
        _ = move(urls, into: url)
    }

    /// here（⇧x）なら、撮影の保存先ではなく、いま開いているフォルダに入れる
    func capture(here: Bool = false) {
        guard !isCapturing else { return }
        if here, folder == nil {
            showToast(String(localized: "先にフォルダを開いてください"))
            return
        }
        // 画面収録の許可がないと、ほかのアプリの窓が写らない
        guard CGPreflightScreenCaptureAccess() else {
            CGRequestScreenCaptureAccess()
            showToast(String(localized: "画面収録を許可してから、Hayami を開き直してください"))
            return
        }
        // 撮っている間にフォルダを変えられても、押したときのフォルダに入れる
        let target = here ? folder : nil
        // ⇧x は、いったん一時フォルダに撮ってから入れる（書き込めないフォルダでも、撮ったものをなくさない）
        let destination = here ? FileManager.default.temporaryDirectory : captureFolder
        guard isDirectory(destination) else { showToast(String(localized: "フォルダが見つかりません")); return }

        let stamp = DateFormatter()
        stamp.locale = Locale(identifier: "en_US_POSIX")
        stamp.dateFormat = "yyyy-MM-dd H.mm.ss"
        let name = String(localized: "スクリーンショット") + " " + stamp.string(from: Date()) + ".png"
        let file = Self.uniqueURL(destination.appendingPathComponent(name))

        isCapturing = true
        NSApp.hide(nil)
        Task { @MainActor in
            try? await Task.sleep(for: .milliseconds(250)) // 窓が消えてから撮る
            let process = Process()
            process.executableURL = URL(fileURLWithPath: "/usr/sbin/screencapture")
            process.arguments = ["-i", file.path]
            await withCheckedContinuation { (done: CheckedContinuation<Void, Never>) in
                process.terminationHandler = { _ in done.resume() }
                do { try process.run() } catch {
                    process.terminationHandler = nil
                    done.resume()
                }
            }
            isCapturing = false
            NSApp.unhide(nil)
            NSApp.activate(ignoringOtherApps: true)
            // esc でやめたときは、ファイルができない
            guard FileManager.default.fileExists(atPath: file.path) else { return }
            if let target { place(file, in: target) } else { showCaptured(file) }
        }
    }

    /// 撮ったものを target に入れて選ぶ。入れられなければ撮影の保存先へ
    private func place(_ file: URL, in target: URL) {
        for (dir, isFallback) in [(target, false), (captureFolder, true)] where isDirectory(dir) {
            let to = Self.uniqueURL(dir.appendingPathComponent(file.lastPathComponent))
            guard (try? FileManager.default.moveItem(at: file, to: to)) != nil else { continue }
            record(.captured(to))
            clearTagFilter() // 絞り込みで隠れないように
            showCaptured(to)
            let name = FileManager.default.displayName(atPath: dir.path)
            showToast(isFallback ? String(localized: "書き込めないフォルダなので、撮影の保存先（\(name)）に入れました")
                                 : String(localized: "「\(name)」に入れました"))
            return
        }
        NSWorkspace.shared.activateFileViewerSelecting([file])
        showToast(String(localized: "撮ったものを保存できませんでした"))
    }

    private func showCaptured(_ file: URL) {
        isZoomed = false
        let dir = file.deletingLastPathComponent()
        if folder?.standardizedFileURL.path != dir.standardizedFileURL.path { open(dir) }
        reload { [self] in
            if let item = items.first(where: { $0.url.standardizedFileURL.path == file.standardizedFileURL.path }) {
                selection = item.id
            }
        }
    }

    func isDirectory(_ url: URL) -> Bool {
        var isDir: ObjCBool = false
        return FileManager.default.fileExists(atPath: url.path, isDirectory: &isDir) && isDir.boolValue
    }
}
