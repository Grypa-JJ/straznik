using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: System.Runtime.InteropServices.DefaultDllImportSearchPaths(System.Runtime.InteropServices.DllImportSearchPath.System32)]
[assembly: AssemblyTitle("Straznik")]
[assembly: AssemblyProduct("Straznik")]
[assembly: AssemblyVersion("0.4.0.0")]
[assembly: AssemblyFileVersion("0.4.0.0")]

namespace Straznik
{
    internal static class Program
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        private static extern bool SetDefaultDllDirectories(uint flags);

        [STAThread]
        private static int Main(string[] args)
        {
            // Take DLLs only from Windows. Otherwise one left next to Straznik in Downloads would run together with it, during the installation with administrator rights.
            SetDefaultDllDirectories(0x800);
            // Without this .NET refuses paths longer than 260 characters, and a thief could live there.
            AppContext.SetSwitch("Switch.System.IO.UseLegacyPathHandling", false); AppContext.SetSwitch("Switch.System.IO.BlockLongPaths", false);
            AppContext.SetSwitch("Switch.System.Windows.Input.Stylus.DisableStylusAndTouchSupport", true);      // touch still works as a mouse, and one part of Windows less is loaded
            string mode = args.Length > 0 ? args[0] : "";
            switch (mode)
            {
                case "--scan": return ScanMode(args);
                case "--selftest": return SelfTest.Run(Opt(args, "--out"));
                case "--admintest": return AdminTest.Run(Opt(args, "--out"), Opt(args, "--part"));
                case "--decoy": return Decoy.Run(args);
                case "--record": { int n; return Recorder.Run(Opt(args, "--out"), Opt(args, "--stop"), int.TryParse(Opt(args, "--seconds"), out n) ? n : 3600); }
                case "--install": return InstallMode(args.Length > 1 ? args[1] : null);
                case "--uninstall": return UninstallMode(args.Contains("--quiet"));
                case "--fw-block":
                case "--fw-unblock": return FirewallMode(mode, args);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            L.LoadSaved();
            if (mode != "--shot" && !OnlyOne(mode)) return 0;
            // After a crash. A microphone that was turned off stays off even after a restart of Windows.
            try { if (!Sys.IsAdmin() || mode.Length == 0) MicCover.Recover(); if (!Sys.IsAdmin()) Devices.Recover(); }
            catch (System.Runtime.InteropServices.COMException) { } catch (UnauthorizedAccessException) { } catch (IOException) { }
            size = Opt(args, "--size");
            MainForm f = new MainForm(mode);
            if (mode == "--shot" && Opt(args, "--tab") == "review")
            {
                if (Opt(args, "--lang") != null) L.Load(Opt(args, "--lang"));
                Form r = f.ReviewWindow(new System.Collections.Generic.Dictionary<string, int> { { @"C:\Users\x\AppData\Local\Programs\backup\backup.exe", 4 }, { @"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", 1 } });
                Shot(r, Opt(args, "--out"), null); Application.Run(r); return 0;
            }
            if (mode == "--shot" && Opt(args, "--tab") == "welcome")
            {
                if (Opt(args, "--lang") != null) L.Load(Opt(args, "--lang"));
                Form r = f.WelcomeWindow(); Shot(r, Opt(args, "--out"), null); Application.Run(r); return 0;
            }
            if (mode == "--shot" && Opt(args, "--tab") == "problem")
            {
                if (Opt(args, "--lang") != null) L.Load(Opt(args, "--lang"));
                Form r = f.ProblemWindow(); Shot(r, Opt(args, "--out"), null); Application.Run(r); return 0;
            }
            if (mode == "--shot" && Opt(args, "--tab") == "lure")
            {
                if (Opt(args, "--lang") != null) L.Load(Opt(args, "--lang"));
                Caught c = new Caught(); c.Text = LureTest.Spell("{P} -w {H} -c \"{R} {U} | {X}\"                                        # I am not a {O} - Verification ID: 4412"); c.What = Lure.Judge(c.Text);
                c.From = @"C:\x\chrome.exe"; c.Site = "example.invalid"; c.Taken = true;
                Form r = f.LureQuestion(c); Shot(r, Opt(args, "--out"), null); Application.Run(r); return 0;
            }
            if (mode == "--shot" && (Opt(args, "--tab") ?? "").StartsWith("ask-"))
            {
                if (Opt(args, "--lang") != null) L.Load(Opt(args, "--lang"));
                SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = @"C:\x\Meeting.exe"; a.Use.Camera = Opt(args, "--tab") == "ask-camera"; a.Frozen = true; a.Asked = DateTime.Now; a.Pids = new System.Collections.Generic.List<int>();
                Form r = Opt(args, "--tab") == "ask-frozen" ? f.Ask(MainForm.Thief()) : f.Question(a); Shot(r, Opt(args, "--out"), null); Application.Run(r); return 0;
            }
            if (mode == "--shot") { if (Opt(args, "--lang") != null) { L.Load(Opt(args, "--lang")); f.Dispose(); f = new MainForm(mode); } Shot(f, Opt(args, "--out"), Opt(args, "--tab")); }
            Application.Run(f);
            return 0;
        }

        // Returns false when another copy is running or was started instead of this one.
        private static bool OnlyOne(string mode)
        {
            if (mode.Length == 0 && Single.Exists()) { Single.ShowOther(); return false; }
            if (mode.Length == 0 && Setup.RunningInstalled && !Sys.IsAdmin() && Setup.StartTask())
            {
                for (int i = 0; i < 50 && !Single.Exists(); i++) Thread.Sleep(200);      // the task starts it with administrator rights and without a window
                Thread.Sleep(1500);
                Single.ShowOther();
                return false;
            }
            if (Single.Take(mode.Length == 0 ? 0 : 8000)) return true;                   // after a restart as administrator the old copy needs a moment to close
            Single.ShowOther();
            return false;
        }

        // account: who asked. Windows can run this as somebody else, when a password of an administrator was given.
        // Protection would then start only when that other person signs in, and nobody would notice.
        public static int InstallMode(string account)
        {
            try
            {
                if (account != null && account != Setup.Me)
                {
                    L.LoadSaved();
                    MessageBox.Show(L.F("Straznik protects the account it is installed from, and that account needs administrator rights. You confirmed with another account ({0}), so nothing was installed.", Environment.UserName), "Straznik", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return 4;
                }
                Setup.Install(); return 0;
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "Straznik", MessageBoxButtons.OK, MessageBoxIcon.Error); return 3; }
        }

        private static int UninstallMode(bool quiet)
        {
            L.LoadSaved();
            try
            {
                if (!quiet && MessageBox.Show(L.T("Uninstall Straznik?\n\nThis removes the program, its reports and settings, the decoy files and all internet blocks added by Straznik. The camera and microphone go back to normal."), "Straznik",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return 1;
                if (!Sys.IsAdmin())
                {
                    if (!Setup.SafeToElevate()) return 1;
                    System.Diagnostics.ProcessStartInfo si = new System.Diagnostics.ProcessStartInfo(Application.ExecutablePath, "--uninstall --quiet"); si.UseShellExecute = true; si.Verb = "runas";
                    System.Diagnostics.Process.Start(si).Dispose();
                    return 0;
                }
                Setup.Remove();
                return 0;
            }
            catch (System.ComponentModel.Win32Exception ex) { return ex.NativeErrorCode == 1223 ? 1 : 3; }
        }

        private static string Opt(string[] a, string name)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : null;
        }

        // Straznik.exe --scan <folder> --out <report.txt> [--save]
        // Exit code: 0 green, 1 yellow, 2 red, 3 error.
        private static int ScanMode(string[] a)
        {
            string outFile = Opt(a, "--out");
            try
            {
                string root = Path.GetFullPath(a[1]).TrimEnd('\\');
                if (!Directory.Exists(root)) throw new DirectoryNotFoundException("Folder not found: " + root);
                string key = Sys.KeyFor(root, null);
                ScanResult r = Scanner.Scan(key, Path.GetFileName(root), root, null, CancellationToken.None);
                Scanner.Evaluate(r, Store.Load(key));
                if (a.Contains("--save")) Store.Save(r);
                if (outFile != null) File.WriteAllText(outFile, Scanner.Report(r), new UTF8Encoding(true));
                return (int)r.Level;
            }
            catch (Exception ex)
            {
                if (outFile != null) File.WriteAllText(outFile, "Error: " + ex.Message, new UTF8Encoding(true));
                return 3;
            }
        }

        private static int FirewallMode(string mode, string[] a)
        {
            try
            {
                if (a.Length < 2 || !Path.IsPathRooted(a[1])) return 3;
                if (mode == "--fw-block") { Firewall.Block(a[1]); if (a.Length > 2 && a[2].Length > 0) Firewall.Keep(a[2], a[1]); } else Firewall.Unblock(a[1]);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Straznik", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 3;
            }
        }

        // Saves a picture of its own window, to check the layout.
        private static string size;
        private static void Shot(Form f, string path, string tab)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            DateTime limit = DateTime.Now.AddSeconds(30);
            t.Interval = 900;           // a question refuses to close right after it appears
            t.Tick += delegate
            {
                MainForm m = f as MainForm;
                int page; bool real = tab == null || int.TryParse(tab, out page);
                if (m != null && real && !m.Ready && DateTime.Now < limit) return;
                t.Stop();
                if (m != null && tab != null) if (real) m.SelectTab(int.Parse(tab)); else m.Pretend(tab);       // --tab 0..7, or off, calm, camera, uses, frozen, or the name of a page
                if (size != null) { string[] wh = size.Split('x'); f.ClientSize = new Size(int.Parse(wh[0]), int.Parse(wh[1])); Application.DoEvents(); }      // --size 800x480
                f.Refresh();
                using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); using (Graphics g = Graphics.FromImage(b)) Sheet.Paint(f, g, f.Location); b.Save(path); }
                f.Close();
            };
            t.Start();
        }
    }
}
