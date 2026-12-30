using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace TaskAlert
{
    // ---- The figures and their moves -------------------------------------------------------------------
    // A figure is a set of pixel grids, 14 cells wide, one per frame. In a grid:
    //   X = body, D = a darker shade of the body color, E = eye or mouth, . = empty
    // Most of a figure is always X: its color has to be clear at a glance. Drawing adds the outline. Nothing is ever added around a figure: only its own shape moves.
    public sealed class Figure
    {
        public const int Frames = 8, FrameMs = 250;
        // Working is calm: a slow sway, a new pose once a second. Needing you is lively, with a long pause: 2 seconds of hopping
        // or calling, then its last frame for 2 more. Done never moves. (The decks' plugin counts the same way.)
        public static int WorkingAt(uint ms) { return (int)(ms / (2 * FrameMs) % Frames); }
        public static int NeedsAt(uint ms) { return (int)Math.Min(Frames - 1, ms / FrameMs % (2 * Frames)); }

        public sealed class Frame
        {
            public string[] Rows;
            public int Ground;         // the feet stand on this line, counted in cells from the top of a 16-cell square
        }

        public readonly Frame Still, Done;   // Still: the plain one, while the apps are closed. Done: happy, and it never moves.
        public readonly Frame[] Working, Needs;
        public readonly int KeySize;   // how big it is on a deck key that also shows a name

        Figure(int ground, int keySize, string[] still, string[] done, string[][] working, string[][] needs)
        {
            KeySize = keySize;
            Still = new Frame { Rows = still, Ground = ground }; Done = new Frame { Rows = done, Ground = ground };
            Working = new Frame[Frames]; Needs = new Frame[Frames];
            for (int i = 0; i < Frames; i++)
            {
                Working[i] = new Frame { Rows = working[i], Ground = ground };
                Needs[i] = new Frame { Rows = needs[i], Ground = ground };
            }
        }

        // ---- Changing a grid ----
        static string[] Mirror(string[] rows)
        {
            return Array.ConvertAll(rows, delegate (string r) { char[] c = r.ToCharArray(); Array.Reverse(c); return new string(c); });
        }
        static string[] Hop(string[] rows)   // two cells up in the air
        {
            List<string> l = new List<string>(rows); l.Add(new string('.', 14)); l.Add(new string('.', 14)); return l.ToArray();
        }
        static string[][] Sway(string[] rest, string[] left, string[] right) { return new string[][] { rest, rest, left, left, rest, rest, right, right }; }
        static string[] Without(string[] rows, int row)   // one row less: everything above comes down, as in a crouch
        {
            List<string> l = new List<string>(rows); l.RemoveAt(row); return l.ToArray();
        }

        // ---- Faces ----
        // Worn while a figure moves: glad while it works, calling while it waits for you.
        static readonly string[] Plain = { "........", ".E....E.", ".E....E.", "........", "........" };
        static readonly string[] Glad = { ".E....E.", "E.E..E.E", "........", "..E..E..", "...EE..." };
        static readonly string[] Calling = { ".E....E.", ".E....E.", "........", "...EE...", "...EE..." };
        static readonly string[] Hoping = { ".E....E.", ".E....E.", "........", "........", "...EE..." };
        static readonly string[] Happy = { ".E....E.", ".E....E.", "........", "..EEEE..", "...EE..." };   // done
        static readonly string[] GladDone = { ".E....E.", "E.E..E.E", "........", "..EEEE..", "...EE..." };      // the blob's, whose eyes always smile
        static readonly string[] GladCalling = { ".E....E.", "E.E..E.E", "........", "...EE...", "...EE..." };
        static readonly string[] GladHoping = { ".E....E.", "E.E..E.E", "........", "........", "...EE..." };
        // Puts a face on a grid in place of its plain eyes, with its top left corner at (x, y).
        static string[] With(string[] rows, string[] face, int x, int y)
        {
            string[] l = Array.ConvertAll(rows, delegate (string r) { return r.Replace('E', 'X'); });
            for (int fy = 0; fy < face.Length; fy++)
            {
                char[] c = l[y + fy].ToCharArray();
                for (int fx = 0; fx < face[fy].Length; fx++) if (face[fy][fx] == 'E') c[x + fx] = 'E';
                l[y + fy] = new string(c);
            }
            return l;
        }

        // ---- The robot (Claude): a widescreen television on two feet, with its face on the screen ----
        // hands: they show above the corners when up; lifted: the foot in the air, -1 left, 1 right, 0 none
        static string[] MakeRobot(string[] face, bool leftUp, bool rightUp, int lifted)
        {
            string[] rows = {
                "..............",
                "DDDDDDDDDDDDDD",
                "DXXXXXXXXXXXXD",
                "DXXXXXXXXXXXXD",
                "DXXXXXXXXXXXXD",
                "DXXXXXXXXXXXXD",
                "DXXXXXXXXXXXXD",
                "DDDDDDDDDDDDDD",
                "..XX......XX..",
                "..XX......XX..",
            };
            char[][] c = Array.ConvertAll(rows, delegate (string r) { return r.ToCharArray(); });
            if (leftUp) c[0][0] = c[0][1] = 'X';
            if (rightUp) c[0][12] = c[0][13] = 'X';
            if (lifted < 0) c[9][2] = c[9][3] = '.';
            if (lifted > 0) c[9][10] = c[9][11] = '.';
            string[] made = With(Array.ConvertAll(c, delegate (char[] r) { return new string(r); }), face, 3, 2);
            return leftUp || rightUp ? made : Without(made, 0);
        }
        static readonly string[] RobotCall = MakeRobot(Calling, true, true, 0), RobotWait = Without(MakeRobot(Hoping, false, false, 0), 7);
        public static readonly Figure Robot = new Figure(13, 128, MakeRobot(Plain, false, false, 0), MakeRobot(Happy, false, false, 0),
            Sway(MakeRobot(Glad, false, false, 0), MakeRobot(Glad, true, false, 0), MakeRobot(Glad, false, true, 0)),
            new string[][] { RobotWait, Hop(RobotCall), RobotWait, Hop(RobotCall), MakeRobot(Calling, true, false, 0), MakeRobot(Calling, false, true, 0), MakeRobot(Calling, true, false, 0), RobotCall });

        // ---- The blob: round and soft, without arms or legs. It squashes, stretches and wobbles. ----
        static readonly string[] BlobStill = {
            "....XXXXXX....",
            "..XXXXXXXXXX..",
            ".XXXXXXXXXXXX.",
            ".XXXEXXXXEXXX.",
            ".XXXEXXXXEXXX.",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            ".XXXXXXXXXXXX.",
        };
        static readonly string[] BlobFlat = {
            "...XXXXXXXX...",
            ".XXXXXXXXXXXX.",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
        };
        static readonly string[] BlobTall = {
            ".....XXXX.....",
            "...XXXXXXXX...",
            "..XXXXXXXXXX..",
            "..XXXXXXXXXX..",
            "..XXXXXXXXXX..",
            "..XXXXXXXXXX..",
            "..XXXXXXXXXX..",
            ".XXXXXXXXXXXX.",
            ".XXXXXXXXXXXX.",
            ".XXXXXXXXXXXX.",
            "..XXXXXXXXXX..",
        };
        static readonly string[] BlobLean = {   // its top hangs over to the left
            "..XXXXXX......",
            ".XXXXXXXXXX...",
            ".XXXXXXXXXXX..",
            ".XXXXXXXXXXXX.",
            ".XXXXXXXXXXXX.",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            "XXXXXXXXXXXXXX",
            ".XXXXXXXXXXXX.",
        };
        static readonly string[] BlobGladLean = With(BlobLean, Glad, 2, 2);
        static readonly string[] BlobCall = Hop(With(BlobTall, GladCalling, 3, 2)), BlobLand = With(BlobFlat, GladHoping, 3, 1);
        public static readonly Figure Blob = new Figure(14, 128, BlobStill, With(BlobStill, GladDone, 3, 3),
            Sway(With(BlobStill, Glad, 3, 3), BlobGladLean, Mirror(BlobGladLean)),
            new string[][] { BlobLand, BlobCall, BlobLand, BlobCall, BlobLand, With(BlobLean, GladCalling, 2, 2), Mirror(With(BlobLean, GladCalling, 2, 2)), With(BlobStill, GladCalling, 3, 3) });

        // ---- The animals: each has an outline of its own, so it can be told apart at 16 pixels ----
        // Where a face goes: the eyes' columns and row (one column twice: seen from the side), and the mouth's (its left middle cell).
        sealed class Look { public int Left, Right, Eyes, Mouth, MouthRow; public bool Bill; }
        // eyes: 'o' open, '^' smiling. mouth: 's' a smile, 'g' a wide one, 'o' open, 'c' closed.
        static string[] Face(string[] rows, Look at, char eyes, char mouth)
        {
            char[][] c = Array.ConvertAll(rows, delegate (string r) { return r.ToCharArray(); });
            foreach (int x in new int[] { at.Left, at.Right })
            {
                c[at.Eyes][x] = 'E';
                if (eyes == 'o') c[at.Eyes + 1][x] = 'E'; else c[at.Eyes + 1][x - 1] = c[at.Eyes + 1][x + 1] = 'E';
            }
            int m = at.Mouth, y = at.MouthRow;
            if (at.Bill) { if (mouth == 'o' || mouth == 'g') for (int x = m; x < m + 3; x++) if (c[y][x] != '.') c[y][x] = 'E'; }   // a bill, or a mouth from the side: open or shut
            else
            {
                if (mouth != 'o') { if (mouth != 'c') c[y][m - 1] = c[y][m + 2] = 'E'; }
                if (mouth == 'g' || mouth == 'o') c[y][m] = c[y][m + 1] = 'E';
                c[y + 1][m] = c[y + 1][m + 1] = 'E';
            }
            return Array.ConvertAll(c, delegate (char[] r) { return new string(r); });
        }
        // other: the same animal with its tail, ears or paws moved. sink: the row that goes when it breathes out or crouches.
        // needs: the 8 poses of "needs you", the last one held. c: mouth closed, o: mouth open, a: the other pose,
        // l: crouching
        static Figure Animal(Look at, string[] rest, string[] other, int sink, string needs)
        {
            string[] low = Without(rest, sink);
            string[][] ask = new string[Frames][];
            for (int i = 0; i < Frames; i++)
            {
                char k = needs[i];
                ask[i] = Face(k == 'l' ? low : k == 'a' || (k == 'o' && i % 2 == 1) ? other : rest, at, 'o', k == 'o' ? 'o' : 'c');
            }
            return new Figure(14, 128, Face(rest, at, 'o', 'c'), Face(rest, at, 'o', 'g'),
                Sway(Face(rest, at, '^', 's'), Face(other, at, '^', 's'), Face(low, at, '^', 's')), ask);
        }

        public static readonly Figure Cat = Animal(new Look { Left = 2, Right = 7, Eyes = 3, Mouth = 4, MouthRow = 6 }, new string[] {   // sits; its tail curls; it meows
            ".X......X.....",
            ".XX....XX.....",
            ".XXXXXXXX.....",
            "XXXXXXXXXX..X.",
            "XXXXXXXXXX..XX",
            "XXXXXXXXXX...X",
            "XXXXXXXXXX...X",
            ".XXXXXXXX....X",
            "..XXXXXX....XX",
            "..XXXXXXX..XX.",
            "..XXXXXXXXXX..",
            "..XX.XX.XX....",
        }, new string[] {
            ".X......X.....",
            ".XX....XX.....",
            ".XXXXXXXX.....",
            "XXXXXXXXXX..XX",
            "XXXXXXXXXX..X.",
            "XXXXXXXXXX..X.",
            "XXXXXXXXXX..X.",
            ".XXXXXXXX...XX",
            "..XXXXXX.....X",
            "..XXXXXXX...XX",
            "..XXXXXXXXXXX.",
            "..XX.XX.XX....",
        }, 8, "cooocooc");

        public static readonly Figure Dog = Animal(new Look { Left = 3, Right = 8, Eyes = 2, Mouth = 5, MouthRow = 5 }, new string[] {   // hanging ears, a stub of a tail; it barks
            "..XXXXXXXX....",
            ".DXXXXXXXXD...",
            "DDXXXXXXXXDD..",
            "DDXXXXXXXXDD..",
            "DDXXXXXXXXDD..",
            "DDXXXXXXXXDD.X",
            "DD.XXXXXX.D.XX",
            "D..XXXXXXXXXX.",
            "...XXXXXXXXXX.",
            "...XX.....XX..",
        }, new string[] {
            "..XXXXXXXX....",
            ".DXXXXXXXXD...",
            "DDXXXXXXXXDD..",
            "DDXXXXXXXXDD..",
            "DDXXXXXXXXDD.X",
            "DDXXXXXXXXDD.X",
            "DD.XXXXXX.D.X.",
            "D..XXXXXXXXXX.",
            "...XXXXXXXXXX.",
            "...XX.....XX..",
        }, 8, "lolocloc");

        public static readonly Figure Duck = Animal(new Look { Left = 4, Right = 4, Eyes = 1, Mouth = 1, MouthRow = 4, Bill = true }, new string[] {   // a bill that sticks out, a wing, a tail that turns up; it quacks
            "..XXXXX.......",
            ".XXXXXXX......",
            ".XXXXXXX......",
            "DDDDDXXX......",
            "DDDDXXXX....X.",
            "..XXXXX....XX.",
            "..XXXXXXXXXXX.",
            ".XXXXXDDDXXXX.",
            ".XXXXXXDDXXX..",
            "..XXXXXXXXX...",
            "....DD.DD.....",
        }, new string[] {   // the wing lifts
            "..XXXXX.......",
            ".XXXXXXX......",
            ".XXXXXXX......",
            "DDDDDXXX......",
            "DDDDXXXX......",
            "..XXXXX...DXX.",
            "..XXXXXXDDDXXX",
            ".XXXXXXDDXXXX.",
            ".XXXXXXXXXXX..",
            "..XXXXXXXXX...",
            "....DD.DD.....",
        }, 8, "cocoacoc");

        // The ones to choose from, by the name they have in settings.ini.
        public static readonly string[] Names = { "tv", "blob", "cat", "dog", "duck" };
        public static readonly string[] Labels = { "TV Robot", "Blob", "Cat", "Dog", "Duck" };
        static readonly Figure[] all = { Robot, Blob, Cat, Dog, Duck };
        public static Figure Of(string name) { return all[Math.Max(0, Array.IndexOf(Names, name))]; }

        // ---- Drawing ----
        static Color Darker(Color c) { return c.R + c.G + c.B == 0 ? Color.FromArgb(70, 70, 76) : Color.FromArgb(c.R * 66 / 100, c.G * 66 / 100, c.B * 66 / 100); }
        public static Bitmap Draw(Frame f, Color body, int size)
        {
            return DrawRows(f.Rows, body, Color.Black, Color.Black, size, (f.Ground - f.Rows.Length - 1) * (size / 16f));
        }

        // "top" is where the outline above the first row starts, in pixels; it's moved to the nearest whole cell.
        // Where a cell is a whole number of pixels (16, 32, 48...), every pixel is solid. At the sizes in between (20 px = 1.25)
        // a pixel that two cells share gets a mix of both, so eyes, ears and legs keep their even shape.
        public static Bitmap DrawRows(string[] rows, Color body, Color outline, Color eye, int size, float top)
        {
            int gw = rows[0].Length + 2, gh = rows.Length + 2;   // +1 cell of outline on each side
            double s = (double)size / gw;
            int first = (int)Math.Floor(top / s + 0.5);
            Color dark = Darker(body), none = Color.Transparent;
            Color[,] cell = new Color[gw, gh];
            for (int y = 0; y < gh; y++)
                for (int x = 0; x < gw; x++)
                {
                    char c = At(rows, x, y);
                    bool edge = false;   // an empty cell that touches the figure, also at a corner
                    for (int dy = -1; dy <= 1 && c == '.'; dy++)
                        for (int dx = -1; dx <= 1; dx++) edge |= At(rows, x + dx, y + dy) != '.';
                    cell[x, y] = c == 'E' ? eye : c == 'D' ? dark : c != '.' ? body : edge ? outline : none;
                }
            // One empty cell shut in on all four sides would show as a stray dot.
            for (int y = 1; y < gh - 1; y++)
                for (int x = 1; x < gw - 1; x++)
                    if (cell[x, y].A == 0 && cell[x - 1, y].A > 0 && cell[x + 1, y].A > 0 && cell[x, y - 1].A > 0 && cell[x, y + 1].A > 0) cell[x, y] = outline;

            Bitmap bmp = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            if (size % gw == 0)
            {
                int whole = size / gw;
                using (Graphics g = Graphics.FromImage(bmp))
                    for (int y = 0; y < gh; y++)
                        for (int x = 0; x < gw; x++)
                            if (cell[x, y].A > 0) using (SolidBrush b = new SolidBrush(cell[x, y])) g.FillRectangle(b, x * whole, (first + y) * whole, whole, whole);
                return bmp;
            }
            for (int py = 0; py < size; py++)
                for (int px = 0; px < size; px++)
                {
                    double a = 0, r = 0, gr = 0, bl = 0;
                    for (int cy = (int)(py / s); cy * s < py + 1; cy++)
                        for (int cx = (int)(px / s); cx * s < px + 1 && cx < gw; cx++)
                        {
                            int y = cy - first;
                            if (y < 0 || y >= gh || cell[cx, y].A == 0) continue;
                            double part = (Math.Min(px + 1, (cx + 1) * s) - Math.Max(px, cx * s)) * (Math.Min(py + 1, (cy + 1) * s) - Math.Max(py, cy * s));
                            if (part <= 0) continue;
                            Color c = cell[cx, y]; a += part; r += part * c.R; gr += part * c.G; bl += part * c.B;
                        }
                    if (a > 0.002) bmp.SetPixel(px, py, Color.FromArgb(Math.Min(255, (int)Math.Round(a * 255)), Even(r / a), Even(gr / a), Even(bl / a)));
                }
            return bmp;
        }
        static int Even(double v) { return Math.Max(0, Math.Min(255, (int)Math.Round(v))); }
        // The cell of the drawing at x, y, counted with the outline around it.
        static char At(string[] rows, int x, int y) { return x < 1 || y < 1 || y > rows.Length || x > rows[0].Length ? '.' : rows[y - 1][x - 1]; }
    }
}
