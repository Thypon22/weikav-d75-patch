using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace BetterD75.UI;

/// <summary>
/// Guided tour drawn over the main window: the window is dimmed except for the element being explained,
/// with a card next to it (Back / Next / Skip). Esc skips, Enter and the arrow keys move between steps.
/// </summary>
public sealed class TourOverlay : Grid
{
    public sealed record Step(string Title, string Text, Func<FrameworkElement?>? Target = null, Action? Enter = null);

    private readonly Path _dim = new() { Fill = new SolidColorBrush(Color.FromArgb(0xC8, 0x05, 0x05, 0x08)), IsHitTestVisible = false };
    private readonly Border _ring = new() { BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), IsHitTestVisible = false };
    private readonly Border _card = new() { Width = 400, CornerRadius = new CornerRadius(12), Padding = new Thickness(22, 18, 22, 16), BorderThickness = new Thickness(1) };
    private readonly Canvas _canvas = new();
    private readonly TextBlock _title = new() { FontSize = 18, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _text = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), LineHeight = 20 };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _back = new(), _next = new(), _skip = new();
    private List<Step> _steps = new();
    private int _index;

    /// <summary>Raised when the tour ends, by finishing it or skipping it.</summary>
    public event Action? Finished;

    public bool IsRunning => Visibility == Visibility.Visible;

    public TourOverlay()
    {
        Visibility = Visibility.Collapsed;
        Background = Brushes.Transparent; // the rest of the window cannot be clicked during the tour
        Focusable = true;
        Panel.SetZIndex(this, 1000);

        var res = Application.Current;
        _ring.BorderBrush = (Brush)res.FindResource("AccentHi");
        _card.Background = (Brush)res.FindResource("Panel2");
        _card.BorderBrush = (Brush)res.FindResource("Line");
        _card.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Opacity = 0.6, Color = Colors.Black };
        _title.Foreground = (Brush)res.FindResource("Text");
        _text.Foreground = (Brush)res.FindResource("Sub");

        _back.Content = Loc.T("Indietro", "Back");
        _skip.Content = Loc.T("Salta il tour", "Skip tour");
        _next.Style = (Style)res.FindResource("AccentButton");
        _back.Margin = new Thickness(6, 0, 0, 0);
        _next.Margin = new Thickness(6, 0, 0, 0);
        _skip.Background = Brushes.Transparent; _skip.BorderBrush = Brushes.Transparent;
        _skip.Foreground = (Brush)res.FindResource("Sub");
        _back.Click += (_, _) => Go(_index - 1);
        _next.Click += (_, _) => Go(_index + 1);
        _skip.Click += (_, _) => End();

        var buttons = new DockPanel { Margin = new Thickness(0, 18, 0, 0), LastChildFill = false };
        DockPanel.SetDock(_dots, Dock.Left);
        var right = new StackPanel { Orientation = Orientation.Horizontal };
        right.Children.Add(_skip); right.Children.Add(_back); right.Children.Add(_next);
        DockPanel.SetDock(right, Dock.Right);
        buttons.Children.Add(_dots); buttons.Children.Add(right);

        var content = new StackPanel();
        content.Children.Add(_title); content.Children.Add(_text); content.Children.Add(buttons);
        _card.Child = content;

        _canvas.Children.Add(_dim);
        _canvas.Children.Add(_ring);
        _canvas.Children.Add(_card);
        Children.Add(_canvas);

        SizeChanged += (_, _) => { if (IsRunning) Arrange(); };
        PreviewKeyDown += OnKey;
    }

    public void Start(List<Step> steps)
    {
        if (steps.Count == 0) return;
        _steps = steps;
        Visibility = Visibility.Visible;
        _dots.Children.Clear();
        for (int i = 0; i < steps.Count; i++)
            _dots.Children.Add(new Ellipse { Width = 7, Height = 7, Margin = new Thickness(0, 0, 5, 0) });
        Go(0);
    }

    private void Go(int index)
    {
        if (index >= _steps.Count) { End(); return; }
        _index = Math.Max(0, index);
        var step = _steps[_index];
        step.Enter?.Invoke();

        _title.Text = step.Title;
        _text.Text = step.Text;
        bool first = _index == 0, last = _index == _steps.Count - 1;
        _back.Visibility = first || last ? Visibility.Collapsed : Visibility.Visible;
        _skip.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        _next.Content = first ? Loc.T("Inizia il tour", "Start the tour") : last ? Loc.T("Fine", "Done") : Loc.T("Avanti", "Next");
        var on = (Brush)Application.Current.FindResource("Accent");
        var off = (Brush)Application.Current.FindResource("Line");
        for (int i = 0; i < _dots.Children.Count; i++) ((Ellipse)_dots.Children[i]).Fill = i == _index ? on : off;

        _card.Opacity = 0;
        // a tab change has to be laid out before the target can be measured
        Dispatcher.BeginInvoke(() =>
        {
            Arrange();
            _card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
            _next.Focus();
        }, DispatcherPriority.Loaded);
    }

    private void Arrange()
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        var full = new Rect(0, 0, w, h);
        Rect? hole = null;
        var target = _steps[_index].Target?.Invoke();
        if (target is { IsVisible: true } && target.ActualWidth > 0)
        {
            try
            {
                var r = target.TransformToVisual(this).TransformBounds(new Rect(target.RenderSize));
                r.Inflate(6, 6);
                r.Intersect(new Rect(8, 8, w - 16, h - 16));
                if (!r.IsEmpty) hole = r;
            }
            catch (InvalidOperationException) { }
        }

        var geo = new GeometryGroup { FillRule = FillRule.EvenOdd };
        geo.Children.Add(new RectangleGeometry(full));
        if (hole is { } hr) geo.Children.Add(new RectangleGeometry(hr, 10, 10));
        _dim.Data = geo;

        if (hole is { } ring)
        {
            _ring.Visibility = Visibility.Visible;
            _ring.Width = ring.Width; _ring.Height = ring.Height;
            Canvas.SetLeft(_ring, ring.X); Canvas.SetTop(_ring, ring.Y);
        }
        else _ring.Visibility = Visibility.Collapsed;

        _card.Measure(new Size(_card.Width, double.PositiveInfinity));
        double cw = _card.Width, ch = _card.DesiredSize.Height, gap = 16, m = 16;
        double x, y;
        if (hole is not { } t) { x = (w - cw) / 2; y = (h - ch) / 2; }
        else if (t.Bottom + gap + ch <= h - m) { x = t.X + t.Width / 2 - cw / 2; y = t.Bottom + gap; }
        else if (t.Top - gap - ch >= m) { x = t.X + t.Width / 2 - cw / 2; y = t.Top - gap - ch; }
        else if (t.Right + gap + cw <= w - m) { x = t.Right + gap; y = t.Y + t.Height / 2 - ch / 2; }
        else if (t.Left - gap - cw >= m) { x = t.Left - gap - cw; y = t.Y + t.Height / 2 - ch / 2; }
        else { x = t.Right - cw - 24; y = t.Bottom - ch - 24; } // target fills the window: card inside its corner
        Canvas.SetLeft(_card, Math.Clamp(x, m, Math.Max(m, w - cw - m)));
        Canvas.SetTop(_card, Math.Clamp(y, m, Math.Max(m, h - ch - m)));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: End(); break;
            case Key.Right: case Key.Enter: Go(_index + 1); break;
            case Key.Left: if (_index > 0 && _index < _steps.Count - 1) Go(_index - 1); break;
            default: return;
        }
        e.Handled = true;
    }

    private void End()
    {
        if (!IsRunning) return;
        Visibility = Visibility.Collapsed;
        _steps[^1].Enter?.Invoke(); // leave the window where the last step puts it
        Finished?.Invoke();
    }
}
