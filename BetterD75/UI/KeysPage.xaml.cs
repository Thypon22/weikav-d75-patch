using System;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using BetterD75.Device;
using BetterD75.Keys;

namespace BetterD75.UI;

/// <summary>The "Keys" tab: key assignments (normal and Fn layer) and macros, written to the keyboard.</summary>
public partial class KeysPage : UserControl
{
    private readonly App _app = App.Current;
    private int _selected = -1;
    private bool _loading;

    // capture of a key press from the D75 ("Press the key…" or macro recording)
    private enum Capture { None, Code, Record }
    private Capture _capture;
    private readonly Stopwatch _recordClock = new();
    private Action<int, bool>? _outputHandler;

    private KeyMapConfig Map => _app.Config.KeyMap;
    private bool FnLayer => LayerFn.IsChecked == true;
    private Macro? SelectedMacro => MacroList.SelectedItem as Macro;

    public KeysPage()
    {
        InitializeComponent();

        BuildCodeGrid();
        MacroList.ItemsSource = Map.Macros;
        MacroCombo.ItemsSource = Map.Macros;

        Board.FrameSource = FillBoard;
        Board.LabelSource = BoardLabel;
        Board.IsHighlighted = i => i == _selected;
        Board.KeyActivated += (i, left) => { if (left) SelectKey(i); };

        Loaded += (_, _) =>
        {
            _app.KeyWriteChanged += UpdateWriteStatus;
            if (_app.Keyboard != null && _outputHandler == null)
            {
                _outputHandler = (hid, down) => Dispatcher.BeginInvoke(() => OnOutput(hid, down));
                _app.Keyboard.Output += _outputHandler;
            }
            var w = Window.GetWindow(this);
            if (w != null) { w.PreviewKeyDown += SwallowWhileCapturing; w.PreviewKeyUp += SwallowWhileCapturing; w.Deactivated += StopCaptureOnDeactivate; }
            UpdateWriteStatus();
        };
        Unloaded += (_, _) =>
        {
            _app.KeyWriteChanged -= UpdateWriteStatus;
            if (_app.Keyboard != null && _outputHandler != null) _app.Keyboard.Output -= _outputHandler;
            _outputHandler = null;
            var w = Window.GetWindow(this);
            if (w != null) { w.PreviewKeyDown -= SwallowWhileCapturing; w.PreviewKeyUp -= SwallowWhileCapturing; w.Deactivated -= StopCaptureOnDeactivate; }
            StopCapture();
        };

        if (Map.Macros.Count > 0) MacroList.SelectedIndex = 0;
        UpdateMacroEditor();
        SelectKey(-1);
    }

    // ================================================================ keyboard picture

    private static readonly (byte R, byte G, byte B) Changed = (110, 60, 210), Selected = (175, 130, 255), DisabledCol = (90, 24, 30);

    private void FillBoard(byte[] buf)
    {
        Array.Clear(buf);
        var layer = Map.Layer(FnLayer);
        foreach (var k in KeyLayout.Keys)
        {
            (byte r, byte g, byte b) c = (0, 0, 0);
            if (layer.TryGetValue(k.Index, out var a))
                c = a.Kind == KeyActionKind.Disabled ? DisabledCol : Changed;
            if (k.Index == _selected) c = Selected;
            buf[3 * k.Index] = c.r; buf[3 * k.Index + 1] = c.g; buf[3 * k.Index + 2] = c.b;
        }
    }

    private string? BoardLabel(int index)
    {
        if (!Map.Layer(FnLayer).TryGetValue(index, out var a)) return null;
        return a.Kind switch
        {
            KeyActionKind.Disabled => "✕",
            KeyActionKind.Key => KeyCodes.ShortName(a.Code),
            KeyActionKind.Shortcut => ShortModsText(a.Mods) + KeyCodes.ShortName(a.Code),
            KeyActionKind.Macro => "M:" + Trim(Map.Macros.FirstOrDefault(m => m.Id == a.MacroId)?.Name ?? "?", 5),
            _ => null,
        };
    }

    private static string ShortModsText(Mods m) =>
        (m.HasFlag(Mods.Ctrl) ? "C+" : "") + (m.HasFlag(Mods.Shift) ? "S+" : "") + (m.HasFlag(Mods.Alt) ? "A+" : "") + (m.HasFlag(Mods.Win) ? "W+" : "");

    private static string Trim(string s, int n) => s.Length <= n ? s : s[..n] + "…";

    private void Layer_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized) return;
        SelectKey(_selected);
    }

    // ================================================================ selected key

    private void SelectKey(int index)
    {
        StopCapture();
        _selected = index;
        Board.Refresh();
        var key = index >= 0 ? KeyLayout.ByIndex[index] : null;
        NoKeyText.Visibility = key == null ? Visibility.Visible : Visibility.Collapsed;
        KeyEditor.Visibility = key == null ? Visibility.Collapsed : Visibility.Visible;
        if (key == null) return;

        string name = key.Label.Length > 0 ? key.Label : Loc.T("Spazio", "Space");
        if (key.Index == 96) name = Loc.T("Ctrl destro", "Right Ctrl");
        KeyTitle.Text = FnLayer ? Loc.T($"Fn + {name}", $"Fn + {name}") : Loc.T($"Tasto {name}", $"Key {name}");

        var a = Map.Get(FnLayer, index);
        _loading = true;
        KindDefault.IsChecked = a.Kind == KeyActionKind.Default;
        KindKey.IsChecked = a.Kind == KeyActionKind.Key;
        KindShortcut.IsChecked = a.Kind == KeyActionKind.Shortcut;
        KindMacro.IsChecked = a.Kind == KeyActionKind.Macro;
        KindDisabled.IsChecked = a.Kind == KeyActionKind.Disabled;
        ModCtrl.IsChecked = a.Mods.HasFlag(Mods.Ctrl); ModShift.IsChecked = a.Mods.HasFlag(Mods.Shift);
        ModAlt.IsChecked = a.Mods.HasFlag(Mods.Alt); ModWin.IsChecked = a.Mods.HasFlag(Mods.Win);
        SelectCode(a.Kind is KeyActionKind.Key or KeyActionKind.Shortcut ? a.Code : -1);
        MacroCombo.SelectedItem = a.Kind == KeyActionKind.Macro ? Map.Macros.FirstOrDefault(m => m.Id == a.MacroId) : null;
        _loading = false;
        UpdateKeyPanels();
    }

    // ---------------------------------------------------------------- grid of every output, grouped

    private KeyCodes.Entry? _code;
    private readonly System.Collections.Generic.List<(TextBlock Header, WrapPanel Panel, System.Collections.Generic.List<RadioButton> Pills)> _groups = new();

    private void BuildCodeGrid()
    {
        var pillStyle = (Style)FindResource("CodePill");
        var titleStyle = (Style)FindResource("GroupTitle");
        foreach (var g in KeyCodes.All.GroupBy(e => e.Group))
        {
            var header = new TextBlock { Text = g.Key, Style = titleStyle };
            var panel = new WrapPanel();
            var pills = new System.Collections.Generic.List<RadioButton>();
            foreach (var e in g)
            {
                var rb = new RadioButton { Content = e.Label, Tag = e, GroupName = "code", Style = pillStyle };
                rb.Checked += (_, _) =>
                {
                    if (_loading) return;
                    _code = (KeyCodes.Entry)rb.Tag;
                    UpdateChosen();
                    ApplyEditor();
                };
                panel.Children.Add(rb);
                pills.Add(rb);
            }
            CodeGroups.Children.Add(header);
            CodeGroups.Children.Add(panel);
            _groups.Add((header, panel, pills));
        }
    }

    private void SelectCode(int code)
    {
        bool was = _loading;
        _loading = true;
        _code = null;
        foreach (var (_, _, pills) in _groups)
            foreach (var rb in pills)
            {
                bool match = _code == null && ((KeyCodes.Entry)rb.Tag).Code == code;
                if (match) _code = (KeyCodes.Entry)rb.Tag;
                rb.IsChecked = match;
            }
        _loading = was;
        UpdateChosen();
    }

    private void UpdateChosen()
    {
        CodeChosen.Text = _code == null
            ? Loc.T("Nessuno: scegline uno qui sotto", "None yet: pick one below")
            : (SelectedKind == KeyActionKind.Shortcut && CurrentMods != Mods.None ? KeyCodes.ModsText(CurrentMods) + " + " : "") + _code.Label;
    }

    private Mods CurrentMods =>
        (ModCtrl.IsChecked == true ? Mods.Ctrl : 0) | (ModShift.IsChecked == true ? Mods.Shift : 0)
        | (ModAlt.IsChecked == true ? Mods.Alt : 0) | (ModWin.IsChecked == true ? Mods.Win : 0);

    private void CodeSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        string q = CodeSearch.Text.Trim();
        CodeSearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (header, panel, pills) in _groups)
        {
            bool groupMatch = q.Length > 0 && header.Text.Contains(q, StringComparison.CurrentCultureIgnoreCase);
            int shown = 0;
            foreach (var rb in pills)
            {
                bool show = q.Length == 0 || groupMatch || ((KeyCodes.Entry)rb.Tag).Label.Contains(q, StringComparison.CurrentCultureIgnoreCase);
                rb.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
                if (show) shown++;
            }
            header.Visibility = panel.Visibility = shown > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private KeyActionKind SelectedKind =>
        KindKey.IsChecked == true ? KeyActionKind.Key :
        KindShortcut.IsChecked == true ? KeyActionKind.Shortcut :
        KindMacro.IsChecked == true ? KeyActionKind.Macro :
        KindDisabled.IsChecked == true ? KeyActionKind.Disabled : KeyActionKind.Default;

    private void UpdateKeyPanels()
    {
        var kind = SelectedKind;
        CodePanel.Visibility = kind is KeyActionKind.Key or KeyActionKind.Shortcut ? Visibility.Visible : Visibility.Collapsed;
        ModsPanel.Visibility = kind == KeyActionKind.Shortcut ? Visibility.Visible : Visibility.Collapsed;
        MacroPanel.Visibility = kind == KeyActionKind.Macro ? Visibility.Visible : Visibility.Collapsed;
        UpdateChosen();
        CodeCaption.Text = kind == KeyActionKind.Shortcut
            ? Loc.T("Tasti da tenere premuti (sopra) e tasto finale", "Keys to hold (above) and final key")
            : Loc.T("Tasto da ottenere", "Key to get");

        int def = KeyCodes.Default[_selected];
        string defName = def == KeyCodes.Fn ? "Fn" : KeyCodes.Name(def);
        KeyHelp.Text = kind switch
        {
            KeyActionKind.Default when FnLayer => Loc.T("Con Fn premuto fa quello che fa di fabbrica (per esempio le funzioni multimediali o delle luci stampate sul tasto).",
                                                        "With Fn held it does its factory function (for example the media or lighting function printed on the key)."),
            KeyActionKind.Default => Loc.T($"Funziona come di fabbrica: {defName}.", $"Works as from the factory: {defName}."),
            KeyActionKind.Disabled => Loc.T("Premendolo non succede niente.", "Nothing happens when you press it."),
            KeyActionKind.Macro => Loc.T("Premendolo la D75 scrive da sola la sequenza registrata.", "When pressed, the D75 types the recorded sequence by itself."),
            _ => Loc.T("Le modifiche vengono scritte nella memoria della tastiera: funzionano anche senza Better D75 aperto.",
                       "Changes are written to the keyboard's memory: they work even when Better D75 is closed."),
        };
        UpdateWarning();
    }

    private void UpdateWarning()
    {
        string w = "";
        bool anyFn = KeyLayout.Keys.Any(k => Map.Normal.TryGetValue(k.Index, out var a)
            ? a.Kind == KeyActionKind.Key && a.Code == KeyCodes.Fn
            : KeyCodes.Default[k.Index] == KeyCodes.Fn);
        if (!anyFn)
            w = Loc.T("Attenzione: nessun tasto fa più da Fn, quindi le combinazioni con Fn (luci, multimedia, Fn + tasti qui sopra) non saranno raggiungibili.",
                      "Warning: no key works as Fn any more, so Fn combinations (lighting, media, the Fn layer) will be out of reach.");
        int macroKeys = Map.Normal.Values.Concat(Map.Fn.Values).Where(a => a.Kind == KeyActionKind.Macro).Select(a => a.MacroId).Distinct().Count();
        if (macroKeys > KeyMapEncoder.MaxMacros)
            w += (w.Length > 0 ? "\n" : "") + Loc.T($"Ai tasti sono assegnate {macroKeys} macro diverse: la tastiera ne tiene al massimo {KeyMapEncoder.MaxMacros}, le altre non funzioneranno.",
                                                    $"{macroKeys} different macros are assigned: the keyboard holds at most {KeyMapEncoder.MaxMacros}, the others will not work.");
        KeyWarning.Text = w;
        KeyWarning.Visibility = w.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Builds the action from the editor and stores it, if it is complete.</summary>
    private void ApplyEditor()
    {
        if (_loading || _selected < 0) return;
        var kind = SelectedKind;
        var a = new KeyAction { Kind = kind };
        switch (kind)
        {
            case KeyActionKind.Key:
            case KeyActionKind.Shortcut:
                if (_code is not { } e) return; // wait until a key is chosen
                a.Code = e.Code;
                if (kind == KeyActionKind.Shortcut) a.Mods = CurrentMods;
                // a key that sends what it sends by default is simply "normal"
                if (kind == KeyActionKind.Key && !FnLayer && a.Code == KeyCodes.Default[_selected]) a.Kind = KeyActionKind.Default;
                break;
            case KeyActionKind.Macro:
                if (MacroCombo.SelectedItem is not Macro m) return;
                a.MacroId = m.Id;
                break;
        }
        var old = Map.Get(FnLayer, _selected);
        if (old.Kind == a.Kind && old.Code == a.Code && old.Mods == a.Mods && old.MacroId == a.MacroId) return;
        Map.Set(FnLayer, _selected, a);
        Board.Refresh();
        UpdateWarning();
        _app.KeyMapChanged();
    }

    private void Kind_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        UpdateKeyPanels();
        ApplyEditor();
    }

    private void Mods_Click(object sender, RoutedEventArgs e) { UpdateChosen(); ApplyEditor(); }

    private void MacroCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => ApplyEditor();

    private void MacroNewForKey_Click(object sender, RoutedEventArgs e)
    {
        var m = CreateMacro();
        if (m == null) return;
        MacroCombo.SelectedItem = m;
        StartRecording();
    }

    private void ResetAll_Click(object sender, RoutedEventArgs e)
    {
        var r = MessageBox.Show(Window.GetWindow(this),
            Loc.T("Tutti i tasti (anche con Fn) tornano come di fabbrica, compreso il Ctrl destro. Le macro restano salvate ma non più assegnate.\n\nContinuare?",
                  "Every key (Fn layer included) goes back to its factory function, Right Ctrl included. Macros stay saved but are no longer assigned.\n\nContinue?"),
            "Better D75", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;
        Map.Normal.Clear();
        Map.Fn.Clear();
        SelectKey(_selected);
        _app.KeyMapChanged();
    }

    // ================================================================ write status

    private void UpdateWriteStatus()
    {
        (string text, string brush) = _app.KeyWrite switch
        {
            App.KeyWriteState.Pending or App.KeyWriteState.Writing => (Loc.T("Scrittura nella tastiera…", "Writing to the keyboard…"), "Warn"),
            App.KeyWriteState.Written => (Loc.T("Salvato nella tastiera", "Saved in the keyboard"), "Good"),
            App.KeyWriteState.NoDevice when App.Current.Engine.StreamOnlyReceiver =>
                (Loc.T("Questo ricevitore 2.4 GHz non salva i tasti: verranno scritti quando colleghi il cavo", "This 2.4 GHz receiver cannot store keys: they will be written when you connect the cable"), "Warn"),
            App.KeyWriteState.NoDevice => (Loc.T("Tastiera non collegata: le modifiche verranno scritte quando la colleghi", "Keyboard not connected: changes will be written when you plug it in"), "Warn"),
            App.KeyWriteState.Error => (Loc.T("Scrittura non riuscita: riprova modificando un tasto", "Write failed: change a key to retry"), "Warn"),
            _ => (Map.Written ? Loc.T("Tasti salvati nella tastiera", "Keys saved in the keyboard") : Loc.T("Le modifiche vengono scritte subito nella tastiera", "Changes are written to the keyboard right away"), "Sub"),
        };
        WriteStatus.Text = text;
        WriteDot.Fill = (Brush)FindResource(brush);
    }

    // ================================================================ capture from the D75

    private void Capture_Click(object sender, RoutedEventArgs e)
    {
        if (_capture == Capture.Code) { StopCapture(); return; }
        StopCapture();
        _capture = Capture.Code;
        CaptureButton.Content = Loc.T("Premi un tasto sulla D75…", "Press a key on the D75…");
        Keyboard.Focus(CaptureButton);
    }

    private void OnOutput(int hid, bool down)
    {
        switch (_capture)
        {
            case Capture.Code when down:
                StopCapture();
                SelectCode(hid);
                ApplyEditor();
                break;
            case Capture.Record:
                var m = SelectedMacro;
                if (m == null) { StopCapture(); return; }
                long now = _recordClock.ElapsedMilliseconds;
                if (m.Steps.Count > 0) m.Steps[^1].DelayMs = (int)Math.Clamp(now - _lastStepAt, 20, 0x7FFF);
                _lastStepAt = now;
                m.Steps.Add(new MacroStep { Code = hid, Down = down, DelayMs = 20 });
                RefreshSteps();
                if (m.Steps.Count >= KeyMapEncoder.MaxMacroSteps) StopCapture();
                break;
        }
    }

    private long _lastStepAt;

    /// <summary>While capturing, keys typed on the D75 must not also press buttons in this window.</summary>
    private void SwallowWhileCapturing(object sender, KeyEventArgs e)
    {
        if (_capture != Capture.None) e.Handled = true;
    }

    private void StopCaptureOnDeactivate(object? sender, EventArgs e) => StopCapture();

    private void StopCapture()
    {
        var was = _capture;
        _capture = Capture.None;
        CaptureButton.Content = Loc.T("Premi il tasto…", "Press the key…");
        if (was == Capture.Record)
        {
            _recordClock.Stop();
            var m = SelectedMacro;
            if (m != null)
            {
                TidyRecording(m);
                RefreshSteps();
                MacroChanged(m);
            }
        }
        UpdateRecordButton();
    }

    /// <summary>Drops key releases without a press (e.g. the click that started the recording) and closes keys left pressed.</summary>
    private static void TidyRecording(Macro m)
    {
        var down = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < m.Steps.Count; i++)
        {
            var s = m.Steps[i];
            if (s.Down) down.Add(s.Code);
            else if (!down.Remove(s.Code)) { m.Steps.RemoveAt(i); i--; }
        }
        foreach (int code in down)
            if (m.Steps.Count < KeyMapEncoder.MaxMacroSteps) m.Steps.Add(new MacroStep { Code = code, Down = false, DelayMs = 20 });
    }

    // ================================================================ macros

    private Macro? CreateMacro()
    {
        string? name = NameDialog.Ask(Window.GetWindow(this)!, Loc.T("Nuova macro", "New macro"),
            Loc.T("Nome della macro:", "Macro name:"), Loc.T($"Macro {Map.Macros.Count + 1}", $"Macro {Map.Macros.Count + 1}"),
            n => Map.Macros.Any(x => x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ? Loc.T("Esiste già una macro con questo nome.", "A macro with this name already exists.") : null);
        if (name == null) return null;
        var m = new Macro { Name = name };
        Map.Macros.Add(m);
        MacroList.SelectedItem = m;
        _app.SaveSoon();
        return m;
    }

    private void MacroNew_Click(object sender, RoutedEventArgs e)
    {
        if (CreateMacro() != null) StartRecording();
    }

    private void MacroRename_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m == null) return;
        string? name = NameDialog.Ask(Window.GetWindow(this)!, Loc.T("Rinomina macro", "Rename macro"), Loc.T("Nuovo nome:", "New name:"), m.Name,
            n => Map.Macros.Any(x => x != m && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ? Loc.T("Esiste già una macro con questo nome.", "A macro with this name already exists.") : null);
        if (name == null) return;
        m.Name = name;
        RefreshMacroLists();
        Board.Refresh();
        _app.SaveSoon();
    }

    private void MacroDelete_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m == null) return;
        bool used = Map.Normal.Values.Concat(Map.Fn.Values).Any(a => a.Kind == KeyActionKind.Macro && a.MacroId == m.Id);
        if (used && MessageBox.Show(Window.GetWindow(this),
                Loc.T($"La macro «{m.Name}» è assegnata a uno o più tasti, che torneranno normali. Eliminarla?", $"The macro «{m.Name}» is assigned to one or more keys, which will go back to normal. Delete it?"),
                "Better D75", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        StopCapture();
        foreach (var layer in new[] { Map.Normal, Map.Fn })
            foreach (var k in layer.Where(kv => kv.Value.Kind == KeyActionKind.Macro && kv.Value.MacroId == m.Id).Select(kv => kv.Key).ToList())
                layer.Remove(k);
        Map.Macros.Remove(m);
        if (Map.Macros.Count > 0) MacroList.SelectedIndex = 0;
        SelectKey(_selected);
        if (used) _app.KeyMapChanged(); else _app.SaveSoon();
    }

    private void RefreshMacroLists()
    {
        // ComboBoxes do not watch the Name of their items: refresh the shown text
        var a = MacroList.SelectedItem; var b = MacroCombo.SelectedItem;
        MacroList.Items.Refresh(); MacroCombo.Items.Refresh();
        MacroList.SelectedItem = a; MacroCombo.SelectedItem = b;
    }

    private void MacroList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_capture == Capture.Record) StopCapture();
        UpdateMacroEditor();
    }

    private void UpdateMacroEditor()
    {
        var m = SelectedMacro;
        NoMacroText.Visibility = m == null ? Visibility.Visible : Visibility.Collapsed;
        MacroEditorTop.Visibility = m == null ? Visibility.Collapsed : Visibility.Visible;
        StepList.Visibility = MacroEditorTop.Visibility;
        if (m == null) return;
        _loading = true;
        RepeatSlider.Value = Math.Min(m.Repeat, RepeatSlider.Maximum);
        FixedDelayCheck.IsChecked = m.FixedDelay;
        _loading = false;
        UpdateRepeatText();
        RefreshSteps();
        UpdateRecordButton();
    }

    private void StartRecording()
    {
        var m = SelectedMacro;
        if (m == null) return;
        StopCapture();
        m.Steps.Clear();
        _capture = Capture.Record;
        _recordClock.Restart();
        _lastStepAt = 0;
        Keyboard.Focus(RecordButton);
        RefreshSteps();
        UpdateRecordButton();
    }

    private void Record_Click(object sender, RoutedEventArgs e)
    {
        if (_capture == Capture.Record) StopCapture();
        else StartRecording();
    }

    private void UpdateRecordButton()
    {
        bool rec = _capture == Capture.Record;
        RecordButton.Content = rec ? Loc.T("■ Ferma", "■ Stop") : Loc.T("● Registra", "● Record");
        RecordHint.Text = rec
            ? Loc.T("Sto registrando: scrivi la sequenza sulla D75, poi premi Ferma (o clicca fuori dalla finestra).", "Recording: type the sequence on the D75, then press Stop (or click outside the window).")
            : Loc.T($"Registra di nuovo per sostituire la sequenza. Massimo {KeyMapEncoder.MaxMacroSteps} passi (ogni tasto premuto e rilasciato conta 2).",
                    $"Record again to replace the sequence. Up to {KeyMapEncoder.MaxMacroSteps} steps (each key press and release counts as 2).");
    }

    private void RefreshSteps()
    {
        var m = SelectedMacro;
        if (m == null) { StepList.ItemsSource = null; return; }
        StepList.ItemsSource = m.Steps.Select((s, i) =>
            $"{i + 1,2}.  {(s.Down ? "↓" : "↑")} {KeyCodes.Name(s.Code),-18} {(i == m.Steps.Count - 1 ? "" : (m.FixedDelay ? 20 : s.DelayMs) + " ms")}").ToList();
        if (StepList.Items.Count > 0) StepList.ScrollIntoView(StepList.Items[^1]);
    }

    private void MacroClear_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m == null) return;
        StopCapture();
        m.Steps.Clear();
        RefreshSteps();
        MacroChanged(m);
    }

    private void MacroRemoveStep_Click(object sender, RoutedEventArgs e)
    {
        var m = SelectedMacro;
        if (m == null || StepList.SelectedIndex < 0 || StepList.SelectedIndex >= m.Steps.Count) return;
        int i = StepList.SelectedIndex;
        m.Steps.RemoveAt(i);
        RefreshSteps();
        StepList.SelectedIndex = Math.Min(i, m.Steps.Count - 1);
        MacroChanged(m);
    }

    private void Repeat_Changed(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || SelectedMacro is not { } m) return;
        m.Repeat = (int)RepeatSlider.Value;
        UpdateRepeatText();
        MacroChanged(m);
    }

    private void UpdateRepeatText()
    {
        int n = (int)RepeatSlider.Value;
        RepeatText.Text = n == 1 ? Loc.T("1 volta", "once") : Loc.T($"{n} volte", $"{n} times");
    }

    private void FixedDelay_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedMacro is not { } m) return;
        m.FixedDelay = FixedDelayCheck.IsChecked == true;
        RefreshSteps();
        MacroChanged(m);
    }

    /// <summary>Macros live in the keyboard only while a key uses them.</summary>
    private void MacroChanged(Macro m)
    {
        bool used = Map.Normal.Values.Concat(Map.Fn.Values).Any(a => a.Kind == KeyActionKind.Macro && a.MacroId == m.Id);
        if (used) _app.KeyMapChanged(); else _app.SaveSoon();
        Board.Refresh();
    }
}
