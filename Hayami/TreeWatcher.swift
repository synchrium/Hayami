//
//  TreeWatcher.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import CoreServices
import Foundation

/// フォルダの下の階層まで変化を見る（FSEvents）。NAS の上の、ほかの機器での変化は届かないことがある
nonisolated final class TreeWatcher {
    private var stream: FSEventStreamRef?
    private let box: Box

    private final class Box {
        let onChange: () -> Void
        init(_ onChange: @escaping () -> Void) { self.onChange = onChange }
    }

    /// onChange はメインスレッドで呼ぶ
    init(_ url: URL, onChange: @escaping () -> Void) {
        box = Box(onChange)
        var context = FSEventStreamContext(
            version: 0, info: Unmanaged.passUnretained(box).toOpaque(), retain: nil, release: nil, copyDescription: nil)
        let callback: FSEventStreamCallback = { _, info, _, _, _, _ in
            guard let info else { return }
            Unmanaged<Box>.fromOpaque(info).takeUnretainedValue().onChange()
        }
        guard let stream = FSEventStreamCreate(
            nil, callback, &context, [url.path] as CFArray,
            FSEventStreamEventId(kFSEventStreamEventIdSinceNow), 0.5, FSEventStreamCreateFlags(kFSEventStreamCreateFlagNone))
        else { return }
        self.stream = stream
        FSEventStreamSetDispatchQueue(stream, .main)
        FSEventStreamStart(stream)
    }

    deinit {
        guard let stream else { return }
        FSEventStreamStop(stream)
        FSEventStreamInvalidate(stream)
        FSEventStreamRelease(stream)
    }
}
