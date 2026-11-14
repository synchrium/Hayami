//
//  App.xaml.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;

namespace Hayami;

public partial class App : Application
{
    public App()
    {
        // Windows 11 の見た目（Fluent）。ライト / ダークは最初は Windows の設定に合わせ、窓ができたら設定どおりに
        ApplyTheme("System");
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
