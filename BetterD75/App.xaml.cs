using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Threading;
using BetterD75.Input;
using BetterD75.Lighting;
using Forms = System.Windows.Forms;

namespace BetterD75;

public partial class App : Application
{
    private const string MutexName = "BetterD75.SingleInstance";
    private const string ShowEventName = "BetterD75.ShowWindow";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent, _exitEvent;
    private Forms.NotifyIcon? _tray;
    private DispatcherTimer? _saveTimer, _focusTimer;
    private MainWindow? _window;
    private bool _exiting;

    public static new App Current => (App)Application.Current;
    public AppConfig Config { get; private set; } = null!;
    public LightingEngine Engine { get; private set; } = null!;
    public RawKeyboard? Keyboard { get; private set; }

    /// <summary>Profile chosen by the user.</summary>
    public Profile SelectedProfile { get; private set; } = null!;
    /// <summary>Profile activated automatically by the foreground program, if any.</summary>
    public Profile? AutoProfile { get; private set; }
    public string? AutoProfileApp { get; private set; }
    /// <summary>Preset being tried from the Preset tab (not saved).</summary>
    public Profile? PreviewProfile { get; private set; }
    public Profile LiveProfile => PreviewProfile ?? AutoProfile ?? SelectedProfile;

    public void SetPreview(Profile? p)
    {
        if (PreviewProfile == p) return;
        PreviewProfile = p;
        Engine.Profile = LiveProfile;
        LiveProfileChanged?.Invoke();
    }

    public event Action? ProfilesChanged;
    public event Action? LiveProfileChanged;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (e.Args.Any(a => a.Equals("--uninstall", StringComparison.OrdinalIgnoreCase)))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Uninstaller.Run(e.Args.Any(a => a.Equals("--quiet", StringComparison.OrdinalIgnoreCase)));
            Shutdown();
            return;
        }

        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        ThreadPool.RegisterWaitForSingleObject(_showEvent, (_, _) => Dispatcher.BeginInvoke(ShowWindow), null, -1, false);
        // the setup and the uninstaller ask a running copy to quit through this event
        _exitEvent = new EventWaitHandle(false, EventResetMode.AutoReset, Uninstaller.ExitEventName);
        ThreadPool.RegisterWaitForSingleObject(_exitEvent, (_, _) => Dispatcher.BeginInvoke(() => { if (!_exiting) ExitApp(); }), null, -1, true);

        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show(ex.Exception.Message, "Better D75", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };

        Config = AppConfig.Load();
        UI.Loc.Set(Config.Language);
        Keys.KeyRouting.Update(Config.KeyMap);
        SelectedProfile = Config.FindProfile(Config.ActiveProfile) ?? Config.Profiles[0];

        Engine = new LightingEngine(Config) { Profile = SelectedProfile };
        Engine.Start();

        try
        {
            Keyboard = new RawKeyboard { OnlyD75 = Config.OnlyD75Input };
            Keyboard.Key += (i, down) => Engine.PostKey(i, down);
            Keyboard.Output += (_, down) => Engine.PostHeld(down);
        }
        catch (Exception ex)
        {
            MessageBox.Show(UI.Loc.T("Effetti reattivi non disponibili: ", "Reactive effects unavailable: ") + ex.Message, "Better D75");
        }

        Config.PropertyChanged += (_, a) =>
        {
            if (a.PropertyName == nameof(AppConfig.OnlyD75Input) && Keyboard != null) Keyboard.OnlyD75 = Config.OnlyD75Input;
            // on 2.4 GHz the keyboard shows stored lighting: re-apply it when what it depends on changes
            if (a.PropertyName is nameof(AppConfig.WirelessStreaming) or nameof(AppConfig.Brightness)) Engine.RefreshStaticLighting();
            SaveSoon();
        };
        Config.Fallback.PropertyChanged += (_, _) => { Engine.RefreshStaticLighting(); SaveSoon(); };

        // a key map edited while the keyboard was unplugged is written as soon as it comes back
        Engine.StateChanged += s =>
        {
            if (s == DeviceState.Connected)
                Dispatcher.BeginInvoke(() => { if (KeyWrite == KeyWriteState.NoDevice) KeyMapChanged(); });
        };

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); TrySave(); };

        _focusTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(800) };
        _focusTimer.Tick += (_, _) => CheckForegroundApp();
        _focusTimer.Start();

        CreateTray();

        // updates: first look shortly after start, then every 6 hours
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
        _updateTimer.Tick += (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            if (Config.CheckUpdates) _ = CheckForUpdatesAsync(false);
        };
        _updateTimer.Start();

        bool tray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        if (!tray) ShowWindow();
    }

    // ------------------------------------------------------------------ updates

    private DispatcherTimer? _updateTimer;

    /// <summary>Newer version found, or null.</summary>
    public UpdateInfo? AvailableUpdate { get; private set; }
    /// <summary>Text for the Settings page ("Checking…", "You have the latest version", errors…).</summary>
    public string UpdateStatus { get; private set; } = "";
    /// <summary>0..1 while the new version is downloading, otherwise null.</summary>
    public double? UpdateProgress { get; private set; }
    public bool UpdateBusy { get; private set; }
    /// <summary>Raised on the UI thread whenever the properties above change.</summary>
    public event Action? UpdateStateChanged;

    /// <summary>True when the banner should offer <see cref="AvailableUpdate"/> (not skipped by the user).</summary>
    public bool ShowUpdateBanner => AvailableUpdate != null && Config.SkippedUpdate != AvailableUpdate.Version.ToString();

    private void SetUpdateState(string status, double? progress = null)
    {
        UpdateStatus = status;
        UpdateProgress = progress;
        UpdateStateChanged?.Invoke();
    }

    public async Task CheckForUpdatesAsync(bool manual)
    {
        if (UpdateBusy) return;
        UpdateBusy = true;
        SetUpdateState(UI.Loc.T("Controllo aggiornamenti…", "Checking for updates…"));
        try
        {
            var info = await Updater.CheckAsync();
            AvailableUpdate = info;
            if (info == null)
                SetUpdateState(UI.Loc.T($"Hai già l'ultima versione ({Updater.Current}).", $"You have the latest version ({Updater.Current})."));
            else
            {
                if (manual) Config.SkippedUpdate = ""; // asked explicitly: show it even if skipped before
                SetUpdateState(UI.Loc.T($"È disponibile la versione {info.Version}.", $"Version {info.Version} is available."));
                if (ShowUpdateBanner && _window?.IsVisible != true && _announcedUpdate != info.Version)
                {
                    _announcedUpdate = info.Version;
                    _tray?.ShowBalloonTip(5000, "Better D75",
                        UI.Loc.T($"È disponibile Better D75 {info.Version}. Apri il programma per aggiornarlo.", $"Better D75 {info.Version} is available. Open the app to update it."),
                        Forms.ToolTipIcon.Info);
                }
            }
        }
        catch (Exception ex)
        {
            SetUpdateState(manual
                ? UI.Loc.T("Impossibile controllare gli aggiornamenti: ", "Could not check for updates: ") + ex.Message
                : "");
        }
        finally
        {
            UpdateBusy = false;
            UpdateStateChanged?.Invoke();
        }
    }

    private Version? _announcedUpdate;

    /// <summary>Downloads and installs <see cref="AvailableUpdate"/>; the app closes and the new version starts by itself.</summary>
    public async Task InstallUpdateAsync()
    {
        var info = AvailableUpdate;
        if (info == null || UpdateBusy) return;
        UpdateBusy = true;
        SetUpdateState(UI.Loc.T("Download dell'aggiornamento…", "Downloading the update…"), 0);
        try
        {
            var progress = new Progress<double>(p => SetUpdateState(UI.Loc.T($"Download dell'aggiornamento… {p:P0}", $"Downloading the update… {p:P0}"), p));
            string file = await Updater.DownloadAsync(info, progress);
            SetUpdateState(UI.Loc.T("Installazione…", "Installing…"), 1);
            TrySave();
            Updater.RunSetup(file);
            ExitApp(); // the setup waits for this copy to close, installs, then starts the new version
        }
        catch (Exception ex)
        {
            UpdateBusy = false;
            SetUpdateState(UI.Loc.T("Aggiornamento non riuscito: ", "Update failed: ") + ex.Message);
        }
    }

    public void SkipUpdate()
    {
        if (AvailableUpdate == null) return;
        Config.SkippedUpdate = AvailableUpdate.Version.ToString();
        UpdateStateChanged?.Invoke();
    }

    // ------------------------------------------------------------------ window & tray

    public void ShowWindow()
    {
        if (_window == null)
        {
            _window = new MainWindow();
            _window.Closing += (_, a) =>
            {
                if (_exiting || _rebuilding) return;
                a.Cancel = true;
                _window.Hide();
                if (Config.TrayHintShown) return;
                _tray?.ShowBalloonTip(3000, "Better D75", UI.Loc.T("Le luci restano attive. Riapri Better D75 dall'icona vicino all'orologio.", "The lighting keeps running. Reopen Better D75 from the icon next to the clock."), Forms.ToolTipIcon.Info);
                Config.TrayHintShown = true; // show the hint only once
            };
        }
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    private void CreateTray()
    {
        System.Drawing.Icon icon;
        try
        {
            var s = GetResourceStream(new Uri("pack://application:,,,/Assets/BetterD75.ico"))!.Stream;
            icon = new System.Drawing.Icon(s, Forms.SystemInformation.SmallIconSize);
        }
        catch { icon = System.Drawing.SystemIcons.Application; }

        _tray = new Forms.NotifyIcon { Icon = icon, Text = "Better D75", Visible = true };
        _tray.MouseClick += (_, a) => { if (a.Button == Forms.MouseButtons.Left) ShowWindow(); };
        _tray.ContextMenuStrip = new Forms.ContextMenuStrip();
        _tray.ContextMenuStrip.Opening += (_, _) => BuildTrayMenu();
        BuildTrayMenu();
    }

    private void BuildTrayMenu()
    {
        var m = _tray!.ContextMenuStrip!;
        m.Items.Clear();
        m.Items.Add(UI.Loc.T("Apri Better D75", "Open Better D75"), null, (_, _) => ShowWindow());
        if (AvailableUpdate is { } upd && !UpdateBusy)
            m.Items.Add(UI.Loc.T($"Aggiorna alla versione {upd.Version}", $"Update to version {upd.Version}"), null, (_, _) => { ShowWindow(); _ = InstallUpdateAsync(); });
        m.Items.Add(new Forms.ToolStripSeparator());
        foreach (var p in Config.Profiles)
        {
            var item = new Forms.ToolStripMenuItem(p.Name) { Checked = p == SelectedProfile };
            item.Click += (_, _) => SelectProfile(p);
            m.Items.Add(item);
        }
        m.Items.Add(new Forms.ToolStripSeparator());
        var pause = new Forms.ToolStripMenuItem(UI.Loc.T("Metti in pausa le luci", "Pause lighting")) { Checked = Engine.Paused };
        pause.Click += (_, _) => SetPaused(!Engine.Paused);
        m.Items.Add(pause);
        m.Items.Add(UI.Loc.T("Esci", "Exit"), null, (_, _) => ExitApp());
    }

    public event Action? PausedChanged;

    private bool _rebuilding;

    /// <summary>Switches the UI language ("it", "en", "" = Windows) and rebuilds the window.</summary>
    public void ChangeLanguage(string language)
    {
        Config.Language = language;
        UI.Loc.Set(language);
        SaveSoon();
        if (_window == null) return;
        var old = _window;
        bool wasVisible = old.IsVisible;
        _rebuilding = true;
        _window = null;
        if (wasVisible) ShowWindow(); // new window first, so the app never has zero windows
        old.Close();
        _rebuilding = false;
    }

    public void SetPaused(bool paused)
    {
        Engine.Paused = paused;
        PausedChanged?.Invoke();
    }

    public void ExitApp()
    {
        _exiting = true;
        TrySave();
        _window?.Close();
        Engine.Dispose();         // applies the fallback lighting
        Keyboard?.Dispose();
        if (_tray != null) { _tray.Visible = false; _tray.Dispose(); }
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (!_exiting && Engine != null) { TrySave(); Engine.Dispose(); }
        _mutex?.Dispose();
        base.OnExit(e);
    }

    // ------------------------------------------------------------------ profiles

    public void SelectProfile(Profile p)
    {
        SelectedProfile = p;
        Config.ActiveProfile = p.Name;
        UpdateLive();
    }

    public void NotifyProfilesChanged()
    {
        if (!Config.Profiles.Contains(SelectedProfile)) SelectedProfile = Config.Profiles[0];
        if (AutoProfile != null && !Config.Profiles.Contains(AutoProfile)) AutoProfile = null;
        Config.ActiveProfile = SelectedProfile.Name;
        ProfilesChanged?.Invoke();
        UpdateLive();
        SaveSoon();
    }

    private void UpdateLive()
    {
        Engine.Profile = LiveProfile;
        LiveProfileChanged?.Invoke();
        SaveSoon();
    }

    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private void CheckForegroundApp()
    {
        Profile? match = null; string? app = null;
        if (Config.AutoSwitch)
        {
            try
            {
                GetWindowThreadProcessId(GetForegroundWindow(), out uint pid);
                if (pid != 0 && pid != Environment.ProcessId)
                {
                    using var proc = Process.GetProcessById((int)pid);
                    app = proc.ProcessName;
                    match = Config.Profiles.FirstOrDefault(p => p.Apps.Any(a => a.Equals(app, StringComparison.OrdinalIgnoreCase)));
                }
                // while Better D75 itself is in front, show the profile being edited (match stays null)
            }
            catch { /* elevated or exited process */ }
        }
        if (match == AutoProfile) return;
        AutoProfile = match;
        AutoProfileApp = match != null ? app : null;
        UpdateLive();
    }

    // ------------------------------------------------------------------ saving

    // ------------------------------------------------------------------ key map (stored in the keyboard)

    public enum KeyWriteState { Idle, Pending, Writing, Written, NoDevice, Error }
    public KeyWriteState KeyWrite { get; private set; } = KeyWriteState.Idle;
    public event Action? KeyWriteChanged;
    private DispatcherTimer? _keyTimer;

    private void SetKeyWrite(KeyWriteState s) { KeyWrite = s; KeyWriteChanged?.Invoke(); }

    /// <summary>Call after editing <see cref="AppConfig.KeyMap"/>: saves it and writes it to the keyboard shortly after.</summary>
    public void KeyMapChanged()
    {
        Keys.KeyRouting.Update(Config.KeyMap);
        SaveSoon();
        SetKeyWrite(KeyWriteState.Pending);
        if (_keyTimer == null)
        {
            _keyTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
            _keyTimer.Tick += (_, _) => { _keyTimer.Stop(); WriteKeyMapNow(); };
        }
        _keyTimer.Stop();
        _keyTimer.Start();
    }

    private async void WriteKeyMapNow()
    {
        // the engine thread writes a private copy, so later edits cannot change it halfway
        var json = System.Text.Json.JsonSerializer.Serialize(Config.KeyMap, AppConfig.Json);
        var copy = System.Text.Json.JsonSerializer.Deserialize<Keys.KeyMapConfig>(json, AppConfig.Json)!;
        SetKeyWrite(KeyWriteState.Writing);
        try
        {
            bool written = false;
            // a receiver that cannot store settings counts as "not connected": the map is written when the cable comes
            bool ok = await Engine.RunOnDevice(d => { if (d.CanConfigure) { d.WriteKeyMap(copy); written = true; } });
            if (KeyWrite != KeyWriteState.Writing) return; // edited again meanwhile: a new write is queued
            if (ok && written) { Config.KeyMap.Written = true; SaveSoon(); }
            SetKeyWrite(ok && written ? KeyWriteState.Written : KeyWriteState.NoDevice);
        }
        catch (Exception ex)
        {
            Debug.WriteLine("key map write failed: " + ex.Message);
            SetKeyWrite(KeyWriteState.Error);
        }
    }

    public void SaveSoon()
    {
        if (_saveTimer == null) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void TrySave()
    {
        try { Config.Save(); }
        catch (Exception ex) { Debug.WriteLine("save failed: " + ex.Message); }
    }

    // ------------------------------------------------------------------ helpers

    public static bool IsVendorAppRunning() => Process.GetProcessesByName("D75 Keyboard").Length > 0;

    public static void CloseVendorApp()
    {
        foreach (var p in Process.GetProcessesByName("D75 Keyboard"))
        {
            try { p.Kill(); p.WaitForExit(3000); } catch { }
            p.Dispose();
        }
    }
}
