using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace TaskAlert
{
    partial class AlertContext
    {
        WelcomeWindow welcomeWindow;

        // Shown on the first run: what the pets mean, and the choices most people want to make.
        void ShowWelcomeWindow()
        {
            if (welcomeWindow == null || welcomeWindow.IsDisposed)
            {
                welcomeWindow = new WelcomeWindow(this);
                welcomeWindow.Show();
            }
            if (welcomeWindow.WindowState == FormWindowState.Minimized) welcomeWindow.WindowState = FormWindowState.Normal;
            welcomeWindow.Activate();
        }

        void CloseWelcome() { if (welcomeWindow != null && !welcomeWindow.IsDisposed) welcomeWindow.Close(); }

        class WelcomeWindow : OptionsWindow
        {
            readonly System.Windows.Forms.Timer startupLook = new System.Windows.Forms.Timer();

            public WelcomeWindow(AlertContext app) : base(app, "Welcome to TaskAlert")
            {
                Panel page = new Panel();
                Controls.Add(page);
                Column(page);

                Say("Every Claude session or chat and every ChatGPT task or chat gets its own little pet by the clock. Its color and its face tell you how it's going.");
                PetPreview preview = new PetPreview(app, Font, 3, Px(100)); preview.Margin = new Padding(0, Px(4), 0, Px(6));
                col.Controls.Add(preview);
                Say("Hover over a pet to see its name, click it to open the session or task, or right-click it for more.");

                Header("Show");
                ShowBoxes();
                FigureBoxes();
                Header("Movement");
                MotionBoxes();
                Header("Sound and Startup");
                Box("Play a Sound When Something Is Done or Needs You", app.settings.Sounds, delegate (bool on) { app.settings.Sounds = on; if (on) HearChime(false); }, true);
                StartupBox();

                bool ten = Installer.IsWindows10();
                if (!ten || !Installer.AllIconsShown())
                {
                    Header("Can't See a Pet?");
                    if (ten)
                    {
                        Note("Windows may hide new pets behind the ^ arrow by the clock.", 4);
                        Buttons(new string[] { "Keep All Pets on the Taskbar..." }, new EventHandler[] { delegate { Installer.ShowAllIcons(); } });
                    }
                    else
                    {
                        Note("Windows may hide new pets behind the ^ arrow by the clock. In the taskbar settings, turn on TaskAlert under \"Other system tray icons\".", 4);
                        Buttons(new string[] { "Open Taskbar Settings" }, new EventHandler[] { delegate { try { Process.Start("ms-settings:taskbar"); } catch { } } });
                    }
                }
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                if (DeckApp.Found(appData).Exists(delegate (DeckApp a) { return !a.HasPlugin(appData); }))
                {
                    Header("Your Deck");
                    Note("Your pets can show on your deck's keys too. You can also do this later in Settings > General.", 4);
                    Buttons(new string[] { "Set Up My Deck..." }, new EventHandler[] { delegate { app.ShowDeckWindow(); } });
                }
                Header("Privacy");
                Note("Everything stays on this PC. TaskAlert never goes online.", 4);

                Size need = col.PreferredSize + new Size(Px(24), Px(16));
                // Too tall for a small screen at high scaling: the page scrolls instead of running off it.
                int room = Screen.FromPoint(Cursor.Position).WorkingArea.Height - Px(90);
                if (need.Height > room) { need = new Size(need.Width + SystemInformation.VerticalScrollBarWidth, room); page.AutoScroll = true; }
                page.Size = need;
                Label saved = new Label(); saved.Text = "Changes are saved right away."; saved.AutoSize = true; saved.ForeColor = SystemColors.GrayText;
                saved.Location = new Point(Px(12), page.Bottom + Px(11));
                Button done = new Button(); done.Text = "Done"; done.Size = new Size(Px(86), Px(27));
                done.Location = new Point(page.Right - done.Width - Px(12), page.Bottom + Px(6));
                done.Click += delegate { Close(); };
                Controls.Add(saved); Controls.Add(done);
                ClientSize = new Size(page.Right, done.Bottom + Px(12));
                AcceptButton = done; CancelButton = done;
            }

            // Ordinary text, a line or two.
            void Say(string text)
            {
                Label l = new Label(); l.Text = text; l.AutoSize = true; l.MaximumSize = new Size(Px(400), 0);
                l.Margin = new Padding(0, 0, 0, Px(4));
                col.Controls.Add(l);
            }

            // On a first run the entry in Windows may still be on its way: the box follows it until you click it.
            void StartupBox()
            {
                bool following = false;
                CheckBox box = null;
                box = Box("Start with Windows", app.StartsWithWindows, delegate (bool on)
                {
                    if (following) return;
                    startupLook.Stop();
                    app.StartsWithWindows = on;
                }, false);
                startupLook.Interval = 1000;
                startupLook.Tick += delegate { following = true; box.Checked = app.StartsWithWindows; following = false; };
                startupLook.Start();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) startupLook.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
