using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text.Json.Serialization;
using BetterD75.Device;
using BetterD75.Lighting;
using BetterD75.UI;

namespace BetterD75.Keys;

public enum KeyActionKind { Default, Disabled, Key, Shortcut, Macro }

[Flags]
public enum Mods { None = 0, Ctrl = 1, Shift = 2, Alt = 4, Win = 8 }

/// <summary>What one physical key does in one layer.</summary>
public sealed class KeyAction
{
    public KeyActionKind Kind { get; set; }
    /// <summary>Output code (HID usage, or one of the vendor's special codes for media / mouse / Fn).</summary>
    public int Code { get; set; }
    public Mods Mods { get; set; }
    public string? MacroId { get; set; }

    public static KeyAction Plain(int code) => new() { Kind = KeyActionKind.Key, Code = code };
    public KeyAction Clone() => (KeyAction)MemberwiseClone();
}

public sealed class MacroStep
{
    public int Code { get; set; }
    public bool Down { get; set; }
    /// <summary>Wait after this step, in ms.</summary>
    public int DelayMs { get; set; } = 30;
}

public sealed class Macro : Observable
{
    private string _name = "";
    private int _repeat = 1;
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Name { get => _name; set => Set(ref _name, value); }
    /// <summary>How many times the macro plays for one key press (1..999).</summary>
    public int Repeat { get => _repeat; set => Set(ref _repeat, Math.Clamp(value, 1, 999)); }
    public ObservableCollection<MacroStep> Steps { get; set; } = new();
    private bool _fixedDelay;
    /// <summary>Play every step 20 ms apart instead of with the recorded pauses.</summary>
    public bool FixedDelay { get => _fixedDelay; set => Set(ref _fixedDelay, value); }

    public override string ToString() => Name;
}

/// <summary>Key assignments stored in the keyboard: a normal layer and a "while Fn is held" layer, plus macros.</summary>
public sealed class KeyMapConfig
{
    public Dictionary<int, KeyAction> Normal { get; set; } = new();
    public Dictionary<int, KeyAction> Fn { get; set; } = new();
    public ObservableCollection<Macro> Macros { get; set; } = new();
    /// <summary>True once Better D75 has written this map to the keyboard at least once.</summary>
    public bool Written { get; set; }

    public Dictionary<int, KeyAction> Layer(bool fn) => fn ? Fn : Normal;

    public KeyAction Get(bool fn, int index) =>
        Layer(fn).TryGetValue(index, out var a) ? a : new KeyAction { Kind = KeyActionKind.Default };

    public void Set(bool fn, int index, KeyAction a)
    {
        if (a.Kind == KeyActionKind.Default) Layer(fn).Remove(index);
        else Layer(fn)[index] = a;
    }

    /// <summary>The map new users start from: the Right Ctrl key sends Right Alt, as set up with the vendor-app patch.</summary>
    public static KeyMapConfig CreateDefault()
    {
        var m = new KeyMapConfig();
        m.Normal[96] = KeyAction.Plain(KeyCodes.RAlt);
        return m;
    }
}

/// <summary>Codes understood by the D75 firmware (taken from the vendor software).</summary>
public static class KeyCodes
{
    public const int Fn = 254, RAlt = 230, Disabled = 0;

    /// <summary>Default output of every matrix index (layer without Fn).</summary>
    public static readonly int[] Default =
    {
        41, 0, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 73, 0, 0,
        53, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 45, 46, 42, 76, 0, 0,
        43, 20, 26, 8, 21, 23, 28, 24, 12, 18, 19, 47, 48, 49, 75, 0, 0,
        57, 4, 22, 7, 9, 10, 11, 13, 14, 15, 51, 52, 49, 40, 78, 0, 0,
        225, 0, 29, 27, 6, 25, 5, 17, 16, 54, 55, 56, 229, 82, 0, 0, 0,
        224, 227, 226, 44, 230, 44, 44, 0, 44, 230, 254, 228, 80, 81, 79, 0, 0,
    };

    public sealed record Entry(int Code, string Group, string Label)
    {
        public override string ToString() => Label;
    }

    private static string G(string pair) => Loc.Pick(pair);

    /// <summary>Everything a key can be set to, grouped for the pickers.</summary>
    public static IReadOnlyList<Entry> All => Build();

    private static List<Entry> Build()
    {
        var l = new List<Entry>();
        string letters = G("Lettere|Letters"), digits = G("Numeri|Numbers"), fkeys = G("Tasti F|F keys"),
            mods = G("Modificatori|Modifiers"), nav = G("Navigazione e modifica|Navigation and editing"),
            sym = G("Simboli|Symbols"), num = G("Tastierino numerico|Numpad"), media = G("Multimedia|Media"),
            mouse = G("Mouse|Mouse"), sys = G("Browser e sistema|Browser and system"), special = G("Speciali|Special");

        for (int i = 0; i < 26; i++) l.Add(new(4 + i, letters, ((char)('A' + i)).ToString()));
        for (int i = 1; i <= 9; i++) l.Add(new(29 + i, digits, i.ToString()));
        l.Add(new(39, digits, "0"));
        for (int i = 1; i <= 12; i++) l.Add(new(57 + i, fkeys, "F" + i));
        for (int i = 13; i <= 24; i++) l.Add(new(104 + i - 13, fkeys, "F" + i));

        l.Add(new(224, mods, G("Ctrl sinistro|Left Ctrl"))); l.Add(new(225, mods, G("Shift sinistro|Left Shift")));
        l.Add(new(226, mods, G("Alt sinistro|Left Alt"))); l.Add(new(227, mods, G("Win sinistro|Left Win")));
        l.Add(new(228, mods, G("Ctrl destro|Right Ctrl"))); l.Add(new(229, mods, G("Shift destro|Right Shift")));
        l.Add(new(230, mods, G("Alt destro (AltGr)|Right Alt (AltGr)"))); l.Add(new(231, mods, G("Win destro|Right Win")));

        l.Add(new(41, nav, "Esc")); l.Add(new(40, nav, "Enter")); l.Add(new(43, nav, "Tab")); l.Add(new(44, nav, G("Spazio|Space")));
        l.Add(new(42, nav, "Backspace")); l.Add(new(76, nav, G("Canc (Delete)|Delete"))); l.Add(new(73, nav, G("Ins (Insert)|Insert")));
        l.Add(new(74, nav, "Home")); l.Add(new(77, nav, G("Fine (End)|End"))); l.Add(new(75, nav, "Page Up")); l.Add(new(78, nav, "Page Down"));
        l.Add(new(82, nav, G("Freccia su|Up arrow"))); l.Add(new(81, nav, G("Freccia giù|Down arrow")));
        l.Add(new(80, nav, G("Freccia sinistra|Left arrow"))); l.Add(new(79, nav, G("Freccia destra|Right arrow")));
        l.Add(new(57, nav, "Caps Lock")); l.Add(new(70, nav, G("Stamp (Print Screen)|Print Screen")));
        l.Add(new(71, nav, "Scroll Lock")); l.Add(new(72, nav, "Pause / Break")); l.Add(new(101, nav, G("Menu contestuale|Context menu")));

        l.Add(new(53, sym, "` ~")); l.Add(new(45, sym, "- _")); l.Add(new(46, sym, "= +")); l.Add(new(47, sym, "[ {")); l.Add(new(48, sym, "] }"));
        l.Add(new(49, sym, "\\ |")); l.Add(new(51, sym, "; :")); l.Add(new(52, sym, "' \"")); l.Add(new(54, sym, ", <"));
        l.Add(new(55, sym, ". >")); l.Add(new(56, sym, "/ ?")); l.Add(new(100, sym, G("Tasto ISO < >|ISO < > key")));

        for (int i = 1; i <= 9; i++) l.Add(new(88 + i, num, "Num " + i));
        l.Add(new(98, num, "Num 0")); l.Add(new(99, num, "Num .")); l.Add(new(88, num, "Num Enter"));
        l.Add(new(84, num, "Num /")); l.Add(new(85, num, "Num *")); l.Add(new(86, num, "Num -")); l.Add(new(87, num, "Num +"));
        l.Add(new(83, num, "Num Lock"));

        l.Add(new(161, media, G("Play / Pausa|Play / Pause"))); l.Add(new(167, media, G("Traccia successiva|Next track")));
        l.Add(new(166, media, G("Traccia precedente|Previous track"))); l.Add(new(165, media, G("Stop|Stop")));
        l.Add(new(163, media, G("Volume su|Volume up"))); l.Add(new(164, media, G("Volume giù|Volume down")));
        l.Add(new(162, media, G("Muto|Mute"))); l.Add(new(160, media, G("Lettore multimediale|Media player")));

        l.Add(new(180, mouse, G("Clic sinistro|Left click"))); l.Add(new(181, mouse, G("Clic destro|Right click")));
        l.Add(new(182, mouse, G("Clic rotellina|Middle click"))); l.Add(new(183, mouse, G("Indietro (mouse)|Back (mouse)")));
        l.Add(new(184, mouse, G("Avanti (mouse)|Forward (mouse)")));

        l.Add(new(168, sys, G("Pagina iniziale browser|Browser home"))); l.Add(new(171, sys, G("Pagina precedente|Browser back")));
        l.Add(new(172, sys, G("Pagina successiva|Browser forward"))); l.Add(new(169, sys, G("Aggiorna pagina|Refresh page")));
        l.Add(new(173, sys, G("Preferiti|Favourites"))); l.Add(new(177, sys, G("Posta|Email"))); l.Add(new(175, sys, G("Esplora file (Questo PC)|File Explorer (This PC)")));
        l.Add(new(214, sys, G("Copia|Copy"))); l.Add(new(215, sys, G("Incolla|Paste")));

        l.Add(new(Fn, special, G("Fn (tasto funzione della tastiera)|Fn (the keyboard's function key)")));
        return l;
    }

    private static Dictionary<int, string>? _names;
    private static bool _namesEnglish;

    public static string Name(int code)
    {
        if (_names == null || _namesEnglish != Loc.English)
        {
            _names = new();
            foreach (var e in All) _names.TryAdd(e.Code, e.Label);
            _namesEnglish = Loc.English;
        }
        return _names.TryGetValue(code, out var n) ? n : "#" + code;
    }

    /// <summary>Short label for the on-screen key cap.</summary>
    public static string ShortName(int code) => code switch
    {
        >= 4 and <= 29 => ((char)('A' + code - 4)).ToString(),
        >= 30 and <= 38 => (code - 29).ToString(),
        39 => "0",
        >= 58 and <= 69 => "F" + (code - 57),
        >= 104 and <= 115 => "F" + (code - 91),
        224 or 228 => "Ctrl", 225 or 229 => "Shift", 226 => "Alt", 230 => "AltGr", 227 or 231 => "Win",
        41 => "Esc", 40 => "Enter", 43 => "Tab", 44 => "Space", 42 => "Bksp", 76 => "Del", 73 => "Ins",
        74 => "Home", 77 => "End", 75 => "PgUp", 78 => "PgDn", 82 => "↑", 81 => "↓", 80 => "←", 79 => "→",
        57 => "Caps", 70 => "PrtSc", 101 => "Menu",
        53 => "`", 45 => "-", 46 => "=", 47 => "[", 48 => "]", 49 => "\\", 51 => ";", 52 => "'", 54 => ",", 55 => ".", 56 => "/",
        161 => "⏯", 167 => "⏭", 166 => "⏮", 165 => "⏹", 163 => "🔊", 164 => "🔉", 162 => "🔇",
        180 => "LMB", 181 => "RMB", 182 => "MMB",
        Fn => "Fn", 0 => "✕",
        _ => Name(code),
    };

    public static string ModsText(Mods m)
    {
        var parts = new List<string>();
        if (m.HasFlag(Mods.Ctrl)) parts.Add("Ctrl");
        if (m.HasFlag(Mods.Shift)) parts.Add("Shift");
        if (m.HasFlag(Mods.Alt)) parts.Add("Alt");
        if (m.HasFlag(Mods.Win)) parts.Add("Win");
        return string.Join("+", parts);
    }

    /// <summary>HID usage produced by a Set-1 scan code (as seen by Raw Input). Used for macros and to follow remapped keys.</summary>
    public static int HidFromScanCode(int make, bool e0)
    {
        if (e0)
            return make switch
            {
                0x1D => 228, 0x38 => 230, 0x5B => 227, 0x5C => 231, 0x5D => 101,
                0x52 => 73, 0x53 => 76, 0x47 => 74, 0x4F => 77, 0x49 => 75, 0x51 => 78,
                0x48 => 82, 0x50 => 81, 0x4B => 80, 0x4D => 79, 0x1C => 88, 0x35 => 84, 0x37 => 70,
                _ => -1,
            };
        return make switch
        {
            0x01 => 41, 0x0C => 45, 0x0D => 46, 0x0E => 42, 0x0F => 43, 0x1A => 47, 0x1B => 48, 0x1C => 40, 0x1D => 224,
            0x27 => 51, 0x28 => 52, 0x29 => 53, 0x2A => 225, 0x2B => 49, 0x33 => 54, 0x34 => 55, 0x35 => 56, 0x36 => 229,
            0x37 => 85, 0x38 => 226, 0x39 => 44, 0x3A => 57, 0x45 => 83, 0x46 => 71, 0x56 => 100, 0x57 => 68, 0x58 => 69,
            0x47 => 95, 0x48 => 96, 0x49 => 97, 0x4A => 86, 0x4B => 92, 0x4C => 93, 0x4D => 94, 0x4E => 87,
            0x4F => 89, 0x50 => 90, 0x51 => 91, 0x52 => 98, 0x53 => 99,
            >= 0x02 and <= 0x0A => 30 + make - 0x02, 0x0B => 39,
            0x10 => 20, 0x11 => 26, 0x12 => 8, 0x13 => 21, 0x14 => 23, 0x15 => 28, 0x16 => 24, 0x17 => 12, 0x18 => 18, 0x19 => 19,
            0x1E => 4, 0x1F => 22, 0x20 => 7, 0x21 => 9, 0x22 => 10, 0x23 => 11, 0x24 => 13, 0x25 => 14, 0x26 => 15,
            0x2C => 29, 0x2D => 27, 0x2E => 6, 0x2F => 25, 0x30 => 5, 0x31 => 17, 0x32 => 16,
            >= 0x3B and <= 0x44 => 58 + make - 0x3B,
            >= 0x64 and <= 0x6E => 104 + make - 0x64, 0x76 => 115,
            _ => -1,
        };
    }
}

/// <summary>Turns a <see cref="KeyMapConfig"/> into the reports the D75 firmware expects.</summary>
public static class KeyMapEncoder
{
    public const int MaxMacros = 10;
    public const int MaxMacroSteps = 84;   // (256 - 2) / 3

    /// <summary>Report 07 03: three tables (normal, Fn, Fn2) of 2 bytes per matrix index.</summary>
    public static byte[] EncodeMatrix(KeyMapConfig map, out List<Macro> usedMacros)
    {
        var macros = new List<Macro>();
        var b = new byte[620];
        b[0] = 0x07; b[1] = 0x03; b[2] = 0x01;
        int n = D75Device.MatrixLength;
        for (int table = 0; table < 3; table++)
        {
            for (int i = 0; i < n; i++)
            {
                int o = 8 + 2 * (table * n + i);
                KeyAction? a = table switch
                {
                    0 => map.Normal.GetValueOrDefault(i),
                    1 => map.Fn.GetValueOrDefault(i),
                    _ => null,
                };
                (b[o], b[o + 1]) = Encode(a, i, map, macros);
            }
        }
        usedMacros = macros;
        return b;
    }

    private static (byte, byte) Encode(KeyAction? a, int index, KeyMapConfig map, List<Macro> macros)
    {
        switch (a?.Kind)
        {
            case KeyActionKind.Disabled:
                return (0x80, 0);
            case KeyActionKind.Key:
                return (0x80, (byte)a.Code);
            case KeyActionKind.Shortcut:
                return ((byte)(0x80 | ((int)a.Mods & 0x0F)), (byte)a.Code);
            case KeyActionKind.Macro:
                var m = map.Macros.FirstOrDefault(x => x.Id == a.MacroId);
                if (m == null || m.Steps.Count == 0) break;
                int slot = macros.IndexOf(m);
                if (slot < 0)
                {
                    if (macros.Count >= MaxMacros) break;
                    macros.Add(m);
                    slot = macros.Count - 1;
                }
                return (0x80, (byte)(0xF0 + slot));
        }
        // default: flag 0 lets the firmware use its own assignment
        return (0, (byte)KeyCodes.Default[index]);
    }

    /// <summary>Report 07 05: one macro in a slot.</summary>
    public static byte[] EncodeMacro(Macro m, int slot)
    {
        var b = new byte[620];
        b[0] = 0x07; b[1] = 0x05; b[2] = 0x01; b[3] = (byte)slot;
        int rep = Math.Clamp(m.Repeat, 1, 65534);
        b[8] = (byte)(rep >> 8); b[9] = (byte)rep;
        int count = Math.Min(m.Steps.Count, MaxMacroSteps);
        for (int i = 0; i < count; i++)
        {
            var s = m.Steps[i];
            int delay = m.FixedDelay ? 20 : Math.Clamp(s.DelayMs, 20, 0x7FFF);
            int o = 10 + 3 * i;
            b[o] = (byte)((delay >> 8) | (s.Down ? 0x80 : 0));
            b[o + 1] = (byte)delay;
            b[o + 2] = (byte)s.Code;
        }
        return b;
    }
}
