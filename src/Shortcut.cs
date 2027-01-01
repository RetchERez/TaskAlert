// The keyboard shortcut for "Open the Next One That Needs You". Windows watches for that one combination and
// says when it's pressed; TaskAlert never sees any other key. There's none until you press one in the settings.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace TaskAlert
{
    class KeyShortcut : NativeWindow
    {
        const uint ALT = 1, CTRL = 2, SHIFT = 4, NOREPEAT = 0x4000;
        const int WM_HOTKEY = 0x0312;

        readonly Action pressed;
        string now = "";
        public bool Taken { get; private set; }   // another program already has it

        public KeyShortcut(Action pressed) { this.pressed = pressed; }

        // "ctrl+alt+k", or "" for none
        public void Set(string name)
        {
            if (name == now) return;
            now = name; Taken = false;
            DestroyHandle();   // Windows forgets the combination together with its window
            Keys k = Parse(name);
            if (k == Keys.None) return;
            CreateParams p = new CreateParams();
            p.Parent = new IntPtr(-3);   // a window that only gets messages and is never on screen
            CreateHandle(p);
            uint with = NOREPEAT | ((k & Keys.Control) != 0 ? CTRL : 0) | ((k & Keys.Alt) != 0 ? ALT : 0) | ((k & Keys.Shift) != 0 ? SHIFT : 0);
            if (Native.RegisterHotKey(Handle, 1, with, (uint)(k & Keys.KeyCode))) return;
            Taken = true;
            DestroyHandle();
            Log.Write("shortcut: another program already has it");
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) pressed(); else base.WndProc(ref m);
        }

        // ---- Which combinations are allowed, and how they're written ----
        static readonly Dictionary<Keys, string> other = new Dictionary<Keys, string> {
            { Keys.Space, "Space" }, { Keys.Left, "Left" }, { Keys.Right, "Right" }, { Keys.Up, "Up" }, { Keys.Down, "Down" }, { Keys.Home, "Home" }, { Keys.End, "End" },
            { Keys.PageUp, "Page Up" }, { Keys.PageDown, "Page Down" }, { Keys.Insert, "Insert" }, { Keys.Pause, "Pause" },
            { Keys.Multiply, "Num *" }, { Keys.Subtract, "Num -" }, { Keys.Divide, "Num /" }, { Keys.Decimal, "Num ." } };

        static string KeyName(Keys code)
        {
            string name;
            if (code >= Keys.A && code <= Keys.Z) return code.ToString();
            if (code >= Keys.D0 && code <= Keys.D9) return ((int)(code - Keys.D0)).ToString();
            if (code >= Keys.NumPad0 && code <= Keys.NumPad9) return "Num " + (int)(code - Keys.NumPad0);
            if (code >= Keys.F1 && code <= Keys.F24) return "F" + (int)(code - Keys.F1 + 1);
            return other.TryGetValue(code, out name) ? name : null;
        }

        // Two of Ctrl, Alt and Shift, or one with a function key: anything less would take a key that
        // programs need, like Ctrl + C. F13 to F24 are only on special keyboards, and fine alone.
        public static bool Allowed(Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if (KeyName(code) == null) return false;
            int held = ((k & Keys.Control) != 0 ? 1 : 0) + ((k & Keys.Alt) != 0 ? 1 : 0) + ((k & Keys.Shift) != 0 ? 1 : 0);
            if (code >= Keys.F13 && code <= Keys.F24) return true;
            if (code >= Keys.F1 && code <= Keys.F12) return held > 1 || (held == 1 && !(code == Keys.F4 && (k & Keys.Shift) == 0));   // not Alt + F4 or Ctrl + F4
            return held > 1;
        }

        static string With(Keys k, string key)
        {
            return ((k & Keys.Control) != 0 ? "Ctrl + " : "") + ((k & Keys.Alt) != 0 ? "Alt + " : "") + ((k & Keys.Shift) != 0 ? "Shift + " : "") + key;
        }
        public static string Label(Keys k) { return Allowed(k) ? With(k, KeyName(k & Keys.KeyCode)) : ""; }
        public static string Label(string name) { return Label(Parse(name)); }
        public static string Name(Keys k) { return Plain(Label(k)); }
        static string Plain(string label) { return label.ToLowerInvariant().Replace(" ", ""); }

        // The saved text back to keys; None if it isn't an allowed combination.
        static Dictionary<string, Keys> codes;
        public static Keys Parse(string name)
        {
            if (codes == null)
            {
                Dictionary<string, Keys> d = new Dictionary<string, Keys>();
                for (int i = 1; i < 256; i++) { string n = KeyName((Keys)i); if (n != null) d[Plain(n)] = (Keys)i; }
                codes = d;
            }
            Keys all = Keys.None, code = Keys.None;
            foreach (string part in Plain(name ?? "").Split('+'))
            {
                if (part == "ctrl") all |= Keys.Control;
                else if (part == "alt") all |= Keys.Alt;
                else if (part == "shift") all |= Keys.Shift;
                else if (code != Keys.None || !codes.TryGetValue(part, out code)) return Keys.None;
            }
            return Allowed(all | code) ? all | code : Keys.None;
        }
    }

    // The box in the settings: click it and press the keys. It only sees keys while you're in it.
    class ShortcutBox : TextBox
    {
        public Func<Keys, bool> Picked;   // false = not taken over, show the old one again
        public Action Refused, Cleared;

        public ShortcutBox()
        {
            ReadOnly = true; ShortcutsEnabled = false; TextAlign = HorizontalAlignment.Center;
            BackColor = SystemColors.Window;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys k)
        {
            Keys code = k & Keys.KeyCode;
            if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu) return true;   // the rest is still to come
            if (code == Keys.Tab || k == Keys.Escape || k == Keys.Enter || k == (Keys.Alt | Keys.F4)) return base.ProcessCmdKey(ref msg, k);
            if (k == Keys.Back || k == Keys.Delete) { Cleared(); return true; }
            if (!KeyShortcut.Allowed(k)) Refused();
            else if (Picked(k)) Text = KeyShortcut.Label(k);
            return true;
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

        // Keeps the one you had if another program already has the new one.
        bool TryShortcut(string name)
        {
            shortcut.Set(name);
            if (shortcut.Taken) { shortcut.Set(settings.Shortcut); return false; }
            settings.Shortcut = name; SaveSettings();
            return true;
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
