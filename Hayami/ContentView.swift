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
    @FocusState private var favoriteFilterFocused: Bool
    /// 拡大の倍率と回転（メニューの ⌘R ⌘L からも回せるよう、モデルが持つ）
    private var zoom: ZoomState { model.zoomState }
    @State private var gridWidth: CGFloat = 800
    /// gg の 1 回目の g を押した時刻
    @State private var lastG: Date?
    /// 画像をドラッグして重ねているフォルダのタイル（枠を出す）
    @State private var dropTarget: ImageItem.ID?
    /// ほかのアプリからドラッグしている間の、行き先
    @State private var dropHint: DropReceiver.Hint?
    /// 一覧の ⌘＋スクロールの見張りと、ピンチを始めたときのタイルの大きさ
    @State private var tileWheelMonitor: Any?
    @State private var tilePinchBase: Double?

    /// タイルの画像の大きさ（スライダー・⌘＋ ⌘− ・z / Z で変える）
    private var side: CGFloat { model.tileSize }
    private let spacing: CGFloat = 12
    private let padding: CGFloat = 16

    var body: some View {
        @Bindable var model = model
        HStack(spacing: 0) {
            if model.showSidebar { FavoritesSidebar(hint: $dropHint) }
            ZStack {
                content
                    .safeAreaInset(edge: .top, spacing: 0) { if model.showsTagBar { TagBar() } }
                if model.isZoomed, let item = model.selectedItem {
                    if let session = model.markup {
                        MarkupView(session: session, model: model)
                            .id(ObjectIdentifier(session))
                    } else {
                        Group {
                            if item.isVideo {
                                VideoView(url: item.url).id(item.url)
                            } else {
                                ZoomView(item: item, zoom: zoom, model: model)
                            }
                        }
                            .onTapGesture(count: 2) { closeZoom() }
                            .transition(.opacity)
                    }
                }
            }
                .frame(maxWidth: .infinity, maxHeight: .infinity)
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
            watchTileWheel()
        }
        .onDisappear {
            if let tileWheelMonitor { NSEvent.removeMonitor(tileWheelMonitor) }
            tileWheelMonitor = nil
        }
        .onKeyPress(phases: [.down, .repeat]) { press in handleKey(press) }
        // 書き込みを終えたら、キーを一覧・拡大表示に戻す
        .onChange(of: model.markup == nil) { _, ended in
            guard ended else { return }
            focused = false
            Task { focused = true }
        }
        .onChange(of: model.selection) { _, _ in zoom.reset() }
        .overlay { if model.showFavoritePopup { favoritePopup } }
        .overlay { if let popup = model.tagPopup { TagPopupView(popup: popup).id(popup.id) } }
        // タグの窓を閉じたら、キーを一覧・拡大表示に戻す
        .onChange(of: model.tagPopup == nil) { _, closed in
            guard closed else { return }
            focused = false
            Task { focused = true }
        }
        // ほかのアプリからのドロップは、表示中のフォルダへ
        .onDrop(of: DropReceiver.types, delegate: DropReceiver(model: model, folder: model.folder, hint: $dropHint))
        .overlay { if let dropHint { dropHintView(dropHint) } }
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

    /// 受け取れる印の枠と、行き先の名前
    private func dropHintView(_ hint: DropReceiver.Hint) -> some View {
        let name = FileManager.default.displayName(atPath: hint.folder.path)
        return RoundedRectangle(cornerRadius: 8)
            .stroke(hint.inside ? .clear : Color.accentColor, lineWidth: 3)
            .padding(3)
            .overlay(alignment: .bottom) {
                Text(hint.move ? "“\(name)” に移動" : "“\(name)” にコピー")
                    .uiFont(.body, weight: .medium)
                    .padding(.horizontal, 16).padding(.vertical, 8)
                    .background(.regularMaterial, in: Capsule())
                    .padding(.bottom, 20)
            }
            .allowsHitTesting(false)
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
                    .contextMenu {
                        Button("Finder で開く") { model.openFolderInFinder(crumb.url) }
                    }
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
        let videos = model.images.filter(\.isVideo).count
        var parts: [String] = []
        if model.isTagFiltering { parts.append(String(localized: "\(model.allItems.count { !$0.isFolder }) 個のうち")) }
        if model.images.count > videos || videos == 0 { parts.append(String(localized: "\(model.images.count - videos) 枚")) }
        if videos > 0 { parts.append(String(localized: "動画 \(videos) 本")) }
        if model.isLoading { parts.append(String(localized: "読み込み中…")) }
        if model.includesSubfolders, model.truncated { parts.append(String(localized: "多すぎるので一部だけ表示")) }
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
        } else if model.isZoomed, model.selectedItem?.isVideo != true {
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
        } else if model.items.isEmpty && model.isLoading {
            ProgressView("読み込んでいます…")
                .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if model.items.isEmpty && model.isTagFiltering {
            ContentUnavailableView {
                Label("この組み合わせの写真はありません", systemImage: "tag")
            } actions: {
                Button("すべて表示") { model.clearTagFilter() }
            }
            .frame(maxWidth: .infinity, maxHeight: .infinity)
        } else if model.items.isEmpty && model.groups.isEmpty && model.mediaFilter == .all {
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
            Button { model.showSidebar.toggle() } label: {
                Label("お気に入りを左に表示", systemImage: "sidebar.left")
            }
            .help("お気に入りを左に表示 / 隠す（⇧B）")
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
        }
        if #available(macOS 26.0, *) { ToolbarSpacer(.fixed) }
        ToolbarItemGroup {
            Toggle(isOn: Bindable(model).includesSubfolders) {
                Label("サブフォルダも表示", systemImage: "square.stack.3d.down.right")
            }
            .help("サブフォルダも表示")
            Picker("表示するもの", selection: Bindable(model).mediaFilter) {
                ForEach(MediaFilter.allCases) { filter in
                    Text(filter.title).tag(filter)
                }
            }
            .pickerStyle(.segmented)
            .help("表示するもの")
            Menu {
                Picker("並び順", selection: Bindable(model).sortOrder) {
                    ForEach(SortOrder.allCases) { order in
                        Text(order.title).tag(order)
                    }
                }
                .pickerStyle(.inline)
                if model.includesSubfolders {
                    Divider()
                    Toggle("フォルダの見出しで区切る", isOn: Bindable(model).separatesFolders)
                }
            } label: {
                Label("並び順", systemImage: "arrow.up.arrow.down")
            }
            Button { model.capture() } label: {
                Label("撮る", systemImage: "camera")
            }
            .help("スクリーンショットを撮る（x。⇧x なら開いているフォルダへ。Space で窓に切り替え）")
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
            Button { model.openTagPopup() } label: {
                Label("タグ", systemImage: "tag")
            }
            .help("選んでいる写真にタグを付ける（t）")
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
                    ForEach(model.groups) { group in
                        Section {
                            ForEach(group.items) { item in
                                tile(item)
                            }
                        } header: {
                            if model.includesSubfolders, model.separatesFolders {
                                GroupHeader(group: group, rootName: model.folder?.lastPathComponent ?? "", hint: $dropHint)
                            }
                        }
                    }
                }
                .padding(padding)
            }
            // トラックパッドのピンチでも、タイルを大きく / 小さく
            .simultaneousGesture(
                MagnifyGesture()
                    .onChanged { value in
                        guard !model.isZoomed else { return }
                        if tilePinchBase == nil { tilePinchBase = model.tileSize }
                        setTileSize((tilePinchBase ?? 180) * value.magnification)
                    }
                    .onEnded { _ in tilePinchBase = nil }
            )
            // すき間をクリックしたら選択を外す
            .background(Color.clear.contentShape(Rectangle()).onTapGesture { model.clearSelection() }
                .contextMenu {
                    Button("このフォルダを Finder で開く") { model.openFolderInFinder() }
                    Button("読み直す") { model.reload() }
                })
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { gridWidth = $0 }
            .onChange(of: model.selection) { _, selection in
                guard let selection else { return }
                withAnimation(.easeOut(duration: 0.15)) { proxy.scrollTo(selection) }
            }
        }
    }

    private func tile(_ item: ImageItem) -> some View {
        TileView(item: item, side: side, isSelected: model.isMarked(item),
                 isCurrent: model.selection == item.id && model.marked.count > 1,
                 tagLine: model.tagLine(item))
            .id(item.id)
            // 切れて見えない名前とタグも、マウスを乗せれば全部読める
            .help((item.group.isEmpty ? item.url.lastPathComponent : "\(item.group) / \(item.url.lastPathComponent)")
                  + (model.tags[item.url].map { "\n" + $0.joined(separator: "・") } ?? ""))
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
            .modifier(FolderDropTarget(item: item, dropTarget: $dropTarget, hint: $dropHint))
            .contextMenu {
                if !item.isVideo {
                    Button("画像をコピー") { model.copyImage(item) }
                }
                Button("ファイルをコピー") { model.copyFile(item) }
                Button("パスをコピー") { model.copyPath(item) }
                if !item.isFolder, !item.isVideo {
                    Divider()
                    Button("影を付けてコピー") { model.copyImageWithShadow(item) }
                    Button("影を付けて保存") { model.saveWithShadow(item) }
                    Button("JPEG に変えてコピー") { model.makeJPEG(item, copy: true) }
                    Button("JPEG に変えて保存") { model.makeJPEG(item, copy: false) }
                }
                if !item.isFolder, !item.isVideo {
                    Divider()
                    Button("タグ…") { model.openTagPopup(item) }
                    Button("タグをすべて外す") { model.removeAllTags(item) }
                        .disabled(!model.hasTags(item))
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

    private func moveRow(down: Bool, extend: Bool = false) {
        if model.includesSubfolders {
            model.moveRow(down: down, columns: columnCount, extend: extend)
        } else {
            model.moveSelection(by: down ? columnCount : -columnCount, extend: extend)
        }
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

    // MARK: - タイルの大きさ

    /// ⌘ を押しながらホイール（またはトラックパッドの 2 本指）で、タイルを大きく / 小さく。
    /// 拡大中は画像の倍率（ZoomView が受け取る）
    private func watchTileWheel() {
        guard tileWheelMonitor == nil else { return }
        tileWheelMonitor = NSEvent.addLocalMonitorForEvents(matching: .scrollWheel) { event in
            guard event.modifierFlags.contains(.command), !model.isZoomed, model.markup == nil,
                  event.window?.attachedSheet == nil, event.window === NSApp.mainWindow else { return event }
            let delta = event.scrollingDeltaY
            if delta != 0 {
                if event.hasPreciseScrollingDeltas {
                    setTileSize(model.tileSize * exp(delta * 0.005))
                } else {
                    model.stepTileSize(larger: delta > 0)
                }
            }
            return nil
        }
    }

    private func setTileSize(_ size: Double) {
        let range = FolderModel.tileSizeRange
        model.tileSize = min(max(size, range.lowerBound), range.upperBound)
    }

    // MARK: - キー

    /// TUI 版 tilev と同じキー。⌘ などが付いたキーはメニューに任せる
    /// キーボードの上の段の数字キー（keyCode → 数字。JIS・US とも同じ位置）
    private static let digitKeyCodes: [UInt16: Int] = [18: 1, 19: 2, 20: 3, 21: 4, 23: 5, 22: 6, 26: 7, 28: 8, 25: 9]

    private func handleKey(_ press: KeyPress) -> KeyPress.Result {
        guard press.modifiers.isDisjoint(with: [.command, .option, .control]) else { return .ignored }
        // お気に入りの一覧が出ているときは、ここで全部受ける（後ろの画面を動かさない）
        if model.showFavoritePopup { return handleFavoritePopupKey(press) }
        if model.tagPopup != nil { return .ignored }   // タグの窓の入力欄が受け取る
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

        // ⇧＋0：選んでいる画像を撮影の保存先へ（0 はキーボードの 29、テンキーは 82）
        if press.modifiers.contains(.shift), let event = NSApp.currentEvent, event.type == .keyDown,
           event.keyCode == 29 || event.keyCode == 82 {
            model.moveToCaptureFolder()
            return .handled
        }

        // どちらの画面でも使うキー
        switch press.characters {
        // 撮影の保存先へ（拡大中の 0 は「最初から」などに使うので、一覧のときだけ）
        case "0" where !model.isZoomed: model.openCaptureFolder(); return .handled
        case "x": model.capture(); return .handled   // 撮る
        case "X": model.capture(here: true); return .handled   // 撮って、開いているフォルダへ
        case "b": model.openFavoritePopup(); return .handled   // お気に入りの一覧
        case "B": model.showSidebar.toggle(); return .handled   // 左のお気に入り
        case "y": model.copyImage(); return .handled
        case "Y": model.copyFile(); return .handled
        case "c": model.copyPath(); return .handled
        case "o": model.openInDefaultApp(); return .handled
        case "O": model.openFolderInFinder(); return .handled   // 表示中のフォルダを Finder で
        case "i": model.showInfo.toggle(); return .handled
        case "s": model.cycleSortOrder(); return .handled
        case "S": model.cycleSortOrder(forward: false); return .handled
        case "T" where !zoom.cropping: model.openTagPopup(); return .handled   // タグ（拡大中の t はトリミングなので ⇧）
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

        // 動画の拡大中：⇧Space で再生 / 一時停止、⇧← ⇧→ で 10 秒、↑↓ で音量、m で音のオン / オフ。画像だけのキーは何もしない
        if model.isZoomed, model.selectedItem?.isVideo == true {
            // 再生していないとき（開けない・準備中）の ↑↓ は、いつもどおり前後へ
            if model.videoPlayer != nil {
                switch press.key {
                case .upArrow: model.changeVideoVolume(by: 0.1); return .handled
                case .downArrow: model.changeVideoVolume(by: -0.1); return .handled
                default: break
                }
                if press.characters == "m" { model.toggleVideoMute(); return .handled }
                if press.characters == "0" { model.restartVideo(); return .handled }
            }
            if press.modifiers.contains(.shift) {
                switch press.key {
                case .space: model.togglePlay(); return .handled
                case .leftArrow: model.seekVideo(by: -10); return .handled
                case .rightArrow: model.seekVideo(by: 10); return .handled
                default: break
                }
            }
            if ["r", "R", "t", "e", "+", "=", ";", "-", "0", "f"].contains(press.characters) { return .handled }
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
        case .upArrow: moveRow(down: false, extend: extend); return .handled
        case .downArrow: moveRow(down: true, extend: extend); return .handled
        case .return, .space: model.zoom(); return .handled
        case .escape:   // 絞り込みをやめる → 選ぶのをやめる
            if model.isTagFiltering { model.clearTagFilter() } else { model.clearSelection() }
            return .handled
        default: break
        }
        if isBackspace(press) { model.goUp(); return .handled } // 上のフォルダへ（⌘↑ と同じ）
        switch press.characters {
        case "h": model.moveSelection(by: -1)
        case "l": model.moveSelection(by: 1)
        case "k": moveRow(down: false)
        case "j": moveRow(down: true)
        case "r": model.reload()
        case "t": model.openTagPopup()
        case "z": model.stepTileSize(larger: true)
        case "Z": model.stepTileSize(larger: false)
        case "v": model.cycleMediaFilter()                 // すべて → 写真 → 動画
        case "V": model.cycleMediaFilter(forward: false)
        case "u": model.includesSubfolders.toggle()        // サブフォルダも表示
        default: return .ignored
        }
        return .handled
    }

    /// お気に入りの一覧が出ているときのキー
    private func handleFavoritePopupKey(_ press: KeyPress) -> KeyPress.Result {
        // 絞り込みの入力欄が受け取る（esc・↑↓・Return は入力欄の側で扱う）
        if model.isFavoriteFiltering { return .ignored }
        if press.phase == .repeat, press.characters != "j", press.characters != "k",
           press.key != .upArrow, press.key != .downArrow { return .handled }
        let shift = press.modifiers.contains(.shift)
        switch press.key {
        case .escape: model.closeFavoritePopup(); return .handled
        case .return: model.chooseSelectedFavorite(move: shift); return .handled
        case .downArrow: model.moveFavoriteIndex(by: 1); return .handled
        case .upArrow: model.moveFavoriteIndex(by: -1); return .handled
        default: break
        }
        // ⇧＋数字は、文字ではなくキーの位置で見る（JIS と US で違うため）
        if shift, let event = NSApp.currentEvent, event.type == .keyDown {
            let number = Self.digitKeyCodes[event.keyCode] ?? (event.keyCode == 29 || event.keyCode == 82 ? 0 : nil)
            if let number, let entry = model.favoriteEntries.first(where: { $0.number == "\(number)" }) {
                model.chooseFavorite(entry, move: true)
            }
            return .handled
        }
        switch press.characters {
        case "j": model.moveFavoriteIndex(by: 1)
        case "k": model.moveFavoriteIndex(by: -1)
        case "/":
            model.isFavoriteFiltering = true
            favoriteFilterFocused = true
        case "0", "1", "2", "3", "4", "5", "6", "7", "8", "9":
            if let entry = model.favoriteEntries.first(where: { $0.number == press.characters }) {
                model.chooseFavorite(entry, move: false)
            }
        default: break
        }
        return .handled
    }

    /// 真ん中に出すお気に入りの一覧
    private var favoritePopup: some View {
        let entries = model.favoriteEntries
        return ZStack {
            Color.black.opacity(0.35).ignoresSafeArea()
                .onTapGesture { model.closeFavoritePopup(); focused = true }
            VStack(alignment: .leading, spacing: 8) {
                Text("お気に入り").font(.headline).padding(.leading, 2)
                if model.isFavoriteFiltering {
                    TextField("絞り込み", text: Bindable(model).favoriteFilter)
                        .textFieldStyle(.roundedBorder)
                        .focused($favoriteFilterFocused)
                        .onChange(of: model.favoriteFilter) { _, _ in model.favoriteIndex = 0 }
                        .onKeyPress(.escape) { model.endFavoriteFilter(); focused = true; return .handled }   // 絞り込みだけやめる
                        .onKeyPress(.downArrow) { model.moveFavoriteIndex(by: 1); return .handled }
                        .onKeyPress(.upArrow) { model.moveFavoriteIndex(by: -1); return .handled }
                        .onKeyPress(.return) {
                            model.chooseSelectedFavorite(move: NSEvent.modifierFlags.contains(.shift)); focused = true
                            return .handled
                        }
                }
                ScrollViewReader { proxy in
                    ScrollView {
                        LazyVStack(alignment: .leading, spacing: 2) {
                            ForEach(Array(entries.enumerated()), id: \.element.id) { position, entry in
                                HStack(spacing: 8) {
                                    Text(entry.number).foregroundStyle(.secondary).frame(width: 22, alignment: .leading)
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(entry.name)
                                        Text(entry.url.path).font(.caption).foregroundStyle(.secondary)
                                            .lineLimit(1).truncationMode(.middle)
                                    }
                                    Spacer(minLength: 0)
                                }
                                .padding(.horizontal, 8).padding(.vertical, 5)
                                .background(position == model.favoriteIndex ? Color.accentColor.opacity(0.3) : .clear,
                                            in: RoundedRectangle(cornerRadius: 6))
                                .contentShape(Rectangle())
                                .onTapGesture { model.chooseFavorite(entry, move: false); focused = true }
                                .id(position)
                            }
                        }
                    }
                    .frame(maxHeight: 360)
                    .onChange(of: model.favoriteIndex) { _, index in proxy.scrollTo(index) }
                }
                Text("j k ↑↓ 選ぶ   Return 開く   ⇧Return 画像を移す   0〜9 すぐ行く   / 絞り込み   esc やめる")
                    .font(.caption).foregroundStyle(.secondary).padding(.leading, 2).padding(.top, 4)
            }
            .padding(14)
            .frame(minWidth: 440, maxWidth: 640)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(.separator))
        }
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

/// サブフォルダも出すときの見出し。画像をドロップすると、そのフォルダへ移す（⌘Z で戻せる）
private struct GroupHeader: View {
    @Environment(FolderModel.self) private var model
    let group: ItemGroup
    let rootName: String
    @Binding var hint: DropReceiver.Hint?
    @State private var targeted = false

    var body: some View {
        HStack(spacing: 8) {
            Image(systemName: targeted ? "folder.fill" : "folder")
            Text(group.name.isEmpty ? rootName : group.name)
            Text("\(group.items.count)").foregroundStyle(.secondary)
            VStack { Divider() }
        }
        .uiFont(.callout, weight: .semibold)
        .padding(.vertical, 6).padding(.horizontal, 6)
        .padding(.top, 4)
        .background(RoundedRectangle(cornerRadius: 8).fill(Color.accentColor.opacity(targeted ? 0.25 : 0)))
        .contentShape(Rectangle())
        .onDrop(of: DropReceiver.types, delegate: DropReceiver(model: model, folder: group.folder, isFolderItem: true,
                                                               hint: $hint, highlight: { targeted = $0 }))
    }
}

/// フォルダのタイルだけ、ドラッグした画像を受け取る（重ねている間は枠を出す）
private struct FolderDropTarget: ViewModifier {
    @Environment(FolderModel.self) private var model
    let item: ImageItem
    @Binding var dropTarget: ImageItem.ID?
    @Binding var hint: DropReceiver.Hint?

    func body(content: Content) -> some View {
        if item.isFolder {
            content
                .overlay {
                    if dropTarget == item.id {
                        RoundedRectangle(cornerRadius: 10).stroke(Color.accentColor, lineWidth: 3)
                    }
                }
                .onDrop(of: DropReceiver.types, delegate: DropReceiver(
                    model: model, folder: item.url, isFolderItem: true, hint: $hint, highlight: { targeted in
                        if targeted { dropTarget = item.id } else if dropTarget == item.id { dropTarget = nil }
                    }))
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
        Divider()
        Button("撮影の保存先：\(FileManager.default.displayName(atPath: model.captureFolder.path))（0）") {
            model.openCaptureFolder()
        }
        if !model.favorites.isEmpty {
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
