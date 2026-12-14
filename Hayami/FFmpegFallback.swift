//
//  FFmpegFallback.swift
//  Hayami
//
//  Copyright (C) 2026  synchrium
//

import AVFoundation
import Foundation

/// Mac の標準機能で読めない動画（DVD カメラの mpg・VOB など）は、入っている ffmpeg を借りる（同梱はしない）。
/// 元の動画には何も書かない
nonisolated enum FFmpegFallback {
    /// Homebrew（Apple silicon・Intel）と MacPorts の置き場所
    private static let folders = ["/opt/homebrew/bin", "/usr/local/bin", "/opt/local/bin"]

    private static func path(of tool: String) -> String? {
        folders.map { $0 + "/" + tool }.first { FileManager.default.isExecutableFile(atPath: $0) }
    }

    /// 使いながら入れても大丈夫なように、毎回さがす
    static var isAvailable: Bool { path(of: "ffmpeg") != nil }

    static func readable(_ url: URL) async -> Bool {
        (try? await AVURLAsset(url: url).load(.duration)) != nil
    }

    /// 動かして標準出力を返す（失敗・中止なら nil）
    private static func run(_ tool: String, _ args: [String]) async -> Data? {
        guard let found = path(of: tool) else { return nil }
        let process = Process()
        process.executableURL = URL(fileURLWithPath: found)
        process.arguments = args
        let out = Pipe()
        process.standardOutput = out
        process.standardError = FileHandle.nullDevice
        process.standardInput = FileHandle.nullDevice
        nonisolated(unsafe) let p = process
        return await withTaskCancellationHandler {
            await Task.detached {
                guard (try? p.run()) != nil else { return nil }
                let data = out.fileHandleForReading.readDataToEndOfFile()
                p.waitUntilExit()
                return p.terminationStatus == 0 ? data : nil
            }.value
        } onCancel: {
            if p.isRunning { p.terminate() }
        }
    }

    static func duration(_ url: URL) async -> Double? {
        guard let data = await run("ffprobe", ["-v", "error", "-show_entries", "format=duration",
                                                "-of", "csv=p=0", url.path]) else { return nil }
        return Double(String(decoding: data, as: UTF8.self).trimmingCharacters(in: .whitespacesAndNewlines))
    }

    static func frame(_ url: URL) async -> Data? {
        for second in ["1", "0"] {
            if let data = await run("ffmpeg", ["-v", "error", "-ss", second, "-i", url.path, "-map", "0:v:0",
                                               "-frames:v", "1", "-vf", "yadif,scale=iw*sar:ih,scale=640:-2,setsar=1",
                                               "-f", "image2pipe", "-c:v", "mjpeg", "-"]), !data.isEmpty {
                return data
            }
        }
        return nil
    }

    /// 中身はそのまま、入れ物だけ mov に詰め替える（直近の 1 本だけ残す）
    static func repackage(_ url: URL) async -> URL? {
        let folder = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0]
            .appendingPathComponent(Bundle.main.bundleIdentifier ?? "Hayami")
            .appendingPathComponent("VideoPlay", isDirectory: true)
        try? FileManager.default.removeItem(at: folder)
        try? FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
        let out = folder.appendingPathComponent(UUID().uuidString + ".mov")
        guard await run("ffmpeg", ["-v", "error", "-y", "-fflags", "+genpts", "-i", url.path, "-map", "0:v:0", "-map", "0:a?",
                                   "-c", "copy", out.path]) != nil else {
            try? FileManager.default.removeItem(at: out)
            return nil
        }
        return out
    }
}
