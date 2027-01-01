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
    partial class AlertContext : ApplicationContext
    {
        NotifyIcon tray;
        Control invoker;
        System.Windows.Forms.Timer timer;
        Settings settings;
        DateTime settingsStamp = DateTime.MinValue;
        string state = "off";
        DateTime workStart = DateTime.MinValue;
        DateTime overallQuietSince = DateTime.MinValue;
        DateTime lastRowsSeen = DateTime.UtcNow;   // last time Claude's session list could be read
        bool scanning = false;
        bool diagnosing = false;
        string lastError = "";

        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "TaskAlert";

        public AlertContext(string welcome)
        {
            bool firstRun = !File.Exists(Settings.FilePath);
            settings = Settings.Load();
            ApplyPrivacy();
            try { File.Delete(ScanFile); } catch { }   // the last troubleshooting report
            settingsStamp = settings.Unread ? DateTime.MaxValue : SettingsStamp();   // not read: Tick tries again

            invoker = new Control();
            IntPtr force = invoker.Handle;   // create the handle so BeginInvoke works

            if (firstRun && !WindowsAnimates()) { settings.WorkingMotion = settings.NeedsMotion = "still"; settings.Save(); settingsStamp = SettingsStamp(); }
            BuildIcons();

            tray = new NotifyIcon();
            tray.Icon = claudeArt.Still["off"];
            tray.Text = "TaskAlert";
            tray.ContextMenuStrip = new ContextMenuStrip();
            // Size the menu's tick/icon column for the display scaling (it defaults to 16 px, which squeezes the
            // ticks into small boxes at 125% / 150%).
            int menuIcon = Math.Max(16, SystemInformation.SmallIconSize.Width);
            tray.ContextMenuStrip.ImageScalingSize = new Size(menuIcon, menuIcon);
            tray.ContextMenuStrip.Items.Add("TaskAlert");
            tray.ContextMenuStrip.Opening += delegate (object o, System.ComponentModel.CancelEventArgs e) { BuildMenu(); e.Cancel = false; };
            tray.MouseUp += delegate (object o, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left)
                {
                    System.Reflection.MethodInfo mi = typeof(NotifyIcon).GetMethod("ShowContextMenu",
                        System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                    if (mi != null) mi.Invoke(tray, null);
                }
            };
            tray.BalloonTipClicked += delegate { OpenPopup(tray); };
            tray.Visible = true;
            LoadPets();
            ApplyShortcut();
            SystemEvents.SessionSwitch += OnSessionSwitch;
            SystemEvents.SessionEnding += OnSessionEnding;
            try { File.Delete(DeckFile); } catch { }   // left by a crash: it can hold pictures with names
            ListenForQuit();
            ListenForHello();

            // The installer normally adds the startup entry; a first run without one (e.g. /portable) adds it here.
            if (firstRun && !StartsWithWindows && Installer.IsInstalledCopy()) StartsWithWindows = true;
            if (welcome == "updated")
                ShowWelcome("TaskAlert updated to " + Program.Version, "Your pets and settings were kept.");
            else if (welcome == "reinstalled")
                ShowWelcome("TaskAlert " + Program.Version + " reinstalled", "Your pets and settings were kept.");
            else if (firstRun || welcome == "installed") ShowWelcomeWindow();

            timer = new System.Windows.Forms.Timer();
            timer.Interval = settings.ScanIntervalMs;
            timer.Tick += delegate { Tick(); };
            timer.Start();

            anim = new System.Windows.Forms.Timer();
            anim.Interval = 100;
            anim.Tick += delegate { Animate(); };
            anim.Start();
        }

        // ---- Optional animations ---------------------------------------------------------------
        // Working (yellow) pets dance, pulse or stay still; pets that need you (red) wave, pulse or stay still.
        // Dance and wave: the 8 frames of the pet's figure (see Figure), in steady color: slow and calm for working, lively with a long pause for needs you.
        // Pulse: the color fades bright -> dark -> bright every 6 s, in 60 steps.
        // Blink when done: a green "done, unread" pet turns white for 0.3 s every 2.5 s, until you open the session.
        // Yellow also means agents / background jobs the session started are still running. Green never moves.
        const int PulseFrames = 60;
        // Everything one figure can look like in the tray. Claude's sessions have one figure, ChatGPT's tasks another; you pick which.
        class Art
        {
            public Figure Figure;
            public Dictionary<string, Icon> Still = new Dictionary<string, Icon>();   // off, ready, working, needs
            public Icon[] Dance, Wave, Pulse, PulseRed;
            public Icon White;
            public IEnumerable<Icon> All() { return Still.Values.Concat(Dance).Concat(Wave).Concat(Pulse).Concat(PulseRed).Concat(new Icon[] { White }).Distinct(); }
        }
        Art claudeArt, gptArt;
        Art ArtOf(SessionPet p) { return p.Gpt ? gptArt : claudeArt; }
        string iconKey = "";

        string IconKey() { return settings.Colors + "|" + settings.OwnColors + "|" + settings.ClaudePet + "|" + settings.ChatGptPet; }

        // The pets in the chosen colors. Called at start and whenever those settings change.
        void BuildIcons()
        {
            iconKey = IconKey();
            Palette pal = settings.Palette();
            List<Icon> old = new List<Icon>();
            if (claudeArt != null) { old.AddRange(claudeArt.All()); old.AddRange(gptArt.All()); }
            claudeArt = MakeArt(Figure.Of(settings.ClaudePet), pal); gptArt = MakeArt(Figure.Of(settings.ChatGptPet), pal);
            if (tray != null)
            {
                // Hidden ones too: Windows asks for every icon again when Explorer restarts.
                foreach (SessionPet p in pets) p.Icon.Icon = p.Active && p.State != "" ? IconFor(p) : ArtOf(p).Still["ready"];
                tray.Icon = MainIcon();
            }
            foreach (Icon i in old) i.Dispose();
        }

        static Art MakeArt(Figure f, Palette pal)
        {
            Color work = pal.Working, need = pal.Needs;
            Art a = new Art();
            a.Figure = f;
            a.Still["off"] = MakePet(f.Still, Color.Black, Color.White, Color.White);
            a.Still["ready"] = MakePet(f.Done, pal.Done, Color.Black, Color.Black);
            a.Still["working"] = MakePet(f.Working[0], work, Color.Black, Color.Black);
            a.Still["needs"] = MakePet(f.Needs[Figure.Frames - 1], need, Color.Black, Color.Black);
            a.Pulse = PulseIcons(f.Working[0], work); a.PulseRed = PulseIcons(f.Needs[Figure.Frames - 1], need);
            a.Dance = FrameIcons(f.Working, work); a.Wave = FrameIcons(f.Needs, need);
            a.White = MakePet(f.Done, pal.Blink, Color.Black, Color.Black);
            return a;
        }

        // One slow fade down and back up. Steps with the same color share one icon, so the taskbar isn't told twice.
        static Icon[] PulseIcons(Figure.Frame figure, Color body)
        {
            Icon[] set = new Icon[PulseFrames];
            Dictionary<int, Icon> drawn = new Dictionary<int, Icon>();
            for (int f = 0; f < PulseFrames; f++)
            {
                Color c = Dim(body, PulseLevel((double)f / PulseFrames));
                if (!drawn.TryGetValue(c.ToArgb(), out set[f])) drawn[c.ToArgb()] = set[f] = MakePet(figure, c, Color.Black, Color.Black);
            }
            return set;
        }
        static double PulseLevel(double t) { return 0.7 + 0.3 * Math.Cos(2 * Math.PI * t); }   // t 0 to 1: 1.0 -> 0.4 -> 1.0 (stays visible)

        static Icon[] FrameIcons(Figure.Frame[] frames, Color body)
        {
            Icon[] set = new Icon[frames.Length];
            for (int f = 0; f < set.Length; f++)
            {
                // The same pose again is the same icon, so the taskbar isn't told about it
                int same = Array.FindIndex(frames, delegate (Figure.Frame g) { return ReferenceEquals(g.Rows, frames[f].Rows); });
                set[f] = same < f ? set[same] : MakeIcon(Figure.Draw(frames[f], body, TrayIconSize));
            }
            return set;
        }

        static Color Dim(Color c, double k) { return Color.FromArgb((int)(c.R * k), (int)(c.G * k), (int)(c.B * k)); }
        System.Windows.Forms.Timer anim;
        int animTick = 0;
        bool animShown = false;

        // The picture for right now. All of it goes by the clock, so the pets move together.
        Icon Moving(Art a, bool needs)
        {
            string motion = needs ? settings.NeedsMotion : settings.WorkingMotion;
            uint now = (uint)Environment.TickCount;
            if (motion == "still") return a.Still[needs ? "needs" : "working"];
            if (motion == "pulse") return (needs ? a.PulseRed : a.Pulse)[now % 6000 * PulseFrames / 6000];
            return needs ? a.Wave[Figure.NeedsAt(now)] : a.Dance[Figure.WorkingAt(now)];
        }

        // The pet that sums them all up: Claude's figure, or ChatGPT's while only ChatGPT is open.
        Icon MainIcon()
        {
            string st = Overall;
            Art a = state == "off" && termState == "off" && chatState == "off" && gptState != "off" ? gptArt : claudeArt;
            if (st == "needs" || st == "working") return Moving(a, st == "needs");
            Icon ic;
            return a.Still.TryGetValue(st, out ic) ? ic : a.Still["off"];
        }

        Icon IconFor(SessionPet p)
        {
            Art a = ArtOf(p);
            string st = p.State;
            if (st == "off") return a.Still["off"];
            if (st == "needs") return Moving(a, true);
            if (st == "working" || p.Background > 0) return Moving(a, false);
            if (p.Unseen && settings.BlinkDone && animTick % 25 < 3) return a.White;
            return a.Still["ready"];
        }

        // Claude's and ChatGPT's states in one: whatever needs you most.
        string Overall
        {
            get
            {
                foreach (string st in new string[] { "needs", "working", "ready" }) if (state == st || gptState == st || termState == st || chatState == st) return st;
                return "off";
            }
        }

        // Nobody is looking while the PC is locked, so the pets rest.
        void OnSessionSwitch(object o, SessionSwitchEventArgs e)
        {
            if (e.Reason == SessionSwitchReason.SessionLock || e.Reason == SessionSwitchReason.ConsoleDisconnect) locked = true;
            if (e.Reason == SessionSwitchReason.SessionUnlock || e.Reason == SessionSwitchReason.ConsoleConnect) locked = false;
        }

        // Windows is shutting down or signing out: no pictures with names stay in the deck's file.
        void OnSessionEnding(object o, SessionEndingEventArgs e) { try { File.Delete(DeckFile); deckLast = ""; } catch { } }

        // Windows' own switch, "Show animations in Windows". Unknown counts as on.
        static bool WindowsAnimates()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop"))
                {
                    byte[] mask = k == null ? null : k.GetValue("UserPreferencesMask") as byte[];
                    return mask == null || mask.Length < 5 || (mask[4] & 2) != 0;
                }
            }
            catch { return true; }
        }

        int clockTick = 0;
        bool claudeInFront = false;   // at the last scan
        void Animate()
        {
            clockTick++;
            DeckTick();
            if (clockTick % 72000 == 0 && settings.KeepLog) ApplyPrivacy();   // every 2 hours: is the log\'s time up?
            // Every 30 s: refresh the "for 4 min" / "12 min ago" part of each hover text.
            if (clockTick % 300 == 0) foreach (SessionPet p in pets) if (p.Active && p.Icon.Visible) SetPetTip(p);
            if (clockTick % 300 == 0 && settings.RemoveDoneHours > 0) RemoveOldDone();
            // Every 10 s, if turned on: repeat the "done" chime while a finished session hasn't been looked at.
            if (clockTick % 100 == 0 && !Paused && settings.ChimeNow() && settings.RepeatDoneSound)
                foreach (SessionPet p in pets)
                    if (p.Active && !(settings.OnlyWhenUnfocused && (p.Gpt ? gptInFront : p.Term ? TermInFront(p) : claudeInFront)) && !Settings.InList(settings.Muted, p.Key) && p.Unseen && p.Background == 0 && (p.State == "done" || p.State == "idle")) { Chimes.SetVolume(settings.ChimeVolume); Chimes.PlayDone(); break; }
            if (clockTick % 10 == 0 && settings.SortPets) SortPetsByColor();
            if ((locked || sharing) != tipsLocked)   // just locked or shared, or back: names away, or back
            {
                tipsLocked = locked || sharing;
                foreach (SessionPet p in pets) if (p.Active && p.State != "" && p.State != "off") SetPetTip(p);
            }
            if (locked) return;
            bool on = settings.WorkingMotion != "still" || settings.NeedsMotion != "still" || settings.BlinkDone;
            if (!on && !animShown) return;   // nothing animating and nothing to put back
            animShown = on;
            animTick++;
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Icon.Visible || p.State == "" || p.State == "off") continue;
                Icon want = IconFor(p);
                if (!ReferenceEquals(p.Icon.Icon, want)) p.Icon.Icon = want;
            }
            if (tray.Visible)
            {
                Icon want = MainIcon();
                if (!ReferenceEquals(tray.Icon, want)) tray.Icon = want;
            }
        }

        static Icon MakePet(Figure.Frame figure, Color body, Color outline, Color eye)
        {
            return MakeIcon(StillBitmap(figure, body, outline, eye, TrayIconSize));
        }
        static int TrayIconSize { get { return Math.Max(16, SystemInformation.SmallIconSize.Width); } }
        static Icon MakeIcon(Bitmap bmp)
        {
            IntPtr h = bmp.GetHicon();
            Icon icon = (Icon)Icon.FromHandle(h).Clone();
            Native.DestroyIcon(h);
            bmp.Dispose();
            return icon;
        }

        // A pet that stays where it is, in the middle of its square.
        public static Bitmap StillBitmap(Figure.Frame figure, Color body, Color outline, Color eye, int size)
        {
            string[] rows = figure.Rows;
            return Figure.DrawRows(rows, body, outline, eye, size, (size - (rows.Length + 2) * (size / 16f)) / 2f);
        }

        // ---- Decks (optional) ------------------------------------------------------------------
        // With the TaskAlert plugin for a deck installed (see the decks folder), the pets also show on the deck's keys. The two
        // only share files in TaskAlert's own folder: deck.json (the pets, written when something changes) and
        // deck-open.txt (the session whose key was pressed). Without the plugin, neither is written or read.
        bool deckOn = false;
        string deckLast = "";
        static string DeckFile { get { return Path.Combine(Settings.Dir, "deck.json"); } }
        // Held open while this runs. After a crash or a power cut nobody holds it, so the deck knows that deck.json is old.
        static string DeckLockFile { get { return Path.Combine(Settings.Dir, "deck.lock"); } }
        FileStream deckLock;
        void HoldDeck(bool on)
        {
            if (on == (deckLock != null)) return;
            if (!on) { deckLock.Dispose(); deckLock = null; return; }
            try
            {
                if (File.Exists(DeckLockFile) && (File.GetAttributes(DeckLockFile) & FileAttributes.ReparsePoint) != 0) return;
                Directory.CreateDirectory(Settings.Dir);
                deckLock = new FileStream(DeckLockFile, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (IOException) { }                   // the plugin is just looking: next tick
            catch (UnauthorizedAccessException) { }
        }
        static string DeckOpenFile { get { return Path.Combine(Settings.Dir, "deck-open.txt"); } }
        static readonly string[] DeckPlugins = {
            @"Ulanzi\UlanziDeck\Plugins\com.ulanzi.taskalert.ulanziPlugin",
            @"Elgato\StreamDeck\Plugins\com.retch.taskalert.sdPlugin",
            @"HotSpot\StreamDock\plugins\com.retch.taskalert.sdPlugin",   // Mirabox, Ajazz, Fifine
            @"opendeck\plugins\com.retch.taskalert.sdPlugin" };
        static bool HasDeckPlugin(string appData)
        {
            foreach (string p in DeckPlugins) if (Directory.Exists(Path.Combine(appData, p))) return true;
            return false;
        }

        // Encrypted from version 1.3 on. An older plugin couldn't read that, and a copy that isn't installed isn't where the plugin looks for it.
        bool deckSealed = false;
        static bool CanSeal(string appData)
        {
            foreach (string p in DeckPlugins)
            {
                string dir = Path.Combine(appData, p);
                if (!Directory.Exists(dir)) continue;
                try
                {
                    System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(SafeFile.ReadSmall(Path.Combine(dir, "manifest.json"), 1 << 20) ?? "", "\"Version\"\\s*:\\s*\"(\\d{1,4})\\.(\\d{1,4})");
                    if (!m.Success || int.Parse(m.Groups[1].Value) * 10000 + int.Parse(m.Groups[2].Value) < 10003) return false;
                }
                catch { return false; }
            }
            return true;
        }

        void DeckTick()
        {
            if (clockTick % 100 == 1)
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                deckOn = HasDeckPlugin(appData);
                bool seal = deckOn && Installer.IsInstalledCopy() && CanSeal(appData);
                if (seal != deckSealed) { deckSealed = seal; deckLast = ""; }
            }
            if (!deckOn)
            {
                // No deck plugin, or not any more: no pictures with names stay behind.
                HoldDeck(false);
                if (clockTick % 100 == 1) { try { File.Delete(DeckFile); File.Delete(DeckOpenFile); } catch { } deckLast = ""; }
                return;
            }
            if (clockTick % 5 == 0) { HoldDeck(true); WriteDeck(false); }
            try
            {
                if (!File.Exists(DeckOpenFile)) return;
                bool fresh = (DateTime.UtcNow - File.GetLastWriteTimeUtc(DeckOpenFile)).TotalSeconds < 10;
                string id = (SafeFile.ReadSmall(DeckOpenFile, 4096) ?? "").Trim();
                File.Delete(DeckOpenFile);
                if (!fresh) return;
                foreach (SessionPet p in pets)
                    if (p.Active && DeckId(p.Key) == id)
                    {
                        Log.Write("deck: key pressed");
                        // Windows only lets the program that got the last input bring a window forward. The key press
                        // went to the deck, so send an empty mouse event (it moves and clicks nothing) first.
                        Native.mouse_event(0x0001, 0, 0, 0, UIntPtr.Zero);
                        OpenPet(p);
                        break;
                    }
            }
            catch (IOException) { }                   // still being written: next tick
            catch (UnauthorizedAccessException) { }
        }

        void WriteDeck(bool closing)
        {
            string json = DeckJson(closing);
            if (json == deckLast) return;
            try { SafeFile.Write(DeckFile, deckSealed ? DeckSeal.Wrap(json, ownPid, !closing) : json); deckLast = json; }
            catch { }   // being read right now: next tick
        }

        static readonly int ownPid = System.Diagnostics.Process.GetCurrentProcess().Id;
        string DeckJson(bool closing)
        {
            Palette pal = settings.Palette();
            StringBuilder sb = new StringBuilder("{\"running\":" + (closing ? "false" : "true"));
            sb.Append(",\"pid\":" + ownPid);
            sb.Append(",\"state\":\"" + Overall + "\",\"pets\":[");
            // Claude's first, each app's in the order they stand on the taskbar, as far as Windows will say. Sorted by color: red, yellow, green.
            List<SessionPet> shown = new List<SessionPet>();
            Dictionary<SessionPet, int> left = new Dictionary<SessionPet, int>();
            bool placed = true;
            foreach (SessionPet p in pets)
                if (!closing && p.Active && p.Icon.Visible && p.State != "" && p.State != "off")
                {
                    shown.Add(p); left[p] = IconLeft(p.Icon);
                    if (left[p] == int.MinValue) placed = false;
                }
            shown = shown.OrderBy(p => settings.SortPets ? ColorRank(p) : 0).ThenBy(p => p.Gpt).ThenBy(p => placed ? left[p] : 0).ToList();   // Claude first
            for (int i = 0; i < shown.Count; i++)
            {
                SessionPet p = shown[i];
                bool busy = p.State == "working" || p.Background > 0;
                // What IconFor draws: red and yellow move as chosen in the settings, green never does.
                string color = p.State == "needs" ? "needs" : busy ? "working" : "done";
                string motion = color == "needs" ? settings.NeedsMotion : color == "working" ? settings.WorkingMotion : "still";
                if (color == "done" && p.Unseen && settings.BlinkDone) motion = "blink";
                if (locked) motion = "still";
                bool pulses = motion == "pulse", blinks = motion == "blink", dances = motion == "dance" || motion == "wave";
                sb.Append((i > 0 ? "," : "") + "{\"title\":" + JsonText(DeckId(p.Key)));
                sb.Append(",\"color\":\"" + color + "\",\"pulse\":" + (pulses || dances ? "true" : "false") + ",\"dance\":" + (dances ? "true" : "false") + ",\"blink\":" + (blinks ? "true" : "false"));
                sb.Append(",\"frames\":" + DeckFrames(ArtOf(p).Figure, Shown(p), color, motion, pal) + "}");
            }
            return sb.Append("]}").ToString();
        }

        // The pictures for one key, as a JSON list of base64 PNGs. The plugin looks every 250 ms.
        //   dance, wave: the 8 frames ("pulse" and "dance" are both true then), in the time of Figure.WorkingAt and NeedsAt
        //   pulse: 13 brightness steps, bright to dark, played there and back
        //   blink: the pet and the white pet; still: one picture
        Dictionary<string, string> deckFrames = new Dictionary<string, string>();
        static string NameOf(Figure f) { return Array.Find(Figure.Names, delegate (string n) { return Figure.Of(n) == f; }); }
        string DeckFrames(Figure figure, string name, string color, string motion, Palette pal)
        {
            string key = Array.IndexOf(Figure.Names, NameOf(figure)) + "|" + color + "|" + motion + "|" + pal.For(color).ToArgb() + "|" + name, got;
            if (deckFrames.TryGetValue(key, out got)) return got;
            if (deckFrames.Count > 100) deckFrames.Clear();
            Color c = pal.For(color);
            Figure.Frame rest = color == "done" ? figure.Done : color == "needs" ? figure.Needs[Figure.Frames - 1] : figure.Working[0];
            List<string> pics = new List<string>();
            if (motion == "dance") foreach (Figure.Frame f in figure.Working) pics.Add(KeyPng(figure, name, c, f, true));
            else if (motion == "wave") foreach (Figure.Frame f in figure.Needs) pics.Add(KeyPng(figure, name, c, f, true));
            else if (motion == "pulse") for (int i = 0; i <= 12; i++) pics.Add(KeyPng(figure, name, Dim(c, PulseLevel(i / 24.0)), rest, false));
            else pics.Add(KeyPng(figure, name, c, rest, false));
            if (motion == "blink") pics.Add(KeyPng(figure, name, pal.Blink, rest, false));
            return deckFrames[key] = "[\"" + string.Join("\",\"", pics.ToArray()) + "\"]";
        }

        static string KeyPng(Figure figure, string name, Color body, Figure.Frame frame, bool moves)
        {
            using (Bitmap b = DrawKey(name, body, figure, frame, moves))
            using (MemoryStream m = new MemoryStream())
            {
                b.Save(m, System.Drawing.Imaging.ImageFormat.Png);
                return Convert.ToBase64String(m.ToArray());
            }
        }

        // One deck key, 196 x 196: the pet with the project's name under it. "Name (GBA) - V1.0 Release" shows as "Name".
        static Bitmap DrawKey(string name, Color body, Figure figure, Figure.Frame frame, bool moves)
        {
            name = ProjectName(name);
            Bitmap bmp = new Bitmap(196, 196, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.Clear(Color.FromArgb(31, 30, 29));
                // The still pet sits in the middle of its square; a frame has its feet near the bottom, with room to hop above.
                int size = name.Length > 0 ? figure.KeySize : 144, x = (196 - size) / 2;
                using (Bitmap pet = moves ? Figure.Draw(frame, body, size) : StillBitmap(frame, body, Color.Black, Color.Black, size))
                    g.DrawImage(pet, new Rectangle(x, name.Length == 0 ? x : moves ? 0 : -6, size, size));
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using (StringFormat sf = new StringFormat())
                using (SolidBrush br = new SolidBrush(Color.FromArgb(240, 238, 230)))
                {
                    sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Center;
                    sf.Trimming = StringTrimming.EllipsisCharacter;
                    RectangleF box = new RectangleF(4, 114, 188, 78);
                    for (float pt = 32; ; pt -= 2)
                        using (Font font = new Font("Segoe UI", pt, FontStyle.Bold, GraphicsUnit.Pixel))
                        {
                            // The biggest size where the name fits in two lines without splitting a word.
                            bool fits = g.MeasureString(name, font, new SizeF(box.Width, 1000), sf).Height <= box.Height;
                            foreach (string w in name.Split(' ')) if (g.MeasureString(w, font).Width > box.Width) fits = false;
                            if (!fits && pt > 22) continue;
                            g.DrawString(name, font, br, box, sf);
                            break;
                        }
                }
            }
            return bmp;
        }

        public static string JsonText(string s)
        {
            StringBuilder sb = new StringBuilder("\"");
            foreach (char c in s)
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32) sb.Append("\\u" + ((int)c).ToString("x4"));
                else sb.Append(c);
            return sb.Append("\"").ToString();
        }

        // Windows strips "&" from tray tooltips twice ("&" vanishes, "&&" shows an underline);
        // "&&&" is what comes out as one "&" (checked on the real Windows 10 tray). Keeps within the 63-char limit.
        public static string TrayText(string s)
        {
            if (s.Length > 63) s = s.Substring(0, 60) + "...";
            string e = s.Replace("&", "&&&");
            while (e.Length > 63 && s.Length > 4) { s = s.Substring(0, s.Length - 4) + "..."; e = s.Replace("&", "&&&"); }
            return e;
        }

        DateTime SettingsStamp()
        {
            try { return File.Exists(Settings.FilePath) ? File.GetLastWriteTimeUtc(Settings.FilePath) : DateTime.MinValue; }
            catch { return DateTime.MinValue; }
        }

        void Tick()
        {
            DateTime stamp = SettingsStamp();
            if (stamp != settingsStamp)
            {
                Settings now = Settings.TryLoad(false);
                if (!now.Unread)   // else keep the ones in use, and try again next time
                {
                    settingsStamp = stamp;
                    if (!now.SaveNames) { now.Muted = settings.Muted; now.Kept = settings.Kept; }   // only known here
                    settings = now;
                    ApplyPrivacy();
                    timer.Interval = settings.ScanIntervalMs;
                    if (IconKey() != iconKey) BuildIcons();
                    ApplyShortcut();
                }
            }
            if (settings.ShowClaude && ++versionTick % 30 == 1) CheckClaudeVersion();   // about once a minute
            if (settings.ShowChatGpt && !gptWasShown) startedUtc = DateTime.UtcNow;   // switched on: as if the app had just started
            gptWasShown = settings.ShowChatGpt;
            Settings s = settings;
            TickGpt(s);
            TickTerminals(s);
            TickClaudeChats(s);
            // Each app has a scan of its own, so one that doesn't answer never holds up the other's pets.
            if (scanning) return;
            scanning = true;
            List<string> known = new List<string>();
            foreach (SessionPet p in pets) if (p.Active && p.Desk) known.Add(p.Title);
            Scanner.KnownTitles = known.ToArray();
            ThreadPool.QueueUserWorkItem(delegate
            {
                ScanResult r = null;
                string err = "";
                try { r = s.ShowClaude ? Scanner.Scan(s) : new ScanResult(); }   // a new one says "off"
                catch (Exception ex) { err = ex.GetType().Name; }   // its message could hold a path or a name
                try
                {
                    invoker.BeginInvoke((MethodInvoker)delegate
                    {
                        scanning = false;
                        lastError = err;
                        if (!settings.ShowClaude) r = new ScanResult();   // switched off meanwhile
                        if (r != null) Apply(r);
                        ShowOverall();
                    });
                }
                catch { scanning = false; }
            });
        }

        void Apply(ScanResult r)
        {
            claudeInFront = r.Foreground; claudeAsks = r.Asks;
            string next = r.State;
            string detail = r.Detail;   // a button's name, "3 sessions", or a session's name
            if (Hiding) foreach (SessionInfo si in r.Sessions) if (si.Title == detail) { detail = Shown(detail); break; }
            if (next == "waking") return;   // keep the current color while Claude's tree is being built
            if (next == "off") SetPetsOff();
            else if (r.SawRows || r.LogsOnly) { r.Renames = Transcripts.TakeRenames(); UpdatePets(r); if (r.SawRows) lastRowsSeen = DateTime.UtcNow; }
            // With the session list in view (or the logs to go by), the session pets give the alerts (naming the session).
            bool petsAlert = r.SawRows || r.LogsOnly || AnyChatPet;

            // The overall pet settles the same way as the session pets before turning green.
            if (next == "ready" && (state == "working" || state == "needs"))
            {
                if (overallQuietSince == DateTime.MinValue) overallQuietSince = DateTime.UtcNow;
                if ((DateTime.UtcNow - overallQuietSince).TotalSeconds < settings.GreenAfterSeconds) return;
            }
            overallQuietSince = DateTime.MinValue;

            if (next == state) return;
            string prev = state;
            state = next;
            bool alertOk = (!settings.OnlyWhenUnfocused || !r.Foreground) && !petsAlert;

            if (next == "working" && (prev == "ready" || prev == "off")) workStart = DateTime.UtcNow;
            if (next == "needs" && alertOk)
                Alert("Claude needs you", "Claude is waiting for your approval" + (detail.Length > 0 ? " (" + detail + ")" : "") + ".", true);
            if (next == "ready" && prev == "working" && alertOk && workStart != DateTime.MinValue)
            {
                double secs = (DateTime.UtcNow - workStart).TotalSeconds;
                if (secs >= settings.MinSecondsForDonePopup)
                    Alert("Claude is done", "Claude finished replying" + (secs >= 60 ? " after " + (int)(secs / 60) + "m " + (int)(secs % 60) + "s" : "") + ".", false);
            }
            if (next != "working" && next != "needs") workStart = DateTime.MinValue;

        }

        // ---- One pet per session -------------------------------------------------------------
        // Each Code session whose sidebar row says Running / Awaiting input / Unread response gets
        // its own pet. Pets are reused in creation order and only hidden, never removed, so each
        // slot keeps the same tray id and Windows remembers where you placed it.
        class SessionPet
        {
            public NotifyIcon Icon;
            public bool Active;
            public string Title = "", Row = "", State = "";
            public string Id;                                 // the ChatGPT task, terminal session or Claude chat it shows; null = one of the Claude app's
            public bool Desk { get { return Id == null; } }
            public bool Term { get { return Terminals.IsId(Id); } }
            public bool CChat { get { return ClaudeChats.IsId(Id); } }
            public bool Gpt { get { return Id != null && !Term && !CChat; } }
            // What it's remembered by. Claude's sessions go by name; ChatGPT's tasks have a number, and may share a name.
            public string Key { get { return KeyOf(Title, Id); } }
            public static string KeyOf(string title, string id) { return id == null ? title : (Terminals.IsId(id) ? TermKey : ClaudeChats.IsId(id) ? ChatKey : GptKey) + id; }
            public string App { get { return Gpt ? "ChatGPT" : "Claude"; } }
            public int Misses;
            public bool Lost;                                 // a Claude chat that can't be seen now: its color is from the last look
            public DateTime WorkStart = DateTime.MinValue;
            public DateTime QuietSince = DateTime.MinValue;   // when it first looked done, while still yellow or red
            public bool Unseen;   // finished and not looked at yet: blinks (if on) until you click it or open the session
            public int Background;   // agents / background commands still running for this session
            public DateTime Since = DateTime.UtcNow;            // when its color last changed (for "for 4 min" / "12 min ago")
            public bool NoTime;                               // already finished when first seen: nobody knows when
            public string Before = "";                        // its state when its app was closed, and since when it had it
            public DateTime BeforeSince;
            public DateTime NeedsLeft = DateTime.MinValue;   // when it last stopped being red
        }
        List<SessionPet> pets = new List<SessionPet>();
        SessionPet menuPet;                                                       // the pet whose menu is opening
        Dictionary<string, string> closedPets = new Dictionary<string, string>();  // title -> its state when you closed it
        readonly HashSet<string> removedPets = new HashSet<string>();              // finished sessions whose pets you removed while Claude still called them unread
        Dictionary<string, DateTime> renamedAway = new Dictionary<string, DateTime>();  // old title -> when the session was renamed
        IntPtr claudeHwnd = IntPtr.Zero;

        // Going from working / needs-you to done / idle waits for GreenAfterSeconds of quiet: sessions often pause
        // between turns while their helpers keep going. Everything else changes at once.
        static bool Calming(SessionPet p, string next)
        {
            return (p.State == "working" || p.State == "needs") && (next == "done" || next == "idle");
        }
        bool Settled(SessionPet p)
        {
            if (p.QuietSince == DateTime.MinValue) p.QuietSince = DateTime.UtcNow;
            if ((DateTime.UtcNow - p.QuietSince).TotalSeconds < settings.GreenAfterSeconds) return false;
            p.QuietSince = DateTime.MinValue;
            return true;
        }

        void UpdatePets(ScanResult r)
        {
            claudeHwnd = r.Hwnd;
            bool alertOk = !settings.OnlyWhenUnfocused || !r.Foreground;
            Dictionary<string, SessionInfo> now = new Dictionary<string, SessionInfo>();
            foreach (SessionInfo si in r.Sessions) now[si.Title] = si;
            bool changed = false;
            // A renamed session keeps its pet (and its place on the taskbar) under the new name.
            if (r.Renames != null)
                foreach (KeyValuePair<string, string> rn in r.Renames)
                {
                    string at;
                    if (closedPets.TryGetValue(rn.Key, out at)) { closedPets.Remove(rn.Key); closedNames.Remove(rn.Key); closedPets[rn.Value] = at; closedNames[rn.Value] = rn.Value; renamedAway[rn.Key] = DateTime.UtcNow; }
                    if (removedPets.Remove(rn.Key)) removedPets.Add(rn.Value);
                    if (Settings.InList(settings.Muted, rn.Key) || Settings.InList(settings.Kept, rn.Key))
                    {
                        settings.Muted = Settings.Renamed(settings.Muted, rn.Key, rn.Value);
                        settings.Kept = Settings.Renamed(settings.Kept, rn.Key, rn.Value);
                        SaveSettings();
                    }
                    foreach (SessionPet p in pets)
                        if (p.Desk && p.Title == rn.Key)
                        {
                            Log.Write("pet: " + Log.Name(rn.Key) + " renamed to " + Log.Name(rn.Value));
                            Log.Renamed(rn.Key, rn.Value);
                            p.Title = rn.Value; p.Misses = 0; changed = true;
                            foreach (NotifyIcon k in new List<NotifyIcon>(popupFor.Keys)) if (popupFor[k] == rn.Key) popupFor[k] = rn.Value;
                            renamedAway[rn.Key] = DateTime.UtcNow; renamedAway.Remove(rn.Value);
                            if (p.Active) SetPetTip(p);
                        }
                }
            // Never two pets for one session: Claude's sidebar can show a new name before the log reports the
            // rename, so a pet under the new name may already exist. Keep the first, drop the rest.
            HashSet<string> seenTitles = new HashSet<string>();
            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Desk) continue;
                if (seenTitles.Add(p.Title)) continue;
                Log.Write("pet: duplicate " + Log.Name(p.Title) + " removed");
                p.Active = false; p.State = ""; p.Unseen = false; p.Icon.Visible = false; changed = true;
            }
            // Closed or removed, and its row has no status any more: from here on, any news brings its pet back.
            if (!r.LogsOnly)
            {
                foreach (string t in new List<string>(closedPets.Keys))
                    if (!t.StartsWith(GptKey, StringComparison.Ordinal) && !t.StartsWith(TermKey, StringComparison.Ordinal) && !t.StartsWith(ChatKey, StringComparison.Ordinal) && !now.ContainsKey(t) && r.RowOf(t) != null) closedPets[t] = "idle";
                removedPets.RemoveWhere(delegate (string t) { return !now.ContainsKey(t) && r.RowOf(t) != null; });
            }
            foreach (SessionPet p in pets)
                if (p.Active && p.Desk && p.State == "off") { p.State = ""; p.Misses = 1; ShowIcon(p); }   // Claude is back
            UpdateMainVisible();

            foreach (SessionPet p in pets)
            {
                if (!p.Active || !p.Desk) continue;
                SessionInfo si;
                if (now.TryGetValue(p.Title, out si))
                {
                    now.Remove(p.Title);
                    p.Misses = 0;
                    if (!r.LogsOnly) p.Row = si.Row;
                    // Without Claude's list, the logs can't tell that an approval is open: red stays until something new is
                    // written, which is when you answered.
                    else if (p.State == "needs" && si.LogUtc <= p.Since) si.State = "needs";
                    // The logs don't know whether you've read it: a pet that's new stays new.
                    if (r.LogsOnly && si.State == "idle" && (p.State == "done" || (p.State == "" && p.Before == "done"))) si.State = "done";
                    if (si.State == p.State) p.QuietSince = DateTime.MinValue;
                    else if (Calming(p, si.State)) { if (Settled(p)) SetPetState(p, si.State, alertOk); }
                    else { p.QuietSince = DateTime.MinValue; SetPetState(p, si.State, alertOk); }
                    if (p.Background != si.Background) { p.Background = si.Background; SetPetTip(p); }
                }
                else if (r.LogsOnly)
                {
                    // Only the logs to go by: no news about this session, so leave its pet as it is, or as it was.
                    if (p.State == "") SetPetState(p, p.Before == "done" ? "done" : "idle", false);
                }
                else
                {
                    ++p.Misses;
                    if (r.RowOf(p.Title) != null)
                    {
                        // The row has no status any more: it finished while you were looking at it, or you read it.
                        // Keep the pet, green, until the session runs again. (The row is there, so this isn't a
                        // half-finished read; act on it at once.)
                        p.Misses = 0;
                        if (p.Background != 0) { p.Background = 0; SetPetTip(p); }   // no news of running jobs either
                        if (p.State != "idle" && (!Calming(p, "idle") || Settled(p)))
                        {
                            if (p.State == "working") PetAlertDone(p, alertOk);
                            SetPetState(p, "idle", false);
                        }
                    }
                    else if (p.Misses >= 3)
                    {
                        // The session left the sidebar (archived, deleted or renamed).
                        p.Active = false;
                        p.Icon.Visible = false;
                        changed = true;
                    }
                }
            }
            // A renamed session shows its new name in the sidebar about one scan before its log says so. While a
            // pet's row has just gone, wait with new pets: this may be that one under its new name. (Three scans
            // at most: then the old pet is removed.)
            bool rowGone = false;
            if (!r.LogsOnly) foreach (SessionPet p in pets) if (p.Active && p.Desk && p.Misses > 0) rowGone = true;
            foreach (SessionInfo si in now.Values)
            {
                if (rowGone) break;
                // A pet you closed stays closed until its session changes state (e.g. starts working again).
                string closedAt;
                if (closedPets.TryGetValue(si.Title, out closedAt))
                {
                    if (closedAt == si.State || (Green(closedAt) && Green(si.State) && r.LogsOnly)) continue;
                    closedPets.Remove(si.Title); closedNames.Remove(si.Title);
                }
                // Removed with the other finished pets: back when it does something new.
                if (removedPets.Contains(si.Title)) { if (Green(si.State)) continue; removedPets.Remove(si.Title); }
                // Just renamed: Claude's sidebar can show the old name for a while; that's the same session, not a new one.
                DateTime renamedAt;
                if (renamedAway.TryGetValue(si.Title, out renamedAt) && (DateTime.UtcNow - renamedAt).TotalMinutes < 10) continue;
                // Same session back again: reuse the slot it had, so its pet sits in the same spot on the taskbar.
                SessionPet p = FreePet(si.Title, null);
                if (p == null) break;
                p.Active = true; p.Misses = 0;
                p.Title = si.Title; p.Row = si.Row; p.State = "";
                ShowIcon(p);   // first, so its pop-up comes from its own icon
                SetPetState(p, si.State, alertOk && si.State == "needs");
                changed = true;
            }
            // Like "unread": a finished session's pet blinks until you look at it, meaning Claude is the active
            // window and that session is the one on screen. (Clicking the pet also counts.)
            if (r.Foreground && r.OpenTitle != null)
                foreach (SessionPet p in pets)
                    if (p.Active && p.Desk && p.Unseen && p.Title == r.OpenTitle && (p.State == "done" || p.State == "idle")) MarkSeen(p);
            if (changed) SavePets();
        }

        // The pet list is kept in pets.txt (one session per line, encrypted) so the pets come back after a restart.
        static string PetsFile { get { return Path.Combine(Settings.Dir, "pets.txt"); } }

        // The overall pet only shows when asked for, or when there are no session pets (so the menu stays reachable).
        void UpdateMainVisible()
        {
            bool anyPet = false;
            foreach (SessionPet p in pets) if (p.Active && p.Icon.Visible) anyPet = true;
            bool show = settings.MainPet || !anyPet || DateTime.UtcNow < keepMainUntil;
            if (tray.Visible != show) tray.Visible = show;
        }

        // Balloons need a visible icon to come from.
        NotifyIcon BalloonIcon()
        {
            if (tray.Visible) return tray;
            foreach (SessionPet p in pets) if (p.Active && p.Icon.Visible) return p.Icon;
            return tray;
        }

        const int MaxPets = 100;   // no broken file or log can fill the taskbar with thousands

        const string GoneKey = "-" + GptKey;
        void SavePets()
        {
            UpdateMainVisible();
            try
            {
                Directory.CreateDirectory(Settings.Dir);
                StringBuilder sb = new StringBuilder();
                // ChatGPT's finished tasks whose pets you removed, so a restart doesn't bring them back.
                HashSet<string> shown = new HashSet<string>();
                foreach (SessionPet p in pets) if (p.Active && p.Gpt) shown.Add(p.Id);
                foreach (KeyValuePair<string, DateTime> d in gptDone)
                    if (!shown.Contains(d.Key) && d.Value > DateTime.UtcNow.AddDays(-2) && (settings.SaveNames || !GptChats.IsId(d.Key))) sb.AppendLine(GoneKey + d.Key + " " + d.Value.Ticks);
                if (settings.SaveNames) foreach (SessionPet p in pets) if (p.Active && !p.Term) sb.AppendLine(p.Desk ? p.Title : p.Key + " " + p.Title);
                SafeFile.Write(PetsFile, Settings.Seal(sb.ToString()));
            }
            catch { }
        }

        void LoadPets()
        {
            try
            {
                if (!File.Exists(PetsFile)) return;
                string saved = SafeFile.ReadSmall(PetsFile, 1 << 20) ?? "";
                // Saved before you signed in, so before a restart or a power cut: start afresh, with only the pets you keep.
                // What is still open or unread gets its pet from the apps themselves.
                bool earlier = File.GetLastWriteTimeUtc(PetsFile) < SignIn.Utc;
                foreach (string raw in Settings.Unseal(saved).Split('\n'))
                {
                    if (pets.Count >= MaxPets) break;
                    string t = Settings.CleanName(raw);
                    if (t.Length == 0) continue;
                    if (t.StartsWith(GoneKey, StringComparison.Ordinal))
                    {
                        // "-ChatGPT:<task> <when its reply ended>"
                        string[] gone = t.Substring(GoneKey.Length).Split(' ');
                        long ticks;
                        if (gone.Length == 2 && IsGptId(gone[0]) && long.TryParse(gone[1], out ticks) && ticks > 0 && ticks <= DateTime.UtcNow.Ticks)
                        { gptDone[gone[0]] = new DateTime(ticks, DateTimeKind.Utc); continue; }
                    }
                    string id = null;
                    foreach (string kind in new string[] { GptKey, ChatKey })
                    {
                        // "ChatGPT:<task> <name>", "ClaudeChat:<chat> <name>"
                        if (id != null || !t.StartsWith(kind, StringComparison.Ordinal)) continue;
                        int sp = (t + " ").IndexOf(' ');
                        id = t.Substring(kind.Length, sp - kind.Length);
                        t = t.Substring(Math.Min(t.Length, sp + 1));
                        if (kind == GptKey ? !IsGptId(id) : !ClaudeChats.IsId(id)) id = "";
                    }
                    if (id == "") continue;
                    bool dup = false;
                    foreach (SessionPet q in pets) if (q.Key == SessionPet.KeyOf(t, id)) dup = true;
                    if (dup || (earlier && !Settings.InList(settings.Kept, SessionPet.KeyOf(t, id)))) continue;
                    SessionPet p = NewPet();
                    p.Active = true; p.Id = id; p.Title = t; p.Row = t; p.State = "";
                    SetPetState(p, "off", false);   // hidden until Claude is seen running
                    p.Icon.Visible = false;
                    p.Before = "idle"; p.BeforeSince = DateTime.UtcNow; p.NoTime = true;
                }
                if (earlier || !Settings.IsSealed(saved)) SavePets();   // typed in by hand: plain text
            }
            catch { }
            UpdateMainVisible();
        }

        // Claude closed: the session pets step aside (remembered, not removed) and one black pet shows instead.
        void SetPetsOff()
        {
            foreach (SessionPet p in pets)
                if (p.Active && p.Desk && p.State != "off") { SetPetState(p, "off", false); p.Icon.Visible = false; }
            UpdateMainVisible();
        }

        // Only "idle": while Claude still lists a session as unread ("done"), its pet would come straight back.
        void RemoveOldDone()
        {
            bool any = false;
            foreach (SessionPet p in pets)
                if (p.Active && p.State == "idle" && !p.Unseen && p.Background == 0 && !Settings.InList(settings.Kept, p.Key) &&
                    (DateTime.UtcNow - p.Since).TotalHours >= settings.RemoveDoneHours) { p.Active = false; p.State = ""; p.Icon.Visible = false; any = true; }
            if (any) SavePets();
        }

        void ClearStandbyPets()
        {
            foreach (SessionPet p in pets)
                if (p.Active && Green(p.State) && !Settings.InList(settings.Kept, p.Key)) { if (p.Desk && p.State == "done") removedPets.Add(p.Title); p.Active = false; p.State = ""; p.Icon.Visible = false; }
            SavePets();
        }

        // Windows can remember the text an icon first appears with, so that's never a session's name.
        void ShowIcon(SessionPet p)
        {
            if (p.Icon.Visible) return;
            if (p.Icon.Icon == null || p.State == "") p.Icon.Icon = ArtOf(p).Still["ready"];
            p.Icon.Text = "TaskAlert";
            p.Icon.Visible = true;
        }

        SessionPet NewPet()
        {
            SessionPet p = new SessionPet();
            p.Icon = new NotifyIcon();
            p.Icon.ContextMenuStrip = tray.ContextMenuStrip;
            // Sorting swaps icons between pets, so each handler looks up the pet its icon belongs to right now.
            p.Icon.MouseDown += delegate (object o, MouseEventArgs e) { if (e.Button == MouseButtons.Right) menuPet = PetOf(o); };
            p.Icon.MouseClick += delegate (object o, MouseEventArgs e) { SessionPet q = PetOf(o); if (e.Button == MouseButtons.Left && q != null) OpenPet(q); };
            p.Icon.BalloonTipClicked += delegate (object o, EventArgs e) { OpenPopup(o as NotifyIcon); };
            pets.Add(p);
            return p;
        }

        // A pet for a session: the slot it had before if there is one, so it sits in the same spot on the taskbar.
        SessionPet FreePet(string title, string id)
        {
            string key = SessionPet.KeyOf(title, id);
            SessionPet p = null;
            foreach (SessionPet q in pets) if (!q.Active && q.Key == key) { p = q; break; }
            if (p == null) foreach (SessionPet q in pets) if (!q.Active) { p = q; break; }
            if (p == null) { if (pets.Count >= MaxPets) return null; p = NewPet(); }
            // Nothing of the one that had this slot before
            p.Id = id; p.Misses = p.Background = 0; p.Unseen = p.NoTime = false; p.Before = "";
            p.QuietSince = p.WorkStart = p.NeedsLeft = DateTime.MinValue;
            return p;
        }

        // The session each icon's last pop-up was about. Pets can trade icons (sorting), so the icon alone doesn't say.
        readonly Dictionary<NotifyIcon, string> popupFor = new Dictionary<NotifyIcon, string>();

        void Popup(NotifyIcon from, string title, string text, bool urgent, string session)
        {
            if (session == null) popupFor.Remove(from); else popupFor[from] = session;
            Balloon.Show(from, title, text, urgent);
        }

        void OpenPopup(NotifyIcon icon)
        {
            string session;
            if (icon == null || !popupFor.TryGetValue(icon, out session)) return;
            foreach (SessionPet p in pets) if (p.Active && p.Key == session) { OpenPet(p); return; }
        }

        SessionPet PetOf(object icon)
        {
            foreach (SessionPet q in pets) if (ReferenceEquals(q.Icon, icon)) return q;
            return null;
        }

        static bool Green(string st) { return st == "done" || st == "idle"; }
        static int ColorRank(string st) { return st == "needs" ? 0 : st == "working" ? 1 : 2; }
        // By the color it shows: a finished one whose jobs are still running is yellow.
        static int ColorRank(SessionPet p) { return p.State != "needs" && p.Background > 0 ? 1 : ColorRank(p.State); }

        // Where Windows shows this icon on screen (left edge), or int.MinValue if it can't say.
        static readonly FieldInfo niWindow = typeof(NotifyIcon).GetField("window", BindingFlags.NonPublic | BindingFlags.Instance);
        static readonly FieldInfo niId = typeof(NotifyIcon).GetField("id", BindingFlags.NonPublic | BindingFlags.Instance);
        static int IconId(NotifyIcon ni) { return Convert.ToInt32(niId.GetValue(ni)); }   // higher for newer ones
        static int IconLeft(NotifyIcon ni)
        {
            try
            {
                NativeWindow w = niWindow.GetValue(ni) as NativeWindow;
                if (w == null || w.Handle == IntPtr.Zero) return int.MinValue;
                Native.NOTIFYICONIDENTIFIER id = new Native.NOTIFYICONIDENTIFIER();
                id.cbSize = (uint)Marshal.SizeOf(typeof(Native.NOTIFYICONIDENTIFIER));
                id.hWnd = w.Handle;
                id.uID = (uint)(int)niId.GetValue(ni);
                Native.RECT r;
                if (Native.Shell_NotifyIconGetRect(ref id, out r) != 0 || r.Right <= r.Left) return int.MinValue;
                return r.Left;
            }
            catch { return int.MinValue; }
        }

        // Sort by color: red, then yellow, then green, left to right; Claude's first within a color. Windows remembers where each tray icon
        // sits and won't move it, so the icons stay put and the pets trade icons instead (same color keeps its order).
        void SortPetsByColor()
        {
            List<SessionPet> shown = new List<SessionPet>();
            foreach (SessionPet p in pets) if (p.Active && p.Icon.Visible && p.State != "" && p.State != "off") shown.Add(p);
            if (shown.Count < 2) return;
            Dictionary<NotifyIcon, int> left = new Dictionary<NotifyIcon, int>();
            foreach (SessionPet p in shown)
            {
                int x = IconLeft(p.Icon);
                left[p.Icon] = x == int.MinValue ? int.MaxValue : x;   // Windows can't say where it is (behind the ^ arrow, say): last
            }
            List<NotifyIcon> slots = new List<NotifyIcon>();
            foreach (SessionPet p in shown) slots.Add(p.Icon);
            Comparison<NotifyIcon> place = delegate (NotifyIcon a, NotifyIcon b) { int c = left[a].CompareTo(left[b]); return c != 0 ? c : IconId(a).CompareTo(IconId(b)); };
            slots.Sort(place);
            List<SessionPet> want = new List<SessionPet>(shown);
            want.Sort(delegate (SessionPet a, SessionPet b)
            {
                int c = ColorRank(a).CompareTo(ColorRank(b));
                if (c == 0) c = a.Gpt.CompareTo(b.Gpt);   // Claude first
                return c != 0 ? c : place(a.Icon, b.Icon);
            });
            bool same = true;
            for (int i = 0; i < want.Count; i++) if (!ReferenceEquals(want[i].Icon, slots[i])) same = false;
            if (same) return;
            for (int i = 0; i < want.Count; i++)
            {
                SessionPet p = want[i];
                p.Icon = slots[i];
                p.Icon.Icon = IconFor(p);
                SetPetTip(p);
            }
        }

        void SetPetState(SessionPet p, string st, bool alertOk)
        {
            string prev = p.State;
            p.State = st;
            if (st != prev) { Log.Write("pet: " + Log.Name(p.Title) + " " + (prev.Length > 0 ? prev : "new") + " -> " + st); }
            if (st == "off")
            {
                if (prev != "" && prev != "off") { p.Before = prev; p.BeforeSince = p.Since; }
                p.Background = 0;
            }
            else
            {
                // The time counts from when the color changed. An app that was closed for a while changes nothing.
                bool first = prev == "", same = ColorRank(st) == ColorRank(first ? p.Before : prev) && (!first || p.Before != "");
                if (!same) { p.Since = DateTime.UtcNow; p.NoTime = first && Green(st); }
                else if (first) p.Since = p.BeforeSince;
                p.Before = "";
            }
            if (st == "working" && prev != "working") p.WorkStart = DateTime.UtcNow;
            if (prev == "needs" && st != "needs") p.NeedsLeft = DateTime.UtcNow;
            // Back to red within seconds (a report from an agent came in between, say): the same question, so no second alert.
            if (st == "needs" && prev != "needs" && alertOk && (DateTime.UtcNow - p.NeedsLeft).TotalSeconds > 10)
                PetAlert(p, Shown(p) + " needs you", (p.Gpt ? "ChatGPT asked you something." : "Claude is waiting for your answer or approval.") + " Click to open it.", true);
            if ((st == "done" || st == "idle") && prev == "working") PetAlertDone(p, alertOk);   // the logs say "idle" when a reply ends
            // Finished (even while you were looking at it in Claude, which never marks it unread): new until you
            // click its pet, open it in Claude, or it starts again. Claude's own "unread" counts too.
            if ((st == "done" || st == "idle") && (prev == "working" || prev == "needs")) p.Unseen = true;
            else if (st == "done" && prev == "") p.Unseen = true;
            else if (st == "working" || st == "needs" || (st == "idle" && prev == "done")) p.Unseen = false;
            p.Icon.Icon = IconFor(p);
            SetPetTip(p);
        }

        string StateLabel(SessionPet p)
        {
            string st = p.State;
            if (st == "off") return p.App + " is closed";
            if (p.Lost) return p.App + (st == "needs" ? " needed you" : " working") + " when last seen" + (Settings.InList(settings.Muted, p.Key) ? ", muted" : "");
            TimeSpan t = DateTime.UtcNow - p.Since;
            string span = t.TotalMinutes < 1 ? "" : t.TotalHours < 1 ? (int)t.TotalMinutes + " min" : (int)t.TotalHours + " h " + t.Minutes + " min";
            string label;
            if (st == "needs") label = p.App + (p.Gpt ? " asked a question" : " needs you") + (span.Length > 0 ? ", " + span : "");
            else if (st == "working" || p.Background > 0) label = p.App + " working" + (span.Length > 0 ? " " + span : "");
            else label = p.App + (p.NoTime ? " done" : span.Length > 0 ? " done " + span + " ago" : " just finished") + (p.Unseen ? ", new" : "");
            if (p.Background > 0) label += p.Background == 1 ? ", 1 job running" : ", " + p.Background + " jobs running";
            if (Settings.InList(settings.Muted, p.Key)) label += ", muted";
            return label;
        }

        void SetPetTip(SessionPet p)
        {
            string label = StateLabel(p);
            string tip = Shown(p) + ": " + label;
            if (tip.Length > 63) tip = Shown(p).Substring(0, Math.Max(0, 60 - label.Length - 2)) + "...: " + label;
            p.Icon.Text = TrayText(tip);
        }

        void MarkSeen(SessionPet p)
        {
            if (!p.Unseen) return;
            p.Unseen = false;
            SetPetTip(p);
        }

        void PetAlertDone(SessionPet p, bool alertOk)
        {
            if (!alertOk || p.WorkStart == DateTime.MinValue) return;
            double secs = (DateTime.UtcNow - p.WorkStart).TotalSeconds;
            p.WorkStart = DateTime.MinValue;
            if (secs < settings.MinSecondsForDonePopup) return;
            PetAlert(p, Shown(p) + " is done",
                p.App + " finished" + (secs >= 60 ? " after " + (int)(secs / 60) + "m " + (int)(secs % 60) + "s" : "") + ". Click to open it.", false);
        }

        void PetAlert(SessionPet p, string title, string text, bool urgent)
        {
            if (title.Length > 63) title = title.Substring(0, 60) + "...";
            if (Settings.InList(settings.Muted, p.Key)) { Log.Write("alert: " + Log.Name(p.Title) + " is muted"); return; }
            Sound(ProjectName(Shown(p)) + (settings.ShowClaude && settings.ShowChatGpt ? " in " + p.App : "") + (urgent ? " needs you" : " is done"), urgent);
            if (settings.PopupNow() && !Paused)
            {
                // Windows shows a balloon from the icon that raised it; a hidden pet can't, so use the main one.
                NotifyIcon from = p.Icon.Visible ? p.Icon : BalloonIcon();
                Popup(from, title, text, urgent, p.Key);
            }
        }

        // "Pause Alerts for 1 Hour" in the menu. Not saved: a restart ends it.
        DateTime pausedUntil = DateTime.MinValue;
        bool Paused { get { return DateTime.UtcNow < pausedUntil; } }

        // The chime, then the voice, whichever are on.
        void Sound(string say, bool urgent)
        {
            if (Paused) return;
            bool chime = settings.ChimeNow() && settings.ChimeVolume > 0;
            if (chime) { Chimes.SetVolume(settings.ChimeVolume); if (urgent) Chimes.PlayNeeds(); else Chimes.PlayDone(); }
            if (settings.SpeakNow()) Speech.Say(say, settings.Voice, settings.VoiceVolume, chime ? 700 : 0, false);
        }

        // "[Complete] Name (GBA) - V1.0 Release" -> "Name", for the voice and the deck keys.
        public static string ProjectName(string title)
        {
            string name = ShortTitle(title);
            int dash = name.IndexOf(" - ");
            if (dash > 2) name = name.Substring(0, dash);
            int par = name.LastIndexOf(" (");
            if (par > 2 && name.EndsWith(")")) name = name.Substring(0, par);
            return name;
        }

        // Session titles start with a label like "[In Progress] ": drop it to keep tooltips short.
        static string ShortTitle(string t)
        {
            if (t.StartsWith("["))
            {
                int i = t.IndexOf("] ");
                if (i > 0 && i < 20) return t.Substring(i + 2);
            }
            return t;
        }

        void OpenPet(SessionPet p)
        {
            Log.Write("click: " + Log.Name(p.Title) + " (" + p.State + ")");
            if (p.Gpt) { OpenGpt(p); return; }
            if (p.Term) { OpenTerminal(p); return; }
            if (p.CChat) { OpenClaudeChat(p); return; }
            IntPtr h = Scanner.FindClaude(settings.ProcessNames).Hwnd;
            if (h == IntPtr.Zero) h = claudeHwnd;
            if (h == IntPtr.Zero || !Native.IsWindowVisible(h)) { Log.Write("open: no Claude window found"); NoWindow(); return; }
            MarkSeen(p);
            if (Native.IsIconic(h)) Native.ShowWindow(h, 9);   // SW_RESTORE
            Native.SetForegroundWindow(h);
            string row = p.Row, title = p.Title;
            ThreadPool.QueueUserWorkItem(delegate { Scanner.OpenSession(h, row, title); });
        }

        // Claude has no window to bring forward.
        void NoWindow()
        {
            if (state == "off") Popup(BalloonIcon(), "Claude is closed", "Start Claude, then click the pet again.", false, null);
            else Popup(BalloonIcon(), "Claude's window is closed", "Claude is still running. Open its window from Claude's own icon by the clock, then click the pet again.", false, null);
        }

        void ShowOverall()
        {
            int busy = 0, waiting = 0, done = 0;
            foreach (SessionPet p in pets)
                if (p.Active && p.State != "off") { if (p.State == "needs") waiting++; else if (p.State == "working" || p.Background > 0) busy++; else if (p.State == "done" || p.State == "idle") done++; }
            string tip = "TaskAlert: " + (Overall == "off" ? ClosedText() : busy + waiting + done == 0 ? "nothing running" : busy + " working, " + waiting + " waiting for you, " + done + " done");
            if (tray.Text != tip) tray.Text = tip;   // Windows allows 63 characters
            UpdateMainVisible();
        }
        string ClosedText()
        {
            return settings.ShowClaude && settings.ShowChatGpt ? "Claude and ChatGPT are closed" : settings.ShowClaude ? "Claude is closed" : settings.ShowChatGpt ? "ChatGPT is closed" : "both apps are turned off in Settings";
        }

        void Alert(string title, string text, bool urgent)
        {
            Sound(title, urgent);
            if (settings.PopupNow() && !Paused) Popup(BalloonIcon(), title, text, urgent, null);
        }

        bool StartsWithWindows
        {
            get
            {
                try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) { return k != null && k.GetValue(RunName) != null; } }
                catch { return false; }
            }
            set
            {
                // On a background thread: security software can hold this write for a while, and the pets
                // and menu must keep working meanwhile.
                bool on = value;
                string exe = Application.ExecutablePath;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                        {
                            if (on) k.SetValue(RunName, "\"" + exe + "\"");
                            else k.DeleteValue(RunName, false);
                        }
                        Log.Write("startup: " + (on ? "on" : "off"));
                    }
                    catch (Exception ex) { Log.Write("startup: couldn't change it: " + Log.Why(ex)); }
                });
            }
        }

        static Bitmap Tick(int size)
        {
            Bitmap b = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(b))
            using (Pen pen = new Pen(SystemColors.MenuText, size / 7f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.DrawLines(pen, new PointF[] { new PointF(size * 0.06f, size * 0.52f), new PointF(size * 0.37f, size * 0.83f), new PointF(size * 0.94f, size * 0.17f) });
            }
            return b;
        }

        ToolStripMenuItem Check(string text, bool on, EventHandler click)
        {
            ToolStripMenuItem i = new ToolStripMenuItem(text);
            i.Checked = on;
            if (on) i.Image = Tick(tray.ContextMenuStrip.ImageScalingSize.Width);   // Windows' own stays tiny at 125% and up
            i.Click += click;
            return i;
        }

        void BuildMenu()
        {
            ContextMenuStrip m = tray.ContextMenuStrip;
            foreach (ToolStripItem it in m.Items) if (it.Image != null) { Image im = it.Image; it.Image = null; im.Dispose(); }
            m.Items.Clear();
            ToolStripMenuItem title = new ToolStripMenuItem("TaskAlert " + Program.Version + " (unofficial)");
            title.Font = new Font(title.Font, FontStyle.Bold);
            title.Enabled = false;
            m.Items.Add(title);
            int busy = 0, waiting = 0, done = 0, removable = 0;
            foreach (SessionPet p in pets)
            {
                if (!p.Active) continue;
                if (p.State == "working") busy++;
                else if (p.State == "needs") waiting++;
                else if (p.State == "done" || p.State == "idle") { done++; if (!Settings.InList(settings.Kept, p.Key)) removable++; }
            }
            string label = Overall == "off" ? ClosedText() : busy + waiting + done == 0 ? "Nothing running" : busy + " working, " + waiting + " waiting for you, " + done + " done";
            ToolStripMenuItem head = new ToolStripMenuItem(char.ToUpper(label[0]) + label.Substring(1));
            head.Image = MainStill().ToBitmap();
            head.Enabled = false;
            m.Items.Add(head);
            double unseen = (DateTime.UtcNow - lastRowsSeen).TotalSeconds;
            if (ClaudeUpdateTrouble())
            {
                ToolStripMenuItem upd = new ToolStripMenuItem("TaskAlert can't read Claude's session list since Claude's update");
                upd.Enabled = false;
                m.Items.Add(upd);
                ToolStripMenuItem scanNow = new ToolStripMenuItem(diagnosing ? "Scanning (Keep Claude Replying)..." : "Run the Troubleshooting Scan (15 Seconds)...");
                scanNow.Enabled = !diagnosing;
                scanNow.Click += delegate { RunDiagnostic(); };
                m.Items.Add(scanNow);
            }
            else if (settings.ShowClaude && state != "off" && unseen > 60)
            {
                // Honest about stale colors, e.g. while Claude shows its Chat tab or is minimized.
                ToolStripMenuItem stale = new ToolStripMenuItem("Claude's session list is hidden; colors last checked " +
                    (unseen < 3600 ? (int)(unseen / 60) + " min ago" : "over an hour ago"));
                stale.Enabled = false;
                m.Items.Add(stale);
            }
            string lastError = this.lastError.Length > 0 ? this.lastError : gptError.Length > 0 ? "ChatGPT: " + gptError : "";
            if (lastError.Length > 0)
            {
                ToolStripMenuItem err = new ToolStripMenuItem("Last scan error: " + (lastError.Length > 60 ? lastError.Substring(0, 60) + "..." : lastError));
                err.Enabled = false;
                m.Items.Add(err);
            }
            if (settings.InQuietHours())
            {
                ToolStripMenuItem quiet = new ToolStripMenuItem((settings.QuietPopups ? "Quiet hours: no alerts until " : "Quiet hours: no sounds until ") + DateTime.Today.AddMinutes(Math.Max(0, Settings.ParseTime(settings.QuietTo))).ToString("t"));
                quiet.Enabled = false;
                m.Items.Add(quiet);
            }
            // Exit sits at the top, far from the cursor (the tray menu opens upward from it). Uninstall is in Settings.
            SessionPet target = menuPet;
            menuPet = null;
            ToolStripMenuItem exit = new ToolStripMenuItem("Exit TaskAlert...");
            exit.Click += delegate
            {
                // Asked first: an accidental click would leave every pet frozen without saying so.
                if (MessageBox.Show("Exit TaskAlert?\n\nYour pets will disappear until you start TaskAlert again from the Start menu.",
                    "TaskAlert", MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) Quit();
            };
            m.Items.Add(exit);

            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem set = new ToolStripMenuItem("Settings...");
            set.Click += delegate { ShowSettings(); };
            m.Items.Add(set);
            m.Items.Add(Check(Paused ? "Alerts Paused Until " + pausedUntil.ToLocalTime().ToString("t") : "Pause Alerts for 1 Hour", Paused, delegate
            {
                pausedUntil = Paused ? DateTime.MinValue : DateTime.UtcNow.AddHours(1);
                Log.Write("alerts: " + (Paused ? "paused for 1 hour" : "on again"));
            }));
            m.Items.Add(Check("Private Mode (Hide Names)", settings.PrivateMode, delegate { SetPrivate(!settings.PrivateMode); }));
            ToolStripMenuItem clear = new ToolStripMenuItem("Remove Finished Pets");
            clear.Enabled = removable > 0;
            clear.Click += delegate { ClearStandbyPets(); };
            m.Items.Add(clear);

            // Every session, in its color: click one to open it. Closed pets can be shown again from here.
            m.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem sessHead = new ToolStripMenuItem("Sessions and Tasks");
            sessHead.Enabled = false;
            m.Items.Add(sessHead);
            List<SessionPet> list = new List<SessionPet>();
            foreach (SessionPet p in pets) if (p.Active && p.State != "" && p.State != "off") list.Add(p);
            Dictionary<SessionPet, int> left = new Dictionary<SessionPet, int>();
            foreach (SessionPet p in list) left[p] = IconLeft(p.Icon);
            list.Sort(delegate (SessionPet a, SessionPet b)
            {
                int c = settings.SortPets ? ColorRank(a).CompareTo(ColorRank(b)) : 0;
                if (c == 0) c = a.Gpt.CompareTo(b.Gpt);
                return c != 0 ? c : left[a].CompareTo(left[b]);
            });
            foreach (SessionPet p in list)
            {
                SessionPet q = p;
                ToolStripMenuItem it = new ToolStripMenuItem(MenuText(Clip(Shown(p), 45)));
                it.ShortcutKeyDisplayString = StateLabel(p);   // in a column of its own, on the right
                it.Image = StillFor(p).ToBitmap();
                it.Click += delegate { OpenPet(q); };
                m.Items.Add(it);
            }
            foreach (string closed in new List<string>(closedPets.Keys))
            {
                string c = closed;
                ToolStripMenuItem it = new ToolStripMenuItem(MenuText(Clip(ShownClosed(c), 45)));
                it.ShortcutKeyDisplayString = "closed; click to show";
                it.Image = (c.StartsWith(GptKey, StringComparison.Ordinal) ? gptArt : claudeArt).Still["off"].ToBitmap();
                it.Click += delegate { ShowAgain(c); };
                m.Items.Add(it);
            }
            if (list.Count == 0 && closedPets.Count == 0)
            {
                ToolStripMenuItem none = new ToolStripMenuItem("Nothing running or waiting");
                none.Enabled = false;
                m.Items.Add(none);
            }

            m.Items.Add(new ToolStripSeparator());
            // Opened from a session's pet: options for just that session. Down here by the cursor, far from Exit.
            if (target != null && target.Active)
            {
                string name = MenuText(Clip(Shown(target), 40));
                ToolStripMenuItem closeOne = new ToolStripMenuItem("Close This Pet (" + name + ")");
                closeOne.Click += delegate
                {
                    closedPets[target.Key] = target.State; closedNames[target.Key] = target.Title;   // back when the session's state changes
                    Log.Write("pet: " + Log.Name(target.Title) + " closed");
                    target.Active = false; target.State = ""; target.Unseen = false; target.Icon.Visible = false;
                    SavePets();
                };
                m.Items.Add(closeOne);
                bool muted = Settings.InList(settings.Muted, target.Key);
                m.Items.Add(Check(GptChats.IsId(target.Id) || target.CChat ? "Mute This Chat" : target.Gpt ? "Mute This Task" : "Mute This Session", muted, delegate
                {
                    settings.Muted = Settings.WithItem(settings.Muted, target.Key, !muted); SaveSettings();
                    Log.Write("pet: " + Log.Name(target.Title) + " " + (muted ? "unmuted" : "muted"));
                    SetPetTip(target);
                }));
                bool kept = Settings.InList(settings.Kept, target.Key);
                m.Items.Add(Check("Keep This Pet When Removing Finished Ones", kept, delegate
                {
                    settings.Kept = Settings.WithItem(settings.Kept, target.Key, !kept); SaveSettings();
                }));
            }
            if (settings.ShowClaude)
            {
                ToolStripMenuItem openClaude = new ToolStripMenuItem("Open Claude");
                openClaude.Click += delegate
                {
                    IntPtr h = Scanner.FindClaude(settings.ProcessNames).Hwnd;
                    if (h == IntPtr.Zero) { NoWindow(); return; }
                    if (Native.IsIconic(h)) Native.ShowWindow(h, 9);
                    Native.SetForegroundWindow(h);
                };
                m.Items.Add(openClaude);
            }
            if (settings.ShowChatGpt)
            {
                ToolStripMenuItem openGpt = new ToolStripMenuItem("Open ChatGPT");
                openGpt.Click += delegate { if (!ChatGptApp.Show()) NoGptWindow(); };
                m.Items.Add(openGpt);
            }
            // The last one, right by the cursor: whichever has waited longest.
            SessionPet next = LongestWaiting();
            ToolStripMenuItem answer = new ToolStripMenuItem(next == null ? "Nothing Needs You" : "Open the Next One That Needs You");
            answer.Font = new Font(answer.Font, FontStyle.Bold);
            answer.Enabled = next != null;
            answer.Click += delegate { SessionPet q = LongestWaiting(); if (q != null) OpenPet(q); };
            m.Items.Add(answer);
        }

        // In a menu a single "&" would underline the next letter instead of showing.
        static string MenuText(string s) { return s.Replace("&", "&&"); }
        static string Clip(string s, int n) { return s.Length > n ? s.Substring(0, n - 3) + "..." : s; }

        // ---- Claude updates ------------------------------------------------------------------------
        // TaskAlert reads Claude's window, which can change when Claude updates. When the version changes and
        // the session list can't be read since, say so (once), and offer the troubleshooting scan.
        int versionTick = 0;
        DateTime claudeUpdatedAt = DateTime.MinValue;
        bool updateWarned = false;

        static string ClaudeVersionNow(string[] names)
        {
            // Only the program that owns Claude's window: Claude Code's own claude.exe has a version of its own.
            int pid = Scanner.FindClaude(names).Pid;
            if (pid == 0) return null;
            try
            {
                IntPtr h = Native.OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
                if (h == IntPtr.Zero) return null;
                StringBuilder sb = new StringBuilder(1024); int size = sb.Capacity;
                bool ok = Native.QueryFullProcessImageName(h, 0, sb, ref size);
                Native.CloseHandle(h);
                if (!ok) return null;
                string path = sb.ToString();
                // Store apps live in a folder named after their version (Claude_1.2.3.0_x64__...).
                System.Text.RegularExpressions.Match m = System.Text.RegularExpressions.Regex.Match(path, @"_(\d+(?:\.\d+){1,3})_");
                if (m.Success) return m.Groups[1].Value;
                string v = FileVersionInfo.GetVersionInfo(path).FileVersion;
                if (!string.IsNullOrEmpty(v)) return v;
            }
            catch { }
            return null;
        }

        void CheckClaudeVersion()
        {
            string v = ClaudeVersionNow(settings.ProcessNames);
            if (v == null) return;
            if (settings.ClaudeVersion != v)
            {
                if (settings.ClaudeVersion.Length > 0)
                {
                    Log.Write("claude: updated from " + settings.ClaudeVersion + " to " + v);
                    claudeUpdatedAt = DateTime.UtcNow; updateWarned = false;
                }
                else Log.Write("claude: version " + v);
                settings.ClaudeVersion = v; SaveSettings();
            }
            if (!updateWarned && ClaudeUpdateTrouble())
            {
                updateWarned = true;
                Log.Write("claude: session list not readable since the update");
                Popup(BalloonIcon(), "Claude was updated",
                    "TaskAlert can't read Claude's session list since the update, so Claude's pets may be wrong. To find out why, right-click a pet and choose Run the Troubleshooting Scan.", false, null);
            }
        }

        // Updated, and the session list hasn't been read once since, though Claude's window is open (not minimized).
        bool ClaudeUpdateTrouble()
        {
            if (claudeUpdatedAt == DateTime.MinValue || state == "off" || lastRowsSeen >= claudeUpdatedAt) return false;
            if ((DateTime.UtcNow - claudeUpdatedAt).TotalMinutes < 3) return false;
            IntPtr h = Scanner.FindClaude(settings.ProcessNames).Hwnd;
            return h != IntPtr.Zero && !Native.IsIconic(h);
        }

        // ---- Settings window -----------------------------------------------------------------------
        SettingsWindow settingsWindow;

        void ShowSettings()
        {
            CloseWelcome();   // it has some of the same switches
            if (settingsWindow == null || settingsWindow.IsDisposed)
            {
                settingsWindow = new SettingsWindow(this);
                settingsWindow.Show();
            }
            if (settingsWindow.WindowState == FormWindowState.Minimized) settingsWindow.WindowState = FormWindowState.Normal;
            settingsWindow.Activate();
        }

        bool quitting = false;
        void Quit()
        {
            if (quitting) return;
            quitting = true;
            timer.Stop();
            if (shortcut != null) shortcut.Set("");
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SystemEvents.SessionEnding -= OnSessionEnding;
            if (anim != null) anim.Stop();
            if (deckOn) WriteDeck(true);
            HoldDeck(false);
            foreach (SessionPet p in pets) { p.Icon.Visible = false; p.Icon.Dispose(); }
            tray.Visible = false; tray.Dispose(); ExitThread();
        }

        // Waits for "TaskAlert.exe /quit" from another process (used when updating the exe).
        void ListenForQuit()
        {
            EventWaitHandle q = new EventWaitHandle(false, EventResetMode.AutoReset, Program.QuitEventName);
            q.Reset();   // a /quit sent while nothing was running must not close this new copy
            Thread t = new Thread(delegate ()
            {
                q.WaitOne();
                try { invoker.BeginInvoke((MethodInvoker)delegate { Quit(); }); } catch { }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Another copy was started while this one runs (e.g. from the Start menu): say where the pets are.
        void ListenForHello()
        {
            EventWaitHandle h = new EventWaitHandle(false, EventResetMode.AutoReset, Program.HelloEventName);
            h.Reset();
            Thread t = new Thread(delegate ()
            {
                while (true)
                {
                    h.WaitOne();
                    try
                    {
                        invoker.BeginInvoke((MethodInvoker)delegate
                        {
                            ShowWelcome("TaskAlert is already running",
                                "Your pets are by the clock. Hover over a pet to see what it's doing, click it to open its session or task, or right-click it for options.");
                        });
                    }
                    catch { }
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        // Shows a pop-up from the main pet and keeps that pet visible long enough for the pop-up to be read
        // (Windows removes a pop-up when its icon is hidden).
        DateTime keepMainUntil = DateTime.MinValue;
        void ShowWelcome(string title, string text)
        {
            keepMainUntil = DateTime.UtcNow.AddSeconds(12);
            tray.Visible = true;
            Popup(tray, title, text, false, null);
        }

        void SaveSettings() { settings.Save(); settingsStamp = SettingsStamp(); if (IconKey() != iconKey) BuildIcons(); ApplyShortcut(); }
        // Everything saved that names a session: the log, the pet list, the deck's file, the muted and kept lists.
        void ClearSavedData()
        {
            foreach (SessionPet p in pets) { p.Active = false; p.State = ""; p.Id = null; p.Title = ""; p.Row = ""; p.Unseen = false; p.Icon.Visible = false; }
            closedPets.Clear(); closedNames.Clear(); renamedAway.Clear(); gptDone.Clear(); deckFrames.Clear();
            settings.Muted = new string[0]; settings.Kept = new string[0];
            SaveSettings();
            Log.Clear();
            deckLast = "";
            foreach (string f in new string[] { PetsFile, DeckFile, DeckOpenFile, ScanFile, Path.Combine(Settings.Dir, "settings.bad.ini"),
                PetsFile + ".new", DeckFile + ".new", Settings.FilePath + ".new" })
                try { File.Delete(f); } catch { }
            UpdateMainVisible();
        }

        // ---- Private mode ----------------------------------------------------------------------
        // Anything on screen, spoken or on the deck says "Session 1" instead of the session's name.
        static bool privateNow = false;
        // While the PC is locked, pop-ups, the voice and the deck's keys leave names out too: anyone could be walking by.
        static volatile bool locked = false;
        static volatile bool sharing = false;   // a browser is sharing the screen or a window
        static bool Hiding { get { return privateNow || locked || sharing; } }
        bool tipsLocked = false;
        static string Shown(SessionPet p) { return p.Gpt && Hiding ? "Task " + Log.Number(p.Key) : Shown(p.Title); }
        static string Shown(string title) { return Hiding ? "Session " + Log.Number(title) : ShortTitle(title); }

        // Called at start and whenever the settings change.
        void ApplyPrivacy()
        {
            Log.HideNames = settings.HideNames || settings.PrivateMode || !settings.SaveNames;
            if (settings.CheckLogTime(DateTime.Now)) settings.Save();
            Log.Enabled = settings.KeepLog;
            if (!settings.KeepLog && !settings.Unread) Log.DeleteFiles();
            if (privateNow == settings.PrivateMode) return;
            privateNow = settings.PrivateMode;
            deckFrames.Clear();
            foreach (SessionPet p in pets) if (p.Active) SetPetTip(p);
        }

        void SetPrivate(bool on)
        {
            settings.PrivateMode = on;
            if (on && !settings.HideNames) Log.Clear();   // the names already in it go too
            SaveSettings();
            ApplyPrivacy();
            if (settingsWindow != null && !settingsWindow.IsDisposed) settingsWindow.ShowPrivate(on);
        }

        // What the deck's plugin sends back when a key is pressed. It never needs the session's name, so it doesn't get it.
        static readonly byte[] deckSalt = Guid.NewGuid().ToByteArray();
        static string DeckId(string title)
        {
            using (HMACSHA256 h = new HMACSHA256(deckSalt))
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(title)), 0, 12).Replace("-", "").ToLowerInvariant();
        }

        void SaveIfMissing() { if (!File.Exists(Settings.FilePath)) SaveSettings(); }

        static string ScanFile { get { return Path.Combine(Settings.Dir, "scan.txt"); } }
        void RunDiagnostic()
        {
            if (MessageBox.Show("This checks Claude's window for 15 seconds, then lists its buttons and the statuses it shows. Session names and chat text are left out. The report opens in Notepad and is deleted the next time TaskAlert starts. Nothing is sent anywhere.\n\nRun the scan?",
                "TaskAlert", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
            diagnosing = true;
            Popup(BalloonIcon(), "TaskAlert scan started",
                "Send Claude a message now, so there's something to see. The scan takes 15 seconds.", false, null);
            Settings s = settings;
            ThreadPool.QueueUserWorkItem(delegate
            {
                string report;
                try { report = Scanner.DiagnosticScan(s, 15); }
                catch (Exception ex) { report = "Scan failed: " + ex.GetType().Name; }
                string path = ScanFile;
                try { Directory.CreateDirectory(Settings.Dir); SafeFile.Write(path, report); } catch { }
                invoker.BeginInvoke((MethodInvoker)delegate
                {
                    diagnosing = false;
                    try { Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + path + "\""); } catch { }
                });
            });
        }
    }
}
