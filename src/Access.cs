using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Straznik
{
    // One thing one program can do.
    public sealed class Access
    {
        public string App, Path, What, State, Name, Doubt, Settings;     // Path: the program file, or the family name of a Store app
        public DateTime Last;                                       // last use, if Windows records it
        public bool Package, Allowed, Records;                      // Records: Windows writes down when this one is used
        public ProgramFacts Program;
        public Taken Taken;                                         // taken away by Straznik
    }

    // Collects what programs are allowed to do from the places where Windows keeps it. Only reads.
    public static class AccessList
    {
        public const int UnusedDays = 90;
        public static readonly string Listens = L.N("accepts connections from the network");

        // Windows name of the permission, our name, page in Windows Settings.
        private static readonly string[][] Caps =
        {
            new[] { "webcam", L.N("camera"), "privacy-webcam" }, new[] { "microphone", L.N("microphone"), "privacy-microphone" }, new[] { "location", L.N("location"), "privacy-location" },
            new[] { "graphicsCaptureProgrammatic", L.N("screen capture"), "privacy-graphicscaptureprogrammatic" }, new[] { "graphicsCaptureWithoutBorder", L.N("screen capture without the yellow border"), "privacy-graphicscapturewithoutborder" },
            new[] { "broadFileSystemAccess", L.N("all your files"), "privacy-broadfilesystemaccess" }, new[] { "documentsLibrary", L.N("documents"), "privacy-documents" }, new[] { "picturesLibrary", L.N("pictures"), "privacy-pictures" },
            new[] { "videosLibrary", L.N("videos"), "privacy-videos" }, new[] { "musicLibrary", L.N("music"), "privacy-musiclibrary" }, new[] { "contacts", L.N("contacts"), "privacy-contacts" }, new[] { "appointments", L.N("calendar"), "privacy-calendar" },
            new[] { "email", L.N("email"), "privacy-email" }, new[] { "chat", L.N("messages"), "privacy-messaging" }, new[] { "phoneCallHistory", L.N("call history"), "privacy-callhistory" }, new[] { "phoneCall", L.N("phone calls"), "privacy-phonecalls" },
            new[] { "userNotificationListener", L.N("your notifications"), "privacy-notifications" }, new[] { "userAccountInformation", L.N("name and picture of your account"), "privacy-accountinfo" }, new[] { "userDataTasks", L.N("tasks"), "privacy-tasks" },
            new[] { "appDiagnostics", L.N("information about other apps"), "privacy-appdiagnostics" }, new[] { "radios", L.N("turning Bluetooth and other radios on and off"), "privacy-radios" }
        };

        public static List<Access> Collect(bool admin)
        {
            List<Access> r = new List<Access>();
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(Consent.Store)) if (k != null) FromConsent(r, k);
            Dictionary<string, string> names = StoreNames(); string nice;
            foreach (Access a in r) if (a.Package && names.TryGetValue(a.Path, out nice)) a.App = nice;
            FromAutostart(r, Autostart.Snapshot());
            try { FromFirewall(r, Firewall.Listening()); } catch (System.Runtime.InteropServices.COMException) { }
            if (admin) FromProcesses(r);
            foreach (Taken t in TakeAway.All())
            {
                Access a = New(Path.GetFileName(t.Program), t.Program, t.Kind == TakeAway.Listening ? Listens : L.N("starts with Windows"), null);
                a.State = L.N("taken away by Straznik"); a.Name = t.Name; a.Allowed = false; a.Taken = t; a.Last = t.When; r.Add(a);
            }
            foreach (Access a in r)
            {
                if (!a.Package) a.Program = Known(a.Path);
                a.Doubt = Doubt(a, DateTime.Now);
            }
            return r.OrderBy(a => a.Doubt == null).ThenBy(a => a.App, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.What).ToList();
        }

        // null: nothing can be said about the author. A shortcut or the empty stand-in for a Store app is not the program itself.
        public static ProgramFacts Known(string path)
        {
            try { if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || new FileInfo(path).Length == 0) return null; } catch (IOException) { return null; } catch (UnauthorizedAccessException) { return null; }
            ProgramFacts f = Facts.OfFile(path, 3000);
            return f.Signature == "unknown" ? null : f;
        }

        [System.Runtime.InteropServices.DllImport("shlwapi.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int SHLoadIndirectString(string source, StringBuilder result, uint max, IntPtr reserved);

        // Family name of a Store app -> the name people know. Windows keeps it as a pointer to a translated text.
        private static Dictionary<string, string> StoreNames()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                if (k != null)
                    foreach (string n in k.GetSubKeyNames())
                        using (RegistryKey p = k.OpenSubKey(n))
                        {
                            string name = p.GetValue("DisplayName") as string; int a = n.IndexOf('_'), b = n.LastIndexOf('_');
                            if (string.IsNullOrEmpty(name) || a <= 0 || b <= a) continue;
                            if (name[0] == '@') { StringBuilder t = new StringBuilder(512); name = SHLoadIndirectString(name, t, 512, IntPtr.Zero) == 0 ? t.ToString() : null; }
                            if (!string.IsNullOrEmpty(name) && !name.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase)) d[n.Substring(0, a) + n.Substring(b)] = name;
                        }
            return d;
        }

        // Most Store apps made from ordinary programs run without the limits of the Store.
        public static bool SeesAllFiles(string root)
        {
            try { string m = System.IO.Path.Combine(root, "AppxManifest.xml"); return !File.Exists(m) || File.ReadAllText(m).Contains("\"runFullTrust\""); }
            catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; }
        }

        public static void FromConsent(List<Access> r, RegistryKey store)
        {
            foreach (string[] c in Caps)
                using (RegistryKey k = store.OpenSubKey(c[0]))
                {
                    if (k == null) continue;
                    bool on = !"Deny".Equals(k.GetValue("Value") as string);
                    foreach (string n in k.GetSubKeyNames())
                        if (n != "NonPackaged") using (RegistryKey a = k.OpenSubKey(n))
                        {
                            string v = a.GetValue("Value") as string;
                            if (v == null) continue;                    // the app never asked for it
                            Access x = New(n.Substring(0, Math.Max(n.LastIndexOf('_'), 1)), n, c[1], "ms-settings:" + c[2]);
                            x.Package = true; x.Allowed = on && v == "Allow"; x.Last = LastUse(a); x.Records = Records(c[0]);
                            x.State = !on ? L.N("turned off for all apps") : v == "Allow" ? L.N("allowed") : v == "Deny" ? L.N("denied") : L.N("Windows asks you");
                            r.Add(x);
                        }
                    using (RegistryKey np = k.OpenSubKey("NonPackaged"))
                    {
                        if (np == null) continue;
                        bool desk = on && !"Deny".Equals(np.GetValue("Value") as string);
                        foreach (string n in np.GetSubKeyNames())
                            using (RegistryKey a = np.OpenSubKey(n))
                            {
                                string path = n.Replace('#', '\\');
                                if (!Sys.IsFullPath(path) || !File.Exists(path)) continue;       // the program was removed or moved
                                Access x = New(Path.GetFileName(path), path, c[1], "ms-settings:" + c[2]);
                                x.Allowed = desk; x.Last = LastUse(a); x.Records = true;
                                x.State = desk ? L.N("allowed, like all ordinary programs") : L.N("turned off for all ordinary programs");
                                r.Add(x);
                            }
                    }
                }
        }

        private static bool Records(string cap) { return cap == "webcam" || cap == "microphone" || cap == "location"; }

        private static DateTime LastUse(RegistryKey k)
        {
            object s = k.GetValue("LastUsedTimeStart"), e = k.GetValue("LastUsedTimeStop");
            long t = Math.Max(s is long ? (long)s : 0, e is long ? (long)e : 0);
            try { return t > 0 ? DateTime.FromFileTimeUtc(t).ToLocalTime() : DateTime.MinValue; } catch (ArgumentOutOfRangeException) { return DateTime.MinValue; }
        }

        private static Access New(string app, string path, string what, string settings) { Access a = new Access(); a.App = app; a.Path = path; a.What = what; a.Settings = settings; a.Allowed = true; return a; }

        // Lines come from Autostart.Snapshot: kind, name, command.
        public static void FromAutostart(List<Access> r, IEnumerable<string> lines)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string[] l in lines.Select(x => x.Split('\t')).Where(x => x.Length == 3))
            {
                string exe = ProgramOf(l[2]);
                if (exe == null || IsWindows(exe) || !seen.Add(l[0] + exe)) continue;
                Access a = New(Path.GetFileName(exe), exe, l[0] == "service" ? L.N("works in the background as a service") : l[0] == "driver" ? L.N("works in the background as a driver") : L.N("starts with Windows"), l[0] == "service" || l[0] == "driver" ? null : "ms-settings:startupapps");
                a.State = l[0]; a.Name = l[1]; r.Add(a);
            }
        }

        // The program a command line starts: "C:\a b\c.exe" /x, C:\a b\c.exe /x, %ProgramFiles%\c.exe.
        public static string ProgramOf(string command)
        {
            string c = Environment.ExpandEnvironmentVariables(command ?? "").Trim();
            if (c.StartsWith("\\??\\", StringComparison.Ordinal)) c = c.Substring(4);
            if (c.StartsWith("\\SystemRoot\\", StringComparison.OrdinalIgnoreCase)) c = Sys.WindowsDir + c.Substring(11);
            else if (c.StartsWith("system32\\", StringComparison.OrdinalIgnoreCase)) c = Path.Combine(Sys.WindowsDir, c);
            Match m = Regex.Match(c, "^\"([^\"]+)\"");
            if (m.Success) c = m.Groups[1].Value;
            else
            {
                m = Regex.Match(c, @"^(.*?\.(?:exe|sys|cmd|bat|vbs|lnk))(?:\s|$)", RegexOptions.IgnoreCase);
                if (m.Success) c = m.Groups[1].Value;
            }
            return Sys.IsFullPath(c) && File.Exists(c) ? c : null;
        }

        private static void FromFirewall(List<Access> r, List<string> exes)
        {
            foreach (string exe in exes.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                if (IsWindows(exe) || !File.Exists(exe)) continue;
                Access a = New(Path.GetFileName(exe), exe, Listens, "ms-settings:windowsdefender");
                a.State = L.N("allowed in Windows Firewall"); r.Add(a);
            }
        }

        private static void FromProcesses(List<Access> r)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
            {
                int pid = p.Id; p.Dispose();
                string exe = Sys.PathOf(pid);
                if (exe == null || IsWindows(exe) || Sys.IsService(pid) || !Sys.IsElevated(pid) || !seen.Add(exe)) continue;
                Access a = New(Path.GetFileName(exe), exe, L.N("administrator rights"), null);
                a.State = L.N("running with them now"); a.Last = DateTime.Now; r.Add(a);
            }
        }

        private static bool IsWindows(string exe) { return exe.StartsWith(Sys.WindowsDir + "\\", StringComparison.OrdinalIgnoreCase); }

        // Why this may be worth taking away. A guess, never a fact. null: nothing to say.
        public static string Doubt(Access a, DateTime now)
        {
            if (!a.Allowed) return null;
            if (a.Program != null)
            {
                if (a.Program.RiskyPlace) return L.N("The program runs from a temporary folder or Downloads.");
                if (!a.Program.Signed) return L.N("The author of the program is unknown: it has no valid signature.");
            }
            if (!a.Package || a.Path.EndsWith("_cw5n1h2txyewy", StringComparison.OrdinalIgnoreCase)) return null;       // ordinary programs have no switch of their own, and parts of Windows stay as they are
            if (a.Records && a.Last != DateTime.MinValue && (now - a.Last).TotalDays > UnusedDays) return L.N("Not used for more than 90 days.");
            if (a.Records && a.Last == DateTime.MinValue) return L.N("Allowed, but never used.");
            return null;
        }
    }

    // Recognises AI apps by the name of their program. Agents that run inside node.exe or python.exe are not recognised.
    public static class Ai
    {
        private static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "claude.exe", "chatgpt.exe", "codex.exe", "copilot.exe", "m365copilot.exe", "cursor.exe", "windsurf.exe", "trae.exe", "kiro.exe", "antigravity.exe", "perplexity.exe", "goose.exe", "opencode.exe",
              "ollama.exe", "ollama app.exe", "lm studio.exe", "jan.exe", "gpt4all.exe", "anythingllm.exe", "msty.exe", "koboldcpp.exe", "llama-server.exe" };
        public static bool Is(string exe) { return exe != null && Names.Contains(System.IO.Path.GetFileName(exe)); }
    }

    // Remembers what each program did, so that the app card can show it. Kinds and numbers only: no file names, and for browsers
    // no addresses, because that list would be your browsing history. Never leaves the computer.
    public sealed class Activity
    {
        public sealed class Row { public string What; public long Count; public DateTime First, Last; }
        private const int MaxHosts = 150, MaxPrograms = 2000, KeepDays = 90;
        private readonly Dictionary<string, Dictionary<string, Row>> all = new Dictionary<string, Dictionary<string, Row>>(StringComparer.OrdinalIgnoreCase);
        private bool changed;

        private static string FileName { get { return System.IO.Path.Combine(Store.Dir, "activity.tsv"); } }

        public void Read(string program, Sensitive s, DateTime now) { if (s.Kind != Kind.Archive) Add(program, "r:" + (s.Kind == Kind.Remote ? L.N("browser under remote control") : s.Label), 1, now); }

        public void Sent(string program, string address, int bytes, DateTime now)
        {
            Add(program, "s:", bytes, now);
            if (address != null && !FileRules.Browsers.Contains(System.IO.Path.GetFileName(program), StringComparer.OrdinalIgnoreCase)) Add(program, "s:" + address, bytes, now);
        }

        // What a program started by an AI app did. s: what it read, or null when it sent n bytes.
        public void Via(string boss, string file, Sensitive s, int n, DateTime now)
        {
            if (s != null && s.Kind == Kind.Archive) return;
            Add(boss, "v:" + file + "|" + (s == null ? "s:" : "r:" + s.Label), s == null ? n : 1, now);
        }

        // The version seen for the first time tells when the app was updated.
        public void Version(string program, string version, DateTime now) { if (!string.IsNullOrEmpty(version)) Add(program, "u:" + version.Replace('\t', ' '), 1, now); }
        // What the scanner found to be new in an app after an update.
        public void Found(string root, string text, DateTime now) { Add(root.TrimEnd('\\') + "\\", "c:" + text.Replace('\t', ' ').Replace("\r", "").Replace('\n', ' '), 1, now); }

        // The last update of the app, or null when only one version was seen so far.
        public static Row Update(List<Row> rows)
        {
            List<Row> v = rows.Where(r => r.What.StartsWith("u:", StringComparison.Ordinal)).OrderBy(r => r.First).ToList();
            return v.Count < 2 ? null : v[v.Count - 1];
        }

        private void Add(string program, string what, long n, DateTime now)
        {
            if (string.IsNullOrEmpty(program)) return;
            program = Sys.WithoutVersions(program);
            lock (all)
            {
                Dictionary<string, Row> d; Row r;
                if (!all.TryGetValue(program, out d)) { if (all.Count >= MaxPrograms) return; all[program] = d = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase); }
                if (!d.TryGetValue(what, out r))
                {
                    if (d.Count >= MaxHosts && what[0] == 's') { what = "s:" + Others; if (!d.TryGetValue(what, out r)) { r = null; } }
                    if (r == null && d.Count >= 2 * MaxHosts) return;
                    if (r == null) { r = new Row(); r.What = what; r.First = now; d[what] = r; }
                }
                r.Count += n; r.Last = now; changed = true;
            }
        }

        public static readonly string Others = L.N("(other addresses)");

        // Rows for all programs in a folder. What: "r:" + kind of file, "s:" the total sent, "s:" + address, "u:" + version, "c:" + change found by the scanner,
        // "v:" + program it started + "|" + "r:" + kind of file or "s:".
        public List<Row> In(string root)
        {
            root = Sys.WithoutVersions(root.TrimEnd('\\'));
            lock (all)
                return all.Where(p => p.Key.StartsWith(root + "\\", StringComparison.OrdinalIgnoreCase)).SelectMany(p => p.Value.Values).GroupBy(r => r.What, StringComparer.OrdinalIgnoreCase)
                    .Select(g => { Row r = new Row(); r.What = g.Key; r.Count = g.Sum(x => x.Count); r.First = g.Min(x => x.First); r.Last = g.Max(x => x.Last); return r; })
                    .OrderBy(r => r.What[0]).ThenByDescending(r => r.Count).ToList();
        }

        public void Load()
        {
            try
            {
                if (!File.Exists(FileName)) return;
                lock (all)
                    foreach (string[] c in File.ReadAllLines(FileName, Encoding.UTF8).Select(l => l.Split('\t')).Where(c => c.Length == 5))
                    {
                        long n; DateTime a, b;
                        if (!long.TryParse(c[2], out n) || !Date(c[3], out a) || !Date(c[4], out b) || c[1].Length < 2 || (DateTime.Now - b).TotalDays > KeepDays) continue;
                        Dictionary<string, Row> d;
                        if (!all.TryGetValue(c[0], out d)) all[c[0]] = d = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
                        Row r = new Row(); r.What = c[1]; r.Count = n; r.First = a; r.Last = b; d[c[1]] = r;
                    }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private static bool Date(string s, out DateTime d) { return DateTime.TryParseExact(s, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out d); }

        public void Save()
        {
            List<string> l = new List<string>();
            lock (all)
            {
                if (!changed) return;
                changed = false;
                foreach (KeyValuePair<string, Dictionary<string, Row>> p in all)
                    foreach (Row r in p.Value.Values) l.Add(string.Join("\t", new string[] { p.Key, r.What, r.Count.ToString(), r.First.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), r.Last.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture) }));
            }
            try { Directory.CreateDirectory(Store.Dir); string t = FileName + ".new"; File.WriteAllLines(t, l.ToArray(), new UTF8Encoding(false)); File.Copy(t, FileName, true); File.Delete(t); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        public void Forget() { lock (all) { all.Clear(); changed = false; } try { File.Delete(FileName); } catch (IOException) { } catch (UnauthorizedAccessException) { } }
    }
}
