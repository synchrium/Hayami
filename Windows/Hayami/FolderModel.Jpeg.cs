//
//  FolderModel.Jpeg.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;

namespace Hayami;

public partial class FolderModel
{
    private bool makingJpeg;

    /// <summary>JPEG に変えて、同じフォルダに保存（選んでいる全部。元のファイルはそのまま）</summary>
    public Task SaveAsJpeg() => MakeJpeg(copy: false);

    /// <summary>JPEG に変えて、ファイルとしてコピー（メール・チャットに貼ると添付になる）</summary>
    public Task CopyAsJpeg() => MakeJpeg(copy: true);

    private async Task MakeJpeg(bool copy)
    {
        var paths = Targets().Where(t => !t.IsFolder && !t.IsVideo).Select(t => t.Path).ToList();
        if (paths.Count == 0 || makingJpeg) return;
        makingJpeg = true;
        try
        {
            ShowToast(L.T("JPEG に変えています…"));
            // 1 枚ずつ（大きい写真を同時に開くと、メモリをたくさん使う）
            var results = await Task.Run(() => paths.Select(p => copy ? JpegCopy.ForClipboard(p) : JpegCopy.Save(p)).ToList());
            var made = results.Where(r => r.Path != null).ToList();
            var failed = results.Count(r => r.Path == null && !r.Already);
            if (made.Count == 0)
            {
                ShowToast(failed > 0 ? L.T("JPEG に変えられませんでした") : L.T("もう JPEG なので、保存しませんでした"));
                return;
            }
            if (copy && !ClipboardCopy.CopyFiles(made.Select(r => r.Path!)))
            {
                ShowToast(L.T("ファイルをコピーできませんでした"));
                return;
            }
            var text = (copy, made.Count) switch
            {
                (true, 1) => L.T("JPEG にしてコピーしました"),
                (true, _) => L.F("JPEG にして {0} 枚コピーしました", made.Count),
                (false, 1) => L.F("JPEG で保存しました：{0}", Path.GetFileName(made[0].Path!)),
                _ => L.F("JPEG で {0} 枚保存しました", made.Count),
            };
            if (failed > 0) text += L.F("（{0} 枚は失敗）", failed);
            if (made.Any(r => r.HasGps)) text += L.T("（位置情報も入っています）");
            if (made.Any(r => r.InfoLost)) text += L.T("（一部の情報は引き継げませんでした）");
            ShowToast(text);
        }
        finally
        {
            makingJpeg = false;
        }
    }
}
