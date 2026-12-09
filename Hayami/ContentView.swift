//
//  ContentView.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import SwiftUI

struct ContentView: View {
    @Environment(FolderModel.self) private var model
    @Environment(\.openWindow) private var openWindow
    @Environment(\.uiScale) private var uiScale
    @FocusState private var focused: Bool
    /// 拡大の倍率と回転（メニューの ⌘R ⌘L からも回せるよう、モデルが持つ）
    private var zoom: ZoomState { model.zoomState }
    @State private var gridWidth: CGFloat = 800
    /// gg の 1 回目の g を押した時刻
    @State private var lastG: Date?
    /// 画像をドラッグして重ねているフォルダのタイル（枠を出す）
    @State private var dropTarget: ImageItem.ID?

    /// タイルの画像の大きさ（スライダー・⌘＋ ⌘− ・z / Z で変える）
    private var side: CGFloat { model.tileSize }
    private let spacing: CGFloat = 12
    private let padding: CGFloat = 16

    var body: some View {
        @Bindable var model = model
        ZStack {
            content
            if model.isZoomed, let item = model.selectedItem {
                if let session = model.markup {
                    MarkupView(session: session, model: model)
                        .id(ObjectIdentifier(session))
                } else {
                    ZoomView(item: item, zoom: zoom, model: model)
                        .onTapGesture(count: 2) { closeZoom() }
                        .transition(.opacity)
                }
            }
        }
        .animation(.easeOut(duration: 0.15), value: model.isZoomed)
        .focusable()
        .focusEffectDisabled()
        .focused($focused)
        .defaultFocus($focused, true)
        .onAppear {
            // 前回の外観（ライト / ダーク）
            model.appearance.apply()
            // 窓ができあがってからでないとフォーカスが入らないことがあるので、ひと呼吸おく
            Task { focused = true }
        }
        .onKeyPress(phases: [.down, .repeat]) { press in handleKey(press) }
        // 書き込みを終えたら、キーを一覧・拡大表示に戻す
        .onChange(of: model.markup == nil) { _, ended in
            guard ended else { return }
            focused = false
            Task { focused = true }
        }
        .onChange(of: model.selection) { _, _ in zoom.reset() }
        .overlay(alignment: .bottom) { toast }
        .animation(.easeOut(duration: 0.2), value: model.toast)
        // タイトルはフォルダか画像の名前だけ（数などは窓の下のステータスバーへ）
        .navigationTitle(model.isZoomed ? (model.selectedItem?.url.lastPathComponent ?? "Hayami")
                                        : (model.folder.map { FileManager.default.displayName(atPath: $0.path) } ?? "Hayami"))
        // 窓の下に、Finder と同じくパスバー（パンくずリスト）とステータスバー
        .safeAreaInset(edge: .bottom, spacing: 0) { bottomBars }
        // 新しい版のお知らせ（窓の上。見る・この版は知らせない・閉じる。Soroe と同じ）
        .safeAreaInset(edge: .top, spacing: 0) {
            if let u = model.update {
                UpdateBanner(info: u, onSkip: model.skipUpdate, onClose: { model.update = nil })
            }
        }
        .task { await model.checkForUpdate() }
        .toolbar { toolbar }
        .inspector(isPresented: $model.showInfo) {
            InfoView(item: model.selectedItem)
                .inspectorColumnWidth(min: 220 * uiScale, ideal: 280 * uiScale, max: 420 * uiScale)
        }
        // 設定（⌘,・⭐ の「お気に入りを並べ替える…」）。シートなので閉じるまで後ろに隠れない
        .sheet(isPresented: $model.showSettings, onDismiss: {
            if let session = model.markup { session.view?.takeFocus() } else { focused = true }
        }) {
            SettingsView()
                .environment(model)
        }
    }

    // MARK: - 窓の下（パスバーとステータスバー）

    private var bottomBars: some View {
        VStack(spacing: 0) {
            Divider()
            pathBar
            Divider()
            statusBar
        }
        .background(.bar)
    }

    /// いまいる場所（Finder のパスバーと同じ）。名前をクリックするとそこへ戻る
    private var pathBar: some View {
        GeometryReader { geo in
        ScrollView(.horizontal, showsIndicators: false) {
            HStack(spacing: 2) {
                ForEach(Array(model.breadcrumbs.enumerated()), id: \.element.id) { index, crumb in
                    if index > 0 {
                        Image(systemName: "chevron.right")
                            .uiFont(.caption2)
                            .foregroundStyle(.tertiary)
                    }
                    Button { model.openCrumb(crumb.url) } label: {
                        Label {
                            Text(crumb.name)
                        } icon: {
                            Image(nsImage: NSWorkspace.shared.icon(forFile: crumb.url.path))
                                .resizable()
                                .frame(width: 14 * uiScale, height: 14 * uiScale)
                        }
                        .uiFont(.caption)
                        .padding(.horizontal, 4)
                        .padding(.vertical, 3)
                        .contentShape(Rectangle())
                    }
                    .buttonStyle(.plain)
                    .help(crumb.url.path)
                }
            }
            .padding(.horizontal, 10)
            // 収まるときは Finder と同じく左寄せ
            .frame(minWidth: geo.size.width, alignment: .leading)
        }
        // 長いときは右端（いまいる場所）が見えるように
        .defaultScrollAnchor(.trailing)
        }
        .frame(height: 24 * uiScale)
    }

    /// 左は枚数・フォルダの数・選んでいる数（拡大中は何枚目かと名前）、右は画素・大きさ（拡大中は倍率・回転も）
    private var statusBar: some View {
        HStack {
            Text(statusLeft).lineLimit(1).truncationMode(.middle)
            Spacer(minLength: 16)
            Text(statusRight).lineLimit(1).monospacedDigit()
        }
        .uiFont(.caption)
        .foregroundStyle(.secondary)
        .padding(.horizontal, 12)
        .padding(.vertical, 4)
    }

    private var statusLeft: String {
        if model.isZoomed, let item = model.selectedItem {
            let list = model.images
            let index = (list.firstIndex(of: item) ?? 0) + 1
            return "\(index) / \(list.count)　\(item.url.lastPathComponent)"
        }
        var parts = [String(localized: "\(model.images.count) 枚")]
        let folders = model.items.count - model.images.count
        if folders > 0 { parts.append(String(localized: "フォルダ \(folders) 個")) }
        if model.marked.count > 1 { parts.append(String(localized: "\(model.marked.count) 枚を選択")) }
        return parts.joined(separator: "・")
    }

    private var statusRight: String {
        var parts: [String] = []
        if let summary = model.selectedSummary, !summary.isEmpty { parts.append(summary) }
        if let session = model.markup {
            parts.append("\(session.percent)%")
        } else if model.isZoomed {
            parts.append("\(Int((zoom.current * 100).rounded()))%")
            if zoom.rotation != 0 { parts.append("\(zoom.rotation * 90)°") }
        }
        return parts.joined(separator: "・")
    }

    @ViewBuilder private var content: some View {
        if let message = model.errorMessage {
            ContentUnavailableView {
                Label("フォルダを開けません", systemImage: "exclamationmark.triangle")
            } description: {
                Text(message)
            } actions: {
                Button("フォルダを開く…") { model.chooseFolder() }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity) // 窓いっぱいに広げて、パスバーとステータスバーを下に置く
        } else if model.items.isEmpty {
            ContentUnavailableView {
                Label("画像がありません", systemImage: "photo.on.rectangle")
            } description: {
                Text("このフォルダには画像がありません。")
            } actions: {
                Button("フォルダを開く…") { model.chooseFolder() }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity) // 窓いっぱいに広げて、パスバーとステータスバーを下に置く
        } else {
            grid
        }
    }

    @ToolbarContentBuilder private var toolbar: some ToolbarContent {
        ToolbarItemGroup(placement: .navigation) {
            Button { model.goUp() } label: {
                Label("上のフォルダへ", systemImage: "chevron.up")
            }
            .disabled(!model.canGoUp)
            .help("上のフォルダへ（⌘↑）")
        }
        ToolbarItemGroup {
            if model.isZoomed {
                Button { closeZoom() } label: {
                    Label("一覧に戻る", systemImage: "square.grid.2x2")
                }
            }
            if !model.isZoomed {
                Slider(value: Bindable(model).tileSize, in: FolderModel.tileSizeRange) {
                    Label("タイルの大きさ", systemImage: "square.resize")
                } minimumValueLabel: {
                    Image(systemName: "photo").imageScale(.small)
                } maximumValueLabel: {
                    Image(systemName: "photo").imageScale(.large)
                }
                .frame(width: 150)
                // ツールバーの丸い枠の端でアイコンが切れないよう、左右に少し余白
                .padding(.horizontal, 6)
                .help("タイルの大きさ")
            }
            Menu {
                Picker("並び順", selection: Bindable(model).sortOrder) {
                    ForEach(SortOrder.allCases) { order in
                        Text(order.title).tag(order)
                    }
                }
                .pickerStyle(.inline)
            } label: {
                Label("並び順", systemImage: "arrow.up.arrow.down")
            }
            Button { model.reload() } label: {
                Label("読み直す", systemImage: "arrow.clockwise")
            }
            Button { model.chooseFolder() } label: {
                Label("フォルダを開く…", systemImage: "folder")
            }
            Menu {
                FavoritesMenuItems()
            } label: {
                Label("お気に入り", systemImage: model.isFavorite ? "star.fill" : "star")
            }
            .help("お気に入りのフォルダ（1〜9 のキーで開く）")
            Button { model.showInfo.toggle() } label: {
                Label("詳細", systemImage: "info.circle")
            }
        }
    }

    // MARK: - タイルの一覧

    private var grid: some View {
        ScrollViewReader { proxy in
            ScrollView {
                LazyVGrid(columns: [GridItem(.adaptive(minimum: side + 16), spacing: spacing)],
                          spacing: spacing) {
                    ForEach(model.items) { item in
                        tile(item)
                    }
                }
                .padding(padding)
            }
            // すき間をクリックしたら選択を外す
            .background(Color.clear.contentShape(Rectangle()).onTapGesture { model.clearSelection() })
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { gridWidth = $0 }
            .onChange(of: model.selection) { _, selection in
                guard let selection else { return }
                withAnimation(.easeOut(duration: 0.15)) { proxy.scrollTo(selection) }
            }
        }
    }

    private func tile(_ item: ImageItem) -> some View {
        TileView(item: item, side: side, isSelected: model.isMarked(item),
                 isCurrent: model.selection == item.id && model.marked.count > 1)
            .id(item.id)
            .help(item.url.lastPathComponent)
            .onTapGesture(count: 2) {
                model.selection = item.id
                model.zoom()
            }
            .simultaneousGesture(TapGesture().onEnded {
                model.click(item.id)
                focused = true
            })
            // ほかのアプリへドラッグ（選んでいる全部。Finder ならコピー、メール・チャットなら添付）
            .simultaneousGesture(DragGesture(minimumDistance: 4).onChanged { _ in startDrag(item) })
            // フォルダのタイルへ画像をドラッグすると、その中へ移す
            .modifier(FolderDropTarget(item: item, dropTarget: $dropTarget))
            .contextMenu {
                Button("画像をコピー") { model.copyImage(item) }
                Button("ファイルをコピー") { model.copyFile(item) }
                Button("パスをコピー") { model.copyPath(item) }
                if !item.isFolder {
                    Divider()
                    Button("影を付けてコピー") { model.copyImageWithShadow(item) }
                    Button("影を付けて保存") { model.saveWithShadow(item) }
                }
                Divider()
                Button("拡大") {
                    model.selection = item.id
                    model.zoom()
                }
                Button("既定のアプリで開く") { model.openInDefaultApp(item) }
                Button("Finder で表示") { model.revealInFinder(item) }
                Button("名前を変更…") { model.rename(item) }
                if !item.isFolder {
                    Divider()
                    Button("ゴミ箱に入れる") { model.moveToTrash(item) }
                }
            }
    }

    /// LazyVGrid(.adaptive) が 1 行に並べる数（↑ ↓ で 1 行ぶん動くため）
    private var columnCount: Int {
        let available = gridWidth - padding * 2
        return max(1, Int((available + spacing) / (side + 16 + spacing)))
    }

    private func startDrag(_ item: ImageItem) {
        // 選んでいない画像をつかんだら、Finder と同じくその 1 枚だけを選び直す
        if !model.isMarked(item) { model.selection = item.id }
        let targets = model.targets(item)
        DragSource.shared.begin(urls: targets.map(\.url),
                                images: targets.map { ThumbnailCache.shared.latestThumbnail(for: $0.url) })
    }

    private func closeZoom() {
        model.isZoomed = false
        focused = true
    }

    // MARK: - キー

    /// TUI 版 tilev と同じキー。⌘ などが付いたキーはメニューに任せる
    /// キーボードの上の段の数字キー（keyCode → 数字。JIS・US とも同じ位置）
    private static let digitKeyCodes: [UInt16: Int] = [18: 1, 19: 2, 20: 3, 21: 4, 23: 5, 22: 6, 26: 7, 28: 8, 25: 9]

    private func handleKey(_ press: KeyPress) -> KeyPress.Result {
        guard press.modifiers.isDisjoint(with: [.command, .option, .control]) else { return .ignored }
        // 書き込み中のキーは、書き込みの画面が受け取る
        if let session = model.markup {
            session.view?.takeFocus()
            return .ignored
        }

        // 押しっぱなしでくり返すのは移動と拡縮だけ（コピーなどが何回も起きないように）
        if press.phase == .repeat {
            let movement: Set<KeyEquivalent> = [.leftArrow, .rightArrow, .upArrow, .downArrow]
            let repeatable: Set<String> = ["h", "j", "k", "l", "n", "p", "+", "=", ";", "-"]
            guard movement.contains(press.key) || repeatable.contains(press.characters) else { return .handled }
        }

        // vim と同じ：gg で先頭、G で最後（g を 2 回すばやく）。Home・End も（⇧ なら範囲を広げる。拡大中は 1 枚ずつ）
        if press.characters == "g" {
            if let last = lastG, Date.now.timeIntervalSince(last) < 0.6 {
                model.selectEdge(last: false)
                lastG = nil
            } else {
                lastG = .now
            }
            return .handled
        }
        lastG = nil
        let extendEdge = press.modifiers.contains(.shift) && !model.isZoomed
        switch press.key {
        case .home: model.selectEdge(last: false, extend: extendEdge); return .handled
        case .end: model.selectEdge(last: true, extend: extendEdge); return .handled
        default: break
        }
        if press.characters == "G" { model.selectEdge(last: true); return .handled }

        // ⇧＋1〜9：選んでいる画像を、その番号のお気に入りのフォルダへ移す。
        // ⇧ を押すと届く文字が「!」などに変わり、JIS と US で違う（⇧6 は JIS「&」・US「^」）ので、
        // 文字ではなくキーボード上のキーの位置（keyCode）で見る（press.key も「!」になっていて v0.4 で動かなかった）
        if press.modifiers.contains(.shift), let event = NSApp.currentEvent, event.type == .keyDown,
           let n = Self.digitKeyCodes[event.keyCode] {
            model.moveToFavorite(at: n - 1)
            return .handled
        }

        // どちらの画面でも使うキー
        switch press.characters {
        case "y": model.copyImage(); return .handled
        case "Y": model.copyFile(); return .handled
        case "c": model.copyPath(); return .handled
        case "o": model.openInDefaultApp(); return .handled
        case "i": model.showInfo.toggle(); return .handled
        case "s": model.cycleSortOrder(); return .handled
        case "S": model.cycleSortOrder(forward: false); return .handled
        case "?": openWindow(id: "keys"); return .handled   // キーの一覧（⌘/ と同じ）
        // お気に入りのフォルダへ（1〜9 番目）
        case "1", "2", "3", "4", "5", "6", "7", "8", "9":
            model.openFavorite(at: Int(press.characters)! - 1)
            return .handled
        default: break
        }

        // トリミング中：Return でコピー（⇧ なら影も）・esc か T でやめる。ほかのキー（拡大・縮小・移動）はいつもどおり
        if model.isZoomed, zoom.cropping {
            if press.key == .return { model.copyCrop(shadow: press.modifiers.contains(.shift)); return .handled }
            if press.key == .escape || press.characters == "t" { zoom.endCrop(); return .handled }
        }

        if model.isZoomed {
            switch press.key {
            case .leftArrow, .upArrow: model.moveImage(by: -1); return .handled
            case .rightArrow, .downArrow: model.moveImage(by: 1); return .handled
            // Space は Finder のクイックルックと同じく、開く・閉じるのくり返し
            case .escape, .return, .space: closeZoom(); return .handled
            default: break
            }
            if isBackspace(press) { closeZoom(); return .handled }
            switch press.characters {
            case "p", "h", "k": model.moveImage(by: -1)
            case "n", "l", "j": model.moveImage(by: 1)
            case "q": closeZoom()
            // 見るだけの回転（r で右、R で左。ファイルは変えない）
            case "r": zoom.rotate(clockwise: true)
            case "R": zoom.rotate(clockwise: false)
            case "t": zoom.startCrop()   // トリミング
            case "e": model.startMarkup() // 書き込み
            case "+", "=", ";": zoom.zoomIn()
            case "-": zoom.zoomOut()
            case "0": zoom.actualSize()
            case "f": zoom.fitToWindow()
            default: return .ignored
            }
            return .handled
        }

        let extend = press.modifiers.contains(.shift)
        switch press.key {
        case .leftArrow: model.moveSelection(by: -1, extend: extend); return .handled
        case .rightArrow: model.moveSelection(by: 1, extend: extend); return .handled
        case .upArrow: model.moveSelection(by: -columnCount, extend: extend); return .handled
        case .downArrow: model.moveSelection(by: columnCount, extend: extend); return .handled
        case .return, .space: model.zoom(); return .handled
        case .escape: model.clearSelection(); return .handled
        default: break
        }
        if isBackspace(press) { model.goUp(); return .handled } // 上のフォルダへ（⌘↑ と同じ）
        switch press.characters {
        case "h": model.moveSelection(by: -1)
        case "l": model.moveSelection(by: 1)
        case "k": model.moveSelection(by: -columnCount)
        case "j": model.moveSelection(by: columnCount)
        case "r": model.reload()
        case "z": model.stepTileSize(larger: true)
        case "Z": model.stepTileSize(larger: false)
        default: return .ignored
        }
        return .handled
    }

    /// delete キー（⌫）。Mac のキーボードからは U+007F で来るので、SwiftUI の .delete（U+0008）と両方を見る
    private func isBackspace(_ press: KeyPress) -> Bool {
        press.key == .delete || press.characters == "\u{7F}" || press.characters == "\u{8}"
    }

    // MARK: - コピーの知らせ

    @ViewBuilder private var toast: some View {
        if let message = model.toast {
            Text(message)
                .uiFont(.callout, weight: .medium)
                .padding(.horizontal, 16)
                .padding(.vertical, 8)
                .background(.regularMaterial, in: Capsule())
                .padding(.bottom, 20)
                .transition(.move(edge: .bottom).combined(with: .opacity))
        }
    }
}

/// フォルダのタイルだけ、ドラッグした画像を受け取る（重ねている間は枠を出す）
private struct FolderDropTarget: ViewModifier {
    @Environment(FolderModel.self) private var model
    let item: ImageItem
    @Binding var dropTarget: ImageItem.ID?

    func body(content: Content) -> some View {
        if item.isFolder {
            content
                .overlay {
                    if dropTarget == item.id {
                        RoundedRectangle(cornerRadius: 10).stroke(Color.accentColor, lineWidth: 3)
                    }
                }
                .dropDestination(for: URL.self) { urls, _ in
                    model.move(DragSource.shared.originals(urls), into: item.url)
                } isTargeted: { targeted in
                    if targeted { dropTarget = item.id } else if dropTarget == item.id { dropTarget = nil }
                }
        } else {
            content
        }
    }
}

/// お気に入りのメニューの中身（ツールバーの ☆ とメニューバーの「お気に入り」で同じもの）
struct FavoritesMenuItems: View {
    @Environment(FolderModel.self) private var model

    var body: some View {
        Button(model.isFavorite ? "このフォルダをお気に入りから外す" : "このフォルダをお気に入りに追加") {
            model.toggleFavorite()
        }
        .keyboardShortcut("d")
        .disabled(model.folder == nil)
        if !model.favorites.isEmpty {
            Divider()
            ForEach(model.favorites.indices, id: \.self) { index in
                Button(model.favoriteTitle(at: index)) { model.openFavorite(at: index) }
            }
            Divider()
            // 見ながら振り分ける（⇧＋1〜9。キーはメニューに付けず、一覧で受け取る）
            Menu("選んでいる画像を移す") {
                ForEach(model.favorites.indices, id: \.self) { index in
                    Button(index < 9 ? "\(model.favoriteName(at: index))（⇧\(index + 1)）" : model.favoriteName(at: index)) {
                        model.moveToFavorite(at: index)
                    }
                }
            }
            .disabled(model.targets().isEmpty)
            Divider()
            Button("お気に入りを並べ替える…") {
                model.settingsTab = .favorites
                model.showSettings = true
            }
        }
    }
}

#Preview {
    ContentView()
        .environment(FolderModel())
}

/// 新しい版のお知らせ（窓の上の帯。Soroe の UpdateBanner と同じ形）
struct UpdateBanner: View {
    let info: UpdateInfo
    var onSkip: () -> Void
    var onClose: () -> Void

    var body: some View {
        HStack(spacing: 12) {
            Image(systemName: "sparkles").foregroundStyle(.tint)
            Text("新しい版 Hayami \(info.version) が出ています").bold()
            Spacer()
            Button("見る") { NSWorkspace.shared.open(info.url) }
                .buttonStyle(.borderedProminent)
            Button("この版は知らせない", action: onSkip)
            Button { onClose() } label: { Image(systemName: "xmark") }
                .buttonStyle(.borderless)
                .help("閉じる（次に起動したときにまた知らせます）")
        }
        .padding(.horizontal, 16).padding(.vertical, 8)
        .uiFont(.body)
        .background(.bar)
        .overlay(alignment: .bottom) { Divider() }
    }
}
