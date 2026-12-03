using System;
using System.IO;
using System.Linq;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace BetterD75.Device;

/// <summary>
/// Weikav D75 (USB 0603:0351) lighting protocol, as used by the vendor software:
///  - FF02/0001 feature report 7, 620 bytes: hardware effects and static per-key colours (stored in the keyboard)
///  - FF03/0001 feature report 8, 8 bytes:   short commands (08 06 = "a streamed frame follows")
///  - FF55/0202 output report 6, 64 bytes:   streamed frame, 5 pages of 62 bytes (3 bytes RGB per matrix index)
/// </summary>
public sealed class D75Device : IDisposable
{
    public const string VidPid = "vid_0603&pid_0351";
    /// <summary>The 2.4 GHz receiver (from the vendor's device list).</summary>
    public const string DongleVidPid = "vid_0603&pid_0352";
    public const int MatrixLength = 102;

    /// <summary>True when the keyboard is reached through the 2.4 GHz receiver instead of the cable.</summary>
    public bool Wireless { get; private init; }
    /// <summary>False when the connection has no streaming channel (frames cannot be sent).</summary>
    public bool CanStream => _streamWriter != null;
    /// <summary>False when the connection cannot set the keyboard's own idle timers (no short-command channel).</summary>
    public bool CanSetIdleTimers => _control != null;
    /// <summary>
    /// False on receivers without the configuration channel: stored lighting, key map and macros cannot be written,
    /// only frames streamed (experimental, without the "frame follows" command that needs FF03).
    /// </summary>
    public bool CanConfigure => _config != null;
    private const int ConfigReportLength = 620;

    private readonly SafeFileHandle? _config;   // FF02 (absent on some 2.4 GHz receivers)
    private readonly SafeFileHandle? _control;  // FF03 (absent on the 2.4 GHz receiver)
    private readonly SafeFileHandle? _stream;   // FF55 (absent on some 2.4 GHz receivers)
    private readonly FileStream? _streamWriter;
    private readonly int _configLength;
    private readonly byte[] _page = new byte[64];
    private readonly byte[] _short = new byte[8];
    private readonly object _io = new();

    private D75Device(SafeFileHandle? config, int configLength, SafeFileHandle? control, SafeFileHandle? stream)
    {
        _config = config; _control = control; _stream = stream;
        _configLength = configLength > 0 ? configLength : ConfigReportLength;
        if (_stream != null) _streamWriter = new FileStream(_stream, FileAccess.Write, 64, false);
    }

    /// <summary>
    /// True when a 2.4 GHz receiver is plugged in but has neither the configuration channel (FF02) nor the streaming
    /// channel (FF55): it only carries the keys, so Better D75 can do nothing through it.
    /// </summary>
    public static bool IsUnsupportedDonglePresent()
    {
        var all = HidNative.Enumerate(DongleVidPid);
        return all.Count > 0 && !all.Any(i => i.UsagePage is 0xFF02 or 0xFF55);
    }

    /// <summary>True when the keyboard is plugged in with the cable.</summary>
    public static bool IsWiredPresent() => HidNative.Enumerate(VidPid).Any(i => i.UsagePage == 0xFF02);

    /// <summary>Opens the keyboard (cable first, then the 2.4 GHz receiver), or returns null when it is not connected.</summary>
    public static D75Device? TryOpen() => TryOpen(VidPid, false) ?? TryOpen(DongleVidPid, true);

    /// <summary>
    /// The cable needs all three channels. On the 2.4 GHz receiver, like the vendor app, the configuration channel (FF02)
    /// is enough; receivers that only have the streaming channel (FF55) are opened too, for the experimental streaming.
    /// </summary>
    private static D75Device? TryOpen(string vidPid, bool wireless)
    {
        var all = HidNative.Enumerate(vidPid);
        var cfg = all.FirstOrDefault(i => i.UsagePage == 0xFF02);
        var ctl = all.FirstOrDefault(i => i.UsagePage == 0xFF03);
        var str = all.FirstOrDefault(i => i.UsagePage == 0xFF55 && i.OutputLength == 64);
        if (!wireless && (cfg == null || ctl == null || str == null)) return null;
        if (wireless && cfg == null && str == null) return null;

        SafeFileHandle? Open(HidNative.HidInterface? i)
        {
            if (i == null) return null;
            var h = HidNative.Open(i.Path);
            if (!h.IsInvalid) return h;
            h.Dispose();
            return null;
        }
        var hc = Open(cfg);
        var hs = Open(ctl);
        var ho = Open(str);
        bool ok = wireless ? hc != null || ho != null : hc != null && hs != null && ho != null;
        if (!ok)
        {
            hc?.Dispose(); hs?.Dispose(); ho?.Dispose();
            return null;
        }
        return new D75Device(hc, cfg?.FeatureLength ?? 0, hs, ho) { Wireless = wireless };
    }

    /// <summary>Text describing the keyboard's USB interfaces, for bug reports.</summary>
    public static string Diagnostics()
    {
        var sb = new System.Text.StringBuilder();
        foreach (var (name, vp) in new[] { ("cable", VidPid), ("2.4 GHz receiver", DongleVidPid) })
        {
            var list = HidNative.Enumerate(vp);
            sb.AppendLine($"{name} ({vp}): {list.Count} interfaces");
            foreach (var i in list)
            {
                string p = i.Path;
                int at = p.IndexOf("&mi_", StringComparison.OrdinalIgnoreCase);
                string part = at >= 0 ? p.Substring(at + 1, Math.Max(0, p.IndexOf('#', at) - at - 1)) : "";
                sb.AppendLine($"  {part,-12} page={i.UsagePage:X4} usage={i.Usage:X4} in={i.InputLength} out={i.OutputLength} feature={i.FeatureLength}");
            }
        }
        return sb.ToString();
    }

    /// <summary>Streams one frame. <paramref name="rgb"/> holds 3 bytes per matrix index (306 bytes).</summary>
    public void SendFrame(ReadOnlySpan<byte> rgb)
    {
        if (_streamWriter == null) throw new IOException("D75: no streaming channel on this connection");
        lock (_io)
        {
            // "a frame follows" goes through FF03; receivers without it get the pages alone (experimental)
            if (_control != null)
            {
                Array.Clear(_short);
                _short[0] = 0x08; _short[1] = 0x06;
                if (!HidNative.HidD_SetFeature(_control, _short, _short.Length))
                    throw new IOException("D75: frame header rejected");
            }
            for (int p = 0; p < 5; p++)
            {
                Array.Clear(_page);
                _page[0] = 0x06; _page[1] = (byte)(p + 1);
                int start = 62 * p;
                int len = Math.Max(0, Math.Min(62, rgb.Length - start));
                if (len > 0) rgb.Slice(start, len).CopyTo(_page.AsSpan(2));
                _streamWriter.Write(_page, 0, 64);
            }
            _streamWriter.Flush();
        }
    }

    /// <summary>Activates one of the built-in effects. Leaves streaming mode.</summary>
    public void SetHardwareEffect(int effect, int colorIndex, int brightness, int speed)
    {
        effect = Math.Clamp(effect, 0, HardwareEffects.Customize);
        var b = new byte[ConfigReportLength];
        b[0] = 0x07; b[1] = 0x02; b[2] = 0x01;
        b[9] = (byte)effect;
        b[10] = (byte)Math.Clamp(brightness, 0, 4);
        b[11] = (byte)Math.Clamp(speed, 1, 5);
        if (effect == HardwareEffects.ConstantOn && colorIndex == HardwareEffects.MultiColor) colorIndex = 6;
        b[12 + effect] = (byte)Math.Clamp(colorIndex, 0, HardwareEffects.MultiColor);
        SendConfig(b, "effect");
    }

    /// <summary>Stores a static colour for every key in the keyboard ("Customize" effect).</summary>
    public void SetStaticColors(ReadOnlySpan<byte> rgb, int brightness)
    {
        SetHardwareEffect(HardwareEffects.Customize, 0, brightness, 3);
        Thread.Sleep(50);
        var b = new byte[ConfigReportLength];
        b[0] = 0x07; b[1] = 0x07;
        rgb.Slice(0, Math.Min(rgb.Length, MatrixLength * 3)).CopyTo(b.AsSpan(8));
        SendConfig(b, "static colours");
    }

    /// <summary>
    /// The keyboard's own idle timers (as in the vendor app): light-off and sleep, each an index into
    /// {1,2,5,10,15,20,25,30} and {3,5,10,15,20,25,30,60} minutes.
    /// </summary>
    public void SetIdleTimers(int lightOffIndex, int sleepIndex)
    {
        if (_control == null) return; // not available on this connection
        lock (_io)
        {
            Array.Clear(_short);
            _short[0] = 0x08; _short[1] = 0x0B;
            _short[2] = (byte)(Math.Clamp(lightOffIndex, 0, 7) + 1);
            _short[3] = (byte)(Math.Clamp(sleepIndex, 0, 7) + 1);
            if (!HidNative.HidD_SetFeature(_control, _short, _short.Length))
                throw new IOException("D75: idle timers rejected");
        }
        Thread.Sleep(10);
    }

    /// <summary>Stores key assignments and macros in the keyboard (they work without Better D75 running).</summary>
    public void WriteKeyMap(Keys.KeyMapConfig map)
    {
        var matrix = Keys.KeyMapEncoder.EncodeMatrix(map, out var macros);
        SendConfig(matrix, "key map");
        Thread.Sleep(70);
        for (int slot = 0; slot < macros.Count; slot++)
        {
            SendConfig(Keys.KeyMapEncoder.EncodeMacro(macros[slot], slot), "macro");
            Thread.Sleep(170);
        }
    }

    private void SendConfig(byte[] b, string what)
    {
        if (_config == null)
            throw new IOException(UI.Loc.T("Questo ricevitore 2.4 GHz non permette di salvare nella tastiera: collega il cavo.",
                                           "This 2.4 GHz receiver cannot store settings in the keyboard: connect the cable."));
        // the report must have exactly the length the interface declares (620 on the cable)
        if (b.Length != _configLength) Array.Resize(ref b, _configLength);
        lock (_io)
        {
            if (!HidNative.HidD_SetFeature(_config, b, b.Length))
                throw new IOException("D75: " + what + " rejected");
        }
        Thread.Sleep(30);
    }

    public void Dispose()
    {
        try { _streamWriter?.Dispose(); } catch { }
        _config?.Dispose(); _control?.Dispose(); _stream?.Dispose();
    }
}

/// <summary>The 20 effects stored in the D75 firmware (index = value sent to the keyboard).</summary>
public static class HardwareEffects
{
    public const int ConstantOn = 16;
    public const int Customize = 19;
    public const int MultiColor = 7;

    /// <summary>"italiano|English" pairs.</summary>
    public static readonly string[] Names =
    {
        "Flusso neon|Neon stream", "Onde in uscita|Ripples out", "Dissolvenza ombra|Shadow fade", "Respiro|Breathing",
        "Splendore radiante|Radiant", "Pioggerella continua|Drizzle", "Rotazione|Turning", "Tramonto arcobaleno|Rainbow sunset",
        "Respiro (lento)|Breathing (slow)", "Luce fluttuante|Floating light", "Banda d'onda|Wave band", "Piccola onda|Little ripple",
        "Ruota arcobaleno|Rainbow wheel", "Ruota superba|Superb wheel", "Scansione semplice|Simple scan",
        "Flusso continuo|Continuous flow", "Sempre acceso|Always on", "Scintillio|Glitter", "Onda di ritorno|Ripple back",
    };

    public static readonly string[] Colors =
        { "Rosso|Red", "Verde|Green", "Blu|Blue", "Giallo|Yellow", "Magenta|Magenta", "Ciano|Cyan", "Bianco|White", "Multicolore|Multicolour" };
}
