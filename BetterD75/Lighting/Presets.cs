using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Media;
using BetterD75.Device;

namespace BetterD75.Lighting;

/// <summary>Ready-made lighting setups. Picking one creates a new profile with these layers.</summary>
public static class Presets
{
    /// <summary>Texts are "italiano|English" pairs.</summary>
    public sealed record Preset(string NamePair, string CategoryPair, string DescriptionPair, Func<IEnumerable<Layer>> Build)
    {
        public string Name => UI.Loc.Pick(NamePair);
        public string Category => UI.Loc.Pick(CategoryPair);
        public string Description => UI.Loc.Pick(DescriptionPair);
    }

    private static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    private static readonly Color Violet = C(124, 58, 237), White = Colors.White, Black = Colors.Black;

    private static HashSet<int> Keys(params string[] codes) => codes.Select(c => KeyLayout.FromCode(c)!.Index).ToHashSet();

    private static PerKeyLayer Paint(string name, params (Color Color, string[] Codes)[] groups)
    {
        var l = new PerKeyLayer { Name = name };
        foreach (var (color, codes) in groups) foreach (var code in codes) l.Colors[KeyLayout.FromCode(code)!.Index] = color;
        return l;
    }

    private static readonly string[] Wasd = { "KeyW", "KeyA", "KeyS", "KeyD" };
    private static readonly string[] Arrows = { "ArrowUp", "ArrowDown", "ArrowLeft", "ArrowRight" };
    private static readonly string[] FRow = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12" };
    private static readonly string[] Digits = { "Digit1", "Digit2", "Digit3", "Digit4", "Digit5", "Digit6", "Digit7", "Digit8", "Digit9", "Digit0" };
    private static readonly string[] Mods = { "ShiftLeft", "ShiftRight", "ControlLeft", "ControlRight", "AltLeft", "MetaLeft", "Fn", "CapsLock", "Tab", "Escape", "Enter", "Backspace" };

    public static readonly Preset[] All =
    {
        // ---------------------------------------------------------------- classic quick effects
        new("Onda arcobaleno|Rainbow wave", "Classici|Classic", "L'arcobaleno scorre da sinistra a destra|A rainbow flowing from left to right",
            () => new Layer[] { new WaveLayer { Name = "Onda|Wave", Rainbow = true, Speed = 4, Size = 16 } }),

        new("Ciclo spettro|Spectrum cycle", "Classici|Classic", "Tutta la tastiera cambia colore lentamente|The whole keyboard slowly changes colour",
            () => new Layer[] { new SpectrumLayer { Name = "Spettro|Spectrum", Speed = 3 } }),

        new("Respiro|Breathing", "Classici|Classic", "Viola e azzurro che respirano alternandosi|Violet and cyan breathing in turn",
            () => new Layer[] { new BreathingLayer { Name = "Respiro|Breathing", Color1 = Violet, Color2 = C(0, 200, 255), TwoColors = true, Period = 4 } }),

        new("Luce stellare|Starlight", "Classici|Classic", "Stelle bianche e viola su fondo spento|White and violet stars on a dark keyboard",
            () => new Layer[] { new StarlightLayer { Name = "Stelle|Stars", Color1 = White, Color2 = Violet, TwoColors = true, Density = 10, DurationMs = 1400 } }),

        new("Reattivo|Reactive", "Classici|Classic", "Tastiera spenta, si accende solo il tasto che premi|Keyboard off: only the keys you press light up",
            () => new Layer[] { new ReactiveLayer { Name = "Reattivo|Reactive", Color = White, FadeColor = Violet, DurationMs = 800 } }),

        new("Increspatura|Ripple", "Classici|Classic", "Un anello di luce parte da ogni tasto premuto|A ring of light spreads from every key you press",
            () => new Layer[]
            {
                new StaticLayer { Name = "Fondo|Background", Color = C(10, 6, 30) },
                new RippleLayer { Name = "Increspatura|Ripple", Color = C(0, 200, 255), Speed = 22, Width = 2, DurationMs = 900, Blend = BlendMode.Add },
            }),

        new("Fuoco|Fire", "Classici|Classic", "Fiamme dal basso che crescono mentre scrivi|Flames rising from the bottom, growing as you type",
            () => new Layer[]
            {
                new FireLayer { Name = "Fuoco|Fire", Intensity = 5, ReactsToTyping = true },
                new ReactiveLayer { Name = "Scintille|Sparks", Color = C(255, 220, 120), UseFadeColor = true, FadeColor = C(255, 60, 0), DurationMs = 500, Blend = BlendMode.Add },
            }),

        // ---------------------------------------------------------------- atmospheres
        new("Aurora", "Atmosfere|Ambient", "Onde lente verde e viola come un'aurora boreale|Slow green and violet waves, like the northern lights",
            () => new Layer[]
            {
                new WaveLayer { Name = "Aurora", Rainbow = false, Color1 = C(0, 255, 140), Color2 = C(110, 40, 255), Direction = WaveDirection.LeftToRight, Speed = 2, Size = 22 },
                new StarlightLayer { Name = "Bagliori|Glimmers", Color1 = White, TwoColors = false, Density = 4, DurationMs = 2000, Opacity = 70, Blend = BlendMode.Add },
            }),

        new("Oceano|Ocean", "Atmosfere|Ambient", "Onde blu dall'alto, schizzi bianchi quando scrivi|Blue waves from the top, white splashes as you type",
            () => new Layer[]
            {
                new WaveLayer { Name = "Mare|Sea", Rainbow = false, Color1 = C(0, 30, 120), Color2 = C(0, 190, 220), Direction = WaveDirection.TopToBottom, Speed = 3, Size = 10 },
                new RippleLayer { Name = "Schizzi|Splashes", Color = White, Speed = 18, Width = 1, DurationMs = 700, Opacity = 80, Blend = BlendMode.Add },
            }),

        new("Cyberpunk", "Atmosfere|Ambient", "Rosa e ciano al neon con increspature gialle|Neon pink and cyan with yellow ripples",
            () => new Layer[]
            {
                new WaveLayer { Name = "Neon", Rainbow = false, Color1 = C(255, 0, 140), Color2 = C(0, 230, 255), Direction = WaveDirection.OutFromCenter, Speed = 3, Size = 14 },
                new RippleLayer { Name = "Impulso|Pulse", Color = C(255, 230, 0), Speed = 30, Width = 2, DurationMs = 800, Blend = BlendMode.Add },
            }),

        new("Tramonto|Sunset", "Atmosfere|Ambient", "Dall'arancione in basso al viola in alto|Orange at the bottom fading to violet at the top",
            () => new Layer[]
            {
                new WaveLayer { Name = "Cielo|Sky", Rainbow = false, Color1 = C(255, 90, 0), Color2 = C(120, 0, 200), Direction = WaveDirection.BottomToTop, Speed = 1, Size = 30 },
                new ReactiveLayer { Name = "Tasti|Keys", Color = C(255, 230, 180), UseFadeColor = false, DurationMs = 600, Opacity = 90 },
            }),

        new("Galassia|Galaxy", "Atmosfere|Ambient", "Fondo blu notte pieno di stelle colorate|Midnight blue full of coloured stars",
            () => new Layer[]
            {
                new StaticLayer { Name = "Notte|Night", Color = C(8, 4, 40) },
                new StarlightLayer { Name = "Stelle|Stars", RandomColors = true, Density = 18, DurationMs = 1600, Blend = BlendMode.Add },
                new RippleLayer { Name = "Comete|Comets", Color = White, Speed = 40, Width = 1, DurationMs = 500, Opacity = 60, Blend = BlendMode.Add },
            }),

        new("Pioggia di colori|Colour rain", "Atmosfere|Ambient", "Gocce di colore casuali, ogni tasto premuto un colore diverso|Random drops of colour, every key press a different colour",
            () => new Layer[]
            {
                new StarlightLayer { Name = "Gocce|Drops", RandomColors = true, Density = 30, DurationMs = 900 },
                new ReactiveLayer { Name = "Tasti|Keys", RandomColor = true, DurationMs = 900 },
            }),

        new("Battito|Heartbeat", "Atmosfere|Ambient", "Rosso che pulsa veloce come un cuore|Red pulsing like a heartbeat",
            () => new Layer[]
            {
                new StaticLayer { Name = "Fondo|Background", Color = C(40, 0, 0) },
                new BreathingLayer { Name = "Battito|Heartbeat", Color1 = C(255, 0, 30), Period = 1.2, Blend = BlendMode.Add },
                new ReactiveLayer { Name = "Tasti|Keys", Color = White, UseFadeColor = true, FadeColor = C(255, 0, 30), DurationMs = 500 },
            }),

        // ---------------------------------------------------------------- work
        new("Macchina da scrivere|Typewriter", "Lavoro|Work", "Luce calda tenue, il tasto premuto resta acceso e si spegne piano|Soft warm light: pressed keys stay lit and fade slowly",
            () => new Layer[]
            {
                new StaticLayer { Name = "Luce calda|Warm light", Color = C(255, 170, 90), Opacity = 35 },
                new ReactiveLayer { Name = "Tasti|Keys", Color = C(255, 240, 220), UseFadeColor = true, FadeColor = C(255, 140, 40), HoldWhilePressed = true, DurationMs = 1500 },
            }),

        new("Concentrazione|Focus", "Lavoro|Work", "Bianco morbido, lettere più luminose, tasti di servizio attenuati|Soft white with brighter letters",
            () => new Layer[]
            {
                new StaticLayer { Name = "Base", Color = C(200, 210, 255), Opacity = 40 },
                new StaticLayer { Name = "Lettere|Letters", Color = White, AllKeys = false, Keys = KeyLayout.Keys.Where(k => k.Code.StartsWith("Key", StringComparison.Ordinal)).Select(k => k.Index).ToHashSet(), Opacity = 80 },
                new ReactiveLayer { Name = "Tasti|Keys", Color = Violet, UseFadeColor = false, DurationMs = 350 },
            }),

        new("Notte|Night", "Lavoro|Work", "Quasi spenta: solo i tasti premuti si accendono, in rosso tenue|Almost dark: only the keys you press light up, in dim red",
            () => new Layer[] { new ReactiveLayer { Name = "Tasti|Keys", Color = C(255, 40, 0), UseFadeColor = false, DurationMs = 600, Opacity = 50 } }),

        // ---------------------------------------------------------------- gaming
        new("Gaming FPS", "Gioco|Gaming", "WASD in rosso, tasti d'azione in viola, reattivo bianco|WASD in red, action keys in violet, white reactive",
            () => new Layer[]
            {
                new StaticLayer { Name = "Fondo|Background", Color = C(15, 8, 45) },
                Paint("Tasti di gioco|Game keys",
                    (C(255, 20, 50), Wasd),
                    (Violet, new[] { "ShiftLeft", "ControlLeft", "Space", "KeyR", "KeyE", "KeyQ", "KeyF", "KeyG", "KeyC" }),
                    (C(0, 200, 255), new[] { "Digit1", "Digit2", "Digit3", "Digit4", "Digit5" })),
                new ReactiveLayer { Name = "Reattivo|Reactive", Color = White, UseFadeColor = false, DurationMs = 250 },
            }),

        new("Gaming MOBA", "Gioco|Gaming", "QWER e numeri in evidenza, increspature dai tasti|QWER and numbers highlighted, ripples from the keys",
            () => new Layer[]
            {
                new WaveLayer { Name = "Fondo|Background", Rainbow = false, Color1 = C(10, 0, 40), Color2 = C(40, 0, 80), Speed = 2, Size = 20 },
                Paint("Abilità|Abilities",
                    (C(255, 200, 0), new[] { "KeyQ", "KeyW", "KeyE", "KeyR" }),
                    (C(0, 220, 120), new[] { "KeyD", "KeyF" }),
                    (C(0, 160, 255), Digits.Take(6).ToArray())),
                new RippleLayer { Name = "Increspatura|Ripple", Color = C(255, 200, 0), Speed = 25, Width = 1, DurationMs = 600, Blend = BlendMode.Add },
            }),

        new("Gaming arcobaleno|Rainbow gaming", "Gioco|Gaming", "Arcobaleno con WASD e frecce bianchi sempre visibili|Rainbow with WASD and arrows always in white",
            () => new Layer[]
            {
                new WaveLayer { Name = "Arcobaleno|Rainbow", Rainbow = true, Speed = 5, Size = 12, Opacity = 70 },
                Paint("Movimento|Movement", (White, Wasd), (White, Arrows)),
                new RippleLayer { Name = "Increspatura|Ripple", RandomColor = true, Speed = 30, Width = 2, DurationMs = 700, Blend = BlendMode.Add },
            }),

        new("Zone colorate|Colour zones", "Gioco|Gaming", "Ogni gruppo di tasti con un colore: F, numeri, lettere, modificatori|Each group of keys in its own colour: F keys, numbers, letters, modifiers",
            () => new Layer[]
            {
                new StaticLayer { Name = "Lettere|Letters", Color = C(0, 180, 255) },
                Paint("Zone|Zones",
                    (C(255, 60, 120), FRow),
                    (C(255, 170, 0), Digits),
                    (Violet, Mods),
                    (C(0, 255, 120), Arrows),
                    (C(255, 255, 255), new[] { "Insert", "Delete", "PageUp", "PageDown", "Backquote", "Minus", "Equal" })),
                new ReactiveLayer { Name = "Reattivo|Reactive", Color = White, UseFadeColor = false, DurationMs = 300 },
            }),
    };

    /// <summary>Creates fresh layers for a preset (each call returns new objects).</summary>
    public static List<Layer> Create(Preset p)
    {
        var layers = p.Build().ToList();
        foreach (var l in layers) l.Name = UI.Loc.Pick(l.Name);
        return layers;
    }
}
