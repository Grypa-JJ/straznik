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

        public static void Add(Incident i, string status)
        {
            Directory.CreateDirectory(Store.Dir);
            string main = i.Reasons.OrderByDescending(r => r.Points).First().Text;
            File.AppendAllText(FileName, string.Join("\t", new string[] { i.When.ToString("yyyy-MM-dd HH:mm:ss"), i.Program.Path, ((int)i.Risk).ToString(), i.Score.ToString(), main.Replace('\t', ' '), status, i.ReportPath ?? "" }) + "\r\n", new UTF8Encoding(false));
        }

        public static List<string[]> Last(int n)
        {
            if (!File.Exists(FileName)) return new List<string[]>();
            string[] l = File.ReadAllLines(FileName, Encoding.UTF8);
            return l.Skip(Math.Max(0, l.Length - n)).Select(x => x.Split('\t')).Where(x => x.Length == 7).ToList();
        }
    }
}
