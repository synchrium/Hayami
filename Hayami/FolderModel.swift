//
//  FolderModel.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import AVFoundation
import Observation
import UniformTypeIdentifiers

/// 一覧に並べる 1 枚の画像（またはフォルダ）
nonisolated struct ImageItem: Identifiable, Hashable, Sendable {
    let url: URL
    let modified: Date
    var isFolder = false
    var isVideo = false
    /// サブフォルダも出すときの、開いたフォルダからの場所（直下は空）
    var group = ""
    var id: URL { url }
}

/// 一覧に出すもの（すべて / 写真だけ / 動画だけ）。フォルダはいつも出す
nonisolated enum MediaFilter: String, CaseIterable, Identifiable {
    case all, photos, videos
    var id: String { rawValue }
    var title: String {
        switch self {
        case .all: String(localized: "すべて")
        case .photos: String(localized: "写真")
        case .videos: String(localized: "動画")
        }
    }
}

/// 同じフォルダのまとまり（見出し 1 つ分）
struct ItemGroup: Identifiable {
    let name: String
    var items: [ImageItem]
    /// このまとまりのフォルダ（見出しへドロップしたときの移し先）
    let folder: URL
    var id: String { name }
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
nonisolated enum SortOrder: String, CaseIterable, Identifiable {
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
    /// 画面に出しているもの（タグで絞り込んでいれば、その分だけ）
    private(set) var items: [ImageItem] = []
    /// 絞り込む前の全部
    private(set) var allItems: [ImageItem] = []
    private(set) var errorMessage: String?
    /// いま見ている 1 枚（拡大・詳細・矢印の起点）。ふつうに選び直すと、選んでいる全部もこの 1 枚になる
    var selection: ImageItem.ID? {
        didSet {
            // 別の画像へ移ったら、書き込みは保存して終わる
            if let markup, selection != markup.url { endMarkup() }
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
    static let tileSizeSteps: [Double] = [80, 120, 180, 240, 320, 400, 480]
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
    var isZoomed = false {
        didSet { if !isZoomed { endMarkup() } }
    }

    /// 書き込み中（拡大表示で E）
    private(set) var markup: MarkupSession?

    /// 拡大の倍率と回転（メニューの ⌘R ⌘L からも回せるよう、ここに持つ）
    let zoomState = ZoomState()

    /// 写真と動画の切り替え
    var mediaFilter = MediaFilter.all {
        didSet { if mediaFilter != oldValue { reload() } }
    }

    /// サブフォルダの中もまとめて一覧にする
    var includesSubfolders = false {
        didSet {
            guard includesSubfolders != oldValue else { return }
            reload()
            if let folder { startWatching(folder) }
        }
    }
    /// サブフォルダも出すとき、フォルダの見出しで区切る（false なら全部を混ぜて並べる）
    var separatesFolders: Bool = UserDefaults.standard.object(forKey: "separatesFolders") as? Bool ?? true {
        didSet {
            UserDefaults.standard.set(separatesFolders, forKey: "separatesFolders")
            items = arranged(items)
        }
    }
    /// 裏でフォルダを読んでいる
    private(set) var isLoading = false
    private var scanTask: Task<Void, Never>?
    private var treeWatcher: TreeWatcher?
    /// 中に何もないフォルダ
    private(set) var emptyFolders: [ItemGroup] = []
    /// 多すぎて途中でやめた
    private(set) var truncated = false

    /// 拡大で再生している動画（キーから再生・一時停止・送り戻しをする）
    @ObservationIgnored weak var videoPlayer: AVPlayer?

    func togglePlay() {
        guard let videoPlayer else { return }
        if videoPlayer.rate == 0 { videoPlayer.play() } else { videoPlayer.pause() }
    }

    func seekVideo(by seconds: Double) {
        guard let videoPlayer else { return }
        let time = videoPlayer.currentTime() + CMTime(seconds: seconds, preferredTimescale: 600)
        // ちょうど 0 秒だと、最初の 1 枚より前になって黒く映る動画があるので、少し後ろで止める
        videoPlayer.seek(to: max(time, CMTime(seconds: 0.05, preferredTimescale: 600)), toleranceBefore: .zero, toleranceAfter: .zero)
    }

    func videoResumed(at seconds: Double) {
        let s = Int(seconds)
        let time = s >= 3600 ? String(format: "%d:%02d:%02d", s / 3600, s / 60 % 60, s % 60)
                             : String(format: "%d:%02d", s / 60, s % 60)
        showToast(String(localized: "続きから \(time)（0 で最初から）"))
    }

    func restartVideo() {
        guard let videoPlayer else { return }
        videoPlayer.seek(to: .zero)
        videoPlayer.play()
    }

    /// 音量は 10% ずつ。音を消しているときに上下を押すと、音を戻す
    func changeVideoVolume(by step: Float) {
        guard let videoPlayer else { return }
        videoPlayer.isMuted = false
        videoPlayer.volume = min(max((videoPlayer.volume * 10).rounded() / 10 + step, 0), 1)
        VideoSound.save(videoPlayer)
        showToast(String(localized: "音量 \(Int((videoPlayer.volume * 100).rounded()))%"))
    }

    func toggleVideoMute() {
        guard let videoPlayer else { return }
        videoPlayer.isMuted.toggle()
        VideoSound.save(videoPlayer)
        showToast(videoPlayer.isMuted ? String(localized: "音：オフ")
                  : String(localized: "音量 \(Int((videoPlayer.volume * 100).rounded()))%"))
    }

    /// 画像だけ（フォルダを除く）
    var images: [ImageItem] { items.filter { !$0.isFolder } }

    /// 詳細（右の欄）を出しているか（TUI 版の i）。次の起動でも覚えておく
    var showInfo: Bool = UserDefaults.standard.bool(forKey: "showInfo") {
        didSet { UserDefaults.standard.set(showInfo, forKey: "showInfo") }
    }

    /// 左にお気に入りを出しているか（⇧B）と、その幅。次の起動でも覚えておく。はじめは隠しておく
    var showSidebar: Bool = UserDefaults.standard.bool(forKey: "showSidebar") {
        didSet { UserDefaults.standard.set(showSidebar, forKey: "showSidebar") }
    }
    static let sidebarRange: ClosedRange<Double> = 130...360
    var sidebarWidth: Double = {
        let saved = UserDefaults.standard.double(forKey: "sidebarWidth")
        return saved > 0 ? min(max(saved, 130), 360) : 190
    }() {
        didSet { UserDefaults.standard.set(sidebarWidth, forKey: "sidebarWidth") }
    }

    /// 並び順。次の起動でも覚えておく
    var sortOrder: SortOrder = SortOrder(rawValue: UserDefaults.standard.string(forKey: "sortOrder") ?? "") ?? .newest {
        didSet {
            UserDefaults.standard.set(sortOrder.rawValue, forKey: "sortOrder")
            items = arranged(items)
        }
    }

    /// 並び順を次 / 前へ（s / S）
    func cycleSortOrder(forward: Bool = true) {
        let all = SortOrder.allCases
        let i = all.firstIndex(of: sortOrder) ?? 0
        sortOrder = all[(i + (forward ? 1 : all.count - 1)) % all.count]
        showToast(String(localized: sortOrder.title))
    }

    /// 画面の大きさ（詳細の欄・タイルの名前・パスバー・ステータスバーの文字。⌃⌘＋ ⌃⌘− ⌃⌘0）。次の起動でも覚えておく
    static let uiScaleSteps: [Double] = [0.85, 1, 1.15, 1.3, 1.5, 1.75, 2]
    var uiScale: Double = {
        let saved = UserDefaults.standard.double(forKey: "uiScale")
        return saved > 0 ? min(max(saved, 0.85), 2) : 1
    }() {
        didSet { UserDefaults.standard.set(uiScale, forKey: "uiScale") }
    }

    func stepUIScale(larger: Bool) {
        let steps = Self.uiScaleSteps
        uiScale = larger ? (steps.first { $0 > uiScale + 0.001 } ?? steps.last!) : (steps.last { $0 < uiScale - 0.001 } ?? steps.first!)
        showToast(String(localized: "画面の大きさ \(Int((uiScale * 100).rounded()))%"))
    }

    func resetUIScale() {
        uiScale = 1
        showToast(String(localized: "画面の大きさ \(Int((uiScale * 100).rounded()))%"))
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
        // 終了するときも、書き込みは保存する
        NotificationCenter.default.addObserver(forName: NSApplication.willTerminateNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.endMarkup() }
        }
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
        tagPopup = nil
        tagFilter = []
        showsUntagged = false
        tags = [:]
        UserDefaults.standard.set(url.path, forKey: Self.lastFolderKey)
        // 裏で読むときは、前のフォルダの中身を残さない
        if includesSubfolders { items = []; allItems = [] }
        reload { [self] in
            // 開いたらすぐキーで動けるよう、先頭の画像を選んでおく
            if selection == nil { selection = items.first?.id }
        }
        startWatching(url)
    }

    // MARK: - フォルダの見張り

    private var watcher: DispatchSourceFileSystemObject?
    private var pendingReload: Task<Void, Never>?

    /// フォルダの中身が変わったら読み直す（ファイルの追加・削除・名前の変更）
    private func startWatching(_ url: URL) {
        watcher?.cancel()
        watcher = nil
        treeWatcher = nil
        // サブフォルダも出しているときは、下の階層の変化も見る
        if includesSubfolders {
            treeWatcher = TreeWatcher(url) { [weak self] in
                MainActor.assumeIsolated { self?.scheduleReload() }
            }
            return
        }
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

    private nonisolated static let keys: [URLResourceKey] = [
        .contentModificationDateKey, .contentTypeKey, .isRegularFileKey, .isDirectoryKey, .isPackageKey]

    private struct Listing: Sendable {
        var items: [ImageItem] = []
        var truncated = false
        var error: String?
        /// 中に何もないフォルダ（サブフォルダも出すときの、空の見出し）
        var empty: [ItemGroup] = []
    }

    /// フォルダの中の画像を読み直す。selectNew なら、増えた画像のうち一番新しいものを選ぶ。
    /// サブフォルダも出すときは裏で読み、終わってから then を呼ぶ（それ以外はその場で）
    func reload(selectNew: Bool = false, then: (() -> Void)? = nil) {
        guard let folder else { return }
        scanTask?.cancel()
        let filter = mediaFilter, flat = includesSubfolders
        guard flat else {
            isLoading = false
            apply(Self.listing(folder, filter: filter, flat: false), selectNew: selectNew)
            then?()
            return
        }
        isLoading = true
        scanTask = Task {
            let work = Task.detached(priority: .userInitiated) { Self.listing(folder, filter: filter, flat: true) }
            let result = await withTaskCancellationHandler { await work.value } onCancel: { work.cancel() }
            // あとから別の読み直しが始まっていたら、そちらに任せる
            guard !Task.isCancelled else { return }
            isLoading = false
            apply(result, selectNew: selectNew)
            then?()
        }
    }

    private func apply(_ listing: Listing, selectNew: Bool) {
        let before = Set(allItems.map(\.id))
        allItems = trashing.isEmpty ? listing.items : listing.items.filter { !trashing.contains($0.id) }
        readNewTagsIfFiltering()
        items = arranged(filtered(allItems))
        loadTags()
        emptyFolders = listing.empty
        truncated = listing.truncated
        errorMessage = listing.error
        // 増えた画像（フォルダは選ばない。撮ったスクショだけ）
        if selectNew, markup == nil,
           let newest = images.filter({ !before.contains($0.id) }).max(by: { $0.modified < $1.modified }) {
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

    /// 並び順に並べる。見出しで区切るときは、フォルダ順（名前）→ その中を並び順
    private func arranged(_ list: [ImageItem]) -> [ImageItem] {
        guard includesSubfolders, separatesFolders else { return sortOrder.sorted(list) }
        let byGroup = Dictionary(grouping: list, by: \.group)
        return byGroup.keys.sorted { $0.localizedStandardCompare($1) == .orderedAscending }
            .flatMap { sortOrder.sorted(byGroup[$0]!) }
    }

    private nonisolated static func listing(_ folder: URL, filter: MediaFilter, flat: Bool) -> Listing {
        var result = Listing()
        do {
            // 開いたフォルダが読めないときはここでエラーになる
            let urls = try FileManager.default.contentsOfDirectory(
                at: folder, includingPropertiesForKeys: keys, options: [.skipsHiddenFiles])
            guard flat else {
                result.items = urls.compactMap { item(for: $0, filter: filter, withFolders: true) }
                return result
            }
        } catch {
            result.error = error.localizedDescription
            return result
        }
        // サブフォルダの中も集める。写真ライブラリなどのパッケージの中は見ない
        guard let walker = FileManager.default.enumerator(
            at: folder, includingPropertiesForKeys: keys,
            options: [.skipsHiddenFiles, .skipsPackageDescendants]) else { return result }
        var seen = 0
        while let url = walker.nextObject() as? URL {
            if Task.isCancelled { break }
            seen += 1
            // 大きすぎるフォルダは途中でやめる
            if result.items.count >= 5000 || seen > 50000 { result.truncated = true; break }
            if isCompanionFolder(url) { walker.skipDescendants(); continue }
            if isEmptyFolder(url, keys: keys) {
                let name = url.pathComponents.suffix(walker.level).joined(separator: " / ")
                result.empty.append(ItemGroup(name: name, items: [], folder: url))
                continue
            }
            guard var found = item(for: url, filter: filter, withFolders: false) else { continue }
            found.group = url.deletingLastPathComponent().pathComponents.suffix(walker.level - 1).joined(separator: " / ")
            result.items.append(found)
        }
        return result
    }

    /// 中に何もないフォルダ（隠しファイルは数えない。サブフォルダだけがある途中の階層は空ではない）
    private nonisolated static func isEmptyFolder(_ url: URL, keys: [URLResourceKey]) -> Bool {
        guard let values = try? url.resourceValues(forKeys: Set(keys)),
              values.isDirectory == true, values.isPackage != true else { return false }
        let inside = try? FileManager.default.contentsOfDirectory(
            at: url, includingPropertiesForKeys: nil, options: [.skipsHiddenFiles])
        return inside?.isEmpty == true
    }

    /// 動画の横にある「名前.mpg.files」（編集ソフトが作るサムネイル置き場）か
    private nonisolated static func isCompanionFolder(_ url: URL) -> Bool {
        guard url.pathExtension == "files" else { return false }
        let video = url.deletingPathExtension()
        return UTType(filenameExtension: video.pathExtension)?.conforms(to: .movie) == true
            && FileManager.default.fileExists(atPath: video.path)
    }

    private nonisolated static func item(for url: URL, filter: MediaFilter, withFolders: Bool) -> ImageItem? {
        guard let values = try? url.resourceValues(forKeys: Set(keys)) else { return nil }
        let modified = values.contentModificationDate ?? .distantPast
        // フォルダ（アプリなどのパッケージは Finder と同じくフォルダにしない）
        if values.isDirectory == true, values.isPackage != true {
            return withFolders && !isCompanionFolder(url) ? ImageItem(url: url, modified: modified, isFolder: true) : nil
        }
        guard values.isRegularFile == true, let type = values.contentType else { return nil }
        // DVD のメニュー用のファイルは出さない
        if url.lastPathComponent.uppercased() == "VIDEO_TS.VOB" { return nil }
        let isVideo = type.conforms(to: .movie)
        guard isVideo || type.conforms(to: .image),
              filter != (isVideo ? .photos : .videos)
        else { return nil }
        return ImageItem(url: url, modified: modified, isVideo: isVideo)
    }

    /// 並んでいる順のまま、見出しごとに分ける
    var groups: [ItemGroup] {
        if includesSubfolders, !separatesFolders {
            return items.isEmpty ? [] : [ItemGroup(name: "", items: items, folder: folder ?? items[0].url.deletingLastPathComponent())]
        }
        var result: [ItemGroup] = []
        for item in items {
            if result.last?.name == item.group { result[result.count - 1].items.append(item) }
            else { result.append(ItemGroup(name: item.group, items: [item], folder: item.url.deletingLastPathComponent())) }
        }
        // 空のフォルダも見出しを出す（「写真」「動画」で絞っているときは出さない）
        if includesSubfolders, mediaFilter == .all, !isTagFiltering, !emptyFolders.isEmpty {
            result = (result + emptyFolders).sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        }
        return result
    }

    /// 見出しがあるときの ↑ ↓（見出しごとに行が折り返すので、行と列で動く）
    func moveRow(down: Bool, columns: Int, extend: Bool) {
        let rows = groups.flatMap { group in
            stride(from: 0, to: group.items.count, by: columns).map {
                Array(group.items[$0 ..< min($0 + columns, group.items.count)])
            }
        }
        guard let r = rows.firstIndex(where: { $0.contains { $0.id == selection } }),
              let c = rows[r].firstIndex(where: { $0.id == selection })
        else { selection = items.first?.id; return }
        let target = rows[min(max(r + (down ? 1 : -1), 0), rows.count - 1)]
        let next = target[min(c, target.count - 1)].id
        if extend { extendSelection(to: next) } else { selection = next }
    }

    // MARK: - タグ（FolderModel+Tags.swift）

    /// 写真ごとのタグ（裏で読む）
    var tags: [URL: [String]] = [:]
    /// 絞り込んでいるタグ（全部付いている写真だけを出す）
    var tagFilter: Set<String> = []
    /// タグのない写真だけ
    var showsUntagged = false
    /// タグを付ける窓
    var tagPopup: TagPopup?
    @ObservationIgnored var tagLoad: Task<Void, Never>?
    /// 窓ごとの、JPEG に変え終わったもの（変えている間に窓を閉じても、もう一度変えないように）
    @ObservationIgnored var tagConverted: (popup: UUID, created: [URL])?
    /// 書き換えは 1 つずつ順番に
    @ObservationIgnored var tagWork: Task<Void, Never>?

    /// 絞り込みをかけ直す。選んでいた写真が見えなくなったら、次（なければ前）を選ぶ
    func refilter() {
        let before = items
        items = arranged(filtered(allItems))
        let ids = Set(items.map(\.id))
        if let selection, !ids.contains(selection) {
            let at = before.firstIndex { $0.id == selection } ?? 0
            let next = before.dropFirst(at).first { ids.contains($0.id) } ?? before.prefix(at).last { ids.contains($0.id) }
            self.selection = next?.id
            if next == nil || next?.isFolder == true { isZoomed = false }
        }
        if !marked.isSubset(of: ids) { marked.formIntersection(ids) }
    }

    /// いくつかをまとめて選ぶ
    func select(_ urls: Set<URL>) {
        let found = items.filter { urls.contains($0.url) }
        guard let first = found.first else { return }
        selection = first.id
        keepMarks = true
        marked = Set(found.map(\.id))
        keepMarks = false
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

    // MARK: - お気に入りのフォルダ

    /// お気に入りのフォルダ（☆ のメニュー・1〜9 のキー）。次の起動でも覚えておく。はじめはスクショのフォルダだけ
    private(set) var favorites: [URL] = {
        guard let paths = UserDefaults.standard.stringArray(forKey: "favorites") else {
            return [FolderModel.screenshotFolder()]
        }
        return paths.map { URL(fileURLWithPath: $0, isDirectory: true) }
    }() {
        didSet { UserDefaults.standard.set(favorites.map(\.path), forKey: "favorites") }
    }

    private static func samePath(_ a: URL, _ b: URL) -> Bool {
        a.standardizedFileURL.path == b.standardizedFileURL.path
    }

    /// いまのフォルダがお気に入りに入っているか（☆ を塗りつぶす）
    var isFavorite: Bool {
        guard let folder else { return false }
        return favorites.contains { Self.samePath($0, folder) }
    }

    /// いまのフォルダをお気に入りに足す / 外す（⌘D）
    func toggleFavorite() {
        guard let folder else { return }
        let name = FileManager.default.displayName(atPath: folder.path)
        if isFavorite {
            favorites.removeAll { Self.samePath($0, folder) }
            showToast(String(localized: "“\(name)” をお気に入りから外しました"))
        } else {
            favorites.append(folder)
            showToast(String(localized: "“\(name)” をお気に入りに追加しました"))
        }
    }

    /// お気に入りのフォルダを開く（☆ のメニュー・1〜9 のキー）
    func openFavorite(at index: Int) {
        guard favorites.indices.contains(index) else { return }
        let url = favorites[index]
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: url.path, isDirectory: &isDir), isDir.boolValue else {
            showToast(String(localized: "フォルダが見つかりません"))
            return
        }
        if let folder, Self.samePath(folder, url) { return }
        open(url)
    }

    /// ⇧＋1〜9：選んでいる画像を、その番号のお気に入りのフォルダへ移す（⌘Z で戻せる。見ながら振り分ける）
    func moveToFavorite(at index: Int) {
        guard favorites.indices.contains(index) else {
            showToast(String(localized: "お気に入りの \(index + 1) 番はまだありません"))
            return
        }
        let destination = favorites[index]
        var isDir: ObjCBool = false
        guard FileManager.default.fileExists(atPath: destination.path, isDirectory: &isDir), isDir.boolValue else {
            showToast(String(localized: "フォルダが見つかりません"))
            return
        }
        if let folder, Self.samePath(folder, destination) {
            showToast(String(localized: "いま開いているフォルダです"))
            return
        }
        let urls = targets().map(\.url)
        guard !urls.isEmpty else { return }
        _ = move(urls, into: destination)
    }

    /// メニューに出す名前（1〜9 の番号つき）
    /// フォルダの名前だけ（番号なし）
    func favoriteName(at index: Int) -> String {
        FileManager.default.displayName(atPath: favorites[index].path)
    }

    /// 設定の窓の「お気に入り」タブ：ドラッグで並べ替える（番号 1〜9 は並べた順に振り直される）
    func moveFavorites(from source: IndexSet, to destination: Int) {
        // Array.move は SwiftUI のものなので、ここでは自分で並べ替える
        let moving = source.map { favorites[$0] }
        var rest = favorites
        for i in source.sorted(by: >) { rest.remove(at: i) }
        let insertAt = destination - source.filter { $0 < destination }.count
        rest.insert(contentsOf: moving, at: insertAt)
        favorites = rest
    }

    /// 設定の窓の ↑ ↓ のボタン。動かした先の番号を返す
    @discardableResult
    func moveFavorite(at index: Int, by offset: Int) -> Int {
        let target = index + offset
        guard favorites.indices.contains(index), favorites.indices.contains(target) else { return index }
        favorites.swapAt(index, target)
        return target
    }

    /// 設定の窓の − のボタン（フォルダは消さない。お気に入りから外すだけ）
    func removeFavorite(at index: Int) {
        guard favorites.indices.contains(index) else { return }
        let name = favoriteName(at: index)
        favorites.remove(at: index)
        showToast(String(localized: "“\(name)” をお気に入りから外しました"))
    }

    /// 「撮る」で撮った画像の保存先（お気に入りの 0 番。nil なら macOS の保存先）
    var captureFolderPath: String? = UserDefaults.standard.string(forKey: "captureFolder") {
        didSet { UserDefaults.standard.set(captureFolderPath, forKey: "captureFolder") }
    }
    var isCapturing = false
    /// お気に入りの一覧（b）
    var showFavoritePopup = false
    var favoriteFilter = ""
    var isFavoriteFiltering = false
    var favoriteIndex = 0

    /// 設定の窓で開くタブ（⭐ のメニューの「お気に入りを並べ替える…」から開くとき）
    var settingsTab: SettingsTab = .appearance

    /// 設定のシートを出しているか（⌘,）
    var showSettings = false

    func favoriteTitle(at index: Int) -> String {
        let name = FileManager.default.displayName(atPath: favorites[index].path)
        return index < 9 ? "\(index + 1)　\(name)" : name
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
        guard markup == nil else { return }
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
    // MARK: - 新しい版のお知らせ（Soroe と同じ部品 UpdateCheck）

    /// 出ている新しい版（窓の上の帯に出す）
    var update: UpdateInfo?

    /// 新しい版を確かめる（1 日 1 回）。メニューの「Hayami」でオン・オフ
    var checkUpdates: Bool = UserDefaults.standard.object(forKey: "checkUpdates") as? Bool ?? true {
        didSet { UserDefaults.standard.set(checkUpdates, forKey: "checkUpdates") }
    }

    /// 設定がオンで、前に確かめてから 1 日たっていれば GitHub に聞く。
    /// force は「今すぐ確かめる」（1 日たっていなくても・知らせないにした版でも聞き、結果を知らせる）
    func checkForUpdate(force: Bool = false) async {
        let d = UserDefaults.standard
        if let test = ProcessInfo.processInfo.environment["HAYAMI_UPDATE_TEST"], !test.isEmpty {   // 見た目を確かめるとき
            update = UpdateInfo(version: test, url: URL(string: "https://github.com/synchrium/Hayami/releases")!)
            return
        }
        guard force || (checkUpdates && UpdateCheck.isDue(lastChecked: d.object(forKey: "updateCheckedAt") as? Date)) else { return }
        let current = Bundle.main.object(forInfoDictionaryKey: "CFBundleShortVersionString") as? String ?? "0"
        let found = await UpdateCheck.fetch(owner: "synchrium", repo: "Hayami", appName: "Hayami", current: current)
        d.set(Date(), forKey: "updateCheckedAt")
        if let found, force || found.version != d.string(forKey: "skippedVersion") {
            update = found
        } else if force {
            showToast(String(localized: "いまの版がいちばん新しい版です（または GitHub につながりませんでした）"))
        }
    }

    /// 「この版は知らせない」
    func skipUpdate() {
        if let v = update?.version { UserDefaults.standard.set(v, forKey: "skippedVersion") }
        update = nil
    }

    private(set) var toast: String?
    private var toastTask: Task<Void, Never>?

    /// stays：終わるまで出しておく（次の知らせで入れ替わる）
    func showToast(_ message: String, stays: Bool = false) {
        toast = message
        toastTask?.cancel()
        if stays { return }
        toastTask = Task {
            try? await Task.sleep(for: .seconds(1.5))
            if !Task.isCancelled { toast = nil }
        }
    }

    /// 画像そのものは、受け取れるアプリが少ないので 1 枚だけ（右クリックした画像か、いま見ている 1 枚）
    func copyImage(_ item: ImageItem? = nil) {
        // 動画は画像としてコピーできないので、ファイルをコピー
        if let video = item ?? selectedItem, video.isVideo { copyFile(video); return }
        if item == nil, markup != nil { copyMarkup(shadow: false); return }
        // トリミング中の ⌘C は、切り取った分を
        if item == nil, isZoomed, zoomState.cropping { copyCrop(shadow: false); return }
        guard let item = item ?? selectedItem, !item.isFolder else { return }
        if Clipboard.copyImage(item.url) {
            showToast(String(localized: "画像をコピーしました"))
        } else {
            showToast(String(localized: "画像をコピーできませんでした"))
        }
    }

    /// 影を付けてコピー（画像そのものと同じく 1 枚だけ）。⇧⌘4 の範囲のスクショにも Mac の窓のような影
    func copyImageWithShadow(_ item: ImageItem? = nil) {
        // 動画は画像としてコピーできないので、ファイルをコピー
        if let video = item ?? selectedItem, video.isVideo { copyFile(video); return }
        if item == nil, markup != nil { copyMarkup(shadow: true); return }
        // トリミング中の ⌃⌘C は、切り取った分に影を付けて
        if item == nil, isZoomed, zoomState.cropping { copyCrop(shadow: true); return }
        guard let item = item ?? selectedItem, !item.isFolder else { return }
        switch ShadowImage.copy(item.url) {
        case .done: showToast(String(localized: "影を付けてコピーしました"))
        case .alreadyShadowed: showToast(String(localized: "もう影が付いているので、そのままコピーしました"))
        case .failed: showToast(String(localized: "影を付けられませんでした"))
        }
    }

    /// 影を付けて保存（選んでいる全部。同じフォルダに「名前_shadow.png」、元のファイルはそのまま）
    func saveWithShadow(_ item: ImageItem? = nil) {
        let targets = targets(item).filter { !$0.isFolder && !$0.isVideo }
        guard !targets.isEmpty else { return }
        var saved = 0, skipped = 0
        var last: URL?
        for target in targets {
            let (result, url) = ShadowImage.save(target.url)
            switch result {
            case .done: saved += 1; last = url
            case .alreadyShadowed: skipped += 1
            case .failed: break
            }
        }
        let failed = targets.count - saved - skipped
        if saved == 1, targets.count == 1, let last {
            showToast(String(localized: "影を付けて保存しました：\(last.lastPathComponent)"))
        } else if saved > 0 {
            showToast(String(localized: "影を付けて \(saved) 枚保存しました")
                      + (failed > 0 ? String(localized: "（\(failed) 枚は失敗）") : ""))
        } else if skipped > 0, failed == 0 {
            showToast(String(localized: "もう影が付いているので、保存しませんでした"))
        } else {
            showToast(String(localized: "影を付けられませんでした"))
        }
    }

    // MARK: - トリミング（拡大表示。元のファイルは変えない）

    /// 枠の範囲を切り取った画像（見えている向きのまま）。トリミング中でなければ nil
    private func croppedImage() -> CGImage? {
        guard zoomState.cropping, let item = selectedItem, !item.isFolder,
              let image = ImageLoader.orientedImage(at: item.url),
              let shown = ShadowImage.rotated(image, quarterTurns: zoomState.rotation)
        else { return nil }
        let f = zoomState.crop
        let w = CGFloat(shown.width), h = CGFloat(shown.height)
        let x = min(max((f.minX * w).rounded(), 0), w - 1)
        let y = min(max((f.minY * h).rounded(), 0), h - 1)
        let cw = min(max((f.width * w).rounded(), 1), w - x)
        let ch = min(max((f.height * h).rounded(), 1), h - y)
        // cropping(to:) は左上が 0（拡大表示の枠と同じ向き）
        return shown.cropping(to: CGRect(x: x, y: y, width: cw, height: ch))
    }

    /// 切り取ってコピー（shadow なら影も）。枠はそのまま（続けてコピー・調整できるように。やめるのは esc）
    func copyCrop(shadow: Bool) {
        guard let image = croppedImage(), ShadowImage.copyImage(image, shadow: shadow) else {
            showToast(String(localized: "コピーできませんでした"))
            return
        }
        showToast(shadow ? String(localized: "切り取って影を付けてコピーしました") : String(localized: "切り取ってコピーしました"))
    }

    /// 切り取って保存（「名前_crop.png」、shadow なら影も付けて「名前_crop_shadow.png」）。枠はそのまま
    func saveCrop(shadow: Bool) {
        if markup != nil { saveMarkup(shadow: shadow); return }
        guard let item = selectedItem, let image = croppedImage(),
              let out = shadow ? ShadowImage.render(image) : image,
              let saved = ShadowImage.saveNew(out, original: item.url, suffix: shadow ? "_crop_shadow" : "_crop")
        else {
            showToast(String(localized: "保存できませんでした"))
            return
        }
        showToast(String(localized: "切り取って保存しました：\(saved.lastPathComponent)"))
    }

    func copyFile(_ item: ImageItem? = nil) {
        let targets = targets(item)
        guard !targets.isEmpty else { return }
        guard Clipboard.copyFiles(targets.map(\.url)) else {
            showToast(String(localized: "コピーできませんでした"))
            return
        }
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

    // MARK: - 書き込み（元のファイルは変えない。横の「名前.hayami.png」に残す）

    func startMarkup() {
        guard isZoomed, markup == nil, let item = selectedItem, !item.isFolder, !item.isVideo else { return }
        zoomState.endCrop()
        guard let session = MarkupSession(url: item.url, rotation: zoomState.rotation) else {
            showToast(String(localized: "画像を開けません"))
            return
        }
        markup = session
    }

    /// 書き込みを終える。直していれば保存する。showSaved なら、保存した画像を表示する
    func endMarkup(showSaved: Bool = false) {
        guard let session = markup else { return }
        markup = nil
        if session.dirty {
            if session.save() {
                showToast(String(localized: "保存しました：\(session.target.lastPathComponent)"))
            } else {
                let alert = NSAlert()
                alert.messageText = session.saveToPictures()
                    ? String(localized: "元のフォルダに保存できなかったので、こちらに保存しました：\(session.target.path)")
                    : String(localized: "書き込みを保存できませんでした。")
                alert.runModal()
            }
        }
        zoomState.reset() // 保存した絵はもう回っているので、見るだけの回転は戻す
        if showSaved, FileManager.default.fileExists(atPath: session.target.path) {
            reload()
            if let item = items.first(where: { $0.url.lastPathComponent == session.target.lastPathComponent }) {
                selection = item.id
            }
        }
    }

    func copyMarkup(shadow: Bool) {
        guard let image = markup?.composed(shadow: shadow), ShadowImage.copyImage(image, shadow: false) else {
            showToast(String(localized: "コピーできませんでした"))
            return
        }
        showToast(shadow ? String(localized: "影を付けてコピーしました") : String(localized: "画像をコピーしました"))
    }

    private func saveMarkup(shadow: Bool) {
        guard let markup, markup.save(shadow: shadow) else {
            showToast(String(localized: "保存できませんでした"))
            return
        }
        showToast(String(localized: "保存しました：\(markup.target.lastPathComponent)"))
    }

    // MARK: - ゴミ箱

    /// ⌘Z で取り消せること。from が元の場所、to がいまの場所
    enum UndoAction {
        case trash([(from: URL, to: URL)])
        case move([(from: URL, to: URL)])
        case rename([(from: URL, to: URL)])
        /// ほかのアプリから受け取ってコピーしたもの（取り消すとゴミ箱へ）と、同時に移したもの
        case imported(moved: [(from: URL, to: URL)], copied: [URL])
        /// タグを変えたものと、そのために作った JPEG
        case tags([PhotoTags.Change], created: [URL])
        /// ⇧x で撮って、開いているフォルダに入れたもの（取り消すとゴミ箱へ）
        case captured(URL)
    }
    /// 新しいものほど後ろ。⌘Z で 1 つずつ戻す
    private var undoStack: [UndoAction] = []
    /// ゴミ箱に入れている途中のもの（一覧には出さない）
    private var trashing: Set<ImageItem.ID> = []
    /// 裏でしている片付け（ゴミ箱に入れる・元に戻す）と、その残りの数
    private var fileWork: Task<Void, Never>?
    private var fileWorkCount = 0
    private var lastAction: UndoAction? { undoStack.last }
    func record(_ action: UndoAction) { undoStack = undoStack.suffix(49) + [action] }
    var canUndo: Bool { lastAction != nil || fileWorkCount > 0 }

    /// メニューの「取り消す」の名前
    var undoTitle: String {
        switch lastAction {
        case .trash: String(localized: "ゴミ箱に入れたのを取り消す")
        case .move: String(localized: "移動を取り消す")
        case .rename: String(localized: "名前の変更を取り消す")
        case .imported(_, let copied): copied.isEmpty ? String(localized: "移動を取り消す") : String(localized: "コピーを取り消す")
        case .tags: String(localized: "タグの変更を取り消す")
        case .captured: String(localized: "撮影を取り消す")
        case nil: String(localized: "取り消す")
        }
    }

    /// ゴミ箱に入れられるものがあるか（フォルダは入れない）
    var canTrash: Bool { markup == nil && targets().contains { !$0.isFolder } }

    /// 選んでいる画像をゴミ箱に入れる（⌘⌫）。Finder と同じく確かめずに入れる（⌘Z やゴミ箱から戻せるため）。
    /// フォルダは入れない（中身ごとうっかり消さないように）。
    /// ゴミ箱のない場所（ネットワークのフォルダなど）では、すぐに消してよいかを必ず聞く
    func moveToTrash(_ item: ImageItem? = nil) {
        guard markup == nil, tagPopup == nil else { return } // 書き込み中・タグの窓を出している間は捨てない
        let targets = targets(item).filter { !$0.isFolder }
        guard !targets.isEmpty else { return }
        let wasZoomed = isZoomed
        let before = wasZoomed ? images : items
        let firstIndex = before.firstIndex { item in targets.contains { $0.id == item.id } } ?? 0

        // 一覧からは先に消して、次の画像へ。ゴミ箱に入れるのは裏で（iCloud の中などは 1 枚ずつ時間がかかり、画面が止まるため）
        let ids = Set(targets.map(\.id))
        trashing.formUnion(ids)
        reloadSelectingNext(before: before, firstIndex: firstIndex, wasZoomed: wasZoomed)
        if targets.count > 1 { showToast(String(localized: "\(targets.count) 個をゴミ箱に入れています…"), stays: true) }
        inOrder { [self] in
            let result = await Task.detached(priority: .userInitiated) { Self.trash(targets) }.value
            if !result.moved.isEmpty { record(.trash(result.moved)) }
            var deleted = 0
            if !result.failed.isEmpty, confirmDelete(result.failed) {
                let failed = result.failed
                deleted = await Task.detached(priority: .userInitiated) {
                    failed.filter { (try? FileManager.default.removeItem(at: $0.url)) != nil }.count
                }.value
            }
            trashing.subtract(ids)
            reload()   // 入れられなかったものは、一覧に戻る
            let count = result.moved.count + deleted
            guard count > 0 else { toast = nil; return }
            if deleted > 0 {
                showToast(count == 1 ? String(localized: "削除しました") : String(localized: "\(count) 個を削除しました"))
            } else {
                showToast(count == 1 ? String(localized: "ゴミ箱に入れました") : String(localized: "\(count) 個をゴミ箱に入れました"))
            }
        }
    }

    private nonisolated static func trash(_ targets: [ImageItem]) -> (moved: [(from: URL, to: URL)], failed: [ImageItem]) {
        var moved: [(from: URL, to: URL)] = []
        var failed: [ImageItem] = []
        for target in targets {
            var result: NSURL?
            do {
                try FileManager.default.trashItem(at: target.url, resultingItemURL: &result)
                if let result { moved.append((target.url, result as URL)) }
            } catch {
                failed.append(target)
            }
        }
        return (moved, failed)
    }

    /// 裏でする片付けを、頼まれた順に 1 つずつ（続けて消しても、⌘Z の順番が入れ替わらないように）
    private func inOrder(_ work: @escaping () async -> Void) {
        let last = fileWork
        fileWorkCount += 1
        fileWork = Task {
            await last?.value
            await work()
            fileWorkCount -= 1
            if fileWorkCount == 0 { fileWork = nil }
        }
    }

    /// 消したり移したりしたものの次（なければ前）を選んで、続けて片付けられるように。拡大中なら次の画像を拡大したまま
    private func reloadSelectingNext(before: [ImageItem], firstIndex: Int, wasZoomed: Bool) {
        reload { [self] in
            let now = Set((wasZoomed ? images : items).map(\.id))
            let next = before[firstIndex...].first { now.contains($0.id) } ?? before[..<firstIndex].last { now.contains($0.id) }
            selection = next?.id
            isZoomed = wasZoomed && next != nil
        }
    }

    /// 最後にしたこと（ゴミ箱に入れた・フォルダへ移した）を元に戻す（⌘Z）
    func undo() {
        if let markup { markup.undo(); return }
        // ゴミ箱に入れている途中なら、終わってからそれを戻す
        if fileWorkCount > 0 { inOrder { [self] in undoLast() } } else { undoLast() }
    }

    private func undoLast() {
        guard let action = undoStack.popLast() else { return }
        let entries: [(from: URL, to: URL)]
        switch action {
        case .trash(let list), .move(let list), .rename(let list): entries = list
        case .imported(let moved, let copied):
            undoImport(moved: moved, copied: copied)
            return
        case .tags(let changes, let created):
            undoTags(changes, created: created)
            return
        case .captured(let file):
            undoImport(moved: [], copied: [file], message: String(localized: "撮影を取り消しました（ゴミ箱へ）"))
            return
        }
        if entries.count > 1 { showToast(String(localized: "\(entries.count) 個を元に戻しています…"), stays: true) }
        inOrder { [self] in
            let restored = await Task.detached(priority: .userInitiated) { Self.putBack(entries) }.value
            guard !restored.isEmpty else {
                showToast(String(localized: "元に戻せませんでした"))
                return
            }
            let wasZoomed = isZoomed
            reload { [self] in
                // 戻したものを選び直す（いまのフォルダにあれば。書き込みを始めていたら、そのまま）
                guard markup == nil else { return }
                let back = items.filter { restored.contains($0.url.standardizedFileURL.path) }
                if let first = back.first {
                    selection = first.id
                    keepMarks = true
                    marked = Set(back.map(\.id))
                    keepMarks = false
                    isZoomed = wasZoomed && !first.isFolder
                }
            }
            showToast(String(localized: "元に戻しました"))
        }
    }

    private nonisolated static func putBack(_ entries: [(from: URL, to: URL)]) -> Set<String> {
        var restored: Set<String> = []
        for entry in entries where !FileManager.default.fileExists(atPath: entry.from.path)
            && (try? FileManager.default.moveItem(at: entry.to, to: entry.from)) != nil {
            restored.insert(entry.from.standardizedFileURL.path)
        }
        return restored
    }

    /// 受け取って入れたものを覚えて（⌘Z のため）、選ぶ
    func noteImported(moved: [(from: URL, to: URL)], copied: [URL]) {
        record(.imported(moved: moved, copied: copied))
        let added = Set((moved.map(\.to) + copied).map { $0.standardizedFileURL.path })
        // 入れたものが、絞り込みで隠れないように（ほかのフォルダへ入れたときは、絞り込みもそのまま）
        if let here = folder?.standardizedFileURL.path,
           added.contains(where: { includesSubfolders ? $0.hasPrefix(here + "/") : ($0 as NSString).deletingLastPathComponent == here }) {
            clearTagFilter()
        }
        reload { [self] in
            // 待っている間に拡大したり書き込みを始めたりしていたら、選び直さない
            guard !isZoomed, markup == nil else { return }
            let found = items.filter { added.contains($0.url.standardizedFileURL.path) }
            guard let first = found.first else { return }
            selection = first.id
            keepMarks = true
            marked = Set(found.map(\.id))
            keepMarks = false
        }
    }

    /// 移したものは元の場所へ、コピーしたものはゴミ箱へ。ゴミ箱のない場所では消さずに残す
    private func undoImport(moved: [(from: URL, to: URL)], copied: [URL], message: String? = nil) {
        let before = items
        let gone = Set((moved.map(\.to) + copied).map { $0.standardizedFileURL.path })
        let firstIndex = before.firstIndex { gone.contains($0.url.standardizedFileURL.path) } ?? 0
        var done = 0
        for entry in moved where !FileManager.default.fileExists(atPath: entry.from.path)
            && (try? FileManager.default.moveItem(at: entry.to, to: entry.from)) != nil { done += 1 }
        for url in copied where (try? FileManager.default.trashItem(at: url, resultingItemURL: nil)) != nil { done += 1 }
        guard done > 0 else {
            showToast(String(localized: "元に戻せませんでした"))
            return
        }
        if before.contains(where: { gone.contains($0.url.standardizedFileURL.path) }) {
            reloadSelectingNext(before: before, firstIndex: firstIndex, wasZoomed: false)
        } else {
            reload()   // ほかのフォルダへ入れたもの。いまの選択はそのまま
        }
        showToast(message ?? (copied.isEmpty ? String(localized: "元に戻しました") : String(localized: "コピーを取り消しました（ゴミ箱へ）")))
    }

    // MARK: - 新しいフォルダ・フォルダへ移動

    /// 同じ名前があれば「名前 2.png」「名前 3.png」…（Finder と同じ）
    nonisolated static func uniqueURL(_ url: URL) -> URL {
        guard FileManager.default.fileExists(atPath: url.path) else { return url }
        let dir = url.deletingLastPathComponent()
        let ext = url.pathExtension
        let base = url.deletingPathExtension().lastPathComponent
        for n in 2... {
            let name = ext.isEmpty ? "\(base) \(n)" : "\(base) \(n).\(ext)"
            let candidate = dir.appendingPathComponent(name)
            if !FileManager.default.fileExists(atPath: candidate.path) { return candidate }
        }
        return url
    }

    /// いまのフォルダの中に新しいフォルダを作る（⇧⌘N）。名前を聞いて、作ったら選ぶ
    func newFolder() {
        guard markup == nil, tagPopup == nil else { return }
        guard let folder else { return }
        clearTagFilter()   // 絞り込んでいる間はフォルダを出さないので
        let alert = NSAlert()
        alert.messageText = String(localized: "新規フォルダ")
        alert.informativeText = String(localized: "フォルダの名前を入れてください。")
        let field = EditableField(string: String(localized: "名称未設定フォルダ"))
        field.frame = NSRect(x: 0, y: 0, width: 260, height: 24)
        alert.accessoryView = field
        alert.addButton(withTitle: String(localized: "作成"))
        alert.addButton(withTitle: String(localized: "キャンセル"))
        alert.window.initialFirstResponder = field
        guard alert.runModal() == .alertFirstButtonReturn else { return }

        let name = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard !name.isEmpty, !name.contains("/"), !name.contains(":"), !name.hasPrefix(".") else {
            showToast(String(localized: "この名前は使えません"))
            return
        }
        let url = Self.uniqueURL(folder.appendingPathComponent(name, isDirectory: true))
        do {
            try FileManager.default.createDirectory(at: url, withIntermediateDirectories: false)
        } catch {
            showToast(String(localized: "フォルダを作成できませんでした"))
            return
        }
        isZoomed = false
        reload { [self] in
            selection = items.first { $0.url.standardizedFileURL.path == url.standardizedFileURL.path }?.id
        }
        showToast(String(localized: "“\(url.lastPathComponent)” を作成しました"))
    }

    /// 名前を変える（F2・右クリック）。拡張子より前だけを選んだ状態で聞く（Finder と同じく、そのまま打てば拡張子は残る）
    func rename(_ item: ImageItem? = nil) {
        guard markup == nil, tagPopup == nil else { return }
        guard let item = item ?? selectedItem else { return }
        let old = item.url.lastPathComponent
        let alert = NSAlert()
        alert.messageText = String(localized: "名前を変更")
        alert.informativeText = String(localized: "新しい名前を入れてください。")
        let field = EditableField(string: old)
        field.frame = NSRect(x: 0, y: 0, width: 320, height: 24)
        alert.accessoryView = field
        alert.addButton(withTitle: String(localized: "変更"))
        alert.addButton(withTitle: String(localized: "キャンセル"))
        alert.window.initialFirstResponder = field
        // 窓が出てから、拡張子より前だけを選ぶ
        let ext = item.url.pathExtension
        let baseLength = item.isFolder || ext.isEmpty ? (old as NSString).length : (old as NSString).length - (ext as NSString).length - 1
        RunLoop.main.perform(inModes: [.modalPanel, .default]) {
            field.currentEditor()?.selectedRange = NSRange(location: 0, length: baseLength)
        }
        guard alert.runModal() == .alertFirstButtonReturn else { return }

        let name = field.stringValue.trimmingCharacters(in: .whitespacesAndNewlines)
        guard name != old else { return }
        guard !name.isEmpty, !name.contains("/"), !name.contains(":"), !name.hasPrefix(".") else {
            showToast(String(localized: "この名前は使えません"))
            return
        }
        let target = item.url.deletingLastPathComponent().appendingPathComponent(name)
        // 大文字と小文字だけを変えるときは同じものとみなされるので、あるかどうかは調べない
        if name.lowercased() != old.lowercased(), FileManager.default.fileExists(atPath: target.path) {
            showToast(String(localized: "同じ名前のものがあります"))
            return
        }
        do {
            try FileManager.default.moveItem(at: item.url, to: target)
        } catch {
            showToast(String(localized: "名前を変更できませんでした"))
            return
        }
        record(.rename([(item.url, target)]))
        let wasZoomed = isZoomed
        reload { [self] in
            selection = items.first { $0.url.standardizedFileURL.path == target.standardizedFileURL.path }?.id
            isZoomed = wasZoomed && selection != nil
        }
    }

    /// フォルダのタイルへドラッグした画像を、そのフォルダへ移す（⌘Z で戻せる）。
    /// 移すのはいまのフォルダにあるものだけ（ほかのアプリからのドラッグでは動かさない）
    func move(_ urls: [URL], into destination: URL) -> Bool {
        let here = Set(items.map { $0.url.standardizedFileURL.path })
        let destPath = destination.standardizedFileURL.path
        let sources = urls.filter { url in
            let path = url.standardizedFileURL.path
            // フォルダを自分自身や自分の中へは移さない
            return here.contains(path) && path != destPath && !destPath.hasPrefix(path + "/")
                && url.deletingLastPathComponent().standardizedFileURL.path != destPath
        }
        guard !sources.isEmpty else { return false }
        let wasZoomed = isZoomed
        let before = items
        let firstIndex = before.firstIndex { item in sources.contains { $0.standardizedFileURL.path == item.url.standardizedFileURL.path } } ?? 0

        var moved: [(from: URL, to: URL)] = []
        for url in sources {
            let target = Self.uniqueURL(destination.appendingPathComponent(url.lastPathComponent))
            if (try? FileManager.default.moveItem(at: url, to: target)) != nil { moved.append((url, target)) }
        }
        guard !moved.isEmpty else {
            showToast(String(localized: "移動できませんでした"))
            return false
        }
        record(.move(moved))
        reloadSelectingNext(before: before, firstIndex: firstIndex, wasZoomed: wasZoomed)
        let name = FileManager.default.displayName(atPath: destination.path)
        showToast(moved.count == 1 ? String(localized: "“\(name)” に移動しました")
                                   : String(localized: "\(moved.count) 個を “\(name)” に移動しました"))
        return true
    }

    /// ゴミ箱を使えない場所で、すぐに消してよいかを聞く（「キャンセル」が既定）
    private func confirmDelete(_ list: [ImageItem]) -> Bool {
        let alert = NSAlert()
        alert.alertStyle = .warning
        alert.messageText = list.count == 1
            ? String(localized: "“\(list[0].url.lastPathComponent)” をすぐに削除しますか？")
            : String(localized: "\(list.count) 個の項目をすぐに削除しますか？")
        alert.informativeText = String(localized: "この場所ではゴミ箱を使えません。削除すると元に戻せません。")
        let delete = alert.addButton(withTitle: String(localized: "削除"))
        delete.hasDestructiveAction = true
        delete.keyEquivalent = ""
        let cancel = alert.addButton(withTitle: String(localized: "キャンセル"))
        cancel.keyEquivalent = "\r"
        return alert.runModal() == .alertFirstButtonReturn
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

    /// 切り取り・コピー・ペースト・すべてを選択・取り消すの、macOS の標準のメニュー
    private static func standardEditMenu() -> NSMenuItem {
        let menu = NSMenu(title: String(localized: "文字の編集"))
        menu.addItem(withTitle: String(localized: "取り消す"), action: Selector(("undo:")), keyEquivalent: "z")
        menu.addItem(withTitle: String(localized: "切り取り"), action: #selector(NSText.cut(_:)), keyEquivalent: "x")
        menu.addItem(withTitle: String(localized: "コピー"), action: #selector(NSText.copy(_:)), keyEquivalent: "c")
        menu.addItem(withTitle: String(localized: "貼り付け"), action: #selector(NSText.paste(_:)), keyEquivalent: "v")
        menu.addItem(withTitle: String(localized: "すべてを選択"), action: #selector(NSText.selectAll(_:)), keyEquivalent: "a")
        let item = NSMenuItem()
        item.submenu = menu
        return item
    }

    /// フォルダを選ぶ画面を出す
    func chooseFolder() {
        let panel = NSOpenPanel()
        panel.canChooseDirectories = true
        panel.canChooseFiles = false
        panel.allowsMultipleSelection = false
        panel.directoryURL = folder
        panel.prompt = String(localized: "開く")
        // この画面（⌘⇧G の欄も）は macOS が別に描いていて、メニューに標準の「ペースト」などが
        // ないと ⌘V を受け付けない。Hayami の「編集」は画像のコピーに置き換えているので、開いている間だけ足す
        let editing = Self.standardEditMenu()
        NSApp.mainMenu?.insertItem(editing, at: 1)
        let response = panel.runModal()
        NSApp.mainMenu?.removeItem(editing)
        if response == .OK, let url = panel.url {
            open(url)
        }
    }
}


/// 名前を入れる欄（名前の変更・新しいフォルダ）。確かめの窓（NSAlert）の中ではメニューの命令が届かないので、
/// ⌘X・⌘C・⌘V・⌘A・⌘Z を欄そのもので受け取る
class EditableField: NSTextField {
    override func performKeyEquivalent(with event: NSEvent) -> Bool {
        let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask).subtracting([.capsLock, .numericPad, .function])
        guard let editor = currentEditor() as? NSTextView, window?.firstResponder === editor,
              mods == .command || mods == [.command, .shift] else { return super.performKeyEquivalent(with: event) }
        switch (event.charactersIgnoringModifiers?.lowercased() ?? "", mods) {
        case ("x", .command): editor.cut(nil)
        case ("c", .command): editor.copy(nil)
        case ("v", .command): editor.paste(nil)
        case ("a", .command): editor.selectAll(nil)
        case ("z", .command): editor.undoManager?.undo()
        case ("z", [.command, .shift]): editor.undoManager?.redo()
        default: return super.performKeyEquivalent(with: event)
        }
        return true
    }
}
