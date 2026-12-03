using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BetterD75.Device;

namespace BetterD75.UI;

/// <summary>Draws the D75 with the live LED colours; keys can be clicked or dragged over to select/paint them.</summary>
public sealed class KeyboardView : FrameworkElement
{
    private const double Pad = 0.35; // key units around the board
    private readonly byte[] _frame = new byte[D75Device.MatrixLength * 3];
    private readonly byte[] _next = new byte[D75Device.MatrixLength * 3];
    private readonly System.Diagnostics.Stopwatch _clock = System.Diagnostics.Stopwatch.StartNew();
    private bool _forceRedraw = true;
    private readonly Dictionary<string, FormattedText> _labels = new();
    private readonly HashSet<int> _dragVisited = new();
    private double _unit, _ox, _oy, _lastRender;
    private MouseButton? _dragButton;

    /// <summary>Supplies the current frame (RGB bytes per matrix index).</summary>
    public Action<byte[]>? FrameSource { get; set; }

    /// <summary>Replaces a key's legend (e.g. what a remapped key does); the printed legend is then shown small.</summary>
    public Func<int, string?>? LabelSource { get; set; }

    /// <summary>Keys drawn with a selection outline.</summary>
    public Func<int, bool>? IsHighlighted { get; set; }

    /// <summary>Raised when a key is clicked or dragged over (index, left button?).</summary>
    public event Action<int, bool>? KeyActivated;

    public KeyboardView()
    {
        ClipToBounds = true;
        Loaded += (_, _) => CompositionTarget.Rendering += OnRendering;
        Unloaded += (_, _) => CompositionTarget.Rendering -= OnRendering;
        Cursor = Cursors.Hand;
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        if (!IsVisible) return;
        // follow the screen refresh, capped at the engine rate (60): redraw only when the LEDs changed
        double now = _clock.Elapsed.TotalSeconds;
        if (now - _lastRender < 1 / 62.0) return;
        _lastRender = now;
        FrameSource?.Invoke(_next);
        if (!_forceRedraw && _next.AsSpan().SequenceEqual(_frame)) return;
        _forceRedraw = false;
        InvalidateVisual();
    }

    /// <summary>Redraw on the next tick even if the colours did not change (selection changed, etc.).</summary>
    public void Refresh() { _forceRedraw = true; }

    protected override Size MeasureOverride(Size availableSize)
    {
        double w = double.IsInfinity(availableSize.Width) ? 900 : availableSize.Width;
        double h = w * (KeyLayout.Height + 2 * Pad) / (KeyLayout.Width + 2 * Pad);
        if (!double.IsInfinity(availableSize.Height) && h > availableSize.Height)
        {
            h = availableSize.Height;
            w = h * (KeyLayout.Width + 2 * Pad) / (KeyLayout.Height + 2 * Pad);
        }
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        Buffer.BlockCopy(_next, 0, _frame, 0, _frame.Length);
        double W = ActualWidth, H = ActualHeight;
        _unit = Math.Min(W / (KeyLayout.Width + 2 * Pad), H / (KeyLayout.Height + 2 * Pad));
        _ox = (W - KeyLayout.Width * _unit) / 2;
        _oy = (H - KeyLayout.Height * _unit) / 2;

        // case
        var caseRect = new Rect(_ox - Pad * _unit, _oy - Pad * _unit, (KeyLayout.Width + 2 * Pad) * _unit, (KeyLayout.Height + 2 * Pad) * _unit);
        dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x22)), new Pen(new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x38)), 1), caseRect, 14, 14);

        double gap = Math.Max(2, _unit * 0.07);
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var outline = new Pen(new SolidColorBrush(Color.FromRgb(0x9D, 0x6B, 0xFF)), Math.Max(2, _unit * 0.06));
        var keyEdge = new Pen(new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)), 1);

        foreach (var k in KeyLayout.Keys)
        {
            var r = KeyRect(k);
            var inner = new Rect(r.X + gap / 2, r.Y + gap / 2, Math.Max(1, r.Width - gap), Math.Max(1, r.Height - gap));
            byte cr = _frame[3 * k.Index], cg = _frame[3 * k.Index + 1], cb = _frame[3 * k.Index + 2];
            double lum = (0.299 * cr + 0.587 * cg + 0.114 * cb) / 255;

            // glow under the key, then the keycap
            if (lum > 0.03)
            {
                var glow = new SolidColorBrush(Color.FromArgb((byte)(70 * Math.Min(1, lum * 2)), cr, cg, cb));
                var g = inner; g.Inflate(gap * 0.8, gap * 0.8);
                dc.DrawRoundedRectangle(glow, null, g, _unit * 0.16, _unit * 0.16);
            }
            var cap = new LinearGradientBrush(
                Color.FromRgb((byte)(28 + cr * 0.85), (byte)(28 + cg * 0.85), (byte)(34 + cb * 0.85)),
                Color.FromRgb((byte)(20 + cr * 0.6), (byte)(20 + cg * 0.6), (byte)(26 + cb * 0.6)), 90);
            cap.Freeze();
            bool hi = IsHighlighted?.Invoke(k.Index) == true;
            dc.DrawRoundedRectangle(cap, hi ? outline : keyEdge, inner, _unit * 0.12, _unit * 0.12);

            string? over = LabelSource?.Invoke(k.Index);
            string text = over ?? k.Label;
            if (text.Length > 0)
            {
                var ft = Label(text, lum > 0.62 ? Brushes.Black : Brushes.White, dpi);
                dc.DrawText(ft, new Point(inner.X + (inner.Width - ft.Width) / 2, inner.Y + (inner.Height - ft.Height) / 2 + (over != null ? _unit * 0.08 : 0)));
            }
            if (over != null && k.Label.Length > 0)
            {
                // the key's printed legend, small in the corner
                var small = Label(k.Label, SubBrush, dpi, 0.17);
                dc.DrawText(small, new Point(inner.X + _unit * 0.08, inner.Y + _unit * 0.04));
            }
        }
    }

    private static readonly Brush SubBrush = MakeFrozen(Color.FromArgb(170, 220, 220, 235));
    private static Brush MakeFrozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private FormattedText Label(string text, Brush brush, double dpi, double scale = 0)
    {
        string key = text + (brush == Brushes.Black ? "|b" : brush == SubBrush ? "|s" : "|w") + Math.Round(_unit) + "|" + scale;
        if (_labels.TryGetValue(key, out var ft)) return ft;
        double size = Math.Max(scale > 0 ? 7 : 8, _unit * (scale > 0 ? scale : text.Length > 3 ? 0.22 : 0.3));
        ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal), size, brush, dpi);
        if (_labels.Count > 600) _labels.Clear();
        _labels[key] = ft;
        return ft;
    }

    private Rect KeyRect(Device.Key k) => new(_ox + k.X * _unit, _oy + k.Y * _unit, k.W * _unit, k.H * _unit);

    private int HitTest(Point p)
    {
        foreach (var k in KeyLayout.Keys) if (KeyRect(k).Contains(p)) return k.Index;
        return -1;
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.ChangedButton is not (MouseButton.Left or MouseButton.Right)) return;
        _dragButton = e.ChangedButton;
        _dragVisited.Clear();
        CaptureMouse();
        Visit(e.GetPosition(this));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (_dragButton != null) Visit(e.GetPosition(this));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        _dragButton = null;
        ReleaseMouseCapture();
    }

    private void Visit(Point p)
    {
        int i = HitTest(p);
        if (i < 0 || !_dragVisited.Add(i)) return;
        KeyActivated?.Invoke(i, _dragButton == MouseButton.Left);
        InvalidateVisual();
    }
}
