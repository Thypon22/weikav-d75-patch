using System;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows.Media;

namespace BetterD75.Lighting;

public sealed class Profile : Observable
{
    private string _name = "Profilo";
    public string Name { get => _name; set => Set(ref _name, value); }

    /// <summary>Bottom → top.</summary>
    public ObservableCollection<Layer> Layers { get; set; } = new();

    /// <summary>Programs (process names, without .exe) that activate this profile automatically.</summary>
    public ObservableCollection<string> Apps { get; set; } = new();

    /// <summary>Lock held by the engine while rendering and by the UI while changing <see cref="Layers"/>.</summary>
    [JsonIgnore] public object Sync { get; } = new();

    public override string ToString() => Name;
}

public enum FallbackMode { HardwareEffect, Snapshot, Off }

/// <summary>What the keyboard shows when Better D75 is closed or paused.</summary>
public sealed class FallbackSettings : Observable
{
    private FallbackMode _mode = FallbackMode.Snapshot;
    private int _effect = 16, _colorIndex = 6, _brightness = 4, _speed = 3;

    public FallbackMode Mode { get => _mode; set => Set(ref _mode, value); }
    public int Effect { get => _effect; set => Set(ref _effect, value); }
    public int ColorIndex { get => _colorIndex; set => Set(ref _colorIndex, value); }
    /// <summary>0..4</summary>
    public int Brightness { get => _brightness; set => Set(ref _brightness, value); }
    /// <summary>1..5</summary>
    public int Speed { get => _speed; set => Set(ref _speed, value); }
}

public sealed class AppConfig : Observable
{
    private string _activeProfile = "";
    private int _brightness = 100;
    private int _fps = 30;
    private bool _onlyD75Input = true, _autoSwitch = true, _trayHintShown;

    public const int CurrentVersion = 2;
    public int Version { get; set; } = CurrentVersion;
    public string ActiveProfile { get => _activeProfile; set => Set(ref _activeProfile, value); }
    private string _language = "";
    /// <summary>"it", "en" or "" (same as Windows).</summary>
    public string Language { get => _language; set => Set(ref _language, value ?? ""); }
    /// <summary>Global brightness 0..100.</summary>
    public int Brightness { get => _brightness; set => Set(ref _brightness, Math.Clamp(value, 0, 100)); }
    /// <summary>Frames per second sent to the keyboard (the preview always runs at 60).</summary>
    public int Fps { get => _fps; set => Set(ref _fps, Math.Clamp(value, 10, 60)); }
    /// <summary>React only to keys typed on the D75 (not on other keyboards).</summary>
    public bool OnlyD75Input { get => _onlyD75Input; set => Set(ref _onlyD75Input, value); }
    /// <summary>Switch profile automatically based on the program in the foreground.</summary>
    public bool AutoSwitch { get => _autoSwitch; set => Set(ref _autoSwitch, value); }
    public bool TrayHintShown { get => _trayHintShown; set => Set(ref _trayHintShown, value); }
    private bool _checkUpdates = true;
    private string _skippedUpdate = "";
    /// <summary>Look for a new version on the project's Releases page (at start and every few hours).</summary>
    public bool CheckUpdates { get => _checkUpdates; set => Set(ref _checkUpdates, value); }
    /// <summary>Version the user chose to skip ("Later" on its banner): not announced again.</summary>
    public string SkippedUpdate { get => _skippedUpdate; set => Set(ref _skippedUpdate, value ?? ""); }
    private bool _tourDone;
    /// <summary>The guided tour was shown (finished or skipped) on the first start.</summary>
    public bool TourDone { get => _tourDone; set => Set(ref _tourDone, value); }
    private int _standbyMinutes = 5;
    private bool _standbyCustom;
    /// <summary>Lights fade out after this many minutes without mouse or keyboard input; 0 = never.</summary>
    public int StandbyMinutes { get => _standbyMinutes; set => Set(ref _standbyMinutes, Math.Clamp(value, 0, MaxStandbyMinutes)); }
    /// <summary>UI only: the user picked a custom time rather than one of the presets.</summary>
    public bool StandbyCustom { get => _standbyCustom; set => Set(ref _standbyCustom, value); }
    /// <summary>The keyboard's own light-off timer is set to its maximum (30 min): longer times would never be reached.</summary>
    public const int MaxStandbyMinutes = 30;

    private bool _wirelessStreaming;
    /// <summary>Experimental: stream animated effects through the 2.4 GHz receiver too (the vendor app never does).</summary>
    public bool WirelessStreaming { get => _wirelessStreaming; set => Set(ref _wirelessStreaming, value); }
    /// <summary>Frames per second used over 2.4 GHz when <see cref="WirelessStreaming"/> is on.</summary>
    public const int WirelessFps = 10;

    private bool _typingSafe = true;
    /// <summary>While typing, send fewer updates to the keyboard (it shares the USB channel with the keys).</summary>
    public bool TypingSafe { get => _typingSafe; set => Set(ref _typingSafe, value); }
    public FallbackSettings Fallback { get; set; } = new();
    public ObservableCollection<Profile> Profiles { get; set; } = new();
    /// <summary>Key assignments and macros (stored in the keyboard; this is Better D75's copy).</summary>
    public Keys.KeyMapConfig KeyMap { get; set; } = Keys.KeyMapConfig.CreateDefault();

    // ------------------------------------------------------------------ storage

    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "BetterD75");
    public static string FilePath => Path.Combine(Folder, "config.json");

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        AllowOutOfOrderMetadataProperties = true,
        Converters = { new ColorJsonConverter(), new JsonStringEnumConverter() },
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var cfg = JsonSerializer.Deserialize<AppConfig>(File.ReadAllText(FilePath), Json);
                if (cfg != null && cfg.Profiles.Count > 0)
                {
                    if (cfg.Version < 2) cfg.Fps = Math.Min(cfg.Fps, 30); // v0.1 streamed at 40: too much for the keyboard
                    cfg.Version = CurrentVersion;
                    return cfg;
                }
            }
        }
        catch (Exception ex)
        {
            // keep the broken file for inspection and start over
            try { File.Copy(FilePath, FilePath + ".broken", true); } catch { }
            System.Diagnostics.Debug.WriteLine(ex);
        }
        var d = CreateDefault();
        d.Save();
        return d;
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        string tmp = FilePath + ".tmp";
        string text;
        // snapshot each profile under its lock, since the engine may be rendering
        lock (Profiles) { text = JsonSerializer.Serialize(this, Json); }
        File.WriteAllText(tmp, text);
        File.Move(tmp, FilePath, true);
    }

    public Profile? FindProfile(string name) => Profiles.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    public static AppConfig CreateDefault()
    {
        var violet = Color.FromRgb(124, 58, 237);

        var main = new Profile { Name = UI.Loc.Pick("Predefinito|Default") };
        main.Layers.Add(new WaveLayer { Name = UI.Loc.Pick("Onda arcobaleno|Rainbow wave"), Rainbow = true, Speed = 3, Size = 18, Opacity = 70 });
        main.Layers.Add(new ReactiveLayer { Name = UI.Loc.Pick("Tasti premuti|Pressed keys"), Color = Colors.White, FadeColor = violet, DurationMs = 700 });
        main.Layers.Add(new RippleLayer { Name = UI.Loc.Pick("Increspatura|Ripple"), Color = Color.FromRgb(0, 200, 255), Opacity = 80, Blend = BlendMode.Add });

        var game = new Profile { Name = UI.Loc.Pick("Gioco|Gaming") };
        game.Layers.Add(new StaticLayer { Name = UI.Loc.Pick("Base|Base"), Color = Color.FromRgb(20, 10, 60) });
        var wasd = new PerKeyLayer { Name = UI.Loc.Pick("WASD e tasti utili|WASD and action keys") };
        foreach (var code in new[] { "KeyW", "KeyA", "KeyS", "KeyD" }) wasd.Colors[Device.KeyLayout.FromCode(code)!.Index] = Color.FromRgb(255, 30, 60);
        foreach (var code in new[] { "ShiftLeft", "ControlLeft", "Space", "KeyR", "KeyE", "KeyQ", "KeyF" }) wasd.Colors[Device.KeyLayout.FromCode(code)!.Index] = violet;
        game.Layers.Add(wasd);
        game.Layers.Add(new ReactiveLayer { Name = UI.Loc.Pick("Reattivo|Reactive"), Color = Colors.White, UseFadeColor = false, DurationMs = 300 });

        var office = new Profile { Name = UI.Loc.Pick("Ufficio|Office") };
        office.Layers.Add(new StaticLayer { Name = UI.Loc.Pick("Bianco caldo|Warm white"), Color = Color.FromRgb(255, 200, 150), Opacity = 60 });
        office.Layers.Add(new ReactiveLayer { Name = UI.Loc.Pick("Reattivo leggero|Soft reactive"), Color = violet, UseFadeColor = false, DurationMs = 400, Opacity = 80 });

        var cfg = new AppConfig { ActiveProfile = main.Name };
        cfg.Profiles.Add(main); cfg.Profiles.Add(game); cfg.Profiles.Add(office);
        return cfg;
    }
}
