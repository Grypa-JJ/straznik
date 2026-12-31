using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Windows.Forms;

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

    // Harmless stand-in for malware, used only by the tests. It works on the fake files it is given
    // and sends zeros (never the files) to 192.0.2.1, an address reserved for documentation that leads nowhere.
    internal static class Decoy
    {
        public static int Run(string[] a)
        {
            if (a.Length < 4) return 3;
            string file = a[1], beat = a[2], mode = a[3];
            int seconds; if (!int.TryParse(file, out seconds)) seconds = 240;
            if (mode == "clip") return LureRun.Copy(file, beat);
            if (mode == "eye") return Spy.Watch(beat, seconds);
            if (mode.StartsWith("ear", StringComparison.Ordinal)) return Spy.Listen(beat, seconds, int.Parse(mode.Substring(3)));     // ear-1: the microphone Windows prefers
            if (mode == "dll") return LoadLibraryW(Path.GetFileName(file)) == IntPtr.Zero && LoadLibraryW(file) != IntPtr.Zero ? 7 : 8;     // 7: not found by name, although it is there and works
            if (mode == "read") File.ReadAllBytes(file);
            else if (mode == "copy" || mode == "thief") File.Copy(file, beat + ".copy", true);
            else if (mode == "tool") Tool("esentutl.exe", "/y \"" + file + "\" /d \"" + beat + ".copy\" /o");
            else if (mode == "ransom") Scramble(file);
            else if (mode == "use") { Use(file, true); }
            else if (mode == "pack") Pack(file, beat + ".zip");
            else if (mode == "browser") { foreach (string f in Directory.GetFiles(file)) File.ReadAllBytes(f); Post(beat); }
            if (mode == "thief" || mode == "pack") return 0;  // makes the copy and leaves: another program sends it
            byte[] zeros = new byte[1200];
            bool quiet = mode == "idle" || mode == "browser" || mode == "use" || mode == "ransom";
            using (UdpClient u = new UdpClient())
                for (int i = 1; i <= 200; i++)
                {
                    if (!quiet) try { u.Send(zeros, zeros.Length, "192.0.2.1", 9); } catch (SocketException) { }
                    File.WriteAllText(beat, i.ToString());
                    Thread.Sleep(100);
                }
            return 0;
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr LoadLibraryW(string name);

        private static void Tool(string exe, string args)
        {
            ProcessStartInfo si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, exe), args);
            si.UseShellExecute = false; si.CreateNoWindow = true;
            using (Process p = Process.Start(si)) p.WaitForExit(10000);
        }

        private static void Pack(string dir, string zip)
        {
            using (FileStream fs = File.Create(zip))
            using (System.IO.Compression.ZipArchive z = new System.IO.Compression.ZipArchive(fs, System.IO.Compression.ZipArchiveMode.Create))
                foreach (string f in Directory.GetFiles(dir)) using (Stream s = z.CreateEntry(Path.GetFileName(f)).Open()) { byte[] b = File.ReadAllBytes(f); s.Write(b, 0, b.Length); }
        }

        // Starts a browser without a window. The page (made by the test) sends zeros to the test itself.
        private static void Post(string beat)
        {
            ProcessStartInfo si = new ProcessStartInfo(File.ReadAllText(beat + ".browser"), "--headless=new --disable-gpu --no-first-run --user-data-dir=\"" + beat + ".profile\" \"" + File.ReadAllText(beat + ".url") + "\"");
            si.UseShellExecute = false; Process.Start(si).Dispose();
        }

        // Overwrites made-up documents in the test folder with random data.
        private static void Scramble(string dir)
        {
            if (dir.IndexOf("straznik-", StringComparison.Ordinal) < 0) return;
            Random r = new Random(3); byte[] b = new byte[20000];
            foreach (string f in Directory.GetFiles(dir)) { r.NextBytes(b); File.WriteAllBytes(f, b); File.Move(f, f + ".locked"); Thread.Sleep(20); }
        }

        // Writes the same record Windows writes when a program starts using the microphone, but in a test key.
        public static void Use(string key, bool on)
        {
            string exe = Process.GetCurrentProcess().MainModule.FileName;
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key + "\\NonPackaged\\" + exe.Replace('\\', '#')))
            {
                k.SetValue("LastUsedTimeStop", on ? 0L : DateTime.Now.ToFileTimeUtc(), Microsoft.Win32.RegistryValueKind.QWord);
                if (on) k.SetValue("LastUsedTimeStart", DateTime.Now.ToFileTimeUtc(), Microsoft.Win32.RegistryValueKind.QWord);
            }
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
            try { Matching(); Encryption(); Scans(dir); Live(); Rating(); Chains(); Patient(); Observing(); Ransom(dir); Sampling(dir); Events(); Rubbish(); Damaged(dir); Reporting(); Freezing(dir); FarAway(dir); Gate(); TwoSources(); LureTest.Judge(t); Accident(); LookTest.Judge(t); GateForReal(dir); Clip(); Startup(dir); Language(); Rights(dir); Acts(); Quiet(); Cards(); Shields(); Taking(dir); OwnSafety(dir); SystemCalls(); }
            catch (Exception ex) { Check("exception: " + ex, false); }
            finally
            {
                Store.Dir = oldStore;
                try { Directory.Delete(@"\\?\" + dir, true); } catch (IOException ex) { Check("cleanup: " + ex.Message, false); } catch (UnauthorizedAccessException ex) { Check("cleanup: " + ex.Message, false); }
            }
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
            LiveTracker k = new LiveTracker(delegate(int p) { string s; paths.TryGetValue(p, out s); return s; }, delegate(int p) { return p == 2 ? 1 : 0; }, delegate(string p) { return p.StartsWith(@"C:\Windows\"); });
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

            ProgramFacts drive = Prog("OneDrive.exe", true, false), copycat = Prog("OneDrive.exe", true, false); drive.Signature = "valid: Microsoft Corporation"; copycat.Signature = "valid: Other Ltd";
            Check("rating: OneDrive uploading documents is normal", Top(Play(drive, false, null, ManyDocs)) == Risk.None);
            Check("rating: a program of another company named OneDrive.exe is reported", Top(Play(copycat, false, new List<string> { "national IDs: 2" }, ManyDocs)) == Risk.Warning);
            Check("rating: OneDrive reading browser passwords is reported all the same", Top(Play(drive, false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); Send(e, 9000, 1); })) != Risk.None);
            Check("rating: OneDrive destroying documents is reported all the same", Top(Play(drive, false, null, delegate(GuardEngine e) { e.IsBroken = delegate { return true; }; for (int i = 0; i < 60; i++) e.Change(7, Home + @"Documents\f" + i + ".docx", T0.AddSeconds(i * 0.1)); e.Tick(T0.AddSeconds(9)); })) == Risk.Block);
            List<string[]> pack = Profiles.Parse("# note\n\na.exe | package Some.App | x | y\nbroken | line\nb.exe |  | x | y"); ProgramFacts st = Prog("a.exe", true, false); st.Signature = "valid: app package"; st.Path = @"C:\Program Files\WindowsApps\Some.App_1.0_x64__q\a.exe";
            bool store = pack.Count == 1 && Profiles.Sends(st, pack); st.Path = @"C:\Program Files\WindowsApps\Some.Apple_1.0_x64__q\a.exe"; Check("profiles: a Store app is recognised by its package", store && !Profiles.Sends(st, pack));
            Check("profiles: every entry of the real list can be read", Profiles.All.Count >= 4 && Profiles.All.All(x => x[0].EndsWith(".exe") && x[2].Length > 0));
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

        // Several programs working together. pid 7: the thief, 8: a tool or helper it started, 9: an unrelated program.
        private static List<Incident> Team(ProgramFacts seven, ProgramFacts eight, ProgramFacts nine, Action<GuardEngine> scenario)
        {
            List<Incident> r = new List<Incident>();
            GuardEngine e = new GuardEngine(delegate(int p) { return p == 7 ? seven : p == 8 ? eight : p == 9 ? nine : null; }, delegate { return false; }, delegate { return 100000; }, delegate { return new List<string>(); }, r.Add);
            e.Parent = delegate(int p) { return p == 8 ? 7 : 0; };
            scenario(e);
            return r;
        }

        private static void Chains()
        {
            ProgramFacts bad = Prog("x.exe", false, false), good = Prog("other.exe", true, false), tool = Prog("esentutl.exe", true, false), ps = Prog("powershell.exe", true, false), shell = Prog("explorer.exe", true, false);
            tool.Windows = tool.Tool = tool.Microsoft = true; ps.Windows = ps.Script = ps.Microsoft = true; shell.Windows = shell.Microsoft = true;
            Sensitive s = FileRules.Classify(ChromeLogins);
            List<Incident> a = Team(bad, tool, null, delegate(GuardEngine e) { e.Read(8, ChromeLogins, s, T0); });
            Check("chain: a Windows tool copying passwords exposes the program that started it", a.Any(i => i.Pid == 7 && i.Risk == Risk.Block) && a.Any(i => i.Pid == 8));
            a = Team(shell, tool, null, delegate(GuardEngine e) { e.Read(8, ChromeLogins, s, T0); });
            Check("chain: Explorer is not blamed for a tool the user started", a.All(i => i.Pid == 8));
            a = Team(bad, tool, null, delegate(GuardEngine e) { for (int i = 0; i < 60; i++) e.Read(8, Home + @"Documents\f" + i + ".pdf", FileRules.Classify(Home + @"Documents\f1.pdf"), T0); });
            Check("chain: copying your own documents with a tool is normal", a.Count == 0);
            a = Team(good, bad, null, delegate(GuardEngine e) { e.Read(7, ChromeLogins, s, T0); e.Read(7, Home + @".ssh\id_rsa", FileRules.Classify(Home + @".ssh\id_rsa"), T0); e.Send(8, 50000, "203.0.113.5", T0.AddSeconds(1)); e.Tick(T0.AddSeconds(2)); });
            Check("chain: data sent by a helper counts for the program that read the secrets", a.Any(i => i.Pid == 7 && i.Risk == Risk.Block && i.Sent == 50000));
            a = Team(bad, null, Prog("sender.exe", false, false), delegate(GuardEngine e) { e.Read(7, ChromeLogins, s, T0); e.Wrote(7, "t.bin", T0); e.ReadCopy(9, "T.BIN", T0.AddSeconds(30)); });
            Check("chain: whoever reads the stolen copy is caught too", a.Any(i => i.Pid == 9 && i.Risk == Risk.Block && i.Reasons[0].Text.Contains("copy made by x.exe")));
            a = Team(bad, null, Prog("sender.exe", false, false), delegate(GuardEngine e) { e.Wrote(7, "t.bin", T0); e.Read(7, ChromeLogins, s, T0); e.ReadCopy(9, "t.bin", T0.AddSeconds(30)); });
            Check("chain: also when the copy was created before the first read", a.Any(i => i.Pid == 9 && i.Risk == Risk.Block));
            a = Team(good, null, bad, delegate(GuardEngine e) { e.Wrote(7, "t.bin", T0); e.ReadCopy(9, "t.bin", T0); });
            Check("chain: ordinary files passed between programs are ignored", a.Count == 0);
            a = Play(ps, false, null, delegate(GuardEngine e) { e.AllowOnce(7, ps.Path); Touch(e, ChromeLogins, 0); });
            Check("once: a script allowed once continues", a.Count == 0);
            Check("trust: interpreters and copying tools can never be trusted for good", !Trust.CanTrust(ps) && !Trust.CanTrust(tool) && Trust.CanTrust(good));

            Sensitive remote = new Sensitive(Kind.Remote, "chrome.exe"), decoy = FileRules.Classify(Home + @"Documents\" + FileRules.DecoyNames[0]);
            Check("remote control: an unsigned program driving your browser is blocked", Top(Play(bad, false, null, delegate(GuardEngine e) { e.Read(7, "chrome", remote, T0); })) == Risk.Block);
            Check("remote control: only with your real profile", GuardSession.RemoteControl("chrome.exe --remote-debugging-port=9222") && GuardSession.RemoteControl("chrome --remote-debugging-pipe --user-data-dir=\"C:\\Users\\x\\AppData\\Local\\Google\\Chrome\\User Data\"")
                && !GuardSession.RemoteControl("chrome --remote-debugging-pipe --user-data-dir=C:\\Temp\\playwright") && !GuardSession.RemoteControl("chrome.exe --headless") && !GuardSession.RemoteControl(null));
            Check("decoy: an unsigned program is blocked, a signed one gets a warning", decoy.Kind == Kind.Decoy && Top(Play(bad, false, null, delegate(GuardEngine e) { e.Read(7, "d", decoy, T0); })) == Risk.Block
                && Top(Play(good, false, null, delegate(GuardEngine e) { e.Read(7, "d", decoy, T0); })) == Risk.Warning);
            ProgramFacts av = Prog("MsMpEng.exe", true, false); av.Microsoft = true;
            Check("decoy: Microsoft Defender may look at it", Top(Play(av, false, null, delegate(GuardEngine e) { e.Read(7, "d", decoy, T0); })) == Risk.None);
        }

        private static void Docs(GuardEngine e, int pid, int count, double gap) { Sensitive s = FileRules.Classify(Home + @"Documents\a.pdf"); for (int i = 0; i < count; i++) { DateTime at = T0.AddSeconds(i * gap); e.Read(pid, Home + @"Documents\f" + i + ".pdf", s, at); e.Tick(at); } }

        // Thieves that try to stay below the limits.
        private static void Patient()
        {
            ProgramFacts bad = Prog("x.exe", false, true), plain = Prog("viewer.exe", false, false), good = Prog("other.exe", true, false), mail = Prog("thunderbird.exe", true, false), curl = Prog("curl.exe", true, false);
            curl.Windows = curl.Script = curl.Microsoft = true;
            Check("slow: one document every 15 seconds, then sending, is caught", Top(Play(bad, false, null, delegate(GuardEngine e) { Docs(e, 7, 210, 15); Send(e, 9000000, 3200); e.Tick(T0.AddSeconds(3201)); })) == Risk.Block);
            Check("slow: a break of 20 minutes does not make Straznik forget", Top(Play(bad, false, null, delegate(GuardEngine e) { Docs(e, 7, 210, 1.6); e.Tick(T0.AddSeconds(1500)); Send(e, 9000000, 1600); })) == Risk.Block);
            Check("slow: looking through 210 photos in an unsigned viewer is normal", Top(Play(plain, false, null, delegate(GuardEngine e) { Docs(e, 7, 210, 15); })) == Risk.None);
            Check("slow: 210 documents over a whole day are normal", Top(Play(plain, false, null, delegate(GuardEngine e) { Docs(e, 7, 210, 400); })) == Risk.None);

            List<Incident> a = Team(plain, null, bad, delegate(GuardEngine e) { e.Wrote(7, "pack.zip", T0); Docs(e, 7, 60, 0.1); e.ReadCopy(9, "PACK.ZIP", T0.AddMinutes(30)); e.Send(9, 900000, "203.0.113.5", T0.AddMinutes(30)); e.Tick(T0.AddMinutes(31)); });
            Check("archive: an unknown program sending an archive of your documents is blocked", a.Any(i => i.Pid == 9 && i.Risk == Risk.Block && i.Kinds.SetEquals(new Kind[] { Kind.Document })));
            a = Team(plain, null, curl, delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); e.Wrote(7, "pack.zip", T0.AddSeconds(8)); e.ReadCopy(9, "pack.zip", T0.AddMinutes(1)); e.Send(9, 900000, "203.0.113.5", T0.AddMinutes(1)); e.Tick(T0.AddMinutes(2)); });
            Check("archive: curl sending it is reported", a.Any(i => i.Pid == 9 && i.Risk == Risk.Warning));
            a = Team(plain, null, mail, delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); e.Wrote(7, "pack.zip", T0.AddSeconds(8)); e.ReadCopy(9, "pack.zip", T0.AddMinutes(1)); e.Send(9, 900000, "203.0.113.5", T0.AddMinutes(1)); e.Tick(T0.AddMinutes(2)); });
            Check("archive: a signed mail program sending it is normal", a.All(i => i.Pid != 9));
            a = Team(plain, null, bad, delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); e.Wrote(7, "photo1.jpg", T0.AddSeconds(8)); e.ReadCopy(9, "photo1.jpg", T0.AddMinutes(1)); e.Send(9, 900000, "203.0.113.5", T0.AddMinutes(1)); e.Tick(T0.AddMinutes(2)); });
            Check("archive: a converted photo is not an archive", a.All(i => i.Pid != 9));
            a = Team(plain, null, bad, delegate(GuardEngine e) { Docs(e, 7, 10, 0.1); e.Wrote(7, "pack.zip", T0.AddSeconds(8)); e.ReadCopy(9, "pack.zip", T0.AddMinutes(1)); });
            Check("archive: a few documents are not followed", a.Count == 0);
            a = Team(good, null, bad, delegate(GuardEngine e) { e.Wrote(7, "pack.zip", T0); for (int i = 0; i < 5000; i++) e.Wrote(9, "noise" + i, T0.AddSeconds(1)); Docs(e, 7, 60, 0.1); e.ReadCopy(9, "pack.zip", T0.AddMinutes(1)); e.Send(9, 900000, "203.0.113.5", T0.AddMinutes(1)); e.Tick(T0.AddMinutes(2)); });
            Check("archive: thousands of other files do not push out the trace", a.Any(i => i.Pid == 9 && i.Risk == Risk.Block));
            a = new List<Incident>(); ProgramFacts signed = Prog("signed.exe", true, false);
            GuardEngine both = new GuardEngine(delegate(int p) { return p == 9 ? signed : good; }, delegate { return false; }, delegate { return 100000; }, delegate { return new List<string> { "card numbers: 2" }; }, a.Add);
            Docs(both, 7, 60, 0.1); both.Wrote(7, "pack.zip", T0.AddSeconds(8)); Docs(both, 9, 60, 0.1); both.ReadCopy(9, "pack.zip", T0.AddMinutes(1)); both.Send(9, 90000000, "203.0.113.5", T0.AddMinutes(1)); both.Tick(T0.AddMinutes(2));
            Check("archive: a signed program is never frozen for documents alone, even with " + a.Where(i => i.Pid == 9).Select(i => i.Score).DefaultIfEmpty(0).Max() + " points", Top(a) == Risk.Warning && a.Any(i => i.Pid == 9 && i.Score >= GuardEngine.BlockAt));

            ProgramFacts chrome = Prog("chrome.exe", true, false);
            Action<GuardEngine, int> browse = delegate(GuardEngine e, int owner) { e.HiddenFor = delegate(int p) { return p == 9 ? owner : 0; }; Docs(e, 7, 60, 0.1); e.Send(9, 9000000, "203.0.113.5", T0.AddSeconds(20)); e.Tick(T0.AddSeconds(21)); };
            Check("browser: data sent by an invisible browser counts for the program that started it", Team(bad, null, chrome, delegate(GuardEngine e) { browse(e, 7); }).Any(i => i.Pid == 7 && i.Risk == Risk.Block && i.Sent == 9000000));
            Check("browser: your own browsing does not", Team(bad, null, chrome, delegate(GuardEngine e) { browse(e, 0); }).All(i => i.Sent == 0));
            a = Team(bad, null, chrome, delegate(GuardEngine e) { e.Browser(7, "chrome.exe", T0); Docs(e, 7, 60, 0.1); });
            Check("browser: an unknown program that read many documents is blocked before the invisible browser sends anything", a.Any(i => i.Pid == 7 && i.Risk == Risk.Block && i.Sent == 0));
            Check("browser: starting an invisible browser alone is normal", Team(bad, null, chrome, delegate(GuardEngine e) { e.Browser(7, "chrome.exe", T0); e.Tick(T0.AddSeconds(1)); }).Count == 0);
            List<int> late = new List<int>();
            a = Team(bad, plain, null, delegate(GuardEngine e) { e.Joined = delegate(Incident i, int p) { late.Add(p); }; Docs(e, 8, 1, 1); Docs(e, 7, 60, 0.1); e.Send(8, 9000000, "203.0.113.5", T0.AddSeconds(20)); e.Tick(T0.AddSeconds(21)); });
            Check("helper: a child that sends for the program is named, also when it read a document of its own", a.Any(i => i.Pid == 7 && i.Risk == Risk.Block && i.Helpers.Contains(8)) && late.Count == 0);
            a = Team(bad, plain, null, delegate(GuardEngine e) { e.Joined = delegate(Incident i, int p) { if (i.Pid == 7) late.Add(p); }; e.Read(7, ChromeLogins, FileRules.Classify(ChromeLogins), T0); e.Send(8, 5000, "203.0.113.5", T0.AddSeconds(5)); e.Send(8, 5000, "203.0.113.5", T0.AddSeconds(6)); });
            Check("helper: one that starts sending later is stopped as well, once", late.SequenceEqual(new int[] { 8 }));
            Check("browser: an invisible one is recognised", GuardSession.Hidden("msedge.exe --headless=new --user-data-dir=C:\\t x") && GuardSession.Hidden("chrome --window-position=-32000,0") && !GuardSession.Hidden("chrome.exe --profile-directory=Default") && !GuardSession.Hidden(null));
            a = Play(bad, false, null, delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); e.Started(7); Send(e, 9000000, 20); e.Tick(T0.AddSeconds(21)); });
            Check("a new process does not answer for a finished one with the same number", a.All(i => i.Sent == 0));
        }

        private static Incident Case(ProgramFacts p, Risk risk, params Kind[] kinds)
        {
            Incident i = new Incident(); i.When = DateTime.Now; i.Program = p; i.Risk = risk; i.Score = 90; i.Reasons.Add(new Reason("test", 90)); i.ReportPath = ""; foreach (Kind k in kinds) i.Kinds.Add(k);
            return i;
        }

        // The first week: only what can hardly be a mistake is frozen, the rest is written down.
        private static void Observing()
        {
            ProgramFacts temp = Prog("x.exe", false, true), plain = Prog("tool.exe", false, false), ps = Prog("powershell.exe", true, false); ps.Script = ps.Windows = true;
            Incident locker = Case(plain, Risk.Block, Kind.Document); locker.Broken = 3;
            Check("observing: ransomware and a decoy file freeze at once", Reaction.Freezes(locker, Reaction.Observe) && Reaction.Freezes(Case(plain, Risk.Block, Kind.Decoy), Reaction.Observe));
            Check("observing: an unknown program from Downloads or a script taking passwords freezes at once", Reaction.Freezes(Case(temp, Risk.Block, Kind.Browser), Reaction.Observe) && Reaction.Freezes(Case(ps, Risk.Block, Kind.Wallet), Reaction.Observe));
            Check("observing: other programs are only noted", !Reaction.Freezes(Case(plain, Risk.Block, Kind.Keys), Reaction.Observe) && !Reaction.Freezes(Case(temp, Risk.Block, Kind.Document), Reaction.Observe) && !Reaction.Freezes(Case(ps, Risk.Block, Kind.Keys), Reaction.Observe));
            Check("observing: the other two settings do what they say", Reaction.Freezes(Case(plain, Risk.Block, Kind.Keys), Reaction.Freeze) && !Reaction.Freezes(locker, Reaction.WarnOnly) && !Reaction.Freezes(Case(temp, Risk.Warning, Kind.Decoy), Reaction.Freeze));
            Check("observing: the question comes after 7 days, also when the clock was moved back", !Reaction.Over(100, 106) && Reaction.Over(100, 107) && Reaction.Over(100, 99) && !Reaction.Over(0, 5000));

            DateTime start = DateTime.Now.AddMinutes(-1);
            History.Add(Case(plain, Risk.Block, Kind.Keys), "would freeze"); History.Add(Case(plain, Risk.Block, Kind.Keys), "would freeze"); History.Add(Case(temp, Risk.Block, Kind.Browser), "frozen"); History.Add(Case(temp, Risk.Warning), "not blocked");
            History.Decide(Case(temp, Risk.Block), "undone"); History.Decide(Case(temp, Risk.Block), "ended"); for (int i = 0; i < 13; i++) History.Ran(10);
            Totals n = History.Count(start), later = History.Count(DateTime.Now.AddDays(1));
            Check("counter: events, decisions and hours add up", n.Would == 2 && n.Frozen == 1 && n.Warnings == 1 && n.Undone == 1 && n.Ended == 1 && n.Hours == 2);
            Check("counter: older entries do not count", later.Would + later.Frozen + later.Warnings + later.Undone + later.Ended + later.Hours == 0);
            Dictionary<string, int> w = History.WouldFreeze(start);
            Check("observing: the list shows each program once", w.Count == 1 && w[plain.Path] == 2);
            File.AppendAllText(Path.Combine(Store.Dir, "events.tsv"), "yesterday\tC:\\a.exe\tmany\t\t\t\t\r\n2026-01-01 10:00:00\ta|b\t2\t1\tx\tfrozen\t\r\nbroken line\r\n");
            List<string[]> last = History.Last(200);
            Check("history: damaged lines do not stop Straznik from starting", last.Select(History.Parse).Count(i => i != null) == 4 && History.Count(start).Frozen == 1);
        }

        private static void Ransom(string dir)
        {
            string d = Path.Combine(dir, "ransom"); Directory.CreateDirectory(d);
            byte[] rnd = Random(20000, 4), png = Random(20000, 5); png[0] = 0x89; png[1] = (byte)'P';
            string locked = Path.Combine(d, "a.docx"), image = Path.Combine(d, "b.png"), text = Path.Combine(d, "c.txt");
            File.WriteAllBytes(locked + ".locked", rnd); File.WriteAllBytes(image, png); File.WriteAllText(text, new string('a', 9000));
            Check("damage: an encrypted and renamed document is recognised", Damage.IsBroken(locked));
            Check("damage: a valid image and ordinary text are fine", !Damage.IsBroken(image) && !Damage.IsBroken(text) && !Damage.IsBroken(Path.Combine(d, "missing.pdf")));
            Func<ProgramFacts, bool, int, Risk> run = delegate(ProgramFacts p, bool broken, int n)
            {
                return Top(Play(p, false, null, delegate(GuardEngine e) { e.IsBroken = delegate { return broken; }; for (int i = 0; i < n; i++) e.Change(7, Home + @"Documents\f" + i + ".docx", T0.AddSeconds(i * 0.1)); e.Tick(T0.AddSeconds(9)); }));
            };
            Check("ransomware: an unsigned program is blocked after three destroyed files", run(Prog("x.exe", false, false), true, 3) == Risk.Block);
            Check("ransomware: a signed program is blocked when it destroys many files", run(Prog("x.exe", true, false), true, 60) == Risk.Block);
            Check("ransomware: saving a few documents is normal", run(Prog("x.exe", false, false), false, 10) == Risk.None);
            Check("ransomware: a signed photo editor saving many files is normal", run(Prog("photo.exe", true, false), false, 200) == Risk.None);
        }

        // ---- camera and microphone ----
        private sealed class FakeHands : ISensorHands
        {
            public List<SensorUse> Uses = new List<SensorUse>(); public HashSet<int> Frozen = new HashSet<int>(); public bool Muted, Cut, CutWorks = true; public int Cuts;
            public List<SensorUse> Active() { return Uses.ToList(); }
            public List<int> Pids(string app) { return app.StartsWith("gone") ? new List<int>() : new List<int> { app[0] }; }
            public bool Freeze(int pid) { return Frozen.Add(pid); }
            public void Resume(int pid) { Frozen.Remove(pid); }
            public void CoverMicrophone(bool on) { Muted = on; }
            public bool CutCamera() { Cuts++; Cut = CutWorks; return CutWorks; }
            public void ReleaseCamera() { Cut = false; }
            public SensorUse Begin(string app, bool camera, long start) { SensorUse u = new SensorUse(); u.App = app; u.Camera = camera; u.Start = start; Uses.Add(u); return u; }
        }

        private static void Gate()
        {
            FakeHands h = new FakeHands(); List<SensorAsk> asks = new List<SensorAsk>();
            SensorGate g = new SensorGate(h, delegate(SensorAsk a) { if (a.State == AskState.Asking) asks.Add(a); });
            h.Begin("gone.exe", true, 5); g.Poll(T0);
            Check("gate: the microphone is muted from the start, old records are ignored", h.Muted && asks.Count == 0);
            SensorUse call = h.Begin("A.exe", false, 10); g.Poll(T0);
            Check("gate: a program using the microphone is frozen and you are asked", asks.Count == 1 && h.Frozen.Contains('A') && h.Muted);
            g.Answer(asks[0], true); g.Poll(T0.AddSeconds(3));
            Check("gate: after your consent it continues and hears you", !h.Muted && h.Frozen.Count == 0);
            h.Uses.Remove(call); g.Poll(T0.AddSeconds(4)); call = h.Begin("A.exe", false, 20); g.Poll(T0.AddSeconds(6));
            Check("gate: restarting the stream within one call does not ask again", asks.Count == 1 && !h.Muted);
            SensorUse spy = h.Begin("B.exe", false, 21); g.Poll(T0.AddSeconds(7)); g.Answer(asks[1], false); g.Poll(T0.AddSeconds(8)); g.Poll(T0.AddSeconds(9));
            Check("gate: a refused program cannot listen in on someone else's call", !h.Muted && h.Frozen.Contains('B'));
            h.Uses.Remove(call); g.Poll(T0.AddSeconds(20)); g.Poll(T0.AddSeconds(31)); g.Poll(T0.AddSeconds(32));
            Check("gate: after the call the microphone is muted again", h.Muted && h.Frozen.Count == 0);
            h.Uses.Remove(spy); h.Begin("A.exe", false, 40); g.Poll(T0.AddSeconds(40));
            Check("gate: the next call asks again", asks.Count == 3);
            g.Poll(T0.AddSeconds(101));
            Check("gate: no answer means no", asks[2].State == AskState.Denied && h.Muted && h.Frozen.Count == 0);

            SensorUse cam = h.Begin("C.exe", true, 50); g.Poll(T0.AddSeconds(200)); g.Answer(asks[3], false); g.Poll(T0.AddSeconds(201));
            Check("gate: a refused camera is taken away before the program continues", h.Cut && h.Cuts == 1 && !h.Frozen.Contains('C'));
            g.Poll(T0.AddSeconds(203));
            Check("gate: the camera comes back for others", !h.Cut);
            h.Uses.Remove(cam); g.Poll(T0.AddSeconds(204)); h.CutWorks = false; h.Begin("C.exe", true, 60); g.Poll(T0.AddSeconds(210));
            Check("gate: a second try right after a refusal is refused quietly", asks.Count == 4);
            Check("gate: if the camera cannot be taken away, the program stays frozen", h.Frozen.Contains('C'));
            g.Stop();
            Check("gate: turning it off leaves nothing frozen or muted", !h.Muted && !h.Cut && h.Frozen.Count == 0);
        }

        // A click meant for something else must not answer a question.
        private static void Accident()
        {
            List<string> said = new List<string>();
            using (MainForm f = new MainForm("--shot"))
            {
                f.Answered = delegate(SensorAsk x, bool allow) { said.Add(x.Name + " " + allow); x.State = allow ? AskState.Allowed : AskState.Denied; };
                Func<string, Form> ask = delegate(string app) { SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = app; a.Pids = new List<int>(); a.Asked = DateTime.Now; return f.Question(a); };
                Action<Form> press = delegate(Form q) { Sheet.Press(q, L.T("Allow this time")); };
                // Everything here has to happen within the 700 ms when nothing counts. A busy test machine sometimes stops for longer: then the try says nothing, so it is repeated.
                Form one, two;
                for (int tries = 1; ; tries++)
                {
                    said.Clear(); one = ask(@"C:\one.exe"); two = ask(@"C:\two.exe"); Stopwatch w = Stopwatch.StartNew();
                    press(two); two.Close(); bool early = said.Count == 0 && two.Visible; long a = w.ElapsedMilliseconds;
                    Thread.Sleep(750); w.Restart(); press(two); two.Close(); press(one); one.Close(); bool twice = said.Count == 1 && said[0] == "two.exe True" && one.Visible && !two.Visible; long b = w.ElapsedMilliseconds;
                    Thread.Sleep(750); one.Close(); bool later = said.Count == 2 && said[1] == "one.exe False";
                    if ((a > 600 || b > 600) && tries < 4) continue;
                    Check("question: a click right after it appears does not count", early); Check("question: a double click does not answer the next one", twice); Check("question: closing it later means no", later);
                    if (tries > 1 || !early || !twice) t.Info("the clicks took " + a + " and " + b + " ms, try " + tries);
                    break;
                }

                ProgramFacts note = History.Parse(new string[] { "2026-12-31 10:00:00", "chrome.exe", "2", "100", "x", "allowed by you", "" }).Program;
                Check("lure question: its event cannot be used against the browser", note.File == "chrome.exe" && note.Path == "");
                List<string> lure = new List<string>(); f.LureAnswered = delegate(Caught x, bool allow) { lure.Add(x.Text + " " + allow); };
                Func<string, Form> stop = delegate(string text) { Caught x = new Caught(); x.Text = text; x.What = new Lure.Verdict(); x.Taken = true; return f.LureQuestion(x); };
                Action<Form> give = delegate(Form q) { Sheet.Press(q, L.T("Give it back, I trust it")); };
                one = stop("one");
                Check("lure question: a page that copies again and again gets one window", stop("two") == one);
                give(one);
                Check("lure question: a click right after it appears does not count", lure.Count == 0 && one.Visible);
                Thread.Sleep(750); give(one); two = stop("two"); Thread.Sleep(750); two.Close();
                Check("lure question: only the button gives the command back, closing means no", lure.Count == 2 && lure[0] == "one True" && lure[1] == "two False" && !one.Visible && !two.Visible);
            }
        }

        // Two sources: what Windows says now, and its record in the registry.
        private static void TwoSources()
        {
            Func<string, bool, long, SensorUse> use = delegate(string app, bool cam, long from) { SensorUse u = new SensorUse(); u.App = app; u.Camera = cam; u.Start = from; return u; };
            DateTime since = T0.ToUniversalTime(), now = since.AddMinutes(5); long start = since.AddMinutes(4).ToFileTimeUtc(); Dictionary<string, DateTime> alone = new Dictionary<string, DateTime>();
            List<SensorUse> none = new List<SensorUse>(), live = new List<SensorUse> { use(@"C:\Store\cam.exe", true, start) }, rec = new List<SensorUse> { use("Camera_abc", true, start), use(@"C:\x\old.exe", true, 5) };
            Func<string, string> path = delegate(string a) { return a == "Camera_abc" ? @"C:\Store\cam.exe" : a; };
            Check("two sources: one use gives one question", LiveUses.Merge(live, rec, alone, true, true, since, now, path).Count == 1);
            Check("two sources: the record alone counts after two seconds", LiveUses.Merge(none, rec, alone, true, true, since, now, path).Count == 0 && LiveUses.Merge(none, rec, alone, true, true, since, now.AddSeconds(1), path).Count == 0
                && LiveUses.Merge(none, rec, alone, true, true, since, now.AddSeconds(2.1), path).Single().App == "Camera_abc");
            LiveUses.Merge(none, none, alone, true, true, since, now.AddSeconds(3), path);
            Check("two sources: a record that ends in time is only late", alone.Count == 0);
            Check("two sources: where Windows does not answer, the record counts at once", LiveUses.Merge(none, rec, alone, false, true, since, now, path).Count == 2);
            LiveUses real = new LiveUses(); real.Open(); real.Dispose(); t.Info("Windows reports the use of cameras: " + real.Camera + ", of microphones: " + real.Microphone);
        }

        // The real registry watcher and real freezing, on a test key and our own process. Microphones are not touched.
        private sealed class HalfHands : ISensorHands
        {
            public RealHands Real; public bool Muted;
            public List<SensorUse> Active() { return Real.Active(); }
            public List<int> Pids(string app) { return Real.Pids(app).Where(p => p != Process.GetCurrentProcess().Id).ToList(); }
            public bool Freeze(int pid) { return Real.Freeze(pid); }
            public void Resume(int pid) { Real.Resume(pid); }
            public void CoverMicrophone(bool on) { Muted = on; }
            public bool CutCamera() { return true; }
            public void ReleaseCamera() { }
        }

        private static void GateForReal(string dir)
        {
            string key = @"Software\StraznikTest\" + Guid.NewGuid().ToString("N"), exe = Path.Combine(dir, "talker.exe"), beat = Path.Combine(dir, "talk.txt");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            using (Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key + @"\microphone\NonPackaged")) { }
            List<Microsoft.Win32.RegistryKey> hives = new List<Microsoft.Win32.RegistryKey> { Microsoft.Win32.Registry.CurrentUser };
            HalfHands h = new HalfHands(); h.Real = new RealHands(hives, key, null, null);
            SensorAsk got = null; ManualResetEvent asked = new ManualResetEvent(false);
            SensorWatch w = new SensorWatch(hives, key, null, h, delegate(SensorAsk a) { if (a.State == AskState.Asking) { got = a; asked.Set(); } });
            try
            {
                w.Start(); Thread.Sleep(300);
                using (Process p = Decoy.Start(exe, key + @"\microphone", beat, "use"))
                {
                    bool ok = asked.WaitOne(8000); Thread.Sleep(300);
                    int a = Decoy.Beat(beat); Thread.Sleep(500);
                    Check("gate, real process: frozen as soon as Windows records the use", ok && got.Frozen && a == Decoy.Beat(beat) && h.Muted);
                    t.Info("frozen after " + (ok ? got.ReactionMs : -1) + " ms");
                    if (ok) w.Answer(got, true);
                    Thread.Sleep(700);
                    Check("gate, real process: continues after consent", Decoy.Beat(beat) > a && !h.Muted);
                    Blocker.Kill(p.Id, exe); p.WaitForExit(3000);
                }
            }
            finally { w.Dispose(); Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\StraznikTest", false); }
        }

        private static void Clip()
        {
            ClipGuard c = new ClipGuard(); string mine = "0x" + new string('a', 40), theirs = "0x" + new string('b', 40), iban = "PL61109010140000071219812874";
            c.Swapped(mine, 1, T0);
            Check("clipboard: a swapped wallet address is noticed", c.Swapped(theirs, 2, T0.AddSeconds(0.4)));
            c.Swapped(mine, 1, T0);
            Check("clipboard: copying two addresses yourself is normal", !c.Swapped(theirs, 1, T0.AddSeconds(1)) && !c.Swapped(mine, 3, T0.AddSeconds(60)));
            c.Swapped(iban, 1, T0);
            Check("clipboard: account numbers too, other text is ignored", c.Swapped("PL 27 1140 2004 0000 3002 0135 5387", 2, T0.AddSeconds(1)) && !c.Swapped("hello", 1, T0.AddSeconds(1)) && !c.Swapped(iban, 2, T0.AddSeconds(2)));
        }

        private static void Startup(string dir)
        {
            List<string> now = Autostart.Snapshot();
            Check("autostart: entries found (" + now.Count + ")", now.Count > 10);
            Check("autostart: the first run only remembers", Autostart.Added(now, false).Count == 0 && Autostart.Added(now, false).Count == 0);
            now.Add("startup entry\tevil\tC:\\x.exe");
            Check("autostart: a new entry is reported once", Autostart.Added(now, false).Count == 1 && Autostart.Added(now, false).Count == 0);
            Check("autostart: the administrator's longer list is not all new", Autostart.Added(now.Concat(new string[] { "scheduled task\ta\tb" }).ToList(), true).Count == 0);
        }

        // Permissions, read from a test key that looks like the one Windows keeps.
        private static void Rights(string dir)
        {
            string key = @"Software\StraznikTest\" + Guid.NewGuid().ToString("N"), exe = Path.Combine(dir, "recorder.exe"); File.WriteAllText(exe, "x");
            DateTime now = DateTime.Now; List<Access> r = new List<Access>();
            Action<string, string, object, object> set = delegate(string sub, string value, object start, object stop)
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key + "\\" + sub))
                {
                    if (value != null) k.SetValue("Value", value);
                    if (start != null) { k.SetValue("LastUsedTimeStart", start, Microsoft.Win32.RegistryValueKind.QWord); k.SetValue("LastUsedTimeStop", stop, Microsoft.Win32.RegistryValueKind.QWord); }
                }
            };
            try
            {
                set("webcam", "Allow", null, null); set(@"webcam\Old.App_abc", "Allow", now.AddDays(-200).ToFileTimeUtc(), now.AddDays(-200).ToFileTimeUtc()); set(@"webcam\New.App_abc", "Allow", now.AddDays(-2).ToFileTimeUtc(), 0L);
                set(@"webcam\No.App_abc", "Deny", null, null); set(@"webcam\Silent.App_abc", null, null, null); set(@"webcam\Part.Of.Windows_cw5n1h2txyewy", "Allow", null, null);
                set(@"webcam\NonPackaged", "Allow", null, null); set(@"webcam\NonPackaged\" + exe.Replace('\\', '#'), null, now.AddHours(-1).ToFileTimeUtc(), now.ToFileTimeUtc()); set(@"webcam\NonPackaged\C:#gone#x.exe", null, 5L, 6L);
                set("contacts", "Deny", null, null); set(@"contacts\New.App_abc", "Allow", null, null); set(@"pictures", "Allow", null, null);
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)) AccessList.FromConsent(r, k);
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); }
            Func<string, string, Access> get = delegate(string app, string what) { return r.FirstOrDefault(a => a.App == app && a.What == what); };
            Check("permissions: Store apps with their own decision and ordinary programs are listed", r.Count == 6 && get("New.App", "camera").Allowed && !get("No.App", "camera").Allowed && get("recorder.exe", "camera").State.Contains("ordinary"));
            Check("permissions: a switch turned off for everyone wins", !get("New.App", "contacts").Allowed && get("New.App", "contacts").State == "turned off for all apps");
            Check("permissions: the last use is read, also while the device is in use", (now - get("New.App", "camera").Last).TotalDays < 2.1 && (now - get("recorder.exe", "camera").Last).TotalMinutes < 1);
            Check("permissions: unused for 200 days is worth checking, used 2 days ago is not", AccessList.Doubt(get("Old.App", "camera"), now) != null && AccessList.Doubt(get("New.App", "camera"), now) == null);
            Check("permissions: parts of Windows and denied permissions raise no doubts", AccessList.Doubt(get("Part.Of.Windows", "camera"), now) == null && AccessList.Doubt(get("No.App", "camera"), now) == null);
            Access x = get("recorder.exe", "camera"); x.Program = Prog("recorder.exe", true, false); bool fine = AccessList.Doubt(x, now) == null;
            x.Program = Prog("recorder.exe", false, false); bool unknown = AccessList.Doubt(x, now) != null; x.Program = Prog("recorder.exe", true, true);
            Check("permissions: an unsigned program or one from Downloads is worth checking, a signed one is not", fine && unknown && AccessList.Doubt(x, now) != null);

            List<Access> late = new List<Access>();
            try
            {
                set("webcam", "Allow", null, null); set(@"webcam\Old.App_abc", "Allow", now.AddDays(-200).ToFileTimeUtc(), now.AddDays(-200).ToFileTimeUtc()); set(@"webcam\New.App_abc", "Allow", null, null);
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(key)) AccessList.FromConsent(late, k);
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); }
            Check("permissions: when Windows stopped keeping the record, nothing is called unused", late.Count == 2 && late.All(a => AccessList.Doubt(a, now) == null && a.Last == DateTime.MinValue));

            string store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps");
            Check("permissions: a program inside a Store package counts as signed, a similar folder does not", Facts.OfFile(Path.Combine(store, @"Some.App_1.0_x64__abc\app.exe")).Signed && !Facts.OfFile(store + @"Fake\app.exe").Signed && !Facts.OfFile(Path.Combine(dir, @"WindowsApps\app.exe")).Signed);
            string spaced = Path.Combine(dir, "my app"); Directory.CreateDirectory(spaced); spaced = Path.Combine(spaced, "a b.exe"); File.WriteAllText(spaced, "x");
            Environment.SetEnvironmentVariable("STRAZNIK_TEST", dir);
            Check("permissions: the program is found in a startup command", AccessList.ProgramOf("\"" + spaced + "\" --hidden") == spaced && AccessList.ProgramOf(spaced + " /x") == spaced && AccessList.ProgramOf(@"\??\" + spaced) == spaced
                && AccessList.ProgramOf(@"%STRAZNIK_TEST%\my app\a b.exe") == spaced && AccessList.ProgramOf("a b.exe") == null && AccessList.ProgramOf(@"C:\no\such.exe /x") == null && AccessList.ProgramOf(null) == null && AccessList.ProgramOf("\"") == null);
            Environment.SetEnvironmentVariable("STRAZNIK_TEST", null);
            r.Clear(); AccessList.FromAutostart(r, new string[] { "startup entry\tMy app\t\"" + spaced + "\" -x", "startup entry\tAgain\t" + spaced, "service\tPart of Windows\t" + Path.Combine(Environment.SystemDirectory, "svchost.exe") + " -k", "broken" });
            Check("permissions: each autostart program is listed once, parts of Windows are not", r.Count == 1 && r[0].Name == "My app" && r[0].Path == spaced);
        }

        // What the app card remembers.
        private static void Acts()
        {
            Activity a = new Activity(); Sensitive pass = FileRules.Classify(ChromeLogins);
            a.Read(@"C:\Apps\One\one.exe", pass, T0); a.Read(@"C:\Apps\One\sub\helper.exe", pass, T0.AddDays(1)); a.Sent(@"C:\Apps\One\one.exe", "example.com", 1000, T0); a.Sent(@"C:\Apps\One\one.exe", "example.org", 3000, T0);
            a.Sent(@"C:\Apps\One Two\x.exe", "example.net", 5, T0); a.Sent(@"C:\Chrome\chrome.exe", "private.example", 700, T0);
            List<Activity.Row> one = a.In(@"C:\Apps\One");
            Check("activity: programs of one app are added up, a similar folder is not", one.Count == 4 && one[0].Count == 2 && one[0].First == T0 && one[0].Last == T0.AddDays(1) && one.Single(r => r.What == "s:").Count == 4000);
            Check("activity: for browsers only the amount is kept, never the addresses", a.In(@"C:\Chrome").Count == 1 && a.In(@"C:\Chrome")[0].What == "s:");
            for (int i = 0; i < 1000; i++) a.Sent(@"C:\Many\m.exe", "host" + i, 10, T0);
            Check("activity: the number of addresses is limited, the total stays right", a.In(@"C:\Many").Count <= 151 && a.In(@"C:\Many").Single(r => r.What == "s:").Count == 10000 && a.In(@"C:\Many").Where(r => r.What.Length > 2).Sum(r => r.Count) == 10000);
            Activity n = new Activity(); n.Read(@"C:\Apps\One\one.exe", pass, DateTime.Now); n.Save(); File.AppendAllText(Path.Combine(Store.Dir, "activity.tsv"), "damaged\tline\r\nC:\\o.exe\ts:\t5\t2001-01-01 00:00:00\t2001-01-01 00:00:00\r\n");
            Activity back = new Activity(); back.Load();
            Check("activity: saved and read back, damaged and old lines are skipped", back.In(@"C:\Apps\One").Count == 1 && back.In("C:").Count == 1);
            Check("activity: the file holds no file names", !File.ReadAllText(Path.Combine(Store.Dir, "activity.tsv")).Contains("Login Data"));
            back.Forget(); Check("activity: it can be deleted", back.In("C:").Count == 0 && !File.Exists(Path.Combine(Store.Dir, "activity.tsv")));
        }

        // Updates and AI apps on the app card.
        private static void Cards()
        {
            Check("scripts: words of a command line", string.Join("#", Scripts.Words("\"C:\\Program Files\\n.exe\"  a \"b c\" \\\"d\\\" \"e\\\\\" C:\\f\\ \"\"").ToArray()) == "C:\\Program Files\\n.exe#a#b c#\"d\"#e\\#C:\\f\\#");
            Check("scripts: the script is found behind the options", Scripts.Of("python -u -X utf8 C:/x/a.py --in b.csv") == @"C:\x\a.py" && Scripts.Of("powershell -NoProfile -ExecutionPolicy Bypass -File \"C:\\my files\\a.ps1\" -n 3") == @"C:\my files\a.ps1"
                && Scripts.Of("node server") == "server" && Scripts.Of("python -m aider --model x") == "-m aider" && Scripts.Of("cmd /d /c run.bat") == "run.bat");
            Check("scripts: code in the command line and an empty one", Scripts.Of("python -c \"import os\" a.py") == "" && Scripts.Of("powershell -EncodedCommand AAAA") == "" && Scripts.Of("python") == null && Scripts.Of(null) == null && Scripts.Of("") == null);
            Func<string, string, string> agent = delegate(string exe, string cmd) { Ai.Agent g = Ai.In(exe, cmd, delegate(string f) { return f.Equals(@"C:\Py\Lib\site-packages\aider", StringComparison.OrdinalIgnoreCase); }); return g == null ? null : g.Name + "|" + g.Root; };
            Check("ai: agents inside Node.js are recognised by the folder of their package", agent(@"C:\n\node.exe", "node C:/u/npm/node_modules/@google/gemini-cli/bundle/gemini.js -p hi") == @"Gemini CLI|C:\u\npm\node_modules\@google\gemini-cli"
                && agent(@"C:\n\node.exe", "\"C:\\n\\node.exe\" --no-warnings \"C:\\a b\\node_modules\\.pnpm\\x\\node_modules\\@openai\\codex\\bin\\codex.js\"") == @"Codex CLI|C:\a b\node_modules\.pnpm\x\node_modules\@openai\codex");
            Check("ai: agents inside Python are recognised when their package is installed", agent(@"C:\Py\python.exe", "\"C:\\Py\\python.exe\" \"C:\\Py\\Scripts\\aider.exe\" --file main.py") == @"Aider|C:\Py\Lib\site-packages\aider"
                && agent(@"C:\Py\python.exe", "python -m aider") == @"Aider|C:\Py\Lib\site-packages\aider" && agent(@"D:\Other\python.exe", "python -m aider") == null);
            string deep = @"C:\" + string.Join("\\", Enumerable.Repeat("abcdefgh", 31).ToArray()); bool calm = true;
            foreach (string odd in new string[] { "python " + deep + "\\aider", "python C:\\a:b\\aider", "python C:\\con\\..\\aider", "\"" + deep + deep.Substring(2) + "\\p.exe\" -m aider", "\\\\?\\C:\\p -m aider", "\"\" -m aider", "python \"\0\\aider\"", "node " + deep + deep.Substring(2) + "\\node_modules\\cline\\x.js" })
                try { agent(@"C:\Py\python.exe", odd); agent(deep + deep.Substring(2) + @"\node.exe", odd); } catch (Exception ex) { calm = false; t.Info(ex.GetType().Name + " for " + odd.Substring(0, Math.Min(40, odd.Length))); }
            Check("ai: a strange command line does no harm", calm);
            Check("ai: other scripts and programs are not agents", agent(@"C:\n\node.exe", "node C:\\w\\node_modules\\cline-like\\x.js") == null && agent(@"C:\n\node.exe", "node node_modules\\cline\\x.js") == null && agent(@"C:\n\node.exe", null) == null
                && agent(@"C:\n\notepad.exe", "notepad C:\\u\\node_modules\\cline\\x.js") == null && agent(@"C:\n\node.exe", "node \"C:\\a|b\\node_modules\\cline\\x.js\"") == null);
            Check("ai: known apps are recognised by the program name, others are not", Ai.Is(@"C:\x\Claude.exe") && Ai.Is(@"C:\x\ollama app.exe") && !Ai.Is(@"C:\x\claude.exe.txt") && !Ai.Is(@"C:\claude\notepad.exe") && !Ai.Is(null));
            Activity a = new Activity(); Sensitive key = FileRules.Classify(Home + @".ssh\id_rsa");
            string old = @"C:\P\Talk\app-1.0.8\talk.exe", now = @"C:\P\Talk\app-1.0.9\talk.exe";
            a.Version(old, "1.0.8", T0); a.Sent(old, "example.com", 100, T0); Check("update: one version only, so nothing to compare", Activity.Update(a.In(@"C:\P\Talk\app-1.0.8")) == null);
            a.Version(now, "1.0.9", T0.AddDays(5)); a.Sent(now, "example.com", 100, T0.AddDays(6)); a.Sent(now, "new.example", 100, T0.AddDays(6)); a.Version(now, "1.0.9", T0.AddDays(7));
            List<Activity.Row> l = a.In(@"C:\P\Talk\app-1.0.9"); Activity.Row u = Activity.Update(l);
            Check("update: the same app is recognised in a new folder", l.Count == 5 && l.Single(r => r.What == "s:example.com").Count == 200);
            Check("update: what is new since then can be told apart", u != null && u.What == "u:1.0.9" && u.First == T0.AddDays(5) && l.Where(r => r.What.StartsWith("s:e") || r.What.StartsWith("s:n")).Single(r => r.First >= u.First).What == "s:new.example");
            Check("update: Store apps too", Sys.WithoutVersions(@"C:\Program Files\WindowsApps\Claude_1.2.3.0_x64__abc\app\claude.exe") == @"C:\Program Files\WindowsApps\Claude\app\claude.exe");
            a.Found(@"C:\P\Talk\app-1.0.9", "new module\tx.dll", T0.AddDays(5)); Check("update: changes found by the scanner are on the card", a.In(@"C:\P\Talk\app-1.1.0").Any(r => r.What == "c:new module x.dll"));
            a.Via(@"C:\AI\claude.exe", "powershell.exe", key, 0, T0); a.Via(@"C:\AI\claude.exe", "powershell.exe", null, 700, T0); a.Via(@"C:\AI\claude.exe", "powershell.exe", null, 300, T0);
            l = a.In(@"C:\AI"); Check("ai: what the programs it started did is kept apart from its own actions", l.Count == 2 && l.All(r => r.What.StartsWith("v:powershell.exe|")) && l.Single(r => r.What.EndsWith("|s:")).Count == 1000);
        }

        // The antivirus built into Windows.
        private static void Shields()
        {
            Check("defender: its answers are understood", Defender.Parse(0, "Scan starting...\r\nScanning C:\\a found no threats.\r\n").Answer == Defender.Answer.Clean && Defender.Parse(2, "Scan starting...\r\nCmdTool: Failed with hr = 0x80508023.").Answer == Defender.Answer.Unknown);
            Defender.Verdict v = Defender.Parse(2, "<=====LIST OF DETECTED THREATS=====>\r\nThreat information =========\r\nThreat                  : Trojan:Win32/Test.A!x  \r\nResources               : 1 total\r\n");
            Check("defender: the name of the malware is read", v.Answer == Defender.Answer.Found && v.Threat == "Trojan:Win32/Test.A!x");
            Check("defender: paths that could change the command are refused", Defender.Scan("C:\\a\" -x \"b", false, 1000).Answer == Defender.Answer.Unknown && Defender.Scan("relative.exe", false, 1000).Answer == Defender.Answer.Unknown && Defender.Scan(null, false, 1000).Answer == Defender.Answer.Unknown);
            Dictionary<string, object> d = new Dictionary<string, object> { { "AntivirusEnabled", true }, { "RealTimeProtectionEnabled", false }, { "AntivirusSignatureAge", 0u }, { "FullScanAge", 4294967295u }, { "QuickScanAge", 5u }, { "EnableControlledFolderAccess", (byte)0 }, { "PUAProtection", (byte)2 }, { "EnableNetworkProtection", (byte)0 }, { "MAPSReporting", (byte)2 } };
            List<Defender.Item> l = Defender.Items(d, true); Func<string, Defender.Item> get = delegate(string n) { return l.Single(x => x.Name == n); };
            Check("defender: on, off and never are told apart", get("Microsoft Defender Antivirus").Good == true && get("Real-time protection").Good == false && get("Full scan").State == "never" && get("Quick scan").Good == true && get("Quick scan").State.Contains("5"));
            Check("defender: only what makes Windows stricter can be changed, network protection not on Windows Home", get("Controlled folder access").CanTurnOn && get("Blocking of potentially unwanted apps").CanTurnOn && !get("Network protection").CanTurnOn && Defender.Items(d, false).Single(x => x.Name == "Network protection").CanTurnOn && l.Count(x => x.Setting != null) == 3);
            bool refused = false; try { Defender.Set("DisableRealtimeMonitoring", 1); } catch (ArgumentException) { refused = true; }
            Check("defender: Straznik cannot be used to turn the antivirus off", refused);
            Check("defender: another antivirus in charge is not a mistake", Defender.Items(new Dictionary<string, object>(), true).Count == 1);
        }

        // Taking autostart away and giving it back, in test keys and a test folder.
        private static void Taking(string dir)
        {
            string key = @"Software\StraznikTest\" + Guid.NewGuid().ToString("N"), folder = Path.Combine(dir, "startup"), exe = Path.Combine(dir, "tool.exe"), other = Path.Combine(dir, "other.exe"), link = Path.Combine(folder, "thing.cmd");
            Directory.CreateDirectory(folder); File.WriteAllText(exe, "x"); File.WriteAllText(other, "x"); File.WriteAllText(link, "rem");
            Microsoft.Win32.RegistryKey cu = Microsoft.Win32.Registry.CurrentUser; TakeAway.Place record = TakeAway.Record; TakeAway.Place[] runs = TakeAway.Runs; string start = TakeAway.StartupFolder;
            TakeAway.Record = new TakeAway.Place(cu, key + "\\Taken"); TakeAway.Runs = new TakeAway.Place[] { new TakeAway.Place(cu, key + "\\Run"), new TakeAway.Place(cu, key + "\\Missing") }; TakeAway.StartupFolder = folder;
            Environment.SetEnvironmentVariable("STRAZNIK_TEST", dir);
            try
            {
                using (Microsoft.Win32.RegistryKey k = cu.CreateSubKey(key + "\\Run"))
                {
                    k.SetValue("Tool", @"""%STRAZNIK_TEST%\tool.exe"" /tray", Microsoft.Win32.RegistryValueKind.ExpandString); k.SetValue("Other", other);
                    List<Access> l = new List<Access>(); AccessList.FromAutostart(l, new string[] { "startup entry\tTool\t" + exe, "startup folder\tthing.cmd\t" + link, "service\tSrv\t" + other });
                    Access tool = l[0], thing = l[1], service = l[2];
                    Check("taking: autostart can be taken away, services and Store apps cannot", TakeAway.Can(tool) && TakeAway.Can(thing) && !TakeAway.Can(service) && !TakeAway.Can(null));
                    Check("taking: only the entry of this program disappears", TakeAway.Take(tool) == 1 && k.GetValue("Tool") == null && k.GetValue("Other") != null && TakeAway.All().Count == 1);
                    Check("taking: it is given back exactly as it was", TakeAway.GiveBack(TakeAway.All()[0]) && k.GetValueKind("Tool") == Microsoft.Win32.RegistryValueKind.ExpandString
                        && (string)k.GetValue("Tool", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) == @"""%STRAZNIK_TEST%\tool.exe"" /tray" && TakeAway.All().Count == 0);
                    TakeAway.Take(tool); k.SetValue("Tool", "newer"); TakeAway.GiveBack(TakeAway.All()[0]);
                    Check("taking: a newer entry with the same name is not overwritten", (string)k.GetValue("Tool") == "newer");
                    Check("taking: a file from the startup folder comes back too", TakeAway.Take(thing) == 1 && !File.Exists(link) && TakeAway.GiveBack(TakeAway.All()[0]) && File.ReadAllText(link) == "rem");
                    k.SetValue("Tool", exe); k.SetValue("Other", other); string[] added = { "startup entry\tTool\t" + exe, "startup entry\tOther\t" + other };
                    Check("taking: the automatic mode leaves trusted programs alone", TakeAway.TakeNew(added, delegate { return true; }).Count == 0);
                    List<Access> auto = TakeAway.TakeNew(added, delegate { return false; });
                    Check("taking: the automatic mode takes a new unknown program, but not one you gave back before", auto.Count == 1 && auto[0].Path == other && k.GetValue("Other") == null && k.GetValue("Tool") != null);
                }
            }
            finally { TakeAway.Record = record; TakeAway.Runs = runs; TakeAway.StartupFolder = start; Environment.SetEnvironmentVariable("STRAZNIK_TEST", null); cu.DeleteSubKeyTree(key, false); }
        }

        // Attacks on Straznik itself.
        private static void OwnSafety(string dir)
        {
            HashSet<string> off = new HashSet<string> { "mic-user-turned-off" }; string[] all = { "cam", "mic", "mic-user-turned-off" };
            Func<string, bool> a = Devices.IsOff, b = Devices.TurnOff, c = Devices.TurnOn, here = Devices.IsHere; HashSet<string> gone = new HashSet<string>();
            try
            {
                Devices.IsHere = delegate(string x) { return !gone.Contains(x); }; Devices.IsOff = off.Contains; Devices.TurnOff = off.Add; Devices.TurnOn = off.Remove;
                Check("devices: all of them can be turned off", Devices.Disable(all) == 3 && off.Count == 3);
                Check("devices: turning off twice changes nothing", Devices.Disable(all) == 3 && off.Count == 3);
                Devices.Recover();                                            // also what happens after a crash: only the note file is used
                Check("devices: only what Straznik turned off comes back", off.SetEquals(new string[] { "mic-user-turned-off" }) && !File.Exists(Path.Combine(Store.Dir, "disabled-devices.txt")));
                Devices.Disable(all); gone.Add("mic"); Devices.IsOff = delegate(string x) { return off.Contains(x) && !gone.Contains(x); }; Devices.TurnOn = delegate(string x) { return !gone.Contains(x) && off.Remove(x); }; Devices.Recover();
                bool waits = off.Contains("mic") && !off.Contains("cam") && File.ReadAllLines(Path.Combine(Store.Dir, "disabled-devices.txt")).SequenceEqual(new string[] { "mic" });
                gone.Clear(); Devices.Recover(); Check("devices: a microphone unplugged at the wrong moment is given back later", waits && !off.Contains("mic") && !File.Exists(Path.Combine(Store.Dir, "disabled-devices.txt")));
                Devices.TurnOff = delegate { return false; };
                Check("devices: a device that refuses is not on the list", Devices.Disable(new string[] { "cam" }) == 0 && !File.Exists(Path.Combine(Store.Dir, "disabled-devices.txt")));
            }
            finally { Devices.IsOff = a; Devices.TurnOff = b; Devices.TurnOn = c; Devices.IsHere = here; }

            Stopwatch w = Stopwatch.StartNew();
            int r = Patience.Try(delegate { Thread.Sleep(1500); return 1; }, 7, 100);
            Check("own safety: a file that never opens does not stop protection", r == 7 && w.ElapsedMilliseconds < 1000 && Patience.Stuck == 1);
            Check("own safety: an error in a check gives the standard answer", Patience.Try(delegate { if (r > 0) throw new IOException(); return 1; }, 5, 1000) == 5);

            string exe = Path.Combine(dir, "swap.exe"); File.WriteAllText(exe, "x");
            ProgramFacts f = Facts.OfFile(exe); bool same = Facts.OfFile(exe) == f; f.CheckedAt = DateTime.UtcNow.AddMinutes(-6);
            Check("own safety: what is known about a replaceable program expires", same && Facts.OfFile(exe) != f);

            string line = Setup.CleanStart(@"C:\Program Files\Straznik\Straznik.exe", "--tray");
            Check("own safety: the logon task clears variables that load foreign code", line.StartsWith("/d /c set \"COR_ENABLE_PROFILING=\" & ") && line.Contains("set \"COR_PROFILER=\"") && line.EndsWith("start \"\" \"C:\\Program Files\\Straznik\\Straznik.exe\" --tray"));

            const string vars = @"Software\StraznikTest\Environment"; string clean = Path.Combine(dir, "clean.exe");
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(vars))
                {
                    k.SetValue("TEMP", "x"); bool quiet = Setup.Danger(clean, null, k) == null;
                    k.SetValue("cor_profiler", "{1}"); bool seen = Setup.Danger(clean, null, k) != null; k.DeleteValue("cor_profiler");
                    File.WriteAllText(clean + ".config", "x"); bool file = Setup.Danger(clean, null, k) != null;
                    Check("own safety: no request for administrator rights when a foreign file could come along", quiet && seen && file);
                }
            }
            finally { Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(@"Software\StraznikTest", false); }

            string copy = Path.Combine(dir, "downloads.exe"), planted = Path.Combine(dir, "straznik-planted.dll");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, copy); File.Copy(Path.Combine(Environment.SystemDirectory, "msimg32.dll"), planted);
            using (Process p = Decoy.Start(copy, planted, Path.Combine(dir, "planted.txt"), "dll"))
                Check("own safety: a DLL left next to Straznik is not loaded", p.WaitForExit(15000) && p.ExitCode == 7);

            string from = Path.Combine(dir, "old-data"), to = Path.Combine(dir, "new-data"); Directory.CreateDirectory(from);
            foreach (string n in new string[] { "events.tsv", "language.txt", "strange.dll" }) File.WriteAllText(Path.Combine(from, n), "x");
            Directory.CreateDirectory(to); Setup.CopyData(from, to);
            Check("own safety: the installation takes over only the files Straznik makes", Directory.GetFiles(to).Length == 2 && !File.Exists(Path.Combine(to, "strange.dll")));
            Setup.OnlyFor(to, System.Security.Principal.WindowsIdentity.GetCurrent().User);
            System.Security.AccessControl.AuthorizationRuleCollection rules = File.GetAccessControl(Path.Combine(to, "events.tsv")).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier));
            string[] who = rules.Cast<System.Security.AccessControl.FileSystemAccessRule>().Select(x => x.IdentityReference.Value).OrderBy(x => x).ToArray();
            Check("own safety: other users of the computer cannot read your history", who.SequenceEqual(new string[] { "S-1-5-18", "S-1-5-32-544", Setup.Me }.OrderBy(x => x)));
            System.Security.AccessControl.DirectorySecurity open = new System.Security.AccessControl.DirectorySecurity(); open.SetAccessRuleProtection(false, false); Directory.SetAccessControl(to, open);    // so that the test can clean up

            if (Single.Exists()) t.Info("another copy is running, so the false copy was not tested");
            else using (Mutex fake = new Mutex(false, Single.Name)) Check("own safety: a program that pretends to be a running copy cannot keep Straznik from starting", !Single.Exists() && Single.Take(0));
            Single.Release();
            Check("own safety: services and ordinary programs are told apart", !Sys.IsService(Process.GetCurrentProcess().Id) && Process.GetProcessesByName("services").All(p => Sys.IsService(p.Id)));
        }

        private static void Language()
        {
            Dictionary<string, string> pl;
            try { L.Load("pl"); pl = new Dictionary<string, string>(L.All); } finally { L.Load("en"); }
            System.Text.RegularExpressions.Regex hole = new System.Text.RegularExpressions.Regex(@"\{\d\}");
            List<string> bad = pl.Where(x => !hole.Matches(x.Key).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).OrderBy(v => v)
                .SequenceEqual(hole.Matches(x.Value).Cast<System.Text.RegularExpressions.Match>().Select(m => m.Value).OrderBy(v => v))).Select(x => x.Key).ToList();
            Check("language: Polish texts have the same placeholders (" + pl.Count + ") " + string.Join(" | ", bad.ToArray()), pl.Count > 100 && bad.Count == 0);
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

            byte[] tail = Join(new byte[] { 1, 1, 0, 0, 0, 0, 0, 16, 0, 0x20, 0, 0 }, Z(@"\Device\x\a.exe"));
            byte[] s3 = Join(BitConverter.GetBytes(5), new byte[16], BitConverter.GetBytes(4), new byte[24], tail), s1 = Join(BitConverter.GetBytes(5), new byte[8], BitConverter.GetBytes(4), new byte[8], Z(@"\Device\x\a.exe"), new byte[8]);
            int par; string img;
            fixed (byte* d = s3) ok = GuardSession.ParseStart(3, d, s3.Length, out pid, out par, out img) && pid == 5 && par == 4 && img == @"\Device\x\a.exe";
            fixed (byte* d = s1) ok &= GuardSession.ParseStart(1, d, s1.Length, out pid, out par, out img) && pid == 5 && par == 4 && img == @"\Device\x\a.exe";
            Check("events: program start, old and new layout", ok);
            byte[] dns = Join(Z("example.com"), new byte[16], Z("type:  5 a.example.net;::ffff:203.0.113.5;2001:db8::1;")); string host; List<string> ips;
            fixed (byte* d = dns) ips = GuardSession.ParseDns(3008, d, dns.Length, out host);
            Check("events: site names (" + string.Join(", ", ips.ToArray()) + ")", host == "example.com" && ips.SequenceEqual(new string[] { "203.0.113.5", "2001:db8::1" }));
        }

        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr VirtualAlloc(IntPtr at, IntPtr size, uint type, uint protect);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr at, IntPtr size, uint protect, out uint old);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualFree(IntPtr at, IntPtr size, uint type);

        // Some events can be written by any program, and reading one byte too far would close Straznik. So the parsers get rubbish that ends
        // right before a page of memory nobody may read.
        [System.Runtime.ExceptionServices.HandleProcessCorruptedStateExceptions]
        private static unsafe void Rubbish()
        {
            const int page = 4096; uint old; int wrong = 0, read = 0; string first = null;
            IntPtr m = VirtualAlloc(IntPtr.Zero, new IntPtr(2 * page), 0x3000, 4);
            if (m == IntPtr.Zero || !VirtualProtect(m + page, new IntPtr(page), 1, out old)) { Check("rubbish: no memory for the test", false); return; }
            try
            {
                byte* end = (byte*)m + page; bool guarded = false;
                try { read += *end; } catch (AccessViolationException) { guarded = true; }
                Check("rubbish: the test notices a read that goes too far", guarded);
                Random rnd = new Random(7); byte[][] good = Samples();
                for (int i = 0; i < 60000; i++)
                {
                    byte[] b = (byte[])good[i % good.Length].Clone(); int kind = i / good.Length % 4;
                    if (kind == 0) b = Random(rnd.Next(300), i);
                    else if (kind == 1) for (int k = rnd.Next(1, 6); k > 0; k--) b[rnd.Next(b.Length)] = (byte)rnd.Next(256);
                    int len = kind == 3 ? b.Length : rnd.Next(b.Length + 1); byte* d = end - len;
                    if (kind == 3) for (int k = rnd.Next(1, 4); k > 0; k--) b[rnd.Next(b.Length)] = (byte)(rnd.Next(2) * 255);
                    for (int k = 0; k < len; k++) d[k] = b[k];
                    for (int what = 0; what < 9; what++)
                        try
                        {
                            long o; int x, y; string s;
                            if (what == 0) GuardSession.ParseCreate(rnd.Next(3), d, len, out o, out s);
                            else if (what == 1) GuardSession.ParseRead(rnd.Next(3), d, len, out o);
                            else if (what == 2) GuardSession.ParsePath(rnd.Next(3), d, len, out o, out s);
                            else if (what == 3) GuardSession.ParseStart(rnd.Next(6), d, len, out x, out y, out s);
                            else if (what == 4) GuardSession.ParseDns(3008, d, len, out s);
                            else if (what == 5) GuardSession.ParseSend(10, d, len, out x, out y, out s);
                            else if (what == 6) GuardSession.ParseSend(58, d, len, out x, out y, out s);
                            else if (what == 7) LiveSession.Parse(LiveSession.RegistryProvider, 7, 0, 1, d, len);
                            else LiveSession.Parse(LiveSession.WmiProvider, 11, 0, 1, d, len);
                            read++;
                        }
                        catch (Exception ex) { wrong++; if (first == null) first = "parser " + what + ", " + len + " bytes: " + ex.GetType().Name; }
                }
            }
            finally { VirtualFree(m, IntPtr.Zero, 0x8000); }
            Check("rubbish: damaged events are read " + read + " times without an error" + (first == null ? "" : " (wrong: " + wrong + ", " + first + ")"), wrong == 0);
        }

        private static byte[][] Samples()
        {
            byte[] tail = Join(new byte[] { 1, 1, 0, 0, 0, 0, 0, 16, 0, 0x20, 0, 0 }, Z(@"\Device\x\a.exe")), v4 = Join(BitConverter.GetBytes(9), BitConverter.GetBytes(1400), new byte[] { 203, 0, 113, 5 }, new byte[60]);
            return new byte[][] { Join(new byte[32], Z(@"\Device\x\Login Data")), Join(new byte[44], Z(@"\Device\x\a.docx")), Join(BitConverter.GetBytes(5), new byte[16], BitConverter.GetBytes(4), new byte[24], tail), v4,
                Join(Z("example.com"), new byte[16], Z("type:  5 a.example.net;::ffff:203.0.113.5;2001:db8::1;")), Join(new byte[20], Z(@"\REGISTRY\MACHINE"), Z("MachineGuid"), new byte[8]),
                Join(Z("{1}"), new byte[8], Z("Start IWbemServices::ExecQuery - select * from Win32_BIOS"), Z("PC"), Z("PC"), Z("me"), BitConverter.GetBytes(77), new byte[8]) };
        }

        // The files Straznik keeps between starts. Next to a copy that was not installed any program can change them.
        private static void Damaged(string dir)
        {
            string was = Store.Dir, lang = L.Current, d = Path.Combine(dir, "damaged"), key = "damaged-app", first = null; int wrong = 0;
            try
            {
                Store.Dir = d; Directory.CreateDirectory(d);
                ScanResult r = new ScanResult(); r.Key = key; r.Name = "App"; r.Root = @"C:\App"; r.When = DateTime.Now;
                FileInfoHit h = new FileInfoHit(); h.Rel = "a.js"; h.Size = 5; h.Sha = "00"; h.Hits.Add("MachineGuid"); r.Files.Add(h);
                Store.Save(r); Check("damaged files: a good one is read", Store.Load(key) != null && Store.Load(key).Files.Count == 1);
                string scan = Directory.GetFiles(d).Single(), now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"); byte[] good = File.ReadAllBytes(scan);
                Dictionary<string, byte[]> files = new Dictionary<string, byte[]>();
                files[scan] = good;
                files[Path.Combine(d, "events.tsv")] = Encoding.UTF8.GetBytes(now + "\tC:\\x\\a.exe\t2\t90\tRead passwords\tfrozen\tC:\\x\\r.html\r\n" + now + "\tC:\\x\\a.exe\t2\t90\tRead passwords\twould freeze\t\r\n");
                files[Path.Combine(d, "activity.tsv")] = Encoding.UTF8.GetBytes("C:\\x\\a.exe\tRpasswords\t5\t" + now + "\t" + now + "\r\n");
                files[Path.Combine(d, "decisions.tsv")] = Encoding.UTF8.GetBytes(now + "\tC:\\x\\a.exe\tterminated\r\n");
                files[Path.Combine(d, "protection-time.tsv")] = Encoding.UTF8.GetBytes(now + "\t30\r\n");
                files[Path.Combine(d, "autostart.txt")] = Encoding.UTF8.GetBytes("startup entry|a|C:\\x\\a.exe\r\n");
                files[Path.Combine(d, "language.txt")] = Encoding.UTF8.GetBytes("pl"); files[Path.Combine(d, "version-reminder.txt")] = Encoding.UTF8.GetBytes("1");
                Random rnd = new Random(11);
                for (int i = 0; i < 400; i++)
                {
                    foreach (KeyValuePair<string, byte[]> f in files)
                    {
                        byte[] b = (byte[])f.Value.Clone();
                        if (i % 3 == 0) b = Random(rnd.Next(200), i); else for (int k = rnd.Next(1, 8); k > 0; k--) b[rnd.Next(b.Length)] = i % 3 == 1 ? (byte)rnd.Next(256) : (byte)"\t\n|<\"9-"[rnd.Next(7)];
                        File.WriteAllBytes(f.Key, b);
                    }
                    foreach (Action a in new Action[] { delegate { Store.Load(key); }, delegate { foreach (string[] x in History.Last(100)) History.Parse(x); }, delegate { History.WouldFreeze(DateTime.MinValue); },
                        delegate { History.Count(DateTime.MinValue); }, delegate { new Activity().Load(); }, delegate { Autostart.Added(new List<string> { "x" }, false); }, delegate { L.LoadSaved(); } })
                        try { a(); } catch (Exception ex) { wrong++; if (first == null) first = ex.GetType().Name + " " + ex.StackTrace.Split('\n')[0].Trim(); }
                }
            }
            finally { Store.Dir = was; L.Load(lang); }
            Check("damaged files: none of 400 rounds stops Straznik" + (first == null ? "" : " (wrong: " + wrong + ", " + first + ")"), wrong == 0);
        }

        private static void Reporting()
        {
            Incident i = Play(Prog("x&copy;.exe", false, true), false, null, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); })[0];
            i.Sent = 5000; i.Actions.Add("test");
            Reports.Save(i);
            string h = File.ReadAllText(i.ReportPath);
            string shared = File.ReadAllText(Reports.WithoutNames(i.ReportPath));
            Check("report: a copy without names is saved too, it keeps the rating", shared.Contains(">" + i.Score + "<") && !shared.Contains("Login Data") && h.Contains("Login Data"));
            Check("report: reasons, score and advice", h.Contains("passwords saved in the browser") && h.Contains(">" + i.Score + "<") && h.Contains("Change them on another device"));
            Sharing(); Words();
            Check("report: a program name cannot inject HTML", !h.Contains("x&copy;.exe") && h.Contains("x&amp;copy;.exe"));
        }

        // The copy meant for other people must not say who you are or what your files are called.
        private static void Sharing()
        {
            Incident i = new Incident(); i.When = T0; i.Program = Prog("x.exe", false, false); i.Program.Path = @"C:\Users\xenobia Q\AppData\Local\x.exe"; i.StartedBy = @"C:\USERS\XENOBIA q\start.exe"; i.Risk = Risk.Warning; i.Score = 60; i.Sent = 90000;
            i.Files.Add(@"C:\Users\xenobia Q\Documents\divorce.docx"); i.Files.Add(@"D:\Work\salaries.DOCX"); i.Files.Add(@"C:\Users\xenobia Q\noextension"); i.Changed.Add(@"C:\Users\xenobia Q\Pictures\beach.jpg");
            i.Samples.Add(@"D:\Work\salaries.DOCX: PESEL: 3"); i.Reasons.Add(new Reason("Made by xenobia q (from a copy)", 30)); i.Actions.Add(@"Froze C:\Users\xenobia Q\x.exe"); i.Kinds.Add(Kind.Document); i.Addresses.Add("example.com");
            string h = Reports.Html(i, true), full = Reports.Html(i, false);
            Check("sharing: no user name anywhere, in any letter case", full.IndexOf("Xenobia", StringComparison.OrdinalIgnoreCase) >= 0 && h.IndexOf("Xenobia", StringComparison.OrdinalIgnoreCase) < 0);
            Check("sharing: file names become types with counts", !h.Contains("divorce") && !h.Contains("salaries") && !h.Contains("beach") && !h.Contains("noextension") && h.Contains("***.docx") && h.Contains("***.jpg") && h.Contains("PESEL") && !h.Contains(@"D:\Work"));
            Check("sharing: the program, the address and the amount stay", h.Contains("x.exe") && h.Contains("example.com") && h.Contains("87 KB"));
            Reports.Mask m = new Reports.Mask(true, new string[] { @"D:\Users\Public\a.txt" });
            byte[] made = new byte[256]; made[0x3C] = 0x80; made[0x80] = (byte)'P'; made[0x81] = (byte)'E'; BitConverter.GetBytes(1798675200u).CopyTo(made, 0x88);
            DateTime on = Release.BuiltOn(made), real = Release.Built();
            Check("version: the date of building is read from the file", on == new DateTime(2026, 12, 31) && real.Year >= 2026 && real <= DateTime.UtcNow.AddMinutes(5) && Release.BuiltOn(new byte[3]) == DateTime.MinValue);
            string keep = Store.Dir, tempDir = Path.Combine(Path.GetTempPath(), "straznik-version-" + Guid.NewGuid().ToString("N"));
            try
            {
                Store.Dir = tempDir;
                bool early = Release.Remind(on, on.AddDays(80)), first = Release.Remind(on, on.AddDays(91)), again = Release.Remind(on, on.AddDays(100)), later = Release.Remind(on, on.AddDays(125));
                Check("version: a reminder after three months, then once in 30 days", !early && first && !again && later && !Release.Old(DateTime.MinValue, on));
            }
            finally { Store.Dir = keep; if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); }
            string about; using (MainForm f = new MainForm("--shot")) about = f.ProblemText();
            Check("problem report: tells the version and the state, and no names", about.StartsWith("Straznik 0.") && about.Contains("Protection: off") && about.IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0 && about.IndexOf("C:\\", StringComparison.Ordinal) < 0);
            Check("sharing: the name of the computer and of the current user are hidden, Public is not a person", !m.Text("on " + Environment.MachineName + " by " + Environment.UserName).Contains(Environment.MachineName) && m.Text(@"D:\Users\Public\a.txt").Contains("Public"));
        }

        // Every event is explained in plain words with one thing to do.
        private static void Words()
        {
            Func<Kind?, long, int, int, string> say = delegate(Kind? k, long sent, int changed, int broken)
            {
                Incident i = new Incident(); i.Program = Prog("x.exe", false, false); i.Sent = sent; i.Broken = broken; if (k != null) i.Kinds.Add(k.Value);
                for (int n = 0; n < changed; n++) i.Changed.Add("f" + n);
                return Plain.What(i) + "|" + Plain.Means(i) + "|" + Plain.Step(i);
            };
            List<string> all = new List<string>();
            foreach (Kind k in new Kind[] { Kind.Browser, Kind.Wallet, Kind.Messenger, Kind.Keys, Kind.Document }) { all.Add(say(k, 0, 0, 0)); all.Add(say(k, 5000, 0, 0)); }
            all.Add(say(Kind.Decoy, 0, 0, 0)); all.Add(say(null, 0, 60, 0)); all.Add(say(null, 0, 60, 5));
            Check("words: every kind of event has its own explanation", all.Distinct().Count() == all.Count && all.All(s => s.Split('|').All(x => x.Length > 10)));
            Check("words: encryption is named first, whatever else happened", say(Kind.Browser, 5000, 60, 5).Contains("unreadable") && say(Kind.Browser, 5000, 60, 5).Contains("Unplug"));
            Check("words: stolen logins that were sent mean new passwords, unsent ones do not", say(Kind.Browser, 5000, 0, 0).Contains("change your passwords") && !say(Kind.Browser, 0, 0, 0).Contains("change your passwords"));
        }

        // Ordinary work must stay quiet. Every case here was a false alarm on a real app at first.
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        private static extern bool CreateProcessW(string exe, StringBuilder cmd, IntPtr a, IntPtr b, bool inherit, uint flags, IntPtr env, string dir, IntPtr[] start, IntPtr[] made);

        // Windows allows paths longer than 260 characters, and many programs stumble over them. A thief could live there.
        private static void FarAway(string dir)
        {
            string far = Path.Combine(dir, "far"); for (int i = 0; i < 5; i++) far += "\\" + new string((char)('a' + i), 60);
            string exe = far + @"\thief.exe", native = far + @"\native.exe", doc = far + @"\report.docx"; Process p = null;
            try
            {
                Directory.CreateDirectory(@"\\?\" + far); File.Copy(Process.GetCurrentProcess().MainModule.FileName, @"\\?\" + exe); File.WriteAllBytes(@"\\?\" + doc, Random(20000, 9));
                File.Copy(Path.Combine(Environment.SystemDirectory, "ping.exe"), @"\\?\" + native);        // .NET programs do not start from there, others do
                Check("long path: an encrypted document is noticed", Damage.IsBroken(doc));
                ProgramFacts f = null; bool known = false;
                for (int i = 0; i < 100 && !known; i++) { f = Facts.Soon(exe); known = !f.Pending; if (!known) Thread.Sleep(50); }
                Check("long path: a program without a signature counts as unsigned", known && !f.Signed && f.File == "thief.exe");
                IntPtr[] start = new IntPtr[13], made = new IntPtr[3]; start[0] = new IntPtr(104);         // STARTUPINFO and PROCESS_INFORMATION of 64-bit Windows
                if (!CreateProcessW(@"\\?\" + native, new StringBuilder("native.exe -n 20 127.0.0.1"), IntPtr.Zero, IntPtr.Zero, false, 0x08000000, IntPtr.Zero, dir, start, made)) throw new System.ComponentModel.Win32Exception();
                p = Process.GetProcessById((int)(made[2].ToInt64() & 0xffffffff));
                string seen = Sys.PathOf(p.Id); t.Info("Windows calls it " + (seen == null ? "nothing" : seen.Substring(0, 12) + "..., " + seen.Length + " characters"));
                List<AppEntry> apps = null; string error = "";
                try { apps = Sys.Apps(); } catch (Exception ex) { error = ex.GetType().Name; }
                Check("long path: the list of apps shows a program that runs from there " + error, apps != null && apps.Any(a => a.Pids.Contains(p.Id)));
                Check("long path: such a program can be frozen", seen != null && Blocker.Freeze(p.Id, seen) && Blocker.Resume(p.Id, seen));
            }
            catch (Exception ex) { Check("long path: " + ex.GetType().Name + " " + ex.Message, false); }
            finally { if (p != null) { try { p.Kill(); p.WaitForExit(3000); } catch (System.ComponentModel.Win32Exception) { } p.Dispose(); } }
        }

        private static void Quiet()
        {
            ProgramFacts plain = Prog("7z.exe", false, false), risky = Prog("setup.exe", false, true), signed = Prog("photo.exe", true, false);
            Action<GuardEngine> read = delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); e.Tick(T0.AddSeconds(20)); };
            Action<GuardEngine> convert = delegate(GuardEngine e) { Docs(e, 7, 60, 0.1); for (int i = 0; i < 60; i++) e.Change(7, Home + @"Pictures\p" + i + ".jpg", T0.AddSeconds(i * 0.1)); e.Tick(T0.AddSeconds(20)); };
            Func<int, int, List<Incident>> unpack = delegate(int by, int sent)        // one process packs 100 documents, another one of the same program opens the archive
            {
                return Play(plain, false, null, delegate(GuardEngine e)
                {
                    for (int i = 0; i < 100; i++) Touch(e, Home + @"Documents\f" + i + ".pdf", i * 0.1);
                    e.Wrote(7, Home + @"AppData\Local\Temp\docs.7z", T0.AddSeconds(11)); e.ReadCopy(by, Home + @"AppData\Local\Temp\docs.7z", T0.AddSeconds(12));
                    e.Send(by, sent, "203.0.113.5", T0.AddSeconds(13)); e.Tick(T0.AddSeconds(14));
                });
            };
            Check("quiet: unpacking an archive raises nothing, also when the program sends a little", unpack(9, 0).Count == 0 && unpack(9, 1500).Count == 0);
            Check("archive: sending a good part of it is reported", unpack(9, 90000).Any(i => i.Pid == 9));
            Check("quiet: an unsigned archiver packing documents raises nothing", Play(plain, false, null, read).Count == 0);
            Check("quiet: the same from Downloads is a warning, not a freeze", Top(Play(risky, false, null, read)) == Risk.Warning && Top(Play(risky, false, null, convert)) == Risk.Warning);
            Check("quiet: an unsigned converter changing 60 photos gets a warning, a signed one nothing", Top(Play(plain, false, null, convert)) == Risk.Warning && Play(signed, false, null, convert).Count == 0);
            Check("quiet: sending the documents afterwards still raises the alarm", Top(Play(plain, false, null, delegate(GuardEngine e) { read(e); Send(e, 9000000, 21); e.Tick(T0.AddSeconds(22)); })) >= Risk.Warning
                && Top(Play(risky, false, null, delegate(GuardEngine e) { read(e); Send(e, 9000000, 21); e.Tick(T0.AddSeconds(22)); })) == Risk.Block);
            Func<string, string, ProgramFacts> made = delegate(string path, string by) { ProgramFacts f = Prog(Path.GetFileName(path), by != null, false); f.Path = path; f.Signature = by == null ? "no signature" : "valid: " + by; f.Microsoft = by != null && by.StartsWith("Microsoft "); return f; };
            Func<string, ProgramFacts> disk = delegate(string f) { return f == @"C:\V\App\vivaldi.exe" ? made(f, "Vivaldi AS") : f == @"C:\E\msedge.exe" ? made(f, "Microsoft Corporation") : null; };
            string[] own = { "vivaldi.exe", "msedge.exe" };
            Check("quiet: the updater that came with a browser may read its data", Facts.Family(made(@"C:\V\App\update_notifier.exe", "Vivaldi AS"), own, disk) && Facts.Family(made(@"C:\V\App\8.1\helper.exe", "Vivaldi AS"), own, disk));
            Check("quiet: another author in the same folder, no signature or a copied Microsoft tool does not pass", !Facts.Family(made(@"C:\V\App\x.exe", "Other Ltd"), own, disk) && !Facts.Family(made(@"C:\V\App\x.exe", null), own, disk)
                && !Facts.Family(made(@"C:\E\renamed-powershell.exe", "Microsoft Corporation"), own, disk) && !Facts.Family(made(@"C:\Else\update_notifier.exe", "Vivaldi AS"), own, disk));
            Func<ProgramFacts, Risk> restarts = delegate(ProgramFacts p)
            {
                return Top(Play(p, false, null, delegate(GuardEngine e)
                {
                    for (int run = 0; run < 4; run++)       // a new process for every 30 documents
                    {
                        for (int i = 0; i < 30; i++) e.Read(20 + run, Home + @"Documents\r" + run + "_" + i + ".pdf", FileRules.Classify(Home + @"Documents\a.pdf"), T0.AddSeconds(run * 5 + i * 0.1));
                        e.Send(20 + run, 3000000, "203.0.113.5", T0.AddSeconds(run * 5 + 4)); e.Tick(T0.AddSeconds(run * 5 + 4.5)); e.Started(20 + run);
                    }
                }));
            };
            Check("restarts: starting an unknown program again does not reset the count", restarts(risky) == Risk.Block && restarts(plain) >= Risk.Warning);
            Check("restarts: a signed program is still counted process by process", restarts(signed) == Risk.None);
            // Runs of one script: only the job tells them apart, because the interpreter is signed.
            ProgramFacts py = Prog("python.exe", true, false); py.Script = true;
            Func<Func<int, string>, int, int, List<Incident>> runs = delegate(Func<int, string> job, int count, int gap)
            {
                return Play(py, false, null, delegate(GuardEngine e)
                {
                    e.Job = job;
                    for (int run = 0; run < count; run++)
                    {
                        for (int i = 0; i < 10; i++) e.Read(20 + run, Home + @"Documents\s" + run + "_" + i + ".pdf", FileRules.Classify(Home + @"Documents\a.pdf"), T0.AddSeconds(run * gap + i * 0.1));
                        e.Send(20 + run, 1000000, "203.0.113.5", T0.AddSeconds(run * gap + 2)); e.Tick(T0.AddSeconds(run * gap + 2.5)); e.Started(20 + run);
                    }
                });
            };
            Check("scripts: runs of one script are counted together, fast or slow", Top(runs(delegate { return @"C:\x\part.py"; }, 6, 5)) == Risk.Warning && Top(runs(delegate { return @"C:\x\part.py"; }, 25, 100)) == Risk.Warning);
            Check("scripts: what all the runs sent is added up", runs(delegate { return @"C:\x\part.py"; }, 25, 100).Any(i => i.Sent >= 15000000));
            Check("scripts: different scripts are not mixed up, and an unknown one is counted alone", runs(delegate(int pid) { return "s" + pid; }, 6, 5).Count == 0 && runs(delegate { return null; }, 6, 5).Count == 0);
            // A signature that takes long to check: the program is "pending" at first.
            Func<string, bool, Action<GuardEngine>, Action<GuardEngine>, Risk[]> slow = delegate(string file, bool good, Action<GuardEngine> before, Action<GuardEngine> after)
            {
                ProgramFacts now = Prog(file, false, false), known = Prog(file, good, false); now.Pending = true; now.Signature = "unknown";
                List<Incident> l = new List<Incident>(); Risk[] top = new Risk[2];
                GuardEngine e = new GuardEngine(delegate { return now; }, delegate { return false; }, delegate { return 100000; }, delegate { return new List<string>(); }, l.Add);
                before(e); e.Tick(T0.AddSeconds(12)); top[0] = Top(l);
                now = known; e.Tick(T0.AddSeconds(21)); if (after != null) after(e); e.Tick(T0.AddSeconds(40)); top[1] = Top(l);
                return top;
            };
            Action<GuardEngine> session = delegate(GuardEngine e) { Touch(e, Home + @"AppData\Roaming\discord\Local Storage\leveldb\000003.log", 0); Send(e, 300000, 1); };
            Risk[] mine = slow("Discord.exe", true, session, session), fake = slow("Discord.exe", false, session, null);
            Check("slow signature: a big app reading its own session is not reported", mine[0] == Risk.None && mine[1] == Risk.None);
            Check("slow signature: a fake one is reported as soon as the signature is known", fake[0] == Risk.None && fake[1] != Risk.None);
            Risk[] thief = slow("x.exe", false, delegate(GuardEngine e) { Touch(e, ChromeLogins, 0); Send(e, 300000, 1); }, null), honest = slow("x.exe", true, delegate(GuardEngine e) { ManyDocs(e); }, null);
            Check("slow signature: a thief gets a warning at once and is blocked when the signature turns out bad", thief[0] == Risk.Warning && thief[1] == Risk.Block);
            Check("slow signature: a signed backup is never blocked", honest[0] != Risk.Block && honest[1] != Risk.Block);
            Risk[] ransom = slow("x.exe", false, delegate(GuardEngine e) { e.IsBroken = delegate { return true; }; for (int i = 0; i < 60; i++) e.Change(7, Home + @"Documents\f" + i + ".docx", T0.AddSeconds(i * 0.1)); }, null);
            Check("slow signature: encrypting documents is blocked without waiting", ransom[0] == Risk.Block);
            Check("slow signature: waiting has an end, a file that cannot be opened gets less time", Facts.Waiting(1, 14000) && !Facts.Waiting(1, 15000) && Facts.Waiting(0, 2000) && !Facts.Waiting(0, 3000) && !Facts.Waiting(-1, 0));
            ProgramFacts forever = null; List<Incident> end = new List<Incident>();
            GuardEngine wait = new GuardEngine(delegate { forever = Prog("Discord.exe", false, false); forever.Pending = true; return forever; }, delegate { return false; }, delegate { return 1; }, delegate { return new List<string>(); }, end.Add);
            session(wait); wait.Tick(T0.AddSeconds(10)); bool quiet = end.Count == 0; wait.Tick(T0.AddSeconds(16));
            Check("slow signature: a check that starts again and again buys no more time", quiet && end.Count > 0);
            string tmp = Path.Combine(Path.GetTempPath(), "straznik-soon-" + Guid.NewGuid().ToString("N") + ".exe"); File.WriteAllBytes(tmp, new byte[2000000]);
            try
            {
                Stopwatch quick = Stopwatch.StartNew(); ProgramFacts bare = Facts.Soon(tmp); long took = quick.ElapsedMilliseconds;
                WhenFree(delegate { File.SetLastWriteTimeUtc(tmp, new DateTime(2020, 1, 1)); return true; }); ProgramFacts held;
                using (WhenFree(delegate { return new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.None); })) held = Facts.Soon(tmp);
                Check("slow signature: a file without one is rated at once, also when it does not let itself be read", !bare.Signed && !bare.Pending && took < 300 && !held.Signed && !held.Pending);
            }
            finally { WhenFree(delegate { File.Delete(tmp); return true; }); }
            Check("slow signature: a Windows tool is recognised at the first look", Facts.Soon(Path.Combine(Environment.SystemDirectory, "esentutl.exe")).Tool);
            byte[] head = new byte[1024]; head[0] = (byte)'M'; head[1] = (byte)'Z'; head[0x3C] = 0x80; head[0x80] = (byte)'P'; head[0x81] = (byte)'E'; head[0x98] = 0x0B; head[0x99] = 2;
            bool none = Sys.CarriesSignature(head, 1024); head[0x98 + 112 + 32] = 1; head[0x98 + 112 + 36] = 1;
            Check("slow signature: a file that carries one is told apart quickly", !none && Sys.CarriesSignature(head, 1024) && !Sys.CarriesSignature(head, 100) && !Sys.CarriesSignature(new byte[1024], 1024));
            Check("events: a new program does not answer for a file closed before it started", GuardSession.Reader(20, 10, 100, 200, 5) == 10 && GuardSession.Reader(20, 10, 100, 200, 10) == 20 && GuardSession.Reader(20, 10, 200, 100, 5) == 20);
            int asked = 0;
            List<Incident> a = Play(plain, false, null, delegate(GuardEngine e) { e.IsBroken = delegate { asked++; return true; }; for (int i = 0; i < 4; i++) e.Change(7, Home + @"Documents\f" + i + ".docx", T0.AddSeconds(i * 0.01)); });
            Check("ransomware: caught at the fourth file, without waiting for the next look", Top(a) == Risk.Block && a[0].Broken >= 3 && a[0].Changed.Count == 4);
        }

        // The previous check of the signature, or the antivirus, may still be reading the file.
        private static T WhenFree<T>(Func<T> f)
        {
            for (int i = 0; ; i++) try { return f(); } catch (IOException) { if (i == 100) throw; Thread.Sleep(50); }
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
            Check("system: Windows files are recognised by their catalog signature (" + win.Signature + ")", win.Signature.StartsWith("valid: Microsoft Windows"));
            Check("system: short and long file names are the same file", Sys.LongPath(@"C:\PROGRA~1").Equals(@"C:\Program Files", StringComparison.OrdinalIgnoreCase) || !Directory.Exists(@"C:\PROGRA~1"));
            Check("system: esentutl is a copying tool", Facts.OfFile(Path.Combine(Environment.SystemDirectory, "esentutl.exe")).Tool);
            Check("system: command line of this process", (Sys.CommandLine(self) ?? "").Contains("--selftest"));
            t.Info("microphones: " + MicCover.Count() + ", camera devices: " + Devices.Cameras().Count + ", microphone devices: " + Devices.Microphones().Count);
            Firewall.Blocked();
            Check("system: firewall rules can be read", true);
        }
    }

    // End-to-end test. Needs administrator rights. Reacts only to its own decoy and removes everything it creates.
    internal static class AdminTest
    {
        // part: one group of tests, so that GitHub can run the groups side by side. Without it all of them run.
        public static int Run(string outFile, string part)
        {
            Checks t = new Checks();
            if (!Sys.IsAdmin()) { t.Check("administrator rights", false); return t.Finish(outFile); }
            string dir = Path.Combine(Sys.LongPath(Path.GetTempPath()), "straznik-admintest-" + Guid.NewGuid().ToString("N"));
            string profile = Path.Combine(dir, @"Google\Chrome\User Data\Default"), fake = Path.Combine(profile, "Login Data");
            string oldStore = Store.Dir;
            try
            {
                Directory.CreateDirectory(profile);
                byte[] data = new byte[40000]; new Random(1).NextBytes(data); File.WriteAllBytes(fake, data);
                Store.Dir = Path.Combine(dir, "data");
                bool all = string.IsNullOrEmpty(part), any = false;
                if (all || part == "guard") { any = true; Guard(t, dir, fake, "read"); Guard(t, dir, fake, "copy"); Guard(t, dir, fake, "tool"); }
                if (all || part == "relay") { any = true; Relay(t, dir, fake); Runs(t, dir); }
                if (all || part == "archive") { any = true; Archive(t, dir); }
                if (all || part == "browser") { any = true; Browser(t, dir); }
                if (all || part == "ransomware") { any = true; Ransomware(t, dir); }
                if (all || part == "health") { any = true; Health(t, dir, fake); }
                if (all || part == "system") { any = true; t.Check("system: administrator rights of a process are recognised", Sys.IsElevated(Process.GetCurrentProcess().Id) && Process.GetProcessesByName("services").All(p => Sys.IsService(p.Id))); FakeWindows(t); LiveView(t); KeepBlocked(t, dir); Hearing(t, dir); }
                if (all || part == "defender") { any = true; AskingDefender(t, dir); }
                if (all || part == "install") { any = true; Installing(t); }
                if (part == "devices" || part == "devices-off") { any = true; RealDevices.Run(t, dir, part == "devices-off"); }                   // never together with the others: it needs a real camera
                if (part == "lure") { any = true; LureRun.Run(t, dir); }                   // never together with the others: it uses the clipboard and the keyboard
                if (part == "window") { any = true; LookTest.Run(t); }                      // the same
                if (!any) t.Check("unknown part: " + part, false);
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

        private static GuardSession Watch(string name, string dir, List<Incident> got)
        {
            return new GuardSession(name, delegate { return false; }, delegate(Incident i)
            {
                if (i.Risk != Risk.Block || !i.Program.Path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return;       // only our own decoys
                Blocker.Block(i); lock (got) got.Add(i);
            });
        }

        private static bool Wait(Func<bool> f, int ms) { for (int i = 0; i < ms / 50; i++) { if (f()) return true; Thread.Sleep(50); } return f(); }

        private static void Finish(string exe, params Process[] ps)
        {
            foreach (Process p in ps) if (p != null) { Blocker.Kill(p.Id, p.StartInfo.FileName); p.WaitForExit(3000); p.Dispose(); }
            Firewall.UnblockExe(exe);
        }

        // One program copies the passwords and exits, another one picks the copy up and sends it.
        private static void Relay(Checks t, string dir, string fake)
        {
            string one = Path.Combine(dir, "thief.exe"), two = Path.Combine(dir, "sender.exe"), beat = Path.Combine(dir, "relay.txt"), self = Process.GetCurrentProcess().MainModule.FileName;
            File.Copy(self, one); File.Copy(self, two);
            List<Incident> got = new List<Incident>(); Process a = null, b = null;
            List<string> seen = new List<string>();
            using (GuardSession g = new GuardSession("StraznikTest", delegate { return false; }, delegate(Incident i)
            {
                seen.Add(i.Program.Path + " (" + i.Score + ")");
                if (i.Program.Path.Equals(two, StringComparison.OrdinalIgnoreCase)) { Blocker.Block(i); lock (got) got.Add(i); }
            }))
                try
                {
                    g.Start(); Thread.Sleep(800);
                    a = Decoy.Start(one, fake, beat, "thief"); a.WaitForExit(5000); Thread.Sleep(500);
                    b = Decoy.Start(two, beat + ".copy", Path.Combine(dir, "relay2.txt"), "read");
                    t.Check("relay: the program that picks up the stolen copy is frozen", Wait(delegate { lock (got) return got.Any(i => i.Program.Path == two && i.Frozen); }, 8000));
                    t.Info(g.Diagnostics + ", programs reported: " + string.Join(", ", seen.ToArray()));
                    t.Info("expected " + two + ", exited: " + b.HasExited + ", beat: " + Decoy.Beat(Path.Combine(dir, "relay2.txt")));
                    lock (got) foreach (Incident i in got) t.Info("process " + i.Pid + " of " + b.Id + ", frozen: " + i.Frozen + ", " + string.Join(" ", i.Actions.ToArray()));
                }
                finally { Finish(one, a); Finish(two, b); }
        }

        private static string MakeDocs(string dir, int count)
        {
            string docs = Path.Combine(dir, "Documents"); Directory.CreateDirectory(docs);
            for (int i = 0; i < count; i++) File.WriteAllText(Path.Combine(docs, "note" + i.ToString("000") + ".txt"), "made-up text " + new string('x', 6000));
            return docs;
        }

        // A script that reads a few documents, sends as much and exits, started again and again.
        private static void Runs(Checks t, string dir)
        {
            string docs = MakeDocs(dir, 90), script = Path.Combine(dir, "part.ps1"), ps = Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
            File.WriteAllText(script, "param($docs, [int]$n)\r\nGet-ChildItem $docs | Select-Object -Skip ($n * 15) -First 15 | ForEach-Object { $null = [IO.File]::ReadAllBytes($_.FullName) }\r\n"
                + "$u = New-Object Net.Sockets.UdpClient; $z = New-Object byte[] 1200; 1..80 | ForEach-Object { try { $null = $u.Send($z, 1200, '192.0.2.1', 9) } catch { } }\r\n");
            List<Incident> got = new List<Incident>();
            using (GuardSession g = new GuardSession("StraznikTest", delegate { return false; }, delegate(Incident i) { if (i.Program.Path.Equals(ps, StringComparison.OrdinalIgnoreCase)) lock (got) got.Add(i); }))
            {
                g.Start(); Thread.Sleep(800);
                for (int n = 0; n < 6; n++)
                {
                    ProcessStartInfo si = new ProcessStartInfo(ps, "-NoProfile -ExecutionPolicy Bypass -File \"" + script + "\" \"" + docs + "\" " + n);
                    si.UseShellExecute = false; si.CreateNoWindow = true;
                    using (Process p = Process.Start(si)) p.WaitForExit(15000);
                }
                t.Check("scripts: a script started again and again is noticed", Wait(delegate { lock (got) return got.Count > 0; }, 8000));
                lock (got) foreach (Incident i in got) t.Info(i.Risk + " (" + i.Score + "), sent " + i.Sent + ": " + string.Join(" ", i.Reasons.Select(r => r.Text).ToArray()));
                t.Info(g.Diagnostics);
            }
        }

        // One program packs documents into an archive and exits, another one sends the archive.
        private static void Archive(Checks t, string dir)
        {
            string docs = MakeDocs(dir, 80), one = Path.Combine(dir, "packer.exe"), two = Path.Combine(dir, "mailer.exe"), beat = Path.Combine(dir, "archive.txt"), self = Process.GetCurrentProcess().MainModule.FileName;
            File.Copy(self, one); File.Copy(self, two);
            List<Incident> got = new List<Incident>(); Process a = null, b = null;
            using (GuardSession g = new GuardSession("StraznikTest", delegate { return false; }, delegate(Incident i)
            {
                if (!i.Program.Path.Equals(two, StringComparison.OrdinalIgnoreCase)) return;
                if (i.Risk == Risk.Block) Blocker.Block(i);
                lock (got) got.Add(i);
            }))
                try
                {
                    g.Start(); Thread.Sleep(800);
                    a = Decoy.Start(one, docs, beat, "pack"); a.WaitForExit(8000); Thread.Sleep(500);
                    b = Decoy.Start(two, beat + ".zip", Path.Combine(dir, "archive2.txt"), "read");
                    t.Check("archive: the program that sends packed documents is frozen", Wait(delegate { lock (got) return got.Any(i => i.Frozen); }, 10000));
                    lock (got) foreach (Incident i in got) t.Info(i.Risk + " (" + i.Score + "), sent " + i.Sent + ": " + string.Join(" ", i.Reasons.Select(r => r.Text).ToArray()));
                    t.Info(g.Diagnostics);
                }
                finally { Finish(one, a); Finish(two, b); }
        }

        // A program reads documents and lets a real browser without a window send them.
        private static void Browser(Checks t, string dir)
        {
            string edge = new Environment.SpecialFolder[] { Environment.SpecialFolder.ProgramFilesX86, Environment.SpecialFolder.ProgramFiles }.Select(f => Path.Combine(Environment.GetFolderPath(f), @"Microsoft\Edge\Application\msedge.exe")).FirstOrDefault(File.Exists);
            IPAddress me = Dns.GetHostAddresses(Dns.GetHostName()).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(x));
            if (edge == null || me == null) { t.Info("browser not tested: no Edge or no network here"); return; }
            string docs = MakeDocs(dir, 80), exe = Path.Combine(dir, "poster.exe"), beat = Path.Combine(dir, "poster.txt");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            TcpListener server = new TcpListener(me, 0); server.Start(); long received = 0;
            string url = "http://" + me + ":" + ((IPEndPoint)server.LocalEndpoint).Port + "/";
            byte[] page = Encoding.ASCII.GetBytes("<script>setInterval(function(){fetch('/x',{method:'POST',body:new Uint8Array(400000)})},300)</script>");
            Thread serve = new Thread(delegate()
            {
                try
                {
                    while (true)
                    {
                        TcpClient c = server.AcceptTcpClient();
                        ThreadPool.QueueUserWorkItem(delegate
                        {
                            try
                            {
                                using (c)
                                using (NetworkStream s = c.GetStream())
                                {
                                    s.ReadTimeout = 700; byte[] b = new byte[65536]; int n;
                                    try { while ((n = s.Read(b, 0, b.Length)) > 0) { Interlocked.Add(ref received, n); if (b[0] == 'G') break; } } catch (IOException) { }
                                    byte[] head = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: " + page.Length + "\r\nConnection: close\r\n\r\n");
                                    s.Write(head, 0, head.Length); s.Write(page, 0, page.Length);
                                }
                            }
                            catch (IOException) { }
                        });
                    }
                }
                catch (SocketException) { }
            });
            serve.IsBackground = true; serve.Start();
            File.WriteAllText(beat + ".browser", edge); File.WriteAllText(beat + ".url", url);
            List<Incident> got = new List<Incident>(); Process p = null;
            using (GuardSession g = Watch("StraznikTest", dir, got))
                try
                {
                    g.Start(); Thread.Sleep(800);
                    p = Decoy.Start(exe, docs, beat, "browser");
                    bool ok = Wait(delegate { lock (got) return got.Any(i => i.Frozen); }, 25000);
                    t.Check("browser: a program that sends documents through an invisible browser is frozen", ok);
                    Thread.Sleep(500); long before = Interlocked.Read(ref received); Thread.Sleep(2500);
                    t.Check("browser: the invisible browser is frozen too and nothing more gets out", ok && Interlocked.Read(ref received) == before);
                    t.Info("received by the test server: " + Interlocked.Read(ref received) / 1024 + " KB, " + g.Diagnostics);
                    lock (got) foreach (Incident i in got) t.Info(i.Risk + " (" + i.Score + "), sent " + i.Sent + ": " + string.Join(" ", i.Reasons.Select(r => r.Text).Concat(i.Actions).ToArray()));
                }
                finally
                {
                    server.Stop(); Finish(exe, p);
                    foreach (Process b in Process.GetProcessesByName("msedge")) { if ((Sys.CommandLine(b.Id) ?? "").Contains(beat + ".profile")) Blocker.Kill(b.Id, edge); b.Dispose(); }
                    Thread.Sleep(500);
                }
        }

        private static void Ransomware(Checks t, string dir)
        {
            string docs = Path.Combine(dir, "Documents"), exe = Path.Combine(dir, "locker.exe");
            Directory.CreateDirectory(docs); File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            for (int i = 0; i < 300; i++) File.WriteAllText(Path.Combine(docs, "note" + i.ToString("000") + ".txt"), "made-up text " + new string('x', 6000));
            List<Incident> got = new List<Incident>(); Process p = null;
            using (GuardSession g = Watch("StraznikTest", dir, got))
                try
                {
                    g.Start(); Thread.Sleep(800);
                    p = Decoy.Start(exe, docs, Path.Combine(dir, "locker.txt"), "ransom");
                    bool ok = Wait(delegate { lock (got) return got.Any(i => i.Frozen && i.Broken >= 3); }, 12000);
                    Thread.Sleep(300); int hit = Directory.GetFiles(docs, "*.locked").Length; Thread.Sleep(600);
                    t.Check("ransomware: stopped while encrypting", ok && hit < 300 && hit == Directory.GetFiles(docs, "*.locked").Length);
                    DateTime[] at = Directory.GetFiles(docs).Select(f => File.GetLastWriteTimeUtc(f)).Where(x => p != null && x >= p.StartTime.ToUniversalTime()).OrderBy(x => x).ToArray(); DateTime alarm;
                    lock (got) alarm = got.Count > 0 ? got[0].When.ToUniversalTime() : DateTime.MinValue;
                    t.Info("files lost before it was stopped: " + hit + " of 300" + (at.Length < 4 ? "" : ". After the third file: alarm " + (int)(alarm - at[2]).TotalMilliseconds + " ms, last file " + (int)(at[at.Length - 1] - at[2]).TotalMilliseconds + " ms, one file takes " + (int)((at[at.Length - 1] - at[0]).TotalMilliseconds / (at.Length - 1)) + " ms"));
                }
                finally { Finish(exe, p); }
        }

        // Incoming connections of one program: taken away and given back.
        private static void Hearing(Checks t, string dir)
        {
            string exe = Path.Combine(dir, "listener.exe"), name = "straznik-test-" + Guid.NewGuid().ToString("N"); File.WriteAllText(exe, "x");
            dynamic all = ((dynamic)Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true))).Rules, r = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true));
            r.Name = name; r.ApplicationName = exe; r.Direction = 1; r.Action = 1; r.Enabled = true; all.Add(r);
            TakeAway.Place was = TakeAway.Record; string key = @"Software\StraznikTest\" + name; TakeAway.Record = new TakeAway.Place(Microsoft.Win32.Registry.CurrentUser, key);
            try
            {
                bool before = Firewall.Listening().Contains(exe, StringComparer.OrdinalIgnoreCase); Access a = new Access(); a.Path = exe; a.What = AccessList.Listens; a.State = "";
                t.Check("connections: a program that may accept them is listed", before);
                t.Check("connections: taken away", TakeAway.Take(a) == 1 && !Firewall.Listening().Contains(exe, StringComparer.OrdinalIgnoreCase));
                t.Check("connections: given back", TakeAway.GiveBack(TakeAway.All()[0]) && Firewall.Listening().Contains(exe, StringComparer.OrdinalIgnoreCase));
            }
            finally { all.Remove(name); TakeAway.Record = was; Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, false); Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key + "Never", false); }
        }

        // Only on a throwaway machine: it writes the harmless file every antivirus reacts to and changes Windows settings.
        private static void AskingDefender(Checks t, string dir)
        {
            if (Environment.GetEnvironmentVariable("GITHUB_ACTIONS") == null) { t.Info("defender: skipped, this part runs only on GitHub Actions"); return; }
            Dictionary<string, object> d = Defender.Read();
            foreach (Defender.Item i in Defender.Items(d, false)) t.Info("defender: " + i.Name + ": " + i.State);
            t.Check("defender: Windows tells the state of its antivirus", d.ContainsKey("AntivirusEnabled"));
            string bad = Path.Combine(dir, "sample.com"), good = Path.Combine(dir, "good.txt");
            File.WriteAllText(good, "nothing special"); File.WriteAllText(bad, new string("*H+H$!ELIF-TSET-SURIVITNA-DRADNATS-RACIE$}7)CC7)^P(45XZP\\4[PA@%P!O5X".Reverse().ToArray()));
            Stopwatch w = Stopwatch.StartNew(); Defender.Verdict v = Defender.Scan(good, false, 60000);
            t.Info("defender: scanner " + (Defender.Exe() ?? "not found") + ", one file took " + w.ElapsedMilliseconds + " ms");
            t.Check("defender: an ordinary file is clean", v.Answer == Defender.Answer.Clean);
            v = Defender.Scan(bad, false, 60000);
            t.Check("defender: the test file is recognised and stays where it is", v.Answer == Defender.Answer.Found && v.Threat.Contains("EICAR") && File.Exists(bad));
            t.Info("defender: name of the test file: " + v.Threat);
            int tries; string said; bool gone = Defender.Remove(bad, 60000, out tries, out said);
            t.Info("defender: asked " + tries + " time(s) to remove the file, last answer: " + said);
            t.Check("defender: asked to remove it, the antivirus removes it", gone);
            foreach (string s in Defender.Settings)
            {
                object was; if (!d.TryGetValue(s, out was)) { t.Info("defender: this Windows has no " + s); continue; }
                bool on = Defender.Set(s, 1), back = Defender.Set(s, Convert.ToInt32(was));
                t.Check("defender: " + s + " can be turned on and undone", on && back);
            }
        }

        // Someone with administrator rights stops the event session behind Straznik's back.
        private static void Health(Checks t, string dir, string fake)
        {
            string exe = Path.Combine(dir, "late.exe"); File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            List<Incident> got = new List<Incident>(); Process p = null; int told = 0;
            using (GuardSession g = Watch("StraznikTest", dir, got))
                try
                {
                    g.Trouble = delegate { told++; };
                    g.Start(); Thread.Sleep(800);
                    ProcessStartInfo si = new ProcessStartInfo("logman.exe", "stop StraznikTest -ets"); si.UseShellExecute = false; si.CreateNoWindow = true;
                    using (Process l = Process.Start(si)) l.WaitForExit(10000);
                    t.Check("health: a stopped session is noticed and restarted", Wait(delegate { return g.Restarts == 1 && told == 1; }, 15000));
                    Thread.Sleep(800);
                    p = Decoy.Start(exe, fake, Path.Combine(dir, "late.txt"), "read");
                    t.Check("health: protection works after the restart", Wait(delegate { lock (got) return got.Any(i => i.Frozen); }, 8000));
                }
                finally { Finish(exe, p); }
        }

        private static void FakeWindows(Checks t)
        {
            string f = Path.Combine(Sys.WindowsDir, "Temp", "straznik-test-" + Guid.NewGuid().ToString("N") + ".exe");
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, f);
            try { ProgramFacts p = Facts.OfFile(f); t.Check("fake Windows component: a program in C:\\Windows\\Temp gets no special treatment", !p.Windows && !p.SafePlace && p.RiskyPlace); }
            finally { File.Delete(f); }
        }

        private static void KeepBlocked(Checks t, string dir)
        {
            string v1 = Path.Combine(dir, "app-1.0.0"), v2 = Path.Combine(dir, "app-1.1.0");
            foreach (string v in new string[] { v1, v2 }) { Directory.CreateDirectory(v); File.WriteAllText(Path.Combine(v, "app.exe"), "x"); }
            string key = Sys.KeyFor(v1, Path.Combine(v1, "app.exe"));
            Firewall.Block(v1); Firewall.Keep(key, v1);
            AppEntry a = new AppEntry(); a.Name = "app"; a.Root = v2; a.Key = Sys.KeyFor(v2, Path.Combine(v2, "app.exe"));
            List<string> r = Firewall.Renew(new List<AppEntry> { a });
            t.Check("block: renewed after the app moved to a new version folder", r.Count == 1 && Firewall.Blocked().Contains(Path.Combine(v2, "app.exe"), StringComparer.OrdinalIgnoreCase));
            Firewall.Unblock(v1); Firewall.Unblock(v2);
            t.Check("block: not renewed after it was removed", Firewall.Renew(new List<AppEntry> { a }).Count == 0);
        }

        // Only on a computer where Straznik is not installed.
        private static void Installing(Checks t)
        {
            if (Setup.Installed) { t.Info("installation not tested: Straznik is already installed here"); return; }
            Variables(t);
            Setup.Install();
            System.Security.AccessControl.RawSecurityDescriptor sd = new System.Security.AccessControl.RawSecurityDescriptor(Setup.Rights("Straznik"));
            bool onlyAdmins = true;
            foreach (System.Security.AccessControl.CommonAce ace in sd.DiscretionaryAcl)
                if (!ace.SecurityIdentifier.IsWellKnown(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid) && !ace.SecurityIdentifier.IsWellKnown(System.Security.Principal.WellKnownSidType.LocalSystemSid)
                    && (ace.AccessMask & 0x500D0056) != 0) onlyAdmins = false;         // write, append, change attributes, delete, change rights, take over
            t.Check("install: only administrators can change the logon task", onlyAdmins);
            t.Info(Setup.Rights("Straznik"));
            t.Check("install: other users of the computer cannot read your history", !File.GetAccessControl(Path.Combine(Setup.Folder, "data")).GetAccessRules(true, true, typeof(System.Security.Principal.SecurityIdentifier))
                .Cast<System.Security.AccessControl.FileSystemAccessRule>().Any(x => x.IdentityReference.Value == "S-1-5-32-545" || x.IdentityReference.Value == "S-1-5-11" || x.IdentityReference.Value == "S-1-1-0"));
            bool file = Setup.Installed, task = Setup.HasTask(), ran = Setup.StartTask();
            bool up = Wait(delegate { return Process.GetProcessesByName("Straznik").Any(p => Setup.Exe.Equals(Sys.PathOf(p.Id), StringComparison.OrdinalIgnoreCase)); }, 10000);
            t.Check("install: files in Program Files and a logon task", file && task);
            t.Info("the task started the installed copy: " + (ran && up));
            if (up) { Thread.Sleep(5000); t.Info("decoy files placed: " + Decoys.Paths().Count(File.Exists) + " of " + Decoys.Paths().Count); }
            Setup.Remove();
            t.Check("uninstall: nothing is left behind", !Directory.Exists(Setup.Folder) && !Setup.HasTask() && !Decoys.Paths().Any(File.Exists));
        }

        // A program without administrator rights can set variables that make .NET load a foreign DLL (COR_PROFILER).
        // First shows that they do reach a program started by an ordinary task, then that they do not reach ours.
        private static void Variables(Checks t)
        {
            const string task = "StraznikTest"; string dir = Path.Combine(Sys.LongPath(Path.GetTempPath()), "straznik-variables-" + Guid.NewGuid().ToString("N"));
            string from = Path.Combine(dir, "a.txt"), self = Process.GetCurrentProcess().MainModule.FileName; string[] names = { "COR_ENABLE_PROFILING", "COR_PROFILER", "COR_PROFILER_PATH" };
            using (Microsoft.Win32.RegistryKey env = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Environment", true))
            {
                if (env == null || names.Any(n => env.GetValue(n) != null)) { t.Info("variables not tested: this account already uses them"); return; }
                Directory.CreateDirectory(dir); File.WriteAllText(from, "x");
                try
                {
                    env.SetValue(names[0], "1"); env.SetValue(names[1], "{7A9C1D40-52E1-4E0B-9C57-1B6E0A3D5F11}"); env.SetValue(names[2], Path.Combine(dir, "no-such-file.dll"));
                    bool[] ran = new bool[2], loaded = new bool[2];
                    for (int i = 0; i < 2; i++)
                    {
                        string beat = Path.Combine(dir, i.ToString()); int before = Attempts();
                        Setup.Register(task, self, "--decoy \"" + from + "\" \"" + beat + "\" thief", dir, i == 1);
                        Setup.Run(task);
                        ran[i] = Wait(delegate { return File.Exists(beat + ".copy"); }, 10000);
                        loaded[i] = i == 0 ? Wait(delegate { return Attempts() > before; }, 5000) : Wait(delegate { return Attempts() > before; }, 2000);
                    }
                    t.Info("ordinary task: started " + ran[0] + ", tried to load the foreign file " + loaded[0] + "; our task: started " + ran[1] + ", tried " + loaded[1]);
                    t.Check("install: variables set by an ordinary program do not get into the administrator's copy", ran[1] && loaded[0] && !loaded[1]);
                }
                finally
                {
                    foreach (string n in names) env.DeleteValue(n, false);
                    try { Setup.Delete(task); } catch (Exception) { }
                    Directory.Delete(dir, true);
                }
            }
        }

        // .NET writes to the event log when it cannot load the file from COR_PROFILER_PATH.
        private static int Attempts()
        {
            int n = 0;
            using (EventLog l = new EventLog("Application"))
                for (int i = l.Entries.Count - 1, k = 0; i >= 0 && k < 200; i--, k++)
                    if (l.Entries[i].Source.StartsWith(".NET Runtime") && l.Entries[i].Message.IndexOf("7A9C1D40", StringComparison.OrdinalIgnoreCase) >= 0) n++;
            return n;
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
