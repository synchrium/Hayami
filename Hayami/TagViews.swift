//
//  TagViews.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AppKit
import SwiftUI

/// 一覧の上のタグの列（いつも 1 行。入りきらないタグは横にスクロール）。
/// 押すと、その写真だけになる（2 つ押すと、両方付いた写真だけ）
struct TagBar: View {
    @Environment(FolderModel.self) private var model
    /// スクロールする所の幅と、中身の左右の端
    @State private var width: CGFloat = 0
    @State private var edges = Edges()
    @State private var isHovering = false
    @State private var wheelMonitor: Any?

    nonisolated private struct Edges: Equatable { var left: CGFloat = 0, right: CGFloat = 0 }

    var body: some View {
        let visible = model.visibleTagCounts
        HStack(spacing: 6) {
            TagChip(title: Text("すべて"), count: model.allItems.count { !$0.isFolder }, isOn: !model.isTagFiltering) { model.clearTagFilter() }
            TagChip(title: Text("タグなし"), count: model.untaggedCount, isOn: model.showsUntagged) { model.toggleUntagged() }
            Divider().frame(height: 18).padding(.horizontal, 3)
            ScrollView(.horizontal, showsIndicators: false) {
                HStack(spacing: 6) {
                    ForEach(model.tagCounts, id: \.tag) { entry in
                        let isOn = model.tagFilter.contains(entry.tag)
                        let count = model.showsUntagged ? entry.count : visible[entry.tag] ?? 0
                        TagChip(title: Text(verbatim: entry.tag), count: count, isOn: isOn) { model.toggleTagFilter(entry.tag) }
                            .disabled(!isOn && count == 0)
                    }
                }
                .padding(.trailing, 14)
                .onGeometryChange(for: Edges.self) {
                    let frame = $0.frame(in: .named("tags"))
                    return Edges(left: frame.minX, right: frame.maxX)
                } action: { edges = $0 }
            }
            .coordinateSpace(.named("tags"))
            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { width = $0 }
            .mask { fade }
            .onHover { isHovering = $0 }
        }
        .fixedSize(horizontal: false, vertical: true)
        .padding(.leading, 14).padding(.vertical, 8)
        .background(.bar)
        .overlay(alignment: .bottom) { Divider() }
        .onAppear(perform: watchWheel)
        .onDisappear {
            if let wheelMonitor { NSEvent.removeMonitor(wheelMonitor) }
            wheelMonitor = nil
        }
    }

    /// 続きがある側の端を薄くする
    private var fade: some View {
        HStack(spacing: 0) {
            LinearGradient(colors: [edges.left < -1 ? .clear : .black, .black], startPoint: .leading, endPoint: .trailing).frame(width: 24)
            Color.black
            LinearGradient(colors: [.black, edges.right - 14 > width + 1 ? .clear : .black], startPoint: .leading, endPoint: .trailing).frame(width: 36)
        }
    }

    /// 横に動かせないマウスのホイールでも、縦の動きを横にして動かす
    private func watchWheel() {
        guard wheelMonitor == nil else { return }
        wheelMonitor = NSEvent.addLocalMonitorForEvents(matching: .scrollWheel) { event in
            guard isHovering, !event.hasPreciseScrollingDeltas, event.scrollingDeltaX == 0, event.scrollingDeltaY != 0,
                  event.modifierFlags.isDisjoint(with: [.command, .shift]) else { return event }
            return Self.sideways(event) ?? event
        }
    }

    static func sideways(_ event: NSEvent) -> NSEvent? {
        guard let copy = event.cgEvent?.copy() else { return nil }
        for (vertical, horizontal) in [(CGEventField.scrollWheelEventDeltaAxis1, CGEventField.scrollWheelEventDeltaAxis2),
                                       (.scrollWheelEventPointDeltaAxis1, .scrollWheelEventPointDeltaAxis2),
                                       (.scrollWheelEventFixedPtDeltaAxis1, .scrollWheelEventFixedPtDeltaAxis2)] {
            // 整数の欄を書くとほかの欄も変わるので、元のイベントから読む
            let value = event.cgEvent!.getIntegerValueField(vertical)
            copy.setIntegerValueField(horizontal, value: value)
            copy.setIntegerValueField(vertical, value: 0)
        }
        return NSEvent(cgEvent: copy)
    }
}

private struct TagChip: View {
    let title: Text
    let count: Int
    let isOn: Bool
    let action: () -> Void
    @Environment(\.isEnabled) private var isEnabled

    var body: some View {
        Button(action: action) {
            HStack(spacing: 5) {
                title.lineLimit(1)
                Text(verbatim: "\(count)").monospacedDigit().foregroundStyle(isOn ? AnyShapeStyle(.white.opacity(0.85)) : AnyShapeStyle(.secondary))
            }
            .uiFont(.callout)
            .foregroundStyle(isOn ? AnyShapeStyle(.white) : AnyShapeStyle(.primary))
            .padding(.horizontal, 11).padding(.vertical, 4)
            .background(isOn ? AnyShapeStyle(Color.accentColor) : AnyShapeStyle(.quaternary), in: Capsule())
            .contentShape(Capsule())
            .opacity(isEnabled ? 1 : 0.4)
        }
        .buttonStyle(.plain)
        .focusable(false)
    }
}

/// 詳細の欄のタグ。× で外す
struct TagSection: View {
    let item: ImageItem
    @Environment(FolderModel.self) private var model

    var body: some View {
        VStack(alignment: .leading, spacing: 6) {
            Text("タグ").uiFont(.headline)
            FlowLayout(spacing: 6) {
                ForEach(model.tags[item.url] ?? [], id: \.self) { tag in
                    HStack(spacing: 5) {
                        Text(verbatim: tag).lineLimit(1)
                        Button { model.removeTag(tag, from: item.url) } label: { Image(systemName: "xmark").imageScale(.small) }
                            .buttonStyle(.plain).foregroundStyle(.secondary).focusable(false)
                            .help("このタグを外す")
                    }
                    .uiFont(.callout)
                    .padding(.horizontal, 10).padding(.vertical, 3)
                    .background(.quaternary, in: Capsule())
                }
                Button { model.openTagPopup(item, only: true) } label: { Label("タグ…", systemImage: "plus").uiFont(.callout) }
                    .focusable(false)
            }
        }
    }
}

/// タグを付ける窓（t）。Return で付ける / 外す（すぐ反映）、esc で閉じる
struct TagPopupView: View {
    let popup: TagPopup
    @Environment(FolderModel.self) private var model

    var body: some View {
        let rows = popup.rows
        ZStack(alignment: .top) {
            Color.black.opacity(0.35).ignoresSafeArea().onTapGesture { model.closeTagPopup() }
            VStack(alignment: .leading, spacing: 8) {
                Group {
                    if popup.count == 1, let url = (popup.targets + popup.convert).first { Text("タグ：\(url.lastPathComponent)") }
                    else { Text("\(popup.count) 枚にタグを付ける") }
                }
                .font(.headline).lineLimit(1).truncationMode(.middle)
                TagField(model: model, text: popup.query).frame(height: 24)
                ScrollViewReader { proxy in
                    ScrollView {
                        VStack(alignment: .leading, spacing: 2) {
                            ForEach(Array(rows.enumerated()), id: \.element.id) { position, row in
                                line(row).background(position == popup.index ? Color.accentColor.opacity(0.3) : .clear,
                                                     in: RoundedRectangle(cornerRadius: 6))
                                    .id(position)
                            }
                            if rows.isEmpty { Text("まだタグがありません。上に入力してください").foregroundStyle(.secondary).padding(6) }
                        }
                    }
                    .frame(maxHeight: 260)
                    .fixedSize(horizontal: false, vertical: true)
                    .onChange(of: popup.index) { _, index in proxy.scrollTo(index) }
                }
                if popup.targets.contains(where: { model.tags[$0] != nil }) {
                    Button { model.removeAllTags() } label: { Label("タグをすべて外す", systemImage: "tag.slash") }
                        .focusable(false)
                        .help("この窓の写真に付いているタグを全部外す（⌘Z で戻せます）")
                }
                VStack(alignment: .leading, spacing: 3) {
                    Text("↑↓ 選ぶ   Return 付ける / 外す（すぐ反映）   esc 閉じる   ⌘Z 取り消す")
                    if popup.count > 1 { Text("「−」は、一部の写真にだけ付いているタグ") }
                }
                .font(.caption).foregroundStyle(.secondary)
            }
            .padding(14)
            .frame(width: 420)
            .background(.regularMaterial, in: RoundedRectangle(cornerRadius: 12))
            .overlay(RoundedRectangle(cornerRadius: 12).strokeBorder(.separator))
            .padding(.top, 60)
        }
    }

    private func line(_ row: TagPopup.Row) -> some View {
        let tagged = model.taggedCount(row.tag, in: popup)
        let total = model.tags.values.count { $0.contains(row.tag) }
        return HStack(spacing: 8) {
            Image(systemName: row.isNew ? "plus" : tagged == popup.count ? "checkmark" : "minus")
                .foregroundStyle(.tint).fontWeight(.bold)
                .opacity(row.isNew || tagged > 0 ? 1 : 0)
                .frame(width: 16)
            Group { if row.isNew { Text("「\(row.tag)」を新しく作る") } else { Text(verbatim: row.tag) } }.lineLimit(1)
            Spacer(minLength: 0)
            if total > 0 { Text(verbatim: "\(total)").foregroundStyle(.secondary).monospacedDigit() }
        }
        .padding(.horizontal, 8).padding(.vertical, 5)
        .contentShape(Rectangle())
        .onTapGesture { model.toggleTag(row) }
        .contextMenu { if total == 0, !row.isNew { Button("候補から外す") { model.forgetTag(row.tag) } } }
    }
}

/// タグの入力欄。日本語の変換中の Return や矢印は変換のほうへ渡る（AppKit の欄は、確定してからここに届く）
private struct TagField: NSViewRepresentable {
    let model: FolderModel
    let text: String

    final class Field: EditableField {
        weak var model: FolderModel?
        override func viewDidMoveToWindow() {
            super.viewDidMoveToWindow()
            if let window { DispatchQueue.main.async { [weak self] in window.makeFirstResponder(self) } }
        }
        override func performKeyEquivalent(with event: NSEvent) -> Bool {
            let mods = event.modifierFlags.intersection([.command, .shift, .option, .control])
            // 何も入力していないときの ⌘Z は、付けたタグの取り消し
            if mods == .command, event.charactersIgnoringModifiers?.lowercased() == "z", stringValue.isEmpty {
                model?.undo()
                return true
            }
            return super.performKeyEquivalent(with: event)
        }
    }

    final class Coordinator: NSObject, NSTextFieldDelegate {
        let model: FolderModel
        init(_ model: FolderModel) { self.model = model }

        func controlTextDidChange(_ note: Notification) {
            if let field = note.object as? NSTextField { model.tagPopup?.query = field.stringValue }
        }

        func control(_ control: NSControl, textView: NSTextView, doCommandBy command: Selector) -> Bool {
            switch command {
            case #selector(NSResponder.moveDown(_:)): model.moveTagIndex(by: 1)
            case #selector(NSResponder.moveUp(_:)): model.moveTagIndex(by: -1)
            case #selector(NSResponder.cancelOperation(_:)): model.closeTagPopup()
            case #selector(NSResponder.insertNewline(_:)):
                if let popup = model.tagPopup, popup.rows.indices.contains(popup.index) { model.toggleTag(popup.rows[popup.index]) }
            case #selector(NSResponder.insertTab(_:)), #selector(NSResponder.insertBacktab(_:)): break   // 欄から出ない
            default: return false
            }
            return true
        }
    }

    func makeCoordinator() -> Coordinator { Coordinator(model) }

    func makeNSView(context: Context) -> Field {
        let field = Field(string: text)
        field.model = model
        field.delegate = context.coordinator
        field.placeholderString = String(localized: "探す・新しいタグを入力")
        field.bezelStyle = .roundedBezel
        field.cell?.isScrollable = true
        return field
    }

    func updateNSView(_ field: Field, context: Context) {
        // 変換中は触らない
        if field.stringValue != text, (field.currentEditor() as? NSTextView)?.hasMarkedText() != true { field.stringValue = text }
    }
}

/// 左から並べて、入りきらなければ次の行へ
struct FlowLayout: Layout {
    var spacing: CGFloat = 6

    private func place(_ subviews: Subviews, width: CGFloat) -> (points: [CGPoint], sizes: [CGSize], size: CGSize) {
        var points: [CGPoint] = [], sizes: [CGSize] = []
        var x: CGFloat = 0, y: CGFloat = 0, row: CGFloat = 0, widest: CGFloat = 0
        for view in subviews {
            var size = view.sizeThatFits(.unspecified)
            if size.width > width { size = view.sizeThatFits(ProposedViewSize(width: width, height: nil)) }
            if x > 0, x + size.width > width { x = 0; y += row + spacing; row = 0 }
            points.append(CGPoint(x: x, y: y)); sizes.append(size)
            x += size.width + spacing
            row = max(row, size.height); widest = max(widest, x - spacing)
        }
        return (points, sizes, CGSize(width: widest, height: y + row))
    }

    func sizeThatFits(proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) -> CGSize {
        let width = proposal.width ?? .infinity
        let size = place(subviews, width: width).size
        return CGSize(width: width.isFinite ? width : size.width, height: size.height)
    }

    func placeSubviews(in bounds: CGRect, proposal: ProposedViewSize, subviews: Subviews, cache: inout ()) {
        let made = place(subviews, width: bounds.width)
        for (i, view) in subviews.enumerated() {
            view.place(at: CGPoint(x: bounds.minX + made.points[i].x, y: bounds.minY + made.points[i].y), proposal: ProposedViewSize(made.sizes[i]))
        }
    }
}
