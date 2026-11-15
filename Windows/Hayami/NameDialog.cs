//
//  NameDialog.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Hayami;

/// <summary>名前を 1 つ聞く小さな窓（新しいフォルダ・名前の変更）。Mac 版の NSAlert に入力欄を付けたものに当たる</summary>
public static class NameDialog
{
    /// <summary>名前を聞く。selectLength までを選んだ状態で出す（拡張子は選ばない）。キャンセルなら null</summary>
    public static string? Ask(Window owner, string title, string message, string initial, int selectLength)
    {
        var box = new TextBox { Text = initial, MinWidth = 320, Margin = new Thickness(0, 8, 0, 16) };
        var ok = new Button { Content = L.T("OK"), IsDefault = true, MinWidth = 88, Margin = new Thickness(0, 0, 8, 0) };
        var cancel = new Button { Content = L.T("キャンセル"), IsCancel = true, MinWidth = 88 };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = message });
        panel.Children.Add(box);
        panel.Children.Add(buttons);

        var window = new Window
        {
            Title = title,
            Content = panel,
            Owner = owner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        ok.Click += (_, _) => window.DialogResult = true;
        window.Loaded += (_, _) =>
        {
            box.Focus();
            Keyboard.Focus(box);
            box.Select(0, Math.Clamp(selectLength, 0, initial.Length));
        };
        return window.ShowDialog() == true ? box.Text : null;
    }
}
