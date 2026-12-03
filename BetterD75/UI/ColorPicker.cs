using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using BetterD75.Lighting;

namespace BetterD75.UI;

/// <summary>Swatch button that opens a HSV picker with hex input and presets.</summary>
public sealed class ColorPicker : ContentControl
{
    public static readonly DependencyProperty SelectedColorProperty = DependencyProperty.Register(
        nameof(SelectedColor), typeof(Color), typeof(ColorPicker),
        new FrameworkPropertyMetadata(Colors.White, FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, (d, _) => ((ColorPicker)d).OnColorChanged()));

    public Color SelectedColor { get => (Color)GetValue(SelectedColorProperty); set => SetValue(SelectedColorProperty, value); }

    private static readonly Color[] Presets =
    {
        Color.FromRgb(255, 255, 255), Color.FromRgb(255, 40, 40), Color.FromRgb(255, 120, 0), Color.FromRgb(255, 220, 0),
        Color.FromRgb(60, 255, 60), Color.FromRgb(0, 255, 180), Color.FromRgb(0, 200, 255), Color.FromRgb(30, 80, 255),
        Color.FromRgb(124, 58, 237), Color.FromRgb(200, 60, 255), Color.FromRgb(255, 40, 160), Color.FromRgb(0, 0, 0),
    };

    private readonly Border _swatch = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1) };
    private readonly TextBlock _hexLabel = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), FontFamily = new FontFamily("Consolas") };
    private readonly Popup _popup = new() { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom };
    private readonly Grid _sv = new() { Width = 220, Height = 150, Cursor = Cursors.Cross };
    private readonly Border _svHue = new();
    private readonly Ellipse _svDot = new() { Width = 12, Height = 12, Stroke = Brushes.White, StrokeThickness = 2, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
    private readonly Grid _hueBar = new() { Width = 220, Height = 14, Margin = new Thickness(0, 10, 0, 0), Cursor = Cursors.Hand };
    private readonly Border _hueMark = new() { Width = 6, Height = 18, BorderBrush = Brushes.White, BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, -2, 0, -2), IsHitTestVisible = false };
    private readonly TextBox _hexBox = new() { Width = 90, FontFamily = new FontFamily("Consolas") };
    private double _h, _s = 1, _v = 1;
    private bool _updating;

    public ColorPicker()
    {
        var swatchButton = new Button { Padding = new Thickness(6, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left };
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        _swatch.BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255));
        row.Children.Add(_swatch); row.Children.Add(_hexLabel);
        swatchButton.Content = row;
        swatchButton.Click += (_, _) => { _popup.IsOpen = true; };
        _popup.PlacementTarget = swatchButton;
        Content = swatchButton;

        // saturation/value square
        _sv.Children.Add(_svHue);
        _sv.Children.Add(new Border { Background = new LinearGradientBrush(Colors.White, Color.FromArgb(0, 255, 255, 255), 0) });
        _sv.Children.Add(new Border { Background = new LinearGradientBrush(Color.FromArgb(0, 0, 0, 0), Colors.Black, 90) });
        _sv.Children.Add(_svDot);
        _sv.MouseDown += (_, e) => { _sv.CaptureMouse(); PickSv(e.GetPosition(_sv)); };
        _sv.MouseMove += (_, e) => { if (_sv.IsMouseCaptured) PickSv(e.GetPosition(_sv)); };
        _sv.MouseUp += (_, _) => _sv.ReleaseMouseCapture();
        var svClip = new Border { CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _sv };

        // hue bar
        var hueBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        for (int i = 0; i <= 6; i++) hueBrush.GradientStops.Add(new GradientStop(ColorUtil.ToColor(ColorUtil.Hsv(i / 6.0, 1, 1)), i / 6.0));
        _hueBar.Children.Add(new Border { Background = hueBrush, CornerRadius = new CornerRadius(7) });
        _hueBar.Children.Add(_hueMark);
        _hueBar.MouseDown += (_, e) => { _hueBar.CaptureMouse(); PickHue(e.GetPosition(_hueBar)); };
        _hueBar.MouseMove += (_, e) => { if (_hueBar.IsMouseCaptured) PickHue(e.GetPosition(_hueBar)); };
        _hueBar.MouseUp += (_, _) => _hueBar.ReleaseMouseCapture();

        // presets
        var presets = new WrapPanel { Width = 220, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var c in Presets)
        {
            var b = new Border
            {
                Width = 16, Height = 16, Margin = new Thickness(0, 0, 2.3, 2), CornerRadius = new CornerRadius(4), Cursor = Cursors.Hand,
                Background = new SolidColorBrush(c), BorderBrush = new SolidColorBrush(Color.FromArgb(80, 255, 255, 255)), BorderThickness = new Thickness(1),
            };
            b.MouseLeftButtonDown += (_, _) => SelectedColor = c;
            presets.Children.Add(b);
        }

        var hexRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        hexRow.Children.Add(new TextBlock { Text = "HEX", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0), Foreground = (Brush)Application.Current.Resources["Sub"] });
        hexRow.Children.Add(_hexBox);
        _hexBox.TextChanged += (_, _) =>
        {
            if (_updating) return;
            if (ColorUtil.TryParseHex(_hexBox.Text, out var c) && _hexBox.Text.Trim().TrimStart('#').Length == 6) SelectedColor = c;
        };

        var panel = new StackPanel();
        panel.Children.Add(svClip); panel.Children.Add(_hueBar); panel.Children.Add(presets); panel.Children.Add(hexRow);
        _popup.Child = new Border
        {
            Background = (Brush)Application.Current.Resources["Panel2"], BorderBrush = (Brush)Application.Current.Resources["Line"],
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(12), Margin = new Thickness(0, 4, 8, 8),
            Child = panel, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 16, Opacity = 0.5, ShadowDepth = 3 },
        };

        OnColorChanged();
    }

    private void PickSv(Point p)
    {
        _s = Math.Clamp(p.X / _sv.Width, 0, 1);
        _v = 1 - Math.Clamp(p.Y / _sv.Height, 0, 1);
        CommitHsv();
    }

    private void PickHue(Point p)
    {
        _h = Math.Clamp(p.X / _hueBar.Width, 0, 0.9999);
        CommitHsv();
    }

    private void CommitHsv()
    {
        _updating = true;
        SelectedColor = ColorUtil.ToColor(ColorUtil.Hsv(_h, _s, _v));
        _updating = false;
        UpdateVisuals();
    }

    private void OnColorChanged()
    {
        if (!_updating)
        {
            var (h, s, v) = ColorUtil.ToHsv(SelectedColor);
            if (s > 0.01 && v > 0.01) _h = h;
            _s = s; _v = v;
        }
        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        var c = SelectedColor;
        _swatch.Background = new SolidColorBrush(c);
        _hexLabel.Text = ColorUtil.ToHex(c);
        _svHue.Background = new SolidColorBrush(ColorUtil.ToColor(ColorUtil.Hsv(_h, 1, 1)));
        _svDot.Margin = new Thickness(_s * _sv.Width - 6, (1 - _v) * _sv.Height - 6, 0, 0);
        _hueMark.Margin = new Thickness(_h * _hueBar.Width - 3, -2, 0, -2);
        if (!_hexBox.IsKeyboardFocused)
        {
            bool u = _updating; _updating = true;
            _hexBox.Text = ColorUtil.ToHex(c);
            _updating = u;
        }
    }
}
