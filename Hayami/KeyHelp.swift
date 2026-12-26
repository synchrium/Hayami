//
//  KeyHelp.swift
//  Hayami
//
//  Created by synchrium on 2026/12/05
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// キーの一覧（ヘルプ ▸ キーの一覧 ⌘/・一覧で ?）。
/// キーを変えたら、ここも合わせて直す（ContentView の handleKey と HayamiApp のメニュー）
struct KeyHelpView: View {
    @Environment(FolderModel.self) private var model
    @State private var query = ""

    private struct Row: Identifiable {
        let id = UUID()
        let keys: String
        let ja: String
        let en: String
    }

    private struct Section: Identifiable {
        let id = UUID()
        let ja: String
        let en: String
        let rows: [Row]
    }

    private static let isJapanese = (Bundle.main.preferredLocalizations.first ?? "ja").hasPrefix("ja")

    private static let sections: [Section] = [
        Section(ja: "一覧", en: "Grid", rows: [
            Row(keys: "← → ↑ ↓   h l k j", ja: "画像を選ぶ（⇧＋矢印で範囲を広げる）", en: "Select an image (⇧+arrows to extend)"),
            Row(keys: "g g   G   Home   End", ja: "最初 / 最後の画像へ", en: "Go to the first / last image"),
            Row(keys: "Return   Space", ja: "拡大する", en: "Open the image large"),
            Row(keys: "t   ⇧T", ja: "選んでいる写真にタグを付ける / 外す", en: "Add / remove tags"),
            Row(keys: "Esc", ja: "タグの絞り込みをやめる・選ぶのをやめる", en: "Clear the tag filter / deselect"),
            Row(keys: "delete   ⌘↑", ja: "上のフォルダへ", en: "Go to the enclosing folder"),
            Row(keys: "r   ⌘R", ja: "読み直す", en: "Reload"),
            Row(keys: "z   Z", ja: "タイルを大きく / 小さく", en: "Bigger / smaller tiles"),
            Row(keys: "⌘A", ja: "すべてを選ぶ", en: "Select all"),
            Row(keys: "s   S", ja: "並び順を変える", en: "Change the sort order"),
            Row(keys: "v   V", ja: "すべて・写真・動画を切り替える（順に / 逆に）", en: "Cycle All / Photos / Videos (forward / back)"),
            Row(keys: "u", ja: "サブフォルダも表示 / やめる", en: "Include / exclude subfolders"),
            Row(keys: "i   ⌘I", ja: "詳細の欄を出す / 隠す", en: "Show / hide the info panel"),
            Row(keys: "o", ja: "いつものアプリで開く", en: "Open in the default app"),
        ]),
        Section(ja: "拡大中", en: "Large view", rows: [
            Row(keys: "← → ↑ ↓   h l k j   p n", ja: "前 / 次の画像", en: "Previous / next image"),
            Row(keys: "Return   Space   Esc   delete   q", ja: "一覧に戻る", en: "Back to the grid"),
            Row(keys: "+ ;   -   ⌘+   ⌘−", ja: "拡大 / 縮小", en: "Zoom in / out"),
            Row(keys: "0   ⌘0", ja: "実際のサイズ", en: "Actual size"),
            Row(keys: "f   ⌘9", ja: "窓に合わせる", en: "Fit to window"),
            Row(keys: "r   R   ⌘R   ⌘L", ja: "右 / 左に回転（見るだけ、ファイルは変えない）", en: "Rotate right / left (view only, the file is not changed)"),
            Row(keys: "t", ja: "トリミングを始める", en: "Start cropping"),
            Row(keys: "⇧T", ja: "タグを付ける / 外す", en: "Add / remove tags"),
            Row(keys: "e", ja: "書き込みを始める", en: "Start marking up"),
        ]),
        Section(ja: "動画の拡大中", en: "Playing a video", rows: [
            Row(keys: "⇧Space", ja: "再生 / 一時停止", en: "Play / pause"),
            Row(keys: "⇧←   ⇧→", ja: "10 秒戻る / 進む", en: "Back / forward 10 seconds"),
            Row(keys: "↑   ↓", ja: "音量を上げる / 下げる", en: "Volume up / down"),
            Row(keys: "m", ja: "音のオン / オフ", en: "Sound on / off"),
            Row(keys: "0", ja: "最初から", en: "Start over"),
        ]),
        Section(ja: "書き込み中", en: "Marking up", rows: [
            Row(keys: "n   r   o   a   t", ja: "番号 / 四角 / 丸 / 矢印 / 文字", en: "Number / box / oval / arrow / text"),
            Row(keys: "0-9   +   -", ja: "選んだ番号（なければ次の番号）を変える", en: "Change the selected (or next) number"),
            Row(keys: "← → ↑ ↓", ja: "選んだものを少し動かす（⇧ で大きく）", en: "Nudge the selection (⇧: further)"),
            Row(keys: "delete", ja: "選んだものを消す", en: "Delete the selection"),
            Row(keys: "⌘Z   ⇧⌘Z", ja: "取り消す / やり直す", en: "Undo / redo"),
            Row(keys: "⌘+   ⌘−   ⌘0   ⌘9", ja: "拡大 / 縮小 / 実際のサイズ / 窓に合わせる", en: "Zoom in / out / actual size / fit"),
            Row(keys: "Space + drag", ja: "画面を動かす（2 本指のスクロールでも）", en: "Move the view (also two-finger scroll)"),
            Row(keys: "d   f", ja: "点線 / 白いふち の切り替え", en: "Dashed / white outline"),
            Row(keys: "Return   ⇧Return", ja: "合成した画像をコピー / 影を付けてコピー", en: "Copy the result / with a shadow"),
            Row(keys: "⌘S   ⇧⌘S", ja: "保存 / 影を付けて保存", en: "Save / save with a shadow"),
            Row(keys: "Esc", ja: "終わる（直していれば保存）", en: "Done (saves your changes)"),
        ]),
        Section(ja: "トリミング中", en: "Cropping", rows: [
            Row(keys: "Return   ⇧Return", ja: "切り取った分をコピー / 影を付けてコピー", en: "Copy the crop / copy with a shadow"),
            Row(keys: "⌘S   ⇧⌘S", ja: "切り取って保存 / 影を付けて保存", en: "Save the crop / save with a shadow"),
            Row(keys: "Esc   t", ja: "トリミングをやめる", en: "Stop cropping"),
        ]),
        Section(ja: "コピー", en: "Copy", rows: [
            Row(keys: "⌘C   y", ja: "画像をコピー", en: "Copy the image"),
            Row(keys: "⇧⌘C   Y", ja: "ファイルをコピー", en: "Copy the file"),
            Row(keys: "⌥⌘C   c", ja: "パスをコピー", en: "Copy the path"),
            Row(keys: "⌃⌘C", ja: "影を付けてコピー", en: "Copy with a shadow"),
        ]),
        Section(ja: "ファイル", en: "Files", rows: [
            Row(keys: "⌘O", ja: "見るフォルダを選ぶ", en: "Choose a folder to view"),
            Row(keys: "⌘E   ⇧O", ja: "このフォルダを Finder で開く（O は英字のオー）", en: "Open this folder in Finder (O is the letter)"),
            Row(keys: "⇧⌘O", ja: "スクリーンショットのフォルダを開く", en: "Open the screenshot folder"),
            Row(keys: "⇧⌘N", ja: "新規フォルダ", en: "New folder"),
            Row(keys: "F2", ja: "名前を変更", en: "Rename"),
            Row(keys: "⌘delete", ja: "ゴミ箱に入れる", en: "Move to Trash"),
            Row(keys: "Drag & drop", ja: "写真・動画をこのフォルダにコピー（⌘ を押しながらで移動）", en: "Copy photos and videos into this folder (hold ⌘ to move)"),
            Row(keys: "⌘Z", ja: "取り消す（ゴミ箱・移動・コピー・名前の変更・タグ。1 つずつ戻る）", en: "Undo, one step at a time (trash, move, copy, rename, tags)"),
        ]),
        Section(ja: "お気に入り", en: "Favorites", rows: [
            Row(keys: "1 〜 9", ja: "お気に入りのフォルダを開く", en: "Open a favorite folder"),
            Row(keys: "⇧1 〜 ⇧9", ja: "選んでいる画像をお気に入りのフォルダへ移す", en: "Move the selected images to a favorite folder"),
            Row(keys: "⌘D", ja: "このフォルダをお気に入りに追加 / 外す", en: "Add / remove this folder"),
            Row(keys: "⇧B", ja: "お気に入りを左に表示 / 隠す（写真を落とすと移動・⌥ でコピー）", en: "Show / hide favorites on the left (drop photos to move, ⌥ to copy)"),
            Row(keys: "b", ja: "お気に入りの一覧を出す（j k ↑↓ で選ぶ・Return で開く・⇧Return で画像を移す・/ で絞り込み）", en: "Show the favorites list (j k / ↑↓ to choose, Return to open, ⇧Return to move images, / to filter)"),
            Row(keys: "x   ⌥⌘S", ja: "スクリーンショットを撮る（Space で窓に切り替え）", en: "Take a screenshot (Space to pick a window)"),
            Row(keys: "⇧x", ja: "撮って、開いているフォルダに入れる", en: "Take a screenshot into the open folder"),
            Row(keys: "0", ja: "撮影の保存先を開く", en: "Open the capture folder"),
            Row(keys: "⇧0", ja: "選んでいる画像を撮影の保存先へ移す", en: "Move the selected images to the capture folder"),
        ]),
        Section(ja: "見た目・そのほか", en: "View & more", rows: [
            Row(keys: "⌘+   ⌘−   ⌘0", ja: "タイルの大きさ（拡大中は画像の倍率）", en: "Tile size (image zoom in the large view)"),
            Row(keys: "⌃⌘;   ⌃⌘−   ⌃⌘0", ja: "画面の大きさ（詳細の欄などの文字）", en: "Screen text size (info panel and more)"),
            Row(keys: "⌘,", ja: "設定", en: "Settings"),
            Row(keys: "⌘/   ?", ja: "キーの一覧（この窓）", en: "Keyboard shortcuts (this window)"),
            Row(keys: "Esc   ⌘W", ja: "この窓・設定の窓を閉じる", en: "Close this window or Settings"),
        ]),
    ]

    private var filtered: [Section] {
        let q = query.trimmingCharacters(in: .whitespaces).lowercased()
        guard !q.isEmpty else { return Self.sections }
        return Self.sections.compactMap { section in
            let rows = section.rows.filter {
                $0.keys.lowercased().contains(q) || $0.ja.lowercased().contains(q) || $0.en.lowercased().contains(q)
            }
            return rows.isEmpty ? nil : Section(ja: section.ja, en: section.en, rows: rows)
        }
    }

    var body: some View {
        let scale = model.uiScale
        VStack(spacing: 0) {
            TextField("絞り込む（例：コピー）", text: $query)
                .textFieldStyle(.roundedBorder)
                .uiFont(.body)
                .padding(12)
            Divider()
            ScrollView {
                VStack(alignment: .leading, spacing: 14 * scale) {
                    ForEach(filtered) { section in
                        VStack(alignment: .leading, spacing: 6 * scale) {
                            Text(verbatim: Self.isJapanese ? section.ja : section.en)
                                .uiFont(.headline)
                            ForEach(section.rows) { row in
                                HStack(alignment: .firstTextBaseline, spacing: 12) {
                                    Text(verbatim: row.keys)
                                        .uiFont(.body, weight: .medium)
                                        .monospaced()
                                        .frame(width: 270 * scale, alignment: .leading)
                                    Text(verbatim: Self.isJapanese ? row.ja : row.en)
                                        .uiFont(.body)
                                        .foregroundStyle(.secondary)
                                        .fixedSize(horizontal: false, vertical: true)
                                }
                            }
                        }
                    }
                    if filtered.isEmpty {
                        Text("見つかりません")
                            .uiFont(.body)
                            .foregroundStyle(.secondary)
                    }
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                .padding(16)
            }
            Divider()
            HStack {
                Link("Hayami のページ（GitHub）", destination: URL(string: "https://github.com/synchrium/Hayami")!)
                    .uiFont(.callout)
                Spacer()
            }
            .padding(.horizontal, 16)
            .padding(.vertical, 10)
        }
        .environment(\.uiScale, scale)
        .frame(minWidth: 580 * scale, idealWidth: 660 * scale, minHeight: 420 * scale, idealHeight: 640 * scale)
        .background(EscClosableWindow(floating: true))
    }
}

/// ヘルプメニュー（キーの一覧・Hayami のページ）
struct HelpMenuItems: View {
    @Environment(\.openWindow) private var openWindow

    var body: some View {
        Button("キーの一覧") { openWindow(id: "keys") }
            .keyboardShortcut("/")
        Link("Hayami のページ（GitHub）", destination: URL(string: "https://github.com/synchrium/Hayami")!)
    }
}

// MARK: - Esc で閉じる窓（設定・キーの一覧）

/// Esc で閉じてよい窓の一覧（Mac の決まりは ⌘W だが、Windows 版とそろえて Esc でも閉じる）
@MainActor
enum EscClosableWindows {
    private static let windows = NSHashTable<NSWindow>.weakObjects()
    static func add(_ window: NSWindow) { windows.add(window) }
    static func contains(_ window: NSWindow?) -> Bool { window.map { windows.contains($0) } ?? false }
}

/// .background に置くと、その窓を「Esc で閉じる窓」に入れる。
/// floating なら、Hayami を使っているあいだはメインの窓より手前に出したままにする
/// （ほかのアプリに切り替えたら隠れる。キーの一覧を見ながら一覧でキーを試せるように）
struct EscClosableWindow: NSViewRepresentable {
    var floating = false

    func makeNSView(context: Context) -> NSView {
        let view = NSView()
        DispatchQueue.main.async { if let w = view.window { setUp(w) } }
        return view
    }
    func updateNSView(_ nsView: NSView, context: Context) {
        if let w = nsView.window { setUp(w) }
    }
    private func setUp(_ w: NSWindow) {
        EscClosableWindows.add(w)
        if floating, w.level != .floating {
            w.level = .floating
            w.hidesOnDeactivate = true
        }
    }
}
