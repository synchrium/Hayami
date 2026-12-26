//
//  InfoView.swift
//  Hayami
//
//  Created by synchrium on 2026/11/10
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import CoreLocation
import SwiftUI

/// 右の欄に出す画像の詳細（TUI 版の i）
struct InfoView: View {
    let item: ImageItem?
    @Environment(FolderModel.self) private var model
    @State private var info: ImageLoader.Info?

    var body: some View {
        Group {
            if let item, let info {
                ScrollView {
                    VStack(alignment: .leading, spacing: 16) {
                        if !item.isFolder, !item.isVideo { TagSection(item: item) }
                        ForEach(info.sections) { section in
                            VStack(alignment: .leading, spacing: 6) {
                                Text(section.title)
                                    .uiFont(.headline)
                                ForEach(section.rows) { row in
                                    VStack(alignment: .leading, spacing: 1) {
                                        Text(row.label)
                                            .uiFont(.caption)
                                            .foregroundStyle(.secondary)
                                        Text(row.value)
                                            .uiFont(.callout)
                                            .textSelection(.enabled)
                                    }
                                }
                            }
                        }
                        if let c = info.coordinate {
                            Button {
                                let url = URL(string: "https://maps.apple.com/?ll=\(c.latitude),\(c.longitude)&q=\(c.latitude),\(c.longitude)")!
                                NSWorkspace.shared.open(url)
                            } label: {
                                Label("マップで開く", systemImage: "map")
                            }
                        }
                        Button {
                            NSWorkspace.shared.activateFileViewerSelecting([item.url])
                        } label: {
                            Label("Finder で表示", systemImage: "folder")
                        }
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .padding()
                    .uiFont(.body)   // マップ・Finder のボタンも画面の大きさに合わせる
                }
            } else if item == nil {
                ContentUnavailableView("画像を選んでください", systemImage: "info.circle")
            } else {
                ProgressView()
            }
        }
        .task(id: item) {
            info = nil
            guard let url = item?.url else { return }
            var loaded = await Task.detached(priority: .userInitiated) { ImageLoader.info(for: url) }.value
            if item?.isVideo == true, let video = await ImageLoader.videoSection(for: url) {
                loaded.sections.append(video)
            }
            if !Task.isCancelled { info = loaded }
        }
    }
}
