using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace TaskAlert
{
    // A Claude Code session running in a terminal window.
    class TermSession
    {
        public string Id = "", Title = "", State = "done";   // State: working | needs | done
        public int Pid;
        public DateTime StartedUtc, ChangedUtc;
        public IntPtr Hwnd = IntPtr.Zero;                    // the terminal window it runs in, if it could be found
        public bool InFront;
    }

    // Claude Code keeps one small file for each session that is running (.claude\sessions\<process>.json). It says whether
    // the session is busy, waiting for you or idle. Nothing else in that folder is opened: the .key files beside them are
    // Claude Code's own secrets.
    static class Terminals
    {
        public const string Prefix = "term-";
        const int MaxFile = 64 << 10, MaxSessions = 50;
        static string testDir = null;   // set only by the tests
        static string Root { get { return testDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "sessions"); } }

        public static bool IsId(string id) { return id != null && id.StartsWith(Prefix, StringComparison.Ordinal); }

        public static List<TermSession> Read()
        {
            List<TermSession> list = new List<TermSession>();
            if (!Directory.Exists(Root)) return list;
            foreach (string f in Directory.GetFiles(Root, "*.json"))
            {
                if (list.Count >= MaxSessions) break;
                int pid;
                if (!f.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    || !int.TryParse(Path.GetFileNameWithoutExtension(f), NumberStyles.None, CultureInfo.InvariantCulture, out pid)) continue;
                try
                {
                    TermSession t = Parse(SafeFile.ReadSmall(f, MaxFile), pid);
                    if (t != null && Alive(t)) list.Add(t);
                }
                catch (Exception ex) { Log.Trouble("terminal: " + Log.Why(ex)); }   // being written right now: next time
            }
            return list;
        }

        // Null for anything that isn't a session in a terminal: the Claude app's own sessions have pets already.
        public static TermSession Parse(string text, int pid)
        {
            if (string.IsNullOrEmpty(text)) return null;
            Dictionary<string, object> d;
            try { d = new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = MaxFile }.DeserializeObject(text) as Dictionary<string, object>; }
            catch { return null; }   // half written, or not what it should be
            if (d == null || Str(d, "entrypoint") != "cli" || Str(d, "kind") != "interactive") return null;
            long start;
            if (Num(d, "pid") != pid || !long.TryParse(Str(d, "procStart"), NumberStyles.None, CultureInfo.InvariantCulture, out start) || start <= 0) return null;
            TermSession t = new TermSession();
            switch (Str(d, "status"))
            {
                case "busy": case "shell": t.State = "working"; break;   // replying, or a command it started still runs
                case "waiting": t.State = "needs"; break;
                case "idle": t.State = "done"; break;
                default: return null;                                    // an older version, which doesn't say
            }
            t.Pid = pid;
            try { t.StartedUtc = DateTime.FromFileTimeUtc(start); } catch (ArgumentOutOfRangeException) { return null; }
            t.Id = Prefix + pid.ToString(CultureInfo.InvariantCulture) + "-" + start.ToString(CultureInfo.InvariantCulture);
            long at = Num(d, "statusUpdatedAt");
            t.ChangedUtc = at > 0 && at < 4102444800000 ? new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(at) : DateTime.UtcNow;
            string name = Settings.CleanName(Str(d, "name") ?? "");
            if (name.Length == 0) name = Settings.CleanName(Folder(Str(d, "cwd") ?? ""));
            t.Title = name.Length > 0 ? name : "Terminal session";
            return t;
        }

        static string Folder(string path)
        {
            path = path.TrimEnd('\\', '/');
            return path.Substring(path.LastIndexOfAny(new char[] { '\\', '/' }) + 1);
        }
        static string Str(Dictionary<string, object> d, string k) { object v; return d.TryGetValue(k, out v) ? v as string : null; }
        static long Num(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v)) return 0;
            return v is int ? (int)v : v is long ? (long)v : 0;
        }

        // The same process as the one that wrote the file, not a later one that got its number.
        static bool Alive(TermSession t)
        {
            try { using (Process p = Process.GetProcessById(t.Pid)) return Math.Abs((p.StartTime.ToUniversalTime() - t.StartedUtc).TotalSeconds) < 2; }
            catch { return false; }
        }
    }
}
