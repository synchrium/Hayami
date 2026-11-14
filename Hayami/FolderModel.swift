//
//  FolderModel.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import Observation
import UniformTypeIdentifiers

/// 一覧に並べる 1 枚の画像（またはフォルダ）
struct ImageItem: Identifiable, Hashable {
    let url: URL
    let modified: Date
    var isFolder = false
    var id: URL { url }
}

/// パンくずリストの 1 つ
struct Crumb: Identifiable, Hashable {
    let url: URL
    let name: String
    var id: URL { url }
}

/// 外観（システムに合わせる / ライト / ダーク）
enum Appearance: String, CaseIterable, Identifiable {
    case system, light, dark
    var id: String { rawValue }

    var title: LocalizedStringResource {
        switch self {
        case .system: "システムに合わせる"
        case .light: "ライト"
        case .dark: "ダーク"
        }
    }

    /// アプリ全体の見た目に当てる（nil なら macOS の設定に合わせる）
    @MainActor func apply() {
        switch self {
        case .system: NSApp.appearance = nil
        case .light: NSApp.appearance = NSAppearance(named: .aqua)
        case .dark: NSApp.appearance = NSAppearance(named: .darkAqua)
        }
    }
}

/// 並び順（TUI 版 tilev の s / S と同じ 4 つ）
enum SortOrder: String, CaseIterable, Identifiable {
    case newest, oldest, name, nameReversed
    var id: String { rawValue }

    var title: LocalizedStringResource {
        switch self {
        case .newest: "新しい順"
        case .oldest: "古い順"
        case .name: "名前順"
        case .nameReversed: "名前の逆順"
        }
    }

    func sorted(_ items: [ImageItem]) -> [ImageItem] {
        // 名前は Finder と同じ比べ方（「画像2」が「画像10」より前）
        let byName: (ImageItem, ImageItem) -> Bool = {
            $0.url.lastPathComponent.localizedStandardCompare($1.url.lastPathComponent) == .orderedAscending
        }
        // フォルダを先に（Finder と同じ）、その中と画像の中をそれぞれ並び順で
        let sort: ([ImageItem]) -> [ImageItem] = { list in
            switch self {
            case .newest: return list.sorted { $0.modified > $1.modified }
            case .oldest: return list.sorted { $0.modified < $1.modified }
            case .name: return list.sorted(by: byName)
            case .nameReversed: return list.sorted { byName($1, $0) }
            }
        }
        return sort(items.filter(\.isFolder)) + sort(items.filter { !$0.isFolder })
    }
}

/// 開いているフォルダと、その中の画像の一覧
@Observable
final class FolderModel {
    private(set) var folder: URL?
    private(set) var items: [ImageItem] = []
    private(set) var errorMessage: String?
    /// いま見ている 1 枚（拡大・詳細・矢印の起点）。ふつうに選び直すと、選んでいる全部もこの 1 枚になる
    var selection: ImageItem.ID? {
        didSet {
            if selection != oldValue { loadSummary() }
            guard !keepMarks else { return }
            marked = selection.map { [$0] } ?? []
            anchor = selection
        }
    }

    /// 選んでいる全部（⌘ クリック・⇧ クリック・⌘A）。ファイルとパスのコピーはこれが対象
    private(set) var marked: Set<ImageItem.ID> = []
    /// ⇧ で範囲を選ぶときの起点
    private var anchor: ImageItem.ID?
    private var keepMarks = false

    /// タイルの画像の大きさ（スライダー・⌘＋ ⌘− ・z / Z）。次の起動でも覚えておく
    static let tileSizeRange: ClosedRange<Double> = 80...480
    private static let tileSizeSteps: [Double] = [80, 120, 180, 240, 320, 400, 480]
    var tileSize: Double = {
        let saved = UserDefaults.standard.double(forKey: "tileSize")
        return saved > 0 ? min(max(saved, 80), 480) : 180
    }() {
        didSet { UserDefaults.standard.set(tileSize, forKey: "tileSize") }
    }

    /// 決まった段階で大きく / 小さく
    func stepTileSize(larger: Bool) {
        let steps = Self.tileSizeSteps
        if larger {
            tileSize = steps.first { $0 > tileSize + 1 } ?? steps.last!
        } else {
            tileSize = steps.last { $0 < tileSize - 1 } ?? steps.first!
        }
    }

    func resetTileSize() { tileSize = 180 }

    /// 拡大表示しているか（TUI 版の Enter）
    var isZoomed = false

    /// 拡大の倍率と回転（メニューの ⌘R ⌘L からも回せるよう、ここに持つ）
    let zoomState = ZoomState()

    /// 画像だけ（フォルダを除く）
    var images: [ImageItem] { items.filter { !$0.isFolder } }

    /// 詳細（右の欄）を出しているか（TUI 版の i）。次の起動でも覚えておく
    var showInfo: Bool = UserDefaults.standard.bool(forKey: "showInfo") {
        didSet { UserDefaults.standard.set(showInfo, forKey: "showInfo") }
    }

    /// 並び順。次の起動でも覚えておく
    var sortOrder: SortOrder = SortOrder(rawValue: UserDefaults.standard.string(forKey: "sortOrder") ?? "") ?? .newest {
        didSet {
            UserDefaults.standard.set(sortOrder.rawValue, forKey: "sortOrder")
            items = sortOrder.sorted(items)
        }
    }

    /// 並び順を次 / 前へ（s / S）
    func cycleSortOrder(forward: Bool = true) {
        let all = SortOrder.allCases
        let i = all.firstIndex(of: sortOrder) ?? 0
        sortOrder = all[(i + (forward ? 1 : all.count - 1)) % all.count]
        showToast(String(localized: sortOrder.title))
    }

    /// 外観。次の起動でも覚えておく
    var appearance: Appearance = Appearance(rawValue: UserDefaults.standard.string(forKey: "appearance") ?? "") ?? .system {
        didSet {
            UserDefaults.standard.set(appearance.rawValue, forKey: "appearance")
            appearance.apply()
        }
    }

    private static let lastFolderKey = "lastFolder"

    init() {
        // 前回のフォルダ → なければ macOS のスクリーンショットの保存先
        if let path = UserDefaults.standard.string(forKey: Self.lastFolderKey),
           FileManager.default.fileExists(atPath: path) {
            open(URL(fileURLWithPath: path, isDirectory: true))
        } else {
            open(Self.screenshotFolder())
        }
    }

    /// macOS のスクリーンショットの保存先（⇧⌘5 の「オプション」で選んだ場所）。未設定ならデスクトップ
    static func screenshotFolder() -> URL {
        if let location = UserDefaults(suiteName: "com.apple.screencapture")?.string(forKey: "location") {
            let path = (location as NSString).expandingTildeInPath
            var isDir: ObjCBool = false
            if FileManager.default.fileExists(atPath: path, isDirectory: &isDir), isDir.boolValue {
                return URL(fileURLWithPath: path, isDirectory: true)
            }
        }
        return FileManager.default.homeDirectoryForCurrentUser.appendingPathComponent("Desktop", isDirectory: true)
    }

    func open(_ url: URL) {
        folder = url
        selection = nil
        isZoomed = false
        UserDefaults.standard.set(url.path, forKey: Self.lastFolderKey)
        reload()
        // 開いたらすぐキーで動けるよう、先頭の画像を選んでおく
        selection = items.first?.id
        startWatching(url)
    }

    // MARK: - フォルダの見張り

    private var watcher: DispatchSourceFileSystemObject?
    private var pendingReload: Task<Void, Never>?

    /// フォルダの中身が変わったら読み直す（ファイルの追加・削除・名前の変更）
    private func startWatching(_ url: URL) {
        watcher?.cancel()
        watcher = nil
        let fd = Darwin.open(url.path, O_EVTONLY)
        guard fd >= 0 else { return }
        let source = DispatchSource.makeFileSystemObjectSource(
            fileDescriptor: fd, eventMask: [.write, .rename, .delete], queue: .main)
        source.setEventHandler { [weak self] in
            MainActor.assumeIsolated { self?.scheduleReload() }
        }
        source.setCancelHandler { close(fd) }
        source.resume()
        watcher = source
    }

    /// スクショは一時ファイル → 名前の変更の順に何回か変化が来るので、少し待ってから 1 回だけ読み直す
    private func scheduleReload() {
        pendingReload?.cancel()
        pendingReload = Task {
            try? await Task.sleep(for: .milliseconds(300))
            if !Task.isCancelled { reload(selectNew: true) }
        }
    }

    /// フォルダの中の画像を読み直す。selectNew なら、増えた画像のうち一番新しいものを選ぶ
    func reload(selectNew: Bool = false) {
        guard let folder else { return }
        let before = Set(items.map(\.id))
        let keys: [URLResourceKey] = [.contentModificationDateKey, .contentTypeKey, .isRegularFileKey,
                                      .isDirectoryKey, .isPackageKey]
        do {
            let urls = try FileManager.default.contentsOfDirectory(
                at: folder, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles])
            items = sortOrder.sorted(urls.compactMap { url in
                guard let values = try? url.resourceValues(forKeys: Set(keys)) else { return nil }
                // フォルダ（アプリなどのパッケージは Finder と同じくフォルダにしない）
                if values.isDirectory == true, values.isPackage != true {
                    return ImageItem(url: url, modified: values.contentModificationDate ?? .distantPast, isFolder: true)
                }
                guard values.isRegularFile == true,
                      let type = values.contentType, type.conforms(to: .image)
                else { return nil }
                return ImageItem(url: url, modified: values.contentModificationDate ?? .distantPast)
            })
            errorMessage = nil
        } catch {
            items = []
            errorMessage = error.localizedDescription
        }
        // 増えた画像（フォルダは選ばない。撮ったスクショだけ）
        if selectNew, let newest = images.filter({ !before.contains($0.id) }).max(by: { $0.modified < $1.modified }) {
            selection = newest.id
            return
        }
        if let selection, !items.contains(where: { $0.id == selection }) {
            self.selection = nil
            isZoomed = false
        }
        // 消えた画像は選んでいる中からも外す
        let ids = Set(items.map(\.id))
        if !marked.isSubset(of: ids) { marked.formIntersection(ids) }
    }

    // MARK: - 選択と移動

    var selectedItem: ImageItem? {
        guard let selection else { return nil }
        return items.first { $0.id == selection }
    }

    /// 選んでいる画像を拡大する（選んでいなければ先頭の画像）。フォルダなら中に入る
    func zoom() {
        if let item = selectedItem, item.isFolder {
            open(item.url)
            return
        }
        if selection == nil { selection = images.first?.id }
        isZoomed = selection != nil
    }

    // MARK: - フォルダの移動

    /// 1 つ上のフォルダがあるか
    var canGoUp: Bool { folder.map { $0.standardizedFileURL.path != "/" } ?? false }

    /// 1 つ上のフォルダへ（⌘↑・delete）。いままでいたフォルダを選んでおく（続けて別のフォルダに入りやすいように）
    func goUp() {
        guard canGoUp, let folder else { return }
        openCrumb(folder.deletingLastPathComponent())
    }

    /// パンくずリストの名前をクリックしたとき。いままでいた側の子フォルダを選んでおく
    func openCrumb(_ url: URL) {
        guard let from = folder?.standardizedFileURL.path, url.standardizedFileURL.path != from else { return }
        open(url)
        if let child = items.first(where: { item in
            let path = item.url.standardizedFileURL.path
            return item.isFolder && (from == path || from.hasPrefix(path + "/"))
        }) {
            selection = child.id
        }
    }

    /// いまいる場所までの道すじ（Macintosh HD › ユーザ › … › スクリーンショット）
    var breadcrumbs: [Crumb] {
        guard var url = folder?.standardizedFileURL else { return [] }
        var list: [Crumb] = []
        while true {
            list.insert(Crumb(url: url, name: FileManager.default.displayName(atPath: url.path)), at: 0)
            if url.path == "/" { break }
            url = url.deletingLastPathComponent()
        }
        return list
    }

    /// 拡大中に前後の画像へ（フォルダは飛ばす）
    func moveImage(by offset: Int) {
        let list = images
        guard !list.isEmpty else { return }
        guard let i = list.firstIndex(where: { $0.id == selection }) else {
            selection = list.first?.id
            return
        }
        selection = list[min(max(i + offset, 0), list.count - 1)].id
    }

    // MARK: - ステータスバー

    /// 選んでいる画像の「1280 × 752・899 KB」（フォルダは「フォルダ」）
    private(set) var selectedSummary: String?
    private var summaryTask: Task<Void, Never>?

    /// 画像の頭の部分だけを裏で読む（速い）
    private func loadSummary() {
        summaryTask?.cancel()
        selectedSummary = nil
        guard let item = selectedItem else { return }
        summaryTask = Task {
            let text = await Task.detached(priority: .userInitiated) {
                ImageLoader.summary(for: item.url, isFolder: item.isFolder)
            }.value
            if !Task.isCancelled { selectedSummary = text }
        }
    }

    /// 選択を前後に動かす（← → は 1 つ、↑ ↓ は 1 行ぶん）。extend なら ⇧ のように範囲を広げる
    func moveSelection(by offset: Int, extend: Bool = false) {
        guard !items.isEmpty else { return }
        guard let current = items.firstIndex(where: { $0.id == selection }) else {
            selection = items.first?.id
            return
        }
        let next = items[min(max(current + offset, 0), items.count - 1)].id
        if extend { extendSelection(to: next) } else { selection = next }
    }

    /// 先頭 / 最後へ（gg・G・Home・End）。extend なら ⇧ のように範囲を広げる
    func selectEdge(last: Bool, extend: Bool = false) {
        // 拡大中は画像だけ（フォルダは飛ばす）
        let list = isZoomed ? images : items
        guard let edge = last ? list.last?.id : list.first?.id else { return }
        if extend, selection != nil { extendSelection(to: edge) } else { selection = edge }
    }

    /// クリックで選ぶ。⌘ なら 1 枚ずつ足す / 外す、⇧ なら起点からここまで
    func click(_ id: ImageItem.ID) {
        let flags = NSEvent.modifierFlags
        if flags.contains(.command) {
            keepMarks = true
            defer { keepMarks = false }
            if marked.contains(id) {
                marked.remove(id)
                if selection == id { selection = items.first { marked.contains($0.id) }?.id }
            } else {
                marked.insert(id)
                selection = id
            }
            anchor = id
        } else if flags.contains(.shift) {
            extendSelection(to: id)
        } else {
            selection = id
        }
    }

    private func extendSelection(to id: ImageItem.ID) {
        guard let from = items.firstIndex(where: { $0.id == (anchor ?? selection) }),
              let to = items.firstIndex(where: { $0.id == id })
        else { selection = id; return }
        keepMarks = true
        defer { keepMarks = false }
        marked = Set(items[min(from, to)...max(from, to)].map(\.id))
        selection = id
    }

    func selectAll() {
        keepMarks = true
        defer { keepMarks = false }
        marked = Set(items.map(\.id))
        if selection == nil { selection = items.first?.id }
    }

    func clearSelection() { selection = nil }

    func isMarked(_ item: ImageItem) -> Bool { marked.contains(item.id) }

    /// コピーなどの対象。右クリックした画像が選んでいる中にあれば選んでいる全部、なければその 1 枚
    func targets(_ item: ImageItem? = nil) -> [ImageItem] {
        if let item, !marked.contains(item.id) { return [item] }
        let all = items.filter { marked.contains($0.id) }
        if !all.isEmpty { return all }
        return (item ?? selectedItem).map { [$0] } ?? []
    }

    // MARK: - コピー

    /// コピーしたあとに少しだけ出す知らせ
    private(set) var toast: String?
    private var toastTask: Task<Void, Never>?

    private func showToast(_ message: String) {
        toast = message
        toastTask?.cancel()
        toastTask = Task {
            try? await Task.sleep(for: .seconds(1.5))
            if !Task.isCancelled { toast = nil }
        }
    }

    /// 画像そのものは、受け取れるアプリが少ないので 1 枚だけ（右クリックした画像か、いま見ている 1 枚）
    func copyImage(_ item: ImageItem? = nil) {
        guard let item = item ?? selectedItem, !item.isFolder else { return }
        if Clipboard.copyImage(item.url) {
            showToast(String(localized: "画像をコピーしました"))
        } else {
            showToast(String(localized: "画像をコピーできませんでした"))
        }
    }

    func copyFile(_ item: ImageItem? = nil) {
        let targets = targets(item)
        guard !targets.isEmpty else { return }
        Clipboard.copyFiles(targets.map(\.url))
        showToast(targets.count == 1 ? String(localized: "ファイルをコピーしました")
                                     : String(localized: "ファイルを \(targets.count) 個コピーしました"))
    }

    func copyPath(_ item: ImageItem? = nil) {
        let targets = targets(item)
        guard !targets.isEmpty else { return }
        Clipboard.copyPaths(targets.map(\.url))
        showToast(targets.count == 1 ? String(localized: "パスをコピーしました")
                                     : String(localized: "パスを \(targets.count) 個コピーしました"))
    }

    func openInDefaultApp(_ item: ImageItem? = nil) {
        guard let item = item ?? selectedItem else { return }
        NSWorkspace.shared.open(item.url)
    }

    func revealInFinder(_ item: ImageItem? = nil) {
        let targets = targets(item)
        guard !targets.isEmpty else { return }
        NSWorkspace.shared.activateFileViewerSelecting(targets.map(\.url))
    }

    /// フォルダを選ぶ画面を出す
    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.directoryURL = folder
        panel.prompt = String(localized: "開く")
        if panel.runModal() == .OK, let url = panel.url {
            open(url)
        }
    }
}

