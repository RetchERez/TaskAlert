using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace TaskAlert
{
    // "Set Up My Deck": puts the deck plugin where the deck's own app looks for it, and on a Ulanzi deck adds a page of
    // TaskAlert keys if you want one. Only when you click the button; it never starts, closes or contacts that app.
    class DeckApp
    {
        public string Name, Folder, Plugins, Plugin, Running;
        public string[] Files;

        public static readonly DeckApp[] All = {
            new DeckApp { Name = "Ulanzi Studio", Folder = @"Ulanzi\UlanziDeck", Plugins = "Plugins", Plugin = "com.ulanzi.taskalert.ulanziPlugin", Running = "UlanziDeck", Files = DeckFiles.Ulanzi },
            new DeckApp { Name = "Stream Deck", Folder = @"Elgato\StreamDeck", Plugins = "Plugins", Plugin = "com.retch.taskalert.sdPlugin", Running = "StreamDeck", Files = null },   // Elgato's own way is a file you double-click
            // Its program has another name for each brand, so it can't be told if it's running.
            new DeckApp { Name = "Stream Dock", Folder = @"HotSpot\StreamDock", Plugins = "plugins", Plugin = "com.retch.taskalert.sdPlugin", Running = "", Files = DeckFiles.StreamDock } };

        public static List<DeckApp> Found(string appData)
        {
            List<DeckApp> l = new List<DeckApp>();
            foreach (DeckApp a in All) if (Directory.Exists(Path.Combine(appData, a.Folder))) l.Add(a);
            return l;
        }

        public bool IsRunning()
        {
            if (Running.Length == 0) return false;
            Process[] p = Process.GetProcessesByName(Running);
            foreach (Process x in p) x.Dispose();
            return p.Length > 0;
        }

        public bool HasPlugin(string appData) { return Directory.Exists(Path.Combine(appData, Folder, Plugins, Plugin)); }

        // Writes the plugin's files. Nothing else in the deck app's folder is touched.
        public void Install(string appData)
        {
            string dir = Path.Combine(appData, Folder, Plugins, Plugin);
            for (string d = dir; d.Length > appData.Length; d = Path.GetDirectoryName(d)) DeckPage.NoLink(d);
            for (int i = 0; i < Files.Length; i += 2)
            {
                string f = Path.Combine(dir, Files[i]);
                Directory.CreateDirectory(Path.GetDirectoryName(f));
                DeckPage.NoLink(Path.GetDirectoryName(f));
                DeckPage.Put(f, f.EndsWith(".png") ? Convert.FromBase64String(Files[i + 1]) : new UTF8Encoding(false).GetBytes(Files[i + 1]));
            }
        }
    }

    // A page of TaskAlert keys after the last one, in Ulanzi Studio's own page files. Ulanzi Studio has to be closed: it
    // reads them when it starts and writes them while it runs.
    class DeckPage
    {
        const string Ours = "com.ulanzi.ulanzistudio.taskalert", Prev = "com.ulanzi.ulanzideck.page.prev", Next = "com.ulanzi.ulanzideck.page.next", Window = "com.ulanzi.ulanzideck.smallwindow.";
        const int MaxFile = 4 << 20;
        readonly string deck, profile;       // Ulanzi Studio's folder; the one deck's folder in it
        readonly List<string> pages = new List<string>();
        Dictionary<string, object> top;

        public string Why = "";              // why a page can't be added; empty = it can
        public int Number { get { return pages.Count + 1; } }

        DeckPage(string appData) { deck = Path.Combine(appData, @"Ulanzi\UlanziDeck"); profile = OnlyOne(Path.Combine(deck, "ProfilesV2")); }
        static string OnlyOne(string dir)
        {
            string[] d = Directory.Exists(dir) ? Directory.GetDirectories(dir, "*.ulanziProfile") : new string[0];
            return d.Length == 1 ? d[0] : "";
        }

        // Looks, and changes nothing.
        public static DeckPage Look(string appData)
        {
            DeckPage p = new DeckPage(appData);
            try { p.Read(); }
            catch (Exception) { p.Why = "TaskAlert can't read this deck's pages."; }
            return p;
        }

        void Read()
        {
            if (profile.Length == 0) { Why = "This works with one deck that has one profile."; return; }
            NoLink(profile);
            top = Load(Path.Combine(profile, "manifest.json"));
            if (!Text(Part(top, "Device"), "Model").StartsWith("D200", StringComparison.Ordinal)) { Why = "This deck has another layout."; return; }
            foreach (object o in (object[])Part(top, "Pages")["Pages"])
            {
                Guid g;
                if (!Guid.TryParse(o as string, out g)) throw new InvalidDataException();
                pages.Add((string)o);
            }
            if (pages.Count == 0) throw new InvalidDataException();
            bool back = false;
            foreach (string id in pages)
            {
                NoLink(Dir(id));
                foreach (KeyValuePair<string, object> k in Keys(Load(FileOf(id))))
                {
                    string a = Text(k.Value, "Action");
                    if (a.StartsWith(Ours + ".", StringComparison.Ordinal)) { Why = "Page " + (pages.IndexOf(id) + 1) + " already has TaskAlert keys."; return; }
                    if (a == Prev && !IsBig(k.Key)) back = true;
                }
            }
            // Without one you couldn't leave the new page from the deck itself.
            if (!back) Why = "Your pages have no Previous Page button to copy.";
        }

        // Adds the page. A copy of the two files it changes is kept first. Returns where.
        public string Add()
        {
            if (Why.Length > 0) throw new InvalidOperationException(Why);
            string id = Guid.NewGuid().ToString(), last = pages[pages.Count - 1];
            string kept = Path.Combine(deck, "bak", "TaskAlert-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture));
            Directory.CreateDirectory(kept);
            File.Copy(Path.Combine(profile, "manifest.json"), Path.Combine(kept, "manifest.json"), true);
            File.Copy(FileOf(last), Path.Combine(kept, last + ".json"), true);

            Dictionary<string, object> end = Load(FileOf(last)), keys = new Dictionary<string, object>();
            object next = null; string nextAt = "", from = "";
            foreach (string p in pages)
            {
                Dictionary<string, object> had = Keys(Load(FileOf(p)));
                foreach (KeyValuePair<string, object> k in had)
                {
                    if (IsBig(k.Key)) continue;
                    string a = Text(k.Value, "Action");
                    if (a == Prev && from.Length == 0) { from = p; keys[k.Key] = Copy(k.Value, p, id); }
                    if (a == Next && next == null) { next = k.Value; nextAt = k.Key; }
                }
            }
            // The wide window at the bottom right, as on the page the button came from
            object wide;
            if (Keys(Load(FileOf(from))).TryGetValue("3_2", out wide) && Text(wide, "Action").StartsWith(Window, StringComparison.Ordinal)) keys["3_2"] = Copy(wide, from, id);

            string plugin = Path.Combine(deck, "Plugins", DeckApp.All[0].Plugin);
            for (int row = 0; row < 3; row++)
                for (int c = 0; c < 5; c++)
                {
                    if (!IsBig(c + "_" + row)) continue;
                    keys[c + "_" + row] = Map("Action", Ours + ".session", "ActionID", Guid.NewGuid().ToString(), "ActionParam", new Dictionary<string, object>(), "LinkedTitle", true, "Name", "Task",
                        "Plugin", Map("Name", "TaskAlert", "UUID", Ours, "Version", Program.Version),
                        "ViewParam", new object[] { Map("Icon", Slashes(Path.Combine(plugin, @"resources\blank.png")), "IconRel", "", "Text", "") });
                }
            Directory.CreateDirectory(Path.Combine(Dir(id), "Images")); Directory.CreateDirectory(Path.Combine(Dir(id), "Files"));
            Save(FileOf(id), Map("Controllers", new object[] { Map("Actions", new Dictionary<string, object>(), "Type", "Encoder"), Map("Actions", keys, "Type", "Keypad") }, "Icon", "", "Name", ""));

            // The page before it needs a way there.
            Dictionary<string, object> lastKeys = Keys(end);
            bool changed = false;
            if (next != null && !lastKeys.ContainsKey(nextAt))
            {
                bool has = false;
                foreach (object k in lastKeys.Values) if (Text(k, "Action") == Next) has = true;
                if (!has) { lastKeys[nextAt] = Copy(next, "", last); Save(FileOf(last), end); changed = true; }
            }
            try
            {
                Dictionary<string, object> list = Part(top, "Pages");
                List<object> all = new List<object>((object[])list["Pages"]); all.Add(id);
                list["Pages"] = all.ToArray(); list["Current"] = id;
                Save(Path.Combine(profile, "manifest.json"), top);
            }
            catch
            {
                if (changed) File.Copy(Path.Combine(kept, last + ".json"), FileOf(last), true);
                throw;
            }
            return kept;
        }

        // The 13 square keys; 3_2 is the wide window, and row 3 the small buttons and knobs.
        static bool IsBig(string at) { return at.Length == 3 && at[1] == '_' && ((at[0] >= '0' && at[0] <= '4' && (at[2] == '0' || at[2] == '1')) || (at[0] >= '0' && at[0] <= '2' && at[2] == '2')); }
        string Dir(string id) { return Path.Combine(profile, "Profiles", id); }
        string FileOf(string id) { return Path.Combine(Dir(id), "manifest.json"); }
        static string Slashes(string p) { return p.Replace('\\', '/'); }

        // Another page's button with an id of its own, and its picture if that page keeps one.
        object Copy(object key, string from, string to)
        {
            Dictionary<string, object> k = (Dictionary<string, object>)Json().DeserializeObject(Json().Serialize(key));
            k["ActionID"] = Guid.NewGuid().ToString();
            object v;
            if (from.Length > 0 && k.TryGetValue("ViewParam", out v) && v is object[])
                foreach (object o in (object[])v)
                {
                    string rel = Text(o, "IconRel");
                    if (rel.Length == 0 || rel.Contains("..") || rel.Contains(":") || rel.StartsWith("/") || rel.StartsWith("\\")) continue;
                    string a = Path.Combine(Dir(from), rel), b = Path.Combine(Dir(to), rel);
                    if (!File.Exists(a)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(b));
                    if (!File.Exists(b)) File.Copy(a, b);
                    ((Dictionary<string, object>)o)["Icon"] = Slashes(b);
                }
            return k;
        }

        static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = MaxFile, RecursionLimit = 60 }; }
        static Dictionary<string, object> Load(string f)
        {
            string t = SafeFile.ReadSmall(f, MaxFile);
            if (t == null) throw new InvalidDataException();
            return (Dictionary<string, object>)Json().DeserializeObject(t);
        }
        static void Save(string f, object o) { Put(f, new UTF8Encoding(false).GetBytes(Json().Serialize(o))); }
        static Dictionary<string, object> Part(Dictionary<string, object> d, string name) { return (Dictionary<string, object>)d[name]; }
        static string Text(object o, string name)
        {
            Dictionary<string, object> d = o as Dictionary<string, object>; object v;
            return d != null && d.TryGetValue(name, out v) ? v as string ?? "" : "";
        }
        static Dictionary<string, object> Keys(Dictionary<string, object> page)
        {
            foreach (object c in (object[])page["Controllers"])
                if (Text(c, "Type") == "Keypad")
                {
                    Dictionary<string, object> d = (Dictionary<string, object>)c; object a;
                    if (!d.TryGetValue("Actions", out a) || a == null) d["Actions"] = a = new Dictionary<string, object>();
                    return (Dictionary<string, object>)a;
                }
            throw new InvalidDataException();
        }
        static Dictionary<string, object> Map(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        // All or nothing: a new file first, then in place of the old one.
        internal static void Put(string path, byte[] bytes)
        {
            string tmp = path + ".new";
            File.WriteAllBytes(tmp, bytes);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
        // A folder that leads somewhere else isn't written through.
        internal static void NoLink(string dir)
        {
            if (Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) throw new IOException("This folder leads somewhere else: " + Path.GetFileName(dir));
        }
    }

    partial class AlertContext
    {
        DeckWindow deckWindow;
        void ShowDeckWindow()
        {
            if (deckWindow == null || deckWindow.IsDisposed)
            {
                deckWindow = new DeckWindow(this, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
                deckWindow.Show();
            }
            if (deckWindow.WindowState == FormWindowState.Minimized) deckWindow.WindowState = FormWindowState.Normal;
            deckWindow.Activate();
        }

        class DeckWindow : OptionsWindow
        {
            readonly string appData;
            readonly List<DeckApp> found;
            readonly System.Windows.Forms.Timer look = new System.Windows.Forms.Timer();
            Button go; Label status; CheckBox page; Label pageNote;
            DeckApp deck;
            bool finished;

            public DeckWindow(AlertContext app, string appData) : base(app, "Set Up My Deck")
            {
                this.appData = appData;
                found = DeckApp.Found(appData);
                Column(this);
                Button close = new Button(); close.Text = "Close"; close.Size = new Size(Px(86), Px(27)); close.Click += delegate { Close(); };
                if (found.Count == 0)
                {
                    Header("No Deck App Found");
                    Note("TaskAlert works with Ulanzi Studio, Elgato's Stream Deck app, and the Stream Dock app for Mirabox, Ajazz and Fifine. Install your deck's app, open it once, then come back here.", 4);
                }
                else
                {
                    deck = found[0];
                    Header("Your Pets on Your Deck");
                    Note("Shows your pets on your deck's keys. Keys you already have stay as they are.", 4);
                    if (found.Count > 1)
                    {
                        List<string> names = new List<string>();
                        foreach (DeckApp a in found) names.Add(a.Name);
                        Choice("Deck App:", Pick(names.ToArray(), 0, delegate (int i) { deck = found[i]; finished = false; LookAgain(); }));
                    }
                    page = Box("Add a Page of TaskAlert Keys After the Last One", false, delegate { }, false);
                    pageNote = Gray(22);
                    status = Gray(4); status.ForeColor = SystemColors.ControlText; status.MinimumSize = new Size(Px(400), 3 * Font.Height);
                    look.Interval = 700; look.Tick += delegate { Refresh(false); };
                    LookAgain();
                    look.Start();
                    go = new Button(); go.Text = "Set Up"; go.Size = new Size(Px(86), Px(27)); go.Click += delegate { Run(); };
                }
                Size need = col.PreferredSize + new Size(Px(24), Px(16));
                close.Location = new Point(need.Width - close.Width - Px(12), need.Height + Px(4));
                if (go != null) { go.Location = new Point(close.Left - go.Width - Px(8), close.Top); Controls.Add(go); AcceptButton = go; LookAgain(); }
                Controls.Add(close); CancelButton = close;
                ClientSize = new Size(need.Width, close.Bottom + Px(12));
            }

            Label Gray(int indent)
            {
                Label l = new Label(); l.AutoSize = true; l.MaximumSize = new Size(Px(400), 0); l.MinimumSize = new Size(0, 2 * Font.Height);
                l.ForeColor = SystemColors.GrayText; l.Margin = new Padding(Px(indent), 0, 0, Px(6));
                col.Controls.Add(l);
                return l;
            }

            // What this deck can have: the ready-made page is for Ulanzi decks.
            void LookAgain()
            {
                bool ulanzi = deck == DeckApp.All[0];
                page.Visible = pageNote.Visible = deck.Files != null;
                if (go != null) go.Visible = deck.Files != null;
                DeckPage p = ulanzi ? DeckPage.Look(appData) : null;
                page.Enabled = ulanzi && p.Why.Length == 0; page.Checked = page.Enabled;
                pageNote.Text = !ulanzi ? "Only for Ulanzi decks. On yours, drag Task onto any keys after this."
                    : p.Why.Length > 0 ? p.Why + " You can drag Task onto any keys, on any page."
                    : "It becomes page " + p.Number + ". Your last page gets a Next button if it has none.";
                Refresh(false);
            }

            void Refresh(bool force)
            {
                if (finished || status == null) return;
                bool open = deck.IsRunning();
                string s = deck.Files == null ? "Download TaskAlert.streamDeckPlugin from the page where you got TaskAlert and double-click it. Stream Deck installs it. Then drag Task onto any keys, on any page."
                    : open ? "First close " + deck.Name + " completely: right-click its icon by the clock and choose Quit or Exit. This window notices."
                    : deck.Running.Length == 0 ? "First close " + deck.Name + " completely. If its icon is still by the clock, quit it there too. Then click Set Up."
                    : deck.Name + " is closed. Click Set Up.";
                if (status.Text != s) status.Text = s;
                if (go != null && go.Enabled == open) go.Enabled = !open;
            }

            void Run()
            {
                if (deck.Files == null || finished || deck.IsRunning()) return;
                bool added = false;
                try
                {
                    deck.Install(appData);
                    if (page.Checked && page.Enabled) { DeckPage.Look(appData).Add(); added = true; }
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Your deck couldn't be set up:\n\n" + ex.Message, "TaskAlert", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    return;
                }
                finished = true; go.Enabled = false; page.Enabled = false;
                status.Text = "Done. Open " + deck.Name + " again" + (added ? " and your pets are on the new page." : ", then drag Task from the TaskAlert group onto any keys, on any page.");
            }

            protected override void Dispose(bool disposing) { if (disposing) look.Dispose(); base.Dispose(disposing); }
        }
    }
}
