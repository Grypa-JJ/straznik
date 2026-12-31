using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Straznik
{
    // The protection against commands from web pages tried the whole way, with the real Run window of Windows. It uses the clipboard and the keyboard,
    // so it is only for a computer that nobody is using. The command in it looks like a trick, but only writes a file.
    internal static class LureRun
    {
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);

        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        private static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);
        [DllImport("user32.dll")]
        private static extern void keybd_event(byte key, byte scan, uint flags, IntPtr extra);

        // Plays a browser: a window with a button that puts a text on the clipboard, like a page does, with the address of the page.
        public static int Copy(string file, string beat)
        {
            Thread th = new Thread(delegate()
            {
                Form f = new Form(); f.Text = "page"; f.StartPosition = FormStartPosition.Manual; f.Bounds = new System.Drawing.Rectangle(0, 0, 300, 200); f.TopMost = true;
                Button b = new Button(); b.Text = "Verify"; b.Dock = DockStyle.Fill; f.Controls.Add(b);
                b.Click += delegate
                {
                    DataObject d = new DataObject(); d.SetData(DataFormats.UnicodeText, true, File.ReadAllText(file));
                    d.SetData("Chromium internal source URL", false, new MemoryStream(Encoding.UTF8.GetBytes("https://example.invalid/check")));
                    Clipboard.SetDataObject(d, true, 10, 100); File.WriteAllText(beat, "1");
                };
                System.Windows.Forms.Timer late = new System.Windows.Forms.Timer(); late.Interval = 3000; late.Tick += delegate { late.Stop(); if (!File.Exists(beat)) b.PerformClick(); };       // where the mouse does not work
                f.Shown += delegate { File.WriteAllText(beat + ".shown", "1"); late.Start(); };
                System.Windows.Forms.Timer x = new System.Windows.Forms.Timer(); x.Interval = 60000; x.Tick += delegate { f.Close(); }; x.Start();
                Application.Run(f);
            });
            th.SetApartmentState(ApartmentState.STA); th.Start(); th.Join();
            return 0;
        }

        private static void Click(int x, int y) { SetCursorPos(x, y); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); }
        private static void Must(bool ok, string what) { if (!ok) throw new InvalidOperationException(what); }          // without this the rest of the test makes no sense
        private static string Front() { StringBuilder s = new StringBuilder(100); GetClassNameW(GetForegroundWindow(), s, s.Capacity); return s.ToString(); }
        private static bool Wait(int ms, Func<bool> done) { Stopwatch w = Stopwatch.StartNew(); while (!done()) { if (w.ElapsedMilliseconds > ms) return false; Thread.Sleep(20); } return true; }
        private static string Clip() { for (int i = 0; i < 20; i++) try { return Clipboard.ContainsText() ? Clipboard.GetText() : ""; } catch (ExternalException) { Thread.Sleep(50); } return "?"; }
        private static bool Open()
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")); shell.FileRun();          // the same window as Windows+R
            if (Wait(8000, delegate { return Front() == "#32770"; })) return true;
            keybd_event(0x5B, 0, 0, IntPtr.Zero); keybd_event(0x52, 0, 0, IntPtr.Zero); keybd_event(0x52, 0, 2, IntPtr.Zero); keybd_event(0x5B, 0, 2, IntPtr.Zero);
            return Wait(5000, delegate { return Front() == "#32770"; });
        }
        private static void Close(string windowClass) { if (Front() == windowClass) PostMessageW(GetForegroundWindow(), 0x0010, IntPtr.Zero, IntPtr.Zero); Wait(3000, delegate { return Front() != windowClass; }); }
        private static void Paste() { SendKeys.SendWait("^v"); Thread.Sleep(300); SendKeys.SendWait("{ENTER}"); }

        public static void Run(Checks t, string dir)
        {
            string web = Path.Combine(dir, "web", "chrome.exe"); Directory.CreateDirectory(Path.GetDirectoryName(web)); File.Copy(Application.ExecutablePath, web);
            string harmless = LureTest.Spell("{P} -w {H} -c \"Set-Content '{0}' 1; Start-Sleep 15\" # I am not a {O}"); int n = 0, told = 0; string beat = null, text = null;
            List<Caught> asked = new List<Caught>(); List<Process> mine = new List<Process>();
            Action<string> page = delegate(string s)
            {
                n++; beat = Path.Combine(dir, "b" + n); text = s.Replace("{0}", beat); string f = Path.Combine(dir, "t" + n), copied = f + "c";
                foreach (Process old in mine) try { old.Kill(); } catch (InvalidOperationException) { }
                mine.Clear(); lock (asked) asked.Clear(); told = 0; File.WriteAllText(f, text); mine.Add(Decoy.Start(web, f, copied, "clip"));
                Must(Wait(10000, delegate { return File.Exists(copied + ".shown"); }), "the page did not open"); Thread.Sleep(300); Click(150, 120);
                Must(Wait(5000, delegate { return File.Exists(copied); }), "the page did not copy"); Thread.Sleep(400);
            };
            Func<Process> start = delegate { ProcessStartInfo si = new ProcessStartInfo(LureTest.Spell("{P}.exe"), text.Substring(10)); si.UseShellExecute = false; Process s = Process.Start(si); mine.Add(s); return s; };
            Func<int> count = delegate { lock (asked) return asked.Count; };
            Func<Process, Caught> about = delegate(Process s) { Caught hit = null; Wait(3000, delegate { lock (asked) hit = asked.Find(c => c.Pid == s.Id); return hit != null; }); return hit; };
            try
            {
                using (LureGuard g = new LureGuard())
                {
                    g.Ask = delegate(Caught c) { lock (asked) asked.Add(c); }; g.Tell = delegate { Interlocked.Increment(ref told); }; g.Start();

                    page(harmless);
                    t.Check("lure: copying alone changes nothing", count() == 0 && Clip() == text);
                    Must(Open(), "the Run window did not open, in front: " + Front()); Paste();
                    t.Check("lure: the command is gone before it can be pasted into the Run window", Wait(2000, delegate { return count() == 1; }) && asked[0].Taken && asked[0].Pid == 0 && asked[0].What.Level == 2 && Clip() == "");
                    t.Check("lure: the browser and the page are named", count() == 1 && Path.GetFileName(asked[0].From) == "chrome.exe" && asked[0].Site == "example.invalid");
                    TimeSpan used = Process.GetCurrentProcess().TotalProcessorTime;
                    t.Check("lure: nothing was started", !Wait(4000, delegate { return File.Exists(beat); }));
                    t.Info("processor while watching for the command: " + ((Process.GetCurrentProcess().TotalProcessorTime - used).TotalMilliseconds / 40).ToString("0.0") + "% of one core");
                    Close("#32770");

                    page(harmless); Process.Start("explorer.exe", "\"" + dir + "\"");
                    t.Check("lure: the same for the address bar of a folder", Wait(10000, delegate { return Front() == "CabinetWClass"; }) && Wait(2000, delegate { return count() == 1; }) && Clip() == "");
                    Close("CabinetWClass");

                    if (count() == 1) g.Allow(asked[0]);
                    t.Check("lure: a trusted command comes back", Wait(3000, delegate { return Clip() == text; }));
                    t.Check("lure: and is not asked about again", Open() && !Wait(1000, delegate { return count() > 1; }) && Clip() == text);
                    Close("#32770");

                    page(harmless); Process p = start(); Caught run = about(p);
                    t.Check("lure: a command that was started anyway is paused", run != null && run.Frozen);
                    t.Check("lure: before it does anything", !Wait(3000, delegate { return File.Exists(beat); }) && !p.HasExited);
                    t.Info("questions: " + count() + ", ended: " + p.HasExited + ", wrote: " + File.Exists(beat));
                    if (run != null) LureGuard.Deny(run);
                    t.Check("lure: a refused command ends without having done anything", p.WaitForExit(3000) && !File.Exists(beat));

                    page(harmless); p = start(); run = about(p);
                    if (run != null) g.Allow(run);
                    t.Check("lure: an allowed command goes on", run != null && Wait(10000, delegate { return File.Exists(beat); }));

                    page(LureTest.Spell("{R} https://example.invalid/install.ps1 | {X}")); mine.Add(Process.Start("cmd.exe", "/k title x"));
                    t.Check("lure: for the instructions of an installer there is only a notice", Wait(5000, delegate { return told == 1; }) && count() == 0 && Clip() == text);
                    t.Info("in front: " + Front() + ", notices: " + told + ", questions: " + count());
                }
                page(harmless); bool open = Open(); Thread.Sleep(300); Paste();
                t.Check("lure: without Straznik the same command runs", open && Wait(15000, delegate { return File.Exists(beat); }));
            }
            finally
            {
                foreach (Process x in mine) try { x.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
                Thread.Sleep(300); try { Clipboard.Clear(); } catch (ExternalException) { }
            }
        }
    }
}
