using System;
using System.Collections.Generic;
using System.Windows.Forms;
using Accessibility;

namespace TaskAlert
{
    // An ordinary Claude chat, as its window shows it.
    public class ClaudeChat
    {
        public string Id = "", Title = "", State = "idle";   // working | needs | idle | done
        public bool Lost;     // it can't be seen now: this is how it was
    }

    // Ordinary Claude chats keep no log on the PC either. Claude's own list of recent chats says which are running, and each
    // row's address holds the chat's number, so names don't matter. The list is only there in the Chat tab. It's read
    // through the interface for screen readers, and the text of a chat is passed over.
    //   page > ... > "Navigation" > ... > link "<name> Running Includes an artifact", then a button "More options for <name>"
    static class ClaudeChatList
    {
        public class Look { public List<ClaudeChat> Rows; public string OpenId; public ClaudeChat Open; }   // Rows: null if the list can't be seen

        const string MoreFor = "More options for ";
        const int ROLE_DOCUMENT = 0x0F, ROLE_MAIN = 0x10, ROLE_GROUP = 0x14, ROLE_LINK = 0x1E, ROLE_GRAPHIC = 0x28, ROLE_TEXT = 0x29, ROLE_EDITTEXT = 0x2A, ROLE_BUTTON = 0x2B, ROLE_RADIO = 0x2D, ROLE_MENUBUTTON = 0x39, STATE_UNAVAILABLE = 1, STATE_CHECKED = 0x10;

        class Row { public IAccessible Link; public string Id, Title, Name; }
        static readonly object gate = new object();   // a click on a pet looks too
        static IntPtr window;
        static IAccessible page, list, box;
        static List<Row> rows;
        static string url = "";
        static DateTime nextPage = DateTime.MinValue, nextWalk = DateTime.MinValue, nextSearch = DateTime.MinValue, nextBox = DateTime.MinValue;

        internal static void Forget() { lock (gate) { window = IntPtr.Zero; page = list = box = null; rows = null; url = ""; nextPage = nextWalk = nextSearch = nextBox = DateTime.MinValue; } }

        public static Look Read(IntPtr hwnd) { lock (gate) return ReadNow(hwnd); }

        static Look ReadNow(IntPtr hwnd)
        {
            Look l = new Look();
            if (hwnd == IntPtr.Zero) return l;
            if (hwnd != window) { Forget(); window = hwnd; }
            string at = Value(page);
            if (PathOf(at) == null)
            {
                page = null;
                if (!Scanner.Due(nextPage, 4)) return l;
                nextPage = DateTime.UtcNow.AddSeconds(4);
                int budget = 300;
                IAccessible root = Scanner.MsaaRoot(hwnd);
                page = root != null ? FindPage(root, 0, ref budget) : null;
                if (page == null) return l;
                at = Value(page);
            }
            bool moved = at != url;
            if (moved) { url = at; box = null; nextSearch = nextBox = DateTime.MinValue; }
            if (InCode(PathOf(at))) { list = null; rows = null; return l; }   // the Code tab: none of it is there

            l.OpenId = IdIn(at);
            if (rows != null)
                foreach (Row r in rows)
                {
                    string name = ChatList.Name(r.Link);
                    if (string.IsNullOrEmpty(name)) { rows = null; break; }   // the list was rebuilt
                    if (name != r.Name) { r.Name = name; nextWalk = DateTime.MinValue; }   // a status, or another name
                }
            if (rows == null || moved || Scanner.Due(nextWalk, 10))
            {
                nextWalk = DateTime.UtcNow.AddSeconds(10);
                rows = list != null ? RowsIn(list) : null;
                if ((rows == null || rows.Count == 0) && Scanner.Due(nextSearch, 10))
                {
                    nextSearch = DateTime.UtcNow.AddSeconds(10);
                    int budget = 3000;
                    list = FindList(page, 0, ref budget);
                    rows = list != null ? RowsIn(list) : null;
                }
                if (rows != null && rows.Count == 0) rows = null;
            }
            if (rows != null)
            {
                l.Rows = new List<ClaudeChat>();
                foreach (Row r in rows)
                {
                    ClaudeChat c = new ClaudeChat { Id = r.Id, Title = Settings.CleanName(r.Title), State = StateOf(r.Name, r.Title) };
                    l.Rows.Add(c);
                    if (r.Id == l.OpenId) l.Open = c;
                }
            }
            // Not in the list (an older one, or the sidebar is closed): the message box has a Stop button while it's answering.
            if (l.OpenId != null && l.Open == null)
            {
                string st = FromBox();
                if (st != null)
                {
                    string t = ChatList.Name(page) ?? "";
                    const string tail = " - Claude";
                    l.Open = new ClaudeChat { Id = l.OpenId, Title = t.EndsWith(tail, StringComparison.Ordinal) ? Settings.CleanName(t.Substring(0, t.Length - tail.Length)) : "", State = st };
                }
            }
            return l;
        }

        // The part of an address after Claude's own site, like "/chat/<number>"; null for any other place. Only compared, never opened.
        static string PathOf(string at)
        {
            Uri u;
            return !string.IsNullOrEmpty(at) && Uri.TryCreate(at, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps && u.Host == "claude.ai" ? u.AbsolutePath : null;
        }
        static bool InCode(string path) { return path != null && (path.StartsWith("/epitaxy", StringComparison.Ordinal) || path.StartsWith("/code", StringComparison.Ordinal)); }

        // The number in a chat's address, or null.
        public static string IdIn(string at)
        {
            string path = PathOf(at);
            if (path == null || !path.StartsWith("/chat/", StringComparison.Ordinal)) return null;
            string id = path.Substring(6).TrimEnd('/');
            Guid g;
            return Guid.TryParseExact(id, "D", out g) ? id.ToLowerInvariant() : null;
        }

        // What a row says after the chat's name (in English).
        public static string StateOf(string row, string title)
        {
            if (row == null || !row.StartsWith(title, StringComparison.Ordinal)) return "idle";
            string s = row.Substring(title.Length).Trim();
            if (s == "Running" || s.StartsWith("Running ", StringComparison.Ordinal)) return "working";
            foreach (string n in new string[] { "Awaiting", "Needs input", "Needs approval", "Waiting for you" }) if (s.StartsWith(n, StringComparison.Ordinal)) return "needs";
            return "idle";
        }

        static string Value(IAccessible a) { if (a == null) return ""; try { return a.get_accValue(0) ?? ""; } catch { return ""; } }
        static bool Skip(int role) { return role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT; }

        static IAccessible FindPage(IAccessible at, int depth, ref int budget)
        {
            if (depth > 20) return null;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return null;
                int role = ChatList.Role(a);
                if (Skip(role) || role == ROLE_BUTTON) continue;
                if (role == ROLE_DOCUMENT && PathOf(Value(a)) != null) return a;
                IAccessible hit = FindPage(a, depth + 1, ref budget);
                if (hit != null) return hit;
            }
            return null;
        }

        // The sidebar. Never looked for in the chat itself.
        static IAccessible FindList(IAccessible at, int depth, ref int budget)
        {
            if (depth > 40) return null;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return null;
                int role = ChatList.Role(a);
                if (Skip(role) || role == ROLE_BUTTON || role == ROLE_LINK || role == ROLE_MAIN) continue;
                if (role == ROLE_GROUP && ChatList.Name(a) == "Navigation" && RowsIn(a).Count > 0) return a;   // there is an empty one too
                IAccessible hit = FindList(a, depth + 1, ref budget);
                if (hit != null) return hit;
            }
            return null;
        }

        static List<Row> RowsIn(IAccessible at)
        {
            List<Row> l = new List<Row>();
            int budget = 3000;
            Collect(at, 0, ref budget, l);
            return l;
        }

        // A row is a link to a chat with that chat's options button after it.
        static void Collect(IAccessible at, int depth, ref int budget, List<Row> l)
        {
            if (depth > 30) return;
            Row last = null;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return;
                int role = ChatList.Role(a);
                if (role == ROLE_LINK)
                {
                    string id = IdIn(Value(a));
                    last = id != null ? new Row { Link = a, Id = id, Name = ChatList.Name(a) ?? "" } : null;
                }
                else if (role == ROLE_MENUBUTTON || role == ROLE_BUTTON)
                {
                    string n = ChatList.Name(a);
                    if (last == null || n == null || !n.StartsWith(MoreFor, StringComparison.Ordinal)) continue;
                    last.Title = n.Substring(MoreFor.Length);
                    if (last.Name.Length > 0 && !l.Exists(delegate (Row r) { return r.Id == last.Id; })) l.Add(last);
                    last = null;
                }
                else if (!Skip(role)) Collect(a, depth + 1, ref budget, l);
            }
        }

        // working | idle, or null if it can't be told: with something typed in the message box, a Send button takes the place of
        // Stop, also while Claude is still answering.
        static string FromBox()
        {
            if (box == null || ChatList.Role(box) == 0)
            {
                box = null;
                if (!Scanner.Due(nextBox, 4)) return null;
                nextBox = DateTime.UtcNow.AddSeconds(4);
                int budget = 1500;
                FindBox(page, 0, ref budget);
                if (box == null) return null;
            }
            int left = 200;
            bool stop = false, draft = false;
            Buttons(box, 0, ref left, ref stop, ref draft);
            return stop ? "working" : draft ? null : "idle";
        }

        // From the end, where the message box is. The two buttons take turns and not always in the same place, so what's
        // remembered is a few steps up from them.
        static int FindBox(IAccessible at, int depth, ref int budget)   // steps up from the button so far; 0 = not in here
        {
            if (depth > 60) return 0;
            List<IAccessible> kids = Scanner.Kids(at);
            for (int i = kids.Count - 1; i >= 0; i--)
            {
                if (--budget < 0) return 0;
                int role = ChatList.Role(kids[i]), up = 0;
                if (role == ROLE_BUTTON)
                {
                    string n = ChatList.Name(kids[i]);
                    if (n != "Stop response" && n != "Send message") continue;
                }
                else if (Skip(role) || role == ROLE_LINK || (up = FindBox(kids[i], depth + 1, ref budget)) == 0) continue;
                if (up < 3 && ChatList.Role(at) != ROLE_MAIN && ChatList.Role(at) != ROLE_DOCUMENT) box = at;
                return up + 1;
            }
            return 0;
        }

        static void Buttons(IAccessible at, int depth, ref int budget, ref bool stop, ref bool draft)
        {
            if (depth > 8) return;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return;
                int role = ChatList.Role(a);
                if (role == ROLE_BUTTON)
                {
                    string n = ChatList.Name(a);
                    if (n == "Stop response") stop = true;
                    else if (n == "Send message") draft = (StateBits(a) & STATE_UNAVAILABLE) == 0;
                }
                else if (!Skip(role) && role != ROLE_LINK) Buttons(a, depth + 1, ref budget, ref stop, ref draft);
            }
        }
        static int StateBits(IAccessible a) { try { object s = a.get_accState(0); return s is int ? (int)s : 0; } catch { return 0; } }

        // ---- Opening one, after you clicked its pet ----
        // Goes to the Chat tab if need be, and clicks the chat in the list. Nothing else is ever pressed.
        public static bool Open(IntPtr hwnd, string id, double seconds)
        {
            Going going = new Going();
            bool side = false;
            for (DateTime until = DateTime.UtcNow.AddSeconds(seconds); ; System.Threading.Thread.Sleep(250))
            {
                lock (gate)
                {
                    if (GoTo(hwnd, false, going) != Tab.Moving)
                    {
                        nextSearch = nextWalk = DateTime.MinValue;
                        Look l = ReadNow(hwnd);
                        if (l.OpenId == id) return true;
                        if (rows != null)
                            foreach (Row r in rows)
                                if (r.Id == id) try { r.Link.accDoDefaultAction(0); return true; } catch { }
                        if (page != null && list == null && !side && !InCode(PathOf(url))) side = PressSidebar(page);
                    }
                }
                if (DateTime.UtcNow > until) return false;
            }
        }

        // Claude's window has two tabs, and only the one that's open holds its list: "Claude" for chats, "Code" for sessions.
        // They are at the top of the sidebar.
        public enum Tab { Here, Moving, Unknown }   // Unknown: no tabs to be seen
        public class Going { public DateTime Next = DateTime.MinValue; public bool Side; }

        public static Tab GoTo(IntPtr hwnd, bool code, Going going)
        {
            lock (gate)
            {
                nextPage = DateTime.MinValue;
                ReadNow(hwnd);
                if (page == null) return Tab.Unknown;
                if (InCode(PathOf(url)) == code) return Tab.Here;
                if (!Scanner.Due(going.Next, 2)) return Tab.Moving;   // pressed just now: it takes a moment
                int budget = 3000;
                bool on = false;
                bool pressed = Press(page, 0, ref budget, delegate (List<IAccessible> kids, int i)
                {
                    if (!IsTab(kids[i], code) || !kids.Exists(delegate (IAccessible k) { return IsTab(k, !code); })) return false;
                    on = (StateBits(kids[i]) & STATE_CHECKED) != 0;
                    return true;
                }, delegate { return !on; });
                if (on) return Tab.Here;
                if (!pressed)
                {
                    if (going.Side || !PressSidebar(page)) return going.Side ? Tab.Moving : Tab.Unknown;
                    going.Side = true;
                    return Tab.Moving;
                }
                going.Next = DateTime.UtcNow.AddSeconds(2);
                return Tab.Moving;
            }
        }
        static bool IsTab(IAccessible a, bool code)
        {
            if (ChatList.Role(a) != ROLE_RADIO) return false;
            string n = ChatList.Name(a);
            return code ? n == "Code" : n == "Claude" || n == "Chat";
        }
        static bool PressSidebar(IAccessible at)
        {
            int budget = 3000;
            return Press(at, 0, ref budget, delegate (List<IAccessible> kids, int i) { return ChatList.Role(kids[i]) == ROLE_BUTTON && ChatList.Name(kids[i]) == "Show sidebar"; }, null);
        }
        static bool Press(IAccessible at, int depth, ref int budget, Func<List<IAccessible>, int, bool> wanted, Func<bool> really)
        {
            if (depth > 40) return false;
            List<IAccessible> kids = Scanner.Kids(at);
            for (int i = 0; i < kids.Count; i++)
            {
                if (--budget < 0) return false;
                if (wanted(kids, i)) { if (really != null && !really()) return false; try { kids[i].accDoDefaultAction(0); return true; } catch { return false; } }
                int role = ChatList.Role(kids[i]);
                if (Skip(role) || role == ROLE_BUTTON || role == ROLE_LINK || role == ROLE_MAIN) continue;
                if (Press(kids[i], depth + 1, ref budget, wanted, really)) return true;
            }
            return false;
        }
    }

    // What the window says over time. A chat counts from when it's seen working.
    class ClaudeChats
    {
        class Chat { public string Title, State; public DateTime Seen; public int Quiet; public bool Hidden; }
        readonly Dictionary<string, Chat> chats = new Dictionary<string, Chat>();
        readonly HashSet<string> dropped = new HashSet<string>();   // not seen for too long: their pets go
        static readonly TimeSpan Sure = TimeSpan.FromSeconds(30), Kept = TimeSpan.FromMinutes(30);

        public const string Prefix = "claude-chat-";
        public static bool IsId(string id) { Guid g; return id != null && id.StartsWith(Prefix, StringComparison.Ordinal) && Guid.TryParseExact(id.Substring(Prefix.Length), "D", out g); }

        public void Clear() { chats.Clear(); dropped.Clear(); }

        // pets: the chats that have a pet already, number and name. still: the window is minimized and may not keep up.
        public List<ClaudeChat> Update(ClaudeChatList.Look look, bool still, IDictionary<string, string> pets, DateTime now)
        {
            foreach (KeyValuePair<string, string> p in pets) if (!chats.ContainsKey(p.Key) && !dropped.Contains(p.Key)) chats[p.Key] = new Chat { Title = p.Value, State = "done", Seen = now };
            if (!still)
            {
                List<ClaudeChat> seen = new List<ClaudeChat>();
                if (look.Rows != null) seen.AddRange(look.Rows);
                if (look.Open != null && !seen.Contains(look.Open)) seen.Add(look.Open);
                foreach (ClaudeChat r in seen)
                {
                    Chat c;
                    if (!chats.TryGetValue(Prefix + r.Id, out c))
                    {
                        if (r.State == "idle") continue;
                        dropped.Remove(Prefix + r.Id);
                        chats[Prefix + r.Id] = c = new Chat { Title = "New chat" };
                    }
                    c.Seen = now;
                    if (r.Title.Length > 0) c.Title = r.Title;
                    if (r.State != "idle") { c.State = r.State; c.Quiet = 0; c.Hidden = false; }
                    else if (c.State != "done" && ++c.Quiet >= 2) c.State = "done";   // not at once: the list is rebuilt now and then
                }
            }
            List<ClaudeChat> l = new List<ClaudeChat>();
            foreach (string id in new List<string>(chats.Keys))
            {
                Chat c = chats[id];
                bool lost = c.State != "done" && now - c.Seen > Sure;
                if (lost && now - c.Seen > Kept) { chats.Remove(id); dropped.Add(id); continue; }   // nobody knows any more
                if (lost) c.Hidden = true;
                l.Add(new ClaudeChat { Id = id, Title = c.Title, State = c.State, Lost = c.State != "done" && c.Hidden });
            }
            return l;
        }
    }

    // Their pets. They look and act like those of Claude's sessions (see Pets.cs).
    partial class AlertContext
    {
        const string ChatKey = "ClaudeChat:";
        readonly ClaudeChats claudeChats = new ClaudeChats();
        readonly HashSet<string> chatAgain = new HashSet<string>();   // closed pets asked for again from the menu
        string chatState = "off";     // off | ready | working | needs
        bool chatScanning = false, claudeAsks = false;   // claudeAsks: an Allow button or the like is on the screen, outside the Code tab

        bool AnyChatPet { get { foreach (SessionPet p in pets) if (p.Active && p.CChat) return true; return false; } }

        void TickClaudeChats(Settings s)
        {
            if (chatScanning) return;
            chatScanning = true;
            Dictionary<string, string> have = new Dictionary<string, string>();
            foreach (SessionPet p in pets) if (p.Active && p.CChat) have[p.Id] = p.Title;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                List<ClaudeChat> l = null;
                bool running = false, front = false; string open = null;
                try
                {
                    Scanner.WindowInfo w = s.ShowClaude ? Scanner.FindClaude(s.ProcessNames) : new Scanner.WindowInfo();
                    running = w.Running;
                    if (!running) { claudeChats.Clear(); l = new List<ClaudeChat>(); }
                    else
                    {
                        ClaudeChatList.Look look = ClaudeChatList.Read(w.Hwnd);
                        front = w.Hwnd != IntPtr.Zero && Native.GetForegroundWindow() == w.Hwnd;
                        if (look.OpenId != null) open = ClaudeChats.Prefix + look.OpenId;
                        l = claudeChats.Update(look, w.Hwnd == IntPtr.Zero || Native.IsIconic(w.Hwnd), have, DateTime.UtcNow);
                    }
                }
                catch (Exception ex) { Log.Trouble("claude chats: " + Log.Why(ex)); }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        chatScanning = false;
                        if (!settings.ShowClaude) { running = false; l = new List<ClaudeChat>(); }   // switched off meanwhile
                        if (l != null) ApplyClaudeChats(running, front, open, l);
                        ShowOverall();
                    });
                }
                catch { chatScanning = false; }
            });
        }

        void ApplyClaudeChats(bool running, bool front, string open, List<ClaudeChat> list)
        {
            bool changed = false;
            if (!running)
            {
                foreach (SessionPet p in pets) if (p.Active && p.CChat) { if (p.State != "off") SetPetState(p, "off", false); p.Icon.Visible = false; }
                chatState = "off";
                return;
            }
            bool alertOk = !settings.OnlyWhenUnfocused || !front;
            Dictionary<string, ClaudeChat> now = new Dictionary<string, ClaudeChat>();
            foreach (ClaudeChat c in list)
            {
                if (claudeAsks && c.Id == open && c.State == "working") c.State = "needs";
                now[c.Id] = c;
            }
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.CChat) continue;
                ClaudeChat c;
                if (!now.TryGetValue(p.Id, out c))
                {
                    if (++p.Misses >= 3) { p.Active = false; p.State = ""; p.Unseen = false; p.Icon.Visible = false; changed = true; }
                    continue;
                }
                now.Remove(p.Id);
                p.Misses = 0;
                if (p.Title != c.Title) { p.Title = p.Row = c.Title; changed = true; SetPetTip(p); }
                string st = c.State == "done" ? "idle" : c.State;
                if (c.Lost)   // it keeps its color
                {
                    if (!p.Lost) { p.Lost = true; SetPetTip(p); }
                    continue;
                }
                bool late = p.Lost, back = p.State == "off";   // late: what changed did so while nobody could see it
                p.Lost = false;
                if (late) SetPetTip(p);
                if (back) { p.State = ""; ShowIcon(p); }
                if (late && st == "idle") { p.QuietSince = DateTime.MinValue; SetPetState(p, st, false); p.Unseen = p.NoTime = true; SetPetTip(p); }
                else if (st == p.State) p.QuietSince = DateTime.MinValue;
                else if (Calming(p, st)) { if (Settled(p)) SetPetState(p, st, alertOk); }
                else { p.QuietSince = DateTime.MinValue; SetPetState(p, st, alertOk && (!back || st == "needs")); }
                if (p.Unseen && front && p.Id == open && Green(p.State)) MarkSeen(p);
            }
            foreach (ClaudeChat c in now.Values)
            {
                string st = c.State == "done" ? "idle" : c.State, key = ChatKey + c.Id, closedAt;
                if (c.Lost) continue;
                if (closedPets.TryGetValue(key, out closedAt))
                {
                    if (closedAt == st) continue;
                    closedPets.Remove(key); closedNames.Remove(key);
                }
                else if (!chatAgain.Remove(c.Id) && st == "idle") continue;   // only what is going on now gets a new pet
                SessionPet p = FreePet(c.Title, c.Id);
                if (p == null) break;
                p.Active = true; p.Misses = 0; p.Lost = false; p.Title = p.Row = c.Title; p.State = "";
                ShowIcon(p);
                SetPetState(p, st, alertOk && st == "needs");
                changed = true;
            }
            chatState = "ready";
            foreach (SessionPet p in pets)
                if (p.Active && p.CChat && (p.State == "needs" || (p.State == "working" && chatState != "needs"))) chatState = p.State;
            if (changed) SavePets();
        }

        void OpenClaudeChat(SessionPet p)
        {
            IntPtr h = Scanner.FindClaude(settings.ProcessNames).Hwnd;
            if (h == IntPtr.Zero || !Native.IsWindowVisible(h)) { NoWindow(); return; }
            MarkSeen(p);
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
            Native.SetForegroundWindow(h);
            if (openingChat) return;   // one click at a time
            openingChat = true;
            string id = p.Id.Substring(ClaudeChats.Prefix.Length), title = p.Title;
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    bool ok = ClaudeChatList.Open(h, id, 8);
                    Log.Write("open: " + (ok ? "opened " : "Claude's list doesn't show ") + Log.Name(title));
                    if (ok) return;
                    invoker.BeginInvoke((MethodInvoker)delegate { Popup(BalloonIcon(), "Can't find this chat in Claude's list",
                        "It may be an older one or deleted, or Claude's sidebar is closed.", false, null); });
                }
                catch (Exception ex) { Log.Trouble("open: " + Log.Why(ex)); }
                finally { openingChat = false; }
            });
        }
    }
}
