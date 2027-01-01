using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace TaskAlert
{
    // Claude Code sessions in a terminal as pets. They look and act like the Claude app's own (see Pets.cs). Their pets
    // go when the session ends, and aren't saved: after a restart those sessions are gone.
    partial class AlertContext
    {
        const string TermKey = "Terminal:";
        string termState = "off";    // off | ready | working | needs
        bool termScanning = false;
        readonly HashSet<string> termAgain = new HashSet<string>();   // closed pets asked for again from the menu
        Dictionary<string, TermSession> terms = new Dictionary<string, TermSession>();   // at the last scan

        void TickTerminals(Settings s)
        {
            if (termScanning) return;
            termScanning = true;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<TermSession> list = null;
                bool shares = false;
                try { shares = s.HideWhileSharing && Sharing.Now(); } catch (Exception ex) { Log.Trouble("sharing: " + Log.Why(ex)); }
                try
                {
                    list = s.ShowTerminal ? Terminals.Read() : new List<TermSession>();
                    TerminalWindows.Find(list);
                }
                catch (Exception ex) { Log.Trouble("terminal: " + Log.Why(ex)); }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        termScanning = false;
                        sharing = shares && settings.HideWhileSharing;
                        if (!settings.ShowTerminal) list = new List<TermSession>();   // switched off meanwhile
                        if (list != null) ApplyTerminals(list);
                        ShowOverall();
                    });
                }
                catch { termScanning = false; }
            });
        }

        void ApplyTerminals(List<TermSession> list)
        {
            bool changed = false;
            Dictionary<string, TermSession> now = new Dictionary<string, TermSession>();
            foreach (TermSession t in list) now[t.Id] = t;
            terms = new Dictionary<string, TermSession>(now);
            foreach (string key in new List<string>(closedPets.Keys))
                if (key.StartsWith(TermKey, StringComparison.Ordinal) && !now.ContainsKey(key.Substring(TermKey.Length))) { closedPets.Remove(key); closedNames.Remove(key); }
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Term) continue;
                TermSession t;
                if (!now.TryGetValue(p.Id, out t))
                {
                    p.Active = false; p.State = ""; p.Unseen = false; p.Icon.Visible = false; changed = true;   // ended
                    continue;
                }
                now.Remove(p.Id);
                string st = t.State == "done" ? "idle" : t.State;
                bool alertOk = !settings.OnlyWhenUnfocused || !t.InFront;
                if (p.Title != t.Title) { p.Title = p.Row = t.Title; changed = true; SetPetTip(p); }
                if (st == p.State) p.QuietSince = DateTime.MinValue;
                else if (Calming(p, st)) { if (Settled(p)) SetPetState(p, st, alertOk); }
                else { p.QuietSince = DateTime.MinValue; SetPetState(p, st, alertOk); }
                if (p.Unseen && t.InFront && Green(p.State)) MarkSeen(p);
            }
            foreach (TermSession t in now.Values)
            {
                // One that has only been opened gets no pet until you give it something to do.
                string st = t.State == "done" ? "idle" : t.State, key = TermKey + t.Id, closedAt;
                if (closedPets.TryGetValue(key, out closedAt))
                {
                    if (closedAt == st) continue;
                    closedPets.Remove(key); closedNames.Remove(key);
                }
                else if (!termAgain.Remove(t.Id) && st == "idle") continue;
                SessionPet p = FreePet(t.Title, t.Id);
                if (p == null) break;
                p.Active = true; p.Title = p.Row = t.Title; p.State = "";
                ShowIcon(p);
                SetPetState(p, st, st == "needs" && (!settings.OnlyWhenUnfocused || !t.InFront));
                changed = true;
            }
            termState = list.Count == 0 ? "off" : "ready";
            foreach (SessionPet p in pets)
                if (p.Active && p.Term && (p.State == "needs" || (p.State == "working" && termState != "needs"))) termState = p.State;
            if (changed) SavePets();
        }

        bool TermInFront(SessionPet p) { TermSession t; return terms.TryGetValue(p.Id, out t) && t.InFront; }

        void OpenTerminal(SessionPet p)
        {
            MarkSeen(p);
            TermSession t;
            IntPtr h = terms.TryGetValue(p.Id, out t) ? t.Hwnd : IntPtr.Zero;
            if (h == IntPtr.Zero || !Native.IsWindowVisible(h))
            {
                Popup(BalloonIcon(), "Can't find its window", "This session runs in a terminal TaskAlert can't bring forward.", false, null);
                return;
            }
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
        }
    }

    // Which window a terminal session is in: the one that belongs to it, or to a program that started it (the shell, then
    // the terminal). Looked up once for each session.
    static class TerminalWindows
    {
        static readonly Dictionary<string, IntPtr> known = new Dictionary<string, IntPtr>();
        static readonly Dictionary<string, DateTime> again = new Dictionary<string, DateTime>();

        public static void Find(List<TermSession> list)
        {
            foreach (string id in new List<string>(known.Keys)) if (!list.Exists(t => t.Id == id)) { known.Remove(id); again.Remove(id); }
            foreach (TermSession t in list)
            {
                IntPtr h; DateTime next;
                bool have = known.TryGetValue(t.Id, out h) && h != IntPtr.Zero && Native.IsWindowVisible(h);
                if (!have && (!again.TryGetValue(t.Id, out next) || Scanner.Due(next, 30)))
                {
                    known[t.Id] = h = Look(t); again[t.Id] = DateTime.UtcNow.AddSeconds(30);
                    have = h != IntPtr.Zero;
                }
                t.Hwnd = have ? h : IntPtr.Zero;
            }
            // With several sessions in the tabs of one window, nobody can say which one you're looking at.
            IntPtr front = Native.GetForegroundWindow();
            foreach (TermSession t in list) t.InFront = t.Hwnd != IntPtr.Zero && t.Hwnd == front && list.Count(o => o.Hwnd == front) == 1;
        }

        static IntPtr Look(TermSession t)
        {
            Dictionary<uint, IntPtr> windows = new Dictionary<uint, IntPtr>();
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint pid;
                if (!Native.IsWindowVisible(h)) return true;
                Native.GetWindowThreadProcessId(h, out pid);
                System.Text.StringBuilder name = new System.Text.StringBuilder(8);
                if (!windows.ContainsKey(pid) && Native.GetWindowText(h, name, 8) > 0) windows[pid] = h;
                return true;
            }, IntPtr.Zero);
            int at = t.Pid;
            DateTime born = t.StartedUtc;
            for (int i = 0; i < 8 && at > 4; i++)
            {
                try
                {
                    using (System.Diagnostics.Process p = System.Diagnostics.Process.GetProcessById(at))
                    {
                        DateTime start = p.StartTime.ToUniversalTime();
                        if (start > born.AddSeconds(2) || p.ProcessName.Equals("explorer", StringComparison.OrdinalIgnoreCase)) break;   // another program with that number, or the desktop
                        born = start;
                    }
                }
                catch { break; }
                IntPtr h;
                if (windows.TryGetValue((uint)at, out h)) return h;
                at = Parent(at);
            }
            return IntPtr.Zero;
        }

        static int Parent(int pid)
        {
            try
            {
                using (System.Management.ManagementObject o = new System.Management.ManagementObject("Win32_Process.Handle='" + pid + "'"))
                    return Convert.ToInt32(o["ParentProcessId"]);
            }
            catch { return 0; }
        }
    }
}
