using System;
using System.Text;
using System.Text.RegularExpressions;

namespace TaskAlert
{
    // Is a browser sharing your screen or a window? Chrome, Edge and others built on Chromium then show a small bar,
    // a window named "meet.google.com is sharing your screen." Only window names are looked at, never the screen.
    // (Windows itself doesn't say when a program records the screen, so other programs aren't noticed.)
    static class Sharing
    {
        static readonly Regex bar = new Regex(@"^\S{1,300} is sharing (your screen|a window)( and audio)?\.$", RegexOptions.CultureInvariant);
        static DateTime last = DateTime.MinValue;

        public static bool IsBar(string windowClass, string title)
        {
            return windowClass.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal) && bar.IsMatch(title);
        }

        public static bool Now()
        {
            bool on = false;
            Native.EnumWindows(delegate (IntPtr h, IntPtr l)
            {
                if (!Native.IsWindowVisible(h)) return true;
                StringBuilder s = new StringBuilder(64);
                Native.GetClassName(h, s, 64);
                string cls = s.ToString();
                if (!cls.StartsWith("Chrome_WidgetWin", StringComparison.Ordinal)) return true;
                s = new StringBuilder(400);
                Native.GetWindowText(h, s, 400);
                if (!IsBar(cls, s.ToString())) return true;
                on = true;
                return false;
            }, IntPtr.Zero);
            if (on) last = DateTime.UtcNow;
            return on || Math.Abs((DateTime.UtcNow - last).TotalSeconds) < 5;   // names come back 5 seconds after it ends
        }
    }
}
