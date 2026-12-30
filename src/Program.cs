using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Straznik")]
[assembly: AssemblyProduct("Straznik")]
[assembly: AssemblyVersion("0.2.0.0")]
[assembly: AssemblyFileVersion("0.2.0.0")]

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
                case "--admintest": return AdminTest.Run(Opt(args, "--out"));
                case "--decoy": return Decoy.Run(args);
                case "--fw-block":
                case "--fw-unblock": return FirewallMode(mode, args);
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            MainForm f = new MainForm(mode);
            if (mode == "--shot") Shot(f, Opt(args, "--out"), Opt(args, "--tab"));
            Application.Run(f);
            return 0;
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
                if (mode == "--fw-block") Firewall.Block(a[1]); else Firewall.Unblock(a[1]);
                return 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show(ex.Message, "Straznik", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return 3;
            }
        }

        // Saves a picture of its own window, to check the layout.
        private static void Shot(MainForm f, string path, string tab)
        {
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
            DateTime limit = DateTime.Now.AddSeconds(30);
            t.Interval = 500;
            t.Tick += delegate
            {
                if (!f.Ready && DateTime.Now < limit) return;
                t.Stop();
                if (tab != null) f.SelectTab(int.Parse(tab));
                f.Refresh();
                using (Bitmap b = new Bitmap(f.Width, f.Height)) { f.DrawToBitmap(b, new Rectangle(0, 0, f.Width, f.Height)); b.Save(path); }
                f.Close();
            };
            t.Start();
        }
    }
}
