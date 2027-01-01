// TaskAlert - a tray pet for each Claude session and each ChatGPT task or chat (Windows).
//   Yellow = it's working
//   Red    = it needs you: a question or an approval
//   Green  = it's done
//   Black  = the apps are closed
// Claude's sessions are read from its window, through the interface Windows has for screen readers, and from Claude
// Code's session logs. ChatGPT's tasks are read from the logs its desktop app keeps (see ChatGptLogs.cs), its chats from the list in its window (ChatGptWindow.cs).
// Button names and row statuses live in settings.ini, so they can be updated without rebuilding if Claude changes.
//
// Written for the C# 5 compiler that ships with Windows (.NET Framework 4.x); see build.ps1.
// Unofficial: not made by or affiliated with Anthropic or OpenAI.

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

// Without this, .NET runs the app the way .NET 4.0 did: no accessibility fixes, and no paths over 260 characters.
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
[assembly: AssemblyTitle("TaskAlert")]
[assembly: AssemblyProduct("TaskAlert")]
[assembly: AssemblyDescription("Tray pets for Claude sessions and ChatGPT tasks. Unofficial; not made or endorsed by Anthropic or OpenAI.")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Retch, all rights reserved. Claude is a trademark of Anthropic, PBC. ChatGPT is a trademark of OpenAI.")]
[assembly: AssemblyVersion("1.6.1.0")]
[assembly: AssemblyFileVersion("1.6.1.0")]
[assembly: AssemblyInformationalVersion("1.6.1")]
// The Windows functions this app calls only ever come from the Windows folder, not from the folder the exe is in. (Windows
// and .NET load more by themselves, so unpack a download into a new folder.)
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]

namespace TaskAlert
{
    static class Program
    {
        public const string Version = "1.6.1";
        public const string QuitEventName = "Local\\TaskAlertQuit";
        public const string HelloEventName = "Local\\TaskAlertHello";
        public const string MutexName = "Local\\TaskAlertDesktopTray";

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int GetCurrentPackageFullName(ref int length, StringBuilder name);

        static bool InPackage()
        {
            try { int len = 0; return GetCurrentPackageFullName(ref len, null) != 15700; }   // 15700 = no package
            catch { return false; }   // Windows 7: no packages at all
        }

        // Started from inside a packaged app (the Claude app runs Claude Code sessions that way), Windows can
        // quietly redirect what we write under AppData\Local into that app's own folder
        // (AppData\Local\Packages\<app>\LocalCache\Local), even though the process has no package of its own.
        // Settings and pets would then come from a stale private copy. Test it with a small file.
        static bool Redirected()
        {
            try
            {
                string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                string dir = Path.Combine(local, "TaskAlert");
                string name = "probe-" + Guid.NewGuid().ToString("N") + ".tmp";
                Directory.CreateDirectory(dir);
                File.WriteAllText(Path.Combine(dir, name), "");
                bool moved = false;
                string packages = Path.Combine(local, "Packages");
                if (Directory.Exists(packages))
                    foreach (string d in Directory.GetDirectories(packages))
                        if (File.Exists(Path.Combine(d, "LocalCache", "Local", "TaskAlert", name))) { moved = true; break; }
                File.Delete(Path.Combine(dir, name));
                return moved;
            }
            catch { return false; }
        }

        // Windows Management starts the new process itself, so it doesn't inherit the container.
        static bool RelaunchOutside(string[] args)
        {
            try
            {
                StringBuilder cmd = new StringBuilder("\"" + Application.ExecutablePath + "\"");
                foreach (string a in args) if (System.Text.RegularExpressions.Regex.IsMatch(a, "^[/-][A-Za-z]+$")) cmd.Append(" " + a);
                cmd.Append(" /outside");
                using (System.Management.ManagementClass mc = new System.Management.ManagementClass("Win32_Process"))
                {
                    object rc = mc.InvokeMethod("Create", new object[] { cmd.ToString(), null, null, null });
                    return Convert.ToUInt32(rc) == 0;
                }
            }
            catch { return false; }
        }

        [STAThread]
        static void Main(string[] args)
        {
            // No text, however odd, may keep a search busy for longer than this.
            AppDomain.CurrentDomain.SetData("REGEX_DEFAULT_MATCH_TIMEOUT", TimeSpan.FromSeconds(3));
            string cmd = args.Length > 0 ? args[0].TrimStart('/', '-').ToLowerInvariant() : "";
            bool quiet = Array.Exists(args, delegate (string a) { return a.TrimStart('/', '-').ToLowerInvariant() == "quiet"; });
            // Tell Windows we handle display scaling. Without this, at 125% / 150% Windows asks for a 16 px
            // icon and stretches it, which blurs the pixel pets; with it, we draw at the tray's real size.
            try { Native.SetProcessDPIAware(); } catch { }
            // One thing going wrong in a menu or timer mustn't stop the pets, or show .NET's error window.
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate (object o, ThreadExceptionEventArgs e) { Log.Trouble("error: " + e.Exception.GetType().Name); };
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            // "TaskAlert.exe /quit" asks a running copy to close cleanly (so it removes its tray icons).
            // The deck plugin asks for the key to deck.json (see DeckSeal.cs).
            if (cmd == "deckkey") { Console.Out.Write(args.Length > 1 ? DeckSeal.Key(args[1]) : ""); Console.Out.Flush(); return; }
            if (cmd == "quit") { Installer.QuitRunning(); return; }
            if (cmd == "uninstall") { Installer.Uninstall(quiet); return; }
            // Run from anywhere else (e.g. Downloads): offer to install. "/portable" skips that.
            if (cmd != "portable" && !Installer.IsInstalledCopy())
            {
                Installer.OfferInstall(quiet || cmd == "install");
                return;
            }

            // Started by the Claude app (a Claude session installing or updating it): Windows runs it inside Claude's
            // app container, where its settings and pet list are a private copy. Start again outside it instead.
            if (!Array.Exists(args, delegate (string a) { return a.TrimStart('/', '-').ToLowerInvariant() == "outside"; }) && (InPackage() || Redirected()) && RelaunchOutside(args)) return;

            // An install run from inside Claude's app container puts the Start menu shortcut in Claude's private copy
            // of the Start menu; out here, add it where you can see it.
            if (Installer.IsInstalledCopy()) Installer.EnsureShortcut();

            // The installer starts the installed copy with /installed, /updated or /reinstalled so it can say so.
            string welcome = (cmd == "installed" || cmd == "updated" || cmd == "reinstalled") ? cmd : "";
            bool created;
            Mutex m;
            try { m = new Mutex(true, MutexName, out created); }
            catch (UnauthorizedAccessException) { return; }   // already running, as administrator
            using (m)
            {
                if (!created)
                {
                    // Already running (e.g. opened again from the Start menu): ask that copy to say where it is.
                    EventWaitHandle hello;
                    try { if (EventWaitHandle.TryOpenExisting(HelloEventName, out hello)) { hello.Set(); hello.Dispose(); } } catch (UnauthorizedAccessException) { }
                    return;
                }
                Application.Run(new AlertContext(welcome));
            }
        }
    }

    // Writes a file in one go: to a ".new" file first, then swapped in, so a crash or power cut never leaves
    // settings.ini or pets.txt half written.
    static class SafeFile
    {
        public static void Write(string path, string text)
        {
            string tmp = path + ".new";
            File.WriteAllText(tmp, text, Encoding.UTF8);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, null); }
            catch { File.Copy(tmp, path, true); File.Delete(tmp); }
        }

        // The file's text, or null if it's bigger than it could ever honestly be.
        public static string ReadSmall(string path, int maxBytes)
        {
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] buf = new byte[maxBytes + 1];
                int got = 0, n;
                while (got < buf.Length && (n = f.Read(buf, got, buf.Length - got)) > 0) got += n;
                if (got > maxBytes) return null;
                int skip = got >= 3 && buf[0] == 0xEF && buf[1] == 0xBB && buf[2] == 0xBF ? 3 : 0;
                return Encoding.UTF8.GetString(buf, skip, got - skip);
            }
        }
    }

    // A small text log for troubleshooting: %LOCALAPPDATA%\TaskAlert\log.txt (about 200 KB, plus log.old.txt).
    static class Log
    {
        static readonly object gate = new object();
        public static string FilePath { get { return Path.Combine(Settings.Dir, "log.txt"); } }
        public static string OldPath { get { return Path.Combine(Settings.Dir, "log.old.txt"); } }

        // Off unless "Keep a Log for Troubleshooting" is on: then nothing is written at all.
        public static volatile bool Enabled = false;

        // With session names hidden, a session is "session 1", "session 2"... (until a restart).
        public static volatile bool HideNames = false;
        static readonly Dictionary<string, int> numbers = new Dictionary<string, int>();
        public static string Name(string title)
        {
            return HideNames ? "session " + Number(title) : "\"" + title + "\"";
        }

        // The same number everywhere: in the log, and on the pets in private mode.
        public static int Number(string title)
        {
            lock (gate)
            {
                int n;
                if (!numbers.TryGetValue(title ?? "", out n)) { if (numbers.Count > 5000) { numbers.Clear(); lastNumber = 0; } numbers[title ?? ""] = n = ++lastNumber; }
                return n;
            }
        }
        static int lastNumber = 0;
        public static void Renamed(string from, string to) { int n = Number(from); lock (gate) { numbers.Remove(from ?? ""); numbers[to ?? ""] = n; } }

        // Trouble that comes back with every look (every 2 s) is written once an hour, not each time.
        static readonly Dictionary<string, DateTime> told = new Dictionary<string, DateTime>();
        public static void Trouble(string line)
        {
            if (!Enabled) return;
            lock (gate)
            {
                DateTime at;
                if (told.TryGetValue(line, out at) && Math.Abs((DateTime.UtcNow - at).TotalMinutes) < 60) return;
                if (told.Count > 200) told.Clear();
                told[line] = DateTime.UtcNow;
            }
            Write(line);
        }

        // An error's message can hold a path or a name, so it's left out along with the names.
        public static string Why(Exception ex) { return HideNames ? ex.GetType().Name : ex.GetType().Name + ": " + ex.Message; }

        public static void Clear()
        {
            DeleteFiles();
            lock (gate) { numbers.Clear(); lastNumber = 0; }
        }

        public static void DeleteFiles()
        {
            lock (gate)
            {
                try { File.Delete(FilePath); } catch { }
                try { File.Delete(OldPath); } catch { }
            }
        }

        public static void Write(string line)
        {
            if (!Enabled) return;
            line = Settings.CleanText(line, 1000);   // always one line
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(Settings.Dir);
                    FileInfo fi = new FileInfo(FilePath);
                    if (fi.Exists && fi.Length > 200 * 1024)
                    {
                        // Start a new log; the previous one is kept as log.old.txt (no re-reading of the whole file).
                        try { File.Delete(OldPath); } catch { }
                        File.Move(FilePath, OldPath);
                    }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture) + "  " + line + Environment.NewLine, Encoding.UTF8);
                }
                catch { }
            }
        }
    }

    // Each Claude Code session writes a log file (%USERPROFILE%\.claude\projects\<folder>\<session>.jsonl) as it goes:
    // a line when a turn starts, for each step, and when the reply ends ("end_turn"). Unlike Claude's window, it
    // keeps updating while Claude is minimized. Only each entry's type, time and the session's name are looked at.
    static class Chimes
    {
        static byte[] done, needs;
        static int volume = 50;   // 0-100; 50 is how loud they've always been

        public static void SetVolume(int v) { if (v != volume) { volume = v; done = null; needs = null; } }

        public static void PlayDone() { Play(ref done, new double[] { 783.99, 1046.50 }, 0.13, 0.42); }    // G5 -> C6
        public static void PlayNeeds() { Play(ref needs, new double[] { 1174.66, 1174.66 }, 0.16, 0.30); } // D6, D6

        static void Play(ref byte[] cache, double[] notes, double gap, double ring)
        {
            if (volume <= 0) return;
            try
            {
                if (cache == null) cache = MakeWav(notes, gap, ring);
                byte[] wav = cache;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try { using (MemoryStream ms = new MemoryStream(wav)) using (System.Media.SoundPlayer sp = new System.Media.SoundPlayer(ms)) sp.PlaySync(); }
                    catch { }
                });
            }
            catch { }
        }

        // 16-bit mono PCM WAV. Each note starts "gap" seconds after the previous one and rings for "ring" seconds.
        static byte[] MakeWav(double[] notes, double gap, double ring)
        {
            const int rate = 44100;
            double loud = 0.44 * volume / 100;
            int total = (int)(rate * (gap * (notes.Length - 1) + ring + 0.05));
            double[] mix = new double[total];
            for (int n = 0; n < notes.Length; n++)
            {
                int start = (int)(rate * gap * n), len = (int)(rate * ring);
                for (int i = 0; i < len && start + i < total; i++)
                {
                    double t = (double)i / rate;
                    double attack = Math.Min(1.0, t / 0.006);                 // 6 ms fade-in, no click
                    double decay = Math.Exp(-t * 7.0) * (1.0 - (double)i / len); // soft ring that reaches zero
                    double tone = Math.Sin(2 * Math.PI * notes[n] * t) + 0.18 * Math.Sin(4 * Math.PI * notes[n] * t);
                    mix[start + i] += tone * attack * decay;
                }
            }
            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter w = new BinaryWriter(ms))
            {
                w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + total * 2); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
                w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
                w.Write(Encoding.ASCII.GetBytes("data")); w.Write(total * 2);
                for (int i = 0; i < total; i++)
                {
                    double v = Math.Max(-1.0, Math.Min(1.0, mix[i] * loud));
                    w.Write((short)(v * 32767));
                }
                w.Flush();
                return ms.ToArray();
            }
        }
    }

    // Says alerts out loud ("My Project is done") with the voices built into Windows; nothing goes online.
    // One at a time, in order, on a background thread.
    static class Speech
    {
        class Line { public string Text, Voice; public int Volume, DelayMs; public DateTime At; }
        static readonly Queue<Line> lines = new Queue<Line>();
        static bool talking = false;

        // { name as Windows knows it, name to show }
        public static List<string[]> Voices()
        {
            List<string[]> l = new List<string[]>();
            try
            {
                using (System.Speech.Synthesis.SpeechSynthesizer s = new System.Speech.Synthesis.SpeechSynthesizer())
                    foreach (System.Speech.Synthesis.InstalledVoice v in s.GetInstalledVoices())
                        if (v.Enabled)
                            l.Add(new string[] { v.VoiceInfo.Name, v.VoiceInfo.Name.Replace("Microsoft ", "").Replace(" Desktop", "") +
                                " (" + v.VoiceInfo.Gender.ToString().ToLowerInvariant() + ", " + v.VoiceInfo.Culture.Name + ")" });
            }
            catch (Exception ex) { Log.Write("voice: " + Log.Why(ex)); }
            return l;
        }

        // delayMs leaves room for a chime first. replace: drop what's still waiting (for previews).
        public static void Say(string text, string voice, int volume, int delayMs, bool replace)
        {
            if (volume <= 0) return;
            Line n = new Line(); n.Text = text; n.Voice = voice; n.Volume = volume; n.DelayMs = delayMs; n.At = DateTime.UtcNow;
            lock (lines)
            {
                if (replace) lines.Clear();
                lines.Enqueue(n);
                if (talking) return;
                talking = true;
            }
            Thread t = new Thread(Talk); t.IsBackground = true; t.Start();
        }

        static void Talk()
        {
            while (true)
            {
                Line n;
                lock (lines)
                {
                    if (lines.Count == 0) { talking = false; return; }
                    n = lines.Dequeue();
                }
                if ((DateTime.UtcNow - n.At).TotalSeconds > 30) continue;   // old news by now
                try
                {
                    byte[] wav = Render(n.Text, n.Voice, n.Volume);
                    int wait = n.DelayMs - (int)(DateTime.UtcNow - n.At).TotalMilliseconds;
                    if (wait > 0) Thread.Sleep(wait);
                    using (MemoryStream ms = new MemoryStream(wav)) using (System.Media.SoundPlayer sp = new System.Media.SoundPlayer(ms)) sp.PlaySync();
                }
                catch (Exception ex) { Log.Write("voice: " + Log.Why(ex)); }
            }
        }

        // The spoken text as a WAV. A voice that's no longer installed falls back to Windows' default one.
        public static byte[] Render(string text, string voice, int volume)
        {
            using (MemoryStream ms = new MemoryStream())
            using (System.Speech.Synthesis.SpeechSynthesizer s = new System.Speech.Synthesis.SpeechSynthesizer())
            {
                if (voice.Length > 0) try { s.SelectVoice(voice); } catch (ArgumentException) { }
                s.Volume = volume;
                s.SetOutputToWaveStream(ms);
                s.Speak(text);
                s.SetOutputToNull();   // finishes the WAV header
                return ms.ToArray();
            }
        }
    }

    // Pop-ups that never make Windows' own notification sound (NotifyIcon.ShowBalloonTip can't ask for that).
    static class Balloon
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct NOTIFYICONDATA
        {
            public int cbSize; public IntPtr hWnd; public int uID; public int uFlags; public int uCallbackMessage; public IntPtr hIcon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szTip;
            public int dwState; public int dwStateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
            public int uTimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
            public int dwInfoFlags; public Guid guidItem; public IntPtr hBalloonIcon;
        }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern bool Shell_NotifyIcon(int msg, ref NOTIFYICONDATA data);
        const int NIM_MODIFY = 1, NIF_INFO = 0x10, NIIF_INFO = 1, NIIF_WARNING = 2, NIIF_NOSOUND = 0x10;

        public static void Show(NotifyIcon icon, string title, string text, bool warning)
        {
            try
            {
                BindingFlags bf = BindingFlags.Instance | BindingFlags.NonPublic;
                object window = typeof(NotifyIcon).GetField("window", bf).GetValue(icon);
                int id = (int)typeof(NotifyIcon).GetField("id", bf).GetValue(icon);
                NOTIFYICONDATA d = new NOTIFYICONDATA();
                d.cbSize = Marshal.SizeOf(typeof(NOTIFYICONDATA));
                d.hWnd = ((NativeWindow)window).Handle;
                d.uID = id;
                d.uFlags = NIF_INFO;
                d.szInfoTitle = title.Length > 63 ? title.Substring(0, 63) : title;
                d.szInfo = text.Length > 255 ? text.Substring(0, 255) : text;
                d.uTimeoutOrVersion = 6000;
                d.dwInfoFlags = (warning ? NIIF_WARNING : NIIF_INFO) | NIIF_NOSOUND;
                if (d.hWnd != IntPtr.Zero && Shell_NotifyIcon(NIM_MODIFY, ref d)) return;
            }
            catch { }
            icon.ShowBalloonTip(6000, title, text, warning ? ToolTipIcon.Warning : ToolTipIcon.Info);   // fallback
        }
    }

    // Per-user install: no admin rights. The exe copies itself to %LOCALAPPDATA%\Programs\TaskAlert,
    // starts with Windows, gets a Start menu shortcut and an entry in Settings > Apps with Uninstall.
    // When you signed in to Windows. Whatever was running before that is gone, also after a power cut, when nothing had
    // the time to write that it ended. Taken from the oldest of the programs Windows starts for you when you sign in.
    static class SignIn
    {
        public static DateTime Utc = Find();   // MinValue = not known
        static DateTime Find()
        {
            DateTime first = DateTime.MaxValue;
            try
            {
                int own;
                using (Process me = Process.GetCurrentProcess()) own = me.SessionId;
                foreach (string name in new string[] { "sihost", "explorer", "taskhostw" })
                    foreach (Process p in Process.GetProcessesByName(name))
                        using (p)
                            try { if (p.SessionId == own) { DateTime at = p.StartTime.ToUniversalTime(); if (at < first) first = at; } }
                            catch (InvalidOperationException) { }
                            catch (System.ComponentModel.Win32Exception) { }
            }
            catch (InvalidOperationException) { }
            return first == DateTime.MaxValue ? DateTime.MinValue : first;
        }
    }

    static class Native
    {
        [DllImport("user32.dll")]
        public static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool RegisterHotKey(IntPtr h, int id, uint with, uint key);   // the shortcut you pick
        [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
        [DllImport("oleacc.dll")] public static extern int AccessibleObjectFromWindow(IntPtr hWnd, uint id, ref Guid iid,
            [MarshalAs(UnmanagedType.IUnknown)] out object acc);
        [DllImport("oleacc.dll")] public static extern int AccessibleChildren([MarshalAs(UnmanagedType.Interface)] object acc, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object[] kids, out int got);
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] public struct NOTIFYICONIDENTIFIER { public uint cbSize; public IntPtr hWnd; public uint uID; public Guid guidItem; }
        [DllImport("shell32.dll")] public static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out RECT r);
    }

    class ScanResult
    {
        public string State = "off";   // off | ready | working | needs | waking (no answer yet)
        public string Detail = "";
        public bool Foreground;
        public IntPtr Hwnd = IntPtr.Zero;
        public bool Asks;      // a button that waits for you is on the screen, outside the Code tab
        public bool SawRows;   // false = no answer about sessions (e.g. still waking), so leave session pets alone
        public List<SessionInfo> Sessions = new List<SessionInfo>();
        public List<string> RowNames = new List<string>();   // every sidebar row, with or without a status
        public List<string> RowTitles = new List<string>();  // the session name in each of those

        // The sidebar row of a session, or null. If Claude adds words this app doesn't know, a row that starts with the
        // name will do, unless it's known to be another session ("Fix" and "Fix login").
        public string RowOf(string title)
        {
            int i = RowTitles.IndexOf(title);
            if (i >= 0) return RowNames[i];
            for (i = 0; i < RowNames.Count; i++)
                if (RowNames[i].StartsWith(title + " ", StringComparison.Ordinal) && !Transcripts.Titles.Contains(RowTitles[i])) return RowNames[i];
            return null;
        }
        public string OpenTitle;   // the session Claude is showing right now (from its "<title>, rename session" button)
        public bool LogsOnly;      // Claude's session list couldn't be read; the sessions come from the logs alone
        public Dictionary<string, string> Renames;   // old title -> new title (from the session logs)
    }

    class SessionInfo
    {
        public string Row = "";     // the sidebar row's full name, used to find it again when clicked
        public string Title = "";   // session title without the status
        public string State = "";   // working | needs | done | idle (idle only from the logs)
        public int Background;      // agents / background commands still running (from the session log)
        public DateTime LogUtc;     // when its log was last written, if that decided the state
        public static int Rank(string state) { return state == "needs" ? 0 : state == "working" ? 1 : 2; }
    }
}
