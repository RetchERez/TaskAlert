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
    static class Transcripts
    {
        // State: working | ended | needs. Background = agents and background commands the session started that
        // haven't reported back yet; while there are any, the session isn't really done.
        public class Info { public string State; public DateTime WriteUtc; public int Background; public string Id; public bool Open, Thinking; }
        class FileState
        {
            public long Len = -1; public DateTime WriteUtc; public string Title, State;
            public DateTime SaidUtc;   // when the newest message was written. Claude touches old logs when it starts, so the file's time can be much newer
            public bool Card;   // a question card is open
            public bool Asks;   // the turn ended with a question for you
            public bool Thinking;   // the newest entry is a message or a result Claude hasn't replied to yet
            public bool Open; public DateTime OpenAt;   // HasOpenStep's answer for the log as written at OpenAt
            public long Offset;   // how far the background scan has read
            public Dictionary<string, DateTime> Started = new Dictionary<string, DateTime>();
            public Dictionary<string, DateTime> Finished = new Dictionary<string, DateTime>();   // id -> when it last reported back
            public Dictionary<string, DateTime> Expires = new Dictionary<string, DateTime>();   // monitors stop on their own
            public HashSet<string> DerivedFrom = new HashSet<string>();   // earlier sessions this one continues (compacted, rewound)
            public string Path;
        }
        static readonly Dictionary<string, FileState> files = new Dictionary<string, FileState>(StringComparer.OrdinalIgnoreCase);
        static List<string> recent = new List<string>();
        static DateTime nextListing = DateTime.MinValue;
        static readonly System.Web.Script.Serialization.JavaScriptSerializer json =
            new System.Web.Script.Serialization.JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        static string Root { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude", "projects"); } }

        // Session title -> what its log says now (the newest file wins if two share a title).
        public static Dictionary<string, Info> Read()
        {
            Dictionary<string, Info> result = new Dictionary<string, Info>();
            try
            {
                if (Scanner.Due(nextListing, 15))
                {
                    nextListing = DateTime.UtcNow.AddSeconds(15);
                    recent = ListRecent();
                }
                // A session that was compacted or rewound goes on in a new log, which names the old one: the old log
                // is a previous session, never a current one, however it ended. A log can name itself in that list,
                // so only another, newer log counts.
                Dictionary<string, DateTime> continued = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                foreach (string path in recent)
                {
                    FileState prior;
                    if (files.TryGetValue(path, out prior)) NoteContinued(continued, prior);
                }
                foreach (string path in recent)
                {
                    FileInfo fi;
                    try { fi = new FileInfo(path); if (!fi.Exists) continue; }
                    catch { continue; }
                    FileState fs;
                    if (!files.TryGetValue(path, out fs)) { fs = new FileState(); fs.Path = path; files[path] = fs; }
                    if (fi.Length != fs.Len || fi.LastWriteTimeUtc != fs.WriteUtc)
                    {
                        // One log that can't be read right now keeps what it said before, is tried again on the next
                        // scan, and doesn't stop the others from being read.
                        try
                        {
                            if (fi.Length < fs.Len) { fs.Offset = 0; fs.Started.Clear(); fs.Finished.Clear(); }   // rewritten
                            ScanBackground(path, fs);
                            Parse(path, fs);
                            fs.Len = fi.Length; fs.WriteUtc = fi.LastWriteTimeUtc;
                        }
                        catch (Exception ex) { Log.Trouble("logs: " + Log.Why(ex)); }
                    }
                    NoteContinued(continued, fs);
                    if (fs.Title == null || fs.State == null) continue;
                    if (IsContinued(continued, fs)) continue;
                    Info prev;
                    if (result.TryGetValue(fs.Title, out prev) && prev.WriteUtc >= fs.WriteUtc) continue;
                    Info i = new Info(); i.State = fs.State; i.WriteUtc = fs.WriteUtc; i.Background = Pending(fs);
                    // Still going and asking you something: that needs you (red, pulsing while the work runs).
                    if (i.State == "ended" && fs.Asks && i.Background > 0) i.State = "needs";
                    // From before Claude was started: that reply and its question card are gone, even if the log doesn't say so
                    // (a crash, a power cut). A question from before you signed in is old news; Claude's own list still counts.
                    DateTime said = fs.SaidUtc == DateTime.MinValue ? fs.WriteUtc : fs.SaidUtc;
                    bool gone = said < RunningSince;
                    if (gone && (i.State == "working" || (i.State == "needs" && (fs.Card || said < SignIn.Utc)))) { i.State = "ended"; }
                    double age = (DateTime.UtcNow - fs.WriteUtc).TotalSeconds;
                    // Quiet for a while: one long step (a build, a test run) writes nothing until it's finished.
                    // Not longer than 15 minutes, and not if Claude was started again since: that step is gone.
                    if (i.State == "working" && age >= 90 && age < 900 && fs.WriteUtc > Scanner.ClaudeStarted)
                    {
                        if (fs.OpenAt != fs.WriteUtc) { fs.Open = HasOpenStep(ReadTail(path, 1024 * 1024).Split('\n')); fs.OpenAt = fs.WriteUtc; }
                        i.Open = fs.Open;
                    }
                    i.Thinking = i.State == "working" && fs.Thinking && age < 900 && fs.WriteUtc > Scanner.ClaudeStarted;
                    result[fs.Title] = i;
                    i.Id = System.IO.Path.GetFileNameWithoutExtension(path);
                }
                foreach (string title in new List<string>(result.Keys))
                {
                    FileState rf;
                    foreach (KeyValuePair<string, FileState> kv in files)
                        if (System.IO.Path.GetFileNameWithoutExtension(kv.Key).Equals(result[title].Id, StringComparison.OrdinalIgnoreCase))
                        { rf = kv.Value; if (IsContinued(continued, rf)) result.Remove(title); break; }
                }
            }
            catch (Exception ex) { Log.Trouble("logs: " + Log.Why(ex)); }
            HashSet<string> names = new HashSet<string>();
            foreach (FileState fs in files.Values) if (!string.IsNullOrEmpty(fs.Title)) names.Add(fs.Title);
            Titles = names;
            return result;
        }

        // Nothing that started before this can still be running: Claude's own start, or when you signed in.
        static DateTime RunningSince { get { return Scanner.ClaudeStarted > SignIn.Utc ? Scanner.ClaudeStarted : SignIn.Utc; } }

        // The names of all sessions whose logs were read.
        public static volatile HashSet<string> Titles = new HashSet<string>();

        // Logs written in the last 12 hours, and any that still waits for your answer, however long ago it asked.
        static List<string> ListRecent()
        {
            List<string> list = new List<string>();
            if (!Directory.Exists(Root)) return list;
            foreach (string dir in Directory.GetDirectories(Root))
            {
                try
                {
                    foreach (string f in Directory.GetFiles(dir, "*.jsonl"))
                    {
                        FileState fs;
                        if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(f)).TotalHours < 12 || (files.TryGetValue(f, out fs) && fs.State == "needs")) list.Add(f);
                    }
                }
                catch (Exception ex) { Log.Trouble("logs: " + Log.Why(ex)); }   // one folder that can't be read
            }
            return list;
        }

        static string IdOf(FileState fs) { return fs.Path == null ? "" : System.IO.Path.GetFileNameWithoutExtension(fs.Path); }

        // id -> when the newest log that continues it was written (a log naming itself doesn't count)
        static void NoteContinued(Dictionary<string, DateTime> continued, FileState fs)
        {
            string own = IdOf(fs);
            foreach (string id in fs.DerivedFrom)
            {
                if (id.Equals(own, StringComparison.OrdinalIgnoreCase)) continue;
                DateTime at;
                if (!continued.TryGetValue(id, out at) || fs.WriteUtc > at) continued[id] = fs.WriteUtc;
            }
        }

        // Continued by another log written after this one: an earlier session.
        static bool IsContinued(Dictionary<string, DateTime> continued, FileState fs)
        {
            DateTime at;
            return continued.TryGetValue(IdOf(fs), out at) && at >= fs.WriteUtc;
        }

        // Reads the end of the file and walks back to the newest line that says whether a turn is running, has ended,
        // or is waiting on a question. The last 128 KB nearly always say it; if not, it looks further back. (Pictures
        // and copies of the conversation make single lines of several MB.)
        static readonly int[] tails = { 128 << 10, 1 << 20, 16 << 20 };
        static void Parse(string path, FileState fs)
        {
            string state = null;
            DateTime said = DateTime.MinValue;
            bool thinking = false;
            int ask = 0;
            foreach (int max in tails)
            {
                bool whole;
                string[] lines = ReadTail(path, max, out whole).Split('\n');
                int stateLine = -1;
                for (int i = lines.Length - 1; i >= 0 && state == null; i--)
                {
                    string line = lines[i];
                    if (line.Length < 2 || line[0] != '{' || IsCopy(line)) continue;
                    if (line.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) < 0 && line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) < 0
                        && line.IndexOf("stop_hook_summary", StringComparison.Ordinal) < 0) continue;
                    Dictionary<string, object> d;
                    try { d = json.DeserializeObject(line) as Dictionary<string, object>; } catch { continue; }
                    if (d == null) continue;
                    object side; if (d.TryGetValue("isSidechain", out side) && side is bool && (bool)side) continue;   // a helper agent's step
                    string type = Str(d, "type");
                    state = StateOf(type, d);
                    if (state != null) { stateLine = i; said = TimeOf(d); thinking = type == "user" && state == "working"; }
                }
                // A reply that ended with a question still needs you, even after Claude's sidebar stops saying "Awaiting
                // input" because you looked at it. While it replies to its agents and jobs reporting back, a question it
                // asked you is still open.
                ask = stateLine >= 0 && (state == "ended" || state == "working") ? EndedWithAsk(lines, state == "ended" ? stateLine : lines.Length) : 0;
                if (whole || (state != null && (ask >= 0 || max >= 1 << 20))) break;
                if (max != tails[tails.Length - 1]) state = null;
            }
            if (state == null) return;
            fs.SaidUtc = said;
            fs.Card = state == "needs";
            fs.Asks = ask == 1;
            fs.Thinking = thinking && ask <= 0;
            fs.State = ask > 0 ? "needs" : state;   // a question waits for your answer: red until you reply
        }

        static DateTime TimeOf(Dictionary<string, object> d)
        {
            DateTime t;
            return DateTime.TryParse(Str(d, "timestamp"), System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out t) ? t : DateTime.MinValue;
        }

        static readonly System.Text.RegularExpressions.Regex rxStep = new System.Text.RegularExpressions.Regex("\"type\":\"tool_use\",\"id\":\"([^\"]+)\"");
        static readonly System.Text.RegularExpressions.Regex rxResult = new System.Text.RegularExpressions.Regex("\"tool_use_id\":\"([^\"]+)\"");

        // Since your last message, was a step started that has no result yet?
        static bool HasOpenStep(string[] lines)
        {
            HashSet<string> results = new HashSet<string>();
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                string line = lines[i];
                if (line.Length < 2 || line[0] != '{' || IsCopy(line) || line.IndexOf("\"isSidechain\":true", StringComparison.Ordinal) >= 0) continue;
                if (line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) >= 0)
                {
                    bool any = false;
                    foreach (System.Text.RegularExpressions.Match m in rxResult.Matches(line)) { results.Add(m.Groups[1].Value); any = true; }
                    if (!any && !IsNotice(line)) return false;   // your message: steps before it are over
                }
                else if (line.IndexOf("\"type\":\"assistant\"", StringComparison.Ordinal) >= 0)
                    foreach (System.Text.RegularExpressions.Match m in rxStep.Matches(line))
                        if (!results.Contains(m.Groups[1].Value)) return true;
            }
            return false;
        }

        // Within the turn that just ended (back to your last message), did a wrap-up ask you something?
        // 0 = no question, 1 = a question, 2 = a blocking question ("blocked": true), -1 = these lines don't go back far enough.
        static int EndedWithAsk(string[] lines, int from)
        {
            for (int i = from - 1, seen = 0; seen < 400; i--, seen++)
            {
                if (i < 0) return -1;
                string line = lines[i];
                if (line.Length < 2 || line[0] != '{' || IsCopy(line)) continue;
                bool userPrompt = line.IndexOf("\"type\":\"user\"", StringComparison.Ordinal) >= 0 && line.IndexOf("tool_result", StringComparison.Ordinal) < 0
                    && !IsNotice(line);   // agents and jobs reporting back aren't your answer
                if (userPrompt) return 0;   // reached your message: no question in this turn
                if (line.IndexOf("mcp__ccd_turn__wrap_up", StringComparison.Ordinal) < 0) continue;
                try
                {
                    Dictionary<string, object> d = json.DeserializeObject(line) as Dictionary<string, object>;
                    Dictionary<string, object> msg = d != null && d.ContainsKey("message") ? d["message"] as Dictionary<string, object> : null;
                    object[] content = msg != null && msg.ContainsKey("content") ? msg["content"] as object[] : null;
                    if (content == null) continue;
                    foreach (object c in content)
                    {
                        Dictionary<string, object> part = c as Dictionary<string, object>;
                        if (part == null || Str(part, "name") != "mcp__ccd_turn__wrap_up") continue;
                        Dictionary<string, object> input = part.ContainsKey("input") ? part["input"] as Dictionary<string, object> : null;
                        if (input == null) return 0;
                        object b;
                        if (input.TryGetValue("blocked", out b) && b is bool && (bool)b) return 2;
                        string q = Str(input, "ask");
                        return string.IsNullOrEmpty(q) ? 0 : 1;
                    }
                }
                catch { }
            }
            return 0;
        }

        // "api-request-blob" entries are copies of the whole conversation (megabytes, with every old question
        // in them): never read them as the conversation's state.
        static bool IsCopy(string line)
        {
            return line.StartsWith("{\"type\":\"api-request-blob\"", StringComparison.Ordinal);
        }

        // Messages the app adds on its own (agents and jobs reporting back, messages from other sessions).
        static bool IsNotice(string line)
        {
            return line.IndexOf("\"content\":\"<task-notification>", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"content\":\"<agent-message", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"content\":\"<side-sessions-event", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"content\":\"[SYSTEM NOTIFICATION", StringComparison.Ordinal) >= 0
                || line.IndexOf("\"isMeta\":true", StringComparison.Ordinal) >= 0;
        }

        // Old title -> new title, for sessions renamed since the last time the tray asked.
        static readonly Dictionary<string, string> renames = new Dictionary<string, string>();
        public static Dictionary<string, string> TakeRenames()
        {
            lock (renames) { Dictionary<string, string> r = new Dictionary<string, string>(renames); renames.Clear(); return r; }
        }

        static string StateOf(string type, Dictionary<string, object> d)
        {
            if (type == "system") return Str(d, "subtype") == "stop_hook_summary" ? "ended" : null;
            Dictionary<string, object> msg = d.ContainsKey("message") ? d["message"] as Dictionary<string, object> : null;
            if (msg == null) return null;
            if (type == "assistant")
            {
                string stop = Str(msg, "stop_reason");
                if (stop == "end_turn") return "ended";
                object[] content = msg.ContainsKey("content") ? msg["content"] as object[] : null;
                bool step = false;
                if (content != null)
                    foreach (object c in content)
                    {
                        Dictionary<string, object> part = c as Dictionary<string, object>;
                        if (part != null && Str(part, "type") == "tool_use" && Str(part, "name") == "AskUserQuestion") return "needs";
                        if (part != null && Str(part, "type") == "tool_use") step = true;
                    }
                // An error or a usage limit ends a reply this way; nothing more comes until you write again.
                if (!step && (stop == "stop_sequence" || stop == "refusal")) return "ended";
                return "working";
            }
            if (type == "user")
            {
                object content = msg.ContainsKey("content") ? msg["content"] : null;
                string text = content as string;
                if (text == null && content is object[])
                    foreach (object c in (object[])content)
                    {
                        Dictionary<string, object> part = c as Dictionary<string, object>;
                        if (part != null && Str(part, "type") == "text") { text = Str(part, "text"); break; }
                    }
                if (text != null && text.StartsWith("[Request interrupted", StringComparison.Ordinal)) return "ended";
                return "working";
            }
            return null;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) ? v as string : null;
        }

        static string ReadTail(string path, int max) { bool whole; return ReadTail(path, max, out whole); }
        static string ReadTail(string path, int max, out bool whole)
        {
            using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                long start = Math.Max(0, f.Length - max);
                whole = start == 0;
                f.Seek(start, SeekOrigin.Begin);
                byte[] buf = new byte[f.Length - start];
                int got = 0;
                while (got < buf.Length) { int n = f.Read(buf, got, buf.Length - got); if (n <= 0) break; got += n; }
                string s = Encoding.UTF8.GetString(buf, 0, got);
                if (start > 0) { int nl = s.IndexOf('\n'); s = nl >= 0 ? s.Substring(nl + 1) : ""; }   // drop the cut-off first line
                return s;
            }
        }

        // Background work: Claude Code writes these exact tool results when an agent or command starts in the
        // background, and a <task-notification> with the same ID when it finishes. Only results that *start* with
        // the launch text count, so the same words quoted inside a conversation can't fake a launch.
        static readonly System.Text.RegularExpressions.Regex rxCommand = new System.Text.RegularExpressions.Regex(
            "\"content\":\"Command (?:running in background with ID: |was moved to the background \\(ID: )([A-Za-z0-9_-]+)");
        static readonly System.Text.RegularExpressions.Regex rxAgent = new System.Text.RegularExpressions.Regex(
            "\"text\":\"Async agent launched successfully\\.(?:[^\"\\\\]|\\\\.)*?agentId: ([A-Za-z0-9_-]+)");
        static readonly System.Text.RegularExpressions.Regex rxMonitor = new System.Text.RegularExpressions.Regex(
            "\"content\":\"Monitor started \\(task ([A-Za-z0-9_-]+)(?:, expires in (\\d+)(s|m|h))?");
        // A notification only means "finished" when it has a <status>: a Monitor sends one without a status for
        // every event it sees, and keeps running.
        static readonly System.Text.RegularExpressions.Regex rxNote = new System.Text.RegularExpressions.Regex(
            "<task-notification>(.*?)(?:</task-notification>|$)");
        static readonly System.Text.RegularExpressions.Regex rxTaskId = new System.Text.RegularExpressions.Regex(
            "<task-id>([A-Za-z0-9_-]+)</task-id>");
        // A message to an agent that already finished wakes it up again.
        static readonly System.Text.RegularExpressions.Regex rxResume = new System.Text.RegularExpressions.Regex(
            "\\\\\"message\\\\\":\\\\\"(?:Resuming agent |Message queued for delivery to )([A-Za-z0-9_-]+)");
        static readonly System.Text.RegularExpressions.Regex rxResumedId = new System.Text.RegularExpressions.Regex(
            "\\\\\"resumedAgentId\\\\\":\\\\\"([A-Za-z0-9_-]+)");
        static readonly System.Text.RegularExpressions.Regex rxStopped = new System.Text.RegularExpressions.Regex(
            "Successfully stopped task: ([A-Za-z0-9_-]+)");
        static readonly System.Text.RegularExpressions.Regex rxSessionId = new System.Text.RegularExpressions.Regex(
            "\"id\":\"([0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})\"");
        static readonly System.Text.RegularExpressions.Regex rxTime = new System.Text.RegularExpressions.Regex(
            "\"timestamp\":\"([^\"]+)\"");

        static readonly byte[] copyPrefix = Encoding.ASCII.GetBytes("{\"type\":\"api-request-blob\"");

        static bool StartsWithCopy(byte[] b, int off, int len)
        {
            if (len < copyPrefix.Length) return false;
            for (int i = 0; i < copyPrefix.Length; i++) if (b[off + i] != copyPrefix[i]) return false;
            return true;
        }

        // Finds out if a line holds any of a few markers without looking at every byte: it checks the last two bytes of
        // where a marker could be, and jumps ahead as far as those two allow (Wu and Manber's search). Reading the logs
        // the first time after a start is mostly this, over gigabytes.
        sealed class Finder
        {
            readonly byte[][] words;
            readonly byte[] jump = new byte[65536];
            readonly int min = int.MaxValue;

            public Finder(params string[] markers)
            {
                words = new byte[markers.Length][];
                for (int i = 0; i < markers.Length; i++) { words[i] = Encoding.ASCII.GetBytes(markers[i]); min = Math.Min(min, words[i].Length); }
                for (int i = 0; i < jump.Length; i++) jump[i] = (byte)(min - 1);
                foreach (byte[] w in words)
                    for (int i = 1; i < min; i++)
                    {
                        int pair = w[i - 1] << 8 | w[i];
                        jump[pair] = (byte)Math.Min(jump[pair], min - 1 - i);
                    }
            }

            public bool In(byte[] b, int off, int len)
            {
                int end = off + len;
                for (int i = off + min - 1; i < end; )
                {
                    int skip = jump[b[i - 1] << 8 | b[i]];
                    if (skip > 0) { i += skip; continue; }
                    int at = i - min + 1;
                    foreach (byte[] w in words)
                    {
                        if (at + w.Length > end) continue;
                        int k = 0;
                        while (k < w.Length && b[at + k] == w[k]) k++;
                        if (k == w.Length) return true;
                    }
                    i++;
                }
                return false;
            }
        }

        static readonly string[] launchMarks = { "in background with ID: ", "moved to the background (ID: ", "Async agent launched successfully",
            "Monitor started (task ", "Resuming agent ", "Message queued for delivery to ", "resumedAgentId" };
        static readonly string[] doneMarks = { "<task-id>", "stopped task: " };
        const string derivedMark = "\"type\":\"derived-from\"", titleMark = "\"custom-title\"";
        static readonly Finder jobMarks = new Finder(new List<string>(launchMarks).Concat(doneMarks).Concat(new string[] { derivedMark, titleMark }).ToArray());

        static bool HasAny(string line, string[] marks)
        {
            foreach (string m in marks) if (line.IndexOf(m, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        // The complete lines from where the file was read up to last time that hold one of the markers, a few MB at a time. Session logs can
        // reach hundreds of MB; reading them whole took that much memory. Copies of the whole conversation
        // ("api-request-blob" lines) and huge lines are skipped without being decoded.
        static IEnumerable<string> NewLines(FileStream f, FileState fs)
        {
            byte[] chunk = new byte[4 << 20];
            MemoryStream carry = new MemoryStream();
            bool skipping = false;
            long pos = fs.Offset;
            int n;
            while ((n = f.Read(chunk, 0, chunk.Length)) > 0)
            {
                int start = 0;
                for (int i = Array.IndexOf(chunk, (byte)'\n', 0, n); i >= 0; i = Array.IndexOf(chunk, (byte)'\n', i + 1, n - i - 1))
                {
                    string line = null;
                    if (!skipping)
                    {
                        if (carry.Length == 0)
                        {
                            if (!StartsWithCopy(chunk, start, i - start) && jobMarks.In(chunk, start, i - start)) line = Encoding.UTF8.GetString(chunk, start, i - start);
                        }
                        else
                        {
                            carry.Write(chunk, start, i - start);
                            if (!StartsWithCopy(carry.GetBuffer(), 0, (int)carry.Length) && jobMarks.In(carry.GetBuffer(), 0, (int)carry.Length)) line = Encoding.UTF8.GetString(carry.GetBuffer(), 0, (int)carry.Length);
                        }
                    }
                    carry.SetLength(0); skipping = false;
                    start = i + 1;
                    fs.Offset = pos + start;   // only complete lines count as read
                    if (line != null) yield return line;
                }
                if (!skipping && start < n)
                {
                    carry.Write(chunk, start, n - start);
                    if (StartsWithCopy(carry.GetBuffer(), 0, (int)carry.Length) || carry.Length > (16 << 20)) { skipping = true; carry.SetLength(0); }
                }
                pos += n;
            }
        }

        // Reads only what was added since last time (the whole file the first time): jobs, and the session's name.
        static void ScanBackground(string path, FileState fs)
        {
            string before = fs.Title;
            try
            {
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (fs.Offset > f.Length) fs.Offset = 0;
                    f.Seek(fs.Offset, SeekOrigin.Begin);
                    foreach (string line in NewLines(f, fs))
                    {
                        int named = line.IndexOf(titleMark, StringComparison.Ordinal);
                        if (named >= 0 && named < 200) fs.Title = TitleIn(line) ?? fs.Title;   // the newest one counts
                        if (line.IndexOf(derivedMark, StringComparison.Ordinal) >= 0)
                            foreach (System.Text.RegularExpressions.Match m in rxSessionId.Matches(line)) fs.DerivedFrom.Add(m.Groups[1].Value);
                        bool launch = HasAny(line, launchMarks), done = HasAny(line, doneMarks);
                        if (!launch && !done) continue;
                        // Only dated entries count: some entries (like "api-request-blob") are undated copies of the
                        // whole conversation, and every old launch in them would look new.
                        System.Text.RegularExpressions.Match t = rxTime.Match(line);
                        DateTime when;
                        if (!t.Success || !DateTime.TryParse(t.Groups[1].Value, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out when)) continue;
                        if (launch)
                        {
                            foreach (System.Text.RegularExpressions.Match m in rxCommand.Matches(line)) fs.Started[m.Groups[1].Value] = when;
                            foreach (System.Text.RegularExpressions.Match m in rxAgent.Matches(line)) fs.Started[m.Groups[1].Value] = when;
                            // Waking an agent names it by its full ID, or only by the first few characters ("Resuming agent
                            // a84d0da") with the full one in "resumedAgentId".
                            // Only agents it started: text a tool returns could say anything.
                            foreach (System.Text.RegularExpressions.Match m in rxResumedId.Matches(line)) if (fs.Started.ContainsKey(m.Groups[1].Value)) fs.Started[m.Groups[1].Value] = when;
                            foreach (System.Text.RegularExpressions.Match m in rxResume.Matches(line))
                            {
                                string id = m.Groups[1].Value;
                                if (!fs.Started.ContainsKey(id))
                                    foreach (string k in new List<string>(fs.Started.Keys))
                                        if (id.Length >= 6 && k.StartsWith(id, StringComparison.Ordinal)) { id = k; break; }
                                if (fs.Started.ContainsKey(id)) fs.Started[id] = when;   // only agents it started
                            }
                            foreach (System.Text.RegularExpressions.Match m in rxMonitor.Matches(line))
                            {
                                fs.Started[m.Groups[1].Value] = when;
                                if (m.Groups[2].Success)
                                {
                                    double n = Math.Min(1e6, double.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture));
                                    string u = m.Groups[3].Value;
                                    fs.Expires[m.Groups[1].Value] = when.AddSeconds(u == "h" ? n * 3600 : u == "m" ? n * 60 : n);
                                }
                            }
                        }
                        if (done)
                        {
                            foreach (System.Text.RegularExpressions.Match note in rxNote.Matches(line))
                                // An agent that stopped while its own background work runs isn't finished either.
                                if (note.Groups[1].Value.IndexOf("<status>", StringComparison.Ordinal) >= 0
                                    && note.Groups[1].Value.IndexOf("waiting on its own background work", StringComparison.Ordinal) < 0)
                                    foreach (System.Text.RegularExpressions.Match m in rxTaskId.Matches(note.Groups[1].Value))
                                        fs.Finished[m.Groups[1].Value] = when;
                            foreach (System.Text.RegularExpressions.Match m in rxStopped.Matches(line)) fs.Finished[m.Groups[1].Value] = when;
                        }
                    }
                }
            }
            finally
            {
                if (before != null && fs.Title != before)
                    lock (renames) renames[before] = fs.Title;   // renamed: its pet keeps going under the new name
            }
        }

        // The session's name, from a line that sets it.
        static string TitleIn(string line)
        {
            try
            {
                Dictionary<string, object> d = json.DeserializeObject(line) as Dictionary<string, object>;
                if (d == null || Str(d, "type") != "custom-title") return null;
                string t = Settings.CleanName(Str(d, "customTitle"));
                return string.IsNullOrEmpty(t) ? null : t;
            }
            catch { return null; }
        }

        // Started but not finished, ignoring anything started over 6 hours ago (lost when a session was closed).
        // Each agent writes its own log (<session>\subagents\agent-<id>.jsonl) while it works. One that hasn't
        // written for 15 minutes isn't running, whatever the session's log last said (a stopped agent that was
        // sent a message afterwards never reports back). Background commands and watches have no such log.
        static bool AgentIdle(FileState fs, string id)
        {
            if (fs.Path == null) return false;
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(fs.Path), System.IO.Path.GetFileNameWithoutExtension(fs.Path), "subagents");
                FileInfo a = new FileInfo(System.IO.Path.Combine(dir, "agent-" + id + ".jsonl"));
                return a.Exists && (DateTime.UtcNow - a.LastWriteTimeUtc).TotalMinutes > 15;
            }
            catch { return false; }
        }

        static int Pending(FileState fs)
        {
            int n = 0;
            DateTime since = RunningSince;
            foreach (KeyValuePair<string, DateTime> kv in fs.Started)
            {
                if (kv.Value < since) continue;   // ended with the Claude it ran in
                DateTime until;
                if (fs.Expires.TryGetValue(kv.Key, out until) && DateTime.UtcNow > until) continue;   // the watch ran out
                DateTime done;
                bool finished = fs.Finished.TryGetValue(kv.Key, out done) && done >= kv.Value;   // reported back after its last start
                if (!finished && (DateTime.UtcNow - kv.Value).TotalHours < 6 && !AgentIdle(fs, kv.Key)) n++;
            }
            return n;
        }

        // Applies the logs to the sessions read from Claude's sidebar (title -> state). With no sidebar to go on
        // (Claude closed to the tray, minimized before its list was ever read, or on its Chat tab), rows is
        // null and the logs alone decide, for sessions in "known" (the ones that already have pets) or running.
        // "stale": Claude's window isn't up to date (minimized, or no list in view), so only the logs know if it's busy.
        public static void Merge(Dictionary<string, SessionInfo> sessions, Dictionary<string, Info> logs, ScanResult rows, ICollection<string> known, bool stale)
        {
            foreach (KeyValuePair<string, Info> kv in logs)
            {
                string title = kv.Key; Info info = kv.Value;
                string row = null;
                if (rows != null)
                {
                    row = rows.RowOf(title);
                    if (row == null) continue;   // not in Claude's session list
                }
                else row = title;
                SessionInfo si;
                sessions.TryGetValue(title, out si);
                // Color = where the conversation stands; Background (agents / jobs still running) makes it pulse.
                if (si != null && si.State == "needs") { si.Background = info.Background; continue; }   // Claude's red wins
                bool runningTurn = info.State == "working" && (info.Open || (stale && info.Thinking) || (DateTime.UtcNow - info.WriteUtc).TotalSeconds < 90);
                string want;
                if (info.State == "needs") want = "needs";
                else if (runningTurn || info.Background > 0) want = "working";   // replying, or its agents / jobs still run
                else if (info.State == "ended") want = "idle";   // absolutely done: green now
                else continue;   // an old "working" with no fresh writes: let Claude's sidebar decide
                if (want == "idle")
                {
                    if (si != null) { if (si.State == "working") si.State = "idle"; si.Background = info.Background; continue; }
                    // Not among the sidebar's busy sessions: only needs an entry if jobs still run, or (logs only)
                    // to refresh a pet that already exists.
                    if (info.Background == 0 && (rows != null || known == null || !known.Contains(title))) continue;
                }
                if (si == null) { si = new SessionInfo(); si.Title = title; si.Row = row; sessions[title] = si; }
                si.State = want;
                si.Background = info.Background;
                si.LogUtc = info.WriteUtc;
            }
        }
    }

    // Two short, soft chimes made in code (no sound files): a rising two-note "done" and a brighter
    // double "needs you". Sine tones with a quick fade-in and a gentle fade-out, at moderate volume.
}
