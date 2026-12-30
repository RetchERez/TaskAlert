using System;
using System.Drawing;
using System.Globalization;

namespace TaskAlert
{
    // The three colors: working, needs you, done. Ready-made sets, some for a kind of color blindness, or your own.
    // The sets were compared in a simulation of each kind of color vision (Machado, Oliveira and Fernandes, 2009).
    public sealed class Palette
    {
        public static readonly string[] Names = { "standard", "contrast", "redgreen", "blueyellow", "gray", "custom" };
        public static readonly string[] Labels = {
            "Standard: Yellow, Red, Green", "High Contrast: Yellow, Magenta, Blue", "Red-Green Color Blind: Yellow, Orange, Blue",
            "Blue-Yellow Color Blind: Cream, Red, Teal", "No Color Vision: Gray, White, Dark Gray", "Your Own Colors" };
        static readonly string[] Words = { "Yellow Red Green", "Yellow Magenta Blue", "Yellow Orange Blue", "Cream Red Teal", "Gray White Dark_gray", "" };
        static readonly string[] Sets = { Standard, "FFD200 D640CC 3478F6", "FFE146 DE5400 4696F0", "FFD6BE E8283C 009696", "A5A5A5 FFFFFF 5F5F5F" };
        public const string Standard = "FFD200 E54B4B 46C460";

        readonly Color[] colors = new Color[3];
        Palette(string three)
        {
            string[] t = three.Split(' ');
            for (int i = 0; i < 3; i++) colors[i] = Color.FromArgb(255, Color.FromArgb(int.Parse(t[i], NumberStyles.HexNumber, CultureInfo.InvariantCulture)));
        }
        public static Palette Of(string name, string own)
        {
            int i = Array.IndexOf(Names, name);
            return i >= 0 && i < Sets.Length ? new Palette(Sets[i]) : new Palette(own);
        }

        public Color Working { get { return colors[0]; } }
        public Color Needs { get { return colors[1]; } }
        public Color Done { get { return colors[2]; } }
        public Color For(string state) { return state == "working" ? Working : state == "needs" ? Needs : Done; }
        // What a new finished pet blinks: white, unless white already means that something needs you.
        public Color Blink { get { return Math.Min(Needs.R, Math.Min(Needs.G, Needs.B)) > 200 ? Color.FromArgb(Done.R / 2, Done.G / 2, Done.B / 2) : Color.White; } }
        // "Yellow", or nothing for your own colors
        public static string Word(string name, int i) { string w = Words[Array.IndexOf(Names, name)]; return w.Length == 0 ? "" : w.Split(' ')[i].Replace('_', ' '); }

        // Your own three as they're saved, "RRGGBB RRGGBB RRGGBB"; anything else is the standard set.
        public static string Clean(string v)
        {
            string[] t = v.Trim().ToUpperInvariant().Split(' ');
            if (t.Length != 3) return Standard;
            for (int i = 0; i < 3; i++)
            {
                int n;
                if (t[i].Length != 6 || !int.TryParse(t[i], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)) return Standard;
                t[i] = Hex(Color.FromArgb(n));
            }
            return string.Join(" ", t);
        }
        // The eyes and the outline are black, so no color may be darker than this.
        public static string Hex(Color c)
        {
            int most = Math.Max(c.R, Math.Max(c.G, c.B)), least = 96;
            if (most == 0) c = Color.FromArgb(least, least, least);
            else if (most < least) c = Color.FromArgb(c.R * least / most, c.G * least / most, c.B * least / most);
            return c.R.ToString("X2") + c.G.ToString("X2") + c.B.ToString("X2");
        }
        public static string With(string own, int i, Color c) { string[] t = Clean(own).Split(' '); t[i] = Hex(c); return string.Join(" ", t); }
    }
}
