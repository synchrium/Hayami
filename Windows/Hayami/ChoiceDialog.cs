//
//  ChoiceDialog.cs
//  Hayami (Windows)
//
//  Copyright (C) 2026  synchrium
//

using System.Windows;
using System.Windows.Controls;

namespace Hayami;

/// <summary>ボタンに言葉を書いて選んでもらう小さな窓（MessageBox は「はい・いいえ」しか書けないので）</summary>
public static class ChoiceDialog
{
    /// <summary>選んだボタンの番号。キャンセルなら −1。1 つ目が Enter</summary>
    public static int Ask(Window owner, string title, string message, string[] choices)
    {
        var result = -1;
        var window = new Window
        {
            Title = "Hayami",
            Owner = owner,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        for (var i = 0; i < choices.Length; i++)
        {
            var index = i;
            var button = new Button { Content = choices[i], IsDefault = i == 0, Margin = new Thickness(0, 0, 8, 0) };
            button.Click += (_, _) =>
            {
                result = index;
                window.DialogResult = true;
            };
            buttons.Children.Add(button);
        }
        buttons.Children.Add(new Button { Content = L.T("キャンセル"), IsCancel = true });
        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 8) });
        panel.Children.Add(new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, MaxWidth = 460, Margin = new Thickness(0, 0, 0, 18) });
        panel.Children.Add(buttons);
        window.Content = panel;
        window.ShowDialog();
        return result;
    }
}
