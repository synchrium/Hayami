//
//  App.xaml.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace Hayami;

public partial class App : Application
{
    /// <summary>思わぬ問題の記録（%APPDATA%\Hayami\crash.log）。設定と同じフォルダ</summary>
    public static readonly string CrashLogPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Hayami", "crash.log");

    public App()
    {
        // 2 つ目の起動なら、先に開いている窓を手前に出して、何も作らずに終わる
        if (!SingleInstance.Claim(this)) Environment.Exit(0);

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
        currentTheme = theme;
        if (!hooked)
        {
            hooked = true;
            // あとから開く窓にも効かせる・Windows の設定（ライト／ダーク）を変えたときも追いかける
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((s, _) => { if (s is Window w) PaintBackground(w); }));
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += (_, _) => Current?.Dispatcher.BeginInvoke(new Action(PaintAll));
        }
        PaintAll();
    }

    private static string currentTheme = "System";
    private static bool hooked;

    /// <summary>
    /// ライトのときは窓の背景を白にする（Windows 11 の半透明の背景 Mica は壁紙の色が透けて青っぽく見えるため。
    /// スクショの白と見比べやすいように）。ダークは今までどおり
    /// </summary>
    private static void PaintAll()
    {
        foreach (Window w in Current.Windows) PaintBackground(w);
    }

    private static void PaintBackground(Window w)
    {
        if (IsLight()) w.Background = Brushes.White;
        else w.ClearValue(Window.BackgroundProperty);
    }

    private static bool IsLight()
    {
        if (currentTheme == "Light") return true;
        if (currentTheme == "Dark") return false;
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is not int v || v != 0;
        }
        catch
        {
            return true;
        }
    }
}
