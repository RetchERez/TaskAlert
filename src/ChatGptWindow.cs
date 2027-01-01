using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Automation;
using Accessibility;

namespace TaskAlert
{
    // One row of the chat list in ChatGPT's window.
    public class ChatRow
    {
        public string Title = "", State = "idle";   // working | needs | idle
        public bool Unread;
        public string Was;                          // its name at the last look, if that was another one
    }

    // Ordinary ChatGPT chats keep no log on the PC. What does show is the chat list in ChatGPT's own window: a row says
    // "Working" while its reply is being written. It's read through the interface Windows has for screen readers, as Claude's
    // window is, and only that list: the text of the chat beside it is passed over.
    //   "Chat history" > ... > list item > button with the chat's name > a status: "Working", "Needs input", ...
    static class ChatList
    {
        internal const string ListName = "Chat history";
        const int ROLE_LISTITEM = 0x22, ROLE_BUTTON = 0x2B, ROLE_LINK = 0x1E, ROLE_TEXT = 0x29, ROLE_GRAPHIC = 0x28, ROLE_EDITTEXT = 0x2A, ROLE_STATUS = 0x17;

        class Row { public IAccessible Button; public string Title; public int Parts = -1; public ChatRow Last; }
        static IntPtr window;
        static IAccessible list;
        static List<Row> rows;
        static DateTime nextWalk = DateTime.MinValue, nextSearch = DateTime.MinValue, nextWake = DateTime.MinValue;

        // All rows of the list, or null if it can't be seen. Codex tasks are in there too, but without their status: their
        // logs say more. Going through the whole window takes about half a second, so where the list and its rows are is
        // remembered; asking the rows themselves is quick.
        public static List<ChatRow> Read(IntPtr hwnd, Func<string, bool> isTask)
        {
            // Another of ChatGPT's windows may be in front: stay with the one that has the list.
            if (rows == null || !Native.IsWindowVisible(window))
            {
                if (hwnd == IntPtr.Zero) return null;
                if (hwnd != window) { window = hwnd; list = null; rows = null; nextSearch = DateTime.MinValue; }
            }
            Dictionary<string, string> was = new Dictionary<string, string>();
            if (rows != null)
                foreach (Row r in rows)
                {
                    string name = Name(r.Button);
                    if (string.IsNullOrEmpty(name)) { rows = null; break; }   // the list was rebuilt
                    if (name != r.Title) was[name] = r.Title;
                    r.Title = name;
                }
            if (rows == null || Scanner.Due(nextWalk, 10))
            {
                nextWalk = DateTime.UtcNow.AddSeconds(10);
                rows = list != null ? RowsIn(list) : null;
                if ((rows == null || rows.Count == 0) && Scanner.Due(nextSearch, 15))
                {
                    nextSearch = DateTime.UtcNow.AddSeconds(15);
                    int budget = 6000;
                    IAccessible root = Scanner.MsaaRoot(window);
                    list = root != null ? Find(root, 0, ref budget) : null;
                    if (list == null && budget > 5900) Wake(window);
                    rows = list != null ? RowsIn(list) : null;
                }
                if (rows != null && rows.Count == 0) rows = null;
            }
            if (rows == null) return null;
            List<ChatRow> found = new List<ChatRow>();
            foreach (Row r in rows)
            {
                ChatRow c = new ChatRow();
                c.Title = Settings.CleanName(r.Title);
                string before;
                if (was.TryGetValue(r.Title, out before)) c.Was = Settings.CleanName(before);
                if (c.Title.Length == 0) continue;
                found.Add(c);
                if (isTask(c.Title)) continue;
                // A status is a part of its own in the row, so one that had none and has as many parts as before still has none.
                int parts = Parts(r.Button);
                if (r.Last != null && r.Last.State == "idle" && !r.Last.Unread && parts == r.Parts) continue;
                Status(r.Button, c);
                r.Parts = parts; r.Last = c;
            }
            return found;
        }

        // Clicks a chat in the list, as you would. Only ever there: a button in a chat can have the same name.
        public static bool Open(IntPtr hwnd, string title)
        {
            if (window != IntPtr.Zero && Native.IsWindowVisible(window)) hwnd = window;   // the one with the list
            int budget = 6000;
            IAccessible root = Scanner.MsaaRoot(hwnd), at = root != null ? Find(root, 0, ref budget) : null;
            if (at == null) return false;
            foreach (Row r in RowsIn(at))
                if (Settings.CleanName(r.Title) == title)
                    try { r.Button.accDoDefaultAction(0); return true; } catch { return false; }
            return false;
        }

        // ---- A chat the list doesn't show right now ----
        // Only after you clicked its pet: looks behind each "Show more" and in each closed folder, and closes again what
        // didn't have it. Nothing else in the list is ever pressed.
        const int COLLAPSED = 0x400, EXPANDED = 0x200, MaxPages = 6;
        class Toggle { public IAccessible Button; public string Kind; }   // more | less | closed | open

        public static bool OpenHidden(IntPtr hwnd, string title)
        {
            if (window != IntPtr.Zero && Native.IsWindowVisible(window)) hwnd = window;
            DateTime until = DateTime.UtcNow.AddSeconds(25);
            List<int> opened = new List<int>();
            int folder = -1;   // the one the places being looked at are in
            bool found = false;
            List<Toggle> all = Toggles(hwnd);
            for (int i = 0; !found && i < all.Count && DateTime.UtcNow < until; i++)
            {
                if (all[i].Kind == "open") folder = i;
                else if (all[i].Kind == "closed")
                {
                    folder = i;
                    int had = Count(hwnd);
                    if (!Press(all[i])) continue;
                    opened.Add(i);
                    found = Appears(hwnd, title, had);
                    all = Toggles(hwnd);
                }
                else if (all[i].Kind == "more")
                {
                    for (int page = 0; page < MaxPages && !found && i < all.Count && all[i].Kind == "more" && DateTime.UtcNow < until; page++)
                    {
                        int had = Count(hwnd);
                        if (!Press(all[i])) break;
                        found = Appears(hwnd, title, had);
                        all = Toggles(hwnd);
                    }
                    if (!found && i < all.Count && all[i].Kind == "less" && Press(all[i]))
                    {
                        System.Threading.Thread.Sleep(200);
                        all = Toggles(hwnd);
                    }
                }
            }
            for (int i = opened.Count - 1; i >= 0; i--)   // from the bottom up, so the places above stay the same
            {
                if (found && opened[i] == folder) continue;
                all = Toggles(hwnd);
                if (opened[i] < all.Count && all[opened[i]].Kind == "open" && Press(all[opened[i]])) System.Threading.Thread.Sleep(200);
            }
            return found && Open(hwnd, title);
        }

        static int Count(IntPtr hwnd) { IAccessible at = ListOf(hwnd); return at != null ? RowsIn(at).Count : 0; }

        // The list takes a moment to show more: waits until it has grown and stopped growing, two seconds at most.
        static bool Appears(IntPtr hwnd, string title, int had)
        {
            int before = had;
            for (DateTime until = DateTime.UtcNow.AddSeconds(2); DateTime.UtcNow < until; )
            {
                System.Threading.Thread.Sleep(150);
                IAccessible at = ListOf(hwnd);
                if (at == null) continue;
                List<Row> l = RowsIn(at);
                if (l.Exists(delegate (Row r) { return Settings.CleanName(r.Title) == title; })) return true;
                if (l.Count != had && l.Count == before) return false;
                before = l.Count;
            }
            return false;
        }

        static bool Press(Toggle t) { try { t.Button.accDoDefaultAction(0); return true; } catch { return false; } }

        static IAccessible ListOf(IntPtr hwnd)
        {
            int budget = 6000;
            IAccessible root = Scanner.MsaaRoot(hwnd);
            return root != null ? Find(root, 0, ref budget) : null;
        }

        // What opens and closes parts of the list, from top to bottom.
        static List<Toggle> Toggles(IntPtr hwnd)
        {
            List<Toggle> all = new List<Toggle>();
            IAccessible at = ListOf(hwnd);
            if (at == null) return all;
            List<IAccessible> buttons = new List<IAccessible>();
            int budget = 6000;
            Buttons(at, 0, ref budget, buttons);
            List<string> names = new List<string>();
            foreach (IAccessible b in buttons) names.Add(Name(b) ?? "");
            // A folder is known by the "New chat in <folder>" button beside it; a chat has none, and is never pressed here.
            HashSet<string> known = new HashSet<string>(names);
            for (int i = 0; i < buttons.Count; i++)
            {
                string name = names[i], kind = null;
                if (name == "Show more") kind = "more";
                else if (name == "Show less") kind = "less";
                else if (name.Length > 0 && (known.Contains("New chat in " + name) || (name == "Recents" && known.Contains("New chat outside a project"))))
                {
                    int state = 0;
                    try { object s = buttons[i].get_accState(0); if (s is int) state = (int)s; } catch { }
                    kind = (state & COLLAPSED) != 0 ? "closed" : (state & EXPANDED) != 0 ? "open" : null;
                }
                if (kind != null) all.Add(new Toggle { Button = buttons[i], Kind = kind });
            }
            return all;
        }
        static void Buttons(IAccessible at, int depth, ref int budget, List<IAccessible> l)
        {
            if (depth > 30) return;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return;
                if (Role(a) == ROLE_BUTTON) l.Add(a); else Buttons(a, depth + 1, ref budget, l);
            }
        }

        static IAccessible Find(IAccessible at, int depth, ref int budget)
        {
            if (depth > 60) return null;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return null;
                int role = Role(a);
                if (role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT || role == ROLE_BUTTON || role == ROLE_LINK) continue;
                if (Name(a) == ListName) return a;
                IAccessible hit = Find(a, depth + 1, ref budget);
                if (hit != null) return hit;
            }
            return null;
        }

        static List<Row> RowsIn(IAccessible at)
        {
            List<Row> l = new List<Row>();
            int budget = 4000;
            Collect(at, false, 0, ref budget, l);
            return l;
        }

        static void Collect(IAccessible at, bool inItem, int depth, ref int budget, List<Row> l)
        {
            if (depth > 30) return;
            foreach (IAccessible a in Scanner.Kids(at))
            {
                if (--budget < 0) return;
                int role = Role(a);
                if (role == ROLE_BUTTON)
                {
                    if (!inItem) continue;   // "New chat" and the like
                    string name = Name(a);
                    if (!string.IsNullOrEmpty(name)) l.Add(new Row { Button = a, Title = name });
                    return;                  // the first one is the chat; its own buttons (pin, archive) come after
                }
                if (role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT || role == ROLE_LINK) continue;
                Collect(a, role == ROLE_LISTITEM || inItem, depth + 1, ref budget, l);
            }
        }

        static void Status(IAccessible button, ChatRow c)
        {
            try { c.Unread = (button.get_accDescription(0) ?? "").StartsWith("Unread", StringComparison.Ordinal); } catch { }
            foreach (IAccessible a in Scanner.Kids(button))
            {
                if (Role(a) != ROLE_STATUS) continue;
                string s = Name(a);
                if (string.IsNullOrEmpty(s)) foreach (IAccessible t in Scanner.Kids(a)) if (string.IsNullOrEmpty(s)) s = Name(t);
                string st = StateOf(s);
                if (st == "unread") c.Unread = true; else if (st != null) c.State = st;
            }
        }

        // ChatGPT's own words for it (in English).
        public static string StateOf(string status)
        {
            switch (status)
            {
                case "Working": case "Main chat is working. Side chat failed.": return "working";
                case "Needs input": case "Needs approval": case "Awaiting approval": return "needs";
                case "Unread": return "unread";
                default: return null;
            }
        }

        internal static string Name(IAccessible a) { try { return a.get_accName(0); } catch { return null; } }
        static int Parts(IAccessible a) { try { return a.accChildCount; } catch { return -1; } }
        internal static int Role(IAccessible a) { try { object r = a.get_accRole(0); return r is int ? (int)r : 0; } catch { return 0; } }

        // Right after it starts, ChatGPT's window tells such tools next to nothing until one of the newer kind asks.
        static void Wake(IntPtr hwnd)
        {
            if (!Scanner.Due(nextWake, 30)) return;
            nextWake = DateTime.UtcNow.AddSeconds(30);
            try
            {
                AutomationElement.FromHandle(hwnd).FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Hyperlink));
                nextSearch = DateTime.UtcNow.AddSeconds(3);
            }
            catch { }
        }
    }

    // The chat that is open in ChatGPT's window. The list doesn't show every chat (folders can be closed, and older ones sit
    // behind "Show more"), but the open one has its name at the top, and a Stop button by the message box while its reply is
    // being written. Only names of buttons are looked at; text is passed over.
    static class OpenChat
    {
        const int ROLE_DOCUMENT = 0x0F, ROLE_BUTTON = 0x2B, ROLE_MENUBUTTON = 0x39, ROLE_TEXT = 0x29, ROLE_GRAPHIC = 0x28, ROLE_EDITTEXT = 0x2A, ROLE_LINK = 0x1E;
        static IntPtr window;
        static IAccessible page, header, box;   // the page, the button with the chat's name, and what the message box's buttons are in
        static DateTime nextSearch = DateTime.MinValue, unnamed = DateTime.MinValue;   // unnamed: when a new chat without a name was last seen working

        // Null if no chat is open, or it can't be seen.
        public static ChatRow Read(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return null;
            if (hwnd != window) { window = hwnd; page = header = box = null; nextSearch = DateTime.MinValue; }
            ChatRow r = Look();
            if (r != null || !Scanner.Due(nextSearch, 4)) return r;
            nextSearch = DateTime.UtcNow.AddSeconds(4);
            page = header = box = null;
            IAccessible root = Scanner.MsaaRoot(hwnd);
            int budget = 4000;
            if (root != null) Search(root, null, 0, ref budget);
            return Look();
        }

        static ChatRow Look()
        {
            if (page == null || header == null || box == null) return null;
            string name = ChatList.Name(header);
            if (string.IsNullOrEmpty(name) || ChatList.Name(page) != name) return null;   // another one is being opened
            List<IAccessible> buttons = Scanner.Kids(box);
            bool known = false, stop = false;
            foreach (IAccessible b in buttons)
            {
                string n = ChatList.Role(b) == ROLE_BUTTON ? ChatList.Name(b) : null;
                if (IsBoxButton(n)) known = true;
                if (n == "Stop") stop = true;
            }
            if (!known || ChatList.Name(header) != name) return null;
            string title = Settings.CleanName(name);
            // A new one has no name until its first reply is under way.
            if (title.Length == 0 || title == "ChatGPT" || (title == "New chat" && !stop)) { unnamed = DateTime.MinValue; return null; }
            ChatRow r = new ChatRow { Title = title, State = stop ? "working" : "idle" };
            if (title == "New chat") unnamed = DateTime.UtcNow;
            else
            {
                if (stop && (DateTime.UtcNow - unnamed).TotalSeconds < 6) r.Was = "New chat";
                unnamed = DateTime.MinValue;
            }
            return r;
        }

        static bool IsBoxButton(string n) { return n == "Stop" || n == "Dictate" || n == "Send" || n == "Send message" || n == "Send prompt"; }

        // From the end, where the message box is: a long chat is never gone through first.
        static void Search(IAccessible at, string name, int depth, ref int budget)
        {
            if (depth > 60) return;
            List<IAccessible> kids = Scanner.Kids(at);
            for (int i = kids.Count - 1; i >= 0; i--)
            {
                if (--budget < 0 || (header != null && box != null)) return;
                IAccessible a = kids[i];
                int role = ChatList.Role(a);
                if (role == ROLE_TEXT || role == ROLE_GRAPHIC || role == ROLE_EDITTEXT || role == ROLE_LINK) continue;
                if (role == ROLE_BUTTON) { if (box == null && name != null && IsBoxButton(ChatList.Name(a))) box = at; continue; }
                if (role == ROLE_MENUBUTTON) { if (header == null && name != null && ChatList.Name(a) == name) header = a; continue; }
                string n = ChatList.Name(a);
                if (n == ChatList.ListName) continue;
                bool doc = role == ROLE_DOCUMENT && !string.IsNullOrEmpty(n);
                if (doc && name == null) page = a;
                Search(a, doc && name == null ? n : name, depth + 1, ref budget);
            }
        }
    }

    // What the chat list and the open chat say over time, as tasks for the pets. A chat counts from when it's seen working.
    public class GptChats
    {
        class Chat { public string Title, State, OldId; public bool Unread, Hidden; public DateTime Last, Ended, GoneSince, Seen; public int Misses, Quiet; }   // Hidden: not in the list, only seen while it was open
        readonly Dictionary<string, Chat> chats = new Dictionary<string, Chat>();        // by number
        readonly Dictionary<string, DateTime> starting = new Dictionary<string, DateTime>();   // just seen working, by name
        DateTime appStarted;
        HashSet<string> listedBefore = new HashSet<string>();   // the names in the list at the last look: none of those is a new chat

        // What was last seen of a chat is believed for this long.
        static readonly TimeSpan Believed = TimeSpan.FromMinutes(30);

        // Chats go by name, so their number is made from it.
        const string Prefix = "chat-";
        public static string IdOf(string title)
        {
            using (SHA256 h = SHA256.Create()) return Prefix + BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(title)), 0, 12).Replace("-", "").ToLowerInvariant();
        }
        public static bool IsId(string id)
        {
            if (id == null || id.Length != Prefix.Length + 24 || !id.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            for (int i = Prefix.Length; i < id.Length; i++) if ("0123456789abcdef".IndexOf(id[i]) < 0) return false;
            return true;
        }

        // Is something working in there that isn't known yet? Then it's worth looking for a new task's log right away.
        public bool HasNew(List<ChatRow> rows, ChatRow open, Func<string, bool> isTask)
        {
            if (open != null && open.State != "idle" && !isTask(open.Title) && !chats.ContainsKey(IdOf(open.Title))) return true;
            if (rows != null) foreach (ChatRow r in rows) if (r.State != "idle" && !isTask(r.Title) && !chats.ContainsKey(IdOf(r.Title))) return true;
            return false;
        }

        // rows: null if the list can't be seen. open: the chat on the screen, or null. still: the window is minimized, and may not keep its list up to date.
        // isTask: is this the name of a Codex task? Those have logs, which say more. unnamed: a running task has no name yet,
        // so a new row could be that one. pets: the names of chats that have a pet already.
        public List<GptTask> Update(List<ChatRow> rows, ChatRow open, bool still, Func<string, bool> isTask, bool unnamed, ICollection<string> pets, DateTime started, DateTime now)
        {
            if (started != appStarted) { chats.Clear(); starting.Clear(); appStarted = started; }   // whatever ran before is gone
            if (rows != null || open != null)
            {
                bool listed = rows != null;
                rows = rows ?? new List<ChatRow>();
                // Listed twice (pinned, say), or two chats with one name: they share a pet, and what needs you most decides.
                Dictionary<string, ChatRow> byName = new Dictionary<string, ChatRow>();
                foreach (ChatRow r in rows)
                {
                    ChatRow o;
                    if (!byName.TryGetValue(r.Title, out o) || Rank(r.State) < Rank(o.State)) byName[r.Title] = r;
                }
                // The open one says it itself, whether it's in the list or not. It's on the screen, so not unread.
                bool hidden = open != null && !byName.ContainsKey(open.Title);
                if (open != null)
                {
                    ChatRow o;
                    byName.TryGetValue(open.Title, out o);
                    byName[open.Title] = new ChatRow { Title = open.Title, State = o != null && o.State != "idle" ? o.State : open.State, Was = o != null && o.Was != null ? o.Was : listedBefore.Contains(open.Title) ? null : open.Was };
                }
                if (listed) { listedBefore = new HashSet<string>(); foreach (ChatRow r in rows) listedBefore.Add(r.Title); }
                foreach (ChatRow r in byName.Values)
                {
                    // A new chat gets its name while the first reply is being written.
                    Chat c; string id = r.Was != null ? IdOf(r.Was) : null, to = IdOf(r.Title);
                    if (id != null && !byName.ContainsKey(r.Was) && chats.TryGetValue(id, out c) && !chats.ContainsKey(to))
                    {
                        chats.Remove(id); chats[to] = c;
                        if (c.OldId == null) c.OldId = id;
                        c.Title = r.Title;
                    }
                }
                // A chat that had no name yet, and isn't there any more: it comes back under its name.
                if (open != null && !byName.ContainsKey("New chat")) chats.Remove(IdOf("New chat"));
                foreach (string title in pets)
                    if (title != "New chat" && byName.ContainsKey(title) && !chats.ContainsKey(IdOf(title))) chats[IdOf(title)] = new Chat { Title = title, State = "done", Last = now, Seen = now };
                foreach (KeyValuePair<string, Chat> kv in new List<KeyValuePair<string, Chat>>(chats))
                {
                    Chat c = kv.Value; ChatRow r;
                    if (isTask(c.Title)) { chats.Remove(kv.Key); continue; }
                    if (!byName.TryGetValue(c.Title, out r))
                    {
                        if (!listed || c.Hidden) continue;   // no news
                        // Archived, deleted, or in a folder you closed. Not at once: the list is rebuilt now and then.
                        if (c.Misses++ == 0) c.GoneSince = now;
                        if (c.Misses >= 3 && (now - c.GoneSince).TotalSeconds >= 5) chats.Remove(kv.Key);
                        continue;
                    }
                    c.Misses = 0; c.Unread = r.Unread;
                    bool only = hidden && c.Title == open.Title;
                    c.Hidden = only && (c.Hidden || listed);
                    if (!still) c.Seen = now;
                    if (r.State != "idle") { c.State = r.State; c.Last = now; c.Quiet = 0; }
                    // Going from one chat to another, the Stop button can be gone for a moment.
                    else if (only && c.State != "done" && ++c.Quiet < 2) continue;
                    else if (c.State != "done") { c.State = "done"; c.Last = c.Ended = now; }
                }
                foreach (string title in new List<string>(starting.Keys)) { ChatRow r; if (!byName.TryGetValue(title, out r) || r.State == "idle") starting.Remove(title); }
                foreach (ChatRow r in byName.Values)
                {
                    if (r.State == "idle" || isTask(r.Title) || chats.ContainsKey(IdOf(r.Title))) continue;
                    DateTime first;
                    if (!starting.TryGetValue(r.Title, out first)) { starting[r.Title] = now; continue; }
                    if (unnamed || (now - first).TotalSeconds < 3) continue;
                    starting.Remove(r.Title);
                    chats[IdOf(r.Title)] = new Chat { Title = r.Title, State = r.State, Unread = r.Unread, Last = now, Seen = now, Hidden = listed && hidden && r.Title == open.Title };
                }
            }
            List<GptTask> l = new List<GptTask>();
            foreach (KeyValuePair<string, Chat> kv in chats)
            {
                Chat c = kv.Value;
                if (now - c.Seen > Believed && (c.State != "done" || (c.Hidden && !c.Unread))) continue;   // nobody knows any more
                l.Add(new GptTask { Id = kv.Key, Title = c.Title, State = c.State, LastUtc = c.Last, EndedUtc = c.Ended, Chat = true, Looked = !c.Unread, OldId = c.OldId });
                c.OldId = null;
            }
            return l;
        }

        static int Rank(string st) { return st == "needs" ? 0 : st == "working" ? 1 : 2; }
    }
}
