//
//  App.xaml.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace Hayami;

public partial class App : Application
{
    /// <summary>思わぬ問題の記録（%APPDATA%\Hayami\crash.log）。設定と同じフォルダ</summary>
    public static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hayami", "crash.log");

    public App()
    {
        // 画面の操作で思わぬ問題が起きたら、理由を記録して知らせ、アプリは閉じずに続ける（見るだけのアプリなので）
        DispatcherUnhandledException += (_, e) =>
        {
            WriteCrashLog(e.Exception);
            MessageBox.Show(L.F("問題が起きたので、その操作をやめました。\n理由を次のファイルに記録しました：\n{0}", CrashLogPath),
                            "Hayami", MessageBoxButton.OK, MessageBoxImage.Warning);
            e.Handled = true;
        };
        // 裏の作業で起きたものは、記録だけ（このあとは止まってしまう）
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception ex) WriteCrashLog(ex);
        };
        // Windows 11 の見た目（Fluent）。ライト / ダークは最初は Windows の設定に合わせ、窓ができたら設定どおりに
        ApplyTheme("System");
    }

    /// <summary>問題の記録を書き足す（大きくなりすぎたら作り直す）。書けなくても何もしない</summary>
    public static void WriteCrashLog(Exception ex)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CrashLogPath)!);
            if (File.Exists(CrashLogPath) && new FileInfo(CrashLogPath).Length > 1_000_000) File.Delete(CrashLogPath);
            var version = typeof(App).Assembly.GetName().Version;
            File.AppendAllText(CrashLogPath, $"===== {DateTime.Now:yyyy-MM-dd HH:mm:ss}  Hayami {version}\r\n{ex}\r\n\r\n");
        }
        catch
        {
            // 記録できなくても、アプリはそのまま
        }
    }

    /// <summary>外観を切り替える（System・Light・Dark）。開いている窓にもすぐ効く</summary>
    public static void ApplyTheme(string theme)
    {
#pragma warning disable WPF0001 // まだ「お試し」扱いの API
        Current.ThemeMode = theme switch
        {
            "Light" => ThemeMode.Light,
            "Dark" => ThemeMode.Dark,
            _ => ThemeMode.System,
        };
#pragma warning restore WPF0001
    }
}
