using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using BetterD75.UI;

namespace BetterD75;

/// <summary>
/// "BetterD75.exe --uninstall", started from Windows' installed apps list (the setup registers it there).
/// Removes what the setup created; the settings folder only if the user asks.
/// </summary>
internal static class Uninstaller
{
    public const string ExitEventName = "BetterD75.Exit";
    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\BetterD75";
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string AppName = "Better D75";

    public static void Run(bool quiet)
    {
        Loc.Set("");
        if (!quiet && MessageBox.Show(
                Loc.T("Vuoi disinstallare Better D75?\n\nLa tastiera continuerà a funzionare: tasti, macro e luci salvate restano al suo interno.",
                      "Uninstall Better D75?\n\nThe keyboard keeps working: keys, macros and stored lighting stay inside it."),
                "Better D75", MessageBoxButton.YesNo, MessageBoxImage.Question) != MessageBoxResult.Yes)
            return;

        CloseOtherInstances();

        bool removeSettings = !quiet && MessageBox.Show(
            Loc.T("Eliminare anche impostazioni e profili?\n\nRispondi No se pensi di reinstallarlo: li ritroverai.",
                  "Also delete settings and profiles?\n\nAnswer No if you may install it again: you will find them there."),
            "Better D75", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;

        string? folder = null;
        try
        {
            using (var k = Registry.CurrentUser.OpenSubKey(UninstallKey)) folder = k?.GetValue("InstallLocation") as string;
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false);
        }
        catch { }
        try { using var run = Registry.CurrentUser.OpenSubKey(RunKey, true); run?.DeleteValue("BetterD75", false); } catch { }

        foreach (var lnk in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName + ".lnk"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk"),
                 })
            try { if (File.Exists(lnk)) File.Delete(lnk); } catch { }

        if (removeSettings) try { Directory.Delete(Lighting.AppConfig.Folder, true); } catch { }

        // remove this exe once it has exited: only the exe itself, and the folder only if it is then empty
        string? exe = Environment.ProcessPath;
        string? exeDir = exe != null ? Path.GetDirectoryName(exe) : null;
        if (exe != null && exeDir != null && (folder == null || string.Equals(Path.GetFullPath(folder).TrimEnd('\\'), exeDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                Process.Start(new ProcessStartInfo("cmd.exe", $"/c ping 127.0.0.1 -n 3 >nul & del /f /q \"{exe}\" & rmdir /q \"{exeDir}\"")
                {
                    CreateNoWindow = true, UseShellExecute = false, WindowStyle = ProcessWindowStyle.Hidden,
                });
            }
            catch { }
        }

        if (!quiet)
            MessageBox.Show(Loc.T("Better D75 è stato disinstallato.", "Better D75 has been uninstalled."), "Better D75",
                MessageBoxButton.OK, MessageBoxImage.Information);
    }

    /// <summary>Asks a running Better D75 to quit (it leaves the keyboard on its stored lighting), then forces it.</summary>
    private static void CloseOtherInstances()
    {
        try { using var ev = EventWaitHandle.OpenExisting(ExitEventName); ev.Set(); } catch { }
        int me = Environment.ProcessId;
        foreach (var p in Process.GetProcessesByName("BetterD75"))
        {
            try
            {
                if (p.Id == me) continue;
                if (!p.WaitForExit(6000)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }
}
