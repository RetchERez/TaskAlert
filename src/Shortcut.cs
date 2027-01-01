// The keyboard shortcut for "Open the Next One That Needs You". Windows watches for that one combination and
// says when it's pressed; TaskAlert never sees any other key. Off unless you pick one.
using System;
using System.Windows.Forms;

namespace TaskAlert
{
    class KeyShortcut : NativeWindow
    {
        public static readonly string[] Names = { "off", "ctrl+alt+n", "ctrl+alt+space", "ctrl+shift+f9", "ctrl+shift+f12" };
        public static readonly string[] Labels = { "Off", "Ctrl + Alt + N", "Ctrl + Alt + Space", "Ctrl + Shift + F9", "Ctrl + Shift + F12" };
        static readonly Keys[] keys = { Keys.None, Keys.N, Keys.Space, Keys.F9, Keys.F12 };
        const uint ALT = 1, CTRL = 2, SHIFT = 4, NOREPEAT = 0x4000;
        const int WM_HOTKEY = 0x0312;

        readonly Action pressed;
        string now = "off";
        public bool Taken { get; private set; }   // another program already uses it

        public KeyShortcut(Action pressed) { this.pressed = pressed; }

        public void Set(string name)
        {
            if (name == now) return;
            now = name; Taken = false;
            DestroyHandle();   // Windows forgets the combination together with its window
            int i = Array.IndexOf(Names, name);
            if (i <= 0) return;
            CreateParams p = new CreateParams();
            p.Parent = new IntPtr(-3);   // a window that only gets messages and is never on screen
            CreateHandle(p);
            uint with = CTRL | NOREPEAT | (name.Contains("+alt+") ? ALT : SHIFT);
            if (Native.RegisterHotKey(Handle, 1, with, (uint)keys[i])) return;
            Taken = true;
            DestroyHandle();
            Log.Write("shortcut: another program already uses " + name);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) pressed(); else base.WndProc(ref m);
        }
    }

    partial class AlertContext
    {
        KeyShortcut shortcut;

        void ApplyShortcut()
        {
            if (shortcut == null) shortcut = new KeyShortcut(OpenNext);
            shortcut.Set(settings.Shortcut);
        }

        void OpenNext()
        {
            SessionPet p = LongestWaiting();
            Log.Write("shortcut: pressed");
            if (p != null) OpenPet(p);
            else Popup(BalloonIcon(), "Nothing Needs You", "No session, task or chat is waiting for you.", false, null);
        }
    }
}
