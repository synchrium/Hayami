//
//  HayamiApp.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import SwiftUI

@main
struct HayamiApp: App {
    @State private var model = FolderModel()

    var body: some Scene {
        Window("Hayami", id: "main") {
            ContentView()
                .environment(model)
                .environment(\.uiScale, model.uiScale)
                .onAppear { UIScaleKeys.install(model) }
        }
        .defaultSize(width: 1000, height: 700)
        .commands {
            // 「Hayami」メニュー（「Hayami について」の下）
            // 設定はメインの窓のシート（後ろに隠れて迷子にならないように）
            CommandGroup(replacing: .appSettings) {
                Button("設定…") { model.showSettings = true }
                    .keyboardShortcut(",")
            }
            CommandGroup(after: .appInfo) {
                Button("新しい版を確かめる…") { Task { await model.checkForUpdate(force: true) } }
            }
            CommandGroup(replacing: .newItem) {
                Button("フォルダを開く…") { model.chooseFolder() }
                    .keyboardShortcut("o")
                Button("スクリーンショットのフォルダを開く") { model.open(FolderModel.screenshotFolder()) }
                    .keyboardShortcut("o", modifiers: [.command, .shift])
                Button("このフォルダを Finder で開く") { model.openFolderInFinder() }
                    .keyboardShortcut("e")
                    .disabled(model.folder == nil)
                Button("新規フォルダ") { model.newFolder() }
                    .keyboardShortcut("n", modifiers: [.command, .shift])
                    .disabled(model.folder == nil)
                // Windows のエクスプローラーと同じ F2（Return は拡大のまま）
                Button("名前を変更…") {
                    if let markup = model.markup { markup.view?.editText() } else { model.rename() }
                }
                    .keyboardShortcut(KeyEquivalent(Character(UnicodeScalar(NSF2FunctionKey)!)), modifiers: [])
                    .disabled(model.selectedItem == nil)
                Button("タグ…") { model.openTagPopup() }
                    .disabled(model.selectedItem == nil || model.markup != nil)
                Button("タグをすべて外す") { model.removeAllTags() }
                    .disabled(model.markup != nil || !model.hasTags())
                Divider()
                // Finder と同じ ⌘⌫（delete だけは「上のフォルダへ」）
                Button("ゴミ箱に入れる") { model.moveToTrash() }
                    .keyboardShortcut(.delete, modifiers: .command)
                    .disabled(!model.canTrash)
            }
            // 「取り消す」は、ゴミ箱に入れた・フォルダへ移したのを戻すだけ
            CommandGroup(replacing: .undoRedo) {
                Button(model.markup == nil ? model.undoTitle : String(localized: "取り消す")) { model.undo() }
                    .keyboardShortcut("z")
                    .disabled(!model.canUndo && model.markup == nil)
                Button("やり直す") { model.markup?.redo() }
                    .keyboardShortcut("z", modifiers: [.command, .shift])
                    .disabled(model.markup == nil)
            }
            // 「編集」のコピーを、Hayami の 3 つのコピーに置き換える（キーは Finder に合わせる）
            // ただし、文字を書いている最中（名前の変更など）は、⌘X・⌘C・⌘V・⌘A を文字の欄に渡す
            CommandGroup(replacing: .pasteboard) {
                Button("切り取り") { _ = textEditing(#selector(NSText.cut(_:))) }
                    .keyboardShortcut("x")
                Button("画像をコピー") { if !textEditing(#selector(NSText.copy(_:))) { model.copyImage() } }
                    .keyboardShortcut("c")
                    .disabled(model.selectedItem == nil)
                Button("ファイルをコピー") { model.copyFile() }
                    .keyboardShortcut("c", modifiers: [.command, .shift])
                    .disabled(model.selectedItem == nil)
                Button("パスをコピー") { model.copyPath() }
                    .keyboardShortcut("c", modifiers: [.command, .option])
                    .disabled(model.selectedItem == nil)
                // Mac で窓を撮ったときのような影（⇧⌘4 の範囲のスクショにも）
                Button("影を付けてコピー") { model.copyImageWithShadow() }
                    .keyboardShortcut("c", modifiers: [.command, .control])
                    .disabled(model.selectedItem?.isFolder ?? true)
                Button("影を付けて保存") { model.saveWithShadow() }
                    .disabled(model.selectedItem?.isFolder ?? true)
                Button("JPEG に変えてコピー") { model.makeJPEG(copy: true) }
                    .disabled(model.selectedItem?.isFolder ?? true)
                Button("JPEG に変えて保存") { model.makeJPEG(copy: false) }
                    .disabled(model.selectedItem?.isFolder ?? true)
                // トリミング（拡大表示で T）中だけ：切り取った分を保存
                Button(model.markup == nil ? "切り取って保存" : "書き込みを保存") { model.saveCrop(shadow: false) }
                    .keyboardShortcut("s")
                    .disabled(!(model.markup != nil || (model.isZoomed && model.zoomState.cropping)))
                Button("切り取って影を付けて保存") { model.saveCrop(shadow: true) }
                    .keyboardShortcut("s", modifiers: [.command, .shift])
                    .disabled(!(model.markup != nil || (model.isZoomed && model.zoomState.cropping)))
                Button("貼り付け") { _ = textEditing(#selector(NSText.paste(_:))) }
                    .keyboardShortcut("v")
                Divider()
                Button("すべてを選択") { if !textEditing(#selector(NSText.selectAll(_:))) { model.selectAll() } }
                    .keyboardShortcut("a")
                    .disabled(model.items.isEmpty)
            }
            CommandGroup(after: .toolbar) {
                Button(model.isZoomed ? "一覧に戻る" : "拡大") {
                    if model.isZoomed { model.isZoomed = false } else { model.zoom() }
                }
                .disabled(model.items.isEmpty)
                Button(model.showInfo ? "詳細を隠す" : "詳細を表示") { model.showInfo.toggle() }
                    .keyboardShortcut("i")
                Toggle("お気に入りを左に表示", isOn: Bindable(model).showSidebar)
                Toggle("サブフォルダも表示", isOn: Bindable(model).includesSubfolders)
                Toggle("フォルダの見出しで区切る", isOn: Bindable(model).separatesFolders)
                    .disabled(!model.includesSubfolders)
                Picker("並び順", selection: Bindable(model).sortOrder) {
                    ForEach(SortOrder.allCases) { order in
                        Text(order.title).tag(order)
                    }
                }
                Button("スクリーンショットを撮る") { model.capture() }
                    .keyboardShortcut("s", modifiers: [.command, .option])
                Button("撮って、開いているフォルダに入れる") { model.capture(here: true) }
                    .disabled(model.folder == nil)
                Divider()
                // 一覧ではタイルの大きさ、拡大中は画像の倍率（プレビューと同じ ⌘＋ ⌘− ⌘0 ⌘9）
                Button(model.isZoomed ? "拡大する" : "タイルを大きく") {
                    if let markup = model.markup { markup.view?.zoom(by: 1.25) }
                    else if model.isZoomed { model.zoomState.zoomIn() } else { model.stepTileSize(larger: true) }
                }
                .keyboardShortcut("+")
                Button(model.isZoomed ? "縮小する" : "タイルを小さく") {
                    if let markup = model.markup { markup.view?.zoom(by: 1 / 1.25) }
                    else if model.isZoomed { model.zoomState.zoomOut() } else { model.stepTileSize(larger: false) }
                }
                .keyboardShortcut("-")
                Button(model.isZoomed ? "実際のサイズ" : "タイルを標準の大きさに") {
                    if let markup = model.markup { markup.view?.actualSize() }
                    else if model.isZoomed { model.zoomState.actualSize() } else { model.resetTileSize() }
                }
                .keyboardShortcut("0")
                Button("窓に合わせる") {
                    if let markup = model.markup { markup.view?.fitToWindow() } else { model.zoomState.fitToWindow() }
                }
                    .keyboardShortcut("9")
                    .disabled(!model.isZoomed)
                Divider()
                // 画面の大きさ（詳細の欄などの文字。画像・タイルの ⌘＋ とは別。Hikae の「画面全体の大きさ」と同じキー）
                Button("画面を大きく") { model.stepUIScale(larger: true) }
                    .keyboardShortcut("+", modifiers: [.command, .control])
                Button("画面を小さく") { model.stepUIScale(larger: false) }
                    .keyboardShortcut("-", modifiers: [.command, .control])
                Button("画面を標準の大きさに") { model.resetUIScale() }
                    .keyboardShortcut("0", modifiers: [.command, .control])
                Divider()
                // ⌘R：一覧では読み直す、拡大中はプレビューと同じく右に回転（⌘L で左）
                Button(model.isZoomed ? "右に回転" : "読み直す") {
                    if model.isZoomed { model.zoomState.rotate(clockwise: true) } else { model.reload() }
                }
                .keyboardShortcut("r")
                .disabled(model.markup != nil)
                Button("左に回転") { model.zoomState.rotate(clockwise: false) }
                    .keyboardShortcut("l")
                    .disabled(!model.isZoomed || model.markup != nil)
            }
            // ヘルプメニュー（macOS の検索欄の下に）
            CommandGroup(replacing: .help) {
                HelpMenuItems()
            }
            // Finder と同じ「移動」メニュー
            CommandMenu("移動") {
                Button("上のフォルダへ") { model.goUp() }
                    .keyboardShortcut(.upArrow, modifiers: .command)
                    .disabled(!model.canGoUp)
            }
            // ブラウザのブックマークと同じく ⌘D で足す。1〜9 のキーで開く
            CommandMenu("お気に入り") {
                FavoritesMenuItems()
                    .environment(model)
            }
        }
        // キーの一覧（ヘルプ ▸ キーの一覧 ⌘/・一覧で ?）
        Window("キーの一覧", id: "keys") {
            KeyHelpView()
                .environment(model)
        }
        .defaultSize(width: 600, height: 680)
    }
}

/// 文字を書いている最中（名前の変更の欄など）なら、編集のキーをその欄に渡す。渡したら true
@MainActor
func textEditing(_ action: Selector) -> Bool {
    guard let w = NSApp.keyWindow ?? NSApp.modalWindow, w.firstResponder is NSText else { return false }
    return NSApp.sendAction(action, to: nil, from: nil)
}
