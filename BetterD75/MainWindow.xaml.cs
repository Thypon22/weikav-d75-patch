using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using BetterD75.Device;
using BetterD75.Lighting;
using BetterD75.UI;
using Microsoft.Win32;

namespace BetterD75;

public partial class MainWindow : Window
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ProjectUrl = "https://github.com/Thypon22/weikav-d75-patch";

    private readonly App _app = App.Current;
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _loadingProfiles;

    private AppConfig Config => _app.Config;
    private Profile EditedProfile => _app.SelectedProfile;
    private Layer? SelectedLayer => LayerList.SelectedItem as Layer;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = Config;
        FallbackPanel.DataContext = Config.Fallback;
        AutoSwitchCheck.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty,
            new System.Windows.Data.Binding(nameof(AppConfig.AutoSwitch)) { Source = Config });
        VersionText.Text = Loc.T("Better D75 versione ", "Better D75 version ") + (typeof(App).Assembly.GetName().Version?.ToString(3) ?? "?");
        PresetHint.Text = PresetIdleHint;
        (Config.Language switch { "it" => LangIt, "en" => LangEn, _ => LangAuto }).IsChecked = true;
        AutoStartCheck.IsChecked = IsAutoStartEnabled();
        UpdateStandbyRadios();

        Keyboard.FrameSource = buf => _app.Engine.CopyPreview(buf);
        Keyboard.IsHighlighted = IsKeyHighlighted;
        Keyboard.KeyActivated += OnKeyActivated;
        PresetKeyboard.FrameSource = buf => _app.Engine.CopyPreview(buf);
        PresetList.ItemsSource = Presets.All;

        Action<DeviceState> onState = _ => Dispatcher.BeginInvoke(UpdateStatus);
        Action onLive = () => Dispatcher.BeginInvoke(UpdateLiveProfileText);
        Action onProfiles = () => Dispatcher.BeginInvoke(LoadProfiles);
        Action onPaused = () => Dispatcher.BeginInvoke(UpdateStatus);
        _app.Engine.StateChanged += onState;
        _app.LiveProfileChanged += onLive;
        _app.ProfilesChanged += onProfiles;
        _app.PausedChanged += onPaused;
        Action<int, bool> onPhysicalKey = (i, down) => Dispatcher.BeginInvoke(() => OnPhysicalKey(i, down));
        if (_app.Keyboard != null) _app.Keyboard.Key += onPhysicalKey;
        Closed += (_, _) =>
        {
            if (_app.Keyboard != null) _app.Keyboard.Key -= onPhysicalKey;
            // the window is rebuilt when the language changes: detach from the app
            _app.Engine.StateChanged -= onState;
            _app.LiveProfileChanged -= onLive;
            _app.ProfilesChanged -= onProfiles;
            _app.PausedChanged -= onPaused;
            _statusTimer.Stop();
        };
        _statusTimer.Tick += (_, _) => { UpdateStatus(); VendorBanner.Visibility = App.IsVendorAppRunning() ? Visibility.Visible : Visibility.Collapsed; };
        _statusTimer.Start();

        LoadProfiles();
        UpdateStatus();
        VendorBanner.Visibility = App.IsVendorAppRunning() ? Visibility.Visible : Visibility.Collapsed;

        Action onUpdate = () => Dispatcher.BeginInvoke(UpdateUpdateUi);
        _app.UpdateStateChanged += onUpdate;
        Closed += (_, _) => _app.UpdateStateChanged -= onUpdate;
        UpdateUpdateUi();

        Tour.Finished += () => { Config.TourDone = true; };
        // first start: show the guided tour once the window is on screen
        ContentRendered += (_, _) => { if (!Config.TourDone && IsVisible) StartTour(); };
    }

    // ================================================================ updates

    private void UpdateUpdateUi()
    {
        var upd = _app.AvailableUpdate;
        bool downloading = _app.UpdateProgress != null;
        UpdateBanner.Visibility = _app.ShowUpdateBanner || downloading ? Visibility.Visible : Visibility.Collapsed;
        if (upd != null)
            UpdateBannerText.Text = downloading
                ? _app.UpdateStatus
                : Loc.T($"È disponibile Better D75 {upd.Version} (tu hai la {Updater.Current}). L'aggiornamento richiede pochi secondi: impostazioni e profili restano.",
                        $"Better D75 {upd.Version} is available (you have {Updater.Current}). Updating takes a few seconds: settings and profiles are kept.");
        UpdateProgressBar.Visibility = downloading ? Visibility.Visible : Visibility.Collapsed;
        UpdateProgressBar.Value = _app.UpdateProgress ?? 0;
        UpdateNowButton.IsEnabled = UpdateLaterButton.IsEnabled = !_app.UpdateBusy;
        CheckUpdatesButton.IsEnabled = !_app.UpdateBusy;
        UpdateSettingsText.Text = _app.UpdateStatus;
    }

    private void UpdateNow_Click(object sender, RoutedEventArgs e) => _ = _app.InstallUpdateAsync();

    private void UpdateLater_Click(object sender, RoutedEventArgs e) => _app.SkipUpdate();

    private void CheckUpdates_Click(object sender, RoutedEventArgs e) => _ = _app.CheckForUpdatesAsync(true);

    private void UpdateNotes_Click(object sender, RoutedEventArgs e)
    {
        var upd = _app.AvailableUpdate;
        if (upd == null) return;
        string notes = string.IsNullOrWhiteSpace(upd.Notes) ? Loc.T("Nessuna nota per questa versione.", "No notes for this version.") : upd.Notes.Trim();
        var r = MessageBox.Show(this, notes + "\n\n" + Loc.T("Aggiornare adesso?", "Update now?"),
            Loc.T($"Novità di Better D75 {upd.Version}", $"What's new in Better D75 {upd.Version}"), MessageBoxButton.YesNo, MessageBoxImage.Information);
        if (r == MessageBoxResult.Yes) _ = _app.InstallUpdateAsync();
    }

    // ================================================================ guided tour

    private void ReplayTour_Click(object sender, RoutedEventArgs e) => StartTour();

    private void StartTour()
    {
        if (Tour.IsRunning) return;
        void Tab(int i) => MainTabs.SelectedIndex = i;
        Tour.Start(new List<TourOverlay.Step>
        {
            new(Loc.T("Benvenuto in Better D75", "Welcome to Better D75"),
                Loc.T("Ti mostro in un minuto dove si trova tutto. Puoi saltare il tour quando vuoi e rivederlo da Impostazioni.",
                      "Let me show you where everything is, in about a minute. You can skip the tour at any time and replay it from Settings."),
                Enter: () => Tab(0)),
            new(Loc.T("Stato della tastiera", "Keyboard status"),
                Loc.T("Qui vedi se la D75 è collegata, con il cavo o con il ricevitore 2.4 GHz. Se il software originale «D75 Keyboard» è aperto, chiudilo: entrambi cercherebbero di comandare le luci.",
                      "This shows whether the D75 is connected, by cable or through the 2.4 GHz receiver. If the vendor «D75 Keyboard» app is open, close it: both would try to control the lighting."),
                () => StatusPill, () => Tab(0)),
            new(Loc.T("Anteprima dal vivo", "Live preview"),
                Loc.T("La tastiera disegnata mostra in tempo reale le luci che arrivano alla D75. Prova a premere qualche tasto: vedrai anche gli effetti reattivi.",
                      "The keyboard picture shows the lighting sent to the D75 in real time. Press a few keys: you will see the reactive effects too."),
                () => Keyboard, () => Tab(0)),
            new(Loc.T("Effetti a livelli", "Layered effects"),
                Loc.T("L'illuminazione è fatta di effetti sovrapposti: onda, tasti reattivi, increspatura, colori per tasto… Con «+ Aggiungi effetto» ne aggiungi uno (o tutti quelli di un preset) e lo regoli nel riquadro a destra. Si salva tutto da solo nel profilo.",
                      "The lighting is made of stacked effects: wave, reactive keys, ripple, per-key colours… «+ Add effect» adds one (or all the effects of a preset), and you tune it in the panel on the right. Everything is saved to the profile by itself."),
                () => LayersCard, () => Tab(0)),
            new(Loc.T("Tasti e macro", "Keys and macros"),
                Loc.T("Trasforma un tasto in un altro tasto, in una scorciatoia (es. Ctrl+C), in un tasto multimediale o in una macro registrata, anche in combinazione con Fn. Viene salvato nella tastiera: funziona anche con Better D75 chiuso.",
                      "Turn a key into another key, a shortcut (e.g. Ctrl+C), a media key or a recorded macro, also as an Fn combination. It is stored in the keyboard: it works even with Better D75 closed."),
                () => KeysPageView, () => Tab(1)),
            new(Loc.T("Preset pronti", "Ready-made presets"),
                Loc.T("Venti illuminazioni già pronte. «Prova» le mostra subito sulla tastiera, «Salva come profilo» le tiene per sempre.",
                      "Twenty ready-made lighting setups. «Try» shows one on the keyboard right away, «Save as profile» keeps it."),
                () => PresetList, () => Tab(2)),
            new(Loc.T("Profili e cambio automatico", "Profiles and automatic switching"),
                Loc.T("Ogni profilo è un'illuminazione completa. Associalo a uno o più programmi (per esempio un gioco): quando sono in primo piano, Better D75 passa da solo a quel profilo.",
                      "Each profile is a complete lighting setup. Link it to one or more programs (a game, for example): while they are in the foreground, Better D75 switches to that profile by itself."),
                () => ProfileEditorCard, () => Tab(3)),
            new(Loc.T("Impostazioni", "Settings"),
                Loc.T("Lingua, standby delle luci, avvio con Windows, cosa mostra la tastiera quando Better D75 è chiuso, e la connessione 2.4 GHz.",
                      "Language, lighting standby, start with Windows, what the keyboard shows while Better D75 is closed, and the 2.4 GHz connection."),
                () => SettingsLeft, () => Tab(4)),
            new(Loc.T("Luminosità e pausa", "Brightness and pause"),
                Loc.T("Da qui regoli la luminosità generale, o metti in pausa le luci di Better D75 in qualsiasi momento.",
                      "Adjust the overall brightness here, or pause Better D75's lighting at any time."),
                () => HeaderControls, () => Tab(0)),
            new(Loc.T("Tutto pronto!", "All set!"),
                Loc.T("Chiudendo la finestra Better D75 resta attivo vicino all'orologio, e gli effetti continuano. Tasti, macro e luci salvate funzionano anche a programma chiuso; gli effetti animati e reattivi invece hanno bisogno che resti aperto.",
                      "When you close the window, Better D75 keeps running next to the clock and the effects go on. Keys, macros and stored lighting work even with the app closed; animated and reactive effects need it running."),
                Enter: () => Tab(0)),
        });
        Tour.Focus();
    }

    // ================================================================ status

    private void UpdateStatus()
    {
        var s = _app.Engine.State;
        (string text, string brush) = s switch
        {
            DeviceState.Connected when _app.Engine.StreamOnlyReceiver => (Loc.T("D75 collegata (2.4 GHz, solo tasti)", "D75 connected (2.4 GHz, keys only)"), "Warn"),
            DeviceState.Connected when _app.Engine.Wireless => (Loc.T("D75 collegata (2.4 GHz)", "D75 connected (2.4 GHz)"), "Good"),
            DeviceState.Connected => (Loc.T("D75 collegata", "D75 connected"), "Good"),
            DeviceState.Paused => (Loc.T("Luci in pausa", "Lighting paused"), "Warn"),
            _ when _app.Engine.UnsupportedDongle => (Loc.T("Ricevitore 2.4 GHz: per luci e tasti collega il cavo", "2.4 GHz receiver: connect the cable for lighting and keys"), "Warn"),
            _ => (Loc.T("Tastiera non trovata", "Keyboard not found"), "Warn"),
        };
        if (_app.Engine.Paused && s != DeviceState.Searching) (text, brush) = (Loc.T("Luci in pausa", "Lighting paused"), "Warn");
        StatusText.Text = text;
        StatusPill.ToolTip = _app.Engine.StreamOnlyReceiver
            ? Loc.T("Questo ricevitore trasmette solo i tasti: non permette di cambiare le luci né di salvare nulla nella tastiera (nemmeno al software originale), quindi Better D75 non gli invia niente. Tasti, macro e luci salvate si impostano con il cavo e poi funzionano anche in 2.4 GHz.",
                    "This receiver only carries the keys: it cannot change the lighting or store anything in the keyboard (not even with the vendor app), so Better D75 sends nothing to it. Keys, macros and stored lighting are set over the cable and then work over 2.4 GHz too.")
            : _app.Engine.UnsupportedDongle && s == DeviceState.Searching
            ? Loc.T("Questo ricevitore trasmette i tasti ma non permette di configurare la tastiera (nemmeno al software originale). Imposta tasti, macro e luci salvate con il cavo: restano nella tastiera e funzionano anche in 2.4 GHz.",
                    "This receiver carries the keys but cannot configure the keyboard (not even with the vendor app). Set keys, macros and stored lighting over the cable: they stay in the keyboard and work over 2.4 GHz too.")
            : null;
        StatusDot.Fill = (Brush)FindResource(brush);
        PauseButton.Content = _app.Engine.Paused ? Loc.T("Riprendi luci", "Resume lighting") : Loc.T("Pausa luci", "Pause lighting");
        FpsText.Text = s != DeviceState.Connected || _app.Engine.Paused ? ""
            : _app.Engine.StreamOnlyReceiver ? Loc.T("Luci: usa il cavo per cambiarle", "Lighting: use the cable to change it")
            : !_app.Engine.IsStreaming ? Loc.T("2.4 GHz: luci salvate nella tastiera (vedi Impostazioni)", "2.4 GHz: lighting stored in the keyboard (see Settings)")
            : Loc.T("Aggiornamenti alla tastiera: ", "Keyboard updates: ") + $"{_app.Engine.MeasuredFps:0}/s";
    }

    private void UpdateLiveProfileText()
    {
        LiveProfileText.Text = _app.AutoProfile != null
            ? Loc.T($"Ora attivo: «{_app.AutoProfile.Name}» (automatico per {_app.AutoProfileApp})", $"Active now: «{_app.AutoProfile.Name}» (automatic for {_app.AutoProfileApp})")
            : "";
    }

    private void Pause_Click(object sender, RoutedEventArgs e) => _app.SetPaused(!_app.Engine.Paused);

    private void CloseVendor_Click(object sender, RoutedEventArgs e)
    {
        App.CloseVendorApp();
        VendorBanner.Visibility = App.IsVendorAppRunning() ? Visibility.Visible : Visibility.Collapsed;
    }

    // ================================================================ profiles (lighting tab)

    private void LoadProfiles()
    {
        _loadingProfiles = true;
        ProfileCombo.ItemsSource = null;
        ProfileCombo.ItemsSource = Config.Profiles;
        ProfileCombo.SelectedItem = EditedProfile;
        var selectedInList = ProfileList.SelectedItem;
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = Config.Profiles;
        ProfileList.SelectedItem = selectedInList != null && Config.Profiles.Contains(selectedInList) ? selectedInList : EditedProfile;
        _loadingProfiles = false;
        RefreshLayers(EditedProfile.Layers.LastOrDefault());
        UpdateLiveProfileText();
    }

    private void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loadingProfiles || ProfileCombo.SelectedItem is not Profile p || p == EditedProfile) return;
        _app.SelectProfile(p);
        RefreshLayers(p.Layers.LastOrDefault());
    }

    // ================================================================ layers

    /// <summary>The list shows the top layer first.</summary>
    private void RefreshLayers(Layer? select)
    {
        var view = EditedProfile.Layers.Reverse().ToList();
        LayerList.ItemsSource = view;
        LayerList.SelectedItem = select != null && view.Contains(select) ? select : view.FirstOrDefault();
        UpdateLayerEditor();
    }

    private void LayerList_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateLayerEditor();

    private void UpdateLayerEditor()
    {
        var layer = SelectedLayer;
        LayerEditor.DataContext = layer;
        LayerEditor.Visibility = layer != null ? Visibility.Visible : Visibility.Collapsed;
        NoLayerText.Visibility = layer == null ? Visibility.Visible : Visibility.Collapsed;
        UpdateKeyHint();
        Keyboard.Refresh();
        if (layer != null)
        {
            layer.PropertyChanged -= Layer_PropertyChanged;
            layer.PropertyChanged += Layer_PropertyChanged;
        }
    }

    private void Layer_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Layer.AllKeys)) { UpdateKeyHint(); Keyboard.Refresh(); }
        _app.SaveSoon();
    }

    private void UpdateKeyHint()
    {
        KeyHint.Text = SelectedLayer switch
        {
            null => "",
            PerKeyLayer => Loc.T("Dipingi i tasti: clic sinistro colora, clic destro cancella (puoi trascinare).", "Paint the keys: left click paints, right click erases (you can drag)."),
            { AllKeys: false } => Loc.T("Scegli i tasti dell'effetto: clic sinistro aggiunge, clic destro toglie (puoi trascinare).", "Pick the keys for this effect: left click adds, right click removes (you can drag)."),
            _ => Loc.T("Anteprima dal vivo. Per applicare l'effetto solo ad alcuni tasti scegli «Solo i tasti che scelgo».", "Live preview. To apply the effect to some keys only, choose «Only keys I choose»."),
        };
    }

    private void AddLayer_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu();
        foreach (var (id, label, desc) in Layer.Catalog)
        {
            var item = new MenuItem { Header = label, ToolTip = desc };
            item.Click += (_, _) =>
            {
                var layer = Layer.CreateDefault(id);
                lock (EditedProfile.Sync) EditedProfile.Layers.Add(layer);
                RefreshLayers(layer);
                _app.SaveSoon();
            };
            menu.Items.Add(item);
        }

        // presets: their effects are added on top of the current ones
        menu.Items.Add(new Separator());
        var presets = new MenuItem { Header = Loc.T("Da un preset", "From a preset"), ToolTip = Loc.T("Aggiunge gli effetti del preset sopra a quelli che hai già", "Adds the preset's effects on top of the ones you already have") };
        foreach (var group in Presets.All.GroupBy(p => p.Category))
        {
            var cat = new MenuItem { Header = group.Key };
            foreach (var preset in group)
            {
                var pi = new MenuItem { Header = preset.Name, ToolTip = preset.Description };
                pi.Click += (_, _) =>
                {
                    var layers = Presets.Create(preset);
                    lock (EditedProfile.Sync) foreach (var l in layers) EditedProfile.Layers.Add(l);
                    RefreshLayers(layers.LastOrDefault());
                    _app.SaveSoon();
                };
                cat.Items.Add(pi);
            }
            presets.Items.Add(cat);
        }
        menu.Items.Add(presets);

        menu.PlacementTarget = AddLayerButton;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void MoveLayer(int delta)
    {
        var layer = SelectedLayer;
        if (layer == null) return;
        var list = EditedProfile.Layers;
        int i = list.IndexOf(layer), j = i + delta;
        if (j < 0 || j >= list.Count) return;
        lock (EditedProfile.Sync) list.Move(i, j);
        RefreshLayers(layer);
        _app.SaveSoon();
    }

    private void LayerUp_Click(object sender, RoutedEventArgs e) => MoveLayer(+1);
    private void LayerDown_Click(object sender, RoutedEventArgs e) => MoveLayer(-1);

    private void LayerDuplicate_Click(object sender, RoutedEventArgs e)
    {
        var layer = SelectedLayer;
        if (layer == null) return;
        var copy = JsonSerializer.Deserialize<Layer>(JsonSerializer.Serialize(layer, AppConfig.Json), AppConfig.Json)!;
        copy.Name = layer.Name + Loc.T(" (copia)", " (copy)");
        lock (EditedProfile.Sync) EditedProfile.Layers.Insert(EditedProfile.Layers.IndexOf(layer) + 1, copy);
        RefreshLayers(copy);
        _app.SaveSoon();
    }

    private void LayerDelete_Click(object sender, RoutedEventArgs e)
    {
        var layer = SelectedLayer;
        if (layer == null) return;
        int i = EditedProfile.Layers.IndexOf(layer);
        lock (EditedProfile.Sync) EditedProfile.Layers.Remove(layer);
        RefreshLayers(EditedProfile.Layers.Count > 0 ? EditedProfile.Layers[Math.Clamp(i - 1, 0, EditedProfile.Layers.Count - 1)] : null);
        _app.SaveSoon();
    }

    // ================================================================ keyboard interaction

    private bool IsKeyHighlighted(int index) =>
        SelectedLayer is { AllKeys: false } l && l is not PerKeyLayer && l.Keys.Contains(index);

    private void OnKeyActivated(int index, bool left)
    {
        switch (SelectedLayer)
        {
            case PerKeyLayer p:
                p.Paint(index, left ? p.Brush : null);
                if (left) p.Flash(index);
                break;
            case { AllKeys: false } l:
                lock (EditedProfile.Sync) { if (left) l.Keys.Add(index); else l.Keys.Remove(index); }
                l.TouchKeys();
                break;
            default:
                return;
        }
        _app.SaveSoon();
    }

    /// <summary>Paints with the real keyboard when the per-key layer asks for it and this window is in front.</summary>
    private void OnPhysicalKey(int index, bool down)
    {
        if (!down || !IsActive || SelectedLayer is not PerKeyLayer { PaintWithKeyboard: true } p) return;
        if (System.Windows.Input.Keyboard.FocusedElement is TextBox) return;
        p.Paint(index, p.Brush);
        p.Flash(index);
        _app.SaveSoon();
    }

    /// <summary>Settings: two columns on wide windows, one below the other on narrow ones.</summary>
    private void SettingsGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        bool wide = e.NewSize.Width >= 1050;
        SettingsGapCol.Width = new GridLength(wide ? 16 : 0);
        SettingsRightCol.Width = wide ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(SettingsRight, wide ? 0 : 1);
        Grid.SetColumn(SettingsRight, wide ? 2 : 0);
        SettingsRight.Margin = new Thickness(0, wide ? 0 : 16, 0, 0);
    }

    private void UpdateStandbyRadios()
    {
        int m = Config.StandbyMinutes;
        bool custom = Config.StandbyCustom || m is not (0 or 1 or 2 or 5 or 10);
        StandbyNever.IsChecked = !custom && m == 0;
        Standby1.IsChecked = !custom && m == 1;
        Standby2.IsChecked = !custom && m == 2;
        Standby5.IsChecked = !custom && m == 5;
        Standby10.IsChecked = !custom && m == 10;
        StandbyCustomRadio.IsChecked = custom;
        Config.StandbyCustom = custom;
    }

    private void Standby_Click(object sender, RoutedEventArgs e)
    {
        string tag = (sender as FrameworkElement)?.Tag as string ?? "0";
        if (tag == "custom")
        {
            Config.StandbyCustom = true;
            if (Config.StandbyMinutes == 0) Config.StandbyMinutes = 15;
        }
        else
        {
            Config.StandbyCustom = false;
            Config.StandbyMinutes = int.Parse(tag);
        }
        UpdateStandbyRadios();
    }

    private void SetSelection(Func<int, bool, bool> rule)
    {
        if (SelectedLayer is not { } l) return;
        lock (EditedProfile.Sync)
        {
            var next = KeyLayout.Keys.Where(k => rule(k.Index, l.Keys.Contains(k.Index))).Select(k => k.Index).ToList();
            l.Keys.Clear();
            foreach (int i in next) l.Keys.Add(i);
        }
        l.TouchKeys();
        Keyboard.Refresh();
        _app.SaveSoon();
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => SetSelection((_, _) => true);
    private void SelectNone_Click(object sender, RoutedEventArgs e) => SetSelection((_, _) => false);
    private void SelectInvert_Click(object sender, RoutedEventArgs e) => SetSelection((_, on) => !on);

    private void SelectWasd_Click(object sender, RoutedEventArgs e)
    {
        var wasd = new[] { "KeyW", "KeyA", "KeyS", "KeyD" }.Select(c => KeyLayout.FromCode(c)!.Index).ToHashSet();
        SetSelection((i, _) => wasd.Contains(i));
    }

    private void SelectLetters_Click(object sender, RoutedEventArgs e)
    {
        var letters = KeyLayout.Keys.Where(k => k.Code.StartsWith("Key", StringComparison.Ordinal)).Select(k => k.Index).ToHashSet();
        SetSelection((i, _) => letters.Contains(i));
    }

    private void PerKeyClear_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedLayer is not PerKeyLayer p) return;
        foreach (var k in KeyLayout.Keys) p.Paint(k.Index, null);
        _app.SaveSoon();
    }

    private void PerKeyFill_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedLayer is not PerKeyLayer p) return;
        foreach (var k in KeyLayout.Keys) p.Paint(k.Index, p.Brush);
        _app.SaveSoon();
    }

    // ================================================================ presets tab

    private static string PresetIdleHint => Loc.T(
        "«Prova» mostra il preset sulla tastiera senza salvarlo. «Salva come profilo» lo salva con il nome che scegli e lo attiva.",
        "«Try» shows the preset on the keyboard without saving it. «Save as profile» saves it under the name you choose and activates it.");

    private void MainTabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        // SelectionChanged bubbles up from combo boxes and lists inside the tabs: only react to the tabs themselves
        if (!ReferenceEquals(e.OriginalSource, MainTabs)) return;
        if (MainTabs.SelectedItem != PresetTab) StopPresetPreview();
        Keyboard.Refresh();
        PresetKeyboard.Refresh();
    }

    private void PresetTry_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Presets.Preset preset) return;
        var p = new Profile { Name = preset.Name };
        foreach (var l in Presets.Create(preset)) p.Layers.Add(l);
        _app.SetPreview(p);
        PresetHint.Text = Loc.T($"In prova: «{preset.Name}». Scrivi qualcosa per vedere gli effetti reattivi.",
                                $"Trying: «{preset.Name}». Type something to see the reactive effects.");
        PresetHint.Foreground = (Brush)FindResource("Warn");
        PresetStopButton.Visibility = Visibility.Visible;
    }

    private void PresetStop_Click(object sender, RoutedEventArgs e) => StopPresetPreview();

    private void StopPresetPreview()
    {
        if (_app.PreviewProfile == null) return;
        _app.SetPreview(null);
        PresetHint.Text = PresetIdleHint;
        PresetHint.Foreground = (Brush)FindResource("Sub");
        PresetStopButton.Visibility = Visibility.Collapsed;
    }

    private void PresetUse_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not Presets.Preset preset) return;
        string? name = AskProfileName(Loc.T("Salva preset come profilo", "Save preset as profile"), UniqueName(preset.Name));
        if (name == null) return;
        StopPresetPreview();
        var p = new Profile { Name = name };
        foreach (var l in Presets.Create(preset)) p.Layers.Add(l);
        AddAndActivate(p);
        MainTabs.SelectedIndex = 0; // back to Lighting to tweak it
    }

    // ================================================================ profile names

    private Profile? ListedProfile => ProfileList.SelectedItem as Profile;

    private string UniqueName(string baseName)
    {
        string name = baseName; int n = 2;
        while (Config.FindProfile(name) != null) name = $"{baseName} {n++}";
        return name;
    }

    /// <summary>Asks for a profile name; <paramref name="renaming"/> may keep its own name.</summary>
    private string? AskProfileName(string title, string initial, Profile? renaming = null) =>
        NameDialog.Ask(this, title, Loc.T("Nome del profilo:", "Profile name:"), initial, name =>
        {
            var existing = Config.FindProfile(name);
            return existing != null && existing != renaming
                ? Loc.T("Esiste già un profilo con questo nome.", "A profile with this name already exists.")
                : null;
        });

    private void AddAndActivate(Profile p)
    {
        Config.Profiles.Add(p);
        _app.SelectProfile(p);
        _app.NotifyProfilesChanged();
        ProfileList.SelectedItem = p;
    }

    private Profile CloneProfile(Profile src, string name)
    {
        var copy = JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(src, AppConfig.Json), AppConfig.Json)!;
        copy.Name = name;
        copy.Apps.Clear();
        return copy;
    }

    private void Rename(Profile p)
    {
        string? name = AskProfileName(Loc.T("Rinomina profilo", "Rename profile"), p.Name, p);
        if (name == null || name == p.Name) return;
        p.Name = name;
        if (p == EditedProfile) Config.ActiveProfile = name;
        _app.NotifyProfilesChanged();
    }

    // lighting tab buttons
    private void ProfileRename_Click(object sender, RoutedEventArgs e) => Rename(EditedProfile);

    private void ProfileSaveAs_Click(object sender, RoutedEventArgs e)
    {
        string? name = AskProfileName(Loc.T("Salva come nuovo profilo", "Save as new profile"), UniqueName(EditedProfile.Name + Loc.T(" (copia)", " (copy)")));
        if (name != null) AddAndActivate(CloneProfile(EditedProfile, name));
    }

    // ================================================================ profiles tab

    private void ProfileListRename_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is { } p) Rename(p);
    }

    private void ProfileNew_Click(object sender, RoutedEventArgs e)
    {
        string? name = AskProfileName(Loc.T("Nuovo profilo", "New profile"), UniqueName(Loc.T("Il mio profilo", "My profile")));
        if (name == null) return;
        var p = new Profile { Name = name };
        p.Layers.Add(new StaticLayer { Name = Loc.T("Colore fisso", "Solid colour") });
        p.Layers.Add(new ReactiveLayer { Name = Loc.T("Reattivo", "Reactive") });
        AddAndActivate(p);
    }

    private void ProfileDuplicate_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is not { } src) return;
        string? name = AskProfileName(Loc.T("Duplica profilo", "Duplicate profile"), UniqueName(src.Name + Loc.T(" (copia)", " (copy)")));
        if (name != null) AddAndActivate(CloneProfile(src, name));
    }

    private void ProfileDelete_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is not { } p) return;
        if (Config.Profiles.Count == 1) { MessageBox.Show(Loc.T("Serve almeno un profilo.", "You need at least one profile."), "Better D75"); return; }
        if (MessageBox.Show(Loc.T($"Eliminare il profilo «{p.Name}»?", $"Delete the profile «{p.Name}»?"), "Better D75",
                MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes) return;
        Config.Profiles.Remove(p);
        _app.NotifyProfilesChanged();
    }

    private void ProfileUse_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is not { } p) return;
        _app.SelectProfile(p);
        LoadProfiles();
    }

    private void ProfileExport_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is not { } p) return;
        var dlg = new SaveFileDialog { FileName = p.Name + ".bd75.json", Filter = Loc.T("Profilo Better D75", "Better D75 profile") + "|*.bd75.json|JSON|*.json" };
        if (dlg.ShowDialog(this) != true) return;
        File.WriteAllText(dlg.FileName, JsonSerializer.Serialize(p, AppConfig.Json));
    }

    private void ProfileImport_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = Loc.T("Profilo Better D75", "Better D75 profile") + "|*.bd75.json;*.json" };
        if (dlg.ShowDialog(this) != true) return;
        Profile p;
        try
        {
            p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(dlg.FileName), AppConfig.Json) ?? throw new InvalidDataException();
        }
        catch (Exception ex)
        {
            MessageBox.Show(Loc.T("Il file non è un profilo valido: ", "This file is not a valid profile: ") + ex.Message, "Better D75");
            return;
        }
        string? name = AskProfileName(Loc.T("Importa profilo", "Import profile"),
            UniqueName(string.IsNullOrWhiteSpace(p.Name) ? Loc.T("Profilo importato", "Imported profile") : p.Name));
        if (name == null) return;
        p.Name = name;
        AddAndActivate(p);
    }

    // ================================================================ language

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        string lang = (sender as FrameworkElement)?.Tag as string ?? "";
        if (lang == Config.Language) return;
        Dispatcher.BeginInvoke(() => _app.ChangeLanguage(lang)); // rebuilds this window
    }
    private void RunningApps_DropDownOpened(object? sender, EventArgs e)
    {
        var names = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { if (p.MainWindowHandle != IntPtr.Zero && p.Id != Environment.ProcessId) names.Add(p.ProcessName); }
            catch { }
            finally { p.Dispose(); }
        }
        RunningApps.ItemsSource = names.ToList();
    }

    private void AddApp(string name)
    {
        if (ListedProfile is not { } p || string.IsNullOrWhiteSpace(name)) return;
        name = Path.GetFileNameWithoutExtension(name.Trim());
        if (!p.Apps.Contains(name, StringComparer.OrdinalIgnoreCase)) p.Apps.Add(name);
        _app.SaveSoon();
    }

    private void AppAdd_Click(object sender, RoutedEventArgs e)
    {
        if (RunningApps.SelectedItem is string s) AddApp(s);
    }

    private void AppBrowse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Programmi|*.exe" };
        if (dlg.ShowDialog(this) == true) AddApp(dlg.FileName);
    }

    private void AppRemove_Click(object sender, RoutedEventArgs e)
    {
        if (ListedProfile is { } p && AppList.SelectedItem is string s) { p.Apps.Remove(s); _app.SaveSoon(); }
    }

    // ================================================================ settings tab

    private static bool IsAutoStartEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue("BetterD75") != null;
    }

    private void AutoStart_Click(object sender, RoutedEventArgs e)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (AutoStartCheck.IsChecked == true) k.SetValue("BetterD75", $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue("BetterD75", false);
    }

    private void OpenConfigFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(AppConfig.Folder);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppConfig.Folder}\"") { UseShellExecute = true });
    }

    private void OpenProject_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(ProjectUrl) { UseShellExecute = true });

    private void CopyDiagnostics_Click(object sender, RoutedEventArgs e)
    {
        string text = $"Better D75 {typeof(App).Assembly.GetName().Version?.ToString(3)} on {Environment.OSVersion.VersionString}\n"
                    + $"State: {_app.Engine.State}, wireless: {_app.Engine.Wireless}, streaming: {_app.Engine.IsStreaming}\n"
                    + D75Device.Diagnostics();
        try
        {
            Clipboard.SetText(text);
            MessageBox.Show(this, Loc.T("Informazioni copiate: incollale (Ctrl+V) nel messaggio.", "Information copied: paste it (Ctrl+V) into your message."),
                "Better D75", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch { MessageBox.Show(this, text, "Better D75"); }
    }
}
