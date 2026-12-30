using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace TaskAlert
{
    // The ChatGPT desktop app: is it running, is it in front, and opening one of its tasks.
    static class ChatGptApp
    {
        public class Found { public bool Running, Foreground; public IntPtr Hwnd = IntPtr.Zero; public DateTime Started = DateTime.MinValue; }

        static readonly int ownSession = GetSession();
        static int GetSession() { using (Process p = Process.GetCurrentProcess()) return p.SessionId; }
        // Process number and start time -> is it OpenAI's own app? Asked once for each.
        static readonly Dictionary<string, bool> known = new Dictionary<string, bool>();

        // Only the app from the Microsoft Store counts, not a browser page or another program with the same name.
        // (WindowsApps is a folder only Windows itself can put programs in.)
        static readonly Regex storeApp = new Regex(@"^[A-Z]:\\(Program Files\\)?WindowsApps\\OpenAI\.Codex_[^\\]+__2p2nqsd0c76g0\\", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        public static bool IsStoreApp(string path) { return path != null && storeApp.IsMatch(path); }

        // Going through the processes takes long, so what was found is kept for 10 seconds, as long as its window is still
        // there. Which window is in front is asked every time.
        static readonly object findGate = new object();
        static readonly HashSet<uint> pids = new HashSet<uint>();
        static Found found;
        static DateTime foundAt;

        public static Found Find()
        {
            lock (findGate)
            {
                DateTime now = DateTime.UtcNow;
                if (found == null || !found.Running || now < foundAt || (now - foundAt).TotalSeconds >= 10 || !StillThere(found.Hwnd)) { found = Look(); foundAt = now; }
                Found f = new Found { Running = found.Running, Hwnd = found.Hwnd, Started = found.Started };
                IntPtr front = Native.GetForegroundWindow();
                if (IsOurs(front)) { f.Foreground = true; f.Hwnd = front; }
                return f;
            }
        }

        static bool IsOurs(IntPtr w)
        {
            uint pid;
            return w != IntPtr.Zero && Native.GetWindowThreadProcessId(w, out pid) != 0 && pids.Contains(pid);
        }
        static bool StillThere(IntPtr w) { return w == IntPtr.Zero || (IsOurs(w) && Native.IsWindowVisible(w)); }

        static Found Look()
        {
            Found f = new Found();
            pids.Clear();
            foreach (Process p in Process.GetProcessesByName("ChatGPT"))
                using (p)
                    try
                    {
                        if (p.SessionId != ownSession) continue;
                        DateTime start = p.StartTime.ToUniversalTime();
                        string key = p.Id + "|" + start.Ticks;
                        bool real;
                        if (!known.TryGetValue(key, out real)) { if (known.Count > 500) known.Clear(); known[key] = real = IsStoreApp(PathOf(p.Id)); }
                        if (!real) continue;
                        pids.Add((uint)p.Id);
                        // Its first process started when the app did; the others come and go.
                        if (!f.Running || start < f.Started) f.Started = start;
                        f.Running = true;
                        IntPtr w = p.MainWindowHandle;
                        if (w != IntPtr.Zero && Native.IsWindowVisible(w)) f.Hwnd = w;
                    }
                    catch (InvalidOperationException) { }                   // just ended
                    catch (System.ComponentModel.Win32Exception) { }
            return f;
        }

        static string PathOf(int pid)
        {
            IntPtr h = Native.OpenProcess(0x1000, false, pid);   // PROCESS_QUERY_LIMITED_INFORMATION
            if (h == IntPtr.Zero) return null;
            StringBuilder sb = new StringBuilder(1024); int size = sb.Capacity;
            bool ok = Native.QueryFullProcessImageName(h, 0, sb, ref size);
            Native.CloseHandle(h);
            return ok ? sb.ToString() : null;
        }

        // The address ChatGPT itself registers with Windows for its tasks. Only a proper task number is ever put in it.
        public static string TaskLink(string id)
        {
            Guid g;
            return Guid.TryParseExact(id, "D", out g) && g != Guid.Empty ? "codex://threads/" + g.ToString("D") : null;
        }

        public static bool OpenTask(string id)
        {
            string link = TaskLink(id);
            if (link == null) return false;
            try { using (Process.Start(new ProcessStartInfo(link) { UseShellExecute = true })) { } return true; }
            catch (System.ComponentModel.Win32Exception) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        public static bool Show()
        {
            Found f = Find();
            if (f.Hwnd == IntPtr.Zero) return false;
            if (Native.IsIconic(f.Hwnd)) Native.ShowWindow(f.Hwnd, 9);
            Native.SetForegroundWindow(f.Hwnd);
            return true;
        }
    }

    // The task ChatGPT is showing, so its pet stops blinking once you've looked at it. ChatGPT keeps that in a small
    // database (SQLite). Only its "settings" table is read, straight from the file, looking for one entry. Anything
    // unexpected means "not known", and then the pet blinks until it's clicked.
    static class OpenTaskReader
    {
        const string WantKey = "desktop-last-route-v1", WantScope = "electron-owner-atoms:";
        static DateTime stamp = DateTime.MinValue;
        static long length = -1;
        static string last, lastPath;

        public static string Read()
        {
            string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Read(Path.Combine(profile, ".codex", ".codex-global-state.sqlite"));
        }

        public static string Read(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                // Being written right now, or kept in extra files: not known.
                if (!fi.Exists || BeingWritten(path)) return null;
                if (path == lastPath && fi.LastWriteTimeUtc == stamp && fi.Length == length) return last;
                string got = null;
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    Db db = new Db(f);
                    if (!db.Ok) return null;
                    uint before = db.Change;
                    int root = db.Root("settings");
                    if (root > 0) got = db.Find(root);
                    if (new Db(f).Change != before || BeingWritten(path)) return null;   // changed while reading
                }
                stamp = fi.LastWriteTimeUtc; length = fi.Length; last = got; lastPath = path;
                return got;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
            catch (IndexOutOfRangeException) { return null; }   // not laid out as expected
            catch (ArgumentException) { return null; }
        }

        static bool BeingWritten(string path) { return File.Exists(path + "-wal") || File.Exists(path + "-journal"); }

        // {"route":"/local/<task>"} or "/local/<task>"
        public static string ParseRoute(string json)
        {
            const string mark = "\"/local/";
            if (json == null || json.Length > 4096) return null;
            int i = json.IndexOf(mark, StringComparison.Ordinal);
            if (i < 0 || (i > 0 && (i != 9 || !json.StartsWith("{\"route\":", StringComparison.Ordinal))) || json.Length < i + mark.Length + 37) return null;
            string id = json.Substring(i + mark.Length, 36);
            Guid g;
            return json[i + mark.Length + 36] == '"' && Guid.TryParseExact(id, "D", out g) && g != Guid.Empty ? g.ToString("D") : null;
        }

        class Db
        {
            readonly FileStream f;
            readonly int size, usable;
            int pagesLeft;   // a damaged file can't send it round in circles
            int cellsLeft = 200000;      // nor name one entry over and over
            const int MaxEntry = 4096;   // longer ones aren't it
            void Cell() { if (--cellsLeft < 0) throw new IOException("not readable"); }
            public readonly bool Ok;
            public readonly uint Change;

            public Db(FileStream f)
            {
                this.f = f;
                byte[] h = new byte[100];
                f.Position = 0;
                if (f.Read(h, 0, 100) != 100 || Encoding.ASCII.GetString(h, 0, 15) != "SQLite format 3") return;
                size = h[16] << 8 | h[17]; if (size == 1) size = 65536;
                usable = size - h[20];
                Change = (uint)(h[24] << 24 | h[25] << 16 | h[26] << 8 | h[27]);
                Ok = size >= 512 && (size & (size - 1)) == 0 && usable >= 480 && h[59] == 1;   // text as UTF-8
                if (Ok) pagesLeft = (int)Math.Min(5000, f.Length / size);
            }

            byte[] Page(int n)
            {
                if (n < 1 || --pagesLeft < 0) throw new IOException("not readable");
                byte[] b = new byte[size];
                f.Position = (long)(n - 1) * size;
                int got = 0, k;
                while (got < size && (k = f.Read(b, got, size - got)) > 0) got += k;
                if (got < size) throw new IOException("not readable");
                return b;
            }
            static int U16(byte[] b, int at) { return b[at] << 8 | b[at + 1]; }
            static int U32(byte[] b, int at) { return b[at] << 24 | b[at + 1] << 16 | b[at + 2] << 8 | b[at + 3]; }
            static long Var(byte[] b, ref int at)
            {
                long v = 0;
                for (int i = 0; i < 8; i++) { byte x = b[at++]; v = v << 7 | (uint)(x & 0x7F); if (x < 0x80) return v; }
                return v << 8 | b[at++];
            }

            // The table's first page, from the list of tables on page 1.
            public int Root(string table) { return RootIn(1, table, 0); }
            int RootIn(int page, string table, int depth)
            {
                if (depth > 20) return 0;
                byte[] b = Page(page);
                int h = page == 1 ? 100 : 0, kind = b[h], cells = U16(b, h + 3);
                if (kind == 5)
                {
                    for (int i = 0; i < cells; i++) { Cell(); int r = RootIn(U32(b, U16(b, h + 12 + 2 * i)), table, depth + 1); if (r > 0) return r; }
                    return RootIn(U32(b, h + 8), table, depth + 1);
                }
                if (kind != 13) return 0;
                for (int i = 0; i < cells; i++)
                {
                    Cell();
                    int at = U16(b, h + 8 + 2 * i);
                    long len = Var(b, ref at); Var(b, ref at);
                    if (len < 0 || len > usable - 35) continue;
                    byte[][] r = Fields(b, at, 4, at + (int)len);   // type, name, tbl_name, rootpage
                    if (r == null || Text(r[0]) != "table" || Text(r[1]) != table) continue;
                    int root = 0; foreach (byte x in r[3]) root = root << 8 | x;
                    return root;
                }
                return 0;
            }

            // Every entry of the table (scope, key, value), which is ordered like an index.
            public string Find(int root)
            {
                List<string> hits = new List<string>();
                Walk(root, hits, 0);
                return hits.Count == 1 ? ParseRoute(hits[0]) : null;
            }
            void Walk(int page, List<string> hits, int depth)
            {
                if (depth > 20 || hits.Count > 1) return;
                byte[] b = Page(page);
                int kind = b[0], cells = U16(b, 3);
                if (kind != 2 && kind != 10) return;
                for (int i = 0; i < cells && hits.Count < 2; i++)
                {
                    Cell();
                    int at = U16(b, (kind == 2 ? 12 : 8) + 2 * i);
                    if (kind == 2) { Walk(U32(b, at), hits, depth + 1); at += 4; }
                    long len = Var(b, ref at);
                    // A long entry goes on elsewhere; the one looked for is short.
                    if (len < 0 || len > MaxEntry || len > (usable - 12) * 64 / 255 - 23) continue;
                    byte[][] r = Fields(b, at, 3, at + (int)len);
                    if (r != null && Text(r[1]) == WantKey && Text(r[0]).StartsWith(WantScope, StringComparison.Ordinal)) hits.Add(Text(r[2]));
                }
                if (kind == 2) Walk(U32(b, 8), hits, depth + 1);
            }

            static byte[][] Fields(byte[] b, int at, int count, int stop)
            {
                int start = at;
                long size = Var(b, ref at);
                if (stop > b.Length || size < 0 || size > stop - start) return null;
                int head = start + (int)size, body = head;
                byte[][] r = new byte[count][];
                for (int i = 0; i < count; i++)
                {
                    if (at >= head) return null;
                    long t = Var(b, ref at);
                    if (t < 0) return null;
                    int n = t >= 12 ? (int)Math.Min((t - 12) / 2, int.MaxValue) : t == 5 ? 6 : t == 6 || t == 7 ? 8 : t < 5 ? (int)t : 0;
                    if (n > stop - body || n > MaxEntry) return null;
                    r[i] = new byte[n];
                    Array.Copy(b, body, r[i], 0, n);
                    body += n;
                }
                return r;
            }
            static string Text(byte[] b) { return Encoding.UTF8.GetString(b); }
        }
    }
}
