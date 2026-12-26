//
//  FolderModel+Tags.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import UniformTypeIdentifiers

/// タグを付ける窓の中身
struct TagPopup: Identifiable {
    let id = UUID()
    /// 付ける写真（JPEG・PNG）
    var targets: [URL]
    /// 先に JPEG に変えるもの（HEIC など。元の写真はそのまま残す）
    var convert: [URL]
    /// 候補の並び（窓を開いている間は動かさない）
    var order: [String]
    var query = "" { didSet { if query != oldValue { index = 0 } } }
    var index = 0
    var count: Int { targets.count + convert.count }

    struct Row: Identifiable {
        let tag: String
        let isNew: Bool
        var id: String { (isNew ? "+" : "") + tag }
    }

    var rows: [Row] {
        let word = PhotoTags.clean(query)
        guard !word.isEmpty else { return order.map { Row(tag: $0, isNew: false) } }
        // ぴったり同じものを先頭に
        let options: String.CompareOptions = [.caseInsensitive, .widthInsensitive]
        let exact = order.filter { $0.compare(word, options: options) == .orderedSame }
        let found = order.filter { !exact.contains($0) && $0.range(of: word, options: options) != nil }
        return (exact + found).map { Row(tag: $0, isNew: false) } + (exact.isEmpty ? [Row(tag: word, isNew: true)] : [])
    }
}

/// 一度読んだタグを覚えておく（ファイルが変わっていなければ読み直さない）
nonisolated final class TagCache: @unchecked Sendable {
    static let shared = TagCache()
    private let lock = NSLock()
    private var known: [URL: (stamp: PhotoTags.Stamp, tags: [String])] = [:]

    func tags(_ url: URL) -> [String] {
        guard let stamp = PhotoTags.Stamp(url), !stamp.isDataless else { return [] }
        if let hit = lock.withLock({ known[url] }), hit.stamp == stamp { return hit.tags }
        let tags = PhotoTags.read(url)
        lock.withLock { known[url] = (stamp, tags) }
        return tags
    }

    /// 4 つずつ並べて読む
    func tags(_ urls: [URL]) async -> [URL: [String]] {
        await withTaskGroup(of: [(URL, [String])].self) { group in
            for lane in 0..<4 {
                group.addTask(priority: .utility) {
                    var out: [(URL, [String])] = []
                    for i in stride(from: lane, to: urls.count, by: 4) {
                        if Task.isCancelled { break }
                        let tags = self.tags(urls[i])
                        if !tags.isEmpty { out.append((urls[i], tags)) }
                    }
                    return out
                }
            }
            var all: [URL: [String]] = [:]
            for await part in group { for (url, tags) in part { all[url] = tags } }
            return all
        }
    }
}

extension FolderModel {
    /// タグを書き込める形式か
    nonisolated static func canTag(_ url: URL) -> Bool {
        guard let type = UTType(filenameExtension: url.pathExtension) else { return false }
        return type.conforms(to: .jpeg) || type.conforms(to: .png)
    }

    // MARK: - 読む

    func loadTags() {
        tagLoad?.cancel()
        let urls = allItems.filter { !$0.isFolder && Self.canTag($0.url) }.map(\.url)
        guard !urls.isEmpty else { if !tags.isEmpty { tags = [:] }; return }
        tagLoad = Task {
            let found = await TagCache.shared.tags(urls)
            guard !Task.isCancelled else { return }
            if tags != found { tags = found }
            guard isTagFiltering, tagPopup == nil else { return }
            dropMissingFilters()
            refilter()
        }
    }

    /// 絞り込んでいる最中に増えたもの（名前を変えたものなど）は、消えて見えないように先に読む
    func readNewTagsIfFiltering() {
        guard isTagFiltering else { return }
        let new = allItems.filter { !$0.isFolder && tags[$0.url] == nil && Self.canTag($0.url) }.prefix(50)
        for item in new {
            let found = TagCache.shared.tags(item.url)
            if !found.isEmpty { tags[item.url] = found }
        }
    }

    // MARK: - 絞り込み

    var isTagFiltering: Bool { showsUntagged || !tagFilter.isEmpty }
    var showsTagBar: Bool { !isZoomed && (isTagFiltering || !tags.isEmpty) }

    /// フォルダの中のタグと枚数（多い順）
    var tagCounts: [(tag: String, count: Int)] {
        var counts: [String: Int] = [:]
        for list in tags.values { for tag in list { counts[tag, default: 0] += 1 } }
        return counts.sorted { $0.value != $1.value ? $0.value > $1.value : $0.key.localizedStandardCompare($1.key) == .orderedAscending }
            .map { ($0.key, $0.value) }
    }

    /// いま見えている中での枚数（押すと何枚になるか）
    var visibleTagCounts: [String: Int] {
        var counts: [String: Int] = [:]
        for item in items { for tag in tags[item.url] ?? [] { counts[tag, default: 0] += 1 } }
        return counts
    }

    private func isUntagged(_ item: ImageItem) -> Bool { !item.isFolder && !item.isVideo && (tags[item.url] ?? []).isEmpty }
    var untaggedCount: Int { allItems.count(where: isUntagged) }

    func filtered(_ list: [ImageItem]) -> [ImageItem] {
        guard isTagFiltering else { return list }
        // タグの窓で直している写真は、窓を閉じるまで消さない
        let editing = Set(tagPopup.map { $0.targets + $0.convert } ?? [])
        return list.filter { item in
            guard !item.isFolder else { return false }
            if editing.contains(item.url) { return true }
            return showsUntagged ? isUntagged(item) : tagFilter.isSubset(of: tags[item.url] ?? [])
        }
    }

    func toggleTagFilter(_ tag: String) {
        showsUntagged = false
        if tagFilter.remove(tag) == nil { tagFilter.insert(tag) }
        refilter()
    }

    func toggleUntagged() {
        tagFilter = []
        showsUntagged.toggle()
        refilter()
    }

    func clearTagFilter() {
        guard isTagFiltering else { return }
        tagFilter = []
        showsUntagged = false
        refilter()
    }

    /// もう付いている写真のないタグでは絞り込まない
    private func dropMissingFilters() {
        let all = Set(tags.values.joined())
        if !tagFilter.isSubset(of: all) { tagFilter.formIntersection(all) }
    }

    func tagLine(_ item: ImageItem) -> String? {
        tags.isEmpty ? nil : (tags[item.url] ?? []).joined(separator: "・")
    }

    // MARK: - 付ける窓

    private static let recentKey = "recentTags"
    /// 前に使ったタグ（ほかのフォルダで付けたものも候補に出す）
    private var recentTags: [String] {
        get { UserDefaults.standard.stringArray(forKey: Self.recentKey) ?? [] }
        set { UserDefaults.standard.set(Array(newValue.prefix(30)), forKey: Self.recentKey) }
    }

    func openTagPopup(_ item: ImageItem? = nil, only: Bool = false) {
        guard markup == nil, tagPopup == nil else { return }
        let all = only ? (item.map { [$0] } ?? []) : isZoomed ? (selectedItem.map { [$0] } ?? []) : targets(item)
        guard !all.isEmpty else { showToast(String(localized: "写真を選んでから押してください")); return }
        let photos = all.filter { !$0.isFolder && !$0.isVideo }.map(\.url)
        guard !photos.isEmpty else { showToast(String(localized: "タグを付けられるのは写真だけです")); return }
        let ready = photos.filter(Self.canTag)
        var convert = photos.filter { !Self.canTag($0) }
        if !convert.isEmpty {
            switch askConvert(convert, others: ready.count) {
            case .alertFirstButtonReturn: break
            case .alertSecondButtonReturn where !ready.isEmpty: convert = []
            default: return
            }
        }
        let here = tagCounts.map(\.tag)
        tagPopup = TagPopup(targets: ready, convert: convert, order: here + recentTags.filter { !here.contains($0) })
    }

    private func askConvert(_ urls: [URL], others: Int) -> NSApplication.ModalResponse {
        let heic = urls.allSatisfy { ["heic", "heif"].contains($0.pathExtension.lowercased()) }
        let alert = NSAlert()
        alert.messageText = heic ? String(localized: "HEIC にはタグを付けられません") : String(localized: "タグを付けられるのは JPEG と PNG だけです")
        alert.informativeText = String(localized: "\(urls.count) 枚を JPEG に変えてから付けますか？元の写真は、そのまま残ります。")
        alert.addButton(withTitle: String(localized: "JPEG にして付ける"))
        if others > 0 { alert.addButton(withTitle: String(localized: "ほかの \(others) 枚だけに付ける")) }
        alert.addButton(withTitle: String(localized: "キャンセル")).keyEquivalent = "\u{1b}"
        return alert.runModal()
    }

    func closeTagPopup() {
        guard tagPopup != nil else { return }
        tagPopup = nil
        if isTagFiltering { dropMissingFilters(); refilter() }
    }

    func moveTagIndex(by delta: Int) {
        guard let popup = tagPopup, !popup.rows.isEmpty else { return }
        tagPopup?.index = min(max(popup.index + delta, 0), popup.rows.count - 1)
    }

    /// 選んでいる写真のうち、このタグが付いている枚数
    func taggedCount(_ tag: String, in popup: TagPopup) -> Int {
        popup.targets.count { tags[$0]?.contains(tag) == true }
    }

    /// 候補から外す（前に使ったタグ。写真に付いているタグは変えない）
    func forgetTag(_ tag: String) {
        recentTags.removeAll { $0 == tag }
        tagPopup?.order.removeAll { $0 == tag }
    }

    /// Return・クリック：全部に付いていれば外し、そうでなければ付ける。すぐに書き込む
    func toggleTag(_ row: TagPopup.Row) {
        guard var popup = tagPopup else { return }
        let id = popup.id
        if row.isNew, !popup.order.contains(row.tag) { popup.order.insert(row.tag, at: 0) }
        popup.query = ""
        popup.index = popup.order.firstIndex(of: row.tag) ?? 0
        tagPopup = popup
        let before = tagWork
        tagWork = Task {
            await before?.value
            // 前の書き換えが終わったあとの、今の姿で決める（JPEG に変えたものも入る）
            var now = tagPopup.flatMap { $0.id == id ? $0 : nil } ?? popup
            if !now.convert.isEmpty, let done = tagConverted, done.popup == id {
                now.targets += done.created
                now.convert = []
            }
            let converts = now.convert
            let add = !converts.isEmpty || taggedCount(row.tag, in: now) < now.targets.count
            await changeTags(now.targets, convert: converts, tag: row.tag, add: add, popup: id)
        }
    }

    /// 詳細の欄の ×
    func removeTag(_ tag: String, from url: URL) {
        let before = tagWork
        tagWork = Task {
            await before?.value
            await changeTags([url], convert: [], tag: tag, add: false, popup: nil)
        }
    }

    /// 選んでいる写真のタグを全部外す（⌘Z で戻せる）
    func removeAllTags(_ item: ImageItem? = nil) {
        guard markup == nil else { return }
        let urls = tagPopup?.targets ?? (isZoomed ? selectedItem.map { [$0] } ?? [] : targets(item)).map(\.url)
        let before = tagWork
        tagWork = Task {
            await before?.value
            let tagged = urls.filter { tags[$0] != nil }
            guard !tagged.isEmpty else { showToast(String(localized: "タグは付いていません")); return }
            let (changes, failed) = await Task.detached(priority: .userInitiated) { () -> ([PhotoTags.Change], Int) in
                var changes: [PhotoTags.Change] = [], failed = 0
                for url in tagged {
                    autoreleasepool {
                        do { if let change = try PhotoTags.removeAll(url) { changes.append(change) } } catch { failed += 1 }
                    }
                }
                return (changes, failed)
            }.value
            for change in changes { tags[change.url] = nil }
            if !changes.isEmpty { record(.tags(changes, created: [])) }
            loadTags()
            if tagPopup == nil, isTagFiltering { dropMissingFilters(); refilter() }
            guard !changes.isEmpty else {
                showToast(String(localized: "タグを変えられませんでした（書き込めない場所か、写真の形が合いません）"))
                return
            }
            showToast(String(localized: "\(changes.count) 枚のタグをすべて外しました")
                      + (failed > 0 ? String(localized: "（\(failed) 枚は失敗）") : ""))
        }
    }

    /// 選んでいる中に、タグの付いた写真があるか
    func hasTags(_ item: ImageItem? = nil) -> Bool { targets(item).contains { tags[$0.url] != nil } }

    private func changeTags(_ targets: [URL], convert: [URL], tag: String, add: Bool, popup id: UUID?) async {
        if !convert.isEmpty { showToast(String(localized: "JPEG に変えています…")) }
        let result = await Task.detached(priority: .userInitiated) { () -> (changes: [PhotoTags.Change], created: [URL], failed: Int) in
            var changes: [PhotoTags.Change] = [], failed = 0
            // 1 枚ずつ（大きい写真を同時に開くと、メモリをたくさん使う）
            let created = convert.compactMap { url in autoreleasepool { JPEGCopy.save(url).url } }
            failed += convert.count - created.count
            for url in targets + created {
                autoreleasepool {
                    do {
                        if let change = try PhotoTags.update(url, add: add ? [tag] : [], remove: add ? [] : [tag]) { changes.append(change) }
                    } catch { failed += 1 }
                }
            }
            return (changes, created, failed)
        }.value

        for change in result.changes { tags[change.url] = change.tags.isEmpty ? nil : change.tags }
        if let id, !convert.isEmpty { tagConverted = (id, result.created) }
        if tagPopup?.id == id, !convert.isEmpty {
            tagPopup?.targets += result.created
            tagPopup?.convert = []
        }
        if !result.changes.isEmpty || !result.created.isEmpty { record(.tags(result.changes, created: result.created)) }
        if add, !result.changes.isEmpty { recentTags = [tag] + recentTags.filter { $0 != tag } }
        if result.created.isEmpty {
            loadTags()
            if tagPopup == nil, isTagFiltering { dropMissingFilters(); refilter() }
        } else {
            reload { [self] in select(Set(targets + result.created)) }
        }

        let done = targets.count + result.created.count - (result.failed - (convert.count - result.created.count))
        guard done > 0 else {
            showToast(String(localized: "タグを変えられませんでした（書き込めない場所か、写真の形が合いません）"))
            return
        }
        var text = add ? String(localized: "\(done) 枚に「\(tag)」を付けました") : String(localized: "\(done) 枚から「\(tag)」を外しました")
        if result.failed > 0 { text += String(localized: "（\(result.failed) 枚は失敗）") }
        showToast(text)
    }

    // MARK: - 取り消す

    func undoTags(_ changes: [PhotoTags.Change], created: [URL]) {
        let before = tagWork
        tagWork = Task {
            await before?.value
            let made = Set(created)
            let back = await Task.detached(priority: .userInitiated) {
                changes.filter { !made.contains($0.url) }.compactMap { try? PhotoTags.revert($0) }
            }.value
            for change in back { tags[change.url] = change.tags.isEmpty ? nil : change.tags }
            // タグのために作った JPEG はゴミ箱へ（ゴミ箱のない場所では残す）
            var trashed = 0
            for url in created where (try? FileManager.default.trashItem(at: url, resultingItemURL: nil)) != nil {
                trashed += 1
                tags[url] = nil
                tagPopup?.targets.removeAll { $0 == url }
            }
            if tagPopup?.count == 0 { tagPopup = nil }
            if trashed > 0 { reload() } else { loadTags() }
            if tagPopup == nil, isTagFiltering { dropMissingFilters(); refilter() }
            showToast(back.isEmpty && trashed == 0 ? String(localized: "元に戻せませんでした") : String(localized: "タグを元に戻しました"))
        }
    }
}
