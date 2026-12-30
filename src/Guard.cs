using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Straznik
{
    public enum Kind { Browser, Wallet, Messenger, Keys, Document }
    public enum Risk { None, Warning, Block }

    public sealed class Sensitive
    {
        public readonly Kind Kind; public readonly string Label; public readonly string[] Owners;
        public Sensitive(Kind kind, string label, params string[] owners) { Kind = kind; Label = label; Owners = owners; }
    }

    // Which files are sensitive and which programs are allowed to read them.
    public static class FileRules
    {
        public static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "msedgewebview2.exe", "brave.exe", "opera.exe", "vivaldi.exe", "firefox.exe" };
        // Programs that read and send many documents by design (as long as their signature is valid).
        public static readonly string[] Sync = { "onedrive.exe", "googledrivefs.exe", "dropbox.exe", "icloudservices.exe", "iclouddrive.exe", "nextcloud.exe", "megasync.exe" };
        private static readonly string[] KeyTools = { "ssh.exe", "ssh-agent.exe", "ssh-add.exe", "ssh-keygen.exe", "scp.exe", "sftp.exe", "git.exe", "gh.exe", "putty.exe", "pageant.exe",
            "plink.exe", "puttygen.exe", "winscp.exe", "filezilla.exe", "keepass.exe", "keepassxc.exe", "aws.exe", "docker.exe", "docker desktop.exe", "com.docker.backend.exe", "gpg.exe", "gpg-agent.exe" };
        private static readonly string[] BrowserDirs = { "\\google\\chrome\\", "\\microsoft\\edge\\", "\\bravesoftware\\", "\\opera software\\", "\\vivaldi\\", "\\chromium\\" };
        private static readonly HashSet<string> DocExt = new HashSet<string>(StringComparer.Ordinal)
            { ".doc", ".docx", ".odt", ".rtf", ".pdf", ".xls", ".xlsx", ".ods", ".csv", ".ppt", ".pptx", ".txt", ".jpg", ".jpeg", ".png", ".heic" };

        public static Sensitive Classify(string path)
        {
            string p = path.ToLowerInvariant();
            int cut = p.LastIndexOf('\\');
            string name = cut >= 0 ? p.Substring(cut + 1) : p;

            if (BrowserDirs.Any(d => p.Contains(d)))
            {
                if (name.StartsWith("login data", StringComparison.Ordinal)) return new Sensitive(Kind.Browser, "passwords saved in the browser", Browsers);
                if (name == "cookies") return new Sensitive(Kind.Browser, "browser login cookies", Browsers);
                if (name == "web data") return new Sensitive(Kind.Browser, "cards and form data saved in the browser", Browsers);
                if (name == "local state" && p.Contains("\\user data\\")) return new Sensitive(Kind.Browser, "the key that encrypts browser passwords", Browsers);
                if (p.Contains("\\local extension settings\\nkbihfbeogaeaoehlefnkodbefgpgknn\\")) return new Sensitive(Kind.Wallet, "MetaMask wallet", Browsers);
            }
            if (p.Contains("\\mozilla\\firefox\\profiles\\") && (name == "logins.json" || name == "key4.db" || name == "cookies.sqlite"))
                return new Sensitive(Kind.Browser, "Firefox passwords or cookies", Browsers);

            if (name == "wallet.dat" || p.Contains("\\electrum\\wallets\\") || p.Contains("\\ethereum\\keystore\\") || p.Contains("\\exodus\\exodus.wallet\\"))
                return new Sensitive(Kind.Wallet, "cryptocurrency wallet", "bitcoin-qt.exe", "electrum.exe", "exodus.exe", "geth.exe");

            if (p.Contains("\\discord\\local storage\\leveldb\\")) return new Sensitive(Kind.Messenger, "Discord session", "discord.exe");
            if (p.Contains("\\telegram desktop\\tdata\\")) return new Sensitive(Kind.Messenger, "Telegram session", "telegram.exe", "updater.exe");
            if (p.Contains("\\signal\\") && name == "config.json") return new Sensitive(Kind.Messenger, "Signal key", "signal.exe");

            if (p.Contains("\\.ssh\\") && name != "known_hosts" && name != "known_hosts.old" && name != "config" && name != "authorized_keys" && !name.EndsWith(".pub", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "SSH key", KeyTools);
            if (p.EndsWith("\\.aws\\credentials", StringComparison.Ordinal) || name == ".git-credentials" || p.Contains("\\.gnupg\\private-keys")
                || p.EndsWith("\\github cli\\hosts.yml", StringComparison.Ordinal) || p.EndsWith("\\.docker\\config.json", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "saved tool credentials", KeyTools);
            if (name.EndsWith(".kdbx", StringComparison.Ordinal) || name.EndsWith(".ppk", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "password database or private key", KeyTools);

            int u = p.IndexOf("\\users\\", StringComparison.Ordinal);
            if (u >= 0 && (p.IndexOf("\\documents\\", u, StringComparison.Ordinal) > 0 || p.IndexOf("\\desktop\\", u, StringComparison.Ordinal) > 0
                || p.IndexOf("\\pictures\\", u, StringComparison.Ordinal) > 0 || p.IndexOf("\\downloads\\", u, StringComparison.Ordinal) > 0))
            {
                int dot = name.LastIndexOf('.');
                if (dot >= 0 && DocExt.Contains(name.Substring(dot))) return new Sensitive(Kind.Document, "document or photo");
            }
            return null;
        }
    }

    // Looks at a sample of a file and says WHAT is in it, but never stores the data itself.
    public static class Sampler
    {
        private const int Limit = 512 * 1024;
        private static readonly Regex Pesel = new Regex(@"(?<!\d)\d{11}(?!\d)"),
            Card = new Regex(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)"),
            Iban = new Regex(@"(?<!\d)\d{2}(?: ?\d{4}){6}(?!\d)"),
            PrivKey = new Regex(@"-----BEGIN (?:[A-Z]+ )?PRIVATE KEY"),
            Api = new Regex(@"\b(?:AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{30,}|sk-[A-Za-z0-9_-]{24,}|AIza[0-9A-Za-z_-]{35})"),
            Pass = new Regex(@"\b(?:has(?:\u0142|l)o|password|passwd)\s*[:=]\s*\S{4,}", RegexOptions.IgnoreCase);

        public static List<string> CheckFile(string path)
        {
            try
            {
                string ext = Path.GetExtension(path).ToLowerInvariant();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (ext == ".docx" || ext == ".xlsx" || ext == ".pptx" || ext == ".odt" || ext == ".ods")
                    {
                        StringBuilder b = new StringBuilder();
                        using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                            foreach (ZipArchiveEntry e in z.Entries)
                                if (b.Length < Limit && (e.FullName.EndsWith("document.xml") || e.FullName.EndsWith("sharedStrings.xml") || e.FullName == "content.xml" || e.FullName.StartsWith("ppt/slides/slide")))
                                    using (Stream s = e.Open()) b.Append(Regex.Replace(Read(s), "<[^>]+>", " "));
                        return CheckText(b.ToString());
                    }
                    if (ext == ".txt" || ext == ".csv" || ext == ".rtf") return CheckText(Read(fs));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            return new List<string>();
        }

        private static string Read(Stream s)
        {
            byte[] buf = new byte[Limit]; int n = 0, r;
            while (n < buf.Length && (r = s.Read(buf, n, buf.Length - n)) > 0) n += r;
            if (n >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) return Encoding.Unicode.GetString(buf, 2, n - 2);
            return Encoding.UTF8.GetString(buf, 0, n);
        }

        public static List<string> CheckText(string t)
        {
            List<string> r = new List<string>();
            Add(r, "Polish national ID numbers (PESEL)", Pesel.Matches(t).Cast<Match>().Count(m => IsPesel(m.Value)));
            Add(r, "bank account numbers", Iban.Matches(t).Cast<Match>().Count(m => IsIban(m.Value.Replace(" ", ""))));
            Add(r, "payment card numbers", Card.Matches(t).Cast<Match>().Count(m => IsCard(m.Value.Replace(" ", "").Replace("-", ""))));
            Add(r, "private keys", PrivKey.Matches(t).Count);
            Add(r, "API keys", Api.Matches(t).Count);
            Add(r, "written-down passwords", Pass.Matches(t).Count);
            return r;
        }

        private static void Add(List<string> r, string what, int n) { if (n > 0) r.Add(what + ": " + n); }

        public static bool IsPesel(string s)
        {
            int[] w = { 1, 3, 7, 9, 1, 3, 7, 9, 1, 3 }; int sum = 0;
            for (int i = 0; i < 10; i++) sum += (s[i] - '0') * w[i];
            int m = int.Parse(s.Substring(2, 2)) % 20, d = int.Parse(s.Substring(4, 2));
            return m >= 1 && m <= 12 && d >= 1 && d <= 31 && (10 - sum % 10) % 10 == s[10] - '0';
        }

        public static bool IsIban(string s)      // the 26 digits of a Polish bank account number
        {
            string x = s.Substring(2) + "2521" + s.Substring(0, 2); int m = 0;
            foreach (char c in x) m = (m * 10 + (c - '0')) % 97;
            return m == 1 && s.Substring(2).Any(c => c != '0');
        }

        public static bool IsCard(string s)
        {
            if (s.Length < 13 || s.Length > 19 || "23456".IndexOf(s[0]) < 0 || s.Distinct().Count() < 4) return false;
            int sum = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int d = s[s.Length - 1 - i] - '0';
                if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
                sum += d;
            }
            return sum % 10 == 0;
        }
    }

    public sealed class ProgramFacts
    {
        public string Path, File, Signature;
        public bool Signed, SafePlace, RiskyPlace, Script, Windows;
    }

    public sealed class Reason
    {
        public readonly string Text; public readonly int Points;
        public Reason(string t, int p) { Text = t; Points = p; }
    }

    public sealed class Incident
    {
        public DateTime When;
        public int Pid;
        public ProgramFacts Program;
        public string StartedBy;
        public Risk Risk;
        public int Score;
        public List<Reason> Reasons = new List<Reason>();
        public List<string> Files = new List<string>(), Samples = new List<string>(), Addresses = new List<string>();
        public HashSet<Kind> Kinds = new HashSet<Kind>();
        public long Sent;
        public List<string> Actions = new List<string>();
        public string ReportPath;
        public bool Frozen;
    }

    // Rates how a program behaves: which sensitive files it reads and how much it sends afterwards.
    // Knows nothing about Windows or ETW, so all of it can be covered by tests.
    public sealed class GuardEngine
    {
        public const int WarnAt = 50, BlockAt = 80, MassFiles = 40;
        private static readonly TimeSpan MassWindow = TimeSpan.FromSeconds(60), CaseLife = TimeSpan.FromMinutes(10), WarnQuiet = TimeSpan.FromMinutes(30);

        private sealed class Case
        {
            public ProgramFacts P;
            public DateTime Last, LastEval;
            public Dictionary<Kind, string> Secrets = new Dictionary<Kind, string>();
            public List<string> SecretFiles = new List<string>();
            public Dictionary<string, DateTime> Docs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            public long DocBytes, Sent;
            public bool Mass, Dirty;
            public HashSet<string> Ips = new HashSet<string>(), Sampled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, List<string>> Found = new Dictionary<string, List<string>>();
            public Risk Told = Risk.None;
        }

        private readonly Dictionary<int, Case> cases = new Dictionary<int, Case>();
        private readonly Dictionary<string, DateTime> warned = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<int, ProgramFacts> facts;
        private readonly Func<ProgramFacts, bool> trusted;
        private readonly Func<string, long> sizeOf;
        private readonly Func<string, List<string>> sample;
        private readonly Action<Incident> report;

        public GuardEngine(Func<int, ProgramFacts> facts, Func<ProgramFacts, bool> trusted, Func<string, long> sizeOf, Func<string, List<string>> sample, Action<Incident> report)
        {
            this.facts = facts; this.trusted = trusted; this.sizeOf = sizeOf; this.sample = sample; this.report = report;
        }

        public void Read(int pid, string path, Sensitive s, DateTime now)
        {
            ProgramFacts p = facts(pid);
            if (p == null || (p.Windows && !p.Script)) return;
            // The name "chrome.exe" is not enough: the program must be signed or live where only an administrator can write.
            if (s.Owners.Contains(p.File, StringComparer.OrdinalIgnoreCase) && (p.Signed || p.SafePlace)) return;
            if (s.Kind == Kind.Document && p.Signed && (FileRules.Sync.Contains(p.File, StringComparer.OrdinalIgnoreCase) || FileRules.Browsers.Contains(p.File, StringComparer.OrdinalIgnoreCase))) return;
            if (trusted(p)) return;

            Case c;
            if (!cases.TryGetValue(pid, out c) || !c.P.Path.Equals(p.Path, StringComparison.OrdinalIgnoreCase)) { c = new Case(); c.P = p; cases[pid] = c; }
            c.Last = now;
            if (s.Kind == Kind.Document)
            {
                if (!c.Docs.ContainsKey(path)) c.DocBytes += Math.Max(0, sizeOf(path));
                c.Docs[path] = now;
                if (!c.Mass && c.Docs.Count >= MassFiles && c.Docs.Values.Count(t => now - t <= MassWindow) >= MassFiles) { c.Mass = true; Evaluate(pid, c, now); }
                else c.Dirty = true;
            }
            else
            {
                bool fresh = !c.Secrets.ContainsKey(s.Kind);
                if (fresh) c.Secrets[s.Kind] = s.Label;
                if (!c.SecretFiles.Contains(path) && c.SecretFiles.Count < 200) c.SecretFiles.Add(path);
                if (fresh) Evaluate(pid, c, now);      // right away, before the program manages to send anything
            }
        }

        // Only data sent AFTER a sensitive file was read counts.
        public void Send(int pid, int bytes, string ip, DateTime now)
        {
            Case c;
            if (!cases.TryGetValue(pid, out c)) return;
            c.Sent += bytes; c.Last = now; c.Dirty = true;
            if (c.Ips.Count < 30) c.Ips.Add(ip);
            if ((now - c.LastEval).TotalMilliseconds >= 100) Evaluate(pid, c, now);
        }

        public void Tick(DateTime now)
        {
            foreach (KeyValuePair<int, Case> kv in cases.ToArray())
            {
                if (now - kv.Value.Last > CaseLife) cases.Remove(kv.Key);
                else if (kv.Value.Dirty) Evaluate(kv.Key, kv.Value, now);
            }
        }

        public void Forget(int pid) { cases.Remove(pid); }

        private void Evaluate(int pid, Case c, DateTime now)
        {
            c.LastEval = now; c.Dirty = false;
            List<Reason> r = new List<Reason>();
            bool sending = c.Sent >= 1024;

            bool first = true;
            foreach (KeyValuePair<Kind, string> k in c.Secrets.OrderByDescending(x => Weight(x.Key)))
            {
                r.Add(new Reason("Reads data that belongs to other programs: " + k.Value + ". This program should not need it.", first ? Weight(k.Key) : 20));
                first = false;
            }
            if (c.Secrets.Count > 0 && sending)
                r.Add(new Reason("After reading it, sent " + Size(c.Sent) + " over the network.", 20));

            if (c.Docs.Count > 0)
            {
                if (c.Mass) r.Add(new Reason("Read at least " + MassFiles + " of your documents or photos within a minute.", 30));
                if (sending && c.Secrets.Count == 0 && c.Sent >= Math.Min(5L * 1024 * 1024, c.DocBytes / 2))
                    r.Add(new Reason("After reading documents (" + Size(c.DocBytes) + ") sent " + Size(c.Sent) + ", enough to contain them.", 25));
                if (sending && (c.Mass || !c.P.Signed || c.P.RiskyPlace))
                    foreach (string d in c.Docs.Keys.ToArray())
                    {
                        if (c.Sampled.Count >= 20) break;
                        if (!c.Sampled.Add(d)) continue;
                        List<string> f = sample(d);
                        if (f.Count > 0) c.Found[d] = f;
                    }
                if (c.Found.Count > 0) r.Add(new Reason("A sample of the files it read contains sensitive data (" + string.Join(", ", c.Found.Values.SelectMany(x => x).Select(x => x.Split(':')[0]).Distinct().ToArray()) + ").", 30));
            }
            if (r.Count == 0) return;

            if (!c.P.Signed) r.Add(new Reason("The program has no valid digital signature, so its author is unknown.", 20));
            else if (c.P.Script) r.Add(new Reason("It is a script interpreter, so its signature says nothing about the script it is running.", 20));
            else r.Add(new Reason("The program is digitally signed (" + c.P.Signature + ").", -10));
            if (c.P.RiskyPlace) r.Add(new Reason("Runs from a temporary folder or from Downloads, like typical malware.", 15));

            int score = r.Sum(x => x.Points);
            Risk risk = score >= BlockAt ? Risk.Block : score >= WarnAt ? Risk.Warning : Risk.None;
            // Documents alone are not enough to freeze a signed program: uploading them is often its job.
            if (risk == Risk.Block && c.Secrets.Count == 0 && c.P.Signed && !c.P.RiskyPlace) risk = Risk.Warning;
            if (risk <= c.Told) return;
            c.Told = risk;
            DateTime w;
            if (risk == Risk.Warning)
            {
                if (warned.TryGetValue(c.P.Path, out w) && now - w < WarnQuiet) return;
                warned[c.P.Path] = now;
            }

            Incident i = new Incident();
            i.When = now; i.Pid = pid; i.Program = c.P; i.Risk = risk; i.Score = score; i.Reasons = r; i.Sent = c.Sent;
            i.Files.AddRange(c.SecretFiles); i.Files.AddRange(c.Docs.Keys.Take(100));
            foreach (KeyValuePair<string, List<string>> f in c.Found) i.Samples.Add(f.Key + ": " + string.Join(", ", f.Value.ToArray()));
            i.Addresses.AddRange(c.Ips);
            foreach (Kind k in c.Secrets.Keys) i.Kinds.Add(k);
            if (c.Docs.Count > 0 && (c.Mass || c.Found.Count > 0)) i.Kinds.Add(Kind.Document);
            report(i);
        }

        private static int Weight(Kind k)
        {
            return k == Kind.Browser || k == Kind.Wallet ? 60 : k == Kind.Messenger ? 50 : 45;
        }

        public static string Size(long b)
        {
            return b >= 1048576 ? (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : b >= 1024 ? b / 1024 + " KB" : b + " B";
        }
    }

    // Connects Windows events to the rating engine.
    public sealed unsafe class GuardSession : IDisposable
    {
        public static readonly Guid FileProvider = new Guid("edd08927-9cc4-4e65-b970-c2560fb5c289");
        public static readonly Guid NetProvider = new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");

        private struct Item { public int Pid, Bytes; public string Path, Ip; public Sensitive S; }

        private sealed class Open { public string Path; public Sensitive S; public HashSet<int> Told = new HashSet<int>(); }

        private readonly EtwSession etw;
        private readonly BlockingCollection<Item> queue = new BlockingCollection<Item>(200000);
        private readonly Dictionary<long, Open> open = new Dictionary<long, Open>();
        private readonly int self = System.Diagnostics.Process.GetCurrentProcess().Id;
        private readonly GuardEngine engine;
        private Thread worker;
        public long Events, Dropped;

        public GuardSession(string name, Func<ProgramFacts, bool> trusted, Action<Incident> report)
        {
            engine = new GuardEngine(Facts.Of, trusted, delegate(string p) { try { return new FileInfo(DosPath(p)).Length; } catch (Exception) { return 0; } },
                delegate(string p) { return Sampler.CheckFile(DosPath(p)); }, report);
            etw = new EtwSession(name, new EtwProvider[] { new EtwProvider(FileProvider, 0x180), new EtwProvider(NetProvider, 0x30) }, OnEvent);
        }

        public void Start()
        {
            worker = new Thread(Work); worker.IsBackground = true; worker.Priority = ThreadPriority.AboveNormal;
            worker.Start();
            try { etw.Start(); } catch { queue.CompleteAdding(); throw; }
        }

        public void Dispose()
        {
            etw.Dispose();
            if (!queue.IsAddingCompleted) queue.CompleteAdding();
            if (worker != null) worker.Join(2000);
        }

        private void Work()
        {
            DateTime tick = DateTime.Now;
            while (!queue.IsCompleted)
            {
                Item i;
                bool got = queue.TryTake(out i, 200);
                DateTime now = DateTime.Now;
                try
                {
                    if (got) { if (i.Path != null) engine.Read(i.Pid, i.Path, i.S, now); else engine.Send(i.Pid, i.Bytes, i.Ip, now); }
                    if ((now - tick).TotalMilliseconds >= 200) { tick = now; engine.Tick(now); }
                }
                catch (Exception) { }    // one odd file must not turn protection off
            }
        }

        private void OnEvent(Guid provider, int id, int version, int pid, byte* d, int len)
        {
            Events++;
            Item it = new Item();
            if (provider == FileProvider)
            {
                long obj; string path;
                if (id == 12)
                {
                    if (!ParseCreate(version, d, len, out obj, out path)) return;
                    Sensitive s = FileRules.Classify(path);
                    if (s == null) open.Remove(obj);
                    else { Open o = new Open(); o.Path = path; o.S = s; open[obj] = o; if (open.Count > 100000) open.Clear(); }
                    return;
                }
                if (id != 15 || pid == self || pid <= 4 || !ParseRead(version, d, len, out obj)) return;
                Open f;
                if (!open.TryGetValue(obj, out f) || !f.Told.Add(pid)) return;
                it.Pid = pid; it.Path = f.Path; it.S = f.S;
            }
            else
            {
                if (!ParseSend(id, d, len, out it.Pid, out it.Bytes, out it.Ip) || it.Pid == self) return;
            }
            if (!queue.IsAddingCompleted && !queue.TryAdd(it)) Dropped++;
        }

        public static bool ParseCreate(int version, byte* d, int len, out long obj, out string path)
        {
            obj = 0; path = null;
            int name = version == 0 ? 36 : 32;
            if (d == null || version > 1 || len < name + 2) return false;
            obj = *(long*)(d + (version == 0 ? 16 : 8));
            int n = 0, max = (len - name) / 2;
            char* c = (char*)(d + name);
            while (n < max && c[n] != '\0') n++;
            path = new string(c, 0, n);
            return n > 0;
        }

        public static bool ParseRead(int version, byte* d, int len, out long obj)
        {
            obj = 0;
            if (d == null || version > 1 || len < 40) return false;
            obj = *(long*)(d + (version == 0 ? 24 : 16));
            return true;
        }

        public static bool ParseSend(int id, byte* d, int len, out int pid, out int bytes, out string ip)
        {
            pid = 0; bytes = 0; ip = null;
            bool v4 = id == 10 || id == 42, v6 = id == 26 || id == 58;
            if (d == null || !(v4 || v6) || len < (v4 ? 20 : 44)) return false;
            pid = *(int*)d; bytes = *(int*)(d + 4);
            byte[] a = new byte[v4 ? 4 : 16];
            for (int i = 0; i < a.Length; i++) a[i] = d[8 + i];
            IPAddress x = new IPAddress(a);
            if (x.IsIPv4MappedToIPv6) { x = x.MapToIPv4(); a = x.GetAddressBytes(); }
            if (IPAddress.IsLoopback(x) || (a.Length == 4 ? a[0] >= 224 : a[0] == 0xFF)) return false;   // local and broadcast traffic
            ip = x.ToString();
            return bytes > 0;
        }

        // \Device\HarddiskVolume3\... -> C:\...
        public static string DosPath(string nt)
        {
            foreach (KeyValuePair<string, string> kv in Sys.Drives())
                if (nt.StartsWith(kv.Key + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Value + nt.Substring(kv.Key.Length);
            return nt;
        }
    }
}
