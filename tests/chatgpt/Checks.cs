// Checks for ChatGptLogs.cs and ChatGptApp.cs, compiled and run by tools\test-chatgpt.ps1. All tasks in here are made up.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

public static class Checks
{
    const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    static Type logsT, logT, taskT, openT, appT;
    static MethodInfo read, openRead, parseRoute, update;
    static string temp;
    static int checks, dirs;
    static readonly List<string> output = new List<string>();
    static int fails;

    static void Ok(bool ok, string what) { lock (output) { checks++; if (!ok) { fails++; if (fails < 60) output.Add("FAIL " + what); } } }
    static void Same(string got, string want, string what) { Ok(got == want, what + ": expected " + want + ", got " + got); }

    public static string[] Run(Assembly a, string tests, string dbs, string tempDir)
    {
        logsT = a.GetType("TaskAlert.GptLogs", true); logT = a.GetType("TaskAlert.GptLog", true); taskT = a.GetType("TaskAlert.GptTask", true);
        openT = a.GetType("TaskAlert.OpenTaskReader", true); appT = a.GetType("TaskAlert.ChatGptApp", true);
        read = logsT.GetMethod("Read", Any, null, new[] { typeof(DateTime), typeof(DateTime) }, null);
        openRead = openT.GetMethod("Read", Any, null, new[] { typeof(string) }, null); parseRoute = openT.GetMethod("ParseRoute", Any);
        update = logT.GetMethod("Update", Any);
        temp = tempDir;
        Step("fixtures", delegate { List<string[]> all = new List<string[]>(); foreach (string f in Directory.GetFiles(Path.Combine(tests, "logs"), "*.jsonl")) foreach (string mode in new[] { "plain", "halves", "crlf" }) all.Add(new[] { f, mode });
            Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate (string[] x) { Fixture(x[0], x[1]); }); });
        Step("pieces", Pieces);
        Step("cut off", CutOff);
        Step("long logs", LongLogs);
        Step("files and folders", Files);
        Step("locked", Locked);
        Step("garbage", Garbage);
        Step("many files", Many);
        Step("memory", Memory);
        Step("databases", delegate { Databases(dbs); });
        Step("damaged databases", delegate { Damaged(dbs); });
        Step("ChatGPT itself", App);
        output.Add(fails > 0 ? fails + " of " + checks + " checks failed" : "All " + checks + " checks passed");
        output.Insert(0, fails.ToString());
        return output.ToArray();
    }

    static void Step(string name, Action a)
    {
        Stopwatch s = Stopwatch.StartNew();
        try { a(); }
        catch (Exception e) { while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException; Ok(false, name + ": " + e.GetType().Name + " " + e.Message + " " + e.StackTrace); }
        output.Add("  " + name + ": " + s.ElapsedMilliseconds + " ms");
    }

    // ---- Logs ----
    class Rig
    {
        public readonly string Root = Path.Combine(temp, "root" + Interlocked.Increment(ref dirs));
        public object Logs;
        public DateTime Base = new DateTime(DateTime.UtcNow.Ticks / 10000000 * 10000000, DateTimeKind.Utc), Now, App = DateTime.MinValue;
        public Rig() { Now = Base; Directory.CreateDirectory(Root); Logs = Fresh(); }
        public object Fresh() { return Activator.CreateInstance(logsT, Any, null, new object[] { Root }, null); }
        public string File(string name, int daysAgo)
        {
            string dir = Path.Combine(Root, "sessions", Base.AddDays(-daysAgo).ToString(@"yyyy\\MM\\dd", CultureInfo.InvariantCulture));
            Directory.CreateDirectory(dir);
            return Path.Combine(dir, "rollout-" + name + ".jsonl");
        }
        public string File(string name) { return File(name, 0); }
        public IList Read(object logs, int times)
        {
            IList r = null;
            for (int i = 0; i < times; i++)
            {
                logsT.GetField("nextListing", Any).SetValue(logs, DateTime.MinValue);
                r = (IList)read.Invoke(logs, new object[] { Now, App });
            }
            return r;
        }
        public string State(string id, object logs) { return State(id, logs, false); }
        public string State(string id, object logs, bool title)
        {
            foreach (object t in Read(logs, logs == Logs ? 5 : 1))   // old logs are only looked at every fifth time
                if ((string)F(t, "Id") == id) return F(t, "State") + " " + F(t, "Background") + (title ? " " + F(t, "Title") : "");
            return "none 0";
        }
        // The one that has been watching all along, and one that starts now.
        public void Expect(string id, string want, string what) { Same(State(id, Logs), want, what); Same(State(id, Fresh()), want, what + " (from the start)"); }
    }
    static object F(object o, string field) { return o.GetType().GetField(field, Any).GetValue(o); }

    static string At(DateTime t) { return t.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture); }
    static string Line(DateTime t, string type, string payload) { return "{\"timestamp\":\"" + At(t) + "\",\"type\":\"" + type + "\",\"payload\":" + payload + "}\n"; }
    static string Meta(DateTime t, string id) { return Line(t, "session_meta", "{\"id\":\"" + id + "\",\"source\":\"vscode\"}"); }
    static string Start(DateTime t) { return Line(t, "event_msg", "{\"type\":\"task_started\"}"); }
    static string Done(DateTime t, string m) { return Line(t, "event_msg", "{\"type\":\"task_complete\",\"last_agent_message\":\"" + m + "\"}"); }
    static string Card(DateTime t, string call) { return Line(t, "response_item", "{\"type\":\"function_call\",\"name\":\"request_user_input_async\",\"arguments\":\"{}\",\"call_id\":\"" + call + "\"}"); }
    static string Command(DateTime t, int id) { return Line(t, "response_item", "{\"type\":\"function_call_output\",\"call_id\":\"c\",\"output\":[{\"text\":\"Ok\"},{\"text\":\"{\\\"chunk_id\\\":\\\"a\\\",\\\"wall_time_seconds\\\":1,\\\"original_token_count\\\":1,\\\"output\\\":\\\"\\\",\\\"session_id\\\":" + id + "}\"}]}"); }
    static string Talk(DateTime t, int size) { return Line(t, "response_item", "{\"type\":\"reasoning\",\"text\":\"" + new string('x', size) + "\"}"); }

    static void Append(string file, byte[] b, int from, int count)
    {
        using (FileStream f = new FileStream(file, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete)) f.Write(b, from, count);
    }
    static void Append(string file, string s) { byte[] b = Encoding.UTF8.GetBytes(s); Append(file, b, 0, b.Length); }

    // The lines of a fixture are added one at a time, the way a live log grows. "T-600" is 600 seconds before the start.
    //   #log <name> [days ago]     the log the next lines go into
    //   #expect <task> <state> <running helpers and commands> [name]
    //   #now <s>, #app <s>         it's this long after the start; ChatGPT was started this long before it
    //   #name <task> <name>        a line for session_index.jsonl
    static void Fixture(string path, string mode)
    {
        Rig rig = new Rig();
        string file = null, name = Path.GetFileName(path);
        int n = 0;
        foreach (string raw in File.ReadAllLines(path, Encoding.UTF8))
        {
            n++;
            if (raw.StartsWith("# ")) continue;
            string where = name + ":" + n + " " + mode;
            if (raw.StartsWith("#"))
            {
                string[] w = raw.Substring(1).Split(new[] { ' ' }, 3);
                if (w[0] == "log") file = rig.File(w[1], w.Length > 2 ? int.Parse(w[2]) : 0);
                else if (w[0] == "now") rig.Now = rig.Base.AddSeconds(int.Parse(w[1]));
                else if (w[0] == "app") rig.App = rig.Base.AddSeconds(-int.Parse(w[1]));
                else if (w[0] == "name") Append(Path.Combine(rig.Root, "session_index.jsonl"), "{\"id\":\"" + w[1] + "\",\"thread_name\":\"" + w[2] + "\",\"updated_at\":\"x\"}\n");
                else if (w[0] == "expect")
                {
                    bool title = w[2].Split(' ').Length > 2;
                    Same(rig.State(w[1], rig.Logs, title), w[2], where);
                    if (mode == "plain") Same(rig.State(w[1], rig.Fresh(), title), w[2], where + " (from the start)");
                }
                else throw new InvalidDataException(where + ": unknown " + w[0]);
                continue;
            }
            string line = Regex.Replace(raw, "\"T([+-]\\d+)\"", delegate (Match m) { return "\"" + At(rig.Base.AddSeconds(int.Parse(m.Groups[1].Value))) + "\""; });
            byte[] b = Encoding.UTF8.GetBytes(line + (mode == "crlf" ? "\r\n" : "\n"));
            int cut = 0;
            if (mode == "halves")
            {
                cut = Array.FindIndex(b, delegate (byte x) { return x > 127; }) + 1;   // inside a character, if there's one to cut
                if (cut == 0) cut = b.Length / 2;
                Append(file, b, 0, cut); rig.Read(rig.Logs, 1);
            }
            Append(file, b, cut, b.Length - cut);
        }
    }

    // ChatGPT closed or crashed with a question card open, and was started again 10 minutes ago.
    static void CutOff()
    {
        DateTime t = DateTime.UtcNow.AddMinutes(-30), later = DateTime.UtcNow.AddMinutes(-5);
        Rig r = new Rig(); string f = r.File("a"), g = r.File("b");
        string waits = Card(t, "call_1").Replace("request_user_input_async", "request_user_input");
        Append(f, Meta(t, "cut") + Start(t) + waits); Append(g, Meta(t, "own") + Start(t) + Card(t, "call_1"));
        r.Expect("cut", "needs 0", "a card its reply waits for, while ChatGPT runs");
        r.App = DateTime.UtcNow.AddMinutes(-10);
        r.Expect("cut", "done 0", "a card cut off with its reply");
        r.Expect("own", "needs 0", "a card that stands on its own");
        Append(f, Start(later)); r.Now = DateTime.UtcNow; r.Expect("cut", "working 0", "picked up again");
        Append(f, waits.Replace("call_1", "call_2").Replace(At(t), At(later))); r.Expect("cut", "needs 0", "a new card");
    }

    // One log in pieces of every kind of size: always the same outcome as in one go.
    static void Pieces()
    {
        DateTime t = DateTime.UtcNow.AddMinutes(-10);
        string all = Meta(t, "task-a") + Start(t) + Card(t, "call_1") + Talk(t, 300) + Done(t, "Größe 😀 赤にしますか？").Replace("\n", "\r\n") + Command(t, 7) + Start(t.AddSeconds(1)) + Command(t, 8) + Done(t, "Größe 😀？");
        byte[] b = Encoding.UTF8.GetBytes(all);
        foreach (int size in new[] { 5, 64, 1000 })
        {
            Rig rig = new Rig(); string f = rig.File("a"); File.WriteAllText(f, "");
            object log = Activator.CreateInstance(logT, Any, null, new object[] { f }, null);
            for (int at = 0; at < b.Length; at += size) { Append(f, b, at, Math.Min(size, b.Length - at)); Update(log); }
            Ok((bool)F(log, "Asks") && !(bool)F(log, "Replying") && ((IDictionary)F(log, "Running")).Count == 1, "pieces of " + size);
            rig.Expect("task-a", "needs 1", "pieces of " + size);
        }
        // The last entry isn't finished yet.
        Rig r = new Rig(); string g = r.File("a");
        byte[] end = Encoding.UTF8.GetBytes(Done(t, "Größe").TrimEnd('\n'));
        Append(g, Meta(t, "task-a") + Start(t)); r.Expect("task-a", "working 0", "before the last line");
        Append(g, end, 0, end.Length - 20); r.Expect("task-a", "working 0", "half a last line");
        Append(g, end, end.Length - 20, 20); r.Expect("task-a", "working 0", "a last line without its end");
        Append(g, "\n"); r.Expect("task-a", "done 0", "the last line finished");
        // Half a first line; a file that starts with a byte order mark.
        g = r.File("b"); end = Encoding.UTF8.GetBytes("\uFEFF" + Meta(t, "task-b"));
        Append(g, end, 0, 30); r.Expect("task-b", "none 0", "half a first line");
        Append(g, end, 30, end.Length - 30); Append(g, Start(t)); r.Expect("task-b", "working 0", "the first line finished");
    }
    static bool Update(object log) { return (bool)update.Invoke(log, update.GetParameters().Length == 0 ? null : new object[] { DateTime.UtcNow }); }

    static void LongLogs()
    {
        Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-20);
        string talk = Talk(t, 60000), f = rig.File("big");
        StringBuilder mb = new StringBuilder(); for (int i = 0; i < 17; i++) mb.Append(talk);
        string filler = mb.ToString();   // a little over a megabyte

        // Lines over a megabyte in the middle, whole and in two pieces
        Append(f, Meta(t, "big") + Start(t)); rig.Expect("big", "working 0", "before a huge line");
        Append(f, Done(t, new string('y', 1500000))); rig.Expect("big", "working 0", "a huge line is passed over");
        Append(f, Talk(t, 3000000) + Done(t, "Ok")); rig.Expect("big", "done 0", "after a huge line");
        string huge = Talk(t, 2500000); Append(f, Start(t) + huge.Substring(0, 1200000)); rig.Read(rig.Logs, 1);
        Append(f, huge.Substring(1200000)); rig.Expect("big", "working 0", "a huge line in two pieces");
        Append(f, Done(t, "Ok")); rig.Expect("big", "done 0", "after a huge line in two pieces");

        // The newest megabyte alone doesn't tell: what it depends on is further back.
        f = rig.File("cmd"); Append(f, Meta(t, "cmd") + Start(t) + Command(t, 7) + filler); rig.Read(rig.Logs, 1); Append(f, Done(t, "Ok"));
        rig.Expect("cmd", "working 1", "a command from before the last megabyte");
        f = rig.File("card"); Append(f, Meta(t, "card") + Start(t) + Card(t, "call_1") + filler); rig.Read(rig.Logs, 1); Append(f, Done(t, "Ok"));
        rig.Expect("card", "needs 0", "a card from before the last megabyte");
        f = rig.File("card2"); Append(f, Meta(t, "card2") + Start(t) + Card(t, "call_1") + Done(t, "Ok") + filler + Start(t)); rig.Expect("card2", "needs 0", "a card from an earlier reply");
        f = rig.File("start"); Append(f, Meta(t, "start") + Start(t) + filler + filler + filler + filler + filler); rig.Expect("start", "working 0", "a reply that started 5 MB ago");
        f = rig.File("cut"); string half = Talk(t, 1000); Append(f, Meta(t, "cut") + Start(t) + Done(t, "Ok") + Start(t) + new string(' ', 5) + "\n");
        for (int i = 0; i < 1100; i++) half += "\n"; Append(f, half + filler); rig.Expect("cut", "working 0", "empty lines");

        // One reply that's longer than what is ever read back
        f = rig.File("endless"); Append(f, Meta(t, "endless") + Start(t)); rig.Read(rig.Logs, 1);
        byte[] b = Encoding.UTF8.GetBytes(filler);
        using (FileStream s = new FileStream(f, FileMode.Append)) for (int i = 0; i < 68; i++) s.Write(b, 0, b.Length);
        rig.Expect("endless", "working 0", "a reply of 70 MB");

        // Random long logs: read whole and from the end, the outcome is the same.
        Random rnd = new Random(5);
        for (int k = 0; k < 25; k++)
        {
            Rig q = new Rig(); f = q.File("a"); t = q.Now.AddMinutes(-25);
            StringBuilder sb = new StringBuilder(Meta(t, "task-a"));
            for (int i = 0; i < 120; i++)
            {
                t = t.AddSeconds(10);
                switch (rnd.Next(9))
                {
                    case 0: case 1: sb.Append(Start(t)); break;
                    case 2: case 3: sb.Append(Done(t, rnd.Next(2) == 0 ? "Ok" : "Ok?")); break;
                    case 4: if (rnd.Next(4) == 0) sb.Append(Card(t, "call_" + i)); break;
                    case 5: sb.Append(Command(t, rnd.Next(1, 9))); break;
                    case 6: sb.Append(Line(t, "event_msg", "{\"type\":\"item_completed\",\"item\":{\"type\":\"CommandExecution\",\"process_id\":\"" + rnd.Next(1, 9) + "\"}}")); break;
                    case 7: if (rnd.Next(5) == 0) sb.Append(Line(t, "event_msg", "{\"type\":\"turn_aborted\"}")); break;
                    default: sb.Append(Talk(t, rnd.Next(1, 200000))); break;
                }
            }
            byte[] all = Encoding.UTF8.GetBytes(sb.ToString());
            for (int at = 0; at < all.Length;) { int n = Math.Min(at == 0 ? 500 : rnd.Next(1, 900000), all.Length - at); Append(f, all, at, n); at += n; q.Read(q.Logs, 1); }
            Same(q.State("task-a", q.Fresh()), q.State("task-a", q.Logs), "random log " + k + " read from the end");
        }
    }

    static void Files()
    {
        Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-5);
        rig.Expect("task-a", "none 0", "no sessions folder");
        string f = rig.File("a"); Append(f, Meta(t, "task-a") + Start(t) + Talk(t, 5000)); rig.Expect("task-a", "working 0", "a new file");
        // Rewritten: shorter, empty, with another task
        File.WriteAllText(f, Meta(t, "task-a") + Start(t) + Done(t, "Ok")); rig.Expect("task-a", "done 0", "rewritten shorter");
        File.WriteAllText(f, ""); rig.Expect("task-a", "none 0", "emptied");
        Append(f, Meta(t, "task-a") + Start(t) + Talk(t, 900)); rig.Expect("task-a", "working 0", "filled again");
        File.WriteAllText(f, Meta(t, "task-z") + Start(t)); rig.Expect("task-z", "working 0", "rewritten for another task"); rig.Expect("task-a", "none 0", "rewritten for another task");
        File.Delete(f); rig.Expect("task-z", "none 0", "deleted");
        // Folders that aren't days, files that aren't logs
        string s = Path.Combine(rig.Root, "sessions");
        foreach (string d in new[] { "notes", @"2020\x", @"2020\01\-", @"2020\01\01\rollout-dir.jsonl" }) Directory.CreateDirectory(Path.Combine(s, d));
        File.WriteAllText(Path.Combine(s, "2021"), "x"); File.WriteAllText(Path.Combine(s, @"2020\01\01\other.jsonl"), Meta(t, "task-o") + Start(t));
        Append(f, Meta(t, "task-a") + Start(t)); rig.Expect("task-a", "working 0", "among other things"); rig.Expect("task-o", "none 0", "a file with another name");
        // A folder that is really a link to elsewhere
        string away = Path.Combine(temp, "elsewhere"); Directory.CreateDirectory(away + @"\03\04"); File.WriteAllText(away + @"\03\04\rollout-x.jsonl", Meta(t, "task-x") + Start(t));
        foreach (string link in new[] { s + @"\2019", s + @"\2020\03", s + @"\2020\01\04" })
        {
            string target = link.EndsWith("2019") ? away : link.EndsWith("03") ? away + @"\03" : away + @"\03\04";
            using (Process p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink /J \"" + link + "\" \"" + target + "\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })) p.WaitForExit();
            Ok(File.Exists(link + (link.EndsWith("2019") ? @"\03\04" : link.EndsWith("03") ? @"\04" : "") + @"\rollout-x.jsonl"), "the link could not be made");
            rig.Expect("task-x", "none 0", "a linked folder");
            Directory.Delete(link);
        }
        // A log that is really a link to another file (Windows may not let us make one)
        string sym = rig.File("sym");
        using (Process p = Process.Start(new ProcessStartInfo("cmd.exe", "/c mklink \"" + sym + "\" \"" + away + "\\03\\04\\rollout-x.jsonl\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })) p.WaitForExit();
        if (File.Exists(sym)) { rig.Expect("task-x", "none 0", "a linked file"); File.Delete(sym); } else output.Add("  (no right to make a link to a file here: not checked)");
        // session_index.jsonl: broken lines, a missing file, a folder in its place
        string names = Path.Combine(rig.Root, "session_index.jsonl");
        File.WriteAllText(names, "{\"id\":\"task-a\",\"thread_name\":\"Good\"}\nx\n[]\nnull\n{\"id\":5,\"thread_name\":\"No\"}\n{\"id\":\"task-a\",\"thread_name\":{}}\n{\"id\":\"task-a\",\"thread_name\":\"\\uZZZZ\"}\n" +
            new string('[', 3000) + "\n{\"id\":\"task-a\",\"thread_name\":\"" + new string('n', 70000) + "\"}\n{\"id\":\"task-a\",\"thread_na");
        Same(rig.State("task-a", rig.Logs, true), "working 0 Good", "broken names");
        File.WriteAllText(names, "{\"id\":\"task-a\",\"thread_name\":\"A\\u0007B\\u202EC" + new string('n', 400) + "\"}\n");
        Same(rig.State("task-a", rig.Logs, true), "working 0 A B C" + new string('n', 295), "control characters and long names");
        File.Delete(names); Same(rig.State("task-a", rig.Logs, true), "working 0 A B C" + new string('n', 295), "names file gone"); Directory.CreateDirectory(names); rig.Expect("task-a", "working 0", "a folder instead of the names");
    }

    static void Locked()
    {
        Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-5);
        string f = rig.File("a"); Append(f, Meta(t, "task-a") + Start(t)); rig.Expect("task-a", "working 0", "before locking");
        string text = Talk(t, 99000) + Done(t, "Ok") + Talk(t, 99000);
        using (FileStream s = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.None))
        {
            Same(rig.State("task-a", rig.Logs), "working 0", "locked"); Same(rig.State("task-a", rig.Fresh()), "none 0", "locked from the start");
        }
        // Only a part in the middle can't be read: go on from there later, without losing or repeating anything
        using (FileStream s = new FileStream(f, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
        {
            byte[] b = Encoding.UTF8.GetBytes(text); long at = s.Position; s.Write(b, 0, b.Length); s.Flush();
            s.Lock(at + 70000, 1000);
            Same(rig.State("task-a", rig.Logs), "working 0", "partly locked"); Same(rig.State("task-a", rig.Fresh()), "none 0", "partly locked from the start");
            s.Unlock(at + 70000, 1000);
        }
        rig.Expect("task-a", "done 0", "unlocked");
        // A folder that may not be opened doesn't hide the others
        string g = rig.File("b", 3); Append(g, Meta(t, "task-b") + Start(t));
        string h = rig.File("c", 1); Append(h, Meta(t, "task-c") + Start(t)); rig.Expect("task-c", "working 0", "before closing its folder");
        DirectoryInfo dir = new DirectoryInfo(Path.GetDirectoryName(h));
        FileSystemAccessRule no = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User, FileSystemRights.ListDirectory, AccessControlType.Deny);
        DirectorySecurity acl = dir.GetAccessControl(); acl.AddAccessRule(no); dir.SetAccessControl(acl);
        try
        {
            Same(rig.State("task-c", rig.Logs), "working 0", "a closed folder: what's known stays"); Same(rig.State("task-b", rig.Fresh()), "working 0", "a closed folder: the others are read");
            File.Delete(f); Same(rig.State("task-a", rig.Logs), "none 0", "a closed folder: a deleted log elsewhere");
        }
        finally { acl = dir.GetAccessControl(); acl.RemoveAccessRule(no); dir.SetAccessControl(acl); }
    }

    static void Garbage()
    {
        Random rnd = new Random(7); Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-5);
        string good = rig.File("good"); Append(good, Meta(t, "good") + Start(t));
        for (int i = 0; i < 30; i++) { byte[] b = new byte[rnd.Next(200000)]; rnd.NextBytes(b); File.WriteAllBytes(rig.File("junk" + i), b); }
        string[] heads = { "", "\n", "null\n", "[]\n", "{}\n", "{\"payload\":5}\n", "{\"payload\":{\"id\":5}}\n", "{\"payload\":{\"id\":\"../x\",\"source\":\"vscode\"}}\n", "{\"payload\":{\"id\":\"" + new string('a', 200) + "\"}}\n",
            new string('[', 900000) + "\n", new string('[', 2000000) + "\n", "{\"payload\":{\"id\":\"\\uZZZZ\"}}\n", new string('\0', 5000) };
        for (int i = 0; i < heads.Length; i++) File.WriteAllText(rig.File("head" + i), heads[i] + Start(t));
        rig.Expect("good", "working 0", "among garbage"); Ok(rig.Read(rig.Logs, 1).Count == 1, "garbage taken for a task");
        // Random bytes after a good start, then the task goes on
        for (int i = 0; i < 20; i++) { byte[] b = new byte[rnd.Next(3000)]; rnd.NextBytes(b); Append(good, b, 0, b.Length); Append(good, "\n"); }
        rig.Expect("good", "working 0", "random bytes in the log"); Append(good, Done(t, "Ok")); rig.Expect("good", "done 0", "after random bytes");
        // Real kinds of entries with a few characters changed: no outcome is asked for, only that it never fails
        string[] kinds = { Start(t), Done(t, "Ok? \\u00e9"), Card(t, "call_1"), Command(t, 7), Line(t, "event_msg", "{\"type\":\"item_completed\",\"item\":{\"type\":\"UserMessage\",\"content\":[{\"text\":\"x\"}]}}"),
            Line(t, "response_item", "{\"type\":\"message\",\"role\":\"user\",\"content\":[{\"text\":\"<send_user_message_question_reply>[{\\\"questionItemId\\\":\\\"[\\\\\\\"a\\\\\\\",\\\\\\\"call_1\\\\\\\",0]\\\"}]</send_user_message_question_reply>\"}]}") };
        const string odd = "\"\\{}[]:,u0-9eE.xZ\0\n/";
        StringBuilder sb = new StringBuilder(Meta(t, "fuzz") + Start(t));
        for (int i = 0; i < 20000; i++)
        {
            StringBuilder l = new StringBuilder(kinds[rnd.Next(kinds.Length)]);
            for (int n = rnd.Next(4); n >= 0; n--) { int at = rnd.Next(40, l.Length - 1); if (rnd.Next(3) == 0) l.Remove(at, 1); else if (rnd.Next(2) == 0) l.Insert(at, odd[rnd.Next(odd.Length)]); else l[at] = odd[rnd.Next(odd.Length)]; }
            sb.Append(l);
        }
        File.WriteAllText(rig.File("fuzz"), sb.ToString()); Ok(rig.State("fuzz", rig.Logs) != "none 0", "changed entries");
    }

    // Logs with a long line, and one whose long line isn't finished: the room they needed isn't kept.
    static void Memory()
    {
        Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-5); string text = Start(t) + Talk(t, 1500000) + Talk(t, 900000) + Done(t, "Ok");
        for (int i = 0; i < 60; i++) File.WriteAllText(rig.File("m" + i), Meta(t, "task-" + i) + text);
        File.WriteAllText(rig.File("open"), Meta(t, "open") + Start(t) + new string('x', 3000000));
        long before = GC.GetTotalMemory(true); IList r = rig.Read(rig.Logs, 1); long held = GC.GetTotalMemory(true) - before;
        Ok(r.Count == 61 && held < 6000000, "60 logs with long lines hold " + held / 1000000 + " MB"); GC.KeepAlive(rig.Logs);
    }

    static void Age(string f, int days) { DateTime d = DateTime.UtcNow.AddDays(-days); File.SetCreationTimeUtc(f, d); File.SetLastWriteTimeUtc(f, d); }

    static void Many()
    {
        Rig rig = new Rig(); DateTime t = rig.Now.AddMinutes(-5); 
        Parallel.For(0, 1010, new ParallelOptions { MaxDegreeOfParallelism = 4 }, delegate (int i) { File.WriteAllText(rig.File("2026-01-01T" + i.ToString("0000")), Meta(t, "task-" + i) + Start(t) + (i % 2 == 0 ? Done(t, "Ok") : "")); });
        Stopwatch s = Stopwatch.StartNew(); IList all = rig.Read(rig.Logs, 1); int n = all.Count; long first = s.ElapsedMilliseconds;
        s.Restart(); rig.Read(rig.Logs, 1); output.Add("  1010 logs: first read " + first + " ms, next " + s.ElapsedMilliseconds + " ms");
        Same(n.ToString(), "1000", "the most logs read"); Ok(first < 15000, "1010 logs took " + first + " ms");
        Dictionary<string, string> got = new Dictionary<string, string>(); foreach (object x in all) got[(string)F(x, "Id")] = (string)F(x, "State");
        Ok(got.ContainsKey("task-1009") && got["task-1009"] == "working" && got.ContainsKey("task-10") && got["task-10"] == "done" && !got.ContainsKey("task-9"), "the newest of too many logs are the ones read");
        // Only the last 30 days that have any
        Rig r = new Rig(); for (int i = 0; i < 40; i++) { string f = r.File("d", i * 9); Append(f, Meta(t, "day-" + i) + Start(t) + Done(t, "Ok")); Age(f, i * 9); }
        r.Expect("day-29", "done 0", "the 30th day"); r.Expect("day-30", "none 0", "the 31st day");
        // ... and an older task that is picked up again: its log grows, or is unpacked into a new file
        string grown = r.File("d", 35 * 9); Append(grown, Start(t)); Age(grown, 35 * 9);
        Same(r.State("day-35", r.Logs), "working 0", "an old task goes on, its file's time still old");
        Append(grown, Done(t, "Ok")); Age(grown, 35 * 9); Same(r.State("day-35", r.Logs), "done 0", "and finishes");
        string unpacked = r.File("d", 39 * 9); File.Delete(unpacked); Append(unpacked, Meta(t, "day-39") + Start(t)); File.SetLastWriteTimeUtc(unpacked, r.Now.AddDays(-300));
        File.SetCreationTimeUtc(unpacked, DateTime.UtcNow);   // Windows may give it the date of the one just deleted
        r.Expect("day-39", "working 0", "an old task unpacked again"); r.Expect("day-38", "none 0", "the others stay out");
        // Many old ones cost little
        Rig o = new Rig(); for (int i = 0; i < 31; i++) Append(o.File("n", i), Meta(t, "n-" + i));
        for (int i = 0; i < 2000; i++) { string f = o.File("o" + i, 40 + i % 60); File.WriteAllText(f, Meta(t, "o-" + i)); Age(f, 40); }
        o.Read(o.Logs, 1); s.Restart(); o.Read(o.Logs, 5); output.Add("  2000 old logs: " + s.ElapsedMilliseconds / 5 + " ms a listing"); Ok(s.ElapsedMilliseconds < 5000, "2000 old logs took " + s.ElapsedMilliseconds / 5 + " ms");
    }

    // ---- The open task ----
    const string A = "11111111-2222-4333-8444-555555555555", B = "99999999-8888-4777-8666-555555555555";
    static string Open(string path) { return (string)openRead.Invoke(null, new object[] { path }) ?? "-"; }

    static void Databases(string dbs)
    {
        foreach (string l in File.ReadAllLines(Path.Combine(dbs, "expected.txt")))
        {
            string[] w = l.Split(' '); string p = Path.Combine(dbs, w[0] + ".db");
            Same(Open(p), w[1], "database " + w[0]); Same(Open(p), w[1], "database " + w[0] + " again");
        }
        string db = Path.Combine(temp, "open.db"); File.Copy(Path.Combine(dbs, "page-4096.db"), db, true);
        foreach (string x in new[] { "-wal", "-journal" }) { File.WriteAllText(db + x, ""); Same(Open(db), "-", "with a " + x + " file"); File.Delete(db + x); }
        Same(Open(db), A, "without those files");
        Same(Open(Path.Combine(temp, "nothing.db")), "-", "no database"); Same(Open(temp), "-", "a folder instead");
        string shut = Path.Combine(temp, "shut.db"); File.Copy(db, shut);
        using (new FileStream(shut, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) Same(Open(shut), "-", "a locked database");
        // Two that look the same from outside
        string two = Path.Combine(temp, "two.db"); byte[] b = File.ReadAllBytes(db); Swap(b); File.WriteAllBytes(two, b);
        File.SetLastWriteTimeUtc(two, File.GetLastWriteTimeUtc(db)); Same(Open(db), A, "one database"); Same(Open(two), B, "another of the same size and time");
        // Changed while ChatGPT keeps it open
        using (FileStream f = new FileStream(db, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
            for (int i = 0; i < 6; i++)
            {
                b = File.ReadAllBytes(two); if (i % 2 == 1) Swap(b); b[27] = (byte)(100 + i); Thread.Sleep(20);
                f.Position = 0; f.Write(b, 0, b.Length); f.Flush();
                Same(Open(db), i % 2 == 0 ? B : A, "changed while open " + i);
            }
        // What the route may look like
        string[][] routes = {
            new string[] { "\"/local/" + A + "\"", A }, new string[] { "{\"route\":\"/local/" + A + "\"}", A }, new string[] { "{\"route\":\"/local/" + A + "\",\"x\":1}", A }, new string[] { null, null }, new string[] { "", null },
            new string[] { "/local/" + A, null }, new string[] { "{\"route\":\"/x\",\"last\":\"/local/" + A + "\"}", null }, new string[] { "{\"other\":\"/local/" + A + "\"}", null }, new string[] { "\"/local/" + A + "/more\"", null },
            new string[] { "\"/local/" + A, null }, new string[] { "\"/local/", null }, new string[] { "\"/local/" + Guid.Empty + "\"", null }, new string[] { "\"/local/" + A.Replace('1', 'g') + "\"", null }, new string[] { "\"/local/" + A + "\"" + new string(' ', 5000), null } };
        foreach (string[] r in routes) Same((string)parseRoute.Invoke(null, new object[] { r[0] }) ?? "-", r[1] ?? "-", "route " + (r[0] == null ? "null" : r[0].Substring(0, Math.Min(60, r[0].Length))));
    }
    static void Swap(byte[] b)
    {
        string s = Encoding.GetEncoding(28591).GetString(b); s = s.Contains(A) ? s.Replace(A, B) : s.Replace(B, A); Encoding.GetEncoding(28591).GetBytes(s, 0, s.Length, b, 0);
    }

    static void Damaged(string dbs)
    {
        Random rnd = new Random(3); string p = Path.Combine(temp, "bad.db"); long worst = 0; int tried = 0;
        // Opening a file thousands of times is slow, so most go through one that stays open.
        Type dbT = openT.GetNestedType("Db", Any); FileStream one = new FileStream(Path.Combine(temp, "one.db"), FileMode.Create, FileAccess.ReadWrite);
        Func<byte[], string> direct = delegate (byte[] b)
        {
            one.Position = 0; one.Write(b, 0, b.Length); one.SetLength(b.Length); one.Flush();
            try
            {
                object db = Activator.CreateInstance(dbT, Any, null, new object[] { one }, null);
                if (!(bool)F(db, "Ok")) return "-";
                int root = (int)dbT.GetMethod("Root", Any).Invoke(db, new object[] { "settings" });
                return root > 0 ? (string)dbT.GetMethod("Find", Any).Invoke(db, new object[] { root }) ?? "-" : "-";
            }
            catch (TargetInvocationException e) { if (e.InnerException is IOException || e.InnerException is IndexOutOfRangeException || e.InnerException is ArgumentException) return "-"; throw; }   // what Read itself expects
        };
        Action<byte[], string> check = delegate (byte[] b, string what)
        {
            tried++;
            Stopwatch s = Stopwatch.StartNew(); string got;
            try { got = tried % 40 == 0 ? OpenNew(p, b) : direct(b); } catch (TargetInvocationException e) { got = e.InnerException.GetType().Name + " " + e.InnerException.StackTrace.Trim(); }
            Guid g; Ok(got == "-" || Guid.TryParseExact(got, "D", out g), what + ": " + got);
            worst = Math.Max(worst, s.ElapsedMilliseconds);
        };
        foreach (string name in new[] { "page-512", "inner-512", "many-tables", "freed-pages", "page-4096", "page-65536" })
        {
            byte[] good = File.ReadAllBytes(Path.Combine(dbs, name + ".db")); bool big = good.Length > 150000;
            for (int i = 0; i < 20; i++) { byte[] b = new byte[rnd.Next(good.Length)]; Array.Copy(good, b, b.Length); check(b, name + " cut to " + b.Length); }
            for (int i = 0; i < (big ? 200 : 1500); i++)
            {
                byte[] b = (byte[])good.Clone(); int page = Math.Max(512, b[16] << 8 | b[17]); if (b[17] == 1) page = 65536;
                for (int n = rnd.Next(1, 12); n > 0; n--)
                {
                    // Mostly where it hurts: the start of a page (its kind, its count, the places of its entries) or of an entry
                    int at = rnd.Next(b.Length / page) * page, kind = rnd.Next(4);
                    at += kind == 0 ? rnd.Next(page) : kind == 1 ? rnd.Next(40) + (at == 0 ? 100 : 0) : page - 1 - rnd.Next(Math.Min(page - 101, 250));
                    if (kind == 3) for (int k = 0; k < 9 && at + k < b.Length; k++) b[at + k] = 0xFF;   // the longest numbers there are
                    else b[at] = (byte)(rnd.Next(3) == 0 ? 255 : rnd.Next(256));
                }
                check(b, name + " changed " + i);
            }
        }
        // A page that leads back to itself, everywhere
        byte[] c = File.ReadAllBytes(Path.Combine(dbs, "many-512.db"));
        for (int at = 512; at < c.Length; at += 512)
        {
            if (c[at] != 2) continue;
            int n = at / 512 + 1; for (int k = 0; k < 4; k++) c[at + 8 + k] = (byte)(n >> 24 - 8 * k);
            for (int i = 0; i < (c[at + 3] << 8 | c[at + 4]); i++) { int e = at + (c[at + 12 + 2 * i] << 8 | c[at + 13 + 2 * i]); for (int k = 0; k < 4; k++) c[e + k] = (byte)(n >> 24 - 8 * k); }
        }
        check(c, "pages in circles");
        // Every place on a page names one and the same long entry: in the settings, and in the list of tables
        byte[] w = File.ReadAllBytes(Path.Combine(dbs, "page-65536.db")); int cell = 65536 + (w[65536 + 8] << 8 | w[65536 + 9]);
        const int places = 10000; w[65536 + 3] = places >> 8; w[65536 + 4] = places & 255;
        for (int i = 0; i < places; i++) { w[65536 + 8 + 2 * i] = (byte)(cell - 65536 >> 8); w[65536 + 9 + 2 * i] = (byte)(cell - 65536); }
        Frugal(w, "one entry named 10,000 times");
        // The same with a value of 15,000 bytes
        int e0 = 40000;
        List<byte> entry = new List<byte>(); byte[] scope = Encoding.ASCII.GetBytes("electron-owner-atoms:m"), key = Encoding.ASCII.GetBytes("desktop-last-route-v1");
        Num(entry, 6 + scope.Length + key.Length + 15000); entry.Add(6); entry.Add((byte)(13 + 2 * scope.Length)); entry.Add((byte)(13 + 2 * key.Length)); Num(entry, 13 + 2 * 15000);
        entry.AddRange(scope); entry.AddRange(key); entry.AddRange(new byte[15000]); entry.CopyTo(w, 65536 + e0);
        for (int i = 0; i < places; i++) { w[65536 + 8 + 2 * i] = (byte)(e0 >> 8); w[65536 + 9 + 2 * i] = (byte)e0; }
        Frugal(w, "one long entry named 10,000 times");
        c = File.ReadAllBytes(Path.Combine(dbs, "page-65536.db")); int first = c[108] << 8 | c[109]; c[103] = places >> 8; c[104] = places & 255;
        for (int i = 0; i < places; i++) { c[108 + 2 * i] = (byte)(first >> 8); c[109 + 2 * i] = (byte)first; }
        c[Array.IndexOf(c, (byte)'s', first + 10)] = (byte)'z'; Frugal(c, "one table named 10,000 times");
        for (int i = 0; i < 40; i++) { byte[] b = new byte[rnd.Next(1, 70000)]; rnd.NextBytes(b); if (i > 20 && b.Length > 100) { Encoding.ASCII.GetBytes("SQLite format 3\0", 0, 16, b, 0); b[16] = 2; b[17] = 0; b[20] = 0; b[59] = 1; b[100] = (byte)(i % 2 == 0 ? 5 : 13); } check(b, "random bytes " + i); }
        one.Dispose();
        output.Add("  " + tried + " damaged databases, the slowest took " + worst + " ms"); Ok(worst < 1500, "a damaged database took " + worst + " ms");
    }

    static void Num(List<byte> l, int n) { if (n > 16383) l.Add((byte)(0x80 | n >> 14)); if (n > 127) l.Add((byte)(0x80 | n >> 7)); l.Add((byte)(n & 127)); }
    static void Frugal(byte[] b, string what)
    {
        string p = Path.Combine(temp, "frugal.db"); File.WriteAllBytes(p, b); AppDomain.MonitoringIsEnabled = true; Open(Path.Combine(temp, "nothing.db"));
        long before = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize; string got = Open(p); long used = AppDomain.CurrentDomain.MonitoringTotalAllocatedMemorySize - before;
        Ok(got == "-" && used < 12000000, what + ": " + got + ", " + used / 1000000 + " MB used");
    }
    static string OpenNew(string p, byte[] b) { File.WriteAllBytes(p, b); return Open(p); }

    // ---- The app: only looked at, and only if it's there ----
    static void App()
    {
        MethodInfo link = appT.GetMethod("TaskLink", Any), store = appT.GetMethod("IsStoreApp", Any), find = appT.GetMethod("Find", Any);
        foreach (string bad in new[] { null, "", "x", A + "?x=1", A + "/..", "{" + A + "}", Guid.Empty.ToString() }) Ok(link.Invoke(null, new object[] { bad }) == null, "a link for " + bad);
        Same((string)link.Invoke(null, new object[] { A }), "codex://threads/" + A, "link");
        const string dir = @"C:\Program Files\WindowsApps\OpenAI.Codex_";
        Ok((bool)store.Invoke(null, new object[] { dir + @"1.2_x64__2p2nqsd0c76g0\app\ChatGPT.exe" }), "the Store app");
        Ok((bool)store.Invoke(null, new object[] { @"d:\windowsapps\openai.codex_1.2_x64__2p2nqsd0c76g0\app\chatgpt.exe" }), "the Store app on another disk");
        foreach (string bad in new[] { null, "", @"C:\Users\x\Downloads\WindowsApps\OpenAI.Codex_1__2p2nqsd0c76g0\ChatGPT.exe", @"\\pc\c\WindowsApps\OpenAI.Codex_1__2p2nqsd0c76g0\ChatGPT.exe", @"C:\WindowsApps\OpenAI.Codex_1\x__2p2nqsd0c76g0\ChatGPT.exe", @"C:\Temp\ChatGPT.exe", dir + @"1.2_x64__other\app\ChatGPT.exe", @"C:\Temp\OpenAI.Codex_1.2_x64__2p2nqsd0c76g0\ChatGPT.exe" }) Ok(!(bool)store.Invoke(null, new object[] { bad }), "taken for the Store app: " + bad);
        Stopwatch s = Stopwatch.StartNew(); object a = find.Invoke(null, null); double first = s.Elapsed.TotalMilliseconds;
        s.Restart(); object b = null; for (int i = 0; i < 20; i++) b = find.Invoke(null, null); double next = s.Elapsed.TotalMilliseconds / 20;
        Ok(a != null && b != null && !ReferenceEquals(a, b), "finding the app gives its own answer each time");
        output.Add("  finding the app: " + first.ToString("0.0") + " ms, again " + next.ToString("0.00") + " ms, running: " + F(b, "Running"));
        if ((bool)F(a, "Running") && (bool)F(b, "Running")) Ok((DateTime)F(a, "Started") <= DateTime.UtcNow && next < 10, "finding the app again took " + next + " ms");
        else Ok((IntPtr)F(b, "Hwnd") == IntPtr.Zero || (bool)F(b, "Running"), "a window without the app");
    }
}
