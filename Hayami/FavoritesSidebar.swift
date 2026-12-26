//
//  FavoritesSidebar.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// 左のお気に入り（⇧B）。クリックで開く。写真を落とすと移動、⌥ を押しながらならコピー。行をドラッグすると並べ替え。
/// 一覧（List）を使うと矢印キーがそちらへ取られるので、自分で並べる
struct FavoritesSidebar: View {
    @Environment(FolderModel.self) private var model
    @Environment(\.uiScale) private var uiScale
    @Binding var hint: DropReceiver.Hint?
    /// 並べ替えている行と、動かした量
    @State private var dragged: Int?
    @State private var offset: CGFloat = 0
    /// 幅を変え始めたときの幅
    @State private var baseWidth: Double?

    private var rowHeight: CGFloat { 28 * uiScale }

    var body: some View {
        HStack(spacing: 0) {
            VStack(alignment: .leading, spacing: 0) {
                ScrollView {
                    VStack(alignment: .leading, spacing: 0) {
                        Text("お気に入り").uiFont(.caption, weight: .semibold).foregroundStyle(.secondary)
                            .padding(.horizontal, 8).padding(.bottom, 4)
                        SidebarRow(number: "0", icon: "camera", name: FileManager.default.displayName(atPath: model.captureFolder.path),
                                   url: model.captureFolder, height: rowHeight, hint: $hint) { model.openCaptureFolder() }
                        ForEach(Array(model.favorites.enumerated()), id: \.element) { index, url in
                            SidebarRow(number: index < 9 ? "\(index + 1)" : "", icon: "folder", name: model.favoriteName(at: index),
                                       url: url, height: rowHeight, hint: $hint, remove: { model.removeFavorite(at: index) }) {
                                model.openFavorite(at: index)
                            }
                            .offset(y: dragged == index ? offset : 0)
                            .opacity(dragged == index ? 0.7 : 1)
                            .zIndex(dragged == index ? 1 : 0)
                            .overlay(alignment: .top) { if insertion == index { insertionLine } }
                            .overlay(alignment: .bottom) { if insertion == model.favorites.count, index == model.favorites.count - 1 { insertionLine } }
                            .gesture(reorder(index))
                        }
                    }
                    .padding(8)
                }
                if model.folder != nil, !model.isFavorite {
                    Button { model.toggleFavorite() } label: {
                        Label("このフォルダを追加", systemImage: "plus").uiFont(.callout).lineLimit(1)
                    }
                    .buttonStyle(.plain).foregroundStyle(.secondary).focusable(false)
                    .help("⌘D")
                    .padding(.horizontal, 16).padding(.vertical, 8)
                }
            }
            .frame(width: model.sidebarWidth * uiScale)
            resizer
        }
    }

    private var insertionLine: some View {
        Capsule().fill(Color.accentColor).frame(height: 2).allowsHitTesting(false)
    }

    /// 並べ替えで入る場所（動かない場所なら nil）
    private var insertion: Int? {
        guard let dragged else { return nil }
        return Self.target(from: dragged, offset: offset, row: rowHeight, count: model.favorites.count)
    }

    static func target(from index: Int, offset: CGFloat, row: CGFloat, count: Int) -> Int? {
        let moved = min(max(index + Int((offset / row).rounded()), 0), count - 1)
        return moved == index ? nil : moved > index ? moved + 1 : moved
    }

    private func reorder(_ index: Int) -> some Gesture {
        DragGesture(minimumDistance: 6, coordinateSpace: .global)
            .onChanged { value in
                dragged = index
                offset = value.translation.height
            }
            .onEnded { _ in
                if let insertion { model.moveFavorites(from: IndexSet(integer: index), to: insertion) }
                dragged = nil
                offset = 0
            }
    }

    /// 右の端をつかんで幅を変える
    private var resizer: some View {
        Divider()
            .overlay {
                Color.clear.frame(width: 9).contentShape(Rectangle())
                    .onHover { $0 ? NSCursor.resizeLeftRight.push() : NSCursor.pop() }
                    .gesture(DragGesture(minimumDistance: 1, coordinateSpace: .global)
                        .onChanged { value in
                            if baseWidth == nil { baseWidth = model.sidebarWidth }
                            let range = FolderModel.sidebarRange
                            model.sidebarWidth = min(max((baseWidth ?? 190) + value.translation.width / uiScale, range.lowerBound), range.upperBound)
                        }
                        .onEnded { _ in baseWidth = nil })
            }
            .zIndex(1)
    }
}

private struct SidebarRow: View {
    @Environment(FolderModel.self) private var model
    let number: String
    let icon: String
    let name: String
    let url: URL
    let height: CGFloat
    @Binding var hint: DropReceiver.Hint?
    var remove: (() -> Void)?
    let open: () -> Void
    @State private var targeted = false

    private var isCurrent: Bool { model.folder?.standardizedFileURL.path == url.standardizedFileURL.path }

    var body: some View {
        HStack(spacing: 7) {
            Text(verbatim: number).monospacedDigit().foregroundStyle(.secondary).frame(minWidth: 12)
            Image(systemName: targeted && icon == "folder" ? "folder.fill" : icon).foregroundStyle(.tint)
            Text(verbatim: name).lineLimit(1).truncationMode(.middle)
            Spacer(minLength: 0)
        }
        .uiFont(.callout)
        .padding(.horizontal, 8)
        .frame(height: height)
        .background(RoundedRectangle(cornerRadius: 6)
            .fill(targeted ? Color.accentColor.opacity(0.35) : isCurrent ? Color.primary.opacity(0.12) : .clear))
        .contentShape(Rectangle())
        .onTapGesture(perform: open)
        .help("\(url.path)\nクリックで開く・写真を落とすと移動（⌥ でコピー）")
        .onDrop(of: DropReceiver.types, delegate: DropReceiver(model: model, folder: url, isFolderItem: true, isSidebar: true,
                                                               hint: $hint, highlight: { targeted = $0 }))
        .contextMenu {
            Button("Finder で開く") { model.openFolderInFinder(url) }
            Divider()
            Button("選んでいる写真をここへ移動") { send(move: true) }.disabled(model.targets().isEmpty)
            Button("選んでいる写真をここへコピー") { send(move: false) }.disabled(model.targets().isEmpty)
            if let remove {
                Divider()
                Button("お気に入りから外す", action: remove)
            }
        }
    }

    private func send(move: Bool) {
        let urls = model.targets().map(\.url)
        guard model.isDirectory(url) else { model.showToast(String(localized: "フォルダが見つかりません")); return }
        if move {
            if !model.move(urls, into: url), isCurrent { model.showToast(String(localized: "いま開いているフォルダです")) }
        } else {
            Task { await model.finishImport(files: urls, made: [], failed: 0, into: url, move: false) }
        }
    }
}
