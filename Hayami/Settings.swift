//
//  Settings.swift
//  Hayami
//
//  Created by synchrium on 2026/12/05
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

// MARK: - 画面の大きさ（⌃⌘＋ ⌃⌘− ⌃⌘0）

/// 自分で描いている部分（詳細の欄・タイルの名前・パスバー・ステータスバー・知らせ）の文字の倍率。
/// 上のツールバーと信号機は macOS が描くので変わらない
private struct UIScaleKey: EnvironmentKey {
    static let defaultValue: Double = 1
}

extension EnvironmentValues {
    var uiScale: Double {
        get { self[UIScaleKey.self] }
        set { self[UIScaleKey.self] = newValue }
    }
}

/// macOS の文字の種類ごとの大きさ（ポイント）。倍率を掛けて使う
private func baseSize(_ style: Font.TextStyle) -> CGFloat {
    switch style {
    case .largeTitle: 26
    case .title: 22
    case .title2: 17
    case .title3: 15
    case .headline, .body: 13
    case .callout: 12
    case .subheadline: 11
    case .footnote, .caption, .caption2: 10
    @unknown default: 13
    }
}

private struct UIFont: ViewModifier {
    @Environment(\.uiScale) private var scale
    let style: Font.TextStyle
    let weight: Font.Weight?

    func body(content: Content) -> some View {
        content.font(.system(size: baseSize(style) * scale, weight: weight ?? (style == .headline ? .bold : .regular)))
    }
}

extension View {
    /// 画面の大きさの設定に合わせた文字（.font(.caption) の代わり）
    func uiFont(_ style: Font.TextStyle, weight: Font.Weight? = nil) -> some View {
        modifier(UIFont(style: style, weight: weight))
    }
}

/// ⌃⌘＋ ⌃⌘− ⌃⌘0 をキーの位置で受ける。
/// ⌘＋ は JIS 配列で macOS が ; のキーに読み替えてくれるが、⌃ が付くと読み替えられず ⌃⇧⌘; を押すことになる。
/// そこでメニューより先に、; のキー（US 配列は = のキー）・- のキー・0 のキーを見る（Shift はあってもなくてもよい）
@MainActor
enum UIScaleKeys {
    private static var monitor: Any?

    static func install(_ model: FolderModel) {
        guard monitor == nil else { return }
        monitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { event in
            // 設定の窓・キーの一覧は Esc でも閉じる（Mac の決まりは ⌘W。Windows 版とそろえるため。
            // ドラッグ中やメニューを開いているあいだの Esc はそちらが先に受け取るので、ここには来ない）
            if event.keyCode == 53, let window = event.window, EscClosableWindows.contains(window),
               event.modifierFlags.intersection([.command, .control, .option, .shift]).isEmpty {
                window.performClose(nil)
                return nil
            }
            let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask).subtracting([.capsLock, .numericPad, .function, .shift])
            guard mods == [.command, .control] else { return event }
            switch event.keyCode {
            case 41, 24, 69: model.stepUIScale(larger: true)    // ; のキー（JIS・US）・= のキー（US）・テンキーの＋
            case 27, 78: model.stepUIScale(larger: false)       // - のキー・テンキーの−
            case 29, 82: model.resetUIScale()                   // 0 のキー・テンキーの 0
            default: return event
            }
            return nil
        }
    }
}

// MARK: - 設定の窓（⌘,）

enum SettingsTab: Hashable {
    case appearance, list, favorites, other
}

/// 設定の窓。項目が増えたらタブに足していく
struct SettingsView: View {
    @Environment(FolderModel.self) private var model

    var body: some View {
        @Bindable var model = model
        TabView(selection: $model.settingsTab) {
            appearanceTab.tabItem { Label("見た目", systemImage: "paintbrush") }.tag(SettingsTab.appearance)
            listTab.tabItem { Label("一覧", systemImage: "square.grid.2x2") }.tag(SettingsTab.list)
            FavoritesSettings().tabItem { Label("お気に入り", systemImage: "star") }.tag(SettingsTab.favorites)
            otherTab.tabItem { Label("その他", systemImage: "gearshape") }.tag(SettingsTab.other)
        }
        // シートには題の帯がないので、タブが上の縁に貼り付かないように余白を足す
        .padding(.top, 16)
        // 下に［閉じる］（Esc）。⌘W でも閉じる
        .safeAreaInset(edge: .bottom, spacing: 0) {
            HStack {
                Spacer()
                Button("閉じる") { model.showSettings = false }
                    .keyboardShortcut(.cancelAction)
                Button("") { model.showSettings = false }
                    .keyboardShortcut("w")
                    .frame(width: 0, height: 0)
                    .opacity(0)
                    .accessibilityHidden(true)
            }
            .padding(12)
        }
        // 画面の大きさに合わせる：中身の文字と窓の幅（上のタブは macOS が描くので変わらない）
        .uiFont(.body)
        .controlSize(model.uiScale >= 1.3 ? .large : .regular)
        .environment(\.uiScale, model.uiScale)
        .frame(width: 460 * model.uiScale)
            }

    private var appearanceTab: some View {
        @Bindable var model = model
        return Form {
            Picker("外観", selection: $model.appearance) {
                ForEach(Appearance.allCases) { Text($0.title).tag($0) }
            }
            LabeledContent("画面の大きさ") {
                HStack {
                    Button { model.stepUIScale(larger: false) } label: { Image(systemName: "minus") }
                        .disabled(model.uiScale <= FolderModel.uiScaleSteps.first!)
                    Text(verbatim: "\(Int((model.uiScale * 100).rounded()))%")
                        .monospacedDigit()
                        .frame(minWidth: 48 * model.uiScale)
                    Button { model.stepUIScale(larger: true) } label: { Image(systemName: "plus") }
                        .disabled(model.uiScale >= FolderModel.uiScaleSteps.last!)
                    Button("標準に戻す") { model.resetUIScale() }
                        .disabled(model.uiScale == 1)
                }
            }
            Text("詳細の欄・タイルの名前・パスバー・ステータスバーの文字が大きくなります（⌃⌘＋ ⌃⌘− ⌃⌘0）。上のツールバーは変わりません。")
                .uiFont(.caption)
                .foregroundStyle(.secondary)
        }
        .formStyle(.grouped)
    }

    private var listTab: some View {
        @Bindable var model = model
        return Form {
            Picker("タイルの大きさ", selection: $model.tileSize) {
                ForEach(FolderModel.tileSizeSteps, id: \.self) { size in
                    Text(verbatim: "\(Int(size))").tag(size)
                }
                // スライダーで段階の間にしたときも選べるように
                if !FolderModel.tileSizeSteps.contains(model.tileSize) {
                    Text(verbatim: "\(Int(model.tileSize))").tag(model.tileSize)
                }
            }
            Picker("並び順", selection: $model.sortOrder) {
                ForEach(SortOrder.allCases) { Text($0.title).tag($0) }
            }
            Toggle("詳細の欄を出す", isOn: $model.showInfo)
        }
        .formStyle(.grouped)
    }

    private var otherTab: some View {
        @Bindable var model = model
        return Form {
            Toggle("新しい版を自動で確かめる（1 日 1 回）", isOn: $model.checkUpdates)
            LabeledContent("") {
                Button("今すぐ確かめる") { Task { await model.checkForUpdate(force: true) } }
            }
        }
        .formStyle(.grouped)
    }
}

/// 設定の窓の「お気に入り」タブ：ドラッグか ↑ ↓ で並べ替え、− で外す。番号は 1〜9（開く）・⇧1〜9（移す）のキー
private struct FavoritesSettings: View {
    @Environment(FolderModel.self) private var model
    @Environment(\.uiScale) private var uiScale
    @State private var selection: Int?

    var body: some View {
        VStack(alignment: .leading, spacing: 8) {
            // 0 番：撮った画像の保存先（並べ替えや削除はできないので、一覧とは別に置く）
            HStack(spacing: 10) {
                Text(verbatim: "0").monospacedDigit().foregroundStyle(.secondary)
                Text("撮影の保存先：\(FileManager.default.displayName(atPath: model.captureFolder.path))")
                    .lineLimit(1)
                    .truncationMode(.middle)
                    .help(model.captureFolder.path)
                Spacer()
                Button("変更…") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = true
                    panel.canChooseFiles = false
                    panel.canCreateDirectories = true
                    panel.directoryURL = model.captureFolder
                    if panel.runModal() == .OK, let url = panel.url { model.captureFolderPath = url.path }
                }
                Button("元に戻す") { model.captureFolderPath = nil }
                    .disabled(model.captureFolderPath == nil)
            }
            if model.favorites.isEmpty {
                Text("お気に入りはまだありません。フォルダを開いて ⌘D で追加できます。")
                    .foregroundStyle(.secondary)
                    .frame(maxWidth: .infinity, minHeight: 200 * uiScale)
            } else {
                List(selection: $selection) {
                    ForEach(model.favorites.indices, id: \.self) { index in
                        HStack(spacing: 10) {
                            Text(verbatim: index < 9 ? "\(index + 1)" : "")
                                .uiFont(.body)   // 一覧（List）の中には外の文字の大きさが届かないので、1 つずつ付ける
                                .monospacedDigit()
                                .foregroundStyle(.secondary)
                                .frame(width: 16 * uiScale, alignment: .trailing)
                            Image(systemName: "folder")
                                .uiFont(.body)
                                .foregroundStyle(.secondary)
                            VStack(alignment: .leading, spacing: 1) {
                                Text(verbatim: model.favoriteName(at: index))
                                    .uiFont(.body)
                                Text(verbatim: (model.favorites[index].path as NSString).abbreviatingWithTildeInPath)
                                    .uiFont(.caption)
                                    .foregroundStyle(.secondary)
                                    .lineLimit(1)
                                    .truncationMode(.middle)
                            }
                        }
                        .padding(.vertical, 2)
                        .tag(index)
                    }
                    .onMove { source, destination in
                        let picked = selection.map { model.favorites[$0] }
                        model.moveFavorites(from: source, to: destination)
                        selection = picked.flatMap { url in model.favorites.firstIndex(of: url) }
                    }
                }
                .listStyle(.bordered(alternatesRowBackgrounds: true))
                .frame(minHeight: 240 * uiScale)
            }
            HStack(spacing: 6) {
                Button { move(by: -1) } label: { Image(systemName: "arrow.up") }
                    .help("上へ")
                    .disabled((selection ?? 0) <= 0)
                Button { move(by: 1) } label: { Image(systemName: "arrow.down") }
                    .help("下へ")
                    .disabled(selection.map { $0 >= model.favorites.count - 1 } ?? true)
                Button {
                    if let i = selection {
                        model.removeFavorite(at: i)
                        selection = model.favorites.isEmpty ? nil : min(i, model.favorites.count - 1)
                    }
                } label: { Image(systemName: "minus") }
                    .help("お気に入りから外す（フォルダは消えません）")
                    .disabled(selection == nil)
                Spacer()
            }
            Text("ドラッグか ↑ ↓ で並べ替えると、番号（1〜9 で開く・⇧1〜9 で移す）も並んだ順になります。")
                .uiFont(.caption)
                .foregroundStyle(.secondary)
        }
        .padding(20)
    }

    private func move(by offset: Int) {
        guard let i = selection else { return }
        selection = model.moveFavorite(at: i, by: offset)
    }
}
