//
//  FolderModel+FavoritePopup.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit

/// お気に入りの一覧に出す 1 行分
struct FavoriteEntry: Identifiable {
    let id: Int          // 0 は撮影の保存先、1〜 はお気に入りの何番目か（番号は 1 から）
    let number: String   // 1〜9・0 のキー。10 番目からは空
    let name: String
    let url: URL
}

/// b：お気に入りの一覧を真ん中に出して、j k（↑ ↓）で選び、Return で開く。
/// ⇧Return は選んでいる画像をそこへ移す。1〜9・0 はその番号へすぐ行く。/ で絞り込み。esc でやめる
extension FolderModel {
    /// いま見える行（絞り込み済み）
    var favoriteEntries: [FavoriteEntry] {
        var all: [FavoriteEntry] = []
        if isDirectory(captureFolder) {
            all.append(FavoriteEntry(id: 0, number: "0", name: String(localized: "撮影の保存先"), url: captureFolder))
        }
        for index in favorites.indices {
            all.append(FavoriteEntry(id: index + 1, number: index < 9 ? "\(index + 1)" : "",
                                     name: favoriteName(at: index), url: favorites[index]))
        }
        let word = favoriteFilter.trimmingCharacters(in: .whitespaces)
        guard !word.isEmpty else { return all }
        return all.filter {
            $0.name.localizedCaseInsensitiveContains(word) || $0.url.path.localizedCaseInsensitiveContains(word)
        }
    }

    func openFavoritePopup() {
        favoriteFilter = ""
        isFavoriteFiltering = false
        favoriteIndex = 0
        showFavoritePopup = true
    }

    func closeFavoritePopup() {
        showFavoritePopup = false
        isFavoriteFiltering = false
        favoriteFilter = ""
    }

    func moveFavoriteIndex(by delta: Int) {
        let count = favoriteEntries.count
        guard count > 0 else { return }
        favoriteIndex = min(max(favoriteIndex + delta, 0), count - 1)
    }

    /// 開く（move が true なら、選んでいる画像をそこへ移す）
    func chooseFavorite(_ entry: FavoriteEntry, move: Bool) {
        closeFavoritePopup()
        if entry.id == 0 {
            move ? moveToCaptureFolder() : openCaptureFolder()
        } else {
            move ? moveToFavorite(at: entry.id - 1) : openFavorite(at: entry.id - 1)
        }
    }

    func chooseSelectedFavorite(move: Bool) {
        let entries = favoriteEntries
        guard entries.indices.contains(favoriteIndex) else { return }
        chooseFavorite(entries[favoriteIndex], move: move)
    }

    /// 絞り込みをやめて、全部の一覧に戻る（一覧は開いたまま）
    func endFavoriteFilter() {
        isFavoriteFiltering = false
        favoriteFilter = ""
        favoriteIndex = 0
    }

    /// v：すべて → 写真 → 動画 を順に切り替える
    func cycleMediaFilter(forward: Bool = true) {
        let all = MediaFilter.allCases
        guard let index = all.firstIndex(of: mediaFilter) else { return }
        mediaFilter = all[(index + (forward ? 1 : all.count - 1)) % all.count]
    }
}
