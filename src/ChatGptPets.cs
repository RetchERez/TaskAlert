using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TaskAlert
{
    // ChatGPT's tasks and chats as pets. They use the same pets, alerts and menus as Claude's sessions (see Pets.cs); only
    // where they come from differs: Codex tasks have logs that say everything, ordinary chats only show in ChatGPT's window.
    partial class AlertContext
    {
        const string GptKey = "ChatGPT:";
        static readonly GptLogs gptLogs = new GptLogs();
        readonly GptChats gptChats = new GptChats();
        volatile string[] chatPets = new string[0];   // the names of chats that have a pet
        DateTime startedUtc = DateTime.UtcNow;   // or when ChatGPT's pets were last switched on
        bool gptWasShown = true, gptScanning = false;
        string gptError = "";
        volatile bool openingChat = false;
        string gptState = "off";     // off | ready | working | needs
        bool gptInFront = false;     // at the last scan
        // Tasks whose finished reply has had its pet, and when that reply ended. A pet you removed doesn't come back for it.
        readonly Dictionary<string, DateTime> gptDone = new Dictionary<string, DateTime>();
        readonly Dictionary<string, string> closedNames = new Dictionary<string, string>();   // the names of closed pets, for the menu
        readonly HashSet<string> gptAgain = new HashSet<string>();   // closed pets asked for again from the menu
        volatile bool gptUnseen = false;   // a finished task hasn't been looked at yet

        class GptScan { public ChatGptApp.Found App; public List<GptTask> Tasks; public string Open; }

        // Runs beside the window, like Claude's scan.
        GptScan ReadGpt(Settings s)
        {
            GptScan g = new GptScan();
            g.App = s.ShowChatGpt ? ChatGptApp.Find() : new ChatGptApp.Found();
            if (!g.App.Running) return g;
            List<ChatRow> rows = ChatList.Read(g.App.Hwnd, gptLogs.IsTask);
            ChatRow open = OpenChat.Read(g.App.Hwnd);
            if (gptChats.HasNew(rows, open, gptLogs.IsTask)) gptLogs.Hurry();
            g.Tasks = gptLogs.Read(DateTime.UtcNow, g.App.Started);
            bool unnamed = g.Tasks.Exists(delegate (GptTask t) { return t.State != "done" && t.Title.Length == 0; });
            g.Tasks.AddRange(gptChats.Update(rows, open, Native.IsIconic(g.App.Hwnd), gptLogs.IsTask, unnamed, chatPets, g.App.Started, DateTime.UtcNow));
            // Which task is on screen only matters while one waits to be looked at.
            if (g.App.Foreground && gptUnseen) g.Open = OpenTaskReader.Read();
            return g;
        }

        void TickGpt(Settings s)
        {
            if (gptScanning) return;
            gptScanning = true;
            List<string> chats = new List<string>();
            foreach (SessionPet p in pets) if (p.Active && GptChats.IsId(p.Id)) chats.Add(p.Title);
            chatPets = chats.ToArray();
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                GptScan g = null;
                string err = "";
                try { g = ReadGpt(s); }
                catch (Exception ex) { err = ex.GetType().Name; }
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        gptScanning = false;
                        gptError = err;
                        if (!settings.ShowChatGpt) g = new GptScan { App = new ChatGptApp.Found() };   // switched off meanwhile
                        if (g != null) ApplyGpt(g);
                        ShowOverall();
                    });
                }
                catch { gptScanning = false; }
            });
        }

        // An app was switched on or off: its pets go, or are looked for, at once.
        void AppsChanged()
        {
            if (!settings.ShowClaude) { Apply(new ScanResult()); ApplyClaudeChats(false, false, null, new List<ClaudeChat>()); }
            if (!settings.ShowChatGpt) ApplyGpt(new GptScan { App = new ChatGptApp.Found() });
            if (!settings.ShowTerminal) ApplyTerminals(new List<TermSession>());
            ShowOverall();
            Tick();
        }

        void ApplyGpt(GptScan g)
        {
            gptInFront = g.App.Foreground;
            bool changed = false;
            if (!g.App.Running)
            {
                foreach (SessionPet p in pets)
                    if (p.Active && p.Gpt && p.State != "off") { SetPetState(p, "off", false); p.Icon.Visible = false; }
                gptState = "off";
                return;
            }
            bool alertOk = !settings.OnlyWhenUnfocused || !g.App.Foreground;
            Dictionary<string, GptTask> now = new Dictionary<string, GptTask>();
            HashSet<string> looked = new HashSet<string>();   // chats you've seen the end of, going by ChatGPT itself
            foreach (GptTask t in g.Tasks)
            {
                now[t.Id] = t;
                if (t.Looked && g.App.Foreground) looked.Add(t.Id);
                if (t.OldId != null) ChatRenamed(t);
            }
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Gpt) continue;
                GptTask t;
                if (!now.TryGetValue(p.Id, out t))
                {
                    // Archived or deleted in ChatGPT.
                    if (++p.Misses >= 3) { p.Active = false; p.State = ""; p.Unseen = false; p.Icon.Visible = false; changed = true; }
                    continue;
                }
                now.Remove(p.Id);
                p.Misses = 0;
                string st = t.State == "done" ? "idle" : t.State, title = GptTitle(t);
                bool back = p.State == "off";
                if (back) { p.State = ""; ShowIcon(p); }
                if (p.Title != title) { p.Title = title; changed = true; SetPetTip(p); }
                if (p.Background != t.Background) { p.Background = t.Background; SetPetTip(p); }
                if (st == "idle" && t.EndedUtc != DateTime.MinValue) gptDone[p.Id] = t.EndedUtc;
                if (st == p.State) p.QuietSince = DateTime.MinValue;
                else if (Calming(p, st)) { if (Settled(p)) SetPetState(p, st, alertOk); }
                else { p.QuietSince = DateTime.MinValue; SetPetState(p, st, alertOk && !back); }
                if (back && st == "idle" && t.EndedUtc != DateTime.MinValue) { p.Since = t.EndedUtc; p.NoTime = false; SetPetTip(p); }
            }
            GptTask latest = null;
            foreach (GptTask t in g.Tasks) if (!t.Chat) if (latest == null || t.LastUtc > latest.LastUtc) latest = t;
            foreach (GptTask t in now.Values)
            {
                string st = t.State == "done" ? "idle" : t.State, key = GptKey + t.Id, closedAt;
                bool again = false;
                if (closedPets.TryGetValue(key, out closedAt))
                {
                    if (closedAt == st) continue;
                    closedPets.Remove(key); closedNames.Remove(key);
                }
                else if (!(again = gptAgain.Remove(t.Id)) && !IsCurrent(t, startedUtc, t == latest, gptDone)) continue;
                SessionPet p = FreePet(GptTitle(t), t.Id);
                if (p == null) break;
                p.Active = true; p.Misses = 0; p.Title = p.Row = GptTitle(t); p.State = ""; p.Background = t.Background;
                ShowIcon(p);
                SetPetState(p, st, alertOk && st == "needs");
                if (st == "idle")
                {
                    gptDone[t.Id] = t.EndedUtc;
                    p.Since = t.EndedUtc; p.NoTime = false;
                    if (t.EndedUtc > startedUtc && !again) p.Unseen = true;   // over before it was seen working
                    SetPetTip(p);
                }
                changed = true;
            }
            gptUnseen = false; gptState = "ready";
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Gpt) continue;
                if (p.Unseen && (p.Id == g.Open || (Green(p.State) && looked.Contains(p.Id)))) MarkSeen(p);
                if (p.Unseen) gptUnseen = true;
                if (p.State == "needs" || (p.State == "working" && gptState != "needs")) gptState = p.State;
            }
            if (changed) SavePets();
        }

        // A chat goes by its name, so its pet has to follow when that changes.
        void ChatRenamed(GptTask t)
        {
            string from = GptKey + t.OldId, to = GptKey + t.Id, closedAt;
            foreach (SessionPet p in pets) if (p.Active && p.Id == t.OldId) p.Id = t.Id;
            if (closedPets.TryGetValue(from, out closedAt)) { closedPets.Remove(from); closedNames.Remove(from); closedPets[to] = closedAt; closedNames[to] = t.Title; }
            if (!Settings.InList(settings.Muted, from) && !Settings.InList(settings.Kept, from)) return;
            settings.Muted = Settings.Renamed(settings.Muted, from, to);
            settings.Kept = Settings.Renamed(settings.Kept, from, to);
            SaveSettings();
        }

        // What ChatGPT's pets may be saved under.
        static bool IsGptId(string id) { return ChatGptApp.TaskLink(id) != null || GptChats.IsId(id); }

        // Only what is going on now gets a new pet, never an old chat: something working, a question from the last hour or
        // since, and a reply that ended while this app was running or in the 3 hours before. The latest task counts for a day,
        // so there's something to see when you start the app after ChatGPT has finished.
        // Nothing from before you signed in to Windows.
        static bool IsCurrent(GptTask t, DateTime started, bool latest, Dictionary<string, DateTime> had)
        {
            if (t.State == "working") return true;
            if ((t.State == "needs" ? t.LastUtc : t.EndedUtc) < SignIn.Utc) return false;
            if (t.State == "needs") return t.LastUtc > started.AddHours(-1);
            DateTime ended;
            return t.EndedUtc > started.AddHours(latest ? -24 : -3) && !(had.TryGetValue(t.Id, out ended) && t.EndedUtc <= ended);
        }

        static string GptTitle(GptTask t) { string s = Settings.CleanName(t.Title); return s.Length > 0 ? s : "New task"; }

        void OpenGpt(SessionPet p)
        {
            MarkSeen(p);
            if (GptChats.IsId(p.Id))
            {
                // Chats have no address of their own that's known here: bring ChatGPT to the front, and click it in the list.
                ChatGptApp.Found f = ChatGptApp.Find();
                if (!ChatGptApp.Show()) { NoGptWindow(); return; }
                string title = p.Title;
                if (openingChat) return;   // one click at a time
                openingChat = true;
                System.Threading.ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        // Right after the window is back on screen, its list can take a moment.
                        bool ok = false;
                        for (int i = 0; i < 3 && !(ok = ChatList.Open(f.Hwnd, title)); i++)
                        {
                            ChatRow at = OpenChat.Read(f.Hwnd);
                            if (at != null && at.Title == title) return;   // it's on the screen already
                            System.Threading.Thread.Sleep(300);
                        }
                        if (!ok) ok = ChatList.OpenHidden(f.Hwnd, title);
                        Log.Write("open: " + (ok ? "opened " : "ChatGPT's list doesn't show ") + Log.Name(title));
                        if (ok) return;
                        invoker.BeginInvoke((MethodInvoker)delegate { Popup(BalloonIcon(), "Can't find this chat in ChatGPT's list",
                            "It may have been renamed, archived or deleted, or ChatGPT's sidebar is closed.", false, null); });
                    }
                    catch (Exception ex) { Log.Trouble("open: " + Log.Why(ex)); }
                    finally { openingChat = false; }
                });
                return;
            }
            if (!ChatGptApp.OpenTask(p.Id)) { Log.Write("open: ChatGPT couldn't open the task"); NoGptWindow(); }
        }

        void NoGptWindow()
        {
            Popup(BalloonIcon(), "ChatGPT's window isn't open", "Open ChatGPT, then try again.", false, null);
        }

        string ShownClosed(string key)
        {
            if (key.StartsWith(GptKey, StringComparison.Ordinal) && Hiding) return "Task " + Log.Number(key);
            string name;
            return Shown(closedNames.TryGetValue(key, out name) ? name : key);
        }

        // A closed pet, clicked in the menu.
        void ShowAgain(string key)
        {
            closedPets.Remove(key); closedNames.Remove(key);
            if (key.StartsWith(GptKey, StringComparison.Ordinal)) gptAgain.Add(key.Substring(GptKey.Length));
            else if (key.StartsWith(TermKey, StringComparison.Ordinal)) termAgain.Add(key.Substring(TermKey.Length));
            else if (key.StartsWith(ChatKey, StringComparison.Ordinal)) chatAgain.Add(key.Substring(ChatKey.Length));
            else if (state != "off")
            {
                // Green until the next look says otherwise: Claude's list has nothing to say about a session you've read.
                SessionPet p = FreePet(key, null);
                if (p != null)
                {
                    p.Active = true; p.Title = p.Row = key; p.State = "";
                    ShowIcon(p);
                    SetPetState(p, "idle", false);
                    SavePets();
                }
            }
            Log.Write("pet: shown again");
            Tick();
        }

        // The red pet that has waited longest.
        SessionPet LongestWaiting()
        {
            SessionPet first = null;
            foreach (SessionPet p in pets) if (p.Active && p.State == "needs" && (first == null || p.Since < first.Since)) first = p;
            return first;
        }

        Icon StillFor(SessionPet p) { return ArtOf(p).Still[p.State == "needs" ? "needs" : p.State == "working" || p.Background > 0 ? "working" : p.State == "off" ? "off" : "ready"]; }
        Icon MainStill() { return (state == "off" && termState == "off" && chatState == "off" && gptState != "off" ? gptArt : claudeArt).Still[Overall]; }
    }
}
