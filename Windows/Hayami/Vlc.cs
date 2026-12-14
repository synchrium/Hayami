//
//  Vlc.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Runtime.InteropServices;
using LibVLCSharp.Shared;
using Microsoft.Win32;

namespace Hayami;

/// <summary>VLC が使えるか</summary>
public enum VlcState { Ready, NotInstalled, WrongArchitecture, Failed }

/// <summary>
/// 動画の再生には、入っている VLC の部品（libvlc.dll）を借りる。Hayami には同梱しない。
/// </summary>
public static class Vlc
{
    private static LibVLC? library;

    public static LibVLC? Library => library;
    /// <summary>入れてもらう VLC の種類（この Hayami と同じもの）</summary>
    public static string ArchitectureName =>
        RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "ARM64" : L.T("64 ビット（x64）");
    /// <summary>読み込めなかったときの詳しい理由</summary>
    public static string Error { get; private set; } = "";

    /// <summary>使えるようにする。入っていなければ、次に呼ばれたときにもう一度さがす（使いながら入れても大丈夫なように）</summary>
    public static VlcState Prepare()
    {
        if (library != null) return VlcState.Ready;
        Error = "";
        var wrong = new List<string>();
        foreach (var folder in Folders())
        {
            var dll = Path.Combine(folder, "libvlc.dll");
            if (!File.Exists(dll)) continue;
            // 32 ビット版や、Hayami と CPU の種類が違う VLC は読み込めない
            var machine = Machine(dll);
            if (machine != RuntimeInformation.ProcessArchitecture.ToString())
            {
                var found = $"VLC: {machine}（{folder}）";
                if (!wrong.Contains(found)) wrong.Add(found);
                continue;
            }
            try
            {
                Core.Initialize(folder);
                library = new LibVLC("--no-video-title-show", "--quiet");
                return VlcState.Ready;
            }
            catch (Exception error)
            {
                Error = $"{error.GetType().Name}: {error.Message}";
                return VlcState.Failed;
            }
        }
        if (wrong.Count == 0) return VlcState.NotInstalled;
        Error = $"Hayami: {RuntimeInformation.ProcessArchitecture}\n{string.Join("\n", wrong)}";
        return VlcState.WrongArchitecture;
    }

    private static IEnumerable<string> Folders()
    {
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            string? folder = null;
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var key = root.OpenSubKey(@"SOFTWARE\VideoLAN\VLC");
                folder = key?.GetValue("InstallDir") as string;
            }
            catch
            {
                // 読めなければ、決まった場所を見る
            }
            if (!string.IsNullOrEmpty(folder)) yield return folder;
        }
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "VideoLAN", "VLC");
    }

    /// <summary>dll の先頭（PE ヘッダー）にある CPU の種類（Architecture の名前と同じ書き方）</summary>
    private static string Machine(string dll)
    {
        try
        {
            using var reader = new BinaryReader(File.OpenRead(dll));
            reader.BaseStream.Position = 0x3C;
            reader.BaseStream.Position = reader.ReadInt32() + 4;
            return reader.ReadUInt16() switch
            {
                0x014C => "X86",
                0x8664 => "X64",
                0xAA64 => "Arm64",
                var other => $"0x{other:X4}",
            };
        }
        catch
        {
            return "?";
        }
    }
}
