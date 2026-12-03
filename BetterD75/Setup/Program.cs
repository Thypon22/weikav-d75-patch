using System;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace BetterD75.Setup;

/// <summary>
/// Per-user installer: copies BetterD75.exe to %LOCALAPPDATA%\Programs\Better D75, adds Start menu (and optionally desktop)
/// shortcuts and an entry in Windows' installed apps. No administrator rights. Settings in %APPDATA%\BetterD75 are kept,
/// so running a newer setup simply updates the app. Uninstalling is done by BetterD75.exe --uninstall.
/// </summary>
internal static class Program
{
    public const string AppName = "Better D75";
    public const string ExeName = "BetterD75.exe";
    public const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BetterD75";
    public const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static readonly bool It = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it";
    public static string T(string it, string en) => It ? it : en;

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static string DefaultFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", AppName);

    /// <summary>Folder of an existing installation, if any (so an update goes to the same place).</summary>
    public static string InstalledFolder()
    {
        using var k = Registry.CurrentUser.OpenSubKey(UninstallKey);
        return k?.GetValue("InstallLocation") as string;
    }

    [STAThread]
    private static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        bool silent = args.Any(a => a.Equals("/silent", StringComparison.OrdinalIgnoreCase) || a.Equals("--silent", StringComparison.OrdinalIgnoreCase));
        bool relaunch = args.Any(a => a.Equals("/relaunch", StringComparison.OrdinalIgnoreCase));
        if (silent)
        {
            // used by the in-app updater: same folder, shortcuts kept, then start the new version
            string installed = InstalledFolder();
            bool desktop = File.Exists(Installer.DesktopShortcut);
            try
            {
                string exe = Installer.Install(installed ?? DefaultFolder, desktop, autoStart: null, _ => { });
                if (relaunch) Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;
                if (relaunch)
                    MessageBox.Show(T("Aggiornamento di Better D75 non riuscito: ", "Better D75 update failed: ") + ex.Message,
                        AppName, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            return;
        }
        Application.Run(new SetupForm());
    }
}

internal static class Installer
{
    public static string StartMenuShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Program.AppName + ".lnk");
    public static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Program.AppName + ".lnk");

    /// <param name="autoStart">true/false to set or clear "start with Windows", null to leave it as it is.</param>
    public static string Install(string folder, bool desktopShortcut, bool? autoStart, Action<string> status)
    {
        status(Program.T("Chiusura di Better D75…", "Closing Better D75…"));
        CloseRunningApp();

        status(Program.T("Copia dei file…", "Copying files…"));
        Directory.CreateDirectory(folder);
        string exe = Path.Combine(folder, Program.ExeName);
        string tmp = exe + ".new";
        using (var src = Assembly.GetExecutingAssembly().GetManifestResourceStream(Program.ExeName))
        {
            if (src == null) throw new InvalidOperationException("Setup is damaged: the program is missing.");
            using var dst = File.Create(tmp);
            src.CopyTo(dst);
        }
        // the old exe may stay locked for a moment after its process ends
        for (int attempt = 0; ; attempt++)
        {
            try { if (File.Exists(exe)) File.Delete(exe); File.Move(tmp, exe); break; }
            catch (IOException) when (attempt < 20) { Thread.Sleep(250); }
            catch (UnauthorizedAccessException) when (attempt < 20) { Thread.Sleep(250); }
        }

        status(Program.T("Collegamenti…", "Shortcuts…"));
        CreateShortcut(StartMenuShortcut, exe, folder);
        if (desktopShortcut) CreateShortcut(DesktopShortcut, exe, folder);
        else if (File.Exists(DesktopShortcut)) { try { File.Delete(DesktopShortcut); } catch { } }

        status(Program.T("Registrazione…", "Registering…"));
        using (var k = Registry.CurrentUser.CreateSubKey(Program.UninstallKey))
        {
            k.SetValue("DisplayName", Program.AppName);
            k.SetValue("DisplayVersion", Program.Version);
            k.SetValue("Publisher", Program.T("Better D75 (non ufficiale)", "Better D75 (unofficial)"));
            k.SetValue("DisplayIcon", exe);
            k.SetValue("InstallLocation", folder);
            k.SetValue("UninstallString", $"\"{exe}\" --uninstall");
            k.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall --quiet");
            k.SetValue("URLInfoAbout", "https://github.com/Thypon22/weikav-d75-patch");
            k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
            k.SetValue("EstimatedSize", (int)(new FileInfo(exe).Length / 1024), RegistryValueKind.DWord);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        }

        using (var run = Registry.CurrentUser.CreateSubKey(Program.RunKey))
        {
            if (autoStart == true) run.SetValue("BetterD75", $"\"{exe}\" --tray");
            else if (autoStart == false) run.DeleteValue("BetterD75", false);
            else if (run.GetValue("BetterD75") != null) run.SetValue("BetterD75", $"\"{exe}\" --tray"); // keep it, pointing at the new copy
        }
        return exe;
    }

    /// <summary>Asks a running Better D75 to quit (it leaves the keyboard on its stored lighting), then forces it.</summary>
    private static void CloseRunningApp()
    {
        var procs = Process.GetProcessesByName("BetterD75");
        if (procs.Length == 0) return;
        try { using var ev = EventWaitHandle.OpenExisting("BetterD75.Exit"); ev.Set(); } catch { /* older versions */ }
        foreach (var p in procs)
        {
            try
            {
                if (!p.WaitForExit(6000)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    private static void CreateShortcut(string path, string target, string workingDir)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var type = Type.GetTypeFromProgID("WScript.Shell");
        dynamic shell = Activator.CreateInstance(type);
        try
        {
            dynamic lnk = shell.CreateShortcut(path);
            lnk.TargetPath = target;
            lnk.WorkingDirectory = workingDir;
            lnk.IconLocation = target + ",0";
            lnk.Description = Program.T("Illuminazione e tasti della Weikav D75", "Lighting and keys for the Weikav D75");
            lnk.Save();
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(lnk);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
    }
}

internal sealed class SetupForm : Form
{
    private static readonly Color Bg = Color.FromArgb(0x0E, 0x0E, 0x12), Panel = Color.FromArgb(0x1E, 0x1E, 0x26),
        Text1 = Color.FromArgb(0xEC, 0xEC, 0xF3), Sub = Color.FromArgb(0x98, 0x98, 0xAC), Accent = Color.FromArgb(0x7C, 0x3A, 0xED);

    private readonly TextBox _folder;
    private readonly CheckBox _desktop, _autoStart, _launch;
    private readonly Button _install, _cancel, _browse;
    private readonly Label _status;
    private bool _done;
    private string _exe;

    public SetupForm()
    {
        bool update = Program.InstalledFolder() != null;
        Text = Program.T("Installazione di Better D75 ", "Better D75 Setup ") + Program.Version;
        Font = new Font("Segoe UI", 9.75f);
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96, 96);
        BackColor = Bg; ForeColor = Text1;
        FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoSize = true; AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(24);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

        var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

        // header: logo + title
        var header = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0, 0, 0, 14) };
        var logo = new PictureBox { Size = new Size(56, 56), SizeMode = PictureBoxSizeMode.Zoom, Margin = new Padding(0, 0, 14, 0) };
        try { logo.Image = Image.FromStream(Assembly.GetExecutingAssembly().GetManifestResourceStream("BetterD75.png")); } catch { }
        var titles = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        titles.Controls.Add(new Label { Text = "Better D75", AutoSize = true, Font = new Font("Segoe UI Semibold", 18f), Margin = new Padding(0, 2, 0, 0) });
        titles.Controls.Add(new Label
        {
            Text = (update ? Program.T("Aggiornamento alla versione ", "Update to version ") : Program.T("Versione ", "Version ")) + Program.Version,
            AutoSize = true, ForeColor = Sub, Margin = new Padding(2, 0, 0, 0)
        });
        header.Controls.Add(logo); header.Controls.Add(titles);
        root.Controls.Add(header);

        root.Controls.Add(new Label
        {
            Text = Program.T(
                "Illuminazione avanzata, mappatura dei tasti e macro per la tastiera Weikav D75.\nViene installato solo per il tuo utente: non servono permessi di amministratore.",
                "Advanced lighting, key mapping and macros for the Weikav D75 keyboard.\nIt is installed for your user only: no administrator rights needed."),
            AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Sub, Margin = new Padding(0, 0, 0, 16)
        });

        root.Controls.Add(new Label { Text = Program.T("Cartella di installazione", "Install folder"), AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var folderRow = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 14) };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _folder = new TextBox { Text = Program.InstalledFolder() ?? Program.DefaultFolder, Width = 420, Dock = DockStyle.Fill, BackColor = Panel, ForeColor = Text1, BorderStyle = BorderStyle.FixedSingle, Margin = new Padding(0, 2, 8, 0) };
        _browse = MakeButton(Program.T("Sfoglia…", "Browse…"), false);
        _browse.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = _folder.Text, Description = Program.T("Dove installare Better D75", "Where to install Better D75") };
            if (d.ShowDialog(this) == DialogResult.OK)
                _folder.Text = d.SelectedPath.EndsWith(Program.AppName, StringComparison.OrdinalIgnoreCase) ? d.SelectedPath : Path.Combine(d.SelectedPath, Program.AppName);
        };
        folderRow.Controls.Add(_folder, 0, 0); folderRow.Controls.Add(_browse, 1, 0);
        root.Controls.Add(folderRow);

        bool autoStartNow;
        using (var run = Registry.CurrentUser.OpenSubKey(Program.RunKey)) autoStartNow = run?.GetValue("BetterD75") != null;
        _desktop = MakeCheck(Program.T("Crea un collegamento sul desktop", "Create a desktop shortcut"), !update || File.Exists(Installer.DesktopShortcut));
        _autoStart = MakeCheck(Program.T("Avvia Better D75 insieme a Windows (parte nascosto, vicino all'orologio)", "Start Better D75 with Windows (hidden, next to the clock)"), !update || autoStartNow);
        _launch = MakeCheck(Program.T("Apri Better D75 al termine", "Open Better D75 when done"), true);
        root.Controls.Add(_desktop); root.Controls.Add(_autoStart); root.Controls.Add(_launch);

        root.Controls.Add(new Label
        {
            Text = Program.T(
                "Se il software originale «D75 Keyboard» è aperto, chiudilo: entrambi controllerebbero le luci.",
                "If the vendor «D75 Keyboard» app is open, close it: both would control the lighting."),
            AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Sub, Margin = new Padding(0, 12, 0, 0)
        });

        _status = new Label { AutoSize = true, MaximumSize = new Size(520, 0), ForeColor = Sub, Margin = new Padding(0, 16, 0, 0), Text = " " };
        root.Controls.Add(_status);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 12, 0, 0) };
        _install = MakeButton(update ? Program.T("Aggiorna", "Update") : Program.T("Installa", "Install"), true);
        _cancel = MakeButton(Program.T("Annulla", "Cancel"), false);
        _install.Click += (_, _) => DoInstall();
        _cancel.Click += (_, _) => Close();
        buttons.Controls.Add(_install); buttons.Controls.Add(_cancel);
        root.Controls.Add(buttons);

        Controls.Add(root);
        AcceptButton = _install; CancelButton = _cancel;
        Shown += (_, _) => { _install.Focus(); _folder.SelectionLength = 0; };
    }

    private CheckBox MakeCheck(string text, bool on) =>
        new() { Text = text, Checked = on, AutoSize = true, ForeColor = Text1, Margin = new Padding(0, 3, 0, 3) };

    private Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text, AutoSize = true, MinimumSize = new Size(110, 34), FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Accent : Panel, ForeColor = Text1, Margin = new Padding(8, 0, 0, 0), Cursor = Cursors.Hand,
        };
        b.FlatAppearance.BorderColor = primary ? Accent : Color.FromArgb(0x2C, 0x2C, 0x38);
        return b;
    }

    private void DoInstall()
    {
        if (_done)
        {
            if (_launch.Checked && _exe != null) { try { Process.Start(new ProcessStartInfo(_exe) { UseShellExecute = true }); } catch { } }
            Close();
            return;
        }
        string folder = _folder.Text.Trim();
        if (folder.Length == 0 || !Path.IsPathRooted(folder))
        {
            MessageBox.Show(this, Program.T("Scegli una cartella valida.", "Choose a valid folder."), Text);
            return;
        }
        foreach (Control c in new Control[] { _install, _cancel, _browse, _folder, _desktop, _autoStart }) c.Enabled = false;
        UseWaitCursor = true;
        bool desktop = _desktop.Checked, autoStart = _autoStart.Checked;
        var worker = new Thread(() =>
        {
            try
            {
                string exe = Installer.Install(folder, desktop, autoStart, s => BeginInvoke(new Action(() => _status.Text = s)));
                BeginInvoke(new Action(() => Finished(exe, null)));
            }
            catch (Exception ex) { BeginInvoke(new Action(() => Finished(null, ex))); }
        }) { IsBackground = true };
        worker.Start();
    }

    private void Finished(string exe, Exception error)
    {
        UseWaitCursor = false;
        if (error != null)
        {
            _status.Text = Program.T("Installazione non riuscita: ", "Setup failed: ") + error.Message;
            _status.ForeColor = Color.FromArgb(0xFB, 0xBF, 0x24);
            foreach (Control c in new Control[] { _install, _cancel, _browse, _folder, _desktop, _autoStart }) c.Enabled = true;
            return;
        }
        _done = true;
        _exe = exe;
        _status.Text = Program.T(
            "Fatto. Trovi Better D75 nel menu Start. Per disinstallarlo: Impostazioni di Windows → App installate.",
            "Done. Better D75 is in the Start menu. To uninstall it: Windows Settings → Installed apps.");
        _status.ForeColor = Color.FromArgb(0x34, 0xD3, 0x99);
        _install.Text = Program.T("Fine", "Finish");
        _install.Enabled = true;
        _install.Focus();
    }
}
