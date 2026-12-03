using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Data;
using BetterD75.Device;
using BetterD75.Lighting;

namespace BetterD75.UI;

public sealed class NotConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is bool b ? !b : value;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is bool b ? !b : value;
}

/// <summary>Enum ↔ bool for radio buttons: ConverterParameter is the enum member name.</summary>
public sealed class EnumIsConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value?.ToString() == p?.ToString();
    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        value is true && p != null ? Enum.Parse(t, p.ToString()!) : Binding.DoNothing;
}

public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class EnumVisibility : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value?.ToString() == p?.ToString() ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Shows a number with a unit, e.g. "600 ms". ConverterParameter = format.</summary>
public sealed class FormatConverter : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => string.Format(CultureInfo.CurrentCulture, Loc.Pick(p?.ToString() ?? "{0}"), value);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>Value + label for combo boxes; ToString gives the label so the closed box shows it.</summary>
public sealed record Opt<T>(T Key, string Value)
{
    public override string ToString() => Value;
}

public static class Options
{
    public static Opt<WaveDirection>[] WaveDirections => new Opt<WaveDirection>[]
    {
        new(WaveDirection.LeftToRight, Loc.T("Da sinistra a destra", "Left to right")),
        new(WaveDirection.RightToLeft, Loc.T("Da destra a sinistra", "Right to left")),
        new(WaveDirection.TopToBottom, Loc.T("Dall'alto in basso", "Top to bottom")),
        new(WaveDirection.BottomToTop, Loc.T("Dal basso in alto", "Bottom to top")),
        new(WaveDirection.OutFromCenter, Loc.T("Dal centro verso l'esterno", "Out from the centre")),
        new(WaveDirection.InToCenter, Loc.T("Dall'esterno verso il centro", "In towards the centre")),
    };

    public static Opt<BlendMode>[] BlendModes => new Opt<BlendMode>[]
    {
        new(BlendMode.Normal, Loc.T("Copre i livelli sotto", "Cover the layers below")),
        new(BlendMode.Add, Loc.T("Aggiunge luce ai livelli sotto", "Add light on top of the layers below")),
    };

    public static Opt<int>[] HardwareEffects =>
        Device.HardwareEffects.Names.Select((n, i) => new Opt<int>(i, Loc.Pick(n))).ToArray();

    public static Opt<int>[] HardwareColors =>
        Device.HardwareEffects.Colors.Select((n, i) => new Opt<int>(i, Loc.Pick(n))).ToArray();
}
