using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

namespace Straznik
{
    // The new look: what the screen "On duty" says, and whether a question can be answered on it.
    internal static class LookTest
    {
        [DllImport("user32.dll")]
        private static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")]
        private static extern void mouse_event(uint flags, int x, int y, uint data, IntPtr extra);

        private static SensorAsk Ask(string app, bool camera) { SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = app; a.Use.Camera = camera; a.Frozen = true; a.Pids = new List<int>(); a.Asked = DateTime.Now; return a; }

        public static void Judge(Checks t)
        {
            Look.Broken = false;
            using (MainForm f = new MainForm("--shot"))
            {
                t.Check("look: the new window can be drawn here", !Look.Broken && f.Drawn != null && f.Drawn.Tab == -1);
                if (f.Drawn == null) return;
                t.Check("look: every older page is in the header", f.Drawn.All.OrderBy(x => x).SequenceEqual(Enumerable.Range(0, 8)));
                Sheet.Press(f, L.T("Settings")); int one = f.Drawn.Tab; Sheet.Press(f, L.T("Windows protection")); int two = f.Drawn.Tab; Sheet.Press(f, L.T("On duty"));
                t.Check("look: the header opens them", one == 7 && two == 3 && f.Drawn.Tab == -1);

                f.Pretend("off"); DutyScene s = f.Now();
                t.Check("look: nothing is called quiet while protection is off", s.Mood == Mood.Off && !s.Open && s.Choices.Count == 1 && s.Choices[0].Text == L.T("Turn on protection"));
                f.Pretend("calm"); s = f.Now();
                t.Check("look: all quiet", s.Mood == Mood.Calm && s.Held == Held.Camera && !s.Open && s.Choices.Count == 0 && s.Guarded.Count == 4 && s.Today.Count == 1);
                f.Pretend("camera"); s = f.Now();
                t.Check("look: somebody asks for the camera", s.Mood == Mood.Ask && s.Held == Held.Camera && !s.Open && s.Today.Count == 2);
                f.Pretend("uses"); s = f.Now();
                t.Check("look: the paw is lifted only while the camera is in use", s.Mood == Mood.Calm && s.Held == Held.Camera && s.Open);
                f.Pretend("frozen"); s = f.Now();
                t.Check("look: a stopped program comes first", s.Mood == Mood.Alarm && s.Held == Held.Program && s.Name == "backup.exe" && s.Choices[0].Text == L.T("End program") && s.Choices.All(c => !c.First));

                List<string> said = new List<string>(); f.Answered = delegate(SensorAsk x, bool allow) { said.Add(x.Name + " " + allow); x.State = allow ? AskState.Allowed : AskState.Denied; };
                Look.Broken = true;
                try
                {
                    Form q = f.Question(Ask(@"C:\x\one.exe", true)); bool plain = !q.Controls.OfType<ElementHost>().Any(); System.Threading.Thread.Sleep(750);
                    bool pressed = Sheet.Press(q, L.T("Allow this time")); q.Close();
                    t.Check("look: where drawing does not work, the question is asked in a plain window", plain && pressed && said.SequenceEqual(new string[] { "one.exe True" }));
                }
                finally { Look.Broken = false; }
            }
            bool was = Look.Cat; Look.Cat = false; bool off = !Look.Cat; Look.Cat = true; t.Check("look: the cat can be hidden and comes back", off && Look.Cat); Look.Cat = was;
        }

        private static void Pump(int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { Application.DoEvents(); System.Threading.Thread.Sleep(5); } }
        private static void Click(double x, double y) { SetCursorPos((int)x, (int)y); Pump(60); mouse_event(2, 0, 0, 0, IntPtr.Zero); mouse_event(4, 0, 0, 0, IntPtr.Zero); Pump(200); }
        private static void Click(Form f, string text)
        {
            ButtonBase b = Sheet.Find(f, text); System.Windows.Point p = b.PointToScreen(new System.Windows.Point(b.ActualWidth / 2, b.ActualHeight / 2)); Click(p.X, p.Y);
        }
        private static long Memory() { using (Process p = Process.GetCurrentProcess()) return p.PrivateMemorySize64 / 1048576; }

        // Whether a click and a key arrive at all: some test machines have no working mouse.
        private static bool Hands()
        {
            int clicks = 0, keys = 0;
            using (Form f = new Form())
            {
                Button b = new Button(); b.Dock = DockStyle.Fill; b.MouseDown += delegate { clicks++; }; b.KeyDown += delegate { keys++; }; f.Controls.Add(b); f.TopMost = true; f.StartPosition = FormStartPosition.Manual; f.Location = new System.Drawing.Point(40, 40);
                f.Show(); f.Activate(); Pump(500); Click(f.Left + 100, f.Top + 100); SendKeys.SendWait("x"); Pump(300);
            }
            return clicks > 0 && keys > 0;
        }

        // With the real keyboard and mouse, so only for a computer that nobody is using.
        public static void Run(Checks t)
        {
            List<string> said = new List<string>();
            using (MainForm f = new MainForm("--tray"))                // like after the start of Windows: nothing is drawn until it is needed
            {
                f.Answered = delegate(SensorAsk x, bool allow) { said.Add(x.Name + " " + allow); x.State = allow ? AskState.Allowed : AskState.Denied; };
                long before = Memory(); Stopwatch w = Stopwatch.StartNew(); Form q = f.Question(Ask(@"C:\x\one.exe", true)); long built = w.ElapsedMilliseconds; Application.DoEvents();
                t.Info("the first question: built in " + built + " ms, on the screen after " + w.ElapsedMilliseconds + " ms, memory " + before + " MB before, " + Memory() + " MB after");
                t.Check("window: the first question is drawn, and soon", !Look.Broken && f.Drawn == null && q.Controls.OfType<ElementHost>().Any() && w.ElapsedMilliseconds < 10000);
                bool hands = Hands(); if (!hands) t.Info("the keyboard and mouse do not work on this machine, so only the drawing is tested");
                if (hands) Click(q.Left + 60, q.Top + 60); Pump(900); if (hands) SendKeys.SendWait("{ENTER}"); Pump(300);
                if (hands) t.Check("window: Enter means no", said.SequenceEqual(new string[] { "one.exe False" })); q.Close(); said.Clear();

                w.Restart(); q = f.Question(Ask(@"C:\x\two.exe", false)); Application.DoEvents(); t.Info("the next question: on the screen after " + w.ElapsedMilliseconds + " ms");
                if (!hands) { q.Close(); return; }
                Click(q, L.T("Allow this time")); int early = said.Count; Pump(900); Click(q, L.T("Allow this time")); q.Close();
                t.Check("window: the mouse answers, but not right after the question appears", early == 0 && said.SequenceEqual(new string[] { "two.exe True" }));

                Incident i = MainForm.Thief(); q = f.Ask(i); Pump(900); Click(q.Left + 60, q.Top + 60); SendKeys.SendWait("{ENTER}"); Pump(300);
                t.Check("window: Enter does not end a stopped program", q.Visible && i.Frozen);
                SendKeys.SendWait("{TAB}"); Pump(200); SendKeys.SendWait("{TAB}"); Pump(200); SendKeys.SendWait("{ENTER}"); Pump(300);
                t.Check("window: the keyboard alone is enough to answer", !q.Visible && i.Frozen); q.Close();
            }
            using (Form f = new Form())
            using (Duty d = new Duty(new Duty.Place[] { new Duty.Place("Apps", 0) }, delegate { return "Apps"; }, delegate { }, false))
            {
                f.ClientSize = new System.Drawing.Size(1000, 660); d.Host.Dock = DockStyle.Fill; f.Controls.Add(d.Host); f.Show(); f.Activate();
                DutyScene s = new DutyScene(); s.Mood = Mood.Calm; s.Held = Held.Camera; s.Head = "All quiet"; d.Show(s); Pump(2000); Click(f.Left + 60, f.Top + 90);
                TimeSpan used = Process.GetCurrentProcess().TotalProcessorTime; long at = Stopwatch.GetTimestamp(); long end = at + 13 * Stopwatch.Frequency;
                while (Stopwatch.GetTimestamp() < end) { Application.DoEvents(); System.Threading.Thread.Sleep(15); }
                double cpu = (Process.GetCurrentProcess().TotalProcessorTime - used).TotalMilliseconds / 130;
                t.Info("the open window: " + cpu.ToString("0.0") + "% of one core, in front: " + (Form.ActiveForm == f) + ", memory " + Memory() + " MB");
                t.Check("window: the cat costs next to nothing", cpu < 15);
            }
        }
    }
}
