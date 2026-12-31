using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Straznik
{
    // Bait files: nobody needs them, so whoever opens them is searching your documents.
    public static class Decoys
    {
        private const string Text = "This is a decoy file made by Straznik (https://github.com/Grypa-JJ/straznik).\r\nIt contains no real data. Programs that open it are reported.\r\nTo remove it, turn off \"Decoy files\" in Straznik.\r\n";

        public static List<string> Paths()
        {
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return string.IsNullOrEmpty(docs) ? new List<string>() : FileRules.DecoyNames.Select(n => Path.Combine(docs, n)).ToList();
        }

        public static void Place()
        {
            foreach (string f in Paths())
                try { if (!File.Exists(f)) { File.WriteAllText(f, Text); File.SetAttributes(f, FileAttributes.Hidden | FileAttributes.NotContentIndexed); } }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }

        public static void Remove()
        {
            foreach (string f in Paths())
                try { if (File.Exists(f) && File.ReadAllText(f) == Text) { File.SetAttributes(f, FileAttributes.Normal); File.Delete(f); } }   // never a file with other contents
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
        }
    }

    // Everything that starts together with Windows, plus browser extensions. Malware adds itself here to survive a restart.
    public static class Autostart
    {
        private static string FileName { get { return Path.Combine(Store.Dir, "autostart.txt"); } }

        public static List<string> Snapshot()
        {
            HashSet<string> r = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (RegistryKey h in new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (string s in new string[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
                    @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce" })
                    using (RegistryKey k = Open(h, s)) if (k != null) foreach (string n in k.GetValueNames()) r.Add(Line("startup entry", n, k.GetValue(n) as string));
            using (RegistryKey k = Open(Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon"))
                if (k != null) foreach (string n in new string[] { "Shell", "Userinit" }) r.Add(Line("logon program", n, k.GetValue(n) as string));
            foreach (Environment.SpecialFolder f in new Environment.SpecialFolder[] { Environment.SpecialFolder.Startup, Environment.SpecialFolder.CommonStartup })
                foreach (string p in Files(Environment.GetFolderPath(f), false)) if (!p.EndsWith("desktop.ini", StringComparison.OrdinalIgnoreCase)) r.Add(Line("startup folder", Path.GetFileName(p), p));
            Services(r);
            string tasks = Path.Combine(Environment.SystemDirectory, "Tasks");
            foreach (string p in Files(tasks, true)) r.Add(Line("scheduled task", p.Substring(tasks.Length), Command(p)));
            Extensions(r);
            return r.ToList();
        }

        private static string Line(string kind, string name, string what) { return kind + "\t" + Clean(name) + "\t" + Clean(what); }
        private static string Clean(string s) { return (s ?? "").Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ').Trim(); }
        private static RegistryKey Open(RegistryKey h, string s) { try { return h.OpenSubKey(s); } catch (System.Security.SecurityException) { return null; } }

        private static IEnumerable<string> Files(string dir, bool deep)
        {
            List<string> l = new List<string>(); Stack<string> st = new Stack<string>();
            if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) st.Push(dir);
            while (st.Count > 0)
            {
                string d = st.Pop();
                try { l.AddRange(Directory.GetFiles(d)); if (deep) foreach (string s in Directory.GetDirectories(d)) st.Push(s); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return l;
        }

        private static void Services(HashSet<string> r)
        {
            using (RegistryKey k = Open(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Services"))
            {
                if (k == null) return;
                foreach (string n in k.GetSubKeyNames())
                    using (RegistryKey s = Open(k, n))
                    {
                        if (s == null || !(s.GetValue("Start") is int) || !(s.GetValue("Type") is int)) continue;
                        int start = (int)s.GetValue("Start"), type = (int)s.GetValue("Type");
                        if (start > 2 || (type & 0x80) != 0) continue;       // 0x80: per-user copies of a service, renamed at every logon
                        r.Add(Line((type & 0x30) != 0 ? "service" : "driver", n, s.GetValue("ImagePath") as string));
                    }
            }
        }

        private static string Command(string task)
        {
            try
            {
                string t = File.ReadAllText(task);
                Match c = Regex.Match(t, "<Command>(.*?)</Command>", RegexOptions.Singleline), a = Regex.Match(t, "<Arguments>(.*?)</Arguments>", RegexOptions.Singleline);
                return System.Net.WebUtility.HtmlDecode(c.Groups[1].Value + " " + a.Groups[1].Value);
            }
            catch (IOException) { return ""; }
            catch (UnauthorizedAccessException) { return ""; }
        }

        private static void Extensions(HashSet<string> r)
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach (string b in new string[] { @"Google\Chrome\User Data", @"Microsoft\Edge\User Data", @"BraveSoftware\Brave-Browser\User Data" })
            {
                string root = Path.Combine(local, b);
                if (!Directory.Exists(root)) continue;
                try
                {
                    foreach (string profile in Directory.GetDirectories(root))
                    {
                        string ext = Path.Combine(profile, "Extensions");
                        if (!Directory.Exists(ext)) continue;
                        foreach (string d in Directory.GetDirectories(ext))
                            if (Path.GetFileName(d).Length == 32) r.Add(Line("browser extension", Path.GetFileName(d), b.Split('\\')[1] + " / " + Path.GetFileName(profile)));
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        // Saves the current state and returns what was added since the last time. The first run only remembers.
        // The administrator sees more entries, so an entry is new only if this mode has been compared before.
        public static List<string> Added(List<string> now, bool admin)
        {
            string mode = admin ? "#admin" : "#user";
            HashSet<string> old = new HashSet<string>(File.Exists(FileName) ? File.ReadAllLines(FileName, Encoding.UTF8) : new string[0], StringComparer.OrdinalIgnoreCase);
            List<string> added = old.Contains(mode) ? now.Where(x => !old.Contains(x)).ToList() : new List<string>();
            if (added.Count == 0 && old.Contains(mode) && old.Count <= now.Count + 2) return added;
            HashSet<string> keep = new HashSet<string>(now, StringComparer.OrdinalIgnoreCase); keep.Add(mode);
            if (old.Contains("#admin")) keep.Add("#admin");
            if (old.Contains("#user")) keep.Add("#user");
            if (!admin && old.Contains("#admin")) keep.UnionWith(old);       // do not forget what only the administrator can see
            Directory.CreateDirectory(Store.Dir);
            File.WriteAllLines(FileName, keep.ToArray(), Encoding.UTF8);
            return added;
        }
    }

    // Notices when a copied wallet address or account number is replaced by a different one: a common way to steal transfers.
    public sealed class ClipGuard
    {
        private static readonly Regex[] Kinds = {
            new Regex(@"^(?:bc1[a-z0-9]{25,87}|[13][1-9A-HJ-NP-Za-km-z]{25,34})$"), new Regex(@"^0x[0-9a-fA-F]{40}$"), new Regex(@"^T[1-9A-HJ-NP-Za-km-z]{33}$"),
            new Regex(@"^(?:PL)?\d{26}$") };
        private int kind = -1, owner; private string text; private DateTime at;

        // Returns true when the new contents look like a swap: same kind, different value, another program, almost at once.
        public bool Swapped(string s, int pid, DateTime now)
        {
            string t = s == null || s.Length > 120 ? "" : Regex.Replace(s, @"\s", "");
            int k = Array.FindIndex(Kinds, r => r.IsMatch(t));
            bool bad = k >= 0 && k == kind && t != text && pid != owner && (now - at).TotalSeconds <= 3;
            kind = k; text = k >= 0 ? t : null; owner = pid; at = now;
            return bad;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll")]
        public static extern bool AddClipboardFormatListener(IntPtr h);

        public static int OwnerPid() { int pid; IntPtr h = GetClipboardOwner(); if (h == IntPtr.Zero) return 0; GetWindowThreadProcessId(h, out pid); return pid; }
    }

    // Past events, so they are still in the window after a restart.
    public static class History
    {
        private static string FileName { get { return Path.Combine(Store.Dir, "events.tsv"); } }

        public static void Add(Incident i, string status) { Add(i, status, Plain.What(i)); }

        public static void Add(Incident i, string status, string main)
        {
            Directory.CreateDirectory(Store.Dir);
            File.AppendAllText(FileName, string.Join("\t", new string[] { i.When.ToString("yyyy-MM-dd HH:mm:ss"), i.Program.Path.Length == 0 ? i.Program.File : i.Program.Path, ((int)i.Risk).ToString(), i.Score.ToString(), main.Replace('\t', ' '), status, i.ReportPath ?? "" }) + "\r\n", new UTF8Encoding(false));
        }

        private static List<string[]> Read(string file, int columns)
        {
            if (!File.Exists(file)) return new List<string[]>();
            return File.ReadAllLines(file, Encoding.UTF8).Select(x => x.Split('\t')).Where(x => x.Length == columns).ToList();
        }

        public static List<string[]> Last(int n) { List<string[]> l = Read(FileName, 7); return l.Skip(Math.Max(0, l.Count - n)).ToList(); }

        // An event from the history, or null if the line is damaged.
        public static Incident Parse(string[] h)
        {
            int risk; DateTime when = At(h[0]);
            if (when == DateTime.MinValue || !int.TryParse(h[2], out risk) || h[1].IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            Incident i = new Incident();
            i.When = when; i.Program = new ProgramFacts(); i.Program.Path = Path.IsPathRooted(h[1]) ? h[1] : ""; i.Program.File = Path.GetFileName(h[1]); i.Risk = risk >= 2 ? Risk.Block : Risk.Warning; i.ReportPath = h[6];
            return i;
        }

        // Programs that would have been frozen since the given day: path -> how many times.
        public static Dictionary<string, int> WouldFreeze(DateTime since)
        {
            Dictionary<string, int> d = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] h in Read(FileName, 7).Where(x => x[5] == "would freeze" && At(x[0]) >= since)) { int n; d.TryGetValue(h[1], out n); d[h[1]] = n + 1; }
            return d;
        }

        private static DateTime At(string s) { DateTime t; return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t) ? t : DateTime.MinValue; }

        // What you decided about an event: the only way to know how often Straznik is wrong. Never leaves the computer.
        private static string Decisions { get { return Path.Combine(Store.Dir, "decisions.tsv"); } }
        private static string Time { get { return Path.Combine(Store.Dir, "protection-time.tsv"); } }

        public static void Decide(Incident i, string decision)
        {
            Note(Decisions, i.Program.Path + "\t" + decision);
        }

        public static void Ran(int minutes) { Note(Time, minutes.ToString()); }

        // Counting must never get in the way of protection, so a file that cannot be written is skipped.
        private static void Note(string file, string text)
        {
            try { Directory.CreateDirectory(Store.Dir); File.AppendAllText(file, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\t" + text + "\r\n", new UTF8Encoding(false)); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public static Totals Count(DateTime since)
        {
            Totals t = new Totals();
            foreach (string[] h in Read(FileName, 7).Where(x => At(x[0]) >= since))
                if (h[5] == "frozen") t.Frozen++; else if (h[5] == "would freeze") t.Would++; else t.Warnings++;
            foreach (string[] d in Read(Decisions, 3).Where(x => At(x[0]) >= since))
                if (d[2] == "undone") t.Undone++; else if (d[2] == "ended") t.Ended++;
            t.Hours = Read(Time, 2).Where(x => At(x[0]) >= since).Sum(x => { int m; return int.TryParse(x[1], out m) ? Math.Max(0, Math.Min(m, 15)) : 0; }) / 60;
            return t;
        }
    }

    public sealed class Totals { public int Warnings, Frozen, Would, Undone, Ended, Hours; }
}
