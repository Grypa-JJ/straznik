using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Strażnik")]
[assembly: AssemblyProduct("Strażnik")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]

namespace Straznik
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            string mode = args.Length > 0 ? args[0] : "";
            switch (mode)
            {
                case "--scan": return ScanMode(args);
                case "--selftest": return SelfTest.Run(Opt(args, "--out"));
                case "--fw-block":
                case "--fw-unblock": return FirewallMode(mode, args);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm f = new MainForm(mode == "--live");
            if (mode == "--shot") Shot(f, Opt(args, "--out"));
            Application.Run(f);
            return 0;
        }

        private static string Opt(string[] a, string name)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        // Straznik.exe --scan <folder> --out <raport.txt> [--save]
        // Kod wyjścia: 0 zielony, 1 żółty, 2 czerwony, 3 błąd.
        private static int ScanMode(string[] a)
        {
            string outFile = Opt(a, "--out");
            try
            {
                string root = Path.GetFullPath(a[1]).TrimEnd('\\');
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Nie ma folderu: " + root);
                string key = Sys.KeyFor(root, null);
                ScanResult r = Scanner.Scan(key, Path.GetFileName(root), root, null, CancellationToken.None);
                Scanner.Evaluate(r, Store.Load(key));
                if (a.Contains("--save")) Store.Save(r);
                if (outFile != null) File.WriteAllText(outFile, Scanner.Report(r), new UTF8Encoding(true));
                return (int)r.Level;
            }
            catch (Exception ex)
            {
                if (outFile != null) File.WriteAllText(outFile, "Błąd: " + ex.Message, new UTF8Encoding(true));
                return 3;
            }
        }

        private static int FirewallMode(string mode, string[] a)
        {
            try
            {
                if (a.Length < 2 || !Path.IsPathRooted(a[1])) return 3;
                if (mode == "--fw-block") Firewall.Block(a[1]); else Firewall.Unblock(a[1]);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Strażnik", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 3;
            }
        }

        // Zrzut własnego okna do pliku (do sprawdzania wyglądu i do README).
        private static void Shot(MainForm f, string path)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            DateTime limit = DateTime.Now.AddSeconds(30);
            t.Interval = 500;
            t.Tick += delegate
            {
                if (!f.Ready && DateTime.Now < limit) return;
                t.Stop();
                using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(path); }
                f.Close();
            };
            t.Start();
        }
    }

    // Testy bez uprawnień administratora i bez zmian w systemie.
    internal static class SelfTest
    {
        private static StringBuilder log;
        private static int failed;

        private static void Check(string name, bool ok)
        {
            log.AppendLine((ok ? "OK    " : "BŁĄD  ") + name);
            if (!ok) failed++;
        }

        public static int Run(string outFile)
        {
            log = new StringBuilder(); failed = 0;
            string dir = Path.Combine(Path.GetTempPath(), "straznik-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            string oldStore = Store.Dir;
            Store.Dir = Path.Combine(dir, "dane");
            try { Matching(); Encryption(); Scans(dir); Live(); Environment_(); }
            catch (Exception ex) { Check("wyjątek: " + ex, false); }
            finally { Store.Dir = oldStore; Directory.Delete(dir, true); }
            log.AppendLine(failed == 0 ? "WSZYSTKO OK" : "BŁĘDÓW: " + failed);
            if (outFile != null) File.WriteAllText(outFile, log.ToString(), new UTF8Encoding(true));
            return failed == 0 ? 0 : 1;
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
            int s = m.Feed(0, a, 7, h);                       // napis przecięty między dwoma kawałkami pliku
            m.Feed(s, a.Skip(7).ToArray(), a.Length - 7, h);
            m.Feed(0, u, u.Length, h);
            Check("napisy: ASCII na granicy kawałków", h[0]);
            Check("napisy: brak fałszywego trafienia", !h[1]);
            Check("napisy: UTF-16", h[2]);
        }

        private static void Encryption()
        {
            int bad = 0;
            for (int i = 0; i < 200; i++) if (!Enc(Random(255 * 1024, i))) bad++;
            Check("szyfrowanie: rozpoznane 200 z 200 losowych plików (chybione: " + bad + ")", bad == 0);
            StringBuilder t = new StringBuilder(); Random rnd = new Random(1);
            while (t.Length < 3000000) t.Append(rnd.Next(100000)).Append(" ala ma kota ").Append((char)rnd.Next('a', 'z'));
            MemoryStream ms = new MemoryStream();
            using (System.IO.Compression.DeflateStream d = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Optimal, true))
            { byte[] b = Encoding.UTF8.GetBytes(t.ToString()); d.Write(b, 0, b.Length); }
            Check("szyfrowanie: skompresowany plik nie jest mylony (" + ms.Length / 1024 + " KB)", !Enc(ms.ToArray()));
            byte[] png = Random(100000, 5); new byte[] { 0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10 }.CopyTo(png, 0);
            Check("szyfrowanie: znany format pominięty", !Enc(png));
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
            File.WriteAllText(Path.Combine(app, "app.exe"), "MZ zwykły program GetAsyncKeyState GetAdaptersAddresses");
            File.WriteAllText(Path.Combine(res, "main.js"), "console.log('machineguid')");
            ScanResult clean = Do(app, null);
            Check("skan: zwykła aplikacja jest zielona", clean.Level == Level.Zielony);
            Store.Save(clean);
            ScanResult back = Store.Load("test");
            Check("zapis: wczytany skan jest taki sam", back != null && back.Files.Count == clean.Files.Count
                && back.Files[0].Sha == clean.Files[0].Sha && back.Files[1].Hits.SequenceEqual(clean.Files[1].Hits));

            File.WriteAllBytes(Path.Combine(res, "cichy-modul.bin"), Random(255 * 1024, 7));
            ScanResult yellow = Do(app, back);
            Check("skan: sam zaszyfrowany plik daje żółty", yellow.Level == Level.Zolty);
            Check("zmiany: nowy zaszyfrowany plik zgłoszony", yellow.Changes.Any(c => c.Contains("cichy-modul.bin")));

            File.WriteAllBytes(Path.Combine(res, "native.node"), Encoding.Unicode.GetBytes("MachineGuid;root\\SecurityCenter2;SbieDll.dll;GetExtendedTcpTable"));
            Check("skan: zaszyfrowany plik + czytnik danych daje czerwony", Do(app, back).Level == Level.Czerwony);

            string app2 = Path.Combine(dir, "app2");
            Directory.CreateDirectory(app2);
            WriteAsar(Path.Combine(app2, "app.asar"), Random(100 * 1024, 9));
            ScanResult inner = Do(app2, null);
            Check("skan: zaszyfrowany plik schowany w app.asar", inner.Level == Level.Zolty && inner.Reasons.Any(x => x.Contains("ukryty.bin")));

            string app3 = Path.Combine(dir, "app3");
            Directory.CreateDirectory(app3);
            File.WriteAllBytes(Path.Combine(app3, "umber-finch.bin"), Random(20000, 3));
            Check("skan: nazwa umber-finch daje czerwony", Do(app3, null).Level == Level.Czerwony);

            string app4 = Path.Combine(dir, "app4");
            Directory.CreateDirectory(app4);
            File.WriteAllText(Path.Combine(app4, "web.js"), "var c={siftBeaconKey:'x'}");
            Check("skan: skrypt antyfraudowy daje żółty", Do(app4, null).Level == Level.Zolty);

            Check("klucz: ta sama aplikacja po aktualizacji",
                Sys.KeyFor(@"C:\A\app-1.2.3", @"C:\A\app-1.2.3\x.exe") == Sys.KeyFor(@"C:\A\app-1.3.0", @"C:\A\app-1.3.0\x.exe")
                && Sys.KeyFor(@"C:\Program Files\WindowsApps\Claude_20.1.0.0_x64__abc", null) == "pakiet:claude");
        }

        private static void WriteAsar(string path, byte[] payload)
        {
            string json = "{\"files\":{\"dir\":{\"files\":{\"ukryty.bin\":{\"size\":" + payload.Length + ",\"offset\":\"0\"}}}}}";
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
        private static byte[] Cat_(params byte[][] parts) { return parts.SelectMany(x => x).ToArray(); }

        private static void Live()
        {
            byte[] reg = Cat_(new byte[20], Z(""), Z("MachineGuid"), new byte[2]);
            LiveHit h = Parse(LiveSession.RegistryProvider, 7, reg);
            Check("na żywo: odczyt MachineGuid", h != null && h.Pid == 111 && h.Cat == Cat.Komputer);
            Check("na żywo: inna wartość pominięta", Parse(LiveSession.RegistryProvider, 7, Cat_(new byte[20], Z("k"), Z("Wallpaper"))) == null);
            Check("na żywo: ucięte dane nie psują programu", Parse(LiveSession.RegistryProvider, 7, new byte[22]) == null);
            byte[] wmi = Cat_(Z("{id}"), new byte[8], Z("Start IWbemServices::ExecQuery - root\\cimv2 : SELECT * FROM Win32_BIOS"), Z("PC"), Z("PC"), Z("u"), BitConverter.GetBytes(4321), new byte[8]);
            LiveHit w = Parse(LiveSession.WmiProvider, 11, wmi);
            Check("na żywo: zapytanie WMI z numerem procesu", w != null && w.Pid == 4321 && w.Signal == "WMI: Win32_BIOS");

            Dictionary<int, string> paths = new Dictionary<int, string> { { 1, @"C:\Apps\zly.exe" }, { 2, @"C:\Windows\System32\reg.exe" }, { 3, @"C:\Windows\System32\svchost.exe" } };
            LiveTracker t = new LiveTracker(delegate(int p) { string s; paths.TryGetValue(p, out s); return s; }, delegate(int p) { return p == 2 ? 1 : 0; }, @"C:\Windows");
            LiveRow r1 = t.Add(New(1, "a", Cat.Komputer)), rep = t.Add(New(1, "a", Cat.Komputer)), sys = t.Add(New(3, "a", Cat.Komputer)), r2 = t.Add(New(2, "b", Cat.Ochrona));
            Check("ocena: pojedynczy odczyt bez alarmu", r1 != null && !r1.Alarm);
            Check("ocena: powtórka i sam Windows pominięte", rep == null && sys == null);
            Check("ocena: reg.exe przypisany programowi, który go uruchomił", r2 != null && r2.Path == @"C:\Apps\zly.exe");
        }

        private static LiveHit New(int pid, string s, Cat c)
        {
            LiveHit h = new LiveHit(); h.When = DateTime.Now; h.Pid = pid; h.Signal = s; h.Cat = c; return h;
        }

        private static void Environment_()
        {
            List<AppEntry> l = Sys.Apps();
            Check("system: lista aplikacji (" + l.Count + ")", l.Count > 0 && l.Any(a => a.Pids.Count > 0));
            Check("system: ścieżka i rodzic własnego procesu", Sys.PathOf(System.Diagnostics.Process.GetCurrentProcess().Id) != null && Sys.ParentOf(System.Diagnostics.Process.GetCurrentProcess().Id) > 0);
            Firewall.Blocked();
            Check("system: odczyt reguł zapory", true);
        }
    }
}
