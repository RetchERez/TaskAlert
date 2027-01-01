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
    partial class AlertContext
    {
        // What the settings and the welcome window are built from: rows of controls, top to bottom, in one column.
        class OptionsWindow : Form
        {
            protected readonly AlertContext app;
            protected FlowLayoutPanel col;   // the column being filled

            protected OptionsWindow(AlertContext app, string title)
            {
                this.app = app;
                Text = title;
                Font = SystemFonts.MessageBoxFont;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                MaximizeBox = false; MinimizeBox = true;
                StartPosition = FormStartPosition.CenterScreen;
                try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            }

            protected void Column(Control parent)
            {
                col = new FlowLayoutPanel();
                col.FlowDirection = FlowDirection.TopDown; col.WrapContents = false;
                col.AutoSize = true; col.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                col.BackColor = Color.Transparent;
                col.Location = new Point(Px(12), Px(12));
                parent.Controls.Add(col);
            }

            // Which pets there are.
            protected void ShowBoxes()
            {
                Box("Claude Sessions and Chats", app.settings.ShowClaude, delegate (bool on) { app.settings.ShowClaude = on; app.AppsChanged(); }, true);
                Box("Claude Code in a Terminal", app.settings.ShowTerminal, delegate (bool on) { app.settings.ShowTerminal = on; app.AppsChanged(); }, true);
                Box("ChatGPT Tasks and Chats", app.settings.ShowChatGpt, delegate (bool on) { app.settings.ShowChatGpt = on; app.AppsChanged(); }, true);
                Note("In its desktop app: the chat you have open, and those its sidebar shows.", 22);
            }

            // Which figure each app has.
            protected FlowLayoutPanel[] FigureBoxes()
            {
                FlowLayoutPanel a = Choice("Claude's Pet:", Pick(Figure.Labels, Array.IndexOf(Figure.Names, app.settings.ClaudePet),
                    delegate (int i) { app.settings.ClaudePet = Figure.Names[i]; app.SaveSettings(); }));
                FlowLayoutPanel b = Choice("ChatGPT's Pet:", Pick(Figure.Labels, Array.IndexOf(Figure.Names, app.settings.ChatGptPet),
                    delegate (int i) { app.settings.ChatGptPet = Figure.Names[i]; app.SaveSettings(); }));
                LineUp(a, b);
                return new FlowLayoutPanel[] { a, b };
            }
            protected static void LineUp(params FlowLayoutPanel[] rows)
            {
                int wide = 0;
                foreach (FlowLayoutPanel r in rows) wide = Math.Max(wide, r.Controls[0].PreferredSize.Width);
                foreach (FlowLayoutPanel r in rows) r.Controls[0].MinimumSize = new Size(wide, 0);
            }

            // How they move.
            protected FlowLayoutPanel[] MotionBoxes()
            {
                string[] motions = { "dance", "pulse", "still" }, alarms = { "wave", "pulse", "still" };
                FlowLayoutPanel a = Choice("While Working:", Pick(new string[] { "Move Gently", "Pulse", "Stay Still" }, Array.IndexOf(motions, app.settings.WorkingMotion),
                    delegate (int i) { app.settings.WorkingMotion = motions[i]; app.SaveSettings(); }));
                FlowLayoutPanel b = Choice("When It Needs You:", Pick(new string[] { "Get Your Attention", "Pulse", "Stay Still" }, Array.IndexOf(alarms, app.settings.NeedsMotion),
                    delegate (int i) { app.settings.NeedsMotion = alarms[i]; app.SaveSettings(); }));
                LineUp(a, b);
                return new FlowLayoutPanel[] { a, b };
            }

            // These only matter while the box is ticked.
            protected static void Follow(CheckBox box, params Control[] what)
            {
                foreach (Control c in what) c.Enabled = box.Checked;
                box.CheckedChanged += delegate { foreach (Control c in what) c.Enabled = box.Checked; };
            }

            protected FlowLayoutPanel Choice(string text, ComboBox box)
            {
                FlowLayoutPanel r = Row();
                Label l = new Label(); l.Text = text; l.AutoSize = true; l.Margin = new Padding(0, Px(4), Px(6), 0);
                box.AccessibleName = text.TrimEnd(':');
                r.Controls.Add(l); r.Controls.Add(box);
                return r;
            }

            protected ComboBox Pick(string[] items, int selected, NumberSetter changed)
            {
                ComboBox b = new ComboBox(); b.Font = Font; b.DropDownStyle = ComboBoxStyle.DropDownList;
                int wide = 0;
                foreach (string i in items) { b.Items.Add(i); wide = Math.Max(wide, TextRenderer.MeasureText(i, Font).Width); }
                b.SelectedIndex = selected;
                b.Width = wide + Px(30);
                b.Margin = new Padding(Px(1), Px(1), 0, Px(4));
                IntPtr made = b.Handle;   // now it knows its real height, so its row gets enough room
                b.SelectedIndexChanged += delegate { changed(b.SelectedIndex); };
                return b;
            }

            protected static int Px(int n) { using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) return (int)Math.Round(n * g.DpiX / 96f); }

            protected void Header(string text)
            {
                Label l = new Label(); l.Text = text; l.AutoSize = true;
                l.Font = new Font(Font, FontStyle.Bold);
                l.Margin = new Padding(0, col.Controls.Count == 0 ? 0 : Px(14), 0, Px(4));
                col.Controls.Add(l);
            }

            // A gray line or two of explanation.
            protected void Note(string text, int indent)
            {
                Label l = new Label(); l.Text = text; l.AutoSize = true; l.MaximumSize = new Size(Px(400), 0);
                l.ForeColor = SystemColors.GrayText; l.Margin = new Padding(Px(indent), 0, 0, Px(6));
                col.Controls.Add(l);
            }

            protected void HearChime(bool urgent)
            {
                Chimes.SetVolume(app.settings.ChimeVolume);
                if (urgent) Chimes.PlayNeeds(); else Chimes.PlayDone();
            }


            protected delegate void NumberSetter(int v);

            protected delegate void Setter(bool on);

            protected CheckBox Box(string text, bool on, Setter set, bool save)
            {
                CheckBox c = new CheckBox(); c.Text = text; c.AutoSize = true; c.Checked = on;
                c.Margin = new Padding(Px(4), 0, 0, Px(2));
                c.CheckedChanged += delegate { set(c.Checked); if (save) app.SaveSettings(); };
                col.Controls.Add(c);
                return c;
            }

            protected FlowLayoutPanel Row()
            {
                FlowLayoutPanel r = new FlowLayoutPanel();
                r.FlowDirection = FlowDirection.LeftToRight; r.WrapContents = false;
                r.AutoSize = true; r.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                r.Margin = new Padding(Px(4), 0, 0, Px(2));
                col.Controls.Add(r);
                return r;
            }

            protected Button[] Buttons(string[] texts, EventHandler[] clicks)
            {
                FlowLayoutPanel r = Row();
                r.Margin = new Padding(Px(4), Px(4), 0, Px(2));
                Button[] b = new Button[texts.Length];
                for (int i = 0; i < texts.Length; i++)
                {
                    b[i] = new Button(); b[i].Text = texts[i]; b[i].AutoSize = true; b[i].Click += clicks[i];
                    b[i].Margin = new Padding(0, 0, Px(6), 0);
                    r.Controls.Add(b[i]);
                }
                return b;
            }
        }

        // Both pets in each color, moving as chosen in the settings, with what each color means.
        // It looks at the settings itself, so a change shows at once. The timer only runs while it can be seen.
        class PetPreview : Control
        {
            static readonly string[] Keys = { "working", "needs", "done" }, Means = { "Working", "Needs You", "Done" };
            readonly AlertContext app;
            readonly int size, gap, cell;   // one pet; between the two; one color's share of the width
            readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
            string shown = "";
            Form window;

            // zoom: how many pixels a pet's cells get at 100%. Always a whole number of them, so the pets stay even.
            public PetPreview(AlertContext app, Font font, int zoom, int scaled100)
            {
                this.app = app;
                SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.Selectable, false);
                TabStop = false; BackColor = Color.Transparent; Font = font;
                AccessibleRole = AccessibleRole.Graphic;
                size = 16 * Math.Max(1, zoom * scaled100 / 100);
                gap = size / 8;
                int wide = 2 * size + gap;
                foreach (string hc in Palette.Names)
                    for (int i = 0; i < 3; i++) wide = Math.Max(wide, TextRenderer.MeasureText(Caption(i, hc), font).Width);
                cell = wide + size / 4;
                Size = new Size(3 * cell, size + font.Height + size / 8);
                timer.Interval = 100;
                timer.Tick += RunOrRest;   // also notices that another page was opened: Windows Forms sends no event for that
                Look();
            }

            static string Caption(int i, string set) { string w = Palette.Word(set, i); return w.Length > 0 ? w + ": " + Means[i] : Means[i]; }
            static string Label(string figure) { return Figure.Labels[Array.IndexOf(Figure.Names, figure)]; }

            // The step a color is at: a frame of the dance or wave, a step of the pulse, 1 for a blink, or -1 for the still pet.
            int Step(int i)
            {
                uint now = (uint)Environment.TickCount;
                if (i == 2) return app.settings.BlinkDone && now % 2500 < 300 ? 1 : -1;
                string motion = i == 0 ? app.settings.WorkingMotion : app.settings.NeedsMotion;
                if (motion == "still") return -1;
                return motion == "pulse" ? (int)(now / 100 % PulseFrames) : i == 0 ? Figure.WorkingAt(now) : Figure.NeedsAt(now);
            }

            // Draws again only when something looks different.
            void Look()
            {
                string hc = app.settings.Colors;
                string now = hc + "|" + app.settings.OwnColors + "|" + app.settings.ClaudePet + "|" + app.settings.ChatGptPet + "|" + app.settings.WorkingMotion + "|" + app.settings.NeedsMotion + "|" + Step(0) + "|" + Step(1) + "|" + Step(2);
                if (now == shown) return;
                shown = now;
                string name = "The pets: " + Label(app.settings.ClaudePet) + " for Claude, " + Label(app.settings.ChatGptPet) + " for ChatGPT. " + Caption(0, hc) + ". " + Caption(1, hc) + ". " + Caption(2, hc) + ".";
                if (AccessibleName != name) AccessibleName = name;
                Invalidate();
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                string hc = app.settings.Colors; Palette pal = app.settings.Palette();
                e.Graphics.InterpolationMode = InterpolationMode.NearestNeighbor; e.Graphics.PixelOffsetMode = PixelOffsetMode.Half;
                for (int i = 0; i < 3; i++)
                {
                    int step = Step(i), x = i * cell + (cell - 2 * size - gap) / 2;
                    bool frames = i == 0 ? app.settings.WorkingMotion == "dance" : i == 1 && app.settings.NeedsMotion == "wave";
                    Color body = pal.For(Keys[i]);
                    if (i == 2 && step == 1) body = pal.Blink;
                    else if (i < 2 && !frames && step >= 0) body = Dim(body, PulseLevel((double)step / PulseFrames));
                    foreach (Figure f in new Figure[] { Figure.Of(app.settings.ClaudePet), Figure.Of(app.settings.ChatGptPet) })
                    {
                        string[] rows = (i == 2 ? f.Done : i == 0 ? f.Working[frames ? step : 0] : f.Needs[frames ? step : Figure.Frames - 1]).Rows;
                        // Both stand on the same line, 14 cells down.
                        using (Bitmap pet = Figure.DrawRows(rows, body, Color.Black, Color.Black, size, (14 - rows.Length - 1) * (size / 16f)))
                            e.Graphics.DrawImage(pet, new Rectangle(x, 0, size, size));
                        x += size + gap;
                    }
                    TextRenderer.DrawText(e.Graphics, Caption(i, hc), Font, new Rectangle(i * cell, size, cell, Height - size), ForeColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.NoPrefix);
                }
            }

            // Off while its page isn't the open one, and while the window is closed or minimized.
            void RunOrRest(object o, EventArgs e)
            {
                bool run = Visible && !IsDisposed && window != null && window.Visible && window.WindowState != FormWindowState.Minimized;
                if (run) Look();
                timer.Enabled = run;
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                if (window == null && (window = FindForm()) != null) { window.SizeChanged += RunOrRest; window.VisibleChanged += RunOrRest; }
                RunOrRest(null, null);
            }
            protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); RunOrRest(null, null); }
            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    timer.Dispose();
                    if (window != null) { window.SizeChanged -= RunOrRest; window.VisibleChanged -= RunOrRest; window = null; }
                }
                base.Dispose(disposing);
            }
        }

        // Every switch, grouped. Changes apply and save at once; settings.ini stays the place they're kept.
        class SettingsWindow : OptionsWindow
        {
            readonly TabControl tabs = new TabControl();
            CheckBox privateBox, hideBox;
            ComboBox colors;

            // Windows' own color window; the preview at the top shows the result. Picking one also
            // switches to your own colors; the first time, the other two stay as they were.
            void PickOwn(int i)
            {
                using (ColorDialog d = new ColorDialog())
                {
                    Palette p = app.settings.Palette();
                    d.Color = i == 0 ? p.Working : i == 1 ? p.Needs : p.Done; d.FullOpen = true;
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    if (app.settings.Colors != "custom" && app.settings.OwnColors == Palette.Standard)
                        app.settings.OwnColors = Palette.Hex(p.Working) + " " + Palette.Hex(p.Needs) + " " + Palette.Hex(p.Done);
                    app.settings.OwnColors = Palette.With(app.settings.OwnColors, i, d.Color); app.SaveSettings();
                    colors.SelectedIndex = Array.IndexOf(Palette.Names, "custom");
                }
            }

            public SettingsWindow(AlertContext app) : base(app, "TaskAlert Settings")
            {
                Settings s = app.settings;
                Controls.Add(tabs);   // first, so the pages are measured in the window's own font

                Page("Alerts");
                Header("When Something Is Done or Needs You");
                Box("Show a Pop-Up", s.Popups, delegate (bool on) { app.settings.Popups = on; }, true);
                CheckBox sounds = Box("Play a Sound", s.Sounds, delegate (bool on) { app.settings.Sounds = on; if (on) HearChime(false); }, true);
                Control vol = Slider("Sound Volume", s.ChimeVolume, delegate (int v) { app.settings.ChimeVolume = v; }, delegate { HearChime(false); });
                CheckBox repeat = Box("Repeat Every 10 Seconds Until You Look", s.RepeatDoneSound, delegate (bool on) { app.settings.RepeatDoneSound = on; }, true);
                repeat.Margin = new Padding(Px(22), 0, 0, Px(2));
                CheckBox speak = Box("Say It Out Loud", s.Speak, delegate (bool on) { app.settings.Speak = on; if (on) HearVoice("Alerts will be spoken"); }, true);
                List<string[]> voices = Speech.Voices();
                List<string> voiceNames = new List<string>(new string[] { "Windows Default" });
                int picked = 0;
                foreach (string[] v in voices) { voiceNames.Add(v[1]); if (v[0] == s.Voice) picked = voiceNames.Count - 1; }
                Control voice = Field("Voice:", 18, Pick(voiceNames.ToArray(), picked, delegate (int i)
                {
                    app.settings.Voice = i > 0 ? voices[i - 1][0] : ""; app.SaveSettings();
                    HearVoice("TaskAlert is done");
                }));
                Control voiceVol = Slider("Voice Volume", s.VoiceVolume, delegate (int v) { app.settings.VoiceVolume = v; }, delegate { HearVoice("TaskAlert is done"); });
                Follow(sounds, vol, repeat); Follow(speak, voice, voiceVol);
                Buttons(new string[] { "Hear \"Done\"", "Hear \"Needs You\"" }, new EventHandler[] {
                    delegate { HearChime(false); if (app.settings.Speak) HearVoice("TaskAlert is done", 700); },
                    delegate { HearChime(true); if (app.settings.Speak) HearVoice("TaskAlert needs you", 700); } });

                Header("When to Stay Quiet");
                Box("While You're in That App (Claude or ChatGPT)", s.OnlyWhenUnfocused, delegate (bool on) { app.settings.OnlyWhenUnfocused = on; }, true);
                CheckBox qb = Box("During Quiet Hours", s.QuietHours, delegate (bool on) { app.settings.QuietHours = on; }, true);
                DateTimePicker from = TimeBox(s.QuietFrom), to = TimeBox(s.QuietTo);
                from.ValueChanged += delegate { app.settings.QuietFrom = from.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture); app.SaveSettings(); };
                to.ValueChanged += delegate { app.settings.QuietTo = to.Value.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture); app.SaveSettings(); };
                FlowLayoutPanel quiet = Field("From:", 18, from);
                Label toLabel = new Label(); toLabel.Text = "to"; toLabel.AutoSize = true; toLabel.Margin = new Padding(Px(6), Px(5), Px(6), 0);
                to.AccessibleName = "To";
                quiet.Controls.Add(toLabel); quiet.Controls.Add(to);
                CheckBox qp = Box("Hide Pop-Ups Too, Not Only Sounds", s.QuietPopups, delegate (bool on) { app.settings.QuietPopups = on; }, true);
                qp.Margin = new Padding(Px(22), 0, 0, Px(2));
                Follow(qb, quiet, qp);
                if (s.Muted.Length > 0)
                {
                    Button unmute = null;
                    unmute = Buttons(new string[] { "Unmute Everything (" + s.Muted.Length + ")" }, new EventHandler[] { delegate
                    {
                        app.settings.Muted = new string[0]; app.SaveSettings();
                        foreach (SessionPet p in app.pets) if (p.Active) app.SetPetTip(p);
                        unmute.Enabled = false; unmute.Text = "Nothing Muted";
                    } })[0];
                }

                Page("Pets");
                // The preview comes first, right above everything that changes it.
                PetPreview preview = new PetPreview(app, Font, 3, Px(100)); preview.Margin = new Padding(Px(4), 0, 0, 0);
                col.Controls.Add(preview);
                Header("Look");
                List<FlowLayoutPanel> rows = new List<FlowLayoutPanel>(FigureBoxes());
                colors = Pick(Palette.Labels, Array.IndexOf(Palette.Names, s.Colors), delegate (int i) { app.settings.Colors = Palette.Names[i]; app.SaveSettings(); });
                rows.Add(Choice("Colors:", colors));
                Button[] own = Buttons(new string[] { "Working...", "Needs You...", "Done..." }, new EventHandler[] { delegate { PickOwn(0); }, delegate { PickOwn(1); }, delegate { PickOwn(2); } });
                FlowLayoutPanel ownRow = (FlowLayoutPanel)own[0].Parent;
                Label ownLabel = new Label(); ownLabel.Text = "Pick Your Own:"; ownLabel.AutoSize = true; ownLabel.Margin = new Padding(0, Px(6), Px(6), 0);
                ownRow.Margin = new Padding(Px(4), 0, 0, Px(4));
                ownRow.Controls.Add(ownLabel); ownRow.Controls.SetChildIndex(ownLabel, 0);
                foreach (Button b in own) b.AccessibleName = "Pick your own color for " + b.Text.TrimEnd('.');
                rows.Add(ownRow);
                rows.AddRange(MotionBoxes());
                LineUp(rows.ToArray());
                Header("Show Pets For");
                ShowBoxes();
                Header("More Options");
                Box("Blink When Done Until You Look", s.BlinkDone, delegate (bool on) { app.settings.BlinkDone = on; }, true);
                Box("Sort by Color: Needs You, Working, Done", s.SortPets, delegate (bool on) { app.settings.SortPets = on; }, true);
                Box("Add a Summary Pet for Everything", s.MainPet, delegate (bool on) { app.settings.MainPet = on; app.UpdateMainVisible(); }, true);
                int[] hours = { 0, 1, 8, 24 };
                List<string> hourNames = new List<string>(new string[] { "Never", "1 Hour", "8 Hours", "1 Day" });
                int hour = Array.IndexOf(hours, s.RemoveDoneHours);
                if (hour < 0) { hour = hourNames.Count; hourNames.Add(s.RemoveDoneHours + " Hours"); }   // set by hand
                Choice("Remove Finished Pets After:", Pick(hourNames.ToArray(), hour, delegate (int i)
                {
                    if (i < hours.Length) app.settings.RemoveDoneHours = hours[i];
                    app.SaveSettings();
                }));
                Note("Only ones you've looked at; they return when work starts again.", 4);
                if (Installer.IsWindows10() && !Installer.AllIconsShown())
                    Buttons(new string[] { "Keep All Pets on the Taskbar..." }, new EventHandler[] { delegate { Installer.ShowAllIcons(); } });

                Page("Privacy");
                Header("On Screen");
                privateBox = Box("Private Mode", s.PrivateMode, delegate (bool on)
                {
                    if (app.settings.PrivateMode != on) app.SetPrivate(on);
                    ShowHide();
                }, false);
                Note("Says \"Session 1\" or \"Task 2\" instead of the real name everywhere in TaskAlert, which helps when you share your screen. The Claude and ChatGPT windows still show the names.", 22);
                Box("Hide Names While a Browser Shares Your Screen", s.HideWhileSharing, delegate (bool on) { app.settings.HideWhileSharing = on; }, true);
                Note("For calls in Chrome, Edge and similar browsers, in English. For other programs, turn on Private Mode.", 22);
                Header("On This PC");
                Box("Never Save Names", !s.SaveNames, delegate (bool on)
                {
                    app.settings.SaveNames = !on; app.ApplyPrivacy();
                    if (on) Log.Clear();
                    app.SaveSettings(); app.SavePets(); ShowHide();
                }, false);
                Note("Pets, and which ones you muted or kept, are then forgotten when TaskAlert closes.", 22);
                CheckBox keep = Box("Keep a Log for Troubleshooting", s.KeepLog, delegate (bool on)
                {
                    app.settings.KeepLog = on; app.ApplyPrivacy();   // off: the log goes too
                    app.SaveSettings(); ShowHide();
                }, false);
                hideBox = Box("Keep Names Out of It", s.HideNames, delegate (bool on)
                {
                    if (app.settings.PrivateMode || !app.settings.SaveNames) return;   // ticked for you, not by you
                    app.settings.HideNames = on; app.ApplyPrivacy();
                    if (on) Log.Clear();   // the names already in it go too
                    app.SaveSettings();
                }, false);
                hideBox.Margin = new Padding(Px(22), 0, 0, Px(2));
                ShowHide();
                int[] days = { 1, 7, 30, 90, 0 };
                List<string> dayNames = new List<string>(new string[] { "1 Day", "7 Days", "30 Days", "90 Days", "Never" });
                int day = Array.IndexOf(days, s.LogDays);
                if (day < 0) { day = dayNames.Count; dayNames.Add(s.LogDays + " Days"); }   // set by hand in settings.ini
                FlowLayoutPanel after = Choice("Turn It Off and Delete It After:", Pick(dayNames.ToArray(), day, delegate (int i)
                {
                    if (i < days.Length) app.settings.LogDays = days[i];
                    app.ApplyPrivacy(); app.SaveSettings();
                    if (!app.settings.KeepLog) keep.Checked = false;   // its time was already up
                }));
                after.Margin = new Padding(Px(24), 0, 0, Px(2));
                Follow(keep, after);
                Buttons(new string[] { "See What's Saved", "Clear Saved Data..." }, new EventHandler[] { delegate
                {
                    try { Process.Start(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), "\"" + Settings.Dir + "\""); } catch { }
                }, delegate
                {
                    if (MessageBox.Show(this, "Clear saved data?\n\nThis deletes the list of pets, which ones you muted or kept, and the log, if there is one. " +
                        "Your other settings stay. The pets come back for sessions and tasks that are busy or waiting for you.", "TaskAlert",
                        MessageBoxButtons.OKCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK) app.ClearSavedData();
                } });
                Note("Saved names are encrypted for your Windows account.", 4);
                Header("What TaskAlert Reads");
                Note("Claude: the names of buttons, sessions and chats in its window, Claude Code's session logs, and its list of running sessions.", 4);
                Note("ChatGPT: the chat list in its window, the open chat's name and buttons, the logs its desktop app keeps in the .codex folder, the names of your tasks, and which task is open.", 4);
                Note("Those logs also hold your chats. TaskAlert only looks for when something starts, stops or asks you a question; what was said is never saved or shown.", 4);
                Note("It never goes online, takes screenshots, or reads your keys, clipboard, hardware or network.", 4);

                Page("General");
                Header("Startup");
                Box("Start with Windows", app.StartsWithWindows, delegate (bool on) { app.StartsWithWindows = on; }, false);
                Header("Claude");
                Box("Keep Up While Claude Is Minimized", s.ReadSessionLogs, delegate (bool on) { app.settings.ReadSessionLogs = on; }, true);
                Note("Uses Claude Code's own logs to see when a session starts, stops or asks you a question.", 22);
                Header("ChatGPT");
                Note("Codex tasks keep up while ChatGPT is minimized. Regular chats need its window open, but it can be behind others.", 4);
                Header("Keyboard Shortcut");
                Label about = new Label(); about.AutoSize = true; about.MaximumSize = new Size(Px(400), 0);
                about.ForeColor = SystemColors.GrayText; about.Margin = new Padding(Px(4), 0, 0, Px(6));
                ShortcutBox keys = new ShortcutBox(); keys.Width = Px(150); keys.Text = KeyShortcut.Label(s.Shortcut);
                keys.Margin = new Padding(0, Px(1), Px(6), Px(4)); keys.AccessibleName = "Shortcut for Open the Next One That Needs You";
                Action say = delegate
                {
                    about.Text = app.settings.Shortcut.Length == 0 ? "Click the box and press the keys you want, like Ctrl + Alt + K."
                        : app.shortcut != null && app.shortcut.Taken ? "Another program has this one now. Press a different one."
                        : "Works from any program. To change it, click the box and press other keys.";
                };
                keys.Picked = delegate (Keys k)
                {
                    bool ok = app.TryShortcut(KeyShortcut.Name(k));
                    if (ok) say(); else about.Text = "Another program already has " + KeyShortcut.Label(k) + ". Press a different one.";
                    return ok;
                };
                keys.Refused = delegate { about.Text = "Hold two of Ctrl, Alt and Shift with a key, or one with an F key."; };
                keys.Cleared = delegate { app.TryShortcut(""); keys.Text = ""; say(); };
                Note("Opens the next one that needs you.", 4);
                FlowLayoutPanel line = Row(); line.Controls.Add(keys);
                Button clear = new Button(); clear.Text = "Clear"; clear.AutoSize = true; clear.Margin = new Padding(0); clear.Click += delegate { keys.Cleared(); };
                clear.AccessibleName = "Clear Shortcut"; line.Controls.Add(clear);
                say(); col.Controls.Add(about);
                Header("Deck");
                Buttons(new string[] { "Set Up My Deck..." }, new EventHandler[] { delegate { app.ShowDeckWindow(); } });
                Note("Shows your pets on a Ulanzi deck, Stream Deck or Stream Dock.", 4);
                Header("Help");
                Buttons(new string[] { "Troubleshooting Scan...", "Open Settings File" }, new EventHandler[] {
                    delegate { app.RunDiagnostic(); },
                    delegate { app.SaveIfMissing(); try { Process.Start(Path.Combine(Environment.SystemDirectory, "notepad.exe"), "\"" + Settings.FilePath + "\""); } catch { } } });
                if (Installer.IsInstalledCopy())
                    Buttons(new string[] { "Uninstall..." }, new EventHandler[] { delegate { try { Process.Start(Installer.ExePath, "/uninstall"); } catch { } } });
                Header("About");
                Note("TaskAlert " + Program.Version + ". Unofficial; not affiliated with Anthropic or OpenAI.", 4);

                // Every page gets the room the biggest one needs, so the window keeps its size.
                Size need = new Size(0, 0);
                foreach (TabPage p in tabs.TabPages)
                {
                    Size z = p.Controls[0].PreferredSize;
                    need = new Size(Math.Max(need.Width, z.Width), Math.Max(need.Height, z.Height));
                }
                need += new Size(Px(24), Px(24));
                Button close = new Button(); close.Text = "Close"; close.Size = new Size(Px(86), Px(27));
                // Too tall for a small screen at high scaling: the pages scroll instead of running off it.
                int room = Screen.FromPoint(Cursor.Position).WorkingArea.Height - Px(125);
                if (need.Height > room) need = new Size(need.Width + SystemInformation.VerticalScrollBarWidth, room);
                tabs.Location = new Point(Px(10), Px(10));
                tabs.Size = new Size(400, 300);
                tabs.Padding = new Point(Px(10), Px(4));
                IntPtr made = tabs.Handle;   // so the tabs' own borders are known
                tabs.Size = new Size(need.Width + tabs.Width - tabs.DisplayRectangle.Width, need.Height + tabs.Height - tabs.DisplayRectangle.Height);
                Label saved = new Label(); saved.Text = "Changes are saved right away."; saved.AutoSize = true; saved.ForeColor = SystemColors.GrayText;
                saved.Location = new Point(Px(12), tabs.Bottom + Px(15));
                close.Location = new Point(tabs.Right - close.Width, tabs.Bottom + Px(10));
                close.Click += delegate { Close(); };
                Controls.Add(saved); Controls.Add(close);
                ClientSize = new Size(tabs.Right + Px(10), close.Bottom + Px(10));
                CancelButton = close; AcceptButton = close;
            }

            // Private mode keeps names out of the log too, whatever the box below it says.
            void ShowHide()
            {
                if (hideBox == null) return;
                bool on = app.settings.PrivateMode || !app.settings.SaveNames;
                hideBox.Enabled = !on && app.settings.KeepLog;
                hideBox.Checked = on || app.settings.HideNames;
            }

            // Starts a new tab; everything after it goes there.
            void Page(string name)
            {
                TabPage p = new TabPage(name);
                p.UseVisualStyleBackColor = true; p.AutoScroll = true; p.Padding = new Padding(0);
                Column(p);
                tabs.TabPages.Add(p);
            }

            // A label and a control beside it, in line with the ones above and below.
            FlowLayoutPanel Field(string text, int indent, Control c)
            {
                FlowLayoutPanel r = Row();
                Label l = new Label(); l.Text = text; l.AutoSize = false; l.TextAlign = ContentAlignment.MiddleLeft;
                l.Size = new Size(TextRenderer.MeasureText("Volume:  ", Font).Width, Px(24)); l.Margin = new Padding(Px(indent), 0, 0, 0);
                c.AccessibleName = text.TrimEnd(':');
                r.Controls.Add(l); r.Controls.Add(c);
                return r;
            }

            public void ShowPrivate(bool on) { if (privateBox.Checked != on) privateBox.Checked = on; }

            void HearVoice(string text) { HearVoice(text, 0); }
            void HearVoice(string text, int delayMs) { Speech.Say(text, app.settings.Voice, app.settings.VoiceVolume, delayMs, true); }

            // A 0-100 slider. Once it rests for a moment, it saves and plays a sample at the new volume.
            FlowLayoutPanel Slider(string what, int value, NumberSetter set, MethodInvoker sample)
            {
                TrackBar t = new TrackBar(); t.AutoSize = false; t.Size = new Size(Px(200), Px(26)); t.Margin = new Padding(0);
                t.Minimum = 0; t.Maximum = 100; t.SmallChange = 5; t.LargeChange = 10; t.TickStyle = TickStyle.None; t.Value = value;
                if (Application.RenderWithVisualStyles) t.BackColor = SystemColors.Window;   // a slider can't be see-through; tabs are white
                FlowLayoutPanel r = Field("Volume:", 18, t);
                t.AccessibleName = what;
                Label n = new Label(); n.AutoSize = true; n.Text = value + "%"; n.Margin = new Padding(Px(4), Px(5), 0, 0);
                System.Windows.Forms.Timer rest = new System.Windows.Forms.Timer(); rest.Interval = 400;
                rest.Tick += delegate { rest.Stop(); app.SaveSettings(); sample(); };
                t.ValueChanged += delegate { n.Text = t.Value + "%"; set(t.Value); rest.Stop(); rest.Start(); };
                FormClosed += delegate { if (rest.Enabled) app.SaveSettings(); rest.Dispose(); };
                r.Controls.Add(n);
                return r;
            }

            DateTimePicker TimeBox(string hhmm)
            {
                DateTimePicker d = new DateTimePicker();
                d.Format = DateTimePickerFormat.Custom; d.CustomFormat = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern; d.ShowUpDown = true;
                int min = Settings.ParseTime(hhmm); if (min < 0) min = 0;
                d.Value = DateTime.Today.AddMinutes(min);
                d.Width = TextRenderer.MeasureText(DateTime.Today.AddHours(22).ToString("t"), Font).Width + Px(36);
                return d;
            }
        }
    }
}
