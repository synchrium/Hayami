//
//  Importer.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

/// <summary>受け取った結果。Added は（元の場所, 入れた場所）</summary>
public sealed record ImportResult(List<(string From, string To)> Added, int Already, int Unsupported, int Failed);

/// <summary>
/// ほかのアプリからドロップされたファイルを、フォルダに入れる（画面に触らないので、裏のスレッドで呼べる）。
/// 上書きは絶対にしない。書き終わるまでは一覧に出ない名前にしておき、途中で失敗したら片付ける
/// </summary>
public static class Importer
{
    /// <summary>書いている途中のファイルの拡張子（画像ではないので、一覧には出ない）</summary>
    public const string PartExtension = ".hayami-part";

    public static ImportResult Run(IEnumerable<string> paths, string folder, bool move, Func<string, bool> isWanted)
    {
        var added = new List<(string, string)>();
        int already = 0, unsupported = 0, failed = 0;
        var dest = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        foreach (var path in paths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (Directory.Exists(path) || !isWanted(path))
            {
                unsupported++;
                continue;
            }
            try
            {
                var source = Path.GetFullPath(path);
                if (string.Equals(Path.GetDirectoryName(source), dest, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(Path.GetDirectoryName(source) is { } d ? Path.TrimEndingDirectorySeparator(d) : null,
                                     dest, StringComparison.OrdinalIgnoreCase))
                {
                    already++;
                    continue;
                }
                added.Add((source, Put(source, dest, move)));
            }
            catch
            {
                failed++; // 読めない・書けない・空きがないなど。ほかのファイルは続ける
            }
        }
        return new ImportResult(added, already, unsupported, failed);
    }

    /// <summary>続けて何回もドロップされたとき、同じ名前を取り合わないように</summary>
    private static readonly object Naming = new();

    private static string Put(string source, string dest, bool move)
    {
        var name = Path.GetFileName(source);
        // 同じドライブの中の移動は、名前を変えるだけなので一瞬
        if (move && string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(dest), StringComparison.OrdinalIgnoreCase))
            return MoveToFreeName(source, dest, name);

        var part = Path.Combine(dest, $"{Guid.NewGuid():N}{PartExtension}");
        string target;
        try
        {
            File.Copy(source, part);
            target = MoveToFreeName(part, dest, name);
        }
        catch
        {
            try { File.Delete(part); } catch { /* 片付けられなくても、一覧には出ない */ }
            throw;
        }
        if (move)
        {
            // コピーし終えてから元を消す。消せなければ、コピーしたことにして元を残す
            try { File.Delete(source); } catch { /* 読み取り専用など */ }
        }
        return target;
    }

    /// <summary>空いている名前に置く。調べた直後に同じ名前ができても上書きせず、次の番号にする</summary>
    private static string MoveToFreeName(string source, string dest, string name)
    {
        for (var tries = 0; ; tries++)
        {
            var target = "";
            try
            {
                lock (Naming)
                {
                    target = FreePath(Path.Combine(dest, name));
                    File.Move(source, target, overwrite: false);
                }
                return target;
            }
            catch (IOException) when (tries < 20 && File.Exists(source) && File.Exists(target))
            {
                // 先に取られた。次の番号で
            }
        }
    }

    /// <summary>同じ名前があれば「名前 (2).png」「名前 (3).png」…（エクスプローラーと同じ）</summary>
    public static string FreePath(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var ext = Path.GetExtension(path);
        var name = Path.GetFileNameWithoutExtension(path);
        for (var n = 2; ; n++)
        {
            var candidate = Path.Combine(dir, $"{name} ({n}){ext}");
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;
        }
    }

    /// <summary>ブラウザーなどが渡してくる名前を、ファイル名だけにする（場所や使えない文字を外す）</summary>
    public static string SafeName(string? raw)
    {
        const string invalid = "<>:\"|?*";
        var name = (raw ?? "").Replace('\\', '/').Split('/')[^1];
        name = new string(name.Select(c => c < ' ' || invalid.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        if (name.Length > 150) name = name[..100] + Path.GetExtension(name) switch { { Length: <= 10 } e => e, _ => "" };
        var stem = Path.GetFileNameWithoutExtension(name);
        string[] reserved = ["CON", "PRN", "AUX", "NUL"];
        if (name.Length == 0 || stem.Length == 0) return "image" + (name.Length > 1 ? name : "");
        var isDevice = reserved.Contains(stem, StringComparer.OrdinalIgnoreCase)
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase)
                                     || stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && char.IsAsciiDigit(stem[3]));
        return isDevice ? "_" + name : name;
    }
}
