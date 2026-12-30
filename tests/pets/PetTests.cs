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
