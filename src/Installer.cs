using System;
using System.Collections.Generic;
using System.Linq;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Accessibility;
using Microsoft.Win32;

namespace TaskAlert
{
    static class Installer
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\TaskAlert";
        public const string RunName = "TaskAlert";

        public static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "TaskAlert"); } }
        public static string ExePath { get { return Path.Combine(Dir, "TaskAlert.exe"); } }
        static string ShortcutPath { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "TaskAlert.lnk"); } }

        public static bool IsInstalledCopy()
        {
            try { return string.Equals(Path.GetFullPath(Application.ExecutablePath), Path.GetFullPath(ExePath), StringComparison.OrdinalIgnoreCase); }
            catch { return false; }
        }

        // Fresh install, update, reinstall of the same version, or replacing a newer version: each gets its own wording.
        public static void OfferInstall(bool quiet)
        {
            string installed = null;
            try { if (File.Exists(ExePath)) installed = FileVersionInfo.GetVersionInfo(ExePath).ProductVersion; } catch { }
            string kind, msg;
            if (installed == null)
            {
                kind = "installed";
                msg = "Install TaskAlert " + Program.Version + "?\n\n" +
                      "It puts a little pet by your clock for each Claude session and each ChatGPT task.\n" +
                      "Yellow means working, red means it needs you, and green means done.\n\n" +
                      "It installs just for you, needs no admin rights, and starts with Windows.\n" +
                      "You can remove it at any time in Windows under Settings > Apps, or in TaskAlert under Settings > General.\n\n" +
                      "TaskAlert is an independent project; it is not made, endorsed or supported by Anthropic or OpenAI.";
            }
            else if (installed == Program.Version)
            {
                kind = "reinstalled";
                msg = "TaskAlert " + Program.Version + " is already installed.\n\nReinstall it? Your settings and pets are kept.";
            }
            else if (CompareVersions(installed, Program.Version) > 0)
            {
                kind = "updated";
                msg = "A newer TaskAlert (" + installed + ") is already installed.\n\n" +
                      "Replace it with version " + Program.Version + "? Your settings and pets are kept.";
            }
            else
            {
                kind = "updated";
                msg = "Update TaskAlert from " + installed + " to " + Program.Version + "?\n\n" +
                      "Your settings and pets are kept, and it restarts on its own.";
            }
            if (!quiet && MessageBox.Show(msg, "TaskAlert", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            bool startup = false;   // an update leaves "Start with Windows" as it was
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) startup = k != null && k.GetValue(RunName) != null; } catch { startup = true; }
            Form progress = quiet ? null : ShowProgress(kind == "installed" ? "Installing TaskAlert..." : "Updating TaskAlert...");
            try
            {
                QuitRunning();
                Directory.CreateDirectory(Dir);
                CopyWithRetry(Application.ExecutablePath, ExePath);
            }
            catch (Exception ex)
            {
                Environment.ExitCode = 1;   // for winget, which installs without windows
                if (progress != null) progress.Close();
                if (!quiet) MessageBox.Show("TaskAlert couldn't be installed:\n\n" + ex.Message, "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            List<string> late = Register(kind == "installed" || startup);
            try { Process.Start(ExePath, "/" + kind); } catch { }
            if (progress != null) progress.Close();
            if (late.Count > 0 && !quiet)
                MessageBox.Show("TaskAlert is installed and running, but these steps didn't finish in time:\n\n- " +
                    string.Join("\n- ", late.ToArray()) + "\n\n" +
                    "Security software sometimes holds up new programs while it checks them. Windows may still finish them " +
                    "on its own; if not, reinstall later, or turn on Start with Windows in TaskAlert's Settings > General.",
                    "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // Runs a step on its own thread and gives up waiting after a while, so the installer never hangs
        // (security software can hold a new program's registry writes while it checks it).
        public static bool InTime(int ms, ThreadStart step)
        {
            Exception error = null;
            Thread t = new Thread(delegate () { try { step(); } catch (Exception ex) { error = ex; } });
            t.IsBackground = true;
            t.SetApartmentState(ApartmentState.STA);   // the Start menu shortcut uses a COM object
            t.Start();
            DateTime until = DateTime.Now.AddMilliseconds(ms);
            bool done;
            while (!(done = t.Join(100)) && DateTime.Now < until) Application.DoEvents();   // keeps the progress window painted
            if (!done) Log.Write("install: a step took longer than " + (ms / 1000) + " s");
            else if (error != null) Log.Write("install: " + Log.Why(error));
            return done && error == null;
        }

        static int CompareVersions(string a, string b)
        {
            Version va, vb;
            if (Version.TryParse(a.Contains(".") ? a : a + ".0", out va) && Version.TryParse(b.Contains(".") ? b : b + ".0", out vb)) return va.CompareTo(vb);
            return string.CompareOrdinal(a, b);
        }

        // A small "Installing..." window, so a slow install (security software checking the new exe) doesn't look stuck.
        static Form ShowProgress(string text)
        {
            try
            {
                Form f = new Form();
                f.Text = "TaskAlert";
                f.FormBorderStyle = FormBorderStyle.FixedDialog;
                f.ControlBox = false;
                f.StartPosition = FormStartPosition.CenterScreen;
                f.ShowInTaskbar = true;
                f.TopMost = true;   // stays in front for the few seconds it's up
                f.Font = SystemFonts.MessageBoxFont;
                try { f.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
                // Size the window from the text itself, so it fits at any display scaling.
                string body = text + "\n\nThis can take a few seconds while Windows checks it.";
                int pad;
                using (Graphics g = f.CreateGraphics()) pad = (int)(18 * g.DpiX / 96f);
                Size textSize = TextRenderer.MeasureText(body, f.Font, new Size(pad * 22, 0), TextFormatFlags.WordBreak);
                Label l = new Label();
                l.Text = body;
                l.AutoSize = false;
                l.Location = new Point(pad, pad);
                l.Size = new Size(textSize.Width + pad, textSize.Height + pad / 2);
                f.Controls.Add(l);
                f.ClientSize = new Size(l.Width + pad * 2, l.Height + pad * 2);
                f.Show();
                Application.DoEvents();
                return f;
            }
            catch { return null; }
        }

        static void CopyWithRetry(string from, string to)
        {
            for (int i = 0; ; i++)
            {
                try { File.Copy(from, to, true); return; }
                catch (IOException) { if (i >= 20) throw; Thread.Sleep(250); }
            }
        }

        // Returns the steps that didn't finish in time. Startup goes last: it's the step security software watches.
        static List<string> Register(bool startup)
        {
            List<string> late = new List<string>();
            if (!InTime(8000, WriteUninstallEntry)) late.Add("the entry in Settings > Apps");
            if (!InTime(8000, MakeShortcut)) late.Add("the Start menu shortcut");
            if (startup && !InTime(15000, delegate ()
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                    k.SetValue(RunName, "\"" + ExePath + "\"");
            })) late.Add("starting with Windows");
            return late;
        }

        static void WriteUninstallEntry()
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                k.SetValue("DisplayName", "TaskAlert");
                k.SetValue("DisplayVersion", Program.Version);
                k.SetValue("Publisher", "TaskAlert (unofficial)");
                k.SetValue("DisplayIcon", ExePath);
                k.SetValue("InstallLocation", Dir);
                k.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
                k.SetValue("UninstallString", "\"" + ExePath + "\" /uninstall");
                k.SetValue("QuietUninstallString", "\"" + ExePath + "\" /uninstall /quiet");
                k.SetValue("NoModify", 1, RegistryValueKind.DWord);
                k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                k.SetValue("EstimatedSize", (int)Math.Max(1, new FileInfo(ExePath).Length / 1024), RegistryValueKind.DWord);
            }
        }

        public static void EnsureShortcut()
        {
            if (!File.Exists(ShortcutPath)) InTime(8000, MakeShortcut);
        }

        static void MakeShortcut()
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object sc = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { ShortcutPath });
                Type st = sc.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, sc, new object[] { ExePath });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, sc, new object[] { Dir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, sc, new object[] { "Tray pets that show what each Claude session and ChatGPT task is doing" });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, sc, new object[] { ExePath + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, sc, null);
                Marshal.FinalReleaseComObject(sc);
                Marshal.FinalReleaseComObject(shell);
            }
            catch { }
        }

        // Asks a running copy to close cleanly and waits for it; stops it if it doesn't answer (older versions).
        public static void QuitRunning()
        {
            EventWaitHandle q;
            try { if (EventWaitHandle.TryOpenExisting(Program.QuitEventName, out q)) { q.Set(); q.Dispose(); } } catch (UnauthorizedAccessException) { }
            int me = Process.GetCurrentProcess().Id;
            DateTime until = DateTime.Now.AddSeconds(5);
            while (DateTime.Now < until)
            {
                bool any = false;
                foreach (Process p in Process.GetProcessesByName("TaskAlert")) { if (p.Id != me) any = true; p.Dispose(); }
                if (!any) return;
                Thread.Sleep(200);
                Application.DoEvents();
            }
            foreach (Process p in Process.GetProcessesByName("TaskAlert"))
            {
                try { if (p.Id != me) { p.Kill(); p.WaitForExit(3000); } } catch { }
                p.Dispose();
            }
        }

        public static void Uninstall(bool quiet)
        {
            bool registered = false;
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(UninstallKey)) registered = k != null; } catch { }
            if (!File.Exists(ExePath) && !registered)
            {
                if (!quiet) MessageBox.Show("TaskAlert isn't installed on this PC.", "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!quiet && MessageBox.Show("Uninstall TaskAlert?\n\n" +
                    "This removes the app, its pets, its settings, its Start menu shortcut and its startup entry.\n" +
                    "Your Claude sessions and ChatGPT tasks aren't affected.", "TaskAlert",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            QuitRunning();
            InTime(8000, delegate () { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey, true)) { if (k != null) k.DeleteValue(RunName, false); } });
            InTime(8000, delegate () { Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, false); });
            try { if (File.Exists(ShortcutPath)) File.Delete(ShortcutPath); } catch { }
            try { if (Directory.Exists(Settings.Dir)) Directory.Delete(Settings.Dir, true); } catch { }
            if (!quiet) MessageBox.Show(Directory.Exists(Settings.Dir) ? "TaskAlert has been uninstalled, but its settings folder couldn't be deleted. You can delete it yourself:\n\n" + Settings.Dir : "TaskAlert has been uninstalled.", "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Information);
            // The running exe can't delete itself: a hidden cmd removes the folder a moment after this exits
            // (started after the message above, so the exe isn't still open when it runs).
            try
            {
                if (Directory.Exists(Dir))
                {
                    ProcessStartInfo psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"),
                        "/c ping 127.0.0.1 -n 3 > nul & rmdir /s /q \"" + Dir + "\"");
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WorkingDirectory = Environment.SystemDirectory;   // so ping is Windows' own
                    Process.Start(psi);
                }
            }
            catch { }
        }

        // Windows 10 hides new tray icons behind the ^ arrow. This turns on "Always show all icons"
        // and restarts Explorer so it takes effect. (Windows 11 has no such switch.)
        public static bool IsWindows10()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    int build;
                    return k != null && int.TryParse(k.GetValue("CurrentBuildNumber") as string, out build) && build < 22000;
                }
            }
            catch { return false; }
        }

        public static bool AllIconsShown()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer"))
                {
                    object v = k == null ? null : k.GetValue("EnableAutoTray");
                    return v is int && (int)v == 0;
                }
            }
            catch { return false; }
        }

        public static void ShowAllIcons()
        {
            if (MessageBox.Show("Windows hides new tray icons behind the ^ arrow, so new pets can end up there.\n\n" +
                    "Turn on Windows' \"Always show all icons in the notification area\"?\n" +
                    "This shows every app's tray icon, and restarts Explorer so it takes effect: the taskbar " +
                    "blinks for a moment and open folder windows close.", "TaskAlert",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer"))
                    k.SetValue("EnableAutoTray", 0, RegistryValueKind.DWord);
                foreach (Process p in Process.GetProcessesByName("explorer")) { try { p.Kill(); p.WaitForExit(5000); } catch { } p.Dispose(); }
                Thread.Sleep(1500);
                if (Process.GetProcessesByName("explorer").Length == 0) Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"));
            }
            catch (Exception ex)
            {
                MessageBox.Show("Couldn't change the setting:\n\n" + ex.Message, "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
