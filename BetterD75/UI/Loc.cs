using System;
using System.Globalization;
using System.Windows.Markup;

namespace BetterD75.UI;

/// <summary>
/// Two-language UI (Italian / English). Texts are written side by side where they are used:
/// in code <c>Loc.T("italiano", "English")</c>, in XAML <c>{ui:T It='…', En='…'}</c>.
/// Changing language rebuilds the main window.
/// </summary>
public static class Loc
{
    public static bool English { get; private set; }

    /// <summary>"it", "en" or "" (follow Windows).</summary>
    public static void Set(string? language)
    {
        English = language switch
        {
            "en" => true,
            "it" => false,
            _ => !CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("it", StringComparison.OrdinalIgnoreCase),
        };
    }

    public static string T(string it, string en) => English ? en : it;

    /// <summary>Picks a side of "italiano|English".</summary>
    public static string Pick(string pair)
    {
        int bar = pair.IndexOf('|');
        if (bar < 0) return pair;
        return English ? pair[(bar + 1)..] : pair[..bar];
    }
}

/// <summary>XAML: <c>Text="{ui:T It='Profilo', En='Profile'}"</c></summary>
[MarkupExtensionReturnType(typeof(string))]
public sealed class T : MarkupExtension
{
    public string It { get; set; } = "";
    public string En { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => Loc.T(It, En);
}
