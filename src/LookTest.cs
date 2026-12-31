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

                Pages(t, f);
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

        // Only looks and chooses. The buttons on the pages change the computer, so they are not pressed here.
        private static void Pages(Checks t, MainForm f)
        {
            List<string> bad = new List<string>();
            foreach (string name in MainForm.PageNames) { f.Pretend(name); if (Look.Broken || f.PageOf(f.Drawn.Tab).Items.Count == 0 || List(f.Drawn.Host).Items.Count == 0) bad.Add(name); }
            t.Check("pages: every page is drawn and has something on it " + string.Join(", ", bad.ToArray()), bad.Count == 0);

            f.Pretend("apps"); Page p = f.PageOf(0); System.Windows.Controls.ListBox list = List(f.Drawn.Host);
            t.Check("pages: running apps come first, and the card says what is worth checking first", p.Items.Count == 8 && p.Items[0].Header != null && p.Items[4].Header != null && p.Items.Count(i => i.Header != null) == 2 && p.Detail.Title == "Assistant" && p.Detail.Facts[0].Tone == Tone.Doubt && p.Detail.Facts.Any(x => x.What.Contains("1.5")) && p.Detail.Facts.Any(x => x.What.Contains("git.exe")));
            list.SelectedIndex = 1; bool other = f.PageOf(0).Detail.Title == "Meeting"; object was = list.ItemsSource; f.Drawn.Show(0, f.PageOf(0));
            t.Check("pages: another app can be chosen, and nothing is drawn again without a reason", other && list.ItemsSource == was && ((Item)list.SelectedItem).Title == "Meeting");
            p.Filters[2].Do(); Page less = f.PageOf(0); p.Filters[0].Do(); t.Check("pages: the filter shows only running apps", less.Items.Count == 4 && less.Filters[2].On && less.Filters.Count(o => o.On) == 1 && f.PageOf(0).Items.Count == 8);

            f.Pretend("events"); p = f.PageOf(1);
            t.Check("pages: the newest event comes first and says what to do", p.Items.Count == 3 && p.Items[0].Title == "backup.exe" && p.Items[0].Tone == Tone.Bad && p.Detail.Choices[0].Text == L.T("End program") && p.Detail.Choices[0].Main && p.Cards.Count(o => o.On) == 1);
            p.Pick(p.Items[1].Key); t.Check("pages: a plain note offers nothing to end or to trust", f.PageOf(1).Detail.Title == "Notes" && f.PageOf(1).Detail.Choices.Count == 0);
            f.Pretend("permissions"); p = f.PageOf(2); t.Check("pages: doubts come first among permissions", p.Items.Count == 5 && p.Items.Take(2).All(i => i.Tone == Tone.Doubt) && p.Items.Skip(2).All(i => i.Tone != Tone.Doubt) && p.Detail.Title == "Assistant");
            f.Pretend("blocked"); p = f.PageOf(6); t.Check("pages: a block is one row for a folder, because it is undone for the whole folder", p.Items.Count == 1 && p.Items[0].Title.Contains("Update.exe") && p.Items[0].Choices.Count == 1);
            f.Pretend("sensors"); p = f.PageOf(4); t.Check("pages: only a use that is still going on can be answered", p.Items.Count == 3 && p.Items[0].Choices.Count == 2 && p.Items[1].Choices.Count == 0 && p.Items[2].Choices.Count == 1 && p.Cards.Count(o => o.On) == 1);
            f.Pretend("windows"); p = f.PageOf(3); t.Check("pages: what is turned off in Windows can be turned on", p.Items.Any(i => i.Tone == Tone.Doubt && i.Choices.Any(c => c.Text == L.T("Turn on"))));

            List<AppEntry> many = new List<AppEntry>(); for (int i = 0; i < 1500; i++) { AppEntry a = new AppEntry(); a.Key = a.Name = "App " + i; a.Root = @"C:\Apps\" + i; many.Add(a); }
            f.Pretend("apps"); f.Many(many); Stopwatch w = Stopwatch.StartNew(); for (int i = 0; i < 5; i++) f.Drawn.Show(0, f.PageOf(0)); t.Info("a page with 1500 apps: " + w.ElapsedMilliseconds / 5 + " ms every two seconds"); t.Check("pages: a long list does not slow the window down", list.Items.Count == 1500 && w.ElapsedMilliseconds < 1500);

            using (Form q = f.WelcomeWindow())
            {
                IntPtr h = q.Handle; bool one = Sheet.Find(q, L.T("Next")) != null && Sheet.Find(q, L.T("Back")) == null; Sheet.Press(q, L.T("Next")); Application.DoEvents(); bool two = Sheet.Find(q, L.T("Back")) != null; Sheet.Press(q, L.T("Next")); Application.DoEvents();
                t.Check("windows: the welcome has three steps", h != IntPtr.Zero && one && two && Sheet.Find(q, L.T("Start")) != null && q.Controls.Count == 1);
            }
            using (Form q = f.ReviewWindow(new Dictionary<string, int> { { @"C:\x\gone.exe", 4 }, { Environment.SystemDirectory + @"\WindowsPowerShell\v1.0\powershell.exe", 1 } }))
            {
                List<System.Windows.Controls.CheckBox> ticks = q.Controls.OfType<ElementHost>().SelectMany(h => Sheet.Below(h.Child)).OfType<System.Windows.Controls.CheckBox>().ToList();
                t.Check("windows: after the week, a program that runs scripts cannot be trusted", ticks.Count == 2 && ticks.All(c => !c.IsEnabled) && Sheet.Find(q, L.T("Freeze from now on")) != null);
            }
            using (Form q = f.ProblemWindow())
            {
                System.Windows.Controls.TextBox box = q.Controls.OfType<ElementHost>().SelectMany(h => Sheet.Below(h.Child)).OfType<System.Windows.Controls.TextBox>().First();
                t.Check("windows: the description of a problem can be edited and names nobody", !box.IsReadOnly && box.Text.Contains("Windows") && box.Text.IndexOf(Environment.UserName, StringComparison.OrdinalIgnoreCase) < 0);
            }
        }

        private static System.Windows.Controls.ListBox List(Control h) { return Sheet.Below(((ElementHost)h).Child).OfType<System.Windows.Controls.ListBox>().First(); }
        private static IEnumerable<System.Windows.DependencyObject> Seen(System.Windows.DependencyObject d)
        {
            for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(d); i++) { System.Windows.DependencyObject c = System.Windows.Media.VisualTreeHelper.GetChild(d, i); yield return c; foreach (System.Windows.DependencyObject x in Seen(c)) yield return x; }
        }
        private static void Click(System.Windows.FrameworkElement e) { System.Windows.Point p = e.PointToScreen(new System.Windows.Point(Math.Min(40, e.ActualWidth / 2), e.ActualHeight / 2)); Click(p.X, p.Y); }
        private static ButtonBase In(System.Windows.Controls.ListBox l, string text) { return Seen(l).OfType<ButtonBase>().FirstOrDefault(b => b.Content as string == text); }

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
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromHwnd(IntPtr.Zero)) t.Info("scaling of the screen: " + (g.DpiX / 0.96).ToString("0") + "%, size " + Screen.PrimaryScreen.Bounds.Width + "x" + Screen.PrimaryScreen.Bounds.Height);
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
            RunPages(t);
            string was = L.Current; try { Fits(t, "en"); Fits(t, "pl"); } finally { L.Load(was); }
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

        // Texts that did not get enough room, and texts below or beside the window. What can be scrolled to is not cut.
        private static IEnumerable<string> Cut(System.Windows.UIElement root)
        {
            root.UpdateLayout(); System.Windows.Size all = root.RenderSize;
            foreach (System.Windows.Controls.TextBlock x in Seen(root).OfType<System.Windows.Controls.TextBlock>().Where(b => b.IsVisible && b.Text.Length > 0))
            {
                System.Windows.DependencyObject up = x; while (up != null && up != root && !(up is System.Windows.Controls.ScrollContentPresenter)) up = System.Windows.Media.VisualTreeHelper.GetParent(up);
                System.Windows.Rect at = x.TransformToAncestor(root).TransformBounds(new System.Windows.Rect(x.RenderSize));
                if (System.Windows.Controls.Primitives.LayoutInformation.GetLayoutClip(x) != null || at.Right > all.Width + 1 || up == root && at.Bottom > all.Height + 1) yield return x.Text.Substring(0, Math.Min(30, x.Text.Length));
            }
        }

        private static void Fits(Checks t, string language)
        {
            L.Load(language); List<string> cut = new List<string>(); double scale; int seen = 0; bool squeezed;
            using (Form f = new Form())
            using (MainForm m = new MainForm("--shot"))
            {
                using (System.Drawing.Graphics g = f.CreateGraphics()) scale = g.DpiX / 96;
                ElementHost h = (ElementHost)m.Drawn.Host; h.Dock = DockStyle.Fill; f.Controls.Add(h); f.Show();
                foreach (System.Drawing.Size size in new System.Drawing.Size[] { new System.Drawing.Size(1000, 660), new System.Drawing.Size(764, 501) })
                {
                    f.ClientSize = new System.Drawing.Size((int)(size.Width * scale), (int)(size.Height * scale));
                    foreach (string name in MainForm.PageNames.Concat(new string[] { "off", "calm", "camera", "uses", "frozen" })) { m.Pretend(name); Pump(40); seen++; cut.AddRange(Cut(h.Child).Select(x => name + " " + size.Width + ": " + x)); }
                }
                f.ClientSize = new System.Drawing.Size((int)(330 * scale), (int)(260 * scale)); m.Pretend("events"); Pump(40); squeezed = Cut(h.Child).Any();      // the check itself has to notice a window that is too small
                Form welcome = m.WelcomeWindow(), week = m.ReviewWindow(new Dictionary<string, int> { { @"C:\Users\x\AppData\Local\Programs\backup\backup.exe", 4 } }), problem = m.ProblemWindow();
                foreach (Form q in new Form[] { welcome, week, problem, m.Question(Ask(@"C:\x\Meeting.exe", true)), m.Question(Ask(@"C:\x\Meeting.exe", false)), m.Ask(MainForm.Thief()) })
                {
                    if (!q.Visible) q.Show(); Pump(80); int steps = q == welcome ? 3 : 1;
                    for (int i = 0; i < steps; i++) { ElementHost e = q.Controls.OfType<ElementHost>().First(); seen++; cut.AddRange(Cut(e.Child).Select(x => q.Text + ": " + x)); if (i + 1 < steps) { Sheet.Press(q, L.T("Next")); Pump(80); } }
                    q.Close();
                }
            }
            t.Check("window: no text is cut off, " + language + ", " + seen + " pictures " + string.Join(" / ", cut.Take(12).ToArray()), cut.Count == 0 && seen == 34 && squeezed);
        }

        private static void RunPages(Checks t)
        {
            using (Form f = new Form())
            using (MainForm m = new MainForm("--shot"))
            {
                List<string> said = new List<string>(); m.Answered = delegate(SensorAsk x, bool allow) { said.Add(x.Name + " " + allow); x.State = allow ? AskState.Allowed : AskState.Denied; };
                m.Pretend("apps"); f.ClientSize = new System.Drawing.Size(1000, 660); f.TopMost = true; ElementHost h = (ElementHost)m.Drawn.Host; h.Dock = DockStyle.Fill; f.Controls.Add(h); f.Show(); f.Activate(); Pump(900);
                System.Windows.Controls.ListBox list = List(h); t.Info("a page in the open window: memory " + Memory() + " MB");
                Click((System.Windows.FrameworkElement)list.ItemContainerGenerator.ContainerFromIndex(1)); string one = m.PageOf(0).Detail.Title; SendKeys.SendWait("{DOWN}"); Pump(200); string two = m.PageOf(0).Detail.Title;
                m.Connect("Notes", 5); Pump(200); SendKeys.SendWait("{DOWN}"); Pump(200); string three = m.PageOf(0).Detail.Title;
                t.Check("window: the mouse and the arrows choose an app, also after the list was read again (" + one + ", " + two + ", " + three + ")", one == "Meeting" && two == "Notes" && three == "Backup Helper");

                m.Pretend("sensors"); Pump(900); Click(In(list, L.T("Deny"))); t.Check("window: a button in a row works", said.SequenceEqual(new string[] { "Meeting.exe False" }));
                m.Pretend("sensors"); Pump(900); list.Focus(); System.Windows.Input.Keyboard.Focus(Sheet.Below(h.Child).OfType<ButtonBase>().Last(b => b.IsVisible)); bool reached = false;
                for (int i = 0; i < 12 && !reached; i++) { SendKeys.SendWait("{TAB}"); Pump(80); ButtonBase b = System.Windows.Input.Keyboard.FocusedElement as ButtonBase; reached = b != null && b == In(list, L.T("Deny")); }
                t.Check("window: the keyboard reaches the buttons in the rows", reached);

                m.Pretend("calm"); int asked = 0; Timer enter = new Timer(); enter.Interval = 1100; enter.Tick += delegate { asked++; enter.Stop(); SendKeys.Send("{ENTER}"); };
                enter.Start(); int risky = m.Choose(Mood.Ask, "x.exe", "Really?\n\nIt cannot be undone.", true, "Yes", "No"); enter.Start(); int harmless = m.Choose(Mood.Ask, null, "Open the page?", false, "Open", "No"); enter.Dispose();
                t.Check("window: Enter chooses the harmless answer", asked == 2 && risky == 1 && harmless == 0);
            }
        }
    }
}
