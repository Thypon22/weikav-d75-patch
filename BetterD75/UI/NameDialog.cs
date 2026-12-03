using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace BetterD75.UI;

/// <summary>Small dark dialog that asks for a name. Returns null when cancelled.</summary>
public sealed class NameDialog : Window
{
    private readonly TextBox _box = new() { FontSize = 14, Margin = new Thickness(0, 10, 0, 0) };
    private readonly TextBlock _error = new() { FontSize = 12, Margin = new Thickness(0, 6, 0, 0), Foreground = (Brush)Application.Current.Resources["Warn"] };
    private readonly Func<string, string?> _validate;

    private NameDialog(string title, string prompt, string initial, Func<string, string?> validate)
    {
        _validate = validate;
        Title = title;
        Width = 420;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = (Brush)Application.Current.Resources["Panel"];
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;

        var ok = new Button { Content = Loc.T("Salva", "Save"), IsDefault = true, Style = (Style)Application.Current.Resources["AccentButton"], MinWidth = 90 };
        var cancel = new Button { Content = Loc.T("Annulla", "Cancel"), IsCancel = true, MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        ok.Click += (_, _) => Accept();

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        buttons.Children.Add(ok); buttons.Children.Add(cancel);

        var panel = new StackPanel { Margin = new Thickness(20) };
        panel.Children.Add(new TextBlock { Text = prompt, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(_box);
        panel.Children.Add(_error);
        panel.Children.Add(buttons);
        Content = panel;

        _box.Text = initial;
        _box.TextChanged += (_, _) => _error.Text = "";
        Loaded += (_, _) => { _box.Focus(); _box.SelectAll(); Keyboard.Focus(_box); };
    }

    public string? Result { get; private set; }

    private void Accept()
    {
        string name = _box.Text.Trim();
        string? problem = name.Length == 0 ? Loc.T("Scrivi un nome.", "Type a name.") : _validate(name);
        if (problem != null) { _error.Text = problem; return; }
        Result = name;
        DialogResult = true;
    }

    /// <param name="validate">Returns an error message, or null when the name is fine.</param>
    public static string? Ask(Window owner, string title, string prompt, string initial, Func<string, string?> validate)
    {
        var d = new NameDialog(title, prompt, initial, validate) { Owner = owner };
        return d.ShowDialog() == true ? d.Result : null;
    }
}
