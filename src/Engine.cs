using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading;

namespace Straznik
{
    // Rates how a program behaves: which sensitive files it reads, what it changes and how much it sends afterwards.
    // Knows nothing about Windows or ETW, so all of it can be covered by tests.
    public sealed class GuardEngine
    {
        public const int WarnAt = 50, BlockAt = 80, MassFiles = 40, SlowFiles = 200, MinBroken = 3, EarlyFiles = 2000, MaxTraces = 100000;
        private static readonly TimeSpan MassWindow = TimeSpan.FromSeconds(60), SlowWindow = TimeSpan.FromHours(1), CaseLife = TimeSpan.FromHours(1), WarnQuiet = TimeSpan.FromMinutes(30);

        // What happened to your documents. Processes of one unknown program, or runs of one script, share it, so starting them again does not reset the count.
        private sealed class Papers
        {
            public Dictionary<string, DateTime> Docs = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase), Changed = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, int> Tested = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Broken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public long Bytes, Sent; public bool Mass, Slow, MassChange; public DateTime Last;
        }

        private sealed class Case
        {
            public ProgramFacts P;
            public DateTime Last, LastEval;
            public Dictionary<Kind, string> Secrets = new Dictionary<Kind, string>();       // kind -> sentence for the report
            public Kind StolenKind; public string StolenLabel;                               // what a copy made by this program would contain
            public List<string> SecretFiles = new List<string>();
            public Papers D = new Papers();
            public Dictionary<string, DateTime> Docs { get { return D.Docs; } }
            public Dictionary<string, DateTime> Changed { get { return D.Changed; } }
            public Dictionary<string, int> Tested { get { return D.Tested; } }
            public HashSet<string> Broken { get { return D.Broken; } }
            public long DocBytes { get { return D.Bytes; } set { D.Bytes = value; } }
            public bool Mass { get { return D.Mass; } set { D.Mass = value; } }
            public bool Slow { get { return D.Slow; } set { D.Slow = value; } }
            public bool MassChange { get { return D.MassChange; } set { D.MassChange = value; } }
            public string Before; public int Checked;           // the document changed last, and how many were checked right after the change
            public long Sent, ArchiveBytes;
            public bool Dirty;
            public bool Many { get { return Mass || Slow; } }
            public HashSet<string> Ips = new HashSet<string>(), Sampled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, List<string>> Found = new Dictionary<string, List<string>>();
            public Risk Told = Risk.None;
            public string Browser;                             // started without a window
            public HashSet<int> Helpers = new HashSet<int>();   // processes that sent data for this program
            public Incident Reported;
            public DateTime? Since;                            // waiting for the signature
            public List<KeyValuePair<string, Sensitive>> Later = new List<KeyValuePair<string, Sensitive>>();      // reads that are fine only if the signature is
        }

        private sealed class Taint { public int Pid; public string From, Label; public Kind Kind; public DateTime At; }

        private readonly Dictionary<int, Case> cases = new Dictionary<int, Case>();
        private readonly Dictionary<string, Papers> papers = new Dictionary<string, Papers>(StringComparer.OrdinalIgnoreCase);        // program -> documents touched by all its processes
        private readonly Dictionary<string, Taint> taints = new Dictionary<string, Taint>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<int, Dictionary<string, DateTime>> early = new Dictionary<int, Dictionary<string, DateTime>>();   // files a program created before it read anything important
        private readonly Dictionary<string, DateTime> warned = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentDictionary<string, bool> once = new ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<int, ProgramFacts> facts;
        private readonly Func<ProgramFacts, bool> trusted;
        private readonly Func<string, long> sizeOf;
        private readonly Func<string, List<string>> sample;
        private readonly Action<Incident> report;
        private bool anySecrets;

        public Func<int, int> Parent = delegate { return 0; };
        public Func<int, string> Job = delegate { return null; };                      // what a script interpreter is running
        public Func<int, int> HiddenFor = delegate { return 0; };                     // the program that started a browser nobody can see, or 0
        public Action<Incident, int> Joined = delegate { };                           // another process started sending for a program already reported as high risk
        public Func<ProgramFacts, Sensitive, bool> Family = delegate { return false; };       // came with the browser whose data it reads
        public Func<string, bool> IsBroken = delegate { return false; };
        public Func<string, string> FullName = delegate(string p) { return p; };      // one file can be opened under a long and a short (8.3) name

        public GuardEngine(Func<int, ProgramFacts> facts, Func<ProgramFacts, bool> trusted, Func<string, long> sizeOf, Func<string, List<string>> sample, Action<Incident> report)
        {
            this.facts = facts; this.trusted = trusted; this.sizeOf = sizeOf; this.sample = sample; this.report = report;
        }

        // The user let this one process continue without trusting the program for good.
        public void AllowOnce(int pid, string path) { once[pid + "|" + path] = true; }

        private bool Ignored(int pid, ProgramFacts p) { return once.ContainsKey(pid + "|" + p.Path) || !p.Pending && trusted(p); }

        // The program a script or a copying tool works for: the nearest ancestor that is neither, and not Windows itself.
        private int Origin(int pid)
        {
            for (int i = 0; i < 6; i++)
            {
                pid = Parent(pid);
                if (pid <= 4) return 0;
                ProgramFacts p = facts(pid);
                if (p == null) return 0;
                if (p.Tool || p.Script) continue;
                return p.Windows ? 0 : pid;
            }
            return 0;
        }

        private Case CaseOf(int pid, ProgramFacts p, DateTime now)
        {
            Case c;
            if (!cases.TryGetValue(pid, out c) || !c.P.Path.Equals(p.Path, StringComparison.OrdinalIgnoreCase)) 
            {
                c = new Case(); c.P = p; cases[pid] = c;
                Share(pid, c);
            }
            if (c.P.Pending && c.Since == null) c.Since = now;
            c.Last = c.D.Last = now;
            return c;
        }

        // Processes of a program that is unsigned or runs from a suspicious folder count their documents together.
        // The signature of an interpreter says nothing about the script, so its runs are counted together script by script.
        private void Share(int pid, Case c)
        {
            Papers d; string key = c.P.Path;
            if (c.P.Pending || c.P.Tool || c.P.Signed && !c.P.RiskyPlace && !c.P.Script) return;
            if (c.P.Script) { string job = Job(pid); if (job == null) return; key += "|" + job; }
            if (!papers.TryGetValue(key, out d)) { papers[key] = c.D; return; }
            if (d == c.D) return;
            foreach (KeyValuePair<string, DateTime> x in c.D.Docs) d.Docs[x.Key] = x.Value;
            foreach (KeyValuePair<string, DateTime> x in c.D.Changed) d.Changed[x.Key] = x.Value;
            d.Broken.UnionWith(c.D.Broken); d.Bytes += c.D.Bytes; d.Sent += c.D.Sent; d.Mass |= c.D.Mass; d.Slow |= c.D.Slow; d.MassChange |= c.D.MassChange;
            c.D = d;
        }

        // The signature was still being checked when the program was first seen. Returns false when there is nothing left to rate.
        private bool Settle(int pid, Case c, DateTime now)
        {
            ProgramFacts p = facts(pid);
            if (p == null || !p.Path.Equals(c.P.Path, StringComparison.OrdinalIgnoreCase)) return true;
            // A program can change the date of its own file again and again, so that every check starts anew. That buys it no more time than one check.
            if (p.Pending) { if (c.Since == null || now - c.Since.Value < TimeSpan.FromSeconds(15)) return true; p.Pending = false; }
            else c.Since = null;
            c.P = p;
            if (Ignored(pid, p) || p.Windows && !p.Script && !p.Tool) { cases.Remove(pid); return false; }
            Share(pid, c);
            KeyValuePair<string, Sensitive>[] later = c.Later.ToArray(); c.Later.Clear();
            foreach (KeyValuePair<string, Sensitive> x in later) Note(pid, p, x.Key, x.Value, now);
            return true;
        }

        public void Read(int pid, string path, Sensitive s, DateTime now)
        {
            ProgramFacts p = facts(pid);
            if (p == null) return;
            if (s.Kind != Kind.Document && (p.Tool || p.Script))
            {
                int o = Origin(pid);
                if (o != 0) Note(o, facts(o), path, s, now);
            }
            if (s.Kind == Kind.Document && p.Tool) return;      // copying your own documents is what these tools are for
            Note(pid, p, path, s, now);
        }

        private void Note(int pid, ProgramFacts p, string path, Sensitive s, DateTime now)
        {
            if (p == null || (p.Windows && !p.Script && !p.Tool)) return;
            // The name "chrome.exe" is not enough: the program must be signed or live where only an administrator can write.
            if (s.Owners.Contains(p.File, StringComparer.OrdinalIgnoreCase) && (p.Signed || p.SafePlace)) return;
            if (s.Kind == Kind.Browser && Family(p, s)) return;
            if (s.Kind == Kind.Document && (Profiles.Sends(p) || p.Signed && FileRules.Browsers.Contains(p.File, StringComparer.OrdinalIgnoreCase))) return;
            if (s.Kind == Kind.Archive && (Profiles.Sends(p) || p.Signed && FileRules.Browsers.Contains(p.File, StringComparer.OrdinalIgnoreCase))) return;
            if (s.Kind == Kind.Decoy && p.Microsoft && !p.Script && !p.Tool) return;    // Defender and search look at every file
            if (Ignored(pid, p)) return;

            Case c = CaseOf(pid, p, now);
            if (p.Pending && (s.Owners.Contains(p.File, StringComparer.OrdinalIgnoreCase) || (s.Kind == Kind.Document || s.Kind == Kind.Archive) && (Profiles.Named(p.File) || FileRules.Browsers.Contains(p.File, StringComparer.OrdinalIgnoreCase))))
            {
                if (c.Since == null) c.Since = now;
                if (c.Later.Count < 5000) c.Later.Add(new KeyValuePair<string, Sensitive>(path, s));
                return;
            }
            if (s.Kind == Kind.Document)
            {
                if (!c.Docs.ContainsKey(path)) c.DocBytes += Math.Max(0, sizeOf(path));
                c.Docs[path] = now;
                if (!c.Mass && c.Docs.Count >= MassFiles && c.Docs.Values.Count(t => now - t <= MassWindow) >= MassFiles) { c.Mass = anySecrets = true; Flush(pid, now); Evaluate(pid, c, now); }
                // A patient thief stays below the limit for a minute, but not for an hour.
                else if (!c.Many && c.Docs.Count >= SlowFiles && c.Docs.Values.Count(t => now - t <= SlowWindow) >= SlowFiles) { c.Slow = anySecrets = true; Flush(pid, now); Evaluate(pid, c, now); }
                else c.Dirty = true;
                return;
            }
            if (s.Kind == Kind.Archive) c.ArchiveBytes = Math.Max(c.ArchiveBytes, sizeOf(path));
            bool fresh = !c.Secrets.ContainsKey(s.Kind);
            if (fresh)
            {
                c.Secrets[s.Kind] = s.Kind == Kind.Decoy ? L.T("Opened a decoy file made by Straznik. Ordinary programs have no reason to touch it.")
                    : s.Kind == Kind.Remote ? L.F("Started {0} under remote control, which gives access to the passwords and logins saved in it.", s.Label)
                    : s.Kind == Kind.Archive ? s.Label
                    : L.F("Reads data that belongs to other programs: {0}. This program should not need it.", L.T(s.Label));
                if (s.Kind != Kind.Decoy && s.Kind != Kind.Remote && s.Kind != Kind.Archive && c.StolenLabel == null)
                {
                    c.StolenKind = s.Kind; c.StolenLabel = L.T(s.Label);
                    Flush(pid, now);
                }
                anySecrets = true;
            }
            if (!c.SecretFiles.Contains(path) && c.SecretFiles.Count < 200) c.SecretFiles.Add(path);
            if (fresh) Evaluate(pid, c, now);      // right away, before the program manages to send anything
        }

        // Copying opens the target first and reads the source second, so files created earlier count too.
        private void Flush(int pid, DateTime now)
        {
            Dictionary<string, DateTime> made;
            if (!early.TryGetValue(pid, out made)) return;
            early.Remove(pid);
            foreach (string f in made.Keys) Wrote(pid, f, now);
        }

        // Only data sent AFTER a sensitive file was read counts. Data sent by a child process counts for its parent,
        // also when the child has read a harmless document of its own.
        public void Send(int pid, int bytes, string ip, DateTime now)
        {
            Case c, o;
            if (cases.TryGetValue(pid, out c)) Sent(pid, c, bytes, ip, now);
            if (!anySecrets || c != null && (c.Secrets.Count > 0 || c.Many)) return;
            int up = HiddenFor(pid);
            if (up == 0) up = Parent(pid);
            if (up <= 4 || !cases.TryGetValue(up, out o) || (o.StolenLabel == null && !o.Many)) return;
            if (o.Helpers.Count < 50 && o.Helpers.Add(pid) && o.Reported != null) Joined(o.Reported, pid);
            Sent(up, o, bytes, ip, now);
        }

        private void Sent(int pid, Case c, int bytes, string ip, DateTime now)
        {
            c.Sent += bytes; c.D.Sent += bytes; c.Last = now; c.Dirty = true;
            if (c.Ips.Count < 30) c.Ips.Add(ip);
            if ((now - c.LastEval).TotalMilliseconds >= 100) Evaluate(pid, c, now);
        }

        // The program started a browser that has no window.
        public void Browser(int pid, string file, DateTime now)
        {
            ProgramFacts p = facts(pid);
            if (p == null || (p.Windows && !p.Script) || Ignored(pid, p)) return;
            Case c = CaseOf(pid, p, now);
            c.Browser = file; Evaluate(pid, c, now);
        }

        // A document was overwritten, renamed or deleted.
        public void Change(int pid, string path, DateTime now)
        {
            ProgramFacts p = facts(pid);
            if (p == null || (p.Windows && !p.Script)) return;
            if (p.Signed && FileRules.Browsers.Contains(p.File, StringComparer.OrdinalIgnoreCase)) return;
            if (Ignored(pid, p)) return;
            Case c = CaseOf(pid, p, now);
            c.Changed[path] = now; c.Dirty = true;
            if (!c.MassChange && c.Changed.Count >= MassFiles && c.Changed.Values.Count(t => now - t <= MassWindow) >= MassFiles) c.MassChange = true;
            // When a program moves on to the next document, the previous one is finished and can be checked at once: every moment counts while files are being encrypted.
            if (c.Before != null && c.Broken.Count < MinBroken && c.Checked < 500 && !c.Before.Equals(path, StringComparison.OrdinalIgnoreCase))
            {
                c.Checked++;
                if (IsBroken(c.Before) && c.Broken.Add(c.Before) && c.Broken.Count == MinBroken) Evaluate(pid, c, now);
            }
            c.Before = path;
        }

        // A program that read someone's secrets wrote a file: whoever reads that file gets the secrets too.
        public void Wrote(int pid, string path, DateTime now)
        {
            Case c;
            if (!cases.TryGetValue(pid, out c) || (c.StolenLabel == null && !c.Many)) { Remember(pid, path, now); return; }
            if (c.StolenLabel == null && FileRules.LooksLikeDocument(path)) return;       // converting photos is not packing them
            Taint t = new Taint(); t.Pid = pid; t.From = c.P.File; t.At = now;
            t.Kind = c.StolenLabel == null ? Kind.Archive : c.StolenKind; t.Label = c.StolenLabel;
            if (taints.Count >= MaxTraces) foreach (string k in taints.OrderBy(x => x.Value.At).Take(MaxTraces / 2).Select(x => x.Key).ToArray()) taints.Remove(k);
            taints[FullName(path)] = t;
        }

        // Each program has its own limit, so one that writes thousands of files cannot push out the traces of another.
        private void Remember(int pid, string path, DateTime now)
        {
            Dictionary<string, DateTime> made;
            if (!early.TryGetValue(pid, out made)) { if (early.Count >= 2000) return; early[pid] = made = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); }
            if (made.Count >= EarlyFiles && !made.ContainsKey(path)) foreach (string k in made.OrderBy(x => x.Value).Take(EarlyFiles / 2).Select(x => x.Key).ToArray()) made.Remove(k);
            made[path] = now;
        }

        // Windows gives the number of a finished process to a new one, which must not answer for its predecessor.
        public void Started(int pid) { cases.Remove(pid); early.Remove(pid); }

        public void ReadCopy(int pid, string path, DateTime now)
        {
            Taint t;
            if (taints.Count == 0 || !taints.TryGetValue(FullName(path), out t) || t.Pid == pid) return;
            ProgramFacts p = facts(pid);
            if (p == null || (p.Microsoft && !p.Script && !p.Tool)) return;
            Read(pid, path, new Sensitive(t.Kind, t.Kind == Kind.Archive ? L.F("Picked up a file that {0} made after reading many of your documents.", t.From) : L.F("{0} (from a copy made by {1})", t.Label, t.From)), now);
        }

        public void Tick(DateTime now)
        {
            bool any = false;
            foreach (KeyValuePair<int, Case> kv in cases.ToArray())
            {
                if (now - kv.Value.Last > CaseLife) { cases.Remove(kv.Key); continue; }
                if (kv.Value.Dirty || kv.Value.P.Pending || kv.Value.Later.Count > 0) Evaluate(kv.Key, kv.Value, now);
                if (kv.Value.Secrets.Count > 0 || kv.Value.Many) any = true;
            }
            anySecrets = any;
            if (papers.Count > 0) foreach (string k in papers.Where(x => now - x.Value.Last > CaseLife).Select(x => x.Key).ToArray()) papers.Remove(k);
            if (early.Count > 0) foreach (int k in early.Where(x => now - x.Value.Values.Max() > CaseLife).Select(x => x.Key).ToArray()) early.Remove(k);
            if (taints.Count > 0) foreach (string k in taints.Where(x => now - x.Value.At > CaseLife).Select(x => x.Key).ToArray()) taints.Remove(k);
        }

        private void CheckDamage(Case c)
        {
            if (c.Changed.Count < MinBroken || c.Broken.Count >= 10) return;
            int left = 12;
            foreach (string f in c.Changed.Keys.ToArray())
            {
                int n; c.Tested.TryGetValue(f, out n);
                if (n >= 4 || c.Broken.Contains(f)) continue;
                if (left-- == 0) { c.Dirty = true; break; }
                c.Tested[f] = n + 1;
                if (IsBroken(f)) c.Broken.Add(f); else if (n < 3) c.Dirty = true;     // the file may still be half written: look again
            }
        }

        private void Evaluate(int pid, Case c, DateTime now)
        {
            c.LastEval = now; c.Dirty = false;
            if ((c.P.Pending || c.Later.Count > 0) && !Settle(pid, c, now)) return;
            if (c.Broken.Count < MinBroken) CheckDamage(c);        // three are enough, and while more are counted more are lost
            List<Reason> r = new List<Reason>();
            bool packed = c.Secrets.Count > 0 && c.Secrets.Keys.All(k => k == Kind.Archive), broken = c.Broken.Count >= MinBroken;
            // A password fits in a kilobyte. Packed documents do not, and most programs send a little now and then.
            // Documents are counted for all runs together, so what those runs sent is added up as well, but it matters only when it could contain the documents.
            // Text shrinks to a fraction of its size in an archive, so after reading many files less is enough.
            bool enough = c.Docs.Count > 0 && c.Secrets.Count == 0 && c.D.Sent >= 1024 && (c.D.Sent >= Math.Min(5L * 1024 * 1024, c.DocBytes / 2) || c.Many && c.D.Sent >= Math.Max(65536, c.DocBytes / 8));
            bool sending = enough || c.Sent >= 1024 && (!packed || c.Sent >= Math.Min(65536, c.ArchiveBytes / 4));

            bool first = true;
            foreach (KeyValuePair<Kind, string> k in c.Secrets.OrderByDescending(x => Weight(x.Key))) { r.Add(new Reason(k.Value, first ? Weight(k.Key) : 20)); first = false; }
            if (c.Secrets.Count > 0 && sending) r.Add(new Reason(L.F("After reading it, sent {0} over the network.", Size(c.Sent)), 20));

            if (broken) r.Add(new Reason(L.F("Turned {0} of your documents into unreadable, encrypted data, as ransomware does.", c.Broken.Count), 60));
            if (c.MassChange) r.Add(new Reason(L.F("Changed at least {0} of your documents or photos within a minute.", MassFiles), 30));

            if (c.Docs.Count > 0)
            {
                if (c.Mass) r.Add(new Reason(L.F("Read at least {0} of your documents or photos within a minute.", MassFiles), 30));
                else if (c.Slow) r.Add(new Reason(L.F("Read at least {0} of your documents or photos within an hour.", SlowFiles), 20));
                if (enough)
                    r.Add(new Reason(L.F("After reading documents ({0}) sent {1}, enough to contain them.", Size(c.DocBytes), Size(c.D.Sent)), 25));
                if (sending && (c.Many || !c.P.Signed || c.P.RiskyPlace))
                    foreach (string d in c.Docs.Keys.ToArray())
                    {
                        if (c.Sampled.Count >= 20) break;
                        if (!c.Sampled.Add(d)) continue;
                        List<string> f = sample(d);
                        if (f.Count > 0) c.Found[d] = f;
                    }
                if (c.Found.Count > 0) r.Add(new Reason(L.F("A sample of the files it read contains sensitive data ({0}).", string.Join(", ", c.Found.Values.SelectMany(x => x).Select(x => x.Split(':')[0]).Distinct().ToArray())), 30));
            }
            if (c.Browser != null && (c.Many || c.Secrets.Count > 0)) r.Add(new Reason(L.F("Started {0} without a window, which is a way to send data unnoticed.", c.Browser), 20));
            if (r.Count == 0) return;

            bool signed = c.P.Signed || c.P.Pending;       // the milder rating until the signature is known; damaged documents are enough on their own
            if (c.P.Pending) r.Add(new Reason(L.T("Its digital signature is still being checked."), -10));
            else if (!c.P.Signed) r.Add(new Reason(L.T("The program has no valid digital signature, so its author is unknown."), 20));
            else if (!c.P.Script && !c.P.Tool) r.Add(new Reason(L.F("The program is digitally signed ({0}).", c.P.Signature), -10));
            else if (c.Secrets.Count > 0 || broken || sending)
                r.Add(new Reason(c.P.Script ? L.T("It is a script interpreter, so its signature says nothing about the script it is running.") : L.T("It is a Windows copying tool, so it does what another program told it to do."), 20));
            if (c.P.RiskyPlace) r.Add(new Reason(L.T("Runs from a folder that malware likes: a temporary one, Downloads, or an unprotected folder inside Windows."), 15));

            int score = r.Sum(x => x.Points);
            Risk risk = score >= BlockAt ? Risk.Block : score >= WarnAt ? Risk.Warning : Risk.None;
            // Reading documents alone is not enough to freeze a signed program: uploading them is often its job.
            if (risk == Risk.Block && (packed || c.Secrets.Count == 0) && !broken && signed && !c.P.RiskyPlace) risk = Risk.Warning;
            // Reading, packing and converting documents is what most programs are for. As long as nothing was sent, damaged or stolen it is not worth an alarm,
            // except for a program from a suspicious folder or one of an unknown author that changes many files at once. Then it is a warning, not more.
            if ((packed || c.Secrets.Count == 0) && !broken && !sending && c.Browser == null && risk != Risk.None) risk = c.P.RiskyPlace || c.MassChange && !signed ? Risk.Warning : Risk.None;
            if (risk <= c.Told) return;
            c.Told = risk;
            DateTime w;
            if (risk == Risk.Warning)
            {
                if (warned.TryGetValue(c.P.Path, out w) && now - w < WarnQuiet) return;
                warned[c.P.Path] = now;
            }

            Incident i = new Incident();
            i.When = now; i.Pid = pid; i.Program = c.P; i.Risk = risk; i.Score = score; i.Reasons = r; i.Sent = enough ? c.D.Sent : c.Sent; i.Broken = broken ? c.Broken.Count : 0;
            i.Files.AddRange(c.SecretFiles); i.Files.AddRange(c.Docs.Keys.Take(100));
            i.Changed.AddRange(c.Broken); i.Changed.AddRange(c.Changed.Keys.Where(x => !c.Broken.Contains(x)).Take(100));
            foreach (KeyValuePair<string, List<string>> f in c.Found) i.Samples.Add(f.Key + ": " + string.Join(", ", f.Value.ToArray()));
            i.Addresses.AddRange(c.Ips);
            foreach (Kind k in c.Secrets.Keys) i.Kinds.Add(k == Kind.Remote ? Kind.Browser : k == Kind.Archive ? Kind.Document : k);
            if (c.Docs.Count > 0 && (c.Many || c.Found.Count > 0)) i.Kinds.Add(Kind.Document);
            i.Remote = c.Secrets.ContainsKey(Kind.Remote); i.Package = c.Secrets.ContainsKey(Kind.Archive);
            i.Helpers.AddRange(c.Helpers);
            if (risk == Risk.Block) c.Reported = i;
            report(i);
        }

        private static int Weight(Kind k)
        {
            return k == Kind.Decoy ? 70 : k == Kind.Browser || k == Kind.Wallet || k == Kind.Remote ? 60 : k == Kind.Messenger ? 50 : k == Kind.Archive ? 25 : 45;
        }

        public static string Size(long b)
        {
            return b >= 1048576 ? (b / 1048576.0).ToString("0.0", CultureInfo.InvariantCulture) + " MB" : b >= 1024 ? b / 1024 + " KB" : b + " B";
        }
    }

    // Tells whether a document was turned into encrypted data: its usual beginning is gone and the rest looks random.
    public static class Damage
    {
        public static bool IsBroken(string path)
        {
            try
            {
                path = Sys.Far(path); string f = path;
                if (!File.Exists(f))
                {
                    string dir = Path.GetDirectoryName(path);           // renamed by adding an extension: report.docx -> report.docx.locked
                    f = Directory.Exists(dir) ? Directory.GetFiles(dir, Path.GetFileName(path) + ".*").FirstOrDefault() : null;
                    if (f == null) return false;
                }
                if (FileRules.InCloud(f)) return false;
                byte[] b = new byte[65536]; int n = 0, r;
                using (FileStream fs = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    while (n < b.Length && (r = fs.Read(b, n, b.Length - n)) > 0) n += r;
                return !StartsRight(Path.GetExtension(path).ToLowerInvariant(), b) && IsRandom(b, n);
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
        }

        private static bool StartsRight(string ext, byte[] b)
        {
            switch (ext)
            {
                case ".docx": case ".xlsx": case ".pptx": case ".odt": case ".ods": return b[0] == 'P' && b[1] == 'K' || b[0] == 0xD0 && b[1] == 0xCF;   // the second form has a password set in Office
                case ".doc": case ".xls": case ".ppt": return b[0] == 0xD0 && b[1] == 0xCF;
                case ".pdf": return b[0] == '%' && b[1] == 'P';
                case ".jpg": case ".jpeg": return b[0] == 0xFF && b[1] == 0xD8;
                case ".png": return b[0] == 0x89 && b[1] == 'P';
                case ".heic": return b[4] == 'f' && b[5] == 't';
            }
            return false;       // plain text has no fixed beginning, the randomness test is enough
        }

        public static bool IsRandom(byte[] b, int n)
        {
            if (n < 2048) return false;
            long[] h = new long[256];
            for (int i = 0; i < n; i++) h[b[i]]++;
            double exp = n / 256.0, chi = 0;
            for (int i = 0; i < 256; i++) { double d = h[i] - exp; chi += d * d / exp; }
            return chi < 400;
        }
    }

    // Connects Windows events to the rating engine.
    public sealed unsafe class GuardSession : IDisposable
    {
        public static readonly Guid FileProvider = new Guid("edd08927-9cc4-4e65-b970-c2560fb5c289");
        public static readonly Guid NetProvider = new Guid("7dd42a49-5329-4832-8dfd-43d979153a88");
        public static readonly Guid ProcessProvider = new Guid("22fb2cd6-0e7b-422b-a0c7-2fad1fd0e716");
        public static readonly Guid DnsProvider = new Guid("1c95126e-7eea-49a9-a3fe-a378b03ddb4d");

        private enum What { Read, Send, Change, Wrote, Copy, Browser, Start }
        private struct Item { public What W; public int Pid, N; public string Text; public Sensitive S; }
        private sealed class Open { public string Path; public Sensitive S; public bool Out, Copy; public int By, Maker; public long At; public HashSet<int> Readers, Writers; }

        // Names of files worth following. A filter instead of a list: nothing can be pushed out of it, and a false match only costs one more check.
        private sealed class Filter
        {
            private int[] now = new int[1 << 17], before = new int[1 << 17];
            private DateTime since = DateTime.Now;
            public int Count;

            public void Add(string s)
            {
                if (DateTime.Now - since > TimeSpan.FromHours(1)) { before = now; now = new int[1 << 17]; since = DateTime.Now; }
                int h = StringComparer.OrdinalIgnoreCase.GetHashCode(s);
                now[(h >> 5) & 0x1FFFF] |= 1 << (h & 31); Count++;
            }

            public bool Has(string s)
            {
                int h = StringComparer.OrdinalIgnoreCase.GetHashCode(s), i = (h >> 5) & 0x1FFFF;
                return ((now[i] | before[i]) & (1 << (h & 31))) != 0;
            }
        }
        private sealed class Proc { public int Parent; public string Path; public long At; }

        private readonly string name;
        private EtwSession etw;
        private readonly BlockingCollection<Item> queue = new BlockingCollection<Item>(200000);
        private Dictionary<long, Open> open = new Dictionary<long, Open>(), openBefore = new Dictionary<long, Open>();
        private readonly Dictionary<int, bool> hotPids = new Dictionary<int, bool>();                  // processes that opened someone's secrets
        private readonly Dictionary<int, bool> docPids = new Dictionary<int, bool>();                  // programs that opened documents: true if their files are followed
        private readonly Filter hotFiles = new Filter();                                                     // names of files those processes wrote
        private readonly ConcurrentDictionary<int, int> hidden = new ConcurrentDictionary<int, int>();       // browser started without a window -> the program that started it
        private readonly ConcurrentDictionary<int, int> olderParents = new ConcurrentDictionary<int, int>();
        private readonly ConcurrentDictionary<int, Proc> procs = new ConcurrentDictionary<int, Proc>();
        private readonly ConcurrentDictionary<string, string> names = new ConcurrentDictionary<string, string>();
        private readonly int self = System.Diagnostics.Process.GetCurrentProcess().Id;
        private readonly string selfPath = System.Diagnostics.Process.GetCurrentProcess().MainModule.FileName;
        private readonly GuardEngine engine;
        private Thread worker;
        private volatile bool ended;
        public long Events, Dropped;
        private long lostBefore;
        // Events Straznik never looked at: skipped by Windows or by the queue here.
        public long Lost { get { EtwSession e = etw; return Dropped + Interlocked.Read(ref lostBefore) + (e == null || ended ? 0 : e.Lost()); } }
        public int Restarts;
        public string LastError = "none";
        public string Diagnostics { get { return "copies followed: " + hotFiles.Count + ", program starts seen: " + procs.Count + ", last error: " + LastError; } }
        public Activity Log;                // what every program does, for the app card
        private readonly Dictionary<int, Doer> programs = new Dictionary<int, Doer>();
        public Action<string> Trouble;      // protection stopped and was restarted, or could not be restarted

        public GuardSession(string name, Func<ProgramFacts, bool> trusted, Action<Incident> report)
        {
            this.name = name;
            engine = new GuardEngine(FactsOf, delegate(ProgramFacts p) { return Patience.Try(delegate { return trusted(p); }, false, 3000); }, delegate(string p) { return Patience.Try(delegate { return new FileInfo(Sys.Far(DosPath(p))).Length; }, 0L, 1000); },
                delegate(string p) { return Patience.Try(delegate { return Sampler.CheckFile(DosPath(p)); }, new List<string>(), 1500); }, delegate(Incident i)
                {
                    for (int k = 0; k < i.Addresses.Count; k++) { string n; if (names.TryGetValue(i.Addresses[k], out n)) i.Addresses[k] = n + " (" + i.Addresses[k] + ")"; }
                    foreach (int b in hidden.Where(x => x.Value == i.Pid).Select(x => x.Key).ToArray()) { i.Helpers.Add(b); i.Helpers.AddRange(procs.Where(x => x.Value.Parent == b).Select(x => x.Key)); }
                    report(i);
                });
            engine.Joined = delegate(Incident i, int pid) { if (i.Frozen) Blocker.FreezeHelper(i, pid); };
            engine.Parent = ParentOf;
            engine.Job = JobOf;
            engine.Family = delegate(ProgramFacts p, Sensitive s) { return Facts.Family(p, s.Owners, delegate(string f) { return File.Exists(f) ? Facts.OfFile(f, 3000) : null; }); };
            engine.HiddenFor = delegate(int pid) { int o; return hidden.Count > 0 && (hidden.TryGetValue(pid, out o) || hidden.TryGetValue(ParentOf(pid), out o)) ? o : 0; };
            engine.FullName = delegate(string p) { return Sys.LongPath(DosPath(p)); };
            engine.IsBroken = delegate(string p) { return Patience.Try(delegate { return Damage.IsBroken(DosPath(p)); }, false, 1000); };
        }

        // The script an interpreter runs. A short run may be over before its command line can be read: then the last known script with the same parent counts.
        private readonly Dictionary<string, string> lastJobs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private string JobOf(int pid)
        {
            int parent = ParentOf(pid); string from = PathOf(pid) + "|" + parent, job = Scripts.Of(Sys.CommandLine(pid)), last;
            if (job == null) return lastJobs.TryGetValue(from, out last) ? last : "|" + parent;
            if (job.Length == 0) job = "|" + parent;                    // code in the command line: only runs with the same parent belong together
            if (lastJobs.Count > 2000) lastJobs.Clear();
            return lastJobs[from] = job;
        }

        // Short-lived programs may be gone before they are rated, so their paths are remembered from the start event.
        private ProgramFacts FactsOf(int pid)
        {
            Proc q; string path = Sys.PathOf(pid);
            if (string.IsNullOrEmpty(path)) path = procs.TryGetValue(pid, out q) && q.Path != null ? Sys.LongPath(q.Path) : null;
            return path == null ? null : Facts.Soon(path);
        }

        private int ParentOf(int pid)
        {
            Proc q; int p;
            if (procs.TryGetValue(pid, out q)) p = q.Parent;
            else if (!olderParents.TryGetValue(pid, out p)) { if (olderParents.Count > 5000) olderParents.Clear(); olderParents[pid] = p = Sys.ParentOf(pid); }
            return p == self ? 0 : p;
        }

        public void AllowOnce(int pid, string path) { engine.AllowOnce(pid, path); }

        private void Connect()
        {
            ended = false;
            etw = new EtwSession(name, new EtwProvider[] { new EtwProvider(FileProvider, 0xF80), new EtwProvider(NetProvider, 0x30), new EtwProvider(ProcessProvider, 0x10), new EtwProvider(DnsProvider, 0) }, OnEvent);
            etw.Ended = delegate { ended = true; };
            etw.Start();
        }

        public void Start()
        {
            Connect();
            worker = new Thread(Work); worker.IsBackground = true; worker.Priority = ThreadPriority.AboveNormal;
            worker.Start();
        }

        public void Dispose()
        {
            if (!queue.IsAddingCompleted) queue.CompleteAdding();
            if (worker != null) worker.Join(3000);
            if (etw != null) etw.Dispose();
        }

        // .NET translates a method when it runs for the first time, which costs time exactly when a program is encrypting your files. So everything is rehearsed once.
        private void Rehearse()
        {
            try
            {
                ProgramFacts p = new ProgramFacts(); p.File = "x.exe"; p.Path = @"C:\x.exe"; p.Signature = "";
                GuardEngine e = new GuardEngine(delegate { return p; }, delegate { return false; }, delegate { return 1; }, delegate { return new List<string>(); }, delegate(Incident i) { i.Actions.Add(""); });
                e.IsBroken = delegate { Patience.Try(delegate { return Damage.IsBroken(selfPath); }, false, 1000); return true; };
                for (int i = 0; i < 6; i++) { e.Change(9, @"C:\" + i, DateTime.Now); e.Read(9, @"C:\" + i, new Sensitive(Kind.Document, "x"), DateTime.Now); }
                e.Tick(DateTime.Now);
                Blocker.Rehearse();
            }
            catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; }
        }

        private void Work()
        {
            Rehearse();
            DateTime tick = DateTime.Now, beat = DateTime.Now; long seen = -1, lost = 0;
            while (!queue.IsCompleted)
            {
                Item i;
                bool got = queue.TryTake(out i, 200);
                DateTime now = DateTime.Now;
                try
                {
                    if (got) Handle(i, now);
                    if ((now - tick).TotalMilliseconds >= 200) { tick = now; engine.Tick(now); }
                }
                catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; }    // one odd file must not turn protection off
                if (queue.IsAddingCompleted) continue;
                if (ended) { Restart(); seen = -1; beat = now; }
                else if ((now - beat).TotalSeconds >= 5)
                {
                    // Opening any file must produce an event. If none arrived since the last beat, Windows stopped reporting.
                    beat = now;
                    long missing = Lost;
                    if (missing - lost > 1000) Tell(L.T("So many things happen at once that Straznik cannot check all of them. If you are not copying or installing anything, a program may be trying to blind it."));
                    lost = missing;
                    if (seen == Events) { Restart(); seen = -1; }
                    else { seen = Events; try { using (File.Open(selfPath, FileMode.Open, FileAccess.Read, FileShare.Read)) { } } catch (IOException) { } }
                }
            }
        }

        private void Restart()
        {
            try { Interlocked.Add(ref lostBefore, ended ? 0 : etw.Lost()); etw.Dispose(); open.Clear(); openBefore.Clear(); Connect(); Restarts++; Tell(L.T("Protection had stopped receiving events and was restarted.")); }
            catch (System.ComponentModel.Win32Exception ex) { ended = true; Tell(L.F("PROTECTION IS NOT WORKING: {0}", ex.Message)); Thread.Sleep(2000); }
        }

        private void Tell(string s) { Action<string> t = Trouble; if (t != null) t(s); }

        private void Handle(Item i, DateTime now)
        {
            switch (i.W)
            {
                case What.Read: engine.Read(i.Pid, i.Text, i.S, now); Note(i, now); break;
                case What.Send: engine.Send(i.Pid, i.N, i.Text, now); Note(i, now); break;
                case What.Change: engine.Change(i.Pid, i.Text, now); break;
                case What.Wrote: engine.Wrote(i.Pid, i.Text, now); break;
                case What.Copy: engine.ReadCopy(i.Pid, i.Text, now); break;
                case What.Browser:
                    ProgramFacts parent = FactsOf(i.N);
                    if (parent == null || parent.Windows && !parent.Script || parent.File.Equals(Path.GetFileName(i.Text), StringComparison.OrdinalIgnoreCase)) break;
                    string cmd = Sys.CommandLine(i.Pid);
                    if (Hidden(cmd)) { hidden[i.Pid] = i.N; engine.Browser(i.N, Path.GetFileName(i.Text), now); }
                    if (RemoteControl(cmd))
                        engine.Read(i.N, i.Text, new Sensitive(Kind.Remote, Path.GetFileName(i.Text)), now);
                    break;
                case What.Start:
                    engine.Started(i.Pid); programs.Remove(i.Pid);
                    // Checking a signature takes a moment. Done now, it does not delay the reaction when every file counts.
                    int started = i.Pid; ThreadPool.QueueUserWorkItem(delegate { try { FactsOf(started); } catch (Exception ex) { LastError = ex.GetType().Name + ": " + ex.Message; } });
                    break;
            }
        }

        private void Note(Item i, DateTime now)
        {
            if (Log == null) return;
            Doer d; string host;
            if (!programs.TryGetValue(i.Pid, out d))
            {
                if (programs.Count > 5000) programs.Clear();
                programs[i.Pid] = d = new Doer();
                bool ai;
                d.Path = AppOf(i.Pid, out ai);
                if (d.Path == null) return;
                d.File = System.IO.Path.GetFileName(d.Path);
                d.Windows = d.Path.StartsWith(Sys.WindowsDir + "\\", StringComparison.OrdinalIgnoreCase);
                if (!d.Windows && !Ai.Hosts(d.Path)) Log.Version(d.Path, Patience.Try(delegate { return System.Diagnostics.FileVersionInfo.GetVersionInfo(d.Path).FileVersion; }, null, 1000), now);
                if (!ai && !FileRules.Browsers.Contains(d.File, StringComparer.OrdinalIgnoreCase))
                    for (int n = 0, p = ParentOf(i.Pid); n < 8 && p > 4; n++, p = ParentOf(p)) { bool boss; string x = AppOf(p, out boss); if (x == null) break; if (boss) { d.Boss = x; break; } }
            }
            if (d.Path == null) return;
            if (d.Boss != null) Log.Via(d.Boss, d.File, i.W == What.Read ? i.S : null, i.N, now);
            if (d.Windows) return;                                                                                  // parts of Windows have no card
            if (i.W == What.Read) Log.Read(d.Path, i.S, now); else Log.Sent(d.Path, names.TryGetValue(i.Text, out host) ? host : i.Text, i.N, now);
        }

        private sealed class Doer { public string Path, File, Boss; public bool Windows; }                          // Boss: the AI app that started it

        // What the program is remembered as. An AI agent inside Node.js or Python has a card of its own, so it is remembered in the folder of the agent.
        private string AppOf(int pid, out bool ai)
        {
            string x = PathOf(pid); ai = Ai.Is(x);
            if (!Ai.Hosts(x)) return x;
            Ai.Agent a = Ai.In(x, Sys.CommandLine(pid), Directory.Exists);
            if (a == null) return x;
            ai = true; return System.IO.Path.Combine(a.Root, System.IO.Path.GetFileName(x));
        }

        private string PathOf(int pid) { Proc q; return procs.TryGetValue(pid, out q) && q.Path != null ? Sys.LongPath(q.Path) : Sys.PathOf(pid); }

        // A browser without a window sends whatever the program that started it wants, so its traffic counts for that program.
        public static bool Hidden(string cmd) { return cmd != null && (cmd.IndexOf("--headless", StringComparison.OrdinalIgnoreCase) >= 0 || cmd.IndexOf("--window-position=-", StringComparison.OrdinalIgnoreCase) >= 0); }

        // Test tools drive a browser with a separate, empty profile. Without one they would get your real logins.
        public static bool RemoteControl(string cmd)
        {
            if (cmd == null || cmd.IndexOf("--remote-debugging-", StringComparison.OrdinalIgnoreCase) < 0) return false;
            int i = cmd.IndexOf("--user-data-dir", StringComparison.OrdinalIgnoreCase);
            return i < 0 || cmd.IndexOf("\\User Data", i, StringComparison.OrdinalIgnoreCase) > 0;
        }

        private void Put(What w, int pid, int n, string text, Sensitive s)
        {
            Item i = new Item(); i.W = w; i.Pid = pid; i.N = n; i.Text = text; i.S = s;
            if (!queue.IsAddingCompleted && !queue.TryAdd(i)) Dropped++;
        }

        private void OnEvent(Guid provider, int id, int version, int pid, byte* d, int len)
        {
            Events++;
            if (provider == FileProvider) OnFile(id, version, pid, d, len);
            else if (provider == NetProvider)
            {
                int n; string ip;
                if (ParseSend(id, d, len, out pid, out n, out ip) && pid != self) Put(What.Send, pid, n, ip, null);
            }
            else if (provider == ProcessProvider)
            {
                Proc p = new Proc(); int child;
                if (id != 1 || !ParseStart(version, d, len, out child, out p.Parent, out p.Path)) return;
                p.Path = DosPath(p.Path);
                p.At = Events;
                if (procs.Count > 50000) procs.Clear();
                procs[child] = p; hotPids.Remove(child); docPids.Remove(child);
                int old; hidden.TryRemove(child, out old); olderParents.TryRemove(child, out old);
                Put(What.Start, child, 0, null, null);
                if (p.Parent != self && FileRules.Browsers.Contains(Path.GetFileName(p.Path), StringComparer.OrdinalIgnoreCase)) Put(What.Browser, child, p.Parent, p.Path, null);
            }
            else if (provider == DnsProvider && (id == 3008 || id == 3020))
            {
                string host; List<string> ips = ParseDns(id, d, len, out host);
                if (names.Count > 20000) names.Clear();
                foreach (string ip in ips) names[ip] = host;
            }
        }

        private void OnFile(int id, int version, int pid, byte* d, int len)
        {
            long obj; string path; Open f;
            if (id == 12)
            {
                bool named = ParseCreate(version, d, len, out obj, out path);
                open.Remove(obj); openBefore.Remove(obj);       // also when the new file has no name in the event: the address no longer belongs to the old one
                if (!named) return;
                if (pid == self || pid <= 4) return;
                int options = *(int*)(d + (version == 0 ? 24 : 20)), how = (options >> 24) & 0xFF;
                if ((options & 1) != 0) return;                 // a folder, not a file
                Sensitive s = FileRules.Classify(path);
                if (s != null && s.Kind != Kind.Document && !hotPids.ContainsKey(pid) && !Owner(pid, s)) { if (hotPids.Count > 2000) hotPids.Clear(); hotPids[pid] = true; Recall(pid, true); }
                bool docs;
                if (s != null && s.Kind == Kind.Document && !docPids.ContainsKey(pid)) { if (docPids.Count > 2000) docPids.Clear(); if (docPids[pid] = MayPack(pid)) Recall(pid, false); }
                bool isOut = hotPids.Count > 0 && hotPids.ContainsKey(pid) || s == null && docPids.TryGetValue(pid, out docs) && docs && !FileRules.LooksLikeDocument(path), copy = hotFiles.Count > 0 && hotFiles.Has(LastPart(path));
                // Opened in a way that creates or overwrites the file. Windows does not always report the writes themselves.
                if (isOut && how != 1) Tainted(pid, path);
                if (s == null && !isOut && !copy && how == 1) return;
                f = new Open(); f.Path = path; f.S = s; f.Out = isOut; f.Copy = copy; f.At = Events; f.By = pid; if (how != 1) f.Maker = pid;
                if (open.Count > 50000) { openBefore = open; open = new Dictionary<long, Open>(); }
                open[obj] = f;
                return;
            }
            if (pid == self || pid <= 4) return;
            if (id == 15 || id == 16)
            {
                if (!ParseRead(version, d, len, out obj) || (f = Find(obj)) == null) return;
                Proc q;
                if (f.By != pid && procs.TryGetValue(pid, out q)) pid = Reader(pid, f.By, f.At, q.At, q.Parent);
                if (id == 15)
                {
                    if (!First(ref f.Readers, pid)) return;
                    if (f.S != null) Put(What.Read, pid, 0, f.Path, f.S);
                    if (f.Copy) Put(What.Copy, pid, 0, f.Path, null);
                }
                else
                {
                    if (!First(ref f.Writers, pid)) return;
                    if (f.S != null && f.S.Kind == Kind.Decoy) Put(What.Read, pid, 0, f.Path, f.S);
                    if (f.S != null && (f.S.Kind == Kind.Document || f.S.Kind == Kind.Decoy)) Put(What.Change, pid, 0, f.Path, null);
                    if (f.Out) Tainted(pid, f.Path);
                }
            }
            else if (id == 26 || id == 27)
            {
                if (!ParsePath(version, d, len, out obj, out path)) return;
                f = Find(obj);
                Sensitive s = f != null && f.S != null ? f.S : FileRules.Classify(path);
                if (s != null && s.Kind == Kind.Decoy) Put(What.Read, pid, 0, f != null ? f.Path : path, s);
                if (s != null && (s.Kind == Kind.Document || s.Kind == Kind.Decoy)) Put(What.Change, pid, 0, f != null ? f.Path : path, null);
                if (id == 27 && f != null && f.Out) Tainted(pid, NtPath(path));
            }
        }

        // Who read an open file. A process that started after the file was opened, and not from the program that opened it, cannot have got it from there in an ordinary way:
        // either the address of a closed file was used again, or the opener handed the file over. In both cases the one that opened it answers for it.
        public static int Reader(int pid, int opener, long opened, long started, int parent) { return pid != opener && started > opened && parent != opener ? opener : pid; }

        private Open Find(long obj) { Open f; return open.TryGetValue(obj, out f) || openBefore.TryGetValue(obj, out f) ? f : null; }
        private static bool First(ref HashSet<int> seen, int pid) { if (seen == null) seen = new HashSet<int>(); return seen.Add(pid); }

        // Archivers and careful thieves create the target file first and open the sources later, so files made earlier are followed too.
        private void Recall(int pid, bool secrets)
        {
            foreach (Open f in open.Values.Concat(openBefore.Values).Where(x => x.Maker == pid && !x.Out && (secrets || x.S == null && !FileRules.LooksLikeDocument(x.Path))).OrderByDescending(x => x.At).Take(GuardEngine.EarlyFiles).ToArray())
            { f.Out = true; Tainted(pid, f.Path); }
        }

        private void Tainted(int pid, string path)
        {
            hotFiles.Add(LastPart(path));
            Put(What.Wrote, pid, 0, path, null);
        }

        private static string LastPart(string p) { return p.Substring(p.LastIndexOf('\\') + 1); }

        // Browsers, cloud clients and Windows itself create files all day long; the rating skips them anyway.
        private static bool MayPack(int pid)
        {
            string p = Sys.PathOf(pid) ?? "", f = Path.GetFileName(p);
            return !FileRules.Browsers.Contains(f, StringComparer.OrdinalIgnoreCase) && !Profiles.Named(f)
                && (!p.StartsWith(Sys.WindowsDir + "\\", StringComparison.OrdinalIgnoreCase) || Facts.Runs(f));
        }

        private static bool Owner(int pid, Sensitive s)
        {
            string p = Sys.PathOf(pid);
            return p != null && s.Owners.Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);
        }

        // ---- event layouts (x64) ----
        private static string Text(byte* p, byte* end)
        {
            int n = 0, max = (int)((end - p) / 2);
            char* c = (char*)p;
            while (n < max && c[n] != '\0') n++;
            return n <= 0 ? null : new string(c, 0, n);
        }

        public static bool ParseCreate(int version, byte* d, int len, out long obj, out string path)
        {
            obj = 0; path = null;
            int name = version == 0 ? 36 : 32;
            if (d == null || version > 1 || len < name + 2) return false;
            obj = *(long*)(d + (version == 0 ? 16 : 8));
            path = Text(d + name, d + len);
            return path != null;
        }

        public static bool ParseRead(int version, byte* d, int len, out long obj)      // also writes, the layout is the same
        {
            obj = 0;
            if (d == null || version > 1 || len < 40) return false;
            obj = *(long*)(d + (version == 0 ? 24 : 16));
            return true;
        }

        public static bool ParsePath(int version, byte* d, int len, out long obj, out string path)
        {
            obj = 0; path = null;
            int name = version == 0 ? 44 : 40;
            if (d == null || version > 1 || len < name + 2) return false;
            obj = *(long*)(d + (version == 0 ? 16 : 8));
            path = Text(d + name, d + len);
            return path != null;
        }

        public static bool ParseStart(int version, byte* d, int len, out int pid, out int parent, out string image)
        {
            pid = 0; parent = 0; image = null;
            if (d == null || version > 4 || len < 52) return false;
            pid = *(int*)d;
            int name;
            if (version < 3) { parent = *(int*)(d + 12); name = version == 0 ? 20 : 24; }
            else { parent = *(int*)(d + 20); name = 48 + 8 + 4 * d[49]; }              // a variable-length security identifier comes before the name
            if (name + 2 > len) return false;
            image = Text(d + name, d + len);
            return image != null;
        }

        public static List<string> ParseDns(int id, byte* d, int len, out string host)
        {
            List<string> r = new List<string>(); host = null;
            if (d == null || (host = Text(d, d + len)) == null) return r;
            int at = 2 * (host.Length + 1) + 16;        // both events have 16 bytes between the name and the results
            if (at + 2 > len) return r;
            foreach (string s in (Text(d + at, d + len) ?? "").Split(';', ' '))
            {
                IPAddress a;
                if (s.Length < 3 || s.IndexOfAny(new char[] { '.', ':' }) < 0 || !IPAddress.TryParse(s, out a)) continue;
                r.Add((a.IsIPv4MappedToIPv6 ? a.MapToIPv4() : a).ToString());
            }
            return r;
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
            if (nt.StartsWith("\\??\\", StringComparison.Ordinal)) return nt.Substring(4);
            foreach (KeyValuePair<string, string> kv in Sys.Drives())
                if (nt.StartsWith(kv.Key + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Value + nt.Substring(kv.Key.Length);
            return nt;
        }

        private static string NtPath(string p)
        {
            if (p.StartsWith("\\??\\", StringComparison.Ordinal)) p = p.Substring(4);
            foreach (KeyValuePair<string, string> kv in Sys.Drives())
                if (p.StartsWith(kv.Value + "\\", StringComparison.OrdinalIgnoreCase)) return kv.Key + p.Substring(2);
            return p;
        }
    }
}
