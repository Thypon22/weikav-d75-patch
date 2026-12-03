using System;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace BetterD75.Lighting;

/// <summary>Linear float colour used while compositing (0..1 per channel).</summary>
public struct Rgbf
{
    public float R, G, B;
    public Rgbf(float r, float g, float b) { R = r; G = g; B = b; }
    public static Rgbf From(Color c) => new(c.R / 255f, c.G / 255f, c.B / 255f);
    public static Rgbf Lerp(Rgbf a, Rgbf b, float t) => new(a.R + (b.R - a.R) * t, a.G + (b.G - a.G) * t, a.B + (b.B - a.B) * t);
    public Rgbf Scale(float k) => new(R * k, G * k, B * k);
}

public static class ColorUtil
{
    public static Rgbf Hsv(double h, double s, double v)
    {
        h = ((h % 1) + 1) % 1 * 6;
        int i = (int)Math.Floor(h);
        double f = h - i, p = v * (1 - s), q = v * (1 - s * f), t = v * (1 - s * (1 - f));
        (double r, double g, double b) = i switch
        {
            0 => (v, t, p), 1 => (q, v, p), 2 => (p, v, t), 3 => (p, q, v), 4 => (t, p, v), _ => (v, p, q),
        };
        return new Rgbf((float)r, (float)g, (float)b);
    }

    public static (double h, double s, double v) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = 0;
        if (d > 0)
        {
            if (max == r) h = ((g - b) / d) % 6;
            else if (max == g) h = (b - r) / d + 2;
            else h = (r - g) / d + 4;
            h /= 6; if (h < 0) h += 1;
        }
        return (h, max == 0 ? 0 : d / max, max);
    }

    public static Color ToColor(Rgbf c) => Color.FromRgb(ToByte(c.R), ToByte(c.G), ToByte(c.B));
    public static byte ToByte(float v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);

    public static string ToHex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    public static bool TryParseHex(string? s, out Color c)
    {
        c = Colors.Black;
        if (string.IsNullOrWhiteSpace(s)) return false;
        s = s.Trim().TrimStart('#');
        if (s.Length == 3) s = string.Concat(s[0], s[0], s[1], s[1], s[2], s[2]);
        if (s.Length != 6 || !int.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int v)) return false;
        c = Color.FromRgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
        return true;
    }

    public static Rgbf RandomVivid(Random rnd) => Hsv(rnd.NextDouble(), 1, 1);
}

public sealed class ColorJsonConverter : JsonConverter<Color>
{
    public override Color Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ColorUtil.TryParseHex(reader.GetString(), out var c) ? c : Colors.Black;

    public override void Write(Utf8JsonWriter writer, Color value, JsonSerializerOptions options) =>
        writer.WriteStringValue(ColorUtil.ToHex(value));
}
