// Feeds made-up Claude sessions and ChatGPT tasks through the app's own code and checks what the pets do. It runs on a
// desktop of its own that nobody sees, with its settings in a temporary folder. Built and run by tools\test-pets.ps1.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TaskAlert
{
    static class PetTests
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateDesktop(string name, IntPtr a, IntPtr b, int flags, uint access, IntPtr c);
        [DllImport("user32.dll")] static extern bool SetThreadDesktop(IntPtr desktop);
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
        static int checks, fails;
        static AlertContext app;
        static string dir, deckOut;   // deckOut: where to leave a sample of what the deck gets, if asked

        static void Check(bool ok, string what) { checks++; if (!ok) { fails++; Console.WriteLine("FAIL " + what); } }
        static object Get(object o, string name) { return (o is Type ? (Type)o : o.GetType()).GetField(name, Any).GetValue(o is Type ? null : o); }
        static void Set(object o, string name, object v) { o.GetType().GetField(name, Any).SetValue(o, v); }
        static object Call(object o, string name, params object[] args) { return (o is Type ? (Type)o : o.GetType()).GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(o is Type ? null : o, args); }

        // ---- What the scans would have found ----
        static readonly DateTime now = DateTime.UtcNow;
        static GptTask Task(int n, string state, int background, double endedMinutesAgo)
        {
            GptTask t = new GptTask();
            t.Id = Id(n); t.Title = "Task " + n; t.State = state; t.Background = background;
            t.LastUtc = now.AddMinutes(-endedMinutesAgo); t.EndedUtc = now.AddMinutes(-endedMinutesAgo);
            return t;
        }
        static string Id(int n) { return "00000000-0000-0000-0000-" + n.ToString("000000000000"); }
        static void Gpt(bool front, string open, params GptTask[] tasks) { Feed(true, front, open, tasks); }
        static void Feed(bool running, bool front, string open, GptTask[] tasks)
        {
            Type scan = typeof(AlertContext).GetNestedType("GptScan", Any);
            object g = Activator.CreateInstance(scan);
            ChatGptApp.Found f = new ChatGptApp.Found(); f.Running = running; f.Foreground = front;
            Set(g, "App", f); Set(g, "Tasks", new List<GptTask>(tasks)); Set(g, "Open", open);
            Call(app, "ApplyGpt", g); Call(app, "ShowOverall");
        }
        static void Claude(params string[] nameAndState)
        {
            ScanResult r = new ScanResult(); r.State = "ready"; r.SawRows = true;
            for (int i = 0; i < nameAndState.Length; i += 2)
            {
                SessionInfo si = new SessionInfo(); si.Title = nameAndState[i]; si.Row = nameAndState[i]; si.State = nameAndState[i + 1];
                r.RowNames.Add(si.Row); r.RowTitles.Add(si.Title);
                if (si.State != "") r.Sessions.Add(si);
                if (si.State == "needs" || (si.State == "working" && r.State != "needs")) r.State = si.State;
            }
            Call(app, "Apply", r); Call(app, "ShowOverall");
        }
        static void ClaudeClosed() { Call(app, "Apply", new ScanResult()); Call(app, "ShowOverall"); }

        // ---- What came of it: "Task 1=working Name=idle" in the order the pets were made ----
        static List<object> Pets() { return ((System.Collections.IEnumerable)Get(app, "pets")).Cast<object>().Where(p => (bool)Get(p, "Active")).ToList(); }
        static string States() { return string.Join(" ", Pets().Select(p => Get(p, "Title") + "=" + Get(p, "State") + ((bool)Get(p, "Unseen") ? "*" : "")).ToArray()); }
        static object Pet(string title) { return Pets().First(p => (string)Get(p, "Title") == title); }
        static string Tip(string title) { return ((NotifyIcon)Get(Pet(title), "Icon")).Text; }
        static string MainTip() { return ((NotifyIcon)Get(app, "tray")).Text; }
        static bool Shown(string title) { return ((NotifyIcon)Get(Pet(title), "Icon")).Visible; }
        static IDictionary<string, object> Deck()
        {
            return (IDictionary<string, object>)new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue }.DeserializeObject((string)Call(app, "DeckJson", false));
        }
        static string[] Menu()
        {
            Call(app, "BuildMenu");
            return ((NotifyIcon)Get(app, "tray")).ContextMenuStrip.Items.Cast<ToolStripItem>().Select(i => i.Text).ToArray();
        }
        static void Start()
        {
            if (app != null)   // the one before it: its icons would add up to more than Windows allows
            {
                foreach (object p in (System.Collections.IEnumerable)Get(app, "pets")) ((NotifyIcon)Get(p, "Icon")).Dispose();
                ((NotifyIcon)Get(app, "tray")).Dispose();
                foreach (string art in new string[] { "claudeArt", "gptArt" })
                    foreach (System.Drawing.Icon i in (System.Collections.IEnumerable)Call(Get(app, art), "All")) i.Dispose();
            }
            app = new AlertContext("");
            ((System.Windows.Forms.Timer)Get(app, "timer")).Stop(); ((System.Windows.Forms.Timer)Get(app, "anim")).Stop();
        }
        static Settings Options { get { return (Settings)Get(app, "settings"); } }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0) deckOut = args[0];
            dir = Path.Combine(Path.GetTempPath(), "ta-pets-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(dir);
            typeof(Settings).GetField("testDir", Any).SetValue(null, dir);
            Exception broke = null;
            Thread t = new Thread(delegate ()
            {
                try
                {
                    IntPtr d = CreateDesktop("ta-tests-" + Guid.NewGuid().ToString("N").Substring(0, 8), IntPtr.Zero, IntPtr.Zero, 0, 0x10000000, IntPtr.Zero);
                    if (d == IntPtr.Zero || !SetThreadDesktop(d)) throw new Exception("no hidden desktop to run on");
                    Run();
                }
                catch (Exception ex) { broke = ex; }
            });
            t.SetApartmentState(ApartmentState.STA); t.Start(); t.Join();
            try { Directory.Delete(dir, true); } catch { }
            if (broke != null) { Console.WriteLine("FAIL " + broke); return 1; }
            Console.WriteLine(fails > 0 ? fails + " of " + checks + " pet checks failed" : "All " + checks + " pet checks passed");
            return fails > 0 ? 1 : 0;
        }

        static void Run()
        {
            SignIn.Utc = DateTime.MinValue;
            Settings quiet = new Settings(); quiet.Popups = false; quiet.Sounds = false; quiet.GreenAfterSeconds = 0; quiet.Save();
            Start();
            Check(MainTip() == "TaskAlert", "a neutral text before the first scan");
            ClaudeClosed(); Feed(false, false, null, new GptTask[0]);
            Check(MainTip() == "TaskAlert: Claude and ChatGPT are closed" && States() == "", "both closed: " + MainTip());

            // Only what is going on now
            GptTask old = Task(9, "done", 0, 300), oldAsk = Task(8, "needs", 0, 300);
            Gpt(false, null, old, oldAsk, Task(1, "working", 0, 0));
            Check(States() == "Task 1=working", "old tasks get no pet: " + States());
            Check(Tip("Task 1") == "Task 1: ChatGPT working", "hover text: " + Tip("Task 1"));

            // Both apps together
            Claude("Robot", "working", "Old one", "");
            Check(States() == "Task 1=working Robot=working" && MainTip() == "TaskAlert: 2 working, 0 waiting for you, 0 done", "both at once: " + States() + " / " + MainTip());
            Gpt(false, null, old, oldAsk, Task(1, "needs", 0, 0));
            Check(States() == "Task 1=needs Robot=working" && Tip("Task 1") == "Task 1: ChatGPT asked a question", "a question is red at once: " + Tip("Task 1"));
            Check((string)Deck()["state"] == "needs", "the deck's overall state");
            if (deckOut != null) File.WriteAllText(deckOut, (string)Call(app, "DeckJson", false));
            object[] keys = (object[])Deck()["pets"];
            IDictionary<string, object> first = (IDictionary<string, object>)keys[0], second = (IDictionary<string, object>)keys[1];
            Check(keys.Length == 2 && (string)first["color"] == "working" && (string)second["color"] == "needs", "Claude's keys come first");
            Check((bool)first["dance"] && ((object[])first["frames"]).Length == 8 && !((object[])first["frames"]).SequenceEqual((object[])second["frames"]), "8 pictures, another figure for each app");

            // Finished while you look elsewhere: green, new until its task is on screen
            Gpt(false, null, old, oldAsk, Task(1, "done", 0, 0));
            Check(States() == "Task 1=idle* Robot=working", "done is green and new: " + States());
            Check(Tip("Task 1") == "Task 1: ChatGPT just finished, new", "hover text when done: " + Tip("Task 1"));
            Gpt(true, Id(5), Task(1, "done", 0, 0));
            Check(States().StartsWith("Task 1=idle*"), "another task on screen doesn't count as looking");
            Gpt(true, Id(1), Task(1, "done", 0, 0));
            Check(States().StartsWith("Task 1=idle "), "seen once it's on screen: " + States());

            // Still running something after its reply
            Gpt(false, null, Task(1, "working", 2, 0));
            Check(Tip("Task 1") == "Task 1: ChatGPT working, 2 jobs running", "jobs in the hover text: " + Tip("Task 1"));

            // The same name in both apps, and twice in ChatGPT: a pet for each
            GptTask same = Task(2, "working", 0, 0), again = Task(3, "working", 0, 0); same.Title = again.Title = "Robot";
            Gpt(false, null, Task(1, "done", 0, 0), same, again);
            Claude("Robot", "needs");
            Check(States() == "Task 1=idle* Robot=needs Robot=working Robot=working", "same names stay apart: " + States());
            Check(Menu().Last() == "Open the Next One That Needs You", "the last menu item opens the next one: " + Menu().Last());

            // A new name keeps its pet; a task that is gone loses it after three scans
            again.Title = "Renamed"; Gpt(false, null, Task(1, "done", 0, 0), same, again);
            Check(States() == "Task 1=idle* Robot=needs Robot=working Renamed=working", "renamed: " + States());
            for (int i = 0; i < 2; i++) Gpt(false, null, same, again);
            Check(States().StartsWith("Task 1"), "not removed after one bad read");
            Gpt(false, null, same, again);
            Check(States() == "Robot=needs Robot=working Renamed=working", "an archived task's pet goes: " + States());

            // Muting one of them doesn't mute the other
            object pet = Pet("Renamed"); Options.Muted = new string[] { (string)pet.GetType().GetProperty("Key").GetValue(pet, null) };
            Call(app, "SetPetTip", pet); Check(Tip("Renamed").EndsWith(", muted") && !Tip("Robot").EndsWith("muted"), "mute goes by task");
            Options.Muted = new string[0];

            // Removing finished pets; the same finished reply doesn't bring one back, a new one does
            Gpt(false, null, Task(2, "done", 0, 0), Task(3, "done", 0, 0));
            Call(app, "ClearStandbyPets"); Gpt(false, null, Task(2, "done", 0, 0), Task(3, "done", 0, 0));
            Check(States() == "Robot=needs", "removed pets stay away: " + States());
            Gpt(false, null, Task(2, "done", 0, -1), Task(3, "done", 0, 0));
            Check(States() == "Robot=needs Task 2=idle*", "a reply too short to see working still shows: " + States());

            // Restart: the pets come back, quietly, and old ones stay green without blinking
            Gpt(false, null, Task(2, "done", 0, 30), Task(4, "working", 0, 0));
            Call(app, "SavePets");
            Check(!File.ReadAllText(Path.Combine(dir, "pets.txt")).Contains("Task"), "saved names are encrypted");
            Start(); Set(app, "startedUtc", now.AddMinutes(1));
            Check(States() == "Task 4=off Robot=off Task 2=off" && !Shown("Task 2"), "restored, hidden until the app is seen: " + States());
            Gpt(false, null, Task(2, "done", 0, 30), Task(4, "working", 0, 0));
            Check(States() == "Task 4=working Robot=off Task 2=idle", "back after a restart: " + States());
            Check(Tip("Task 2").Contains("30 min ago") || Tip("Task 2").Contains("31 min ago"), "says when it finished: " + Tip("Task 2"));

            // ChatGPT had already finished when this app started: the last 3 hours, or the latest task of the last day
            string was = Path.Combine(dir, "pets.txt"); byte[] kept = File.ReadAllBytes(was);
            File.Delete(was); Start(); Gpt(false, null, Task(21, "done", 0, 60), Task(22, "done", 0, 170), Task(23, "done", 0, 200), old, oldAsk);
            Check(States() == "Task 21=idle Task 22=idle", "finished shortly before the start: " + States());
            Check(Tip("Task 21").Contains("1 h"), "and says when: " + Tip("Task 21"));
            Call(app, "ClearStandbyPets"); Gpt(false, null, Task(21, "done", 0, 60), Task(22, "done", 0, 170), Task(23, "done", 0, 200));
            Check(States() == "", "removed, and no older one takes its place: " + States());
            Check(!File.ReadAllText(was).Contains(Id(21)), "removed ones are saved encrypted");
            Start(); Gpt(false, null, Task(21, "done", 0, 60), Task(22, "done", 0, 170), Task(23, "done", 0, 200));
            Check(States() == "", "removed pets stay away after a restart: " + States());
            Gpt(false, null, Task(21, "done", 0, 1), Task(22, "done", 0, 170));
            Check(States() == "Task 21=idle", "but a newer reply shows: " + States());
            File.Delete(was); Start(); Gpt(false, null, Task(23, "done", 0, 600), Task(24, "done", 0, 700));
            Check(States() == "Task 23=idle", "only the latest one from earlier today: " + States());
            File.Delete(was); Start(); Gpt(false, null, Task(23, "done", 0, 1500), Task(24, "done", 0, 1700));
            Check(States() == "", "nothing from the day before: " + States());
            File.WriteAllBytes(was, kept); Start(); Set(app, "startedUtc", now.AddMinutes(1));
            Gpt(false, null, Task(2, "done", 0, 30), Task(4, "working", 0, 0));

            // A power cut: saved before you signed in again, so only the pets you keep come back
            byte[] before = File.ReadAllBytes(was);
            Start(); Claude("Robot", "working", "Mine", "done"); Gpt(false, null, Task(4, "working", 0, 0), Task(5, "done", 0, 30));
            Options.Kept = new string[] { "Mine" }; Options.Save(); Call(app, "SavePets");
            File.SetLastWriteTimeUtc(was, now.AddMinutes(-20)); SignIn.Utc = now.AddMinutes(-10); Start();
            Check(States() == "Mine=off", "after a power cut only kept pets come back: " + States());
            Claude("Robot", "", "Mine", "", "Unread", "done"); Gpt(false, null, Task(4, "done", 0, 20), Task(5, "done", 0, 30), Task(6, "needs", 0, 25));
            Check(States() == "Mine=idle Unread=done*", "and what Claude itself still lists: " + States());
            Gpt(false, null, Task(4, "done", 0, 5), Task(5, "done", 0, 30));
            Check(States() == "Mine=idle Unread=done* Task 4=idle", "news since then shows: " + States());
            Call(app, "SavePets"); Start();
            Check(States() == "Mine=off Unread=off Task 4=off", "a restart of the app alone keeps them all: " + States());
            SignIn.Utc = DateTime.MinValue; Options.Kept = new string[0]; Options.Save();
            File.WriteAllBytes(was, before); Start(); Set(app, "startedUtc", now.AddMinutes(1));
            Gpt(false, null, Task(2, "done", 0, 30), Task(4, "working", 0, 0));

            // One app closed, the other not; and the switch per app
            Claude("Robot", "working"); Feed(false, false, null, new GptTask[0]);
            Check(Shown("Robot") && !Shown("Task 4") && MainTip() == "TaskAlert: 1 working, 0 waiting for you, 0 done", "ChatGPT closed: " + MainTip());
            ClaudeClosed();
            Check(!Shown("Robot") && ((NotifyIcon)Get(app, "tray")).Visible, "everything closed: the one black pet shows");
            Options.ShowChatGpt = false;
            Check(MainTip() != "" && !((object)Call(app, "ReadGpt", Options)).Equals(null) && !((ChatGptApp.Found)Get(Call(app, "ReadGpt", Options), "App")).Running, "ChatGPT turned off: it isn't looked for");
            Check(!Menu().Contains("Open ChatGPT") && Menu().Contains("Open Claude"), "no menu item for an app that's turned off");
            Options.ShowChatGpt = true;

            // Private mode: no name anywhere
            Claude("Robot", "", "Secret plan", "needs"); Gpt(false, null, Task(4, "needs", 0, 0));
            Call(app, "SetPrivate", true);
            string all = string.Join("|", Menu()) + Tip("Secret plan") + Tip("Task 4") + Call(app, "DeckJson", false) + MainTip();
            Check(!all.Contains("Secret") && !all.Contains("Task 4") && !all.Contains(Id(4)), "private mode shows no names or task numbers");
            Check(Tip("Secret plan").StartsWith("Session ") && Tip("Task 4").StartsWith("Task ") && !Tip("Task 4").StartsWith("Task 4:"), "a number for each instead: " + Tip("Task 4"));
            Call(app, "SetPrivate", false);
            Check(!((string)Call(app, "DeckJson", false)).Contains(Id(4)), "the deck's file never holds a task's number");

            // Without a deck plugin, pictures with names from an earlier one don't stay behind
            string held = Path.Combine(dir, "deck.lock"); File.WriteAllText(held, "");   // left by a power cut
            Set(app, "deckOn", true); Set(app, "clockTick", 105); Call(app, "DeckTick");
            bool shut = false; try { File.Open(held, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose(); } catch (IOException) { shut = true; }
            Check(shut && File.Exists(Path.Combine(dir, "deck.json")), "with a deck, a file is held open while the app runs");
            string deckFile = Path.Combine(dir, "deck.json"); File.WriteAllText(deckFile, "{}");
            typeof(AlertContext).GetField("DeckPlugins", Any).SetValue(null, new string[0]);
            Set(app, "clockTick", 101); Call(app, "DeckTick"); Check(!File.Exists(deckFile) && !File.Exists(held), "the deck's files go with its plugin");

            // Movement
            object art = Get(app, "gptArt");
            Options.NeedsMotion = "still"; Check(Call(app, "IconFor", Pet("Task 4")) == ((IDictionary<string, System.Drawing.Icon>)Get(art, "Still"))["needs"], "stay still");
            Options.NeedsMotion = "wave"; Check(((System.Drawing.Icon[])Get(art, "Wave")).Contains(Call(app, "IconFor", Pet("Task 4"))), "wave");
            Options.NeedsMotion = "pulse"; Check(((System.Drawing.Icon[])Get(art, "PulseRed")).Contains(Call(app, "IconFor", Pet("Task 4"))), "pulse");
            Gpt(true, Id(4), Task(4, "done", 0, 0)); Gpt(true, Id(4), Task(4, "done", 0, 0));
            Check(Enumerable.Range(0, 60).All(i => { Set(app, "animTick", i); return Call(app, "IconFor", Pet("Task 4")) == ((IDictionary<string, System.Drawing.Icon>)Get(art, "Still"))["ready"]; }), "green never moves once seen");
            Set(app, "locked", true); Options.WorkingMotion = "dance"; Claude("Robot", "", "Secret plan", "working");
            Check(!(bool)((IDictionary<string, object>)((object[])Deck()["pets"]).First(k => (string)((IDictionary<string, object>)k)["color"] == "working"))["dance"], "no dancing on the deck while the PC is locked");
            Set(app, "clockTick", 0); Call(app, "Animate"); Check(!Tip("Robot").Contains("Robot") && !Tip("Task 4").Contains("Task 4:"), "locked: no names in hover texts: " + Tip("Robot"));
            Check((string)Call(typeof(AlertContext), "Shown", Pet("Secret plan")) != "Secret plan", "nor in pop-ups, the voice and on the deck");
            Set(app, "locked", false); Set(app, "clockTick", 0); Call(app, "Animate"); Check(Tip("Robot").StartsWith("Robot:"), "unlocked: names again: " + Tip("Robot"));
            Looks();

            Links();
            Chats();
            ChatWindow();
            ClaudeChatPets();
            ClaudeChatWindow();
            TerminalFiles();
            TerminalPets();
            Names();
            Upsets();

            // Many at once
            Gpt(false, null, Enumerable.Range(100, 300).Select(n => Task(n, "working", 0, 0)).ToArray());
            Check(Pets().Count <= 100, "never more than 100 pets: " + Pets().Count);
        }

        // ---- Which pet, which colors, and how they move ----
        static void Looks()
        {
            Check(!new Settings().BlinkDone, "green stands still unless you ask for the blink");
            // Working: one pose a second, 4 seconds a round. Needing you: 2 seconds of moves, 2 of holding still.
            Check(string.Join("", Enumerable.Range(0, 20).Select(i => Figure.WorkingAt((uint)(i * 250)))) == "00112233445566770011", "working is calm");
            Check(string.Join("", Enumerable.Range(0, 20).Select(i => Figure.NeedsAt((uint)(i * 250)))) == "01234567777777770123", "needing you moves, then pauses");
            foreach (string n in Figure.Names)
            {
                Figure f = Figure.Of(n); int changes = Enumerable.Range(0, 8).Count(i => !f.Working[i].Rows.SequenceEqual(f.Working[(i + 1) % 8].Rows));
                Check(changes <= 4, n + " sways gently: " + changes);
                Check(f.Working.All(w => w.Ground == f.Working[0].Ground) && !f.Working.Any(w => w.Rows[w.Rows.Length - 1].All(c => c == '.')), n + " keeps its feet on the ground while working");
                Check(!f.Done.Rows.SequenceEqual(f.Working[0].Rows) && !f.Done.Rows.SequenceEqual(f.Needs[7].Rows), n + " has a face of its own when done");
                Options.ClaudePet = n; Options.ChatGptPet = n; Call(app, "BuildIcons");
                Check(Get(Get(app, "claudeArt"), "Figure") == f && Get(Get(app, "gptArt"), "Figure") == f, "both can be a " + n);
            }
            Options.ClaudePet = "cat"; Options.ChatGptPet = "duck"; Options.Colors = "custom"; Options.OwnColors = Palette.With(Palette.With(Palette.Standard, 0, System.Drawing.Color.Black), 2, System.Drawing.Color.Cyan);
            Settings copy = Settings.Load(); Call(app, "SaveSettings"); copy = Settings.Load();
            Check(copy.ClaudePet == "cat" && copy.ChatGptPet == "duck" && copy.Colors == "custom" && copy.OwnColors == "606060 E54B4B 00FFFF", "saved and read back: " + copy.OwnColors);
            foreach (string bad in new string[] { "", "x", "FFFFFF", "GGGGGG 000000 000000", "-1 -2 -3", "FFFFFF FFFFFF FFFFFF FFFFFF", "#FFFFF 111111 222222" }) Check(Palette.Clean(bad) == Palette.Standard, "own colors of '" + bad + "': " + Palette.Clean(bad));
            foreach (string n in Palette.Names) { Palette q = Palette.Of(n, Palette.Standard); Check(new int[] { q.Working.ToArgb(), q.Needs.ToArgb(), q.Done.ToArgb() }.Distinct().Count() == 3 && q.Blink != q.Needs, n + " has three colors"); }
            Options.ClaudePet = "tv"; Options.ChatGptPet = "blob"; Options.Colors = "standard"; Options.OwnColors = Palette.Standard; Call(app, "SaveSettings");
        }

        // ---- Closing, removing, renaming, restarting: everything that once went wrong ----
        static void LogsOnly(params string[] nameAndState)
        {
            ScanResult r = new ScanResult(); r.State = "ready"; r.LogsOnly = true;
            for (int i = 0; i < nameAndState.Length; i += 2) { SessionInfo si = new SessionInfo(); si.Title = si.Row = nameAndState[i]; si.State = nameAndState[i + 1]; r.Sessions.Add(si); }
            Call(app, "Apply", r); Call(app, "ShowOverall");
        }
        static void Close(string title)
        {
            Set(app, "menuPet", Pet(title)); Call(app, "BuildMenu");
            ((NotifyIcon)Get(app, "tray")).ContextMenuStrip.Items.Cast<ToolStripItem>().First(i => i.Text.StartsWith("Close This Pet")).PerformClick();
        }
        static void ClickMenu(string start) { Call(app, "BuildMenu"); ((NotifyIcon)Get(app, "tray")).ContextMenuStrip.Items.Cast<ToolStripItem>().First(i => i.Text.StartsWith(start)).PerformClick(); }
        static void Age(string title, double hours) { object p = Pet(title); Set(p, "Since", ((DateTime)Get(p, "Since")).AddHours(-hours)); Call(app, "SetPetTip", p); }
        static void Fresh()
        {
            foreach (string f in new string[] { "pets.txt" }) File.Delete(Path.Combine(dir, f));
            Start(); Options.GreenAfterSeconds = 0;
        }

        // The colors in the order the icons stand, the menu lists them and the deck gets them
        static void Sorted(string what, string want)
        {
            Call(app, "SortPetsByColor");
            Func<object, string> color = p => (string)Get(p, "State") == "needs" ? "needs" : (string)Get(p, "State") == "working" || (int)Get(p, "Background") > 0 ? "working" : "done";
            List<object> pets = Pets();
            string[] bar = pets.OrderBy(p => Convert.ToInt32(typeof(NotifyIcon).GetField("id", Any).GetValue(Get(p, "Icon")))).Select(color).ToArray();
            string[] deck = ((object[])Deck()["pets"]).Select(p => (string)((IDictionary<string, object>)p)["color"]).ToArray();
            string[] names = Menu(), menu = pets.OrderBy(p => Array.IndexOf(names, (string)Get(p, "Title"))).Select(color).ToArray();
            string right = want ?? string.Join(" ", bar.OrderBy(c => c == "needs" ? 0 : c == "working" ? 1 : 2).ToArray());
            Check(string.Join(" ", bar) == right, "sorted on the taskbar, " + what + ": " + string.Join(" ", bar));
            Check(string.Join(" ", deck) == right, "sorted on deck keys, " + what + ": " + string.Join(" ", deck));
            Check(string.Join(" ", menu) == right, "sorted in the menu, " + what + ": " + string.Join(" ", menu));
            Check(pets.All(p => ((NotifyIcon)Get(p, "Icon")).Text.StartsWith(Get(p, "Title") + ":")), "each icon has its own pet's hover text, " + what);
        }

        // ---- Claude Code in a terminal ----
        static string Session(int pid, long start, string more) { return "{\"pid\":" + pid + ",\"procStart\":\"" + start + "\",\"cwd\":\"C:\\\\Work\\\\My App\",\"entrypoint\":\"cli\",\"kind\":\"interactive\"" + more + "}"; }
        static void TerminalFiles()
        {
            System.Diagnostics.Process me = System.Diagnostics.Process.GetCurrentProcess();
            long start = me.StartTime.ToUniversalTime().ToFileTimeUtc(); int pid = me.Id;
            TermSession t = Terminals.Parse(Session(pid, start, ",\"status\":\"busy\""), pid);
            Check(t != null && t.State == "working" && t.Title == "My App", "busy, named after its folder");
            Check(Terminals.Parse(Session(pid, start, ",\"status\":\"shell\",\"name\":\"Fix it\""), pid).Title == "Fix it", "its own name comes first");
            Check(Terminals.Parse(Session(pid, start, ",\"status\":\"waiting\""), pid).State == "needs" && Terminals.Parse(Session(pid, start, ",\"status\":\"idle\""), pid).State == "done", "waiting and idle");
            foreach (string bad in new string[] { null, "", "{", "[]", "5", "{}", Session(pid, start, ""), Session(pid, start, ",\"status\":\"other\""), Session(pid, start, ",\"status\":5"), Session(pid + 1, start, ",\"status\":\"busy\""),
                Session(pid, 0, ",\"status\":\"busy\""), Session(pid, long.MaxValue, ",\"status\":\"busy\""), Session(pid, start, ",\"status\":\"busy\"").Replace("cli", "claude-desktop"), Session(pid, start, ",\"status\":\"busy\"").Replace("interactive", "bg") })
                Check(Terminals.Parse(bad, pid) == null, "no session in: " + bad);
            string d = Path.Combine(dir, "sessions"); Directory.CreateDirectory(d); Set2(typeof(Terminals), "testDir", d);
            File.WriteAllText(Path.Combine(d, pid + ".json"), Session(pid, start, ",\"status\":\"busy\""));
            File.WriteAllText(Path.Combine(d, "999999.json"), Session(999999, start, ",\"status\":\"busy\""));
            File.WriteAllText(Path.Combine(d, "x.json"), "x"); File.WriteAllText(Path.Combine(d, pid + ".secret.key"), "x");
            List<TermSession> l = Terminals.Read();
            Check(l.Count == 1 && l[0].Pid == pid, "only the one that runs: " + l.Count);
            File.WriteAllText(Path.Combine(d, pid + ".json"), Session(pid, start - 100000000, ",\"status\":\"busy\""));
            Check(Terminals.Read().Count == 0, "not another program that got its number");
            File.WriteAllText(Path.Combine(d, pid + ".json"), new string(' ', 70000) + Session(pid, start, ",\"status\":\"busy\""));
            Check(Terminals.Read().Count == 0, "no huge files");
        }
        static TermSession Term(int n, string title, string state, bool front) { TermSession t = new TermSession(); t.Id = Terminals.Prefix + n + "-1"; t.Pid = n; t.Title = title; t.State = state; t.InFront = front; return t; }
        static void Terms(params TermSession[] l) { Call(app, "ApplyTerminals", new List<TermSession>(l)); Call(app, "ShowOverall"); }
        static void TerminalPets()
        {
            Fresh(); ClaudeClosed(); Feed(false, false, null, new GptTask[0]);
            Terms(Term(1, "Api", "done", false)); Check(States() == "", "one that was only opened has no pet: " + States());
            Terms(Term(1, "Api", "working", false)); Check(States() == "Api=working" && Tip("Api") == "Api: Claude working" && MainTip().Contains("1 working"), "working, with both apps closed: " + States() + " / " + MainTip());
            Claude("Robot", "working"); ClaudeClosed();
            Check(Shown("Api") && (string)Get(Pet("Api"), "State") == "working", "closing the Claude app leaves it alone");
            Claude("Robot", "", "Api", "working"); Check(Pets().Count == 3, "the same name in the app is another session: " + States());
            Fresh(); Terms(Term(1, "Api", "working", false)); Claude("Robot", "");
            Terms(Term(1, "Api", "needs", false)); Check(States() == "Api=needs" && Tip("Api").StartsWith("Api: Claude needs you"), "waiting is red: " + Tip("Api"));
            Terms(Term(1, "Api 2", "done", false)); Check(States() == "Api 2=idle*", "done, renamed: " + States());
            Terms(Term(1, "Api 2", "done", true)); Check(States() == "Api 2=idle", "seen once its window is in front: " + States());
            Call(app, "SavePets"); Check(!Settings.Unseal(File.ReadAllText(Path.Combine(dir, "pets.txt"))).Contains("Api"), "not saved: it ends with its window");
            Close("Api 2"); Terms(Term(1, "Api 2", "done", false)); Check(States() == "", "closed stays closed");
            ClickMenu("Api 2"); Terms(Term(1, "Api 2", "done", false)); Check(States().StartsWith("Api 2=idle"), "shown again from the menu: " + States());
            Close("Api 2"); Terms(Term(1, "Api 2", "working", false)); Check(States() == "Api 2=working", "closed comes back with news");
            Terms(); Check(States() == "", "ended: its pet goes at once");
            Terms(Enumerable.Range(1, 3).Select(i => Term(i, "S" + i, "working", false)).ToArray()); Gpt(false, null, Task(1, "working", 0, 0)); Claude("Robot", "working");
            Check(Pets().Count == 5, "all three kinds together: " + States());
            Options.ShowTerminal = false; Call(app, "AppsChanged"); Check(!States().Contains("S1"), "switched off in Settings"); Options.ShowTerminal = true;
        }

        // ---- Hiding names, and not saving them ----
        static void Names()
        {
            Check(Sharing.IsBar("Chrome_WidgetWin_1", "https://meet.example.com is sharing your screen.") && Sharing.IsBar("Chrome_WidgetWin_1", "http://localhost:8765 is sharing a window."), "a browser's sharing bar");
            foreach (string no in new string[] { "", "Who is sharing your screen. - Google Chrome", "How a page is sharing your screen.", "meet.example.com is sharing your screen" }) Check(!Sharing.IsBar("Chrome_WidgetWin_1", no), "not a sharing bar: " + no);
            Check(!Sharing.IsBar("Notepad", "x is sharing your screen."), "nor in another program");
            Fresh(); Claude("Lisbon", "working");
            typeof(AlertContext).GetField("sharing", Any).SetValue(null, true); Set(app, "clockTick", 0); Call(app, "Animate");
            Check(!Tip("Lisbon").Contains("Lisbon") && !Menu().Any(m => m.Contains("Lisbon")), "sharing: no names: " + Tip("Lisbon"));
            typeof(AlertContext).GetField("sharing", Any).SetValue(null, false); Set(app, "clockTick", 0); Call(app, "Animate");
            Check(Tip("Lisbon").StartsWith("Lisbon:"), "and back");
            string pets = Path.Combine(dir, "pets.txt"), ini = Path.Combine(dir, "settings.ini");
            Options.Muted = new string[] { "Lisbon" }; Call(app, "SaveSettings"); Call(app, "SavePets");
            Check(Settings.Unseal(File.ReadAllText(pets)).Contains("Lisbon") && Settings.Load().Muted.Length == 1, "normally remembered");
            Options.SaveNames = false; Call(app, "SaveSettings"); Call(app, "SavePets");
            Settings back = Settings.Load();
            Check(Settings.Unseal(File.ReadAllText(pets)).Trim() == "" && back.Muted.Length == 0 && !back.SaveNames, "never save names: none in the files");
            File.SetLastWriteTimeUtc(ini, DateTime.UtcNow.AddMinutes(1)); Call(app, "Tick"); Check(Settings.InList(Options.Muted, "Lisbon"), "but it still knows them while it runs");
            Options.SaveNames = true; Options.Muted = new string[0]; Call(app, "SaveSettings");
            string wrapped = DeckSeal.Wrap("{\"pets\":\"Lisbon\"}", 5, true);
            Check(!wrapped.Contains("Lisbon") && DeckSeal.Key("x") == "" && DeckSeal.Key("") == "" && DeckSeal.Key(Settings.Seal("names").Substring(4)) == "", "the deck's file is encrypted, and only its own key is given out");
        }

        // ---- Ordinary ChatGPT chats: from the rows of ChatGPT's list to pets ----
        static GptChats chats; static DateTime clock, began; static readonly HashSet<string> taskNames = new HashSet<string>(); static bool unnamed;
        // "Name=working", "Name=needs", "Name=idle", "Name=unread", "New<Old=working" (renamed); null: the list can't be seen
        static List<GptTask> Look(bool front, bool still, double seconds, params string[] list)
        {
            clock = clock.AddSeconds(seconds);
            List<ChatRow> rows = list == null ? null : list.Select(x =>
            {
                string[] p = x.Split('='), n = p[0].Split('<');
                return new ChatRow { Title = n[0], Was = n.Length > 1 ? n[1] : null, State = p[1] == "unread" ? "idle" : p[1], Unread = p[1] == "unread" };
            }).ToList();
            string[] known = Pets().Where(p => GptChats.IsId((string)Get(p, "Id"))).Select(p => (string)Get(p, "Title")).ToArray();
            List<GptTask> l = chats.Update(rows, onScreen == null ? null : new ChatRow { Title = onScreen.Split('=')[0], State = onScreen.Split('=')[1] }, still, taskNames.Contains, unnamed, known, began, clock);
            Gpt(front, null, l.ToArray());
            return l;
        }
        static string onScreen;   // the open chat, "Name=working"
        static void NewChats() { Fresh(); onScreen = null; chats = new GptChats(); clock = DateTime.UtcNow; began = clock.AddHours(-1); taskNames.Clear(); unnamed = false; }

        static void Chats()
        {
            // An old chat you go on with
            NewChats(); Look(false, false, 0, "Trip=idle", "Soup=unread");
            Check(States() == "", "chats that do nothing get no pet: " + States());
            Look(false, false, 2, "Trip=working", "Soup=unread"); Look(false, false, 2, "Trip=working", "Soup=unread");
            Check(States() == "", "a new one is looked at for a moment first: " + States());
            Look(false, false, 2, "Trip=working", "Soup=unread");
            Check(States() == "Trip=working" && Tip("Trip") == "Trip: ChatGPT working", "an old chat that works again gets a pet: " + States());
            Look(false, false, 2, "Trip=unread", "Soup=unread"); Check(States() == "Trip=idle*", "its reply ended: green and new: " + States());
            Look(true, false, 2, "Trip=unread", "Soup=unread"); Check(States() == "Trip=idle*", "still unread in ChatGPT: " + States());
            Look(false, false, 2, "Trip=idle", "Soup=unread"); Check(States() == "Trip=idle*", "ChatGPT isn't in front: " + States());
            Look(true, false, 2, "Trip=idle", "Soup=unread"); Check(States() == "Trip=idle", "looked at: " + States());
            Look(false, false, 2, "Trip=needs", "Soup=unread"); Check(States() == "Trip=needs", "it asks: " + States());
            Look(false, false, 2, "Trip=working", "Trip=needs"); Check(States() == "Trip=needs", "two with one name: the one that needs you counts: " + States());

            // Removed and closed pets
            Look(false, false, 2, "Trip=idle"); Call(app, "ClearStandbyPets"); Look(false, false, 2, "Trip=idle"); Check(States() == "", "a removed one stays away: " + States());
            Look(false, false, 2, "Trip=working"); Check(States() == "Trip=working", "until it works again: " + States());
            Close("Trip"); Look(false, false, 2, "Trip=working"); Check(States() == "", "closed: " + States());
            Look(false, false, 2, "Trip=idle"); Check(States() == "Trip=idle*", "back when its state changes: " + States());

            // Codex tasks are in the same list, and have logs
            NewChats(); taskNames.Add("Build"); for (int i = 0; i < 4; i++) Look(false, false, 2, "Build=working");
            Check(States() == "", "a task is left to its log: " + States());
            unnamed = true; for (int i = 0; i < 4; i++) Look(false, false, 2, "Fresh one=working");
            Check(States() == "", "a running task without a name could be this one: " + States());
            Check(chats.HasNew(new List<ChatRow> { new ChatRow { Title = "Fresh one", State = "working" } }, null, taskNames.Contains) && !chats.HasNew(new List<ChatRow> { new ChatRow { Title = "Build", State = "working" }, new ChatRow { Title = "X" } }, null, taskNames.Contains), "what is worth a look at the logs");
            unnamed = false; Look(false, false, 2, "Fresh one=working"); Check(States() == "Fresh one=working", "a chat after all: " + States());
            taskNames.Add("Fresh one"); for (int i = 0; i < 4; i++) Look(false, false, 2, "Fresh one=working");
            Check(States() == "", "a task after all: " + States());

            // A new chat gets its name while it works
            NewChats(); for (int i = 0; i < 3; i++) Look(false, false, 2, "New chat=working");
            Options.Muted = new string[] { "ChatGPT:" + GptChats.IdOf("New chat") };
            Look(false, false, 2, "Paris<New chat=working"); Check(States() == "Paris=working" && Pets().Count == 1, "renamed, the same pet: " + States());
            Check(Options.Muted[0] == "ChatGPT:" + GptChats.IdOf("Paris"), "still muted"); Options.Muted = new string[0];
            Look(false, false, 2, "Paris=idle"); Check(States() == "Paris=idle*", "and it finishes under its new name: " + States());

            // The open chat isn't in the list: its folder is closed, or it's behind "Show more"
            NewChats(); onScreen = "Zeux=working"; for (int i = 0; i < 3; i++) Look(true, false, 2, "B=idle");
            Check(States() == "Zeux=working", "the open chat works, and the list doesn't show it: " + States());
            onScreen = "Zeux=idle"; Look(true, false, 2, "B=idle"); Check(States() == "Zeux=working", "no Stop button for a moment: " + States());
            Look(true, false, 2, "B=idle"); Check(States() == "Zeux=idle", "done, on your screen: " + States());
            onScreen = "Zeux=working"; Look(false, false, 2, "B=idle"); onScreen = "Zeux=idle"; Look(false, false, 2, "B=idle"); Look(false, false, 2, "B=idle"); Check(States() == "Zeux=idle*", "done behind another window: " + States());
            onScreen = "Zeux=working"; Look(true, false, 2, "B=idle"); onScreen = "B=idle"; for (int i = 0; i < 10; i++) Look(true, false, 60, "B=idle");
            Check(States() == "Zeux=working", "you went to another chat: as it was: " + States());
            for (int i = 0; i < 25; i++) Look(true, false, 60, "B=idle"); Check(States() == "", "not for ever: " + States());
            onScreen = "Zeux=idle"; for (int i = 0; i < 3; i++) Look(true, false, 2, "B=idle"); Check(States() == "Zeux=idle", "back in it: it had ended: " + States());
            NewChats(); onScreen = "Zeux=idle"; for (int i = 0; i < 3; i++) Look(true, false, 2, "B=idle"); Check(States() == "", "only opened, nothing going on: " + States());
            onScreen = "Zeux=working"; for (int i = 0; i < 3; i++) Look(true, false, 2, null); Check(States() == "Zeux=working", "the sidebar is closed: " + States());
            onScreen = "Zeux=working"; for (int i = 0; i < 3; i++) Look(true, false, 2, "Zeux=idle", "B=idle"); onScreen = "B=idle"; Look(true, false, 2, "Zeux=idle", "B=idle"); Check(States() == "Zeux=idle", "now the list has it, and says it's done: " + States());
            NewChats(); taskNames.Add("Job"); onScreen = "Job=working"; for (int i = 0; i < 3; i++) Look(true, false, 2, "B=idle"); Check(States() == "", "a Codex task has its own pet: " + States());
            NewChats(); onScreen = "Zeux=working"; Look(true, false, 2, "B=idle"); onScreen = "B=working"; Look(true, false, 2, "B=idle"); onScreen = "B=idle"; for (int i = 0; i < 3; i++) Look(true, false, 2, "B=idle"); Check(States() == "", "just passing by: " + States());

            // The list is rebuilt, a folder is closed, the sidebar is closed, the window is minimized
            NewChats(); for (int i = 0; i < 3; i++) Look(false, false, 2, "A=working", "B=idle");
            Look(false, false, 2, "B=idle"); Look(false, false, 2, "B=idle"); Check(States() == "A=working", "missing for a moment: " + States());
            Look(false, false, 2, "A=working", "B=idle"); Look(false, false, 2, null); Look(false, false, 60, null); Check(States() == "A=working", "no list: as it was: " + States());
            Look(false, false, 2, "A=idle", "B=idle"); Check(States() == "A=idle*", "it ended meanwhile: " + States());
            Look(false, false, 2, "A=working", "B=idle"); for (int i = 0; i < 8; i++) Look(false, false, 2, "B=idle"); Check(States() == "", "archived: " + States());
            for (int i = 0; i < 3; i++) Look(false, false, 2, "A=working");
            for (int i = 0; i < 20; i++) Look(false, true, 60, "A=working"); Check(States() == "A=working", "minimized for 20 minutes: " + States());
            for (int i = 0; i < 20; i++) Look(false, true, 60, "A=working"); Check(States() == "", "nothing stays yellow for ever: " + States());
            Look(false, false, 2, "A=working"); Check(States() == "A=working", "the window is back: " + States());
            for (int i = 0; i < 40; i++) Look(false, false, 60, "A=working"); Check(States() == "A=working", "a long reply in plain view: " + States());

            // ChatGPT and TaskAlert start again
            Feed(false, false, null, new GptTask[0]); began = clock; Look(false, false, 2, "A=idle"); Check(States() == "A=idle", "ChatGPT started again: nothing runs, and that's no news: " + States());
            Call(app, "SavePets"); Check(!File.ReadAllText(Path.Combine(dir, "pets.txt")).Contains("chat-") && Settings.Unseal(File.ReadAllText(Path.Combine(dir, "pets.txt"))).Contains(GptChats.IdOf("A") + " A"), "saved, encrypted");
            Start(); Options.GreenAfterSeconds = 0; chats = new GptChats(); Look(false, false, 2, "A=idle"); Check(States() == "A=idle", "TaskAlert started again: " + States());
            Check(Menu().Contains("A"), "in the menu");
            Set(app, "menuPet", Pet("A")); Check(Menu().Contains("Mute This Chat"), "it's called a chat");

            Check(GptChats.IsId(GptChats.IdOf("x")) && GptChats.IdOf("x") != GptChats.IdOf("y"), "numbers of chats");
            foreach (string bad in new string[] { null, "", "chat-", "chat-zz", "chat-0123456789abcdef0123456 ", "chat-0123456789abcdef012345678", Id(1) }) Check(!GptChats.IsId(bad), "no number of a chat: " + bad);
            foreach (string s in new string[] { "Working=working", "Needs input=needs", "Needs approval=needs", "Awaiting approval=needs", "Unread=unread", "Task failed=", "Pinned chat=", "=", "working=" }) Check((ChatList.StateOf(s.Split('=')[0]) ?? "") == s.Split('=')[1], "status " + s);
            foreach (object p in Pets()) ((NotifyIcon)Get(p, "Icon")).Visible = false;
            Fresh();
        }

        // ---- Ordinary Claude chats ----
        static string Num(int n) { return "0a1b2c3d-0000-4000-8000-" + n.ToString("000000000000"); }
        static ClaudeChats cchats; static DateTime cclock;
        // "1:Trip=working"; list null: the Code tab. open: "1:Trip=idle" or null
        static void CLook(bool front, double seconds, string open, params string[] list)
        {
            cclock = cclock.AddSeconds(seconds);
            Func<string, ClaudeChat> chat = delegate (string x) { string[] a = x.Split(':'), b = a[1].Split('='); return new ClaudeChat { Id = Num(int.Parse(a[0])), Title = b[0], State = b[1] }; };
            ClaudeChatList.Look l = new ClaudeChatList.Look(); if (list != null) l.Rows = list.Select(chat).ToList();
            if (open != null) { l.Open = chat(open); l.OpenId = l.Open.Id; }
            Dictionary<string, string> have = Pets().Where(p => ClaudeChats.IsId((string)Get(p, "Id"))).ToDictionary(p => (string)Get(p, "Id"), p => (string)Get(p, "Title"));
            Call(app, "ApplyClaudeChats", true, front, l.OpenId == null ? null : ClaudeChats.Prefix + l.OpenId, cchats.Update(l, false, have, cclock)); Call(app, "ShowOverall");
        }
        static void ClaudeChatPets()
        {
            Fresh(); cchats = new ClaudeChats(); cclock = DateTime.UtcNow;
            CLook(false, 0, null, "1:Trip=idle", "2:Soup=idle"); Check(States() == "", "Claude chats that do nothing get no pet: " + States());
            CLook(false, 2, null, "1:Trip=working", "2:Soup=idle"); Check(States() == "Trip=working" && Tip("Trip") == "Trip: Claude working" && MainTip().Contains("1 working"), "one that runs does: " + States());
            CLook(false, 2, null, "1:Rome=working", "2:Trip=working"); Check(States() == "Rome=working Trip=working", "by number, whatever the name: " + States());
            CLook(false, 2, null, "1:Rome=idle", "2:Trip=working"); Check(States() == "Rome=working Trip=working", "not at once: " + States());
            CLook(false, 2, null, "1:Rome=idle", "2:Trip=needs"); Check(States() == "Rome=idle* Trip=needs", "one is done, one asks: " + States());
            CLook(true, 2, "1:Rome=idle", "1:Rome=idle", "2:Trip=working"); Check(States() == "Rome=idle Trip=working", "looked at: " + States());
            Check(Menu().Contains("Trip") && ((System.Collections.IEnumerable)Deck()["pets"]).Cast<object>().Count() == 2, "in the menu and on the deck");
            // The Code tab
            CLook(true, 20, null, null); Check(States() == "Rome=idle Trip=working", "the Code tab, just now: " + States());
            CLook(true, 20, null, null); Check(States() == "Rome=idle Trip=working" && Shown("Trip") && Tip("Trip") == "Trip: Claude working when last seen" && Menu().Contains("Trip"), "it keeps its color: " + States() + " " + Tip("Trip"));
            Claude("Robot", "working"); Check(States() == "Rome=idle Trip=working Robot=working", "sessions beside them: " + States());
            CLook(false, 20, null, "1:Rome=idle", "2:Trip=working"); Check(States().Contains("Trip=working") && !Tip("Trip").Contains("last seen"), "seen again, still at it: " + States());
            CLook(false, 40, null, null); CLook(false, 5, null, "2:Trip=idle"); Check(States().Contains("Trip=working"), "not green on one look: " + States()); CLook(false, 2, null, "2:Trip=idle"); Check(States().Contains("Trip=idle*") && Tip("Trip") == "Trip: Claude done, new", "seen again, done meanwhile: " + States());
            CLook(false, 2, null, "2:Trip=working"); for (int i = 0; i < 4; i++) CLook(false, 1900, null, null); Check(!States().Contains("Trip") && States().Contains("Rome=idle"), "after half an hour its pet goes, a green one stays: " + States());
            CLook(false, 2, null, "6:Lima=needs"); CLook(false, 40, null, null); Check(States().Contains("Lima=needs") && Tip("Lima") == "Lima: Claude needed you when last seen", "a red one stays red: " + States()); CLook(false, 2, null, "6:Lima=idle"); CLook(false, 2, null, "6:Lima=idle");
            // Closed, muted, saved
            CLook(false, 2, null, "3:Oslo=working"); Close("Oslo"); CLook(false, 2, null, "3:Oslo=working"); Check(!States().Contains("Oslo"), "closed stays closed: " + States());
            CLook(false, 2, null, "3:Oslo=needs"); Check(States().Contains("Oslo=needs"), "back with news: " + States());
            Set(app, "claudeAsks", true); CLook(false, 2, "4:Bern=working", "4:Bern=working", "5:Kyiv=working"); Check(States().Contains("Bern=needs") && States().Contains("Kyiv=working"), "an Allow button belongs to the open one: " + States()); Set(app, "claudeAsks", false);
            Call(app, "SavePets"); Check(Settings.Unseal(File.ReadAllText(Path.Combine(dir, "pets.txt"))).Contains("ClaudeChat:" + ClaudeChats.Prefix + Num(1) + " Rome"), "saved with its number");
            Start(); Options.GreenAfterSeconds = 0; cchats = new ClaudeChats(); CLook(false, 2, null, "1:Rome=idle", "5:Kyiv=working"); Check(States().Contains("Rome=idle") && States().Contains("Kyiv=working"), "TaskAlert started again: " + States());
            Call(app, "ApplyClaudeChats", false, false, null, new List<ClaudeChat>()); Check(Pets().All(p => !((NotifyIcon)Get(p, "Icon")).Visible), "Claude closed: " + States());
            Options.PrivateMode = true; Call(app, "ApplyPrivacy"); CLook(false, 2, null, "5:Kyiv=working"); Check(!Tip("Kyiv").Contains("Kyiv"), "private mode: " + Tip("Kyiv")); Options.PrivateMode = false; Call(app, "ApplyPrivacy");
            foreach (string bad in new string[] { null, "", "claude-chat-", "claude-chat-x", Id(1), "chat-0123456789abcdef01234567" }) Check(!ClaudeChats.IsId(bad), "no number of a Claude chat: " + bad);
            string at = "https://claude.ai/chat/"; Check(ClaudeChatList.IdIn(at + Num(1)) == Num(1) && ClaudeChatList.IdIn(at + Num(1) + "?a=b") == Num(1), "the number in an address");
            foreach (string bad in new string[] { null, "", at, at + "x", at + Num(1) + "0", "https://claude.ai/new", "https://example.com/chat/" + Num(1), "x" + at + Num(1) }) Check(ClaudeChatList.IdIn(bad) == null, "no chat: " + bad);
            foreach (string s in new string[] { "Trip Running=working", "Trip Running Includes an artifact=working", "Trip Includes an artifact=idle", "Trip=idle", "Trip Awaiting input=needs", "Trip Runningx=idle", "Soup Running=idle" }) Check(ClaudeChatList.StateOf(s.Split('=')[0], "Trip") == s.Split('=')[1], "a row: " + s);
            Check(ClaudeChatList.StateOf("Running Running", "Running") == "working" && ClaudeChatList.StateOf("Running", "Running") == "idle", "a chat called Running");
        }

        static Part CRow(int n, string name, string after)
        {
            return new Part(AccessibleRole.ListItem, null, new Part(AccessibleRole.Link, name + after) { V = "https://claude.ai/chat/" + Num(n) }, new Part(AccessibleRole.ButtonMenu, "More options for " + name));
        }
        static void ClaudeChatWindow()
        {
            Part rows = new Part(AccessibleRole.List, null, CRow(1, "Trip", " Running Includes an artifact"), CRow(2, "Soup", ""), new Part(AccessibleRole.ListItem, null, new Part(AccessibleRole.Link, "View all") { V = "https://claude.ai/chats" }));
            Part none = new Part(AccessibleRole.Grouping, "Navigation"), nav = new Part(AccessibleRole.Grouping, "Navigation", new Part(AccessibleRole.Link, "New") { V = "https://claude.ai/new" }, rows);
            Part send = new Part(AccessibleRole.PushButton, "Send message") { S = AccessibleStates.Unavailable }, bar = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.Grouping, null, send)), field = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.Text, null), bar);
            // In the chat: a link to another chat with the same kind of button beside it, and a list called like the sidebar
            Part talk = new Part(AccessibleRole.Grouping, "Navigation", CRow(9, "Trap", " Running"), new Part(AccessibleRole.StaticText, "Stop response"));
            Part main = new Part(AccessibleRole.Pane, "Main", talk, field), radios = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.RadioButton, "Claude"), new Part(AccessibleRole.RadioButton, "Code"));
            Part side = new Part(AccessibleRole.Grouping, null, none, nav), page = new Part(AccessibleRole.Document, "Soup - Claude", new Part(AccessibleRole.Grouping, null, radios), side, main) { V = "https://claude.ai/chat/" + Num(2) };
            using (Form f = new Form())
            {
                Page p = new Page(); p.Root = new Part(AccessibleRole.Window, null, new Part(AccessibleRole.Document, "Claude", page) { V = "file:///x" }); p.Size = new System.Drawing.Size(300, 300);
                f.Controls.Add(p); f.Show(); IntPtr h = p.Handle; Application.DoEvents();
                Func<bool, string> see = delegate (bool fresh)
                {
                    if (fresh) ClaudeChatList.Forget();
                    ClaudeChatList.Look l = ClaudeChatList.Read(h);
                    return (l.Rows == null ? "no list" : string.Join("|", l.Rows.Select(c => c.Title + "=" + c.State).ToArray())) + " open " + (l.Open == null ? "none" : l.Open.Title + "=" + l.Open.State);
                };
                ClaudeChatList.Forget(); string s = see(false); Check(s == "Trip=working|Soup=idle open Soup=idle", "Claude's list, and nothing from the chat: " + s);
                rows.In[0].In[0].N = "Trip Includes an artifact"; rows.In[1].In[0].N = "Soup Running"; s = see(false); Check(s == "Trip=idle|Soup=working open Soup=working", "one ends, one starts: " + s);
                rows.In.Insert(0, CRow(3, "Oslo", " Running")); page.V = "https://claude.ai/chat/" + Num(3); page.N = "Oslo - Claude"; s = see(false); Check(s.StartsWith("Oslo=working|") && s.EndsWith("open Oslo=working"), "a new chat, at once: " + s);
                clicked = null; Check(ClaudeChatList.Open(h, Num(1), 0) && clicked == "Trip Includes an artifact", "opened by clicking its row: " + clicked);
                clicked = null; Check(!ClaudeChatList.Open(h, Num(9), 0) && clicked == null, "a link in a chat is never clicked: " + clicked);
                clicked = null; Check(ClaudeChatList.Open(h, Num(3), 0) && clicked == null, "it's on the screen already");
                // The sidebar closed
                side.In.Clear(); s = see(true); Check(s == "no list open Oslo=idle", "the sidebar is closed: " + s);
                send.S = AccessibleStates.Default; s = see(false); Check(s == "no list open none", "with a draft in the box nobody can tell: " + s);
                bar.In[0].In[0] = new Part(AccessibleRole.PushButton, "Stop response"); s = see(false); Check(s == "no list open Oslo=working", "a Stop button: " + s);
                bar.In.Add(new Part(AccessibleRole.Grouping, null, bar.In[0].In[0])); bar.In.RemoveAt(0); s = see(false); Check(s == "no list open Oslo=working", "in another place: " + s);
                bar.In.Clear(); s = see(false); Check(s == "no list open Oslo=idle", "gone: " + s);
                // The Code tab, and back to the chat through its tab
                side.In.Add(nav); page.V = "https://claude.ai/epitaxy/x"; s = see(true); Check(s == "no list open none", "the Code tab: " + s);
                radios.In[0].Do = delegate { page.V = "https://claude.ai/new"; }; pressed.Clear(); Check(ClaudeChatList.Open(h, Num(1), 2) && string.Join("|", pressed.ToArray()) == "Claude|Trip Includes an artifact", "from the Code tab: " + string.Join("|", pressed.ToArray()));
                // On the Code tab with its sidebar closed
                Part show = new Part(AccessibleRole.PushButton, "Show sidebar"), top = page.In[0]; top.In.Clear(); top.In.Add(show); page.V = "https://claude.ai/epitaxy/x";
                show.Do = delegate { top.In.Clear(); top.In.Add(radios); }; see(true); pressed.Clear();
                Check(ClaudeChatList.Open(h, Num(1), 4) && string.Join("|", pressed.ToArray()) == "Show sidebar|Claude|Trip Includes an artifact", "the sidebar first: " + string.Join("|", pressed.ToArray()));
                // A session, from the Chat tab: a chat there has the same name
                rows.In.Add(CRow(7, "Robot", "")); page.V = "https://claude.ai/chat/" + Num(2);
                Part sessions = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "New session in Work"), new Part(AccessibleRole.Link, "Robot"), new Part(AccessibleRole.Link, "Boat"), new Part(AccessibleRole.PushButton, "New session in Home"));
                Part talkBox = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "Press and hold to record"), new Part(AccessibleRole.Link, "Robot")));
                List<Part> chatSide = side.In.ToList(), chatMain = main.In.ToList(); int robots = 0; sessions.In[1].Do = delegate { robots++; };
                radios.In[0].S = AccessibleStates.Checked; radios.In[1].Do = delegate { page.V = "https://claude.ai/epitaxy/y"; side.In.Clear(); side.In.Add(sessions); main.In.Clear(); main.In.Add(talkBox); radios.In[0].S = 0; radios.In[1].S = AccessibleStates.Checked; };
                see(true); pressed.Clear(); Set2(typeof(Scanner), "cachedRows", null); Scanner.OpenSession(h, "Robot", "Robot");
                Check(string.Join("|", pressed.ToArray()) == "Code|Robot" && robots == 1, "a session from the Chat tab: " + string.Join("|", pressed.ToArray()));
                pressed.Clear(); Scanner.OpenSession(h, "Robot", "Robot"); Check(string.Join("|", pressed.ToArray()) == "Robot" && robots == 2, "no tab is pressed when it's open already: " + string.Join("|", pressed.ToArray()));
                radios.In[0].Do = delegate { page.V = "https://claude.ai/new"; side.In.Clear(); side.In.AddRange(chatSide); main.In.Clear(); main.In.AddRange(chatMain); radios.In[1].S = 0; radios.In[0].S = AccessibleStates.Checked; };
                pressed.Clear(); Check(ClaudeChatList.Open(h, Num(1), 4) && string.Join("|", pressed.ToArray()) == "Claude|Trip Includes an artifact", "and a chat from there: " + string.Join("|", pressed.ToArray()));
                page.V = "https://claude.ai/login"; side.In.Clear(); main.In.Clear(); s = see(true); Check(s == "no list open none", "nothing there: " + s);
            }
            ClaudeChatList.Forget(); Check(ClaudeChatList.Read(IntPtr.Zero).Rows == null, "no window");
        }

        // ---- A pretend ChatGPT window, laid out like the real one: the list, and a chat with things in it that look like rows ----
        class Part : AccessibleObject
        {
            public string N, D, V; public AccessibleRole R; public List<Part> In = new List<Part>();
            public Part(AccessibleRole r, string n, params Part[] inside) { R = r; N = n; In.AddRange(inside); }
            public override AccessibleRole Role { get { return R; } }
            public override string Name { get { return N; } set { } }
            public override string Description { get { return D; } }
            public override string Value { get { return V; } set { } }
            public override int GetChildCount() { return In.Count; }
            public override AccessibleObject GetChild(int i) { return i >= 0 && i < In.Count ? In[i] : null; }
            public Action Do; public AccessibleStates S;
            public override AccessibleStates State { get { return S; } }
            public override void DoDefaultAction() { clicked = N; pressed.Add(N); if (Do != null) Do(); }
        }
        static readonly List<string> pressed = new List<string>();
        // A folder with chats behind its "Show more", or closed
        static Part Folder(string name, bool closed, params string[] hidden)
        {
            Part rows = new Part(AccessibleRole.List, null, RowOf(name + " 1", null, "")), head = new Part(AccessibleRole.PushButton, name), more = new Part(AccessibleRole.PushButton, "Show more"), tail = new Part(AccessibleRole.ListItem, null, more);
            Part all = new Part(AccessibleRole.ListItem, null, new Part(AccessibleRole.Grouping, null, head), new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "New chat in " + name)));
            rows.In.Add(tail); head.S = closed ? AccessibleStates.Collapsed : AccessibleStates.Expanded; if (!closed) all.In.Add(rows);
            head.Do = delegate { if (all.In.Remove(rows)) head.S = AccessibleStates.Collapsed; else { all.In.Add(rows); head.S = AccessibleStates.Expanded; } };
            more.Do = delegate
            {
                if (more.N == "Show more") { more.N = "Show less"; foreach (string h in hidden) rows.In.Insert(1, RowOf(h, null, "")); }
                else { more.N = "Show more"; rows.In.RemoveRange(1, hidden.Length); }
            };
            return all;
        }
        class Page : Control
        {
            public Part Root;
            protected override AccessibleObject CreateAccessibilityInstance() { return new Whole(this); }
            class Whole : ControlAccessibleObject
            {
                public Whole(Control c) : base(c) { }
                public override int GetChildCount() { return ((Page)Owner).Root.In.Count; }
                public override AccessibleObject GetChild(int i) { return ((Page)Owner).Root.GetChild(i); }
            }
        }
        static Part RowOf(string name, string status, string about)
        {
            Part b = new Part(AccessibleRole.PushButton, name, new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.StaticText, name)),
                new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "Pin chat"), new Part(AccessibleRole.PushButton, "Archive chat")));
            b.D = about;
            if (status != null) b.In.Insert(1, new Part(AccessibleRole.StatusBar, status));
            return new Part(AccessibleRole.ListItem, null, b);
        }
        static string Seen(IntPtr h)
        {
            List<ChatRow> l = ChatList.Read(h, taskNames.Contains);
            return l == null ? "no list" : string.Join("|", l.Select(r => r.Title + "=" + r.State + (r.Unread ? "*" : "") + (r.Was != null ? "<" + r.Was : "")).ToArray());
        }
        static void Names(Part p, List<string> l) { if (p.R == AccessibleRole.PushButton) l.Add(p.N); foreach (Part q in p.In) Names(q, l); }
        static void Again() { Set2(typeof(ChatList), "nextWalk", DateTime.MinValue); Set2(typeof(ChatList), "nextSearch", DateTime.MinValue); }

        static void ChatWindow()
        {
            Part a = RowOf("Trip", null, "Pinned chat"), b = RowOf("Soup", "Working", ""), c = RowOf("Build", "Working", ""), d = RowOf("Poem", null, "Unread");
            Part folder = new Part(AccessibleRole.ListItem, null, new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "New chat in Home")), new Part(AccessibleRole.List, null, c, d));
            Part side = new Part(AccessibleRole.Grouping, "Chat history", new Part(AccessibleRole.PushButton, "New chat"), new Part(AccessibleRole.List, null, a, b), new Part(AccessibleRole.List, null, folder));
            // In the chat itself: a list with a button called like a chat, and the words the list goes by
            Part talk = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.StaticText, "Chat history"), RowOf("Trap", "Working", "Unread"), new Part(AccessibleRole.PushButton, "Chat history", RowOf("Trap 2", "Working", "")));
            taskNames.Clear(); taskNames.Add("Build");
            using (Form f = new Form())
            {
                Page p = new Page(); p.Root = new Part(AccessibleRole.Document, null, talk, new Part(AccessibleRole.Grouping, null, side)); p.Size = new System.Drawing.Size(300, 300);
                f.Controls.Add(p); f.Show(); IntPtr h = p.Handle; Application.DoEvents(); Again();
                Check(Seen(h) == "Trip=idle|Soup=working|New chat in Home=idle|Build=idle|Poem=idle*", "ChatGPT's list, and nothing from the chat (a folder's button never has a status): " + Seen(h));
                a.In[0].In.Insert(1, new Part(AccessibleRole.StatusBar, "Working")); b.In[0].In.RemoveAt(1); d.In[0].D = "";
                Check(Seen(h) == "Trip=working|Soup=idle|New chat in Home=idle|Build=idle|Poem=idle", "one starts, one ends, one is read: " + Seen(h));
                a.In[0].In[1].N = "Needs input"; Check(Seen(h).StartsWith("Trip=needs|"), "then it asks: " + Seen(h));
                a.In[0].In[1].N = null; a.In[0].In[1].In.Add(new Part(AccessibleRole.StaticText, "Working")); Check(Seen(h).StartsWith("Trip=working|"), "a status in letters only: " + Seen(h));
                a.In[0].N = "Rome"; string renamed = Seen(h); Check(renamed.StartsWith("Rome=working<Trip|"), "a new name: " + renamed); Check(Seen(h).StartsWith("Rome=working|"), "told once: " + Seen(h));
                clicked = null; Check(ChatList.Open(h, "Soup") && clicked == "Soup", "opened by clicking its row: " + clicked);
                clicked = null; Check(!ChatList.Open(h, "Trap") && !ChatList.Open(h, "Pin chat") && clicked == null, "nothing else is ever clicked: " + clicked);
                side.N = "Something else"; Again(); Set2(typeof(ChatList), "list", null); Set2(typeof(ChatList), "rows", null); Check(Seen(h) == "no list", "a closed sidebar: " + Seen(h));
            }
            // A chat behind "Show more", or in a closed folder
            using (Form f = new Form())
            {
                Part one = Folder("Cooking", false, "Stew", "Bread"), two = Folder("Travel", true, "Oslo"), three = Folder("Work", false, "Plan", "Budget");
                Part trap = RowOf("Closed looking chat", null, ""); trap.In[0].S = AccessibleStates.Collapsed;
                Page p = new Page(); p.Root = new Part(AccessibleRole.Document, null, new Part(AccessibleRole.Grouping, "Chat history", new Part(AccessibleRole.List, null, trap, one, two, three))); p.Size = new System.Drawing.Size(300, 300);
                f.Controls.Add(p); f.Show(); IntPtr h = p.Handle; Application.DoEvents(); Set2(typeof(ChatList), "window", IntPtr.Zero);
                Func<string> shape = delegate { List<string> l = new List<string>(); Names(p.Root, l); return string.Join(",", l.ToArray()); };
                string was = shape();
                pressed.Clear(); Check(!ChatList.Open(h, "Budget") && ChatList.OpenHidden(h, "Budget") && clicked == "Budget", "found under Show more: " + clicked);
                Check(!pressed.Contains("Closed looking chat") && !pressed.Any(x => x.StartsWith("New chat")) && pressed.Count(x => x == "Budget") == 1, "only what opens the list was pressed: " + string.Join(",", pressed.ToArray()));
                Check(!shape().Contains("Stew"), "what didn't have it is closed again: " + shape()); Check(shape().EndsWith("Show less") && !shape().Contains("Travel 1"), "a folder opened on the way is closed again: " + shape());
                pressed.Clear(); ChatList.OpenHidden(h, "nothing"); three.In.Last().In.Last().In[0].DoDefaultAction(); if (shape() != was) three.In.Last().In.Last().In[0].DoDefaultAction();
                was = shape(); Check(ChatList.OpenHidden(h, "Oslo") && clicked == "Oslo", "in a closed folder, under its Show more: " + clicked);
                two.In.Last().In.Last().In[0].DoDefaultAction(); ((Part)two.In[0].In[0]).DoDefaultAction(); Check(shape() == was, "the rest is as it was: " + shape());
                clicked = null; pressed.Clear(); Check(!ChatList.OpenHidden(h, "Gone") && shape() == was, "a chat that's gone: everything as it was: " + shape());
                Check(!pressed.Any(x => x.EndsWith(" 1") || x == "Closed looking chat"), "and no chat was opened");
            }
            Set2(typeof(ChatList), "window", IntPtr.Zero);

            // The keyboard shortcut
            Check(Options.Shortcut == "" && ((KeyShortcut)Get(app, "shortcut")).Handle == IntPtr.Zero, "no shortcut unless you set one");
            Func<Keys, string> nm = delegate (Keys q) { return KeyShortcut.Name(q); };
            Check(nm(Keys.Control | Keys.Alt | Keys.K) == "ctrl+alt+k" && nm(Keys.Alt | Keys.Shift | Keys.D1) == "alt+shift+1" && nm(Keys.Control | Keys.F9) == "ctrl+f9" && nm(Keys.F13) == "f13" && KeyShortcut.Label("ctrl+shift+pageup") == "Ctrl + Shift + Page Up", "how shortcuts are written");
            Check(new Keys[] { Keys.K, Keys.Control | Keys.C, Keys.Shift | Keys.A, Keys.F5, Keys.Alt | Keys.F4, Keys.Control | Keys.Alt | Keys.Delete, Keys.Control | Keys.Alt | Keys.Tab, Keys.Control | Keys.Alt }.All(q => nm(q) == ""), "keys that programs need are refused");
            int wrong = 0; for (int q = 1; q < 256; q++) { string n = nm(Keys.Control | Keys.Alt | (Keys)q); if (n != "" && KeyShortcut.Parse(n) != (Keys.Control | Keys.Alt | (Keys)q)) wrong++; } Check(wrong == 0, "every one reads back as it was written: " + wrong);
            Check(new string[] { "off", "win+l", "ctrl+c", "ctrl+alt", "ctrl+alt+a+b", "+", null }.All(q => KeyShortcut.Parse(q) == Keys.None), "nonsense in the file is no shortcut");
            int hits = 0; KeyShortcut first = new KeyShortcut(delegate { hits++; }), second = new KeyShortcut(delegate { });
            string free = new string[] { "ctrl+alt+shift+f22", "ctrl+alt+shift+f21", "ctrl+alt+shift+f20" }.FirstOrDefault(x => { first.Set(x); return !first.Taken; });
            Check(free != null && first.Handle != IntPtr.Zero, "registered: " + free);
            second.Set(free); Check(second.Taken && second.Handle == IntPtr.Zero, "one that's in use is noticed");
            Message hot = Message.Create(first.Handle, 0x0312, (IntPtr)1, IntPtr.Zero);
            typeof(KeyShortcut).GetMethod("WndProc", Any).Invoke(first, new object[] { hot }); Check(hits == 1, "pressing it does its job");
            Check(!(bool)Call(app, "TryShortcut", free) && Options.Shortcut == "", "one that's in use isn't saved");
            first.Set(""); Check((bool)Call(app, "TryShortcut", free) && Settings.Load().Shortcut == free, "free again once it's cleared, and saved");
            first.Set(free); Check(first.Taken, "the app has it now"); first.Set("");
            // The box itself
            ShortcutBox sb = new ShortcutBox(); string did = ""; sb.Picked = delegate (Keys q) { did += "pick " + nm(q) + ";"; return q != (Keys.Control | Keys.Alt | Keys.B); }; sb.Refused = delegate { did += "no;"; }; sb.Cleared = delegate { did += "clear;"; };
            foreach (Keys q in new Keys[] { Keys.Control | Keys.ControlKey, Keys.Control | Keys.Alt | Keys.Menu, Keys.Control | Keys.Alt | Keys.K, Keys.Control | Keys.Alt | Keys.B, Keys.Control | Keys.C, Keys.A, Keys.Delete })
                typeof(ShortcutBox).GetMethod("ProcessCmdKey", Any).Invoke(sb, new object[] { new Message(), q });
            Check(did == "pick ctrl+alt+k;pick ctrl+alt+b;no;no;clear;" && sb.Text == "Ctrl + Alt + K", "the box: " + did + " " + sb.Text); sb.Dispose();
            Check((bool)Call(app, "TryShortcut", "") && Settings.Load().Shortcut == "" && ((KeyShortcut)Get(app, "shortcut")).Handle == IntPtr.Zero, "cleared");
            File.WriteAllText(Settings.FilePath, File.ReadAllText(Settings.FilePath).Replace("Shortcut=", "Shortcut=ctrl+alt+space")); Check(Settings.Load().Shortcut == "ctrl+alt+space", "one picked in 1.4 is kept");
            Options.Shortcut = ""; Call(app, "SaveSettings");

            // The open chat: its name at the top, and the message box
            Part head = new Part(AccessibleRole.ButtonMenu, "Trip"), stop = new Part(AccessibleRole.PushButton, "Stop"), row = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "Add files and more"), new Part(AccessibleRole.PushButton, "Dictate"));
            Part inTalk = new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.StaticText, "Stop"), new Part(AccessibleRole.Grouping, null, new Part(AccessibleRole.PushButton, "Copy message")), new Part(AccessibleRole.ButtonMenu, "More actions"));
            Part whole = new Part(AccessibleRole.Document, "Trip", new Part(AccessibleRole.Grouping, null, head), new Part(AccessibleRole.Grouping, null, inTalk, row));
            using (Form f = new Form())
            {
                Page p = new Page(); p.Root = new Part(AccessibleRole.Window, null, whole); p.Size = new System.Drawing.Size(300, 300);
                f.Controls.Add(p); f.Show(); IntPtr h = p.Handle; Application.DoEvents();
                Func<string> now = delegate { Set2(typeof(OpenChat), "nextSearch", DateTime.MinValue); ChatRow r = OpenChat.Read(h); return r == null ? "none" : r.Title + "=" + r.State; };
                Check(now() == "Trip=idle", "the open chat: " + now());
                row.In.Add(stop); Check(now() == "Trip=working", "a Stop button: " + now());
                row.In.Remove(stop); Check(now() == "Trip=idle", "and gone again: " + now());
                whole.N = "Rome"; Check(now() == "none", "halfway to another chat: " + now());
                head.N = "Rome"; Check(now() == "Rome=idle", "there: " + now());
                whole.N = head.N = "New chat"; Check(now() == "none", "a new chat where nothing happens yet: " + now());
                row.In.Add(stop); Check(now() == "New chat=working", "its first reply, before it has a name: " + now());
                whole.N = head.N = "Oslo"; Set2(typeof(OpenChat), "nextSearch", DateTime.MinValue); ChatRow named = OpenChat.Read(h); Check(named.Title == "Oslo" && named.Was == "New chat", "then it gets one"); Check(OpenChat.Read(h).Was == null, "told once"); row.In.Remove(stop);
                whole.N = "ChatGPT"; Check(now() == "none", "no chat open: " + now());
            }
            Set2(typeof(OpenChat), "window", IntPtr.Zero); Check(OpenChat.Read(IntPtr.Zero) == null, "no window, no open chat");
            Set2(typeof(ChatList), "rows", null); Set2(typeof(ChatList), "list", null); Again();
            Check(ChatList.Read(IntPtr.Zero, taskNames.Contains) == null, "no window"); taskNames.Clear();
        }

        static void Upsets()
        {
            // Every icon can be shown again after a change of colors, also the hidden ones
            Fresh(); Claude("A", "working", "B", "working"); Close("B"); Options.Colors = "contrast"; Call(app, "BuildIcons");
            bool alive = true;
            foreach (object p in (System.Collections.IEnumerable)Get(app, "pets")) try { IntPtr h = ((NotifyIcon)Get(p, "Icon")).Icon.Handle; } catch (ObjectDisposedException) { alive = false; }
            Check(alive, "a hidden pet kept an icon that no longer exists"); Options.Colors = "standard"; Call(app, "BuildIcons");

            // A closed pet, asked for again
            Fresh(); Claude("A", "working"); Claude("A", ""); Close("A"); Check(States() == "", "closed: " + States());
            Claude("A", ""); Check(States() == "", "stays closed: " + States());
            ClickMenu("A"); Claude("A", ""); Check(States() == "A=idle", "shown again from the menu: " + States());
            Gpt(false, null, Task(1, "working", 0, 0)); Gpt(false, null, Task(1, "done", 0, 0)); Gpt(true, Id(1), Task(1, "done", 0, 0)); Close("Task 1"); ClickMenu("Task 1"); Gpt(false, null, Task(1, "done", 0, 0));
            Check(States() == "A=idle Task 1=idle", "a task you've read comes back without blinking: " + States());

            // Finished ones that are removed stay away until they do something new
            Fresh(); Claude("A", "working"); Claude("A", "done"); Call(app, "ClearStandbyPets"); Claude("A", "done"); Claude("A", "done");
            Check(States() == "", "removed while unread: " + States());
            Claude("A", "working"); Check(States() == "A=working", "back when it works again: " + States());
            Claude("A", "done"); Call(app, "ClearStandbyPets"); Claude("A", ""); Claude("A", "done"); Check(States() == "A=done*", "back when it's new again after you read it: " + States());

            // Only the logs to go by (Claude's Chat tab): new stays new
            Fresh(); Claude("A", "working"); Claude("A", "done"); LogsOnly("A", "idle"); Check(States() == "A=done*", "unread, and no list: " + States());
            Claude("A", "done"); Check(States() == "A=done*", "the list is back: " + States()); Claude("A", ""); Check(States() == "A=idle", "read: " + States());

            // Times
            Fresh(); Claude("A", "working"); Claude("A", "done"); Age("A", 2.1); Claude("A", ""); Check(Tip("A").Contains("2 h 6 min ago"), "reading it doesn't change when it finished: " + Tip("A"));
            ClaudeClosed(); Claude("A", ""); Check(Tip("A").Contains("2 h 6 min ago"), "nor does closing Claude: " + Tip("A"));
            Start(); Claude("A", ""); Check(Tip("A") == "A: Claude done", "after a restart nobody knows when: " + Tip("A"));
            Claude("A", "working"); Claude("A", ""); Check(Tip("A") == "A: Claude just finished, new", "until it works again: " + Tip("A"));

            // Closed while working, finished while you watched, working again
            Fresh(); Claude("A", "working"); Close("A"); Claude("A", "working"); Check(States() == "", "closed while working: " + States());
            Claude("A", ""); Check(States() == "", "still closed: " + States()); Claude("A", "working"); Check(States() == "A=working", "its next run shows: " + States());

            // Switching an app off and on
            Fresh(); Claude("A", "working"); Gpt(false, null, Task(1, "working", 3, 0));
            Options.ShowChatGpt = false; Feed(false, false, null, new GptTask[0]);
            Check(!Shown("Task 1") && MainTip() == "TaskAlert: 1 working, 0 waiting for you, 0 done", "the jobs of an app that's off don't count: " + MainTip());
            Options.ShowClaude = false; Call(app, "AppsChanged"); Check(!Shown("A") && MainTip().Contains("turned off in Settings"), "both off, at once: " + MainTip());
            Set(app, "scanning", true); Set(app, "gptScanning", true); Set(app, "startedUtc", now.AddDays(-3));
            Options.ShowClaude = Options.ShowChatGpt = true; Call(app, "Tick");
            Gpt(false, null, Task(1, "working", 0, 0), Task(2, "done", 0, 60), Task(3, "done", 0, 2000)); Claude("A", "working");
            Check(States() == "A=working Task 1=working Task 2=idle" && Shown("A") && Shown("Task 1"), "switched on: what just finished, nothing old: " + States());

            // Restored without news
            Fresh(); Claude("A", "working"); Call(app, "SavePets"); Start(); LogsOnly(); Call(app, "SetPetTip", Pet("A"));
            Check(States() == "A=idle" && Tip("A") == "A: Claude done", "restored with nothing in the logs: " + States() + " / " + Tip("A"));

            // Sorted by color: red, yellow, green on the taskbar, in the menu and on deck keys, whatever changes; the summary pet stays out of it
            Fresh(); Options.SortPets = true;
            Claude("A", "working", "B", "working"); Gpt(false, null, Task(1, "working", 0, 0), Task(2, "needs", 0, 0));
            Claude("A", "done", "B", "working"); Sorted("a red ChatGPT task comes before green and yellow Claude sessions", "needs working working done");
            Gpt(false, null, Task(1, "done", 2, 0), Task(2, "done", 0, 0)); Sorted("a finished one whose jobs still run is yellow", "working working done done");
            Random dice = new Random(7); string[] says = { "working", "needs", "done" };
            for (int i = 0; i < 60; i++)
            {
                Claude("A", says[dice.Next(3)], "B", says[dice.Next(3)], "C", says[dice.Next(3)]);
                Gpt(false, null, Task(1, says[dice.Next(3)], dice.Next(2), 0), Task(2, says[dice.Next(3)], 0, 0)); Sorted("round " + i, null);
            }
            Options.SortPets = false;
            Fresh(); Claude("A", "working"); Claude("A", "done"); Gpt(false, null, Task(2, "needs", 0, 0));
            Check(string.Join(" ", ((object[])Deck()["pets"]).Select(p => (string)((IDictionary<string, object>)p)["color"]).ToArray()) == "done needs", "not sorted: Claude first on deck keys");

            // Renamed: the closed one, and one whose list couldn't be read at that moment
            Fresh(); Claude("A", "working", "B", "working"); Close("A");
            Dictionary<string, string> names = (Dictionary<string, string>)typeof(Transcripts).GetField("renames", Any).GetValue(null);
            names["A"] = "A2"; names["B"] = "B2"; Options.Muted = new string[] { "B" };
            ScanResult w = new ScanResult(); w.State = "waking"; Call(app, "Apply", w);
            Claude("A2", "working", "B2", "working"); Check(States() == "B2=working" && Options.Muted[0] == "B2", "renamed: " + States());
            Check(Menu().Contains("A2") && !Menu().Contains("A"), "the closed one has its new name in the menu"); Options.Muted = new string[0];

            // Private mode: a closed task isn't a session
            Gpt(false, null, Task(7, "working", 0, 0)); Close("Task 7"); Call(app, "SetPrivate", true);
            Check(Menu().Count(m => m.StartsWith("Task ") && m != "Task 7") == 1, "a closed task is a task in private mode"); Call(app, "SetPrivate", false);
        }

        // ---- A pretend Claude window: a sidebar with sessions, and a conversation with links that look like sessions ----
        static string clicked;
        class Link : Control
        {
            protected override AccessibleObject CreateAccessibilityInstance() { return new Accessible(this); }
            class Accessible : ControlAccessibleObject
            {
                public Accessible(Control c) : base(c) { }
                public override AccessibleRole Role { get { return AccessibleRole.Link; } }
                public override string DefaultAction { get { return "Jump"; } }
                public override void DoDefaultAction() { clicked = Owner.Parent.Name + ": " + Owner.Text; }
            }
        }
        static Form Window(string[] sidebar, string[] conversation)
        {
            Form f = new Form(); f.Text = "Pretend Claude"; f.Size = new System.Drawing.Size(900, 900);
            foreach (string[] part in new string[][] { sidebar, conversation })
            {
                Panel p = new Panel(); p.Name = part == sidebar ? "sidebar" : "conversation"; p.Size = new System.Drawing.Size(400, 850); p.Left = part == sidebar ? 0 : 430;
                int y = 0;
                foreach (string t in part)
                {
                    Control c = t[0] == '>' ? (Control)new Link() : new Button();
                    c.Text = t.TrimStart('>'); c.Size = new System.Drawing.Size(300, 24); c.Top = y; y += 26;
                    p.Controls.Add(c); IntPtr made = c.Handle;
                }
                f.Controls.Add(p);
            }
            f.Show(); Application.DoEvents();
            return f;
        }
        static string Rows(Form f)
        {
            object root = Call(typeof(Scanner), "MsaaRoot", f.Handle);
            List<string> rows = new List<string>();
            foreach (object i in (System.Collections.IEnumerable)Call(typeof(Scanner), "LearnAndRead", root))
                if ((bool)Get(i, "Row") && (bool)Get(i, "InList")) rows.Add((string)Get(i, "Name"));
            return string.Join("|", rows.ToArray());
        }
        static string Click(Form f, string row, string title)
        {
            clicked = null;
            Set2(typeof(Scanner), "cachedRows", null);
            Scanner.OpenSession(f.Handle, row, title);
            return clicked;
        }
        static void Set2(Type t, string name, object v) { t.GetField(name, Any).SetValue(null, v); }

        static void Links()
        {
            string[] trap = { "Fix login, rename session", ">Urgent review Awaiting input", ">Fix login Running", "Copy", "Edit", "Like", "Press and hold to record" };
            foreach (string[] sidebar in new string[][] {
                new string[] { "New chat", "New session in Work", ">Fix login Running", ">Budget" },
                new string[] { "New chat", "New session in Work", ">Fix login Running", "New session in Home", ">Budget" },
                new string[] { "New chat", "Group and sort", ">Fix login Running", ">Budget" } })
                using (Form f = Window(sidebar, trap))
                {
                    string how = sidebar[1] + ", " + sidebar.Length + " items: ";
                    Check(Rows(f) == "Fix login Running|Budget", how + "only the sidebar's links are sessions: " + Rows(f));
                    Check(Click(f, "Fix login Running", "Fix login") == "sidebar: Fix login Running", how + "a session is opened in the sidebar: " + clicked);
                    Check(Click(f, "Urgent review Awaiting input", "Urgent review") == null, how + "a link in a conversation is never clicked: " + clicked);
                }
            using (Form f = Window(new string[] { "New chat", "Show sidebar" }, trap))
            {
                Check(Rows(f) == "", "a closed sidebar: no link is a session: " + Rows(f));
                Check(Click(f, "Fix login Running", "Fix login") == null, "a closed sidebar: nothing in the conversation is clicked: " + clicked);
            }
            using (Form f = Window(new string[] { "New session in Work", ">Budget" }, new string[] { ">Urgent review Awaiting input" }))
                Check(Rows(f) == "", "if the list can't be told from the conversation, no link is a session: " + Rows(f));
        }
    }
}
