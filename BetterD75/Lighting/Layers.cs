using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Windows.Media;
using BetterD75.Device;

namespace BetterD75.Lighting;

public enum BlendMode { Normal, Add }

public enum WaveDirection { LeftToRight, RightToLeft, TopToBottom, BottomToTop, OutFromCenter, InToCenter }

/// <summary>Per-frame data shared by all layers.</summary>
public sealed class FrameContext
{
    public double Time;         // seconds since the engine started
    public double Dt;           // seconds since the previous frame
    public readonly Random Random = new();
    /// <summary>Matrix indices that have a physical key (one per key, no duplicates).</summary>
    public static readonly int[] KeyIndices = BuildKeyIndices();

    private static int[] BuildKeyIndices()
    {
        var l = new List<int>();
        foreach (var k in KeyLayout.Keys) l.Add(k.Index);
        return l.ToArray();
    }
}

/// <summary>
/// One lighting layer. Layers are composited bottom → top; each writes a colour and an alpha (0..1)
/// for every key, which the engine multiplies by the layer opacity and the layer's key selection.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(StaticLayer), "static")]
[JsonDerivedType(typeof(PerKeyLayer), "perkey")]
[JsonDerivedType(typeof(SpectrumLayer), "spectrum")]
[JsonDerivedType(typeof(WaveLayer), "wave")]
[JsonDerivedType(typeof(BreathingLayer), "breathing")]
[JsonDerivedType(typeof(StarlightLayer), "starlight")]
[JsonDerivedType(typeof(ReactiveLayer), "reactive")]
[JsonDerivedType(typeof(RippleLayer), "ripple")]
[JsonDerivedType(typeof(FireLayer), "fire")]
public abstract class Layer : Observable
{
    private string _name = "";
    private bool _enabled = true;
    private int _opacity = 100;
    private BlendMode _blend = BlendMode.Normal;
    private bool _allKeys = true;

    public string Name { get => _name; set => Set(ref _name, value); }
    public bool Enabled { get => _enabled; set => Set(ref _enabled, value); }
    /// <summary>0..100</summary>
    public int Opacity { get => _opacity; set => Set(ref _opacity, Math.Clamp(value, 0, 100)); }
    public BlendMode Blend { get => _blend; set => Set(ref _blend, value); }
    /// <summary>True: the layer covers the whole keyboard; false: only <see cref="Keys"/>.</summary>
    public bool AllKeys { get => _allKeys; set => Set(ref _allKeys, value); }
    public HashSet<int> Keys { get; set; } = new();

    [JsonIgnore] public abstract string Kind { get; }
    [JsonIgnore] public virtual bool IsInteractive => false;

    public abstract void Render(FrameContext ctx, Rgbf[] color, float[] alpha);
    public virtual void OnKey(FrameContext ctx, int index, bool down) { }

    /// <summary>Notifies the UI that the key selection changed.</summary>
    public void TouchKeys() => Raise(nameof(Keys));

    public static Layer CreateDefault(string kind) => kind switch
    {
        "static" => new StaticLayer { Name = UI.Loc.T("Colore fisso", "Solid colour") },
        "perkey" => new PerKeyLayer { Name = UI.Loc.T("Colori per tasto", "Per-key colours") },
        "spectrum" => new SpectrumLayer { Name = UI.Loc.T("Ciclo spettro", "Spectrum cycle") },
        "wave" => new WaveLayer { Name = UI.Loc.T("Onda", "Wave") },
        "breathing" => new BreathingLayer { Name = UI.Loc.T("Respiro", "Breathing") },
        "starlight" => new StarlightLayer { Name = UI.Loc.T("Luce stellare", "Starlight") },
        "reactive" => new ReactiveLayer { Name = UI.Loc.T("Reattivo", "Reactive") },
        "ripple" => new RippleLayer { Name = UI.Loc.T("Increspatura", "Ripple") },
        "fire" => new FireLayer { Name = UI.Loc.T("Fuoco", "Fire") },
        _ => throw new ArgumentException(kind),
    };

    public static (string Id, string Label, string Description)[] Catalog => new[]
    {
        ("static", UI.Loc.T("Colore fisso", "Solid colour"), UI.Loc.T("Un colore su tutti i tasti scelti", "One colour on the chosen keys")),
        ("perkey", UI.Loc.T("Colori per tasto", "Per-key colours"), UI.Loc.T("Dai a ogni tasto il suo colore: sempre acceso o solo quando lo premi", "Give each key its own colour: always on, or only when you press it")),
        ("spectrum", UI.Loc.T("Ciclo spettro", "Spectrum cycle"), UI.Loc.T("Tutti i tasti scorrono i colori insieme", "All keys cycle through the colours together")),
        ("wave", UI.Loc.T("Onda", "Wave"), UI.Loc.T("Un'onda di colore attraversa la tastiera", "A wave of colour sweeps across the keyboard")),
        ("breathing", UI.Loc.T("Respiro", "Breathing"), UI.Loc.T("Il colore si accende e si spegne lentamente", "The colour slowly fades in and out")),
        ("starlight", UI.Loc.T("Luce stellare", "Starlight"), UI.Loc.T("Tasti casuali che si accendono e svaniscono", "Random keys twinkle and fade")),
        ("reactive", UI.Loc.T("Reattivo", "Reactive"), UI.Loc.T("Il tasto premuto si illumina e si spegne nel tempo scelto", "Pressed keys light up, then fade out over the time you set")),
        ("ripple", UI.Loc.T("Increspatura", "Ripple"), UI.Loc.T("Un'onda parte dal tasto premuto", "A ring of light spreads from each pressed key")),
        ("fire", UI.Loc.T("Fuoco", "Fire"), UI.Loc.T("Fiamme che salgono dal basso, più forti mentre scrivi", "Flames rise from the bottom and grow as you type")),
    };
}

public sealed class StaticLayer : Layer
{
    private Color _color = Color.FromRgb(124, 58, 237);
    public Color Color { get => _color; set => Set(ref _color, value); }
    public override string Kind => UI.Loc.T("Colore fisso", "Solid colour");

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        var c = Rgbf.From(_color);
        foreach (int i in FrameContext.KeyIndices) { color[i] = c; alpha[i] = 1; }
    }
}

public sealed class PerKeyLayer : Layer
{
    private Color _brush = System.Windows.Media.Colors.White;
    public Dictionary<int, Color> Colors { get; set; } = new();
    /// <summary>Colour used when painting keys in the editor.</summary>
    public Color Brush { get => _brush; set => Set(ref _brush, value); }
    public override string Kind => UI.Loc.T("Colori per tasto", "Per-key colours");

    private bool _onlyWhenPressed;
    private int _durationMs = 600;
    private readonly double[] _released = new double[D75Device.MatrixLength];
    private readonly bool[] _down = new bool[D75Device.MatrixLength];

    public PerKeyLayer() => Array.Fill(_released, double.NegativeInfinity);

    /// <summary>False: painted keys are always lit. True: a painted key lights up in its colour only when pressed.</summary>
    public bool OnlyWhenPressed { get => _onlyWhenPressed; set { if (Set(ref _onlyWhenPressed, value)) Raise(nameof(IsInteractive)); } }
    /// <summary>Afterglow after the key is released (press mode only).</summary>
    public int DurationMs { get => _durationMs; set => Set(ref _durationMs, Math.Clamp(value, 50, 10000)); }
    public override bool IsInteractive => _onlyWhenPressed;
    private bool _paintWithKeyboard;
    /// <summary>Editor only: pressing a physical key paints it with <see cref="Brush"/>.</summary>
    [JsonIgnore] public bool PaintWithKeyboard { get => _paintWithKeyboard; set => Set(ref _paintWithKeyboard, value); }

    public void Paint(int index, Color? c)
    {
        lock (Colors)
        {
            if (c is { } v) Colors[index] = v; else Colors.Remove(index);
        }
        Raise(nameof(Colors));
    }

    public override void OnKey(FrameContext ctx, int index, bool down)
    {
        if ((uint)index >= (uint)_down.Length) return;
        if (down) _down[index] = true;
        else if (_down[index]) { _down[index] = false; _released[index] = ctx.Time; }
    }

    private double _now;
    /// <summary>Briefly shows a key in press mode (used while painting, so the user sees the result).</summary>
    public void Flash(int index)
    {
        if ((uint)index < (uint)_released.Length) _released[index] = Math.Max(_now, 0) + 0.4;
    }

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        _now = ctx.Time;
        double dur = _durationMs / 1000.0;
        lock (Colors)
        {
            foreach (var (i, c) in Colors)
            {
                if ((uint)i >= (uint)color.Length) continue;
                float a = 1;
                if (_onlyWhenPressed && !_down[i])
                {
                    double x = (ctx.Time - _released[i]) / dur;
                    if (double.IsNaN(x) || x >= 1) continue;
                    a = x <= 0 ? 1 : (float)(1 - x * x * (3 - 2 * x));
                }
                color[i] = Rgbf.From(c); alpha[i] = a;
            }
        }
    }
}

public sealed class SpectrumLayer : Layer
{
    private int _speed = 3, _saturation = 100;
    public int Speed { get => _speed; set => Set(ref _speed, Math.Clamp(value, 1, 10)); }
    public int Saturation { get => _saturation; set => Set(ref _saturation, Math.Clamp(value, 0, 100)); }
    public override string Kind => UI.Loc.T("Ciclo spettro", "Spectrum cycle");

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        var c = ColorUtil.Hsv(ctx.Time * _speed * 0.02, _saturation / 100.0, 1);
        foreach (int i in FrameContext.KeyIndices) { color[i] = c; alpha[i] = 1; }
    }
}

public sealed class WaveLayer : Layer
{
    private WaveDirection _direction = WaveDirection.LeftToRight;
    private int _speed = 4, _size = 16;
    private bool _rainbow = true;
    private Color _color1 = Color.FromRgb(124, 58, 237), _color2 = Color.FromRgb(0, 200, 255);

    public WaveDirection Direction { get => _direction; set => Set(ref _direction, value); }
    public int Speed { get => _speed; set => Set(ref _speed, Math.Clamp(value, 1, 10)); }
    /// <summary>Wavelength in keys.</summary>
    public int Size { get => _size; set => Set(ref _size, Math.Clamp(value, 2, 40)); }
    public bool Rainbow { get => _rainbow; set => Set(ref _rainbow, value); }
    public Color Color1 { get => _color1; set => Set(ref _color1, value); }
    public Color Color2 { get => _color2; set => Set(ref _color2, value); }
    public override string Kind => UI.Loc.T("Onda", "Wave");

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        double cx = KeyLayout.Width / 2, cy = KeyLayout.Height / 2;
        Rgbf a = Rgbf.From(_color1), b = Rgbf.From(_color2);
        foreach (int i in FrameContext.KeyIndices)
        {
            var k = KeyLayout.ByIndex[i]!;
            double x = k.CenterX, y = k.CenterY, d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy) * 2);
            double pos = _direction switch
            {
                WaveDirection.LeftToRight => x,
                WaveDirection.RightToLeft => -x,
                WaveDirection.TopToBottom => y * 2.5,
                WaveDirection.BottomToTop => -y * 2.5,
                WaveDirection.OutFromCenter => d,
                _ => -d,
            };
            double phase = pos / _size - ctx.Time * _speed * 0.12;
            phase -= Math.Floor(phase);
            color[i] = _rainbow
                ? ColorUtil.Hsv(phase, 1, 1)
                : Rgbf.Lerp(a, b, (float)(0.5 - 0.5 * Math.Cos(phase * 2 * Math.PI)));
            alpha[i] = 1;
        }
    }
}

public sealed class BreathingLayer : Layer
{
    private Color _color1 = Color.FromRgb(124, 58, 237), _color2 = Color.FromRgb(255, 255, 255);
    private bool _twoColors, _randomColors;
    private double _period = 4;
    private int _lastCycle = -1;
    private Rgbf _current;

    public Color Color1 { get => _color1; set => Set(ref _color1, value); }
    public Color Color2 { get => _color2; set => Set(ref _color2, value); }
    public bool TwoColors { get => _twoColors; set => Set(ref _twoColors, value); }
    public bool RandomColors { get => _randomColors; set => Set(ref _randomColors, value); }
    /// <summary>Seconds per breath.</summary>
    public double Period { get => _period; set => Set(ref _period, Math.Clamp(value, 0.5, 20)); }
    public override string Kind => UI.Loc.T("Respiro", "Breathing");

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        double cyclePos = ctx.Time / _period;
        int cycle = (int)Math.Floor(cyclePos);
        if (cycle != _lastCycle)
        {
            _lastCycle = cycle;
            _current = _randomColors ? ColorUtil.RandomVivid(ctx.Random)
                : _twoColors && (cycle & 1) == 1 ? Rgbf.From(_color2) : Rgbf.From(_color1);
        }
        float k = (float)(0.5 - 0.5 * Math.Cos((cyclePos - cycle) * 2 * Math.PI));
        foreach (int i in FrameContext.KeyIndices) { color[i] = _current; alpha[i] = k; }
    }
}

public sealed class StarlightLayer : Layer
{
    private Color _color1 = Colors.White, _color2 = Color.FromRgb(124, 58, 237);
    private bool _randomColors, _twoColors = true;
    private int _density = 8, _durationMs = 1200;
    private double _spawn;
    private readonly List<(int Index, double Start, Rgbf Color)> _stars = new();

    public Color Color1 { get => _color1; set => Set(ref _color1, value); }
    public Color Color2 { get => _color2; set => Set(ref _color2, value); }
    public bool TwoColors { get => _twoColors; set => Set(ref _twoColors, value); }
    public bool RandomColors { get => _randomColors; set => Set(ref _randomColors, value); }
    /// <summary>New stars per second.</summary>
    public int Density { get => _density; set => Set(ref _density, Math.Clamp(value, 1, 60)); }
    public int DurationMs { get => _durationMs; set => Set(ref _durationMs, Math.Clamp(value, 100, 10000)); }
    public override string Kind => UI.Loc.T("Luce stellare", "Starlight");

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        double dur = _durationMs / 1000.0;
        _spawn += _density * ctx.Dt;
        while (_spawn >= 1)
        {
            _spawn -= 1;
            int idx = FrameContext.KeyIndices[ctx.Random.Next(FrameContext.KeyIndices.Length)];
            Rgbf c = _randomColors ? ColorUtil.RandomVivid(ctx.Random)
                : _twoColors && ctx.Random.Next(2) == 1 ? Rgbf.From(_color2) : Rgbf.From(_color1);
            _stars.Add((idx, ctx.Time, c));
        }
        _stars.RemoveAll(s => ctx.Time - s.Start > dur);
        foreach (var s in _stars)
        {
            float k = (float)Math.Sin(Math.PI * Math.Clamp((ctx.Time - s.Start) / dur, 0, 1));
            if (k >= alpha[s.Index]) { color[s.Index] = s.Color; alpha[s.Index] = k; }
        }
    }
}

public sealed class ReactiveLayer : Layer
{
    private Color _color = Colors.White, _fadeColor = Color.FromRgb(124, 58, 237);
    private bool _randomColor, _useFadeColor = true, _holdWhilePressed = true, _smooth = true;
    private int _durationMs = 600;
    private readonly double[] _pressed = new double[D75Device.MatrixLength];
    private readonly double[] _released = new double[D75Device.MatrixLength];
    private readonly bool[] _down = new bool[D75Device.MatrixLength];
    private readonly Rgbf[] _keyColor = new Rgbf[D75Device.MatrixLength];

    public ReactiveLayer() { Array.Fill(_released, double.NegativeInfinity); Array.Fill(_pressed, double.NegativeInfinity); }

    public Color Color { get => _color; set => Set(ref _color, value); }
    /// <summary>Colour the key fades through before turning off.</summary>
    public Color FadeColor { get => _fadeColor; set => Set(ref _fadeColor, value); }
    public bool UseFadeColor { get => _useFadeColor; set => Set(ref _useFadeColor, value); }
    public bool RandomColor { get => _randomColor; set => Set(ref _randomColor, value); }
    /// <summary>Stay fully lit while the key is held; the fade starts on release.</summary>
    public bool HoldWhilePressed { get => _holdWhilePressed; set => Set(ref _holdWhilePressed, value); }
    public bool Smooth { get => _smooth; set => Set(ref _smooth, value); }
    /// <summary>How long the key stays lit after the press/release (afterglow).</summary>
    public int DurationMs { get => _durationMs; set => Set(ref _durationMs, Math.Clamp(value, 50, 10000)); }
    public override string Kind => UI.Loc.T("Reattivo", "Reactive");
    public override bool IsInteractive => true;

    public override void OnKey(FrameContext ctx, int index, bool down)
    {
        if (down)
        {
            if (!_down[index]) { _pressed[index] = ctx.Time; _keyColor[index] = _randomColor ? ColorUtil.RandomVivid(ctx.Random) : Rgbf.From(_color); }
            _down[index] = true;
        }
        else if (_down[index]) { _down[index] = false; _released[index] = ctx.Time; }
    }

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        double dur = _durationMs / 1000.0;
        var fade = Rgbf.From(_fadeColor);
        foreach (int i in FrameContext.KeyIndices)
        {
            double age;
            if (_down[i]) age = _holdWhilePressed ? 0 : ctx.Time - _pressed[i];
            else age = _holdWhilePressed ? ctx.Time - _released[i] : ctx.Time - _pressed[i];
            if (double.IsInfinity(age) || age >= dur) continue;
            double x = Math.Clamp(age / dur, 0, 1);
            float k = (float)(_smooth ? 1 - x * x * (3 - 2 * x) : 1 - x);
            color[i] = _useFadeColor && !_randomColor ? Rgbf.Lerp(_keyColor[i], fade, (float)Math.Min(1, x * 1.6)) : _keyColor[i];
            alpha[i] = k;
        }
    }
}

public sealed class RippleLayer : Layer
{
    private Color _color = Color.FromRgb(0, 200, 255);
    private bool _randomColor;
    private int _speed = 20, _width = 2, _durationMs = 900;
    private readonly List<(double X, double Y, double Start, Rgbf Color)> _ripples = new();

    public Color Color { get => _color; set => Set(ref _color, value); }
    public bool RandomColor { get => _randomColor; set => Set(ref _randomColor, value); }
    /// <summary>Keys per second.</summary>
    public int Speed { get => _speed; set => Set(ref _speed, Math.Clamp(value, 3, 80)); }
    /// <summary>Ring width in keys.</summary>
    public int Width { get => _width; set => Set(ref _width, Math.Clamp(value, 1, 8)); }
    public int DurationMs { get => _durationMs; set => Set(ref _durationMs, Math.Clamp(value, 100, 5000)); }
    public override string Kind => UI.Loc.T("Increspatura", "Ripple");
    public override bool IsInteractive => true;

    public override void OnKey(FrameContext ctx, int index, bool down)
    {
        if (!down) return;
        var k = KeyLayout.ByIndex[index];
        if (k == null) return;
        if (_ripples.Count > 40) _ripples.RemoveAt(0);
        _ripples.Add((k.CenterX, k.CenterY, ctx.Time, _randomColor ? ColorUtil.RandomVivid(ctx.Random) : Rgbf.From(_color)));
    }

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        double life = _durationMs / 1000.0;
        _ripples.RemoveAll(r => ctx.Time - r.Start > life);
        if (_ripples.Count == 0) return;
        foreach (int i in FrameContext.KeyIndices)
        {
            var key = KeyLayout.ByIndex[i]!;
            foreach (var r in _ripples)
            {
                double age = ctx.Time - r.Start;
                double dx = key.CenterX - r.X, dy = (key.CenterY - r.Y) * 1.15;
                double d = Math.Sqrt(dx * dx + dy * dy);
                double front = _speed * age;
                double k = Math.Max(0, 1 - Math.Abs(d - front) / _width) * (1 - age / life);
                if (k > alpha[i]) { alpha[i] = (float)k; color[i] = r.Color; }
            }
        }
    }
}

public sealed class FireLayer : Layer
{
    private int _intensity = 5;
    private bool _reactsToTyping = true;
    private double _heatBoost;
    private readonly double[] _noise = new double[D75Device.MatrixLength];

    /// <summary>Flame height 1..10.</summary>
    public int Intensity { get => _intensity; set => Set(ref _intensity, Math.Clamp(value, 1, 10)); }
    public bool ReactsToTyping { get => _reactsToTyping; set => Set(ref _reactsToTyping, value); }
    public override string Kind => UI.Loc.T("Fuoco", "Fire");
    public override bool IsInteractive => true;

    public override void OnKey(FrameContext ctx, int index, bool down)
    {
        if (down && _reactsToTyping) _heatBoost = Math.Min(1, _heatBoost + 0.12);
    }

    public override void Render(FrameContext ctx, Rgbf[] color, float[] alpha)
    {
        _heatBoost = Math.Max(0, _heatBoost - ctx.Dt * 0.35);
        double height = 0.25 + _intensity * 0.07 + _heatBoost * 0.35; // fraction of keyboard height
        foreach (int i in FrameContext.KeyIndices)
        {
            var k = KeyLayout.ByIndex[i]!;
            _noise[i] += (ctx.Random.NextDouble() - 0.5) * ctx.Dt * 6;
            _noise[i] = Math.Clamp(_noise[i], -0.35, 0.35);
            double flicker = 0.5 + 0.5 * Math.Sin(ctx.Time * 7 + k.CenterX * 1.7 + _noise[i] * 4);
            double fromBottom = 1 - k.CenterY / KeyLayout.Height;               // 0 bottom .. 1 top
            double heat = Math.Clamp(1 - fromBottom / height + (flicker - 0.5) * 0.45 + _noise[i], 0, 1);
            // black → red → orange → yellow
            Rgbf c = heat < 0.5 ? new Rgbf((float)(heat * 2), (float)(heat * 0.3), 0)
                                : new Rgbf(1, (float)(0.15 + (heat - 0.5) * 1.5), (float)Math.Max(0, (heat - 0.85) * 2));
            color[i] = c; alpha[i] = (float)Math.Min(1, heat * 1.4);
        }
    }
}
