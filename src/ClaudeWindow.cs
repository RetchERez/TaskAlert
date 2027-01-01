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
    static class Scanner
    {
        public class WindowInfo { public bool Running; public IntPtr Hwnd = IntPtr.Zero; public int Pid; }

        // When the Claude app that owns the window was started (UTC).
        public static DateTime ClaudeStarted = DateTime.MinValue;
        static int startedPid = 0;
        static void NoteStart(int pid)
        {
            if (pid == 0 || pid == startedPid) return;
            startedPid = pid;
            try { using (Process p = Process.GetProcessById(pid)) ClaudeStarted = p.StartTime.ToUniversalTime(); }
            catch { ClaudeStarted = DateTime.MinValue; }
        }

        // Looking through all processes and windows takes a while, so a window that was found is used for 10 seconds,
        // as long as it's still there.
        static readonly object findGate = new object();
        static WindowInfo found;
        static DateTime foundAt = DateTime.MinValue;
        public static WindowInfo FindClaude(string[] processNames)
        {
            lock (findGate)
            {
                if (found != null && found.Hwnd != IntPtr.Zero && (DateTime.UtcNow - foundAt).TotalSeconds < 10 && DateTime.UtcNow >= foundAt)
                {
                    uint pid;
                    Native.GetWindowThreadProcessId(found.Hwnd, out pid);
                    if (pid == found.Pid && Native.IsWindowVisible(found.Hwnd)) return found;
                }
                found = LookForClaude(processNames); foundAt = DateTime.UtcNow;
                return found;
            }
        }

        static WindowInfo LookForClaude(string[] processNames)
        {
            WindowInfo info = new WindowInfo();
            HashSet<uint> pids = new HashSet<uint>();
            foreach (string pn in processNames)
            {
                foreach (Process p in Process.GetProcessesByName(pn)) { pids.Add((uint)p.Id); p.Dispose(); }
            }
            if (pids.Count == 0) return info;

            IntPtr best = IntPtr.Zero;
            long bestArea = 0;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (!pids.Contains(pid)) return true;
                StringBuilder cls = new StringBuilder(256);
                Native.GetClassName(h, cls, 256);
                if (!cls.ToString().StartsWith("Chrome_WidgetWin")) return true;   // Electron window = desktop app (not the Claude Code CLI)
                info.Running = true;
                if (!Native.IsWindowVisible(h)) return true;
                StringBuilder title = new StringBuilder(256);
                Native.GetWindowText(h, title, 256);
                if (title.Length == 0) return true;
                Native.RECT r;
                Native.GetWindowRect(h, out r);
                long area = (long)(r.Right - r.Left) * (r.Bottom - r.Top);
                if (Native.IsIconic(h)) area = 1;
                if (best == IntPtr.Zero || area > bestArea) { best = h; bestArea = area; info.Pid = (int)pid; }
                return true;
            }, IntPtr.Zero);
            info.Hwnd = best;
            NoteStart(info.Pid);
            return info;
        }

        // One button or link seen in Claude's window, from either reader.
        class Item { public bool Row, Off, InList; public string Name; public List<int> Path; }

        // How Claude's window is read (learned the hard way, Claude desktop 6.28899):
        //  - UI Automation goes blind whenever Chromium switches to its "legacy window" mode, which it does on its
        //    own, and even when it works it can take minutes on a long conversation. So it isn't used for scanning.
        //  - MSAA works in both modes. A full walk of the window takes 0.4-3 s, so it only runs now and then and
        //    remembers where the session list (and the message box) sit; the scans in between read just those parts.
        static int usualRows = 0, shortScans = 0;
        public static string LastSource = "";
        static List<int> listPath, composerPath;           // child-index paths from the window to those two parts
        static DateTime nextFullWalk = DateTime.MinValue, lastFullWalk = DateTime.MinValue;
        static IAccessible cachedList;
        static List<IAccessible> cachedRows;               // the session-row links themselves
        static DateTime nextListWalk = DateTime.MinValue;
        static IAccessible cachedHeader;                   // the open session's "<title>, rename session" button

        // The title of the session Claude is showing, or null if it can't be read.
        static string ReadOpenTitle()
        {
            IAccessible h = cachedHeader;
            if (h == null) return null;
            try
            {
                string n = h.get_accName(0);
                const string suffix = ", rename session";
                if (n != null && n.EndsWith(suffix, StringComparison.Ordinal)) return Settings.CleanName(n.Substring(0, n.Length - suffix.Length));
            }
            catch { }
            cachedHeader = null;
            return null;
        }

        public static ScanResult Scan(Settings s)
        {
            ScanResult res = new ScanResult();
            reading = s;
            WindowInfo w = FindClaude(s.ProcessNames);
            if (!w.Running) { res.State = "off"; return res; }
            res.State = "ready";
            // Running in the tray with no window open: the session logs are all there is to go on.
            if (w.Hwnd == IntPtr.Zero) return s.ReadSessionLogs ? FromLogsOnly(res) : res;

            res.Foreground = Native.GetForegroundWindow() == w.Hwnd;
            bool minimized = Native.IsIconic(w.Hwnd);

            string source;
            bool again;   // the same read as last time: the next one isn't due yet
            List<Item> found = ReadSmart(w.Hwnd, s, out source, out again);
            int rows = CountSessionRows(found);
            bool list = found.Exists(delegate (Item x) { return x.InList; });   // the session list itself, however short
            if (found.Count < 8 && !list)
            {
                // Only the title bar: right after Claude starts, its window shows accessibility tools almost nothing
                // until a UI Automation client asks for it. Ask (now and then), and meanwhile go by the logs.
                PokeUia(w.Hwnd);
                if (s.ReadSessionLogs) { res.Hwnd = w.Hwnd; return FromLogsOnly(res); }
                res.State = "waking"; return res;
            }
            if (source != LastSource) { Log.Trouble("scan: " + source); LastSource = source; }
            res.OpenTitle = ReadOpenTitle();

            // A read taken while Claude rebuilds its tree can be missing most rows. Don't act on it (that would
            // turn busy pets green or drop them): keep the colors, and only accept a lower count once it repeats.
            if (rows > 0 && usualRows >= 6 && rows < usualRows * 6 / 10 && (again ? shortScans : ++shortScans) < 4) { res.State = "waking"; return res; }
            shortScans = 0;
            if (rows > 0) usualRows = rows;

            res.Hwnd = w.Hwnd;
            bool needsBtn = false, workingBtn = false;
            string needsWhat = "";
            Dictionary<string, SessionInfo> sessions = new Dictionary<string, SessionInfo>();
            Dictionary<string, Transcripts.Info> logs = s.ReadSessionLogs ? Transcripts.Read() : null;
            ICollection<string> titles = Transcripts.Titles;
            foreach (Item e in found)
            {
                string name = Settings.CleanText(e.Name ?? "", 2000).Trim();
                bool offscreen = e.Off, isRow = e.Row;
                if (name.Length == 0) continue;
                if (isRow)
                {
                    // Rows count even when scrolled out of view in the sidebar. Links anywhere else, in a conversation say,
                    // are never sessions: whatever they're called, they get no pet and are never clicked.
                    if (!e.InList) continue;
                    string st, t = s.ReadRow(name, titles, out st);
                    res.RowNames.Add(name); res.RowTitles.Add(t);
                    if (st == null) continue;
                    SessionInfo si = new SessionInfo(), other;
                    si.Row = name; si.Title = t; si.State = st;
                    // Listed twice (pinned + group), or two sessions with one name: they share a pet, and the one that
                    // needs you most decides its color.
                    if (!sessions.TryGetValue(t, out other) || SessionInfo.Rank(st) < SessionInfo.Rank(other.State)) sessions[t] = si;
                    continue;
                }
                // The Code tab's session list is showing (its group headers have these buttons). Without it,
                // e.g. in the Chat tab, the lack of rows says nothing about the sessions.
                if (e.InList && IsListButton(name)) res.SawRows = true;
                if (offscreen && !minimized) continue;
                if (Settings.Matches(name, s.NeedsButtons)) { needsBtn = true; if (needsWhat.Length == 0) needsWhat = name; }
                else if (Settings.Matches(name, s.WorkingButtons)) workingBtn = true;
            }
            if (sessions.Count > 0 && list) res.SawRows = true;

            // Claude stops updating its window for accessibility tools while it's minimized, so the sidebar can
            // keep saying "Running" long after a reply ended. Each session's log file on disk is written the moment
            // a turn starts or ends, so where the two disagree, the log decides (Claude's red still wins).
            if (s.ReadSessionLogs)
            {
                if (res.SawRows) Transcripts.Merge(sessions, logs, res, null, minimized);
                else { Transcripts.Merge(sessions, logs, null, KnownTitles, true); res.LogsOnly = sessions.Count > 0; }   // e.g. the Chat tab
            }
            res.Sessions.AddRange(sessions.Values);
            res.Asks = needsBtn && !res.SawRows;
            Summarize(res, needsBtn, !res.SawRows && workingBtn, needsWhat);   // with the session list in view, sessions decide
            return res;
        }

        // Session titles that already have pets; set by the tray before each scan (used when only the logs can be read).
        public static volatile string[] KnownTitles = new string[0];

        static ScanResult FromLogsOnly(ScanResult res)
        {
            Dictionary<string, SessionInfo> sessions = new Dictionary<string, SessionInfo>();
            Transcripts.Merge(sessions, Transcripts.Read(), null, KnownTitles, true);
            res.Sessions.AddRange(sessions.Values);
            res.LogsOnly = true;
            Summarize(res, false, false, "");
            return res;
        }

        static void Summarize(ScanResult res, bool needs, bool working, string needsWhat)
        {
            int busy = 0;
            string firstBusy = "";
            foreach (SessionInfo si in res.Sessions)
            {
                if (si.State == "needs") { needs = true; if (needsWhat.Length == 0) needsWhat = si.Title; }
                else if (si.State == "working") { working = true; busy++; if (firstBusy.Length == 0) firstBusy = si.Title; }
            }
            if (needs) { res.State = "needs"; res.Detail = needsWhat; }
            else if (working) { res.State = "working"; res.Detail = busy > 1 ? busy + " sessions" : firstBusy; }
        }

        // A UI Automation request makes Chromium build its accessibility tree (MSAA alone doesn't, right after start).
        static DateTime nextPoke = DateTime.MinValue;
        static void PokeUia(IntPtr hwnd)
        {
            if (DateTime.UtcNow < nextPoke) return;
            nextPoke = DateTime.UtcNow.AddSeconds(10);
            try
            {
                AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
                Log.Trouble("scan: asked Claude's window to show its contents");
            }
            catch { }
        }

        // Opens a session in Claude by invoking its sidebar row (the same as clicking it).
        // Retries for up to 3 seconds: right after the window is restored or brought to the front, Claude's
        // session list can take a moment to be readable. A collapsed sidebar is opened first.
        public static void OpenSession(IntPtr hwnd, string row, string title)
        {
            // Another tab may be open: what's remembered counts for nothing there, and a chat can have the session's name.
            ClaudeChatList.Going going = new ClaudeChatList.Going();
            ClaudeChatList.Tab tab = ClaudeChatList.GoTo(hwnd, true, going);
            bool away = tab == ClaudeChatList.Tab.Moving;
            if (away) Log.Write("open: going to Claude's Code tab first");
            // Fast paths first: the remembered rows, then the remembered list.
            if (!away && OpenViaCachedRows(row, title)) { Log.Write("open: opened " + Log.Name(title)); return; }
            if (!away && MsaaDefaultAction(hwnd, listPath, row, title, null)) { Log.Write("open: opened " + Log.Name(title) + " (search)"); return; }
            DateTime until = DateTime.UtcNow.AddSeconds(away ? 8 : 3);
            bool triedSidebar = false, found = false;
            while (true)
            {
                if (tab == ClaudeChatList.Tab.Moving)
                {
                    if (DateTime.UtcNow > until) break;
                    Thread.Sleep(200);
                    tab = ClaudeChatList.GoTo(hwnd, true, going);
                    continue;
                }
                try
                {
                    // Look for the list anew: it may have moved, or the sidebar was closed.
                    IAccessible root = MsaaRoot(hwnd);
                    List<Item> items = new List<Item>();
                    List<List<int>> buttons = new List<List<int>>();
                    List<int> mic = null, header = null, list = null;
                    int budget = 6000;
                    if (root != null) { LearnWalk(root, new List<int>(), 0, ref budget, items, buttons, ref mic, ref header); list = FindList(buttons, mic, header); }
                    if (items.Count < 8) PokeUia(hwnd);   // nothing to see yet
                    if (list != null)
                    {
                        found = true;
                        if (MsaaDefaultAction(hwnd, list, row, title, null)) { Log.Write("open: opened " + Log.Name(title) + " (new search)"); return; }
                    }
                    else if (!triedSidebar && MsaaDefaultAction(hwnd, null, null, null, "Show sidebar"))
                    {
                        triedSidebar = true;
                        Log.Write("open: opened Claude's sidebar first");
                    }
                }
                catch (Exception ex) { Log.Write("open: " + Log.Why(ex)); }
                if (DateTime.UtcNow > until) break;
                Thread.Sleep(300);
            }
            Log.Write("open: couldn't find " + Log.Name(title) + (found ? " in Claude's session list" : "; Claude's session list isn't showing"));
        }

        // Sidebar session rows only: links inside the session list. (Links inside a conversation don't count,
        // so a full walk and a session-list read compare fairly.)
        static int CountSessionRows(List<Item> items)
        {
            int n = 0;
            foreach (Item i in items) if (i.Row && i.InList) n++;
            return n;
        }

        // ---- MSAA ----
        const int ROLE_LINK = 0x1E, ROLE_PUSHBUTTON = 0x2B, ROLE_TEXT = 0x29, ROLE_GRAPHIC = 0x28, ROLE_EDITTEXT = 0x2A;
        const int STATE_INVISIBLE = 0x8000, STATE_OFFSCREEN = 0x10000;
        [DllImport("oleacc.dll")] static extern int AccessibleObjectFromWindow(IntPtr hwnd, uint id, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object acc);
        [DllImport("oleacc.dll")] static extern int AccessibleChildren([MarshalAs(UnmanagedType.Interface)] IAccessible acc, int start, int count,
            [Out, MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.Struct, SizeParamIndex = 2)] object[] kids, out int got);

        // The parts inside another part; none if it's gone.
        internal static List<IAccessible> Kids(IAccessible acc)
        {
            List<IAccessible> l = new List<IAccessible>();
            try
            {
                int count = acc.accChildCount, got;
                if (count <= 0) return l;
                object[] kids = new object[count];
                if (AccessibleChildren(acc, 0, count, kids, out got) != 0) return l;
                for (int i = 0; i < got; i++) { IAccessible a = kids[i] as IAccessible; if (a != null) l.Add(a); }
            }
            catch { }
            return l;
        }

        internal static IAccessible MsaaRoot(IntPtr hwnd)
        {
            Guid iid = new Guid("618736E0-3C3D-11CF-810C-00AA00389B71");
            object o;
            if (AccessibleObjectFromWindow(hwnd, 0xFFFFFFFC, ref iid, out o) != 0) return null;   // OBJID_CLIENT
            return o as IAccessible;
        }

        // Visits every link and button; "visit" returns false to stop early.
        delegate bool MsaaVisit(IAccessible a, int role, string name, int state);
        static void MsaaWalk(IAccessible acc, int depth, ref int budget, MsaaVisit visit, ref bool stop)
        {
            if (stop || depth > 60 || budget <= 0) return;
            int count;
            try { count = acc.accChildCount; } catch { return; }
            if (count <= 0) return;
            object[] kids = new object[count];
            int got;
            try { if (AccessibleChildren(acc, 0, count, kids, out got) != 0) return; } catch { return; }
            for (int i = 0; i < got && budget > 0 && !stop; i++)
            {
                IAccessible a = kids[i] as IAccessible;
                if (a == null) continue;
                budget--;
                int role = 0;
                try { object r = a.get_accRole(0); if (r is int) role = (int)r; } catch { }
                if (role == ROLE_LINK || role == ROLE_PUSHBUTTON)
                {
                    string name = null; int state = 0;
                    try { name = a.get_accName(0); } catch { }
                    try { object st = a.get_accState(0); if (st is int) state = (int)st; } catch { }
                    if (!string.IsNullOrEmpty(name) && !visit(a, role, name, state)) { stop = true; return; }
                    if (role == ROLE_LINK) continue;   // a link's children are just its text
                }
                if (role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT) continue;
                MsaaWalk(a, depth + 1, ref budget, visit, ref stop);
            }
        }

        // Reads the remembered parts of the window, or walks all of it (and re-learns those parts) when it's time,
        // when nothing is remembered yet, or when the remembered list no longer holds session rows.
        static List<Item> lastRead = new List<Item>();
        static double walkSeconds = 0;   // how long the last full walk took
        static List<Item> ReadSmart(IntPtr hwnd, Settings s, out string source, out bool again)
        {
            again = false;
            IAccessible root = null;
            try { root = MsaaRoot(hwnd); } catch { }
            if (root == null) { source = "no window access"; return new List<Item>(); }
            if (listPath != null && !Due(nextFullWalk, 3600))
            {
                // Cheapest: ask the remembered session rows for their current names (that's where "Running" shows).
                if (cachedRows != null && !Due(nextListWalk, 10))
                {
                    List<Item> quick = ReadCachedRows();
                    if (quick != null) { source = "reading Claude's session list"; return quick; }
                }
                // Every 10 s (or when a remembered row stopped answering) read the list's layout again, to pick up
                // new, moved or removed sessions. Reuse the list object; find it from the top only if that fails.
                List<IAccessible> links = new List<IAccessible>();
                IAccessible list = cachedList ?? Navigate(root, listPath);
                List<Item> items = list != null ? WalkItems(list, 1500, links) : new List<Item>();
                if (CountSessionRows(items) == 0 && cachedList != null)
                {
                    cachedList = null;
                    links.Clear();
                    list = Navigate(root, listPath);
                    items = list != null ? WalkItems(list, 1500, links) : new List<Item>();
                }
                if (list != null && CountSessionRows(items) > 0)
                {
                    cachedList = list;
                    cachedRows = links;
                    nextListWalk = DateTime.UtcNow.AddSeconds(10);
                    IAccessible comp = composerPath != null ? Navigate(root, composerPath) : null;
                    if (comp != null)
                    {
                        List<Item> c = WalkItems(comp, 400, null);
                        foreach (Item x in c) x.InList = false;
                        items.AddRange(c);
                    }
                    source = "reading Claude's session list";
                    return items;
                }
            }
            // No session list known (the Chat tab, or a closed sidebar): a full walk is slow, so at most every
            // 3 s, or 10 s if it takes long. In between, what it saw last still counts.
            double since = (DateTime.UtcNow - lastFullWalk).TotalSeconds;
            if (listPath == null && since >= 0 && since < Math.Max(3, Math.Min(10, walkSeconds * 4))) { source = LastSource; again = true; return lastRead; }
            System.Diagnostics.Stopwatch took = System.Diagnostics.Stopwatch.StartNew();
            nextFullWalk = DateTime.UtcNow.AddSeconds(Math.Max(15, s.FullWalkSeconds));
            cachedList = null;
            cachedRows = null;
            List<Item> all = LearnAndRead(root);
            lastFullWalk = DateTime.UtcNow; walkSeconds = took.Elapsed.TotalSeconds; lastRead = all;
            source = listPath != null ? "reading Claude's session list" : "reading Claude's whole window (no session list found)";
            return all;
        }

        // Time for it? Also when the clock was set back: it can't be further away than it was set.
        public static bool Due(DateTime at, double most)
        {
            double left = (at - DateTime.UtcNow).TotalSeconds;
            return left <= 0 || left > most;
        }

        static IAccessible Navigate(IAccessible root, List<int> path)
        {
            IAccessible cur = root;
            try
            {
                foreach (int idx in path)
                {
                    int count = cur.accChildCount;
                    if (idx >= count) return null;
                    object[] kids = new object[count];
                    int got;
                    if (AccessibleChildren(cur, 0, count, kids, out got) != 0 || idx >= got) return null;
                    cur = kids[idx] as IAccessible;
                    if (cur == null) return null;
                }
                return cur;
            }
            catch { return null; }
        }

        static List<Item> WalkItems(IAccessible start, int budget, List<IAccessible> links)
        {
            List<Item> items = new List<Item>();
            bool stop = false;
            MsaaWalk(start, 0, ref budget, delegate (IAccessible a, int role, string name, int state)
            {
                Item i = new Item();
                i.Name = name; i.Row = role == ROLE_LINK; i.Off = (state & (STATE_OFFSCREEN | STATE_INVISIBLE)) != 0;
                i.InList = true;   // only used for reads of the session list itself
                items.Add(i);
                if (links != null && role == ROLE_LINK) links.Add(a);
                return true;
            }, ref stop);
            return items;
        }

        // One name read per remembered row. Returns null if any row stopped answering (the list was rebuilt).
        static List<Item> ReadCachedRows()
        {
            List<Item> items = new List<Item>();
            foreach (IAccessible a in cachedRows)
            {
                string n;
                try { n = a.get_accName(0); } catch { return null; }
                if (string.IsNullOrEmpty(n)) return null;
                Item i = new Item(); i.Name = n; i.Row = true; i.InList = true;
                items.Add(i);
            }
            if (items.Count == 0) return null;
            Item marker = new Item(); marker.Name = "New session in (session list)"; marker.InList = true;   // the list is showing
            items.Add(marker);
            return items;
        }

        // How well a sidebar row fits the session to open: 3 = the same row or name, 2 = the same name with another status
        // by now, 1 = it only starts with the name (Claude added words this app doesn't know), 0 = another session.
        static volatile Settings reading = new Settings();
        static int Fit(string name, string row, string title)
        {
            string n = Settings.CleanText(name ?? "", 2000).Trim(), st;
            if (n.Length == 0) return 0;
            if (n == row || n == title) return 3;
            string t = reading.ReadRow(n, Transcripts.Titles, out st);
            return t == title ? 2 : n.StartsWith(title + " ", StringComparison.Ordinal) && !Transcripts.Titles.Contains(t) ? 1 : 0;
        }

        // Opens a session through the remembered rows: one name read per row, then a click on the best match.
        public static bool OpenViaCachedRows(string row, string title)
        {
            List<IAccessible> rows = cachedRows;
            if (rows == null) return false;
            try
            {
                IAccessible best = null;
                int bestFit = 0;
                foreach (IAccessible a in rows)
                {
                    int fit = Fit(a.get_accName(0), row, title);
                    if (fit > bestFit) { best = a; bestFit = fit; }
                    if (fit == 3) break;
                }
                if (best == null) return false;
                best.accDoDefaultAction(0);
                return true;
            }
            catch { return false; }
        }

        // The buttons only the session list has: one per group, and the one that sorts it.
        static bool IsListButton(string name)
        {
            return name.StartsWith("New session in ", StringComparison.OrdinalIgnoreCase) || name.StartsWith("Group and sort", StringComparison.OrdinalIgnoreCase);
        }

        // Where the session list is: the closest shared parent of its buttons or, if there's only one, the largest part of
        // the window around it. Never a part that also holds the conversation (its message box or title), and null if
        // that can't be told: then links count for nothing.
        static List<int> FindList(List<List<int>> buttons, List<int> mic, List<int> header)
        {
            if (buttons.Count == 0 || (mic == null && header == null)) return null;
            List<int> at = CommonPrefix(buttons);
            if (buttons.Count == 1)
            {
                int keep = 0;
                foreach (List<int> other in new List<int>[] { mic, header })
                    if (other != null) keep = Math.Max(keep, CommonPrefix(new List<List<int>> { at, other }).Count + 1);
                if (keep >= at.Count) return null;   // the button is right beside the conversation
                at = at.GetRange(0, keep);
            }
            return (mic != null && StartsWith(mic, at)) || (header != null && StartsWith(header, at)) ? null : at;
        }

        // Full walk that also remembers where things are: the session list (above); the message-box area is the grandparent of its
        // mic button ("Press and hold to record"), which sits next to Stop.
        static List<Item> LearnAndRead(IAccessible root)
        {
            List<Item> items = new List<Item>();
            List<List<int>> groupButtons = new List<List<int>>();
            List<int> mic = null;
            List<int> path = new List<int>();
            int budget = 6000;
            cachedHeader = null;
            List<int> header = null;
            LearnWalk(root, path, 0, ref budget, items, groupButtons, ref mic, ref header);
            listPath = FindList(groupButtons, mic, header);
            if (listPath != null) foreach (Item i in items) i.InList = StartsWith(i.Path, listPath);
            composerPath = mic != null && mic.Count > 2 ? mic.GetRange(0, mic.Count - 2) : null;
            return items;
        }

        static bool StartsWith(List<int> path, List<int> prefix)
        {
            if (path.Count < prefix.Count) return false;
            for (int i = 0; i < prefix.Count; i++) if (path[i] != prefix[i]) return false;
            return true;
        }

        static void LearnWalk(IAccessible acc, List<int> path, int depth, ref int budget, List<Item> items, List<List<int>> rowButtons, ref List<int> mic, ref List<int> header)
        {
            if (depth > 60 || budget <= 0) return;
            int count;
            try { count = acc.accChildCount; } catch { return; }
            if (count <= 0) return;
            object[] kids = new object[count];
            int got;
            try { if (AccessibleChildren(acc, 0, count, kids, out got) != 0) return; } catch { return; }
            for (int i = 0; i < got && budget > 0; i++)
            {
                IAccessible a = kids[i] as IAccessible;
                if (a == null) continue;
                budget--;
                path.Add(i);
                int role = 0;
                try { object r = a.get_accRole(0); if (r is int) role = (int)r; } catch { }
                bool descend = !(role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT);
                if (role == ROLE_LINK || role == ROLE_PUSHBUTTON)
                {
                    string name = null; int state = 0;
                    try { name = a.get_accName(0); } catch { }
                    try { object st = a.get_accState(0); if (st is int) state = (int)st; } catch { }
                    if (!string.IsNullOrEmpty(name))
                    {
                        Item it = new Item();
                        it.Name = name; it.Row = role == ROLE_LINK; it.Off = (state & (STATE_OFFSCREEN | STATE_INVISIBLE)) != 0;
                        it.Path = new List<int>(path);
                        items.Add(it);
                        if (role == ROLE_PUSHBUTTON && IsListButton(name)) rowButtons.Add(new List<int>(path));
                        if (role == ROLE_PUSHBUTTON && mic == null && name.IndexOf("record", StringComparison.OrdinalIgnoreCase) >= 0) mic = new List<int>(path);
                        if (role == ROLE_PUSHBUTTON && name.EndsWith(", rename session", StringComparison.Ordinal)) { cachedHeader = a; header = new List<int>(path); }
                    }
                    if (role == ROLE_LINK) descend = false;
                }
                if (descend) LearnWalk(a, path, depth + 1, ref budget, items, rowButtons, ref mic, ref header);
                path.RemoveAt(path.Count - 1);
            }
        }

        static List<int> CommonPrefix(List<List<int>> paths)
        {
            List<int> p = new List<int>(paths[0]);
            foreach (List<int> q in paths)
            {
                int n = 0;
                while (n < p.Count && n < q.Count && p[n] == q[n]) n++;
                p.RemoveRange(n, p.Count - n);
            }
            return p;
        }

        static List<Item> ReadMsaa(IntPtr hwnd)
        {
            List<Item> items = new List<Item>();
            try
            {
                IAccessible root = MsaaRoot(hwnd);
                if (root == null) return items;
                int budget = 6000; bool stop = false;
                MsaaWalk(root, 0, ref budget, delegate (IAccessible a, int role, string name, int state)
                {
                    Item i = new Item();
                    i.Name = name; i.Row = role == ROLE_LINK; i.Off = (state & (STATE_OFFSCREEN | STATE_INVISIBLE)) != 0;
                    items.Add(i);
                    return true;
                }, ref stop);
            }
            catch (Exception ex) { Log.Trouble("scan: MSAA read failed: " + Log.Why(ex)); }
            return items;
        }

        // Clicks a session in the list, or the button with this name.
        static bool MsaaDefaultAction(IntPtr hwnd, List<int> list, string row, string title, string buttonName)
        {
            try
            {
                IAccessible root = MsaaRoot(hwnd);
                if (root == null) return false;
                // Only ever in the session list: a link in a conversation can have the same name, and lead anywhere.
                if (title != null)
                {
                    if (list == null) return false;
                    root = Navigate(root, list);
                    if (root == null) return false;
                }
                IAccessible hit = null;
                int bestFit = 0;
                int budget = 6000; bool stop = false;
                MsaaWalk(root, 0, ref budget, delegate (IAccessible a, int role, string name, int state)
                {
                    if (role == ROLE_PUSHBUTTON && buttonName != null && name == buttonName) { hit = a; return false; }
                    int fit = role == ROLE_LINK && title != null ? Fit(name, row, title) : 0;
                    if (fit > bestFit) { hit = a; bestFit = fit; }
                    return fit < 3;
                }, ref stop);
                if (hit == null) return false;
                hit.accDoDefaultAction(0);
                return true;
            }
            catch { return false; }
        }

        // Diagnostic: watch the Claude window for a while and list its buttons and the statuses in its session list. Made to
        // be shared: session names become "session 1", and anything that could be text from a chat is left out.
        public static string DiagnosticScan(Settings s, int seconds)
        {
            SortedDictionary<string, int> buttons = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            SortedDictionary<string, int> rows = new SortedDictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            ICollection<string> titles = Transcripts.Titles;
            bool running = false, window = false;
            int passes = 0;
            string error = "";
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                try
                {
                    WindowInfo w = FindClaude(s.ProcessNames);
                    running = running || w.Running;
                    if (w.Hwnd != IntPtr.Zero)
                    {
                        window = true;
                        AutomationElement root = AutomationElement.FromHandle(w.Hwnd);
                        CacheRequest cr = new CacheRequest();
                        cr.Add(AutomationElement.NameProperty);
                        cr.Add(AutomationElement.ControlTypeProperty);
                        cr.AutomationElementMode = AutomationElementMode.None;
                        AutomationElementCollection all;
                        using (cr.Activate()) { all = root.FindAll(TreeScope.Descendants, Condition.TrueCondition); }
                        HashSet<string> now = new HashSet<string>(), nowRows = new HashSet<string>();
                        foreach (AutomationElement e in all)
                        {
                            try
                            {
                                if (e.Cached.ControlType == ControlType.Button) now.Add(ReportButton(e.Cached.Name, titles));
                                else if (e.Cached.ControlType == ControlType.Hyperlink) nowRows.Add(ReportRow(e.Cached.Name, titles));
                            }
                            catch { }
                        }
                        // UI Automation sometimes sees nothing; MSAA does.
                        if (all.Count < 20)
                            foreach (Item i in ReadMsaa(w.Hwnd)) { if (i.Row) nowRows.Add(ReportRow(i.Name, titles)); else now.Add(ReportButton(i.Name, titles)); }
                        foreach (string b in now) { int c; buttons.TryGetValue(b, out c); buttons[b] = c + 1; }
                        foreach (string r in nowRows) { int c; rows.TryGetValue(r, out c); rows[r] = c + 1; }
                        passes++;
                    }
                }
                catch (Exception ex) { error = ex.GetType().Name; }
                Thread.Sleep(1000);
            }

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("TaskAlert " + Program.Version + ", troubleshooting scan");
            sb.AppendLine("No session names or chat text in here; the numbers say in how many of the looks it was seen");
            sb.AppendLine("Claude running: " + (running ? "yes" : "no") + "; window found: " + (window ? "yes" : "no") + "; Claude version: " + s.ClaudeVersion);
            sb.AppendLine("Looks: " + passes + " in " + seconds + " seconds" + (error.Length > 0 ? "; last error: " + error : ""));
            sb.AppendLine();
            sb.AppendLine("Session list");
            foreach (KeyValuePair<string, int> kv in rows) if (kv.Key.Length > 0) sb.AppendLine(kv.Value.ToString().PadLeft(3) + "  " + kv.Key);
            sb.AppendLine();
            sb.AppendLine("Buttons");
            foreach (KeyValuePair<string, int> kv in buttons) if (kv.Key.Length > 0) sb.AppendLine(kv.Value.ToString().PadLeft(3) + "  " + kv.Key);
            return sb.ToString();
        }

        // Claude's own buttons that matter here. Every other one could carry a name, a file or an answer you can pick, so
        // it's only counted by its length.
        static readonly string[] ownButtons = { "Stop", "Stop response", "Allow", "Allow once", "Allow always", "Always allow", "Allow for this chat", "Deny", "Skip", "Submit", "Other",
            "Send", "Send message", "New session", "New chat", "Approve", "Reject", "Cancel", "Continue", "Retry", "Interrupt", "Queue" };
        public static string ReportButton(string name, ICollection<string> titles)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return "";
            foreach (string b in ownButtons) if (string.Equals(b, name, StringComparison.OrdinalIgnoreCase)) return b;
            return "(another button, " + (name.Length <= 20 ? "short" : name.Length <= 80 ? "long" : "very long") + " name)";
        }

        // "session 3: Running". Of what follows a session's known name, only a status is shown.
        static readonly string[] statusWords = { "running", "working", "thinking", "awaiting", "waiting", "needs", "input", "approval", "permission", "for", "you", "your", "unread", "response",
            "done", "finished", "completed", "failed", "error", "paused", "stopped", "queued", "idle", "cloud", "remote", "open", "draft", "merged", "closed", "archived" };
        public static string ReportRow(string row, ICollection<string> titles)
        {
            row = (row ?? "").Trim();
            if (row.Length == 0) return "";
            string known = "";
            foreach (string t in titles) if (t.Length > known.Length && (row == t || row.StartsWith(t + " ", StringComparison.Ordinal))) known = t;
            if (known.Length == 0) return "(a row that isn't a known session)";
            string rest = row.Substring(known.Length).Trim();
            if (rest.StartsWith("Started by Claude from ", StringComparison.Ordinal)) rest = "Started by another session";
            // A longer name can start with a shorter one, so only words a status is made of are shown.
            if (rest.Length > 30) rest = "(longer text)";
            else if (rest.Length == 0) rest = "no status";
            else if (rest != "Started by another session")
                foreach (string w in rest.Split(' ')) if (Array.IndexOf(statusWords, w.ToLowerInvariant()) < 0) { rest = "(other text)"; break; }
            return "session " + Log.Number(known) + ": " + rest;
        }
    }
}
