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
    class Settings
    {
        public bool Popups = true;
        public bool Sounds = true;    // the soft chimes; pop-ups themselves are always silent
        public bool OnlyWhenUnfocused = true;
        public int MinSecondsForDonePopup = 3;
        public int ScanIntervalMs = 2000;
        // Green as soon as a session is done (0). A session sometimes ends its turn for a few seconds while its
        // helpers keep working; anyone who'd rather not see those brief greens can make pets wait this many quiet
        // seconds first. Turning yellow or red is always immediate.
        public int GreenAfterSeconds = 0;
        public int FullWalkSeconds = 60;    // how often the whole window is walked again (the scans between read only the session list)
        public string[] ProcessNames = new string[] { "claude" };
        // Seen in Claude 6.28899 (2026-11-28): the composer's "Stop" / "Stop response" button while a reply is
        // being written, and " Running" at the end of a sidebar session row's name for every busy session.
        public string[] WorkingButtons = new string[] { "Stop response", "Stop" };
        public string[] WorkingRows = new string[] { "Running" };
        // A question card shows Skip / Submit / Other. Allow / Deny are for tool approval prompts.
        public string[] NeedsButtons = new string[] { "Allow once", "Allow always", "Always allow", "Allow for this chat", "Allow", "Deny", "Skip" };
        // "Awaiting input" seen while a question card was open; a finished session says "Unread response" (= green).
        public string[] NeedsRows = new string[] { "Awaiting*", "Needs input", "Needs approval", "Waiting for you" };
        public string[] DoneRows = new string[] { "Unread response" };
        // What Claude adds after the status: a session running in the cloud (started from a phone, say) is
        // "<title> Running Cloud".
        public string[] RowBadges = new string[] { "Cloud" };
        public bool ShowClaude = true;    // pets for Claude's sessions
        public bool ShowTerminal = true;  // pets for Claude Code sessions in a terminal
        public bool ShowChatGpt = true;   // pets for ChatGPT's tasks
        public bool MainPet = false;      // the overall pet; shown anyway while there are no session pets
        public string WorkingMotion = "dance";   // yellow pets: "dance", "pulse" (fade bright to dark and back) or "still"
        public string NeedsMotion = "wave";      // red pets: "wave" (hop and wave until you answer), "pulse" or "still"
        public bool BlinkDone = false;     // green "done, unread" pets turn white for a moment every few seconds
        public bool ReadSessionLogs = true; // also read Claude Code's session log files, which keep updating while Claude is minimized
        public bool SortPets = false;        // keep pets in color order: red, yellow, green (left to right)
        public bool RepeatDoneSound = false; // repeat the "done" chime every 10 s until you look at the finished session
        public bool Speak = false;           // say alerts out loud
        public string Voice = "";            // a Windows voice by name; empty = Windows' default
        public int VoiceVolume = 80, ChimeVolume = 50;   // 0-100
        public string ClaudePet = "tv", ChatGptPet = "blob";   // one of Figure.Names
        public string Colors = "standard";   // one of Palette.Names
        public string OwnColors = TaskAlert.Palette.Standard;   // for "custom": working, needs you, done
        public Palette Palette() { return TaskAlert.Palette.Of(Colors, OwnColors); }
        public bool QuietHours = false;      // no chimes between QuietFrom and QuietTo
        public string QuietFrom = "23:00", QuietTo = "08:00";
        public bool QuietPopups = false;     // quiet hours hide the pop-ups too, not only the sounds
        public int RemoveDoneHours = 0;      // finished pets you've looked at go away by themselves after this long; 0 = never
        public string[] Muted = new string[0];   // sessions with no pop-ups or chimes
        public string[] Kept = new string[0];    // sessions whose pets "Remove Finished Pets" leaves alone
        public bool KeepLog = false;             // write log.txt, for troubleshooting
        public bool HideNames = true;            // keep session names out of log.txt
        public bool PrivateMode = false;         // "Session 1" instead of names on the pets, pop-ups, voice, menu and deck
        public bool HideWhileSharing = true;     // like private mode, while a browser shares the screen
        public bool SaveNames = true;            // off: pets, and which ones are muted or kept, are forgotten when TaskAlert closes
        public string Shortcut = "";             // opens the next one that needs you, like "ctrl+alt+k"; empty = none
        public int LogDays = 7;                  // the log turns itself off, and is deleted, this many days after it was turned on; 0 = never
        public string LogSince = "";             // the day it was turned on
        public string ClaudeVersion = "";        // the Claude app version last seen, to notice updates

        // "23:00" -> minutes after midnight, or -1.
        public static int ParseTime(string v)
        {
            string[] p = (v ?? "").Split(':', '.');   // "23.05" is how some countries write it
            int h, m;
            if (p.Length == 2 && int.TryParse(p[0], out h) && int.TryParse(p[1], out m) && h >= 0 && h < 24 && m >= 0 && m < 60) return h * 60 + m;
            return -1;
        }

        // Turns the log off once its time is up. True if something changed, and needs saving.
        public bool CheckLogTime(DateTime now)
        {
            System.Globalization.CultureInfo plain = System.Globalization.CultureInfo.InvariantCulture;
            if (!KeepLog) { bool had = LogSince.Length > 0; LogSince = ""; return had; }
            DateTime since;
            if (!DateTime.TryParseExact(LogSince, "yyyy-MM-dd", plain, System.Globalization.DateTimeStyles.None, out since) || since > now)
            {
                LogSince = now.ToString("yyyy-MM-dd", plain);
                return true;
            }
            if (LogDays <= 0 || now < since.AddDays(LogDays)) return false;
            KeepLog = false; LogSince = "";
            return true;
        }

        public bool InQuietHours()
        {
            if (!QuietHours) return false;
            int a = ParseTime(QuietFrom), b = ParseTime(QuietTo);
            if (a < 0 || b < 0 || a == b) return false;
            int now = DateTime.Now.Hour * 60 + DateTime.Now.Minute;
            return a < b ? now >= a && now < b : now >= a || now < b;   // over midnight
        }

        public bool PopupNow() { return Popups && !(QuietPopups && InQuietHours()); }
        public bool SpeakNow() { return Speak && !InQuietHours(); }
        public bool ChimeNow() { return Sounds && !InQuietHours(); }

        public static bool InList(string[] list, string title)
        {
            foreach (string x in list) if (x == title) return true;
            return false;
        }

        public static string[] WithItem(string[] list, string title, bool on)
        {
            List<string> l = new List<string>();
            foreach (string x in list) if (x != title) l.Add(x);
            if (on) l.Add(title);
            return l.ToArray();
        }

        public static string[] Renamed(string[] list, string from, string to)
        {
            string[] r = (string[])list.Clone();
            for (int i = 0; i < r.Length; i++) if (r[i] == from) r[i] = to;
            return r;
        }

        // Session names are saved encrypted with Windows' own data protection (DPAPI): only this Windows account can
        // read them. Names typed in by hand are plain text; they're read, then encrypted.
        const string SealMark = "enc:";
        static readonly byte[] SealFor = Encoding.UTF8.GetBytes("TaskAlert session names");
        public static bool IsSealed(string v) { return v.Length == 0 || v.StartsWith(SealMark, StringComparison.Ordinal); }
        public static string Seal(string v)
        {
            if (v.Length == 0) return "";
            try { return SealMark + Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(v), SealFor, DataProtectionScope.CurrentUser)); }
            catch (Exception ex) { Log.Write("names: couldn't encrypt them, so they weren't saved: " + ex.GetType().Name); return ""; }
        }
        public static string Unseal(string v)
        {
            if (!v.StartsWith(SealMark, StringComparison.Ordinal)) return v;
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(v.Substring(SealMark.Length)), SealFor, DataProtectionScope.CurrentUser)); }
            catch (Exception ex) { Log.Write("names: couldn't read the saved ones: " + ex.GetType().Name); return ""; }
        }

        const int CurrentVersion = 1;   // for later versions that need to change old values
        int version = 0;

        // The value if it's one of these, else the first, which is the default.
        static string OneOf(string v, params string[] known)
        {
            v = v.ToLowerInvariant();
            return Array.IndexOf(known, v) >= 0 ? v : known[0];
        }

        static string testDir = null;   // set only by the tests, so they never touch your real settings
        public static string Dir { get { return testDir ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskAlert"); } }
        public static string FilePath { get { return Path.Combine(Dir, "settings.ini"); } }

        static string[] SplitList(string v)
        {
            List<string> l = new List<string>();
            foreach (string p in v.Split('|')) { string t = p.Trim(); if (t.Length > 0 && l.Count < 500) l.Add(t); }
            return l.ToArray();
        }

        // Words to look for in Claude's window. "*" or a single letter would match everything: those are dropped,
        // and if nothing usable is left, the built-in list stays.
        static string[] Words(string v, string[] builtIn)
        {
            List<string> l = new List<string>();
            foreach (string w in SplitList(v)) if (w.TrimEnd('*').Trim().Length >= 2 && w.Length <= 200 && l.Count < 100) l.Add(w);
            return l.Count > 0 || v.Length == 0 ? l.ToArray() : builtIn;
        }

        // Session names in a list: "|" separates them, so one inside a name is written as %7C.
        static string[] Names(string v)
        {
            string[] l = SplitList(v);
            for (int i = 0; i < l.Length; i++) l[i] = CleanName(l[i].Replace("%7C", "|").Replace("%25", "%"));
            return l;
        }
        static string JoinNames(string[] names)
        {
            string[] l = new string[names.Length];
            for (int i = 0; i < l.Length; i++) l[i] = CleanName(names[i]).Replace("%", "%25").Replace("|", "%7C");
            return string.Join("|", l);
        }

        // One line of plain text: line breaks and other control characters become spaces (a session's name could
        // otherwise add lines of its own to settings.ini), and the marks that make text read backwards are dropped.
        public static string CleanText(string s, int max)
        {
            if (s == null) return null;
            StringBuilder sb = null;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool turn = (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069');
                bool bad = turn || char.IsControl(c) || c == '\u2028' || c == '\u2029';
                if (bad && sb == null) sb = new StringBuilder(s, 0, i, s.Length);
                if (sb != null && !turn) sb.Append(bad ? ' ' : c);
            }
            if (sb != null) s = sb.ToString();
            return s.Length > max ? s.Substring(0, max) : s;
        }
        public static string CleanName(string s) { return s == null ? null : CleanText(s, 500).Trim(); }

        static int Between(int n, int min, int max) { return Math.Max(min, Math.Min(max, n)); }

        // Couldn't be read just now (locked, or half saved by an editor): these are defaults, so they're never saved over
        // the file, and names stay hidden until it can be read.
        public bool Unread = false;

        public static Settings Load()
        {
            for (int i = 0; i < 4; i++)
            {
                Settings s = TryLoad(false);
                if (!s.Unread) return s;
                Thread.Sleep(100);
            }
            return TryLoad(true);
        }

        static Settings NotRead() { Settings s = new Settings(); s.Unread = true; s.PrivateMode = true; s.version = CurrentVersion; return s; }

        public static Settings TryLoad(bool emptyIsFine)
        {
            Settings s = new Settings();
            try
            {
                if (!File.Exists(FilePath)) { s.version = CurrentVersion; s.Save(); return s; }
                string text = SafeFile.ReadSmall(FilePath, 1 << 20);
                if (text == null)
                {
                    // Over 1 MB: not something this app wrote. Set it aside and start with the defaults.
                    string aside = Path.Combine(Dir, "settings.bad.ini");
                    try { File.Delete(aside); } catch { }
                    File.Move(FilePath, aside);
                    s.version = CurrentVersion; s.Save(); return s;
                }
                if (!emptyIsFine && text.Trim().Length == 0) return NotRead();
                Dictionary<string, string[]> lists = new Dictionary<string, string[]>();
                HashSet<string> seen = new HashSet<string>();
                bool plain = false;
                foreach (string raw in text.Split('\n'))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#") || line.StartsWith(";")) continue;
                    int eq = line.IndexOf('=');
                    if (eq < 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                    seen.Add(k);
                    string v = line.Substring(eq + 1).Trim();
                    bool on = v == "1" || v.ToLowerInvariant() == "true" || v.ToLowerInvariant() == "yes";
                    int n;
                    switch (k)
                    {
                        case "popups": s.Popups = on; break;
                        case "sounds": s.Sounds = on; break;
                        case "showclaude": s.ShowClaude = on; break;
                        case "showterminal": s.ShowTerminal = on; break;
                        case "hidewhilesharing": s.HideWhileSharing = on; break;
                        case "savenames": s.SaveNames = on; break;
                        case "shortcut": s.Shortcut = KeyShortcut.Name(KeyShortcut.Parse(v)); break;
                        case "showchatgpt": s.ShowChatGpt = on; break;
                        case "mainpet": s.MainPet = on; break;
                        case "workingmotion": s.WorkingMotion = OneOf(v, "dance", "pulse", "still"); break;
                        case "needsmotion": s.NeedsMotion = OneOf(v, "wave", "pulse", "still"); break;
                        case "blinkdone": s.BlinkDone = on; break;
                        case "readsessionlogs": s.ReadSessionLogs = on; break;
                        case "repeatdonesound": s.RepeatDoneSound = on; break;
                        case "speak": s.Speak = on; break;
                        case "voice": s.Voice = CleanText(v, 200); break;
                        case "voicevolume": if (int.TryParse(v, out n)) s.VoiceVolume = Math.Max(0, Math.Min(100, n)); break;
                        case "chimevolume": if (int.TryParse(v, out n)) s.ChimeVolume = Math.Max(0, Math.Min(100, n)); break;
                        case "sortpets": s.SortPets = on; break;
                        case "claudepet": s.ClaudePet = OneOf(v, Figure.Names); break;
                        case "chatgptpet": s.ChatGptPet = Array.IndexOf(Figure.Names, v.ToLowerInvariant()) < 0 ? "blob" : v.ToLowerInvariant(); break;
                        case "colors": s.Colors = OneOf(v, TaskAlert.Palette.Names); break;
                        case "owncolors": s.OwnColors = TaskAlert.Palette.Clean(v); break;
                        case "quiethours": s.QuietHours = on; break;
                        case "quietpopups": s.QuietPopups = on; break;
                        case "removedonehours": if (int.TryParse(v, out n)) s.RemoveDoneHours = Between(n, 0, 8760); break;
                        case "quietfrom": if (ParseTime(v) >= 0) s.QuietFrom = v; break;
                        case "quietto": if (ParseTime(v) >= 0) s.QuietTo = v; break;
                        case "muted": plain |= !IsSealed(v); s.Muted = Names(Unseal(v)); break;
                        case "kept": plain |= !IsSealed(v); s.Kept = Names(Unseal(v)); break;
                        case "keeplog": s.KeepLog = on; break;
                        case "hidenames": s.HideNames = on; break;
                        case "privatemode": s.PrivateMode = on; break;
                        case "logsince": s.LogSince = CleanText(v, 20); break;
                        case "logdays": if (int.TryParse(v, out n)) s.LogDays = Between(n, 0, 3650); break;
                        case "claudeversion": s.ClaudeVersion = CleanText(v, 100); break;
                        case "donerows": lists["dr"] = Words(v, s.DoneRows); break;
                        case "onlywhenunfocused": s.OnlyWhenUnfocused = on; break;
                        case "minsecondsfordonepopup": if (int.TryParse(v, out n)) s.MinSecondsForDonePopup = Between(n, 0, 86400); break;
                        case "scanintervalms": if (int.TryParse(v, out n) && n >= 250) s.ScanIntervalMs = Between(n, 250, 60000); break;
                        case "greenafterseconds": if (int.TryParse(v, out n) && n >= 0) s.GreenAfterSeconds = Between(n, 0, 3600); break;
                        case "fullwalkseconds": if (int.TryParse(v, out n) && n >= 15) s.FullWalkSeconds = Between(n, 15, 3600); break;
                        case "processnames": s.ProcessNames = Words(v, s.ProcessNames); if (s.ProcessNames.Length == 0) s.ProcessNames = new string[] { "claude" }; break;
                        case "settingsversion": int.TryParse(v, out s.version); break;
                        case "workingbuttons": lists["wb"] = Words(v, s.WorkingButtons); break;
                        case "workingrows": lists["wr"] = Words(v, s.WorkingRows); break;
                        case "needsbuttons": lists["nb"] = Words(v, s.NeedsButtons); break;
                        case "rowbadges": s.RowBadges = Words(v, s.RowBadges); break;
                        case "needsrows": lists["nr"] = Words(v, s.NeedsRows); break;
                    }
                }
                string[] l;
                if (lists.TryGetValue("wb", out l)) s.WorkingButtons = l;
                if (lists.TryGetValue("wr", out l)) s.WorkingRows = l;
                if (lists.TryGetValue("nb", out l)) s.NeedsButtons = l;
                if (lists.TryGetValue("nr", out l)) s.NeedsRows = l;
                if (lists.TryGetValue("dr", out l)) s.DoneRows = l;
                bool old = s.version < CurrentVersion;
                s.version = CurrentVersion;
                // Write back any options this file doesn't list yet, so every option can be seen and edited.
                foreach (string key in new string[] { "showclaude", "showchatgpt", "workingmotion", "needsmotion", "blinkdone", "readsessionlogs", "repeatdonesound", "speak", "voice", "voicevolume", "chimevolume", "sortpets", "colors", "quiethours", "greenafterseconds", "fullwalkseconds", "mainpet", "rowbadges", "hidenames", "privatemode", "logdays", "quietpopups", "removedonehours", "keeplog" })
                    if (old || plain || !seen.Contains(key)) { s.Save(); break; }
            }
            catch (IOException) { return NotRead(); }
            catch (UnauthorizedAccessException) { return NotRead(); }
            catch { }
            return s;
        }

        public void Save()
        {
            if (Unread) return;
            try
            {
                Directory.CreateDirectory(Dir);
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("# TaskAlert settings. Saved automatically; you can also edit by hand.");
                sb.AppendLine("# Lists use | between items. Button names are matched exactly (ignoring case);");
                sb.AppendLine("# end a name with * to match anything starting with it, e.g. Allow*");
                sb.AppendLine("# Rows = the status word at the end of a session's name in Claude's sidebar.");
                sb.AppendLine("# Muted and Kept hold session names, encrypted for your Windows account.");
                sb.AppendLine("SettingsVersion=" + CurrentVersion);
                sb.AppendLine("Popups=" + (Popups ? "1" : "0"));
                sb.AppendLine("Sounds=" + (Sounds ? "1" : "0"));
                sb.AppendLine("ShowClaude=" + (ShowClaude ? "1" : "0"));
                sb.AppendLine("ShowTerminal=" + (ShowTerminal ? "1" : "0"));
                sb.AppendLine("HideWhileSharing=" + (HideWhileSharing ? "1" : "0"));
                sb.AppendLine("SaveNames=" + (SaveNames ? "1" : "0"));
                sb.AppendLine("Shortcut=" + Shortcut);
                sb.AppendLine("ShowChatGpt=" + (ShowChatGpt ? "1" : "0"));
                sb.AppendLine("MainPet=" + (MainPet ? "1" : "0"));
                sb.AppendLine("WorkingMotion=" + WorkingMotion);
                sb.AppendLine("NeedsMotion=" + NeedsMotion);
                sb.AppendLine("BlinkDone=" + (BlinkDone ? "1" : "0"));
                sb.AppendLine("ReadSessionLogs=" + (ReadSessionLogs ? "1" : "0"));
                sb.AppendLine("RepeatDoneSound=" + (RepeatDoneSound ? "1" : "0"));
                sb.AppendLine("Speak=" + (Speak ? "1" : "0"));
                sb.AppendLine("Voice=" + Voice);
                sb.AppendLine("VoiceVolume=" + VoiceVolume);
                sb.AppendLine("ChimeVolume=" + ChimeVolume);
                sb.AppendLine("SortPets=" + (SortPets ? "1" : "0"));
                sb.AppendLine("ClaudePet=" + ClaudePet);
                sb.AppendLine("ChatGptPet=" + ChatGptPet);
                sb.AppendLine("Colors=" + Colors);
                sb.AppendLine("OwnColors=" + OwnColors);
                sb.AppendLine("QuietHours=" + (QuietHours ? "1" : "0"));
                sb.AppendLine("QuietPopups=" + (QuietPopups ? "1" : "0"));
                sb.AppendLine("RemoveDoneHours=" + RemoveDoneHours);
                sb.AppendLine("QuietFrom=" + QuietFrom);
                sb.AppendLine("QuietTo=" + QuietTo);
                sb.AppendLine("Muted=" + (SaveNames ? Seal(JoinNames(Muted)) : ""));
                sb.AppendLine("Kept=" + (SaveNames ? Seal(JoinNames(Kept)) : ""));
                sb.AppendLine("KeepLog=" + (KeepLog ? "1" : "0"));
                sb.AppendLine("HideNames=" + (HideNames ? "1" : "0"));
                sb.AppendLine("PrivateMode=" + (PrivateMode ? "1" : "0"));
                sb.AppendLine("LogDays=" + LogDays);
                sb.AppendLine("LogSince=" + LogSince);
                sb.AppendLine("ClaudeVersion=" + ClaudeVersion);
                sb.AppendLine("OnlyWhenUnfocused=" + (OnlyWhenUnfocused ? "1" : "0"));
                sb.AppendLine("MinSecondsForDonePopup=" + MinSecondsForDonePopup);
                sb.AppendLine("ScanIntervalMs=" + ScanIntervalMs);
                sb.AppendLine("GreenAfterSeconds=" + GreenAfterSeconds);
                sb.AppendLine("FullWalkSeconds=" + FullWalkSeconds);
                sb.AppendLine("ProcessNames=" + string.Join("|", ProcessNames));
                sb.AppendLine("WorkingButtons=" + string.Join("|", WorkingButtons));
                sb.AppendLine("WorkingRows=" + string.Join("|", WorkingRows));
                sb.AppendLine("NeedsButtons=" + string.Join("|", NeedsButtons));
                sb.AppendLine("NeedsRows=" + string.Join("|", NeedsRows));
                sb.AppendLine("DoneRows=" + string.Join("|", DoneRows));
                sb.AppendLine("RowBadges=" + string.Join("|", RowBadges));
                SafeFile.Write(FilePath, sb.ToString());
            }
            catch { }
        }

        public static bool Matches(string name, string[] patterns)
        {
            foreach (string p in patterns)
            {
                if (p.EndsWith("*"))
                {
                    if (name.StartsWith(p.Substring(0, p.Length - 1), StringComparison.OrdinalIgnoreCase)) return true;
                }
                else if (string.Equals(name, p, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // Cuts what follows the status in a row's name: badges like "Cloud", and "Merged · 2 pull requests".
        static readonly System.Text.RegularExpressions.Regex pullRequests =
            new System.Text.RegularExpressions.Regex(@" (Open|Draft|Merged|Closed) \S \d+ pull requests?$");
        public static string WithoutBadges(string name, string[] badges)
        {
            for (bool cut = true; cut; )
            {
                cut = false;
                foreach (string b in badges)
                    if (name.EndsWith(" " + b, StringComparison.OrdinalIgnoreCase)) { name = name.Substring(0, name.Length - b.Length - 1); cut = true; }
                string rest = pullRequests.Replace(name, "");
                if (rest != name) { name = rest; cut = true; }
            }
            return name;
        }

        // Sidebar rows are named "<session title> <status>", e.g. "[In Progress] TaskAlert Running".
        // A pattern ending in * also matches when more text follows the status. Capitals count: "awaiting" in the
        // middle of a session's own name isn't a status.
        public static bool RowMatches(string name, string[] statuses)
        {
            foreach (string p in statuses)
            {
                if (p.EndsWith("*"))
                {
                    if (name.IndexOf(" " + p.Substring(0, p.Length - 1), StringComparison.Ordinal) >= 0) return true;
                }
                else if (name.EndsWith(" " + p, StringComparison.Ordinal)) return true;
            }
            return false;
        }

        static bool StartsWithAny(string rest, string[] statuses)
        {
            foreach (string p in statuses)
                if (p.EndsWith("*") ? rest.StartsWith(p.TrimEnd('*'), StringComparison.Ordinal) : rest == p) return true;
            return false;
        }

        // A session started by another session shows that under its name in the sidebar ("<title> Started by
        // Claude from <other session>"); the session itself is just <title>, as in its log.
        public static string CleanTitle(string title)
        {
            int i = title.IndexOf(" Started by Claude from ", StringComparison.Ordinal);
            return i > 0 ? title.Substring(0, i).Trim() : title;
        }

        public static string RowTitle(string name, string[] statuses)
        {
            foreach (string p in statuses)
            {
                string t = p.TrimEnd('*');
                int i = name.LastIndexOf(" " + t, StringComparison.Ordinal);
                if (i > 0) return name.Substring(0, i).Trim();
            }
            return name;
        }

        // A sidebar row's session name, and its status (needs, working, done, or null). A row that reads exactly like
        // a known session has no status, whatever words are in it.
        public string ReadRow(string row, ICollection<string> titles, out string status)
        {
            status = null;
            string plain = WithoutBadges(row, RowBadges);
            if (titles.Contains(row)) return row;
            if (!titles.Contains(CleanTitle(plain)))
            {
                // A known name followed by a status: whatever words are in the name itself don't count.
                string known = "";
                foreach (string t in titles) if (t.Length > known.Length && plain.StartsWith(t + " ", StringComparison.Ordinal)) known = t;
                if (known.Length > 0)
                {
                    string rest = plain.Substring(known.Length + 1);
                    status = StartsWithAny(rest, NeedsRows) ? "needs" : StartsWithAny(rest, WorkingRows) ? "working" : StartsWithAny(rest, DoneRows) ? "done" : null;
                    if (status != null) return known;
                }
                string[] pats = null;
                if (RowMatches(plain, NeedsRows)) { status = "needs"; pats = NeedsRows; }
                else if (RowMatches(plain, WorkingRows)) { status = "working"; pats = WorkingRows; }
                else if (RowMatches(plain, DoneRows)) { status = "done"; pats = DoneRows; }
                if (pats != null) plain = RowTitle(plain, pats);
            }
            return CleanName(CleanTitle(plain));
        }
    }
}
