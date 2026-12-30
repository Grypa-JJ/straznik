using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace Straznik
{
    internal class Checks
    {
        private readonly StringBuilder log = new StringBuilder();
        private int failed;

        public void Check(string name, bool ok) { log.AppendLine((ok ? "OK    " : "FAIL  ") + name); if (!ok) failed++; }
        public void Info(string text) { log.AppendLine("      " + text); }

        public int Finish(string outFile)
        {
            log.AppendLine(failed == 0 ? "ALL OK" : "FAILED: " + failed);
            if (outFile != null) File.WriteAllText(outFile, log.ToString(), new UTF8Encoding(true));
            return failed == 0 ? 0 : 1;
        }
    }

    // Harmless stand-in for a data stealer, used only by the tests. It reads the fake file it is given
    // and sends zeros (never the file) to 192.0.2.1, an address reserved for documentation that leads nowhere.
    internal static class Decoy
    {
        public static int Run(string[] a)
        {
            if (a.Length < 4) return 3;
            string file = a[1], beat = a[2], mode = a[3];
            if (mode == "copy") File.Copy(file, beat + ".copy", true);
            else if (mode == "read") File.ReadAllBytes(file);
            byte[] zeros = new byte[1200];
            using (UdpClient u = new UdpClient())
                for (int i = 1; i <= 200; i++)
                {
                    if (mode != "idle") try { u.Send(zeros, zeros.Length, "192.0.2.1", 9); } catch (SocketException) { }
                    File.WriteAllText(beat, i.ToString());
                    Thread.Sleep(100);
                }
            return 0;
        }

        public static int Beat(string f)
        {
            for (int k = 0; k < 20; k++)
                try { int n; if (File.Exists(f) && int.TryParse(File.ReadAllText(f), out n)) return n; Thread.Sleep(15); } catch (IOException) { Thread.Sleep(15); }
            return 0;
        }

        public static Process Start(string exe, string file, string beat, string mode)
        {
            ProcessStartInfo si = new ProcessStartInfo(exe, "--decoy \"" + file + "\" \"" + beat + "\" " + mode);
            si.UseShellExecute = false; si.CreateNoWindow = true;
            return Process.Start(si);
        }
    }

    // Tests that need no administrator rights and change nothing in the system.
    internal static class SelfTest
    {
        private static Checks t;
        private static void Check(string name, bool ok) { t.Check(name, ok); }

        public static int Run(string outFile)
        {
            t = new Checks();
            string dir = Path.Combine(Path.GetTempPath(), "straznik-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string oldStore = Store.Dir;
            Store.Dir = Path.Combine(dir, "data");
            try { Matching(); Encryption(); Scans(dir); Live(); Rating(); Sampling(dir); Events(); Reporting(); Freezing(dir); SystemCalls(); }
            catch (Exception ex) { Check("exception: " + ex, false); }
            finally { Store.Dir = oldStore; Directory.Delete(dir, true); }
            return t.Finish(outFile);
        }

        private static byte[] Random(int n, int seed) { byte[] b = new byte[n]; new Random(seed).NextBytes(b); return b; }

        private static bool Enc(byte[] b)
        {
            long[] h = new long[256]; foreach (byte x in b) h[x]++;
            return Scanner.LooksEncrypted(h, b.Length, b.Take(16).ToArray());
        }

        private static void Matching()
        {
            Matcher m = new Matcher(new string[] { "MachineGuid", "guidance", "Win32_BIOS" });
            byte[] a = Encoding.ASCII.GetBytes("xxMACHINEguid.."), u = Encoding.Unicode.GetBytes("--win32_bios--");
            bool[] h = new bool[3];
            int s = m.Feed(0, a, 7, h);                       // the string is split between two chunks of the file
            m.Feed(s, a.Skip(7).ToArray(), a.Length - 7, h);
            m.Feed(0, u, u.Length, h);
            Check("strings: ASCII across a chunk boundary", h[0]);
            Check("strings: no false match", !h[1]);
            Check("strings: UTF-16", h[2]);
        }

        private static void Encryption()
        {
            int bad = 0;
            for (int i = 0; i < 200; i++) if (!Enc(Random(255 * 1024, i))) bad++;
            Check("encryption: 200 random files recognised (missed: " + bad + ")", bad == 0);
            StringBuilder b = new StringBuilder(); Random rnd = new Random(1);
            while (b.Length < 3000000) b.Append(rnd.Next(100000)).Append(" the quick brown fox ").Append((char)rnd.Next('a', 'z'));
            MemoryStream ms = new MemoryStream();
            using (System.IO.Compression.DeflateStream d = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
            { byte[] x = Encoding.UTF8.GetBytes(b.ToString()); d.Write(x, 0, x.Length); }
            Check("encryption: a compressed file is not mistaken for one (" + ms.Length / 1024 + " KB)", !Enc(ms.ToArray()));
            byte[] png = Random(100000, 5); new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }.CopyTo(png, 0);
            Check("encryption: known format skipped", !Enc(png));
        }

        private static ScanResult Do(string root, ScanResult prev)
        {
            ScanResult r = Scanner.Scan("test", "test", root, null, CancellationToken.None);
            Scanner.Evaluate(r, prev);
            return r;
        }

        private static void Scans(string dir)
        {
            string app = Path.Combine(dir, "app"), res = Path.Combine(app, "resources");
            Directory.CreateDirectory(res);
            File.WriteAllText(Path.Combine(app, "app.exe"), "MZ ordinary program GetAsyncKeyState GetAdaptersAddresses");
            File.WriteAllText(Path.Combine(res, "main.js"), "console.log('machineguid')");
            ScanResult clean = Do(app, null);
            Check("scan: an ordinary app is green", clean.Level == Level.Green);
            Store.Save(clean);
            ScanResult back = Store.Load("test");
            Check("store: a loaded scan equals the saved one", back != null && back.Files.Count == clean.Files.Count
                && back.Files[0].Sha == clean.Files[0].Sha && back.Files[1].Hits.SequenceEqual(clean.Files[1].Hits));

            File.WriteAllBytes(Path.Combine(res, "quiet-module.bin"), Random(255 * 1024, 7));
            ScanResult yellow = Do(app, back);
            Check("scan: an encrypted file alone is yellow", yellow.Level == Level.Yellow);
            Check("changes: the new encrypted file is reported", yellow.Changes.Any(c => c.Contains("quiet-module.bin")));

            File.WriteAllBytes(Path.Combine(res, "native.node"), Encoding.Unicode.GetBytes("MachineGuid;root\\SecurityCenter2;SbieDll.dll;GetExtendedTcpTable"));
            Check("scan: encrypted file + data reader is red", Do(app, back).Level == Level.Red);

            string app2 = Path.Combine(dir, "app2");
            Directory.CreateDirectory(app2);
            WriteAsar(Path.Combine(app2, "app.asar"), Random(100 * 1024, 9));
            ScanResult inner = Do(app2, null);
            Check("scan: encrypted file hidden inside app.asar", inner.Level == Level.Yellow && inner.Reasons.Any(x => x.Contains("hidden.bin")));

            string app3 = Path.Combine(dir, "app3");
            Directory.CreateDirectory(app3);
            File.WriteAllBytes(Path.Combine(app3, "umber-finch.bin"), Random(20000, 3));
            Check("scan: the name umber-finch is red", Do(app3, null).Level == Level.Red);

            string app4 = Path.Combine(dir, "app4");
            Directory.CreateDirectory(app4);
            File.WriteAllText(Path.Combine(app4, "web.js"), "var c={siftBeaconKey:'x'}");
            Check("scan: an anti-fraud script is yellow", Do(app4, null).Level == Level.Yellow);

            Check("key: the same app after an update",
                Sys.KeyFor(@"C:\A\app-1.2.3", @"C:\A\app-1.2.3\x.exe") == Sys.KeyFor(@"C:\A\app-1.3.0", @"C:\A\app-1.3.0\x.exe")
                && Sys.KeyFor(@"C:\Program Files\WindowsApps\Claude_20.1.0.0_x64__abc", null) == "package:claude");
        }

        private static void WriteAsar(string path, byte[] payload)
        {
            string json = "{\"files\":{\"dir\":{\"files\":{\"hidden.bin\":{\"size\":" + payload.Length + ",\"offset\":\"0\"}}}}}";
            byte[] j = Encoding.UTF8.GetBytes(json);
            int pad = (4 - j.Length % 4) % 4;
            using (BinaryWriter w = new BinaryWriter(File.Create(path)))
            {
                w.Write(4); w.Write(8 + j.Length + pad); w.Write(4 + j.Length + pad); w.Write(j.Length);
                w.Write(j); w.Write(new byte[pad]); w.Write(payload);
            }
        }

        private static unsafe LiveHit Parse(Guid g, int id, byte[] d)
        {
            fixed (byte* p = d) return LiveSession.Parse(g, id, 0, 111, p, d.Length);
        }

        private static byte[] Z(string s) { return Encoding.Unicode.GetBytes(s + "\0"); }
        private static byte[] Join(params byte[][] parts) { return parts.SelectMany(x => x).ToArray(); }

        private static void Live()
        {
            LiveHit h = Parse(LiveSession.RegistryProvider, 7, Join(new byte[20], Z(""), Z("MachineGuid"), new byte[2]));
            Check("live: MachineGuid read", h != null && h.Pid == 111 && h.Cat == Cat.Machine);
            Check("live: other values ignored", Parse(LiveSession.RegistryProvider, 7, Join(new byte[20], Z("k"), Z("Wallpaper"))) == null);
            Check("live: truncated data is harmless", Parse(LiveSession.RegistryProvider, 7, new byte[22]) == null);
            LiveHit w = Parse(LiveSession.WmiProvider, 11, Join(Z("{id}"), new byte[8], Z("Start IWbemServices::ExecQuery - root\\cimv2 : SELECT * FROM Win32_BIOS"), Z("PC"), Z("PC"), Z("u"), BitConverter.GetBytes(4321), new byte[8]));
            Check("live: WMI query with the client process ID", w != null && w.Pid == 4321 && w.Signal == "WMI: Win32_BIOS");

            Dictionary<int, string> paths = new Dictionary<int, string> { { 1, @"C:\Apps\bad.exe" }, { 2, @"C:\Windows\System32\reg.exe" }, { 3, @"C:\Windows\System32\svchost.exe" } };
            LiveTracker k = new LiveTracker(delegate(int p) { string s; paths.TryGetValue(p, out s); return s; }, delegate(int p) { return p == 2 ? 1 : 0; }, @"C:\Windows");
            LiveRow r1 = k.Add(New(1, "a", Cat.Machine)), rep = k.Add(New(1, "a", Cat.Machine)), sys = k.Add(New(3, "a", Cat.Machine)), r2 = k.Add(New(2, "b", Cat.Security));
            Check("tracker: a single read raises no alarm", r1 != null && !r1.Alarm);
            Check("tracker: repeats and Windows itself ignored", rep == null && sys == null);
            Check("tracker: reg.exe attributed to the program that started it", r2 != null && r2.Path == @"C:\Apps\bad.exe");
        }

        private static LiveHit New(int pid, string s, Cat c)
        {
            LiveHit h = new LiveHit(); h.When = DateTime.Now; h.Pid = pid; h.Signal = s; h.Cat = c; return h;
        }

        // ---- file protection ----
        private const string Home = @"\Device\HarddiskVolume3\Users\x\";
        private const string ChromeLogins = Home + @"AppData\Local\Google\Chrome\User Data\Default\Login Data";
        private static readonly DateTime T0 = new DateTime(2026, 1, 1, 12, 0, 0);

        private static ProgramFacts Prog(string file, bool signed, bool risky)
        {
            ProgramFacts p = new ProgramFacts();
            p.File = file; p.Path = (risky ? @"C:\Users\x\Downloads\" : @"C:\Users\x\AppData\Local\Programs\a\") + file;
            p.Signed = signed; p.RiskyPlace = risky; p.Signature = signed ? "valid: Test" : "no signature";
            return p;
        }

        // Runs a scenario and returns the incidents it raised.
        private static List<Incident> Play(ProgramFacts p, bool trusted, List<string> sample, Action<GuardEngine> scenario)
        {
            List<Incident> r = new List<Incident>();
            scenario(new GuardEngine(delegate { return p; }, delegate { return trusted; }, delegate { return 100000; }, delegate { return sample ?? new List<string>(); }, r.Add));
            return r;
        }

        private static void Touch(GuardEngine e, string path, double sec) { Sensitive s = FileRules.Classify(path); if (s != null) e.Read(7, path, s, T0.AddSeconds(sec)); }
        private static void Send(GuardEngine e, int bytes, double sec) { e.Send(7, bytes, "203.0.113.5", T0.AddSeconds(sec)); }
        private static Risk Top(List<Incident> l) { return l.Count == 0 ? Risk.None : l.Max(i => i.Risk); }
        private static void ManyDocs(GuardEngine e) { for (int i = 0; i < 100; i++) Touch(e, Home + @"Documents\f" + i + ".pdf", i * 0.1); Send(e, 60000000, 11); }

        private static void Rating()
        {
            List<Incident> a = Play(Prog("x.exe", false, false), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); });
            Check("rating: unsigned program reading browser passwords is blocked before it sends anything", Top(a) == Risk.Block && a[0].Sent == 0);
            Check("rating: Chrome may read its own passwords", Top(Play(Prog("chrome.exe", true, false), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); Send(e, 9999999, 1); })) == Risk.None);
            Check("rating: a fake chrome.exe is blocked", Top(Play(Prog("chrome.exe", false, true), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); })) == Risk.Block);
            List<Incident> s = Play(Prog("backup.exe", true, false), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); Send(e, 500000, 1); Send(e, 500000, 2); });
            Check("rating: signed program gets one warning, not a block", Top(s) == Risk.Warning && s.Count == 1);
            Check("rating: signed program reading passwords and keys and sending is blocked",
                Top(Play(Prog("z.exe", true, false), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); Touch(e, Home + @".ssh\id_ed25519", 1); Send(e, 50000, 2); })) == Risk.Block);
            Check("rating: a trusted program is left alone", Top(Play(Prog("x.exe", false, true), true, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); })) == Risk.None);

            ProgramFacts ps = Prog("powershell.exe", true, false); ps.Windows = true; ps.Script = true;
            Check("rating: PowerShell reading browser passwords is blocked", Top(Play(ps, false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); })) == Risk.Block);
            ProgramFacts ex = Prog("explorer.exe", true, false); ex.Windows = true;
            Check("rating: Windows components are left alone", Top(Play(ex, false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); ManyDocs(e); })) == Risk.None);

            Check("rating: OneDrive uploading documents is normal", Top(Play(Prog("OneDrive.exe", true, false), false, null, ManyDocs)) == Risk.None);
            Check("rating: a fake OneDrive.exe uploading documents is reported", Top(Play(Prog("OneDrive.exe", false, false), false, null, ManyDocs)) == Risk.Warning);
            List<string> pesel = new List<string> { "national IDs: 2" };
            Check("rating: a program from Downloads sending a file with ID numbers is blocked",
                Top(Play(Prog("x.exe", false, true), false, pesel, delegate(GuardEngine e) { Touch(e, Home + @"Documents\tax.docx", 0); Send(e, 90000, 1); })) == Risk.Block);
            Check("rating: a signed program is never frozen for documents alone", Top(Play(Prog("y.exe", true, false), false, pesel, ManyDocs)) == Risk.Warning);
            Check("rating: one ordinary document is not suspicious",
                Top(Play(Prog("x.exe", false, false), false, null, delegate(GuardEngine e) { Touch(e, Home + @"Documents\note.txt", 0); Send(e, 90000, 1); })) == Risk.None);
            Check("rating: data sent before the read does not count", Top(Play(Prog("x.exe", false, false), false, pesel, delegate(GuardEngine e) { Send(e, 9000000, 0); Touch(e, Home + @"Documents\tax.docx", 1); e.Tick(T0.AddSeconds(2)); })) == Risk.None);
            Check("files: public keys, known_hosts and Discord's own cookies are not secrets", FileRules.Classify(Home + @".ssh\id_rsa.pub") == null
                && FileRules.Classify(Home + @".ssh\known_hosts") == null && FileRules.Classify(Home + @"AppData\Roaming\discord\Network\Cookies") == null);
        }

        private static void Sampling(string dir)
        {
            // Made-up numbers with correct check digits.
            string text = "a 44051401359 b 4539 5787 6362 1486 c PL61 1090 1014 0000 0712 1981 2874 password: hunter22 44051401358 1234567890123456";
            List<string> r = Sampler.CheckText(text);
            Check("sample: ID, account and card numbers, passwords (" + string.Join("; ", r.ToArray()) + ")",
                r.Any(x => x.Contains("PESEL") && x.EndsWith(": 1")) && r.Any(x => x.StartsWith("bank account") && x.EndsWith(": 1")) && r.Any(x => x.StartsWith("payment card")) && r.Any(x => x.StartsWith("written-down")));
            Check("sample: results never contain the data itself", !r.Any(x => x.Contains("4405") || x.Contains("hunter")));
            Check("sample: ordinary text is clean", Sampler.CheckText("Meeting on 2026-12-30 at 14:00, call 601 234 567, order 20261230001").Count == 0);
            string docx = Path.Combine(dir, "a.docx");
            using (FileStream fs = File.Create(docx))
            using (System.IO.Compression.ZipArchive z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
            using (StreamWriter w = new StreamWriter(z.CreateEntry("word/document.xml").Open())) w.Write("<w:t>ID</w:t><w:t>44051401359</w:t>");
            Check("sample: looks inside .docx", Sampler.CheckFile(docx).Count == 1);
            Check("sample: a damaged file is harmless", Sampler.CheckFile(Path.Combine(dir, "missing.docx")).Count == 0);
        }

        private static unsafe void Events()
        {
            byte[] c1 = Join(new byte[8], BitConverter.GetBytes(77L), new byte[16], Z(ChromeLogins)), c0 = Join(new byte[16], BitConverter.GetBytes(78L), new byte[12], Z("abc"));
            byte[] rd = Join(new byte[16], BitConverter.GetBytes(77L), new byte[24]);
            byte[] v4 = Join(BitConverter.GetBytes(9), BitConverter.GetBytes(1400), new byte[] { 203, 0, 113, 5 }, new byte[24]), lo = Join(BitConverter.GetBytes(9), BitConverter.GetBytes(1400), new byte[] { 127, 0, 0, 1 }, new byte[24]);
            byte[] v6 = Join(BitConverter.GetBytes(9), BitConverter.GetBytes(50), IPAddress.Parse("2001:db8::1").GetAddressBytes(), new byte[40]);
            long o; string p, ip; int pid, n; bool ok;
            fixed (byte* d = c1) ok = GuardSession.ParseCreate(1, d, c1.Length, out o, out p) && o == 77 && p == ChromeLogins;
            fixed (byte* d = c0) ok &= GuardSession.ParseCreate(0, d, c0.Length, out o, out p) && o == 78 && p == "abc";
            Check("events: file open (both versions)", ok);
            fixed (byte* d = rd) ok = GuardSession.ParseRead(1, d, rd.Length, out o) && o == 77 && !GuardSession.ParseRead(1, d, 10, out o);
            Check("events: file read", ok);
            fixed (byte* d = v4) ok = GuardSession.ParseSend(10, d, v4.Length, out pid, out n, out ip) && pid == 9 && n == 1400 && ip == "203.0.113.5";
            fixed (byte* d = v6) ok &= GuardSession.ParseSend(58, d, v6.Length, out pid, out n, out ip) && ip == "2001:db8::1";
            fixed (byte* d = lo) ok &= !GuardSession.ParseSend(10, d, lo.Length, out pid, out n, out ip);
            Check("events: data sent over IPv4 and IPv6, local traffic ignored", ok);
        }

        private static void Reporting()
        {
            Incident i = Play(Prog("x&copy;.exe", false, true), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); })[0];
            i.Sent = 5000; i.Actions.Add("test");
            Reports.Save(i);
            string h = File.ReadAllText(i.ReportPath);
            Check("report: reasons, score and advice", h.Contains("passwords saved in the browser") && h.Contains(">" + i.Score + "<") && h.Contains("Change them on another device"));
            Check("report: a program name cannot inject HTML", !h.Contains("x&copy;.exe") && h.Contains("x&amp;copy;.exe"));
        }

        private static void Freezing(string dir)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName, beat = Path.Combine(dir, "beat.txt");
            using (Process p = Decoy.Start(exe, "-", beat, "idle"))
            {
                Thread.Sleep(900);
                int before = Decoy.Beat(beat);
                bool frozen = Blocker.Freeze(p.Id, exe);
                Thread.Sleep(150);
                int a = Decoy.Beat(beat); Thread.Sleep(600); int b = Decoy.Beat(beat);
                Check("freeze: the program stops", before > 0 && frozen && a == b);
                bool resumed = Blocker.Resume(p.Id, exe); Thread.Sleep(600);
                Check("freeze: the program continues after being restored", resumed && Decoy.Beat(beat) > b);
                Check("freeze: a different path is refused", !Blocker.Freeze(p.Id, @"C:\other.exe"));
                Check("freeze: Straznik does not freeze itself", !Blocker.Freeze(Process.GetCurrentProcess().Id, exe));
                Check("end: the program is closed", Blocker.Kill(p.Id, exe) && p.WaitForExit(3000));
            }
        }

        private static void SystemCalls()
        {
            List<AppEntry> l = Sys.Apps();
            int self = Process.GetCurrentProcess().Id;
            Check("system: app list (" + l.Count + ")", l.Count > 0 && l.Any(a => a.Pids.Count > 0));
            Check("system: path and parent of this process", Sys.PathOf(self) != null && Sys.ParentOf(self) > 0);
            Check("system: device names map to drive letters", Sys.Drives().Count > 0 && GuardSession.DosPath(Sys.Drives().First().Key + @"\a\b") == Sys.Drives().First().Value + @"\a\b");
            ProgramFacts me = Facts.OfFile(Sys.PathOf(self)), win = Facts.OfFile(Path.Combine(Sys.WindowsDir, "explorer.exe"));
            Check("system: this build is unsigned, Explorer is part of Windows", !me.Signed && win.Signed && win.Windows);
            Firewall.Blocked();
            Check("system: firewall rules can be read", true);
        }
    }

    // End-to-end test. Needs administrator rights. Reacts only to its own decoy and removes everything it creates.
    internal static class AdminTest
    {
        public static int Run(string outFile)
        {
            Checks t = new Checks();
            if (!Sys.IsAdmin()) { t.Check("administrator rights", false); return t.Finish(outFile); }
            string dir = Path.Combine(Path.GetTempPath(), "straznik-admintest-" + Guid.NewGuid().ToString("N"));
            string profile = Path.Combine(dir, @"Google\Chrome\User Data\Default"), fake = Path.Combine(profile, "Login Data");
            string oldStore = Store.Dir;
            try
            {
                Directory.CreateDirectory(profile);
                byte[] data = new byte[40000]; new Random(1).NextBytes(data); File.WriteAllBytes(fake, data);
                Store.Dir = Path.Combine(dir, "data");
                Guard(t, dir, fake, "read");
                Guard(t, dir, fake, "copy");
                LiveView(t);
            }
            catch (Exception ex) { t.Check("exception: " + ex, false); }
            finally
            {
                Store.Dir = oldStore;
                for (int i = 0; i < 10 && Directory.Exists(dir); i++) try { Directory.Delete(dir, true); } catch (IOException) { Thread.Sleep(200); } catch (UnauthorizedAccessException) { Thread.Sleep(200); }
                t.Check("cleanup: test files and firewall rules removed", !Directory.Exists(dir) && !Firewall.Blocked().Any(x => x.StartsWith(dir, StringComparison.OrdinalIgnoreCase)));
            }
            return t.Finish(outFile);
        }

        private static void Guard(Checks t, string dir, string fake, string mode)
        {
            string exe = Path.Combine(dir, "decoy-" + mode + ".exe"), beat = Path.Combine(dir, mode + ".txt");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            Incident got = null; int beatAtFreeze = 0;
            ManualResetEvent done = new ManualResetEvent(false);
            GuardSession g = new GuardSession("StraznikTest", delegate { return false; }, delegate(Incident i)
            {
                // Everything except the decoy is ignored, so the test cannot touch real programs.
                if (!i.Program.Path.Equals(exe, StringComparison.OrdinalIgnoreCase) || i.Risk != Risk.Block || got != null) return;
                Blocker.Block(i); beatAtFreeze = Decoy.Beat(beat); Reports.Save(i); got = i; done.Set();
            });
            Process p = null;
            try
            {
                g.Start(); Thread.Sleep(1000);
                p = Decoy.Start(exe, fake, beat, mode);
                bool seen = done.WaitOne(10000);
                t.Check(mode + ": reading browser passwords detected", seen);
                t.Info("events seen: " + g.Events + ", dropped: " + g.Dropped);
                if (!seen) return;
                Thread.Sleep(200); int a = Decoy.Beat(beat); Thread.Sleep(600);
                t.Check(mode + ": the program was frozen", got.Frozen && a == Decoy.Beat(beat));
                t.Info("the decoy managed to send about " + beatAtFreeze * 1200 / 1024 + " KB before it was frozen");
                t.Check(mode + ": network blocked in the firewall", Firewall.Blocked().Contains(exe, StringComparer.OrdinalIgnoreCase));
                t.Check(mode + ": report saved", File.Exists(got.ReportPath));
            }
            finally
            {
                g.Dispose();
                if (p != null) { Blocker.Kill(p.Id, exe); p.WaitForExit(3000); p.Dispose(); }
                Firewall.UnblockExe(exe);
            }
        }

        private static void LiveView(Checks t)
        {
            HashSet<string> seen = new HashSet<string>();
            using (LiveSession s = new LiveSession(delegate(LiveHit h) { lock (seen) seen.Add(h.Signal); }))
            {
                s.Start(); Thread.Sleep(1000);
                ProcessStartInfo si = new ProcessStartInfo("powershell.exe", "-NoProfile -Command \"$null = (Get-ItemProperty HKLM:\\SOFTWARE\\Microsoft\\Cryptography).MachineGuid; $null = Get-CimInstance Win32_BIOS\"");
                si.UseShellExecute = false; si.CreateNoWindow = true;
                using (Process p = Process.Start(si)) p.WaitForExit(15000);
                for (int i = 0; i < 20; i++) { lock (seen) if (seen.Contains("registry: MachineGuid") && seen.Contains("WMI: Win32_BIOS")) break; Thread.Sleep(150); }
            }
            t.Check("live view: registry read seen", seen.Contains("registry: MachineGuid"));
            t.Check("live view: WMI query seen", seen.Contains("WMI: Win32_BIOS"));
        }
    }
}
