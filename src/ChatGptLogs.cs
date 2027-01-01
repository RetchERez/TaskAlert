using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace TaskAlert
{
    // One ChatGPT task, as its log says it stands now, or an ordinary chat (see ChatGptWindow.cs).
    public class GptTask
    {
        public string Id = "", Title = "", State = "";   // working | needs | done
        public int Background;       // helpers and commands still running
        public DateTime LastUtc;     // the newest entry in its log
        public DateTime EndedUtc;    // when the last reply ended
        // Ordinary chats only:
        public bool Chat, Looked;    // Looked: ChatGPT doesn't call it unread
        public string OldId;         // its number before it was renamed
    }

    // One log file (rollout-*.jsonl): one task, or one helper that a task started. Only a few kinds of entries matter:
    //   task_started / task_complete / turn_aborted   a reply starts or ends
    //   request_user_input(_async) and its answer      a question card opens or closes
    //   "session_id" in a command's result             the command is still running
    //   item_completed CommandExecution                that command ended (process_id is the same number)
    // Everything else, such as what was said, is passed over.
    class GptLog
    {
        public readonly string Path;
        public string Id, Parent;
        public bool Own;                 // a task from the app itself, not a helper or another tool's
        public bool Replying, Asks;      // Asks: the last reply ended with a question
        public DateTime LastUtc, StartedUtc, EndedUtc;
        public bool SawTurn;
        class Card { public HashSet<int> Open; public DateTime AskedUtc; }   // Open: its unanswered questions
        readonly Dictionary<string, Card> cards = new Dictionary<string, Card>();
        readonly HashSet<string> cardCalls = new HashSet<string>();   // cards that stay open until their own result arrives
        public readonly Dictionary<string, DateTime> Running = new Dictionary<string, DateTime>();
        readonly HashSet<string> ended = new HashSet<string>();

        // A question nobody answered for a day isn't waiting for you any more.
        static readonly TimeSpan OldQuestion = TimeSpan.FromHours(24);
        const int MaxCommands = 200, MaxLine = 1 << 20, FirstRead = 1 << 20, MaxBack = 1 << 26;
        static readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = MaxLine, RecursionLimit = 40 };
        long offset = -1, lastLength = -1;
        readonly MemoryStream rest = new MemoryStream();   // the start of an entry that isn't finished yet
        bool skipping, sawStart;
        DateTime firstUtc;               // the oldest entry read

        public GptLog(string path) { Path = path; }

        void Clear()
        {
            Replying = Asks = SawTurn = sawStart = skipping = false;
            LastUtc = StartedUtc = EndedUtc = firstUtc = DateTime.MinValue;
            cards.Clear(); cardCalls.Clear(); Running.Clear(); ended.Clear(); rest.SetLength(0);
        }

        // Is a question card open?
        // One that its reply waits for goes when ChatGPT closes or crashes; the others stand on their own.
        public bool HasCard(DateTime now, DateTime appStarted)
        {
            foreach (KeyValuePair<string, Card> c in cards)
                if (now - c.Value.AskedUtc < OldQuestion && !(cardCalls.Contains(c.Key) && c.Value.AskedUtc <= appStarted)) return true;
            return false;
        }
        // Did the last reply end with a question that's still waiting?
        public bool AskedAtEnd(DateTime now) { return Asks && !Replying && now - EndedUtc < OldQuestion; }

        // Reads what was added since last time. False: the file can't be read right now (what it said before still stands).
        public bool Update(DateTime now)
        {
            try
            {
                if (new FileInfo(Path).Length == lastLength) return true;   // much quicker than opening it
                using (FileStream f = new FileStream(Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    long end = f.Length;
                    if (end == offset) { lastLength = end; return true; }
                    if (offset > end) { offset = -1; Id = null; }   // rewritten
                    if (offset >= 0) { ReadPart(f, offset, end); lastLength = offset; return true; }
                    if (Id == null) { ReadHead(f); if (Id == null) { lastLength = end; return true; } }
                    // The first time: the newest megabyte says how things stand. Without the reply's start in it, go further back:
                    // commands left running are listed after it. A card can be older still, but not older than a day.
                    for (long back = FirstRead; ; back *= 4)
                    {
                        Clear();
                        long from = Math.Max(0, end - back);
                        skipping = from > 0;
                        ReadPart(f, from, end);
                        if (from == 0) break;
                        if (now - LastUtc >= OldQuestion ? SawTurn : sawStart && (!Own || now - firstUtc >= OldQuestion)) break;
                        if (back < MaxBack) continue;
                        // Nothing but one very long reply: it hasn't ended, or that would be in here.
                        if (!SawTurn && LastUtc != DateTime.MinValue) Replying = SawTurn = true;
                        break;
                    }
                    offset = lastLength = end;
                    return true;
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            finally { if (rest.Length == 0 && rest.Capacity > 65536) rest.Capacity = 0; }   // a long line's room isn't kept
            if (offset < 0) Clear();   // half a first read says nothing
            return false;
        }

        // The first line says which task this is.
        void ReadHead(FileStream f)
        {
            byte[] buf = new byte[MaxLine];
            int got = 0, n;
            f.Position = 0;
            while (got < buf.Length && Array.IndexOf(buf, (byte)'\n', 0, got) < 0 && (n = f.Read(buf, got, Math.Min(65536, buf.Length - got))) > 0) got += n;
            int nl = Array.IndexOf(buf, (byte)'\n', 0, got);
            if (nl < 0) return;
            IDictionary<string, object> p = Map(Parse(Encoding.UTF8.GetString(buf, 0, nl).TrimStart('\uFEFF')), "payload");
            string id = Text(p, "id");
            if (!IsId(id)) return;
            Id = id;
            Parent = Text(p, "parent_thread_id");
            if (Parent == id || !IsId(Parent)) Parent = null;
            Own = Parent == null && Text(p, "source") == "vscode";
        }

        void ReadPart(FileStream f, long from, long end)
        {
            byte[] buf = new byte[65536];
            f.Position = from;
            while (from < end)
            {
                int got = f.Read(buf, 0, (int)Math.Min(buf.Length, end - from));
                if (got <= 0) break;
                from += got;
                for (int at = 0; at < got;)
                {
                    int nl = Array.IndexOf(buf, (byte)'\n', at, got - at), stop = nl < 0 ? got : nl;
                    if (!skipping)
                    {
                        if (rest.Length + stop - at > MaxLine) { skipping = true; rest.SetLength(0); }   // only pictures are this big
                        else rest.Write(buf, at, stop - at);
                    }
                    if (nl < 0) break;
                    if (!skipping && rest.Length > 0) Entry(Encoding.UTF8.GetString(rest.GetBuffer(), 0, (int)rest.Length));
                    skipping = false; rest.SetLength(0);
                    at = nl + 1;
                }
                if (offset >= 0) offset = from;   // if the next piece can't be read, go on from here
            }
        }

        static bool Has(string s, string what) { return s.IndexOf(what, StringComparison.Ordinal) >= 0; }

        // Most entries are passed over without being taken apart: they say nothing about where the task stands.
        static bool Matters(string line)
        {
            string head = line.Length > 400 ? line.Substring(0, 400) : line;
            if (Has(head, "\"type\":\"event_msg\""))
                return Has(head, "\"task_started\"") || Has(head, "\"task_complete\"") || Has(head, "\"turn_aborted\"") ||
                    (Has(head, "\"item_completed\"") && (Has(line, "\"CommandExecution\"") || Has(line, "\"UserMessage\"")));
            if (!Has(head, "\"type\":\"response_item\"")) return false;
            if (Has(head, "_output\"")) return Has(line, "session_id") || Has(line, "exit_code") || Has(line, "call_id");
            if (Has(head, "\"function_call\"")) return Has(line, "request_user_input");
            return Has(head, "\"message\"") && Has(line, "send_user_message_question_reply");
        }

        void Entry(string line)
        {
            // Every entry starts with its time.
            const string stamp = "{\"timestamp\":\"";
            if (line.StartsWith(stamp, StringComparison.Ordinal))
            {
                int q = line.IndexOf('"', stamp.Length);
                DateTime t;
                if (q > 0 && q < 60 && DateTime.TryParse(line.Substring(stamp.Length, q - stamp.Length), CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t) && t > LastUtc) LastUtc = t;
                if (firstUtc == DateTime.MinValue) firstUtc = LastUtc;
            }
            if (!Matters(line)) return;
            IDictionary<string, object> r = Parse(line), p = Map(r, "payload");
            string kind = Text(p, "type");
            if (kind == null) return;
            switch (kind)
            {
                case "task_started":
                    Replying = SawTurn = sawStart = true; Asks = false; StartedUtc = LastUtc;
                    DropOld();
                    ended.Clear();   // the numbers of ended commands are used again
                    break;
                case "task_complete":
                    Replying = false; SawTurn = true; EndedUtc = LastUtc;
                    Asks = EndsWithQuestion(Text(p, "last_agent_message"));
                    break;
                case "turn_aborted":
                    // Stopped: a card that was still open is gone with it.
                    Replying = Asks = false; SawTurn = true; EndedUtc = LastUtc;
                    cards.Clear(); cardCalls.Clear();
                    break;
                case "item_completed":
                    IDictionary<string, object> item = Map(p, "item");
                    string type = Text(item, "type");
                    if (type == "CommandExecution") End(Text(item, "process_id"));
                    else if (type == "UserMessage")
                    {
                        Asks = false;
                        // You wrote something else instead of answering the card.
                        if (cards.Count > 0 && !IsAnswer(item)) { cards.Clear(); cardCalls.Clear(); }
                    }
                    break;
                case "function_call":
                    string name = Text(p, "name");
                    if (name == "request_user_input_async" || name == "request_user_input") Ask(p, name);
                    break;
                case "function_call_output":
                case "custom_tool_call_output":
                    string call = Text(p, "call_id");
                    if (call != null && cardCalls.Remove(call)) cards.Remove(call);
                    object o;
                    if (p.TryGetValue("output", out o)) Output(o);
                    break;
                case "message":
                    Answers(p);
                    break;
            }
        }

        // ---- Commands ----
        // What an earlier reply left running isn't counted any more (see GptLogs.Commands).
        void DropOld()
        {
            foreach (string k in new List<string>(Running.Keys)) if (Running[k] < StartedUtc) Running.Remove(k);
        }

        void End(string process)
        {
            if (string.IsNullOrEmpty(process) || process.Length > 20) return;
            Running.Remove(process);
            if (ended.Count > 5000) ended.Clear();
            ended.Add(process);
        }

        // A result is a list of texts: first how it went, then what came back. A command that goes on in the background is
        // one whole text of JSON with its session_id, alone or inside a list or object. The same thing on a line among
        // others is only something a command printed or a page said.
        void Output(object o)
        {
            object[] parts = o as object[];
            if (parts == null) return;
            for (int i = 1; i < parts.Length; i++)
            {
                string text = Text(parts[i] as IDictionary<string, object>, "text");
                if (text != null && Has(text, "\"chunk_id\"")) Find(Read(text), 0);
            }
        }

        void Find(object x, int depth)
        {
            if (depth > 6) return;
            object[] list = x as object[];
            if (list != null) { foreach (object y in list) Find(y, depth + 1); return; }
            IDictionary<string, object> d = x as IDictionary<string, object>;
            if (d == null) return;
            object id, code;
            if (d.ContainsKey("chunk_id") && d.ContainsKey("wall_time_seconds"))
            {
                if (!d.ContainsKey("original_token_count") || !d.ContainsKey("output")) return;
                if (!d.TryGetValue("session_id", out id) || !(id is int) || (int)id <= 0) return;
                string key = ((int)id).ToString(CultureInfo.InvariantCulture);
                if (d.TryGetValue("exit_code", out code) && code != null) End(key);
                else if (!ended.Contains(key) && (Running.Count < MaxCommands || Running.ContainsKey(key))) Running[key] = LastUtc;
                return;
            }
            foreach (object y in d.Values) if (!(y is string)) Find(y, depth + 1);
        }

        // ---- Question cards ----
        void Ask(IDictionary<string, object> p, string name)
        {
            string call = Text(p, "call_id");
            if (!IsId(call) || cards.Count > 50) return;
            object[] list = List(Read(Text(p, "arguments")) as IDictionary<string, object>, "questions");
            HashSet<int> open = new HashSet<int>();
            for (int i = 0; i < Math.Max(1, list == null ? 1 : Math.Min(list.Length, 20)); i++) open.Add(i);
            cards[call] = new Card { Open = open, AskedUtc = LastUtc };
            if (name == "request_user_input") cardCalls.Add(call);
        }

        const string AnswerStart = "<send_user_message_question_reply>", AnswerEnd = "</send_user_message_question_reply>";

        static bool IsAnswer(IDictionary<string, object> item)
        {
            object[] parts = List(item, "content");
            if (parts != null) foreach (object x in parts)
                {
                    string t = Text(x as IDictionary<string, object>, "text");
                    if (t != null && Has(t, AnswerStart)) return true;
                }
            return false;
        }

        // [{"questionItemId":"[\"request_user_input_async\",\"<call>\",<number>]","answer":"..."}]
        void Answers(IDictionary<string, object> p)
        {
            if (Text(p, "role") != "user" || cards.Count == 0) return;
            object[] parts = List(p, "content");
            if (parts == null) return;
            foreach (object x in parts)
            {
                string t = Text(x as IDictionary<string, object>, "text");
                if (t == null || !t.StartsWith(AnswerStart, StringComparison.Ordinal)) continue;
                int stop = t.IndexOf(AnswerEnd, StringComparison.Ordinal);
                object body = Read(t.Substring(AnswerStart.Length, (stop < 0 ? t.Length : stop) - AnswerStart.Length));
                object[] answers = body as object[] ?? new object[] { body };
                foreach (object a in answers)
                {
                    string id = Text(a as IDictionary<string, object>, "questionItemId");
                    if (id == null) continue;
                    object[] triple = Read(id) as object[];
                    Card card;
                    if (triple == null || triple.Length != 3) { cards.Remove(id); continue; }
                    string call = triple[1] as string;
                    if (call == null || !(triple[2] is int) || !cards.TryGetValue(call, out card)) continue;
                    card.Open.Remove((int)triple[2]);
                    if (card.Open.Count == 0) cards.Remove(call);
                }
            }
        }

        static bool EndsWithQuestion(string text)
        {
            if (text == null) return false;
            text = text.TrimEnd(' ', '\r', '\n', '\t', '*', '_', '`', '"', '\'', ')', '\u201D', '\u2019', '\uFF09');
            return text.EndsWith("?", StringComparison.Ordinal) || text.EndsWith("\uFF1F", StringComparison.Ordinal);
        }

        // ---- JSON ----
        static object Read(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            try { lock (json) return json.DeserializeObject(s); }
            catch (ArgumentException) { return null; }
            catch (InvalidOperationException) { return null; }
            catch (FormatException) { return null; }   // "\uZZZZ"
        }
        static IDictionary<string, object> Parse(string s) { return Read(s) as IDictionary<string, object>; }
        static object Get(IDictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) ? v : null; }
        static IDictionary<string, object> Map(IDictionary<string, object> d, string key) { return Get(d, key) as IDictionary<string, object>; }
        static object[] List(IDictionary<string, object> d, string key) { return Get(d, key) as object[]; }
        static string Text(IDictionary<string, object> d, string key) { return Get(d, key) as string; }
        public static bool IsId(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 128) return false;
            foreach (char c in s) if (!(c >= '0' && c <= '9' || c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c == '-' || c == '_')) return false;
            return true;
        }
    }

    // All tasks in %USERPROFILE%\.codex\sessions. Files are only read, never changed.
    class GptLogs
    {
        readonly string root;
        readonly Dictionary<string, GptLog> logs = new Dictionary<string, GptLog>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, string> names = new Dictionary<string, string>();
        HashSet<string> titles = new HashSet<string>();   // the same names, as they show
        DateTime nextListing = DateTime.MinValue, namesStamp = DateTime.MinValue;
        long namesLength = -1;
        int round;

        // How long something may stay silent in the log and still count as running: a reply or helper, and a command
        // left running after its reply.
        static readonly TimeSpan QuietReply = TimeSpan.FromMinutes(30), QuietCommand = TimeSpan.FromHours(1);

        public GptLogs() : this(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex")) { }
        public GptLogs(string root) { this.root = root; }

        public bool IsTask(string title) { return titles.Contains(title); }
        // Look for new logs at the next read, not in up to 15 seconds.
        public void Hurry() { nextListing = DateTime.MinValue; }

        // appStarted: whatever ran before ChatGPT was last started is gone.
        public List<GptTask> Read(DateTime now, DateTime appStarted)
        {
            if (now >= nextListing || now < nextListing.AddMinutes(-1)) { nextListing = now.AddSeconds(15); ListLogs(now); }
            ReadNames();
            round++;
            foreach (GptLog g in logs.Values)
                // Old ones are looked at now and then, in case one is picked up again. (Windows only updates a file's
                // time when it's closed, so the time alone doesn't say; its length does.)
                if (g.Id == null || now - g.LastUtc < TimeSpan.FromHours(6) || round % 5 == 0) g.Update(now);

            Dictionary<string, GptLog> byId = new Dictionary<string, GptLog>();
            foreach (GptLog g in logs.Values)
            {
                GptLog other;
                if (g.Id != null && (!byId.TryGetValue(g.Id, out other) || (g.SawTurn == other.SawTurn ? g.LastUtc > other.LastUtc : g.SawTurn))) byId[g.Id] = g;
            }
            Dictionary<string, int> helpers = new Dictionary<string, int>();
            foreach (GptLog g in byId.Values)
            {
                if (g.Parent == null || !Active(g, now, appStarted)) continue;
                GptLog top = g;
                for (int i = 0; i < 20 && top != null && top.Parent != null; i++) if (!byId.TryGetValue(top.Parent, out top)) top = null;
                if (top == null || top.Parent != null) continue;
                int n; helpers.TryGetValue(top.Id, out n); helpers[top.Id] = n + 1;
            }
            List<GptTask> result = new List<GptTask>();
            foreach (GptLog g in byId.Values)
            {
                if (!g.Own || !g.SawTurn) continue;
                GptTask t = new GptTask();
                t.Id = g.Id; t.LastUtc = g.LastUtc; t.EndedUtc = g.Replying || g.EndedUtc == DateTime.MinValue ? g.LastUtc : g.EndedUtc;   // broken off: its last sign of life
                string name; t.Title = names.TryGetValue(g.Id, out name) ? name : "";
                int n; helpers.TryGetValue(g.Id, out n);
                bool replying = g.Replying && Fresh(g.LastUtc, now, appStarted, QuietReply);
                t.Background = n + (g.Replying ? 0 : Commands(g, now, appStarted));
                if (g.HasCard(now, appStarted)) t.State = "needs";
                else if (replying) t.State = "working";
                else if (g.AskedAtEnd(now)) t.State = "needs";
                else if (t.Background > 0) t.State = "working";
                else t.State = "done";
                result.Add(t);
            }
            return result;
        }

        static bool Fresh(DateTime last, DateTime now, DateTime appStarted, TimeSpan quiet)
        {
            return last > appStarted && now - last < quiet;
        }
        static int Commands(GptLog g, DateTime now, DateTime appStarted)
        {
            int n = 0;
            foreach (DateTime seen in g.Running.Values) if (seen >= g.StartedUtc && Fresh(g.LastUtc, now, appStarted, QuietCommand)) n++;
            return n;
        }
        // A helper counts while it's replying. Its log can start with a copy of the task it came from, so commands listed
        // there may not be its own, and their end is never written down.
        static bool Active(GptLog g, DateTime now, DateTime appStarted)
        {
            return g.Replying && Fresh(g.LastUtc, now, appStarted, QuietReply);
        }

        // Logs from older days: how long each was when first seen, and those picked up again since.
        readonly Dictionary<string, long> oldLengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> resumed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // sessions\2026\12\29\rollout-....jsonl: the last 30 days that have any, and older tasks that were picked up again.
        void ListLogs(DateTime now)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> closed = new List<string>();   // can't be listed right now: keep what's known in there
            int days = 0, older = 0, looked = 0;
            foreach (string year in Newest(System.IO.Path.Combine(root, "sessions"), true, closed))
                foreach (string month in Newest(year, true, closed))
                    foreach (string day in Newest(month, true, closed))
                    {
                        bool old = ++days > 30;
                        if (older >= 200 || looked >= 5000) break;
                        foreach (string f in Newest(day, false, closed))
                        {
                            if (old)
                            {
                                if (older >= 200 || ++looked > 5000) break;
                                if (!PickedUp(f, now)) continue;
                                older++;
                            }
                            else if (seen.Count >= 1000) break;
                            seen.Add(f);
                            if (!logs.ContainsKey(f)) logs[f] = new GptLog(f);
                        }
                    }
            foreach (string f in new List<string>(logs.Keys))
                if (!seen.Contains(f) && !closed.Exists(delegate (string d) { return f.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase); })) logs.Remove(f);
        }

        // A task keeps the folder of the day it began. ChatGPT packs old logs away and writes them anew when you go on with
        // one, so its file is new; one that wasn't packed grows. (Its time alone may stay old until ChatGPT closes it.)
        bool PickedUp(string f, DateTime now)
        {
            if (resumed.Contains(f)) return true;
            try
            {
                FileInfo fi = new FileInfo(f);
                long length = fi.Length, before;
                bool known = oldLengths.TryGetValue(f, out before);
                if (!known) oldLengths[f] = length;
                DateTime since = now.AddDays(-2);
                if (!(known && length > before) && fi.CreationTimeUtc < since && fi.LastWriteTimeUtc < since) return false;
                resumed.Add(f);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        // The numbered folders in a folder, or the logs in it: newest first, going by their names.
        static List<string> Newest(string dir, bool folders, List<string> closed)
        {
            List<string> l = new List<string>();
            try
            {
                if (!Directory.Exists(dir)) return l;
                if (!folders) { foreach (FileInfo f in new DirectoryInfo(dir).GetFiles("rollout-*.jsonl")) if ((f.Attributes & FileAttributes.ReparsePoint) == 0) l.Add(f.FullName); }
                else foreach (string d in Directory.GetDirectories(dir))
                {
                    int n;
                    if (int.TryParse(System.IO.Path.GetFileName(d), out n) && (File.GetAttributes(d) & FileAttributes.ReparsePoint) == 0) l.Add(d);
                }
            }
            catch (IOException) { closed.Add(dir); }
            catch (UnauthorizedAccessException) { closed.Add(dir); }
            l.Sort(StringComparer.Ordinal); l.Reverse();
            return l;
        }

        // session_index.jsonl: {"id":..,"thread_name":..}; the last line for a task has its newest name.
        void ReadNames()
        {
            string path = System.IO.Path.Combine(root, "session_index.jsonl");
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || (fi.Length == namesLength && fi.LastWriteTimeUtc == namesStamp) || fi.Length > 32 << 20) return;
                using (StreamReader r = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), Encoding.UTF8))
                {
                    JavaScriptSerializer js = new JavaScriptSerializer { MaxJsonLength = 65536, RecursionLimit = 8 };
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        if (line.Length < 10 || line.Length > 65536) continue;
                        IDictionary<string, object> d;
                        try { d = js.DeserializeObject(line) as IDictionary<string, object>; }
                        catch (ArgumentException) { continue; }
                        catch (InvalidOperationException) { continue; }
                        catch (FormatException) { continue; }
                        object id, name;
                        if (d == null || !d.TryGetValue("id", out id) || !d.TryGetValue("thread_name", out name) || !GptLog.IsId(id as string) || !(name is string)) continue;
                        if (names.Count < 20000 || names.ContainsKey((string)id)) names[(string)id] = Clean((string)name);
                    }
                }
                HashSet<string> all = new HashSet<string>();
                foreach (string n in names.Values) all.Add(Settings.CleanName(n));
                titles = all;
                namesLength = fi.Length; namesStamp = fi.LastWriteTimeUtc;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        static string Clean(string s)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in s) { if (b.Length >= 300) break; b.Append(char.IsControl(c) || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069') ? ' ' : c); }
            return b.ToString().Trim();
        }
    }
}
