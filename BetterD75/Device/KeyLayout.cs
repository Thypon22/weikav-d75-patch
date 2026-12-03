using System;
using System.Collections.Generic;
using System.Linq;

namespace BetterD75.Device;

/// <summary>A physical key: position in key units (1u = one standard key) and its LED matrix index.</summary>
public sealed record Key(string Code, string Label, int Index, double X, double Y, double W = 1, double H = 1, int[]? ExtraLeds = null)
{
    public double CenterX => X + W / 2;
    public double CenterY => Y + H / 2;
}

/// <summary>Weikav D75 layout (75%, Space → Fn → Right Ctrl). Matrix indices follow the vendor table (6 rows × 17).</summary>
public static class KeyLayout
{
    public const double Width = 16.25, Height = 6.5;

    public static readonly IReadOnlyList<Key> Keys = Build();

    /// <summary>Key for each matrix index (null where no LED/key).</summary>
    public static readonly Key?[] ByIndex = BuildIndex();

    private static readonly Dictionary<string, Key> ByCode = Keys.ToDictionary(k => k.Code);

    public static Key? FromCode(string code) => ByCode.TryGetValue(code, out var k) ? k : null;

    private static List<Key> Build()
    {
        var k = new List<Key>();
        void Add(string code, string label, int idx, double x, double y, double w = 1, int[]? extra = null) => k.Add(new Key(code, label, idx, x, y, w, 1, extra));

        // row 0
        Add("Escape", "Esc", 0, 0, 0);
        string[] f = { "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12" };
        double[] fx = { 1.25, 2.25, 3.25, 4.25, 5.5, 6.5, 7.5, 8.5, 9.75, 10.75, 11.75, 12.75 };
        for (int i = 0; i < 12; i++) Add(f[i], f[i], 2 + i, fx[i], 0);
        Add("Insert", "Ins", 14, 15.25, 0);   // same column as Del / PgUp / PgDn

        // row 1
        double y = 1.25;
        Add("Backquote", "`", 17, 0, y);
        string[] digits = { "1", "2", "3", "4", "5", "6", "7", "8", "9", "0" };
        for (int i = 0; i < 10; i++) Add("Digit" + digits[i], digits[i], 18 + i, 1 + i, y);
        Add("Minus", "-", 28, 11, y); Add("Equal", "=", 29, 12, y);
        Add("Backspace", "Backspace", 30, 13, y, 2);
        Add("Delete", "Del", 31, 15.25, y);

        // row 2
        y = 2.25;
        Add("Tab", "Tab", 34, 0, y, 1.5);
        string row2 = "QWERTYUIOP";
        for (int i = 0; i < 10; i++) Add("Key" + row2[i], row2[i].ToString(), 35 + i, 1.5 + i, y);
        Add("BracketLeft", "[", 45, 11.5, y); Add("BracketRight", "]", 46, 12.5, y);
        Add("Backslash", "\\", 47, 13.5, y, 1.5);
        Add("PageUp", "PgUp", 48, 15.25, y);

        // row 3
        y = 3.25;
        Add("CapsLock", "Caps", 51, 0, y, 1.75);
        string row3 = "ASDFGHJKL";
        for (int i = 0; i < 9; i++) Add("Key" + row3[i], row3[i].ToString(), 52 + i, 1.75 + i, y);
        Add("Semicolon", ";", 61, 10.75, y); Add("Quote", "'", 62, 11.75, y);
        Add("Enter", "Enter", 64, 12.75, y, 2.25);
        Add("PageDown", "PgDn", 65, 15.25, y);

        // row 4
        y = 4.25;
        Add("ShiftLeft", "Shift", 68, 0, y, 2.25);
        string row4 = "ZXCVBNM";
        for (int i = 0; i < 7; i++) Add("Key" + row4[i], row4[i].ToString(), 70 + i, 2.25 + i, y);
        Add("Comma", ",", 77, 9.25, y); Add("Period", ".", 78, 10.25, y); Add("Slash", "/", 79, 11.25, y);
        Add("ShiftRight", "Shift", 80, 12.25, y, 1.75);
        Add("ArrowUp", "↑", 81, 14.25, y + 0.25);

        // row 5
        y = 5.25;
        Add("ControlLeft", "Ctrl", 85, 0, y, 1.25);
        Add("MetaLeft", "Win", 86, 1.25, y, 1.25);
        Add("AltLeft", "Alt", 87, 2.5, y, 1.25);
        Add("Space", "", 91, 3.75, y, 6.25, new[] { 88, 89, 93 });
        Add("Fn", "Fn", 95, 10, y, 1.25);
        Add("ControlRight", "Ctrl", 96, 11.25, y, 1.25);
        Add("ArrowLeft", "←", 97, 13.25, y + 0.25);
        Add("ArrowDown", "↓", 98, 14.25, y + 0.25);
        Add("ArrowRight", "→", 99, 15.25, y + 0.25);
        return k;
    }

    private static Key?[] BuildIndex()
    {
        var a = new Key?[D75Device.MatrixLength];
        foreach (var key in Keys) a[key.Index] = key;
        return a;
    }
}
