using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Integration;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace Straznik
{
    public enum Mood { Off, Calm, Ask, Alarm }
    public enum Held { Nothing, Camera, Microphone, Paper, Program }

    // Something the user can answer. Main: the filled button. First: gets the keyboard, so an accidental Enter chooses it.
    public sealed class Choice
    {
        public string Text { get; private set; } public Action Do { get; private set; } public bool Main { get; private set; } public bool First { get; private set; }
        public Choice(string text, Action what) : this(text, what, false, false) { }
        public Choice(string text, Action what, bool main, bool first) { Text = text; Do = what; Main = main; First = first; }
    }

    // Something to tick in a question. Locked: shown, but cannot be ticked.
    public sealed class Tick { public string Title, Text, Key; public bool On, Locked; public Tick(string title, string text, bool locked) { Title = title; Text = text; Locked = locked; } }

    // One picture: what the cat does and what is written next to it.
    public class Scene
    {
        public Mood Mood; public Held Held; public bool Open; public bool Later, Dialog, Bar, Edit; public List<Tick> Ticks = new List<Tick>(); public string Name = "", Head = "", Text = "", Code; public List<Choice> Choices = new List<Choice>();
    }

    public sealed class Line { public string Icon, Time, Title, Text; public Action Go; }
    public sealed class DutyScene : Scene { public List<Line> Guarded = new List<Line>(), Today = new List<Line>(); public string Totals = ""; }

    // Everything drawn with WPF, which is a part of Windows. If it does not work on some computer, Straznik shows plain windows instead:
    // a question about the camera has to appear no matter what.
    public static class Look
    {
        public static bool Broken;
        private static string CatFile { get { return System.IO.Path.Combine(Store.Dir, "cat.txt"); } }

        public static bool Cat
        {
            get { try { return !File.Exists(CatFile) || File.ReadAllText(CatFile).Trim() != "off"; } catch (IOException) { return true; } catch (UnauthorizedAccessException) { return true; } }
            set { Directory.CreateDirectory(Store.Dir); File.WriteAllText(CatFile, value ? "on" : "off"); }
        }

        // Several sizes in one file, drawn by tools/icon.ps1.
        public static System.Drawing.Icon Icon(System.Drawing.Size size) { using (Stream s = typeof(Look).Assembly.GetManifestResourceStream("straznik.ico")) return new System.Drawing.Icon(s, size); }

        internal static object Load(string name) { using (Stream s = typeof(Look).Assembly.GetManifestResourceStream(name)) return XamlReader.Load(s); }

        internal static Color Of(Mood m)
        {
            return m == Mood.Calm ? Color.FromRgb(0xCF, 0xE3, 0xF2) : m == Mood.Ask ? Color.FromRgb(0xF6, 0xCF, 0x6A) : m == Mood.Alarm ? Color.FromRgb(0xF3, 0xA1, 0x84) : Color.FromRgb(0xDD, 0xE2, 0xE6);
        }

        // A view with its styles and colours. In high contrast the colours are the ones chosen in Windows.
        internal static Grid View(string name)
        {
            Grid g = (Grid)Load(name); ResourceDictionary r = (ResourceDictionary)Load("styles.xaml"); bool high = SystemParameters.HighContrast;
            r["Ink"] = high ? SystemColors.WindowTextBrush : Solid(0x16, 0x20, 0x2B); r["OnInk"] = high ? SystemColors.WindowBrush : Brushes.White; r["Paper"] = high ? SystemColors.WindowBrush : Brushes.White;
            r["Sub"] = high ? SystemColors.WindowTextBrush : Solid(0x51, 0x60, 0x6E); r["Line"] = high ? SystemColors.ControlBrush : Solid(0xE6, 0xEB, 0xEF);
            r["Edge"] = high ? SystemColors.WindowTextBrush : Solid(0x9A, 0xA7, 0xB3); r["Pale"] = high ? SystemColors.WindowBrush : Solid(0xF3, 0xF6, 0xF8); r["Soft"] = high ? SystemColors.ControlBrush : Solid(0xE1, 0xEC, 0xF5);
            g.Resources = r;
            return g;
        }

        private static Brush Solid(byte r, byte g, byte b) { SolidColorBrush x = new SolidColorBrush(Color.FromRgb(r, g, b)); x.Freeze(); return x; }

        internal static Button Button(FrameworkElement view, Choice c)
        {
            Button b = new Button(); b.Content = c.Text; b.Style = (Style)view.Resources[c.Main ? "main" : "button"]; b.Click += delegate { c.Do(); };
            return b;
        }

        internal static ElementHost Host(FrameworkElement view)
        {
            ElementHost h = new ElementHost(); h.Child = view; h.BackColor = System.Drawing.Color.White;
            return h;
        }
    }

    // The guard. It holds its paw on the thing it guards and lifts it only when you agree. Without the cat: a sign with an open or closed eye.
    internal sealed class CatView
    {
        private readonly Canvas v = (Canvas)Look.Load("cat.xaml");
        private readonly bool cat = Look.Cat;
        private DispatcherTimer idle; private int beat;

        public CatView(Viewbox place) { place.Child = v; }

        private T Part<T>(string name) where T : class { return v.FindName(name) as T; }
        private void Show(string name, bool on) { Part<UIElement>(name).Visibility = on ? Visibility.Visible : Visibility.Hidden; }

        private static void Turn(string property, RotateTransform t, double to, bool move)
        {
            if (!move || !SystemParameters.ClientAreaAnimation) { t.BeginAnimation(RotateTransform.AngleProperty, null); t.Angle = to; return; }
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(420)); a.EasingFunction = new BackEase { Amplitude = 0.35, EasingMode = EasingMode.EaseOut };
            t.BeginAnimation(RotateTransform.AngleProperty, a);
        }

        public void Set(Scene s, bool move)
        {
            bool sleeps = s.Mood == Mood.Off && s.Held == Held.Nothing, alarm = s.Mood == Mood.Alarm, holds = s.Held != Held.Nothing;
            Show("awake", cat && !sleeps); Show("asleep", cat && sleeps); Show("arm", holds); Show("rest", !holds);
            Show("camera", cat && s.Held == Held.Camera); Show("microphone", cat && s.Held == Held.Microphone); Show("paper", cat && s.Held == Held.Paper); Show("program", cat && s.Held == Held.Program);
            Show("plain", !cat); Show("open", s.Open); Show("pause", alarm); Show("shut", !s.Open && !alarm);
            Part<TextBlock>("name").Text = s.Name;
            Turn("paw", Part<RotateTransform>("paw"), s.Open ? 62 : 0, move); Turn("ear", Part<RotateTransform>("earLeft"), alarm ? -20 : 0, move); Turn("ear", Part<RotateTransform>("earRight"), alarm ? 20 : 0, move);
            Brush light = s.Open ? new SolidColorBrush(Color.FromRgb(0x3F, 0xBF, 0x6B)) : (Brush)v.Resources["Fur"];
            Part<Ellipse>("light").Fill = light; Part<Ellipse>("lightMic").Fill = light;
            foreach (string n in new string[] { "pupilLeft", "pupilRight" }) { Ellipse e = Part<Ellipse>(n); e.Width = alarm ? 16 : 9; e.Margin = new Thickness(alarm ? -3.5 : 0, 0, 0, 0); }
            TranslateTransform gaze = Part<TranslateTransform>("gaze"); gaze.X = holds && !alarm ? -4 : 0; gaze.Y = holds && !alarm ? 2 : 0;
        }

        // A blink every few seconds and a flick of the tail from time to time, only while somebody is looking.
        public void Live(Func<bool> watched)
        {
            idle = new DispatcherTimer(); idle.Interval = TimeSpan.FromSeconds(4);
            idle.Tick += delegate
            {
                if (!cat || !SystemParameters.ClientAreaAnimation || !watched()) return;
                Swing(Part<ScaleTransform>("lids"), ScaleTransform.ScaleYProperty, 90, 1, 0.08, 1);
                if (++beat % 3 == 0) Swing(Part<RotateTransform>("tail"), RotateTransform.AngleProperty, 350, 0, 7, -4, 0);
            };
            idle.Start();
        }

        private static void Swing(Animatable t, DependencyProperty p, int step, params double[] values)
        {
            DoubleAnimationUsingKeyFrames a = new DoubleAnimationUsingKeyFrames(); a.FillBehavior = FillBehavior.Stop; Timeline.SetDesiredFrameRate(a, 30);
            for (int i = 0; i < values.Length; i++) a.KeyFrames.Add(new EasingDoubleKeyFrame(values[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * step))));
            t.BeginAnimation(p, a);
        }

        public void Stop() { if (idle != null) idle.Stop(); }
    }

    // The main window: the header, the screen "On duty" and the pages.
    public sealed class Duty : IDisposable
    {
        public sealed class Place { public string Name; public int[] Tabs; public Place(string name, params int[] tabs) { Name = name; Tabs = tabs; } }

        private static readonly Dictionary<string, string> Icons = new Dictionary<string, string> {
            { "camera", "M2,6 H13 V15 H2 Z M13,9 L18,6.5 V14.5 L13,12 Z" }, { "microphone", "M7,5 A3,3 0 0 1 13,5 V9 A3,3 0 0 1 7,9 Z M4,9 A6,6 0 0 0 16,9 M10,15 V18 M7,18 H13" },
            { "files", "M2,5 H8 L10,7 H18 V16 H2 Z" }, { "clipboard", "M7,4 H4.5 V18 H15.5 V4 H13 M7,2.5 H13 V6 H7 Z" } };

        private readonly Grid view; private readonly CatView cat; private readonly Place[] places; private readonly Func<int, string> title; private readonly Action<int> go; private readonly bool still;
        private readonly PageView pages; private string shown; private Color color; private bool first = true;
        public readonly Forms.Control Host;
        public int Tab = -1;            // the open page, -1: on duty
        internal IEnumerable<int> All { get { return places.SelectMany(p => p.Tabs); } }

        public Duty(Place[] places, Func<int, string> title, Action<int> go, bool still)
        {
            this.places = places; this.title = title; this.go = go; this.still = still;
            view = Look.View("home.xaml"); cat = new CatView(Part<Viewbox>("cat")); pages = new PageView(view); Part<Border>("page").Child = pages.View;
            Part<TextBlock>("title").Text = L.T("Straznik"); Part<TextBlock>("guarded").Text = L.T("On guard"); Part<TextBlock>("day").Text = L.T("Today");
            Part<Border>("scene").Background = new SolidColorBrush(color = Look.Of(Mood.Off));
            Host = Look.Host(view); Open(-1);
            view.Measure(new Size(1000, 660));                   // so that a computer where this does not work is noticed here
            if (!still) cat.Live(delegate { Forms.Form f = Host.FindForm(); return Tab < 0 && f != null && f.Visible && Forms.Form.ActiveForm == f; });
        }

        private T Part<T>(string name) where T : class { return view.FindName(name) as T; }

        private ToggleButton Toggle(string style, string text, bool on, Action click)
        {
            ToggleButton b = new ToggleButton(); b.Content = text; b.IsChecked = on; b.Style = (Style)view.Resources[style]; b.Click += delegate { b.IsChecked = on; click(); };
            return b;
        }

        public void Open(int tab)
        {
            Tab = tab; Panel nav = Part<Panel>("nav"), parts = Part<Panel>("parts"); bool keys = view.IsKeyboardFocusWithin; nav.Children.Clear(); parts.Children.Clear();
            ToggleButton now = Toggle("nav", L.T("On duty"), tab < 0, delegate { go(-1); }); nav.Children.Add(now);
            foreach (Place p in places)
            {
                Place place = p; ToggleButton b = Toggle("nav", p.Name, p.Tabs.Contains(tab), delegate { go(place.Tabs[0]); });
                nav.Children.Add(b); if (b.IsChecked == true) now = b;
                if (p.Tabs.Contains(tab)) foreach (int t in p.Tabs) { int which = t; parts.Children.Add(Toggle("part", title(t), t == tab, delegate { go(which); })); }
            }
            parts.Visibility = tab < 0 ? Visibility.Collapsed : Visibility.Visible; Part<UIElement>("duty").Visibility = tab < 0 ? Visibility.Visible : Visibility.Collapsed; Part<UIElement>("page").Visibility = tab < 0 ? Visibility.Collapsed : Visibility.Visible;
            if (keys) now.Focus();
        }

        public void Show(int tab, Page p) { pages.Show(tab.ToString(), p); }

        public void Show(DutyScene s)
        {
            // Rebuilt only when something changed: otherwise the keyboard focus would be lost every two seconds.
            string key = string.Join("\n", new string[] { s.Mood.ToString(), s.Held.ToString(), s.Open.ToString(), s.Name, s.Head, s.Text, s.Totals }.Concat(s.Choices.Select(c => c.Text)).Concat(s.Guarded.Concat(s.Today).Select(l => l.Time + "|" + l.Title + "|" + l.Text)).ToArray());
            if (key == shown) return;
            bool news = !first && Part<TextBlock>("head").Text != s.Head, move = !first && !still; shown = key; first = false;
            Part<TextBlock>("head").Text = s.Head; Part<TextBlock>("sub").Text = s.Text; Part<TextBlock>("totals").Text = s.Totals; cat.Set(s, move);
            Border scene = Part<Border>("scene"); Color to = Look.Of(s.Mood);
            if (to != color)
            {
                SolidColorBrush b = new SolidColorBrush(move && SystemParameters.ClientAreaAnimation ? color : to); scene.Background = b; color = to;
                if (move && SystemParameters.ClientAreaAnimation) b.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, TimeSpan.FromMilliseconds(350)));
            }
            Panel choices = Part<Panel>("choices"); choices.Children.Clear(); foreach (Choice c in s.Choices) choices.Children.Add(Look.Button(view, c));
            Fill(Part<Panel>("rows"), s.Guarded); Fill(Part<Panel>("today"), s.Today);
            AutomationPeer peer = UIElementAutomationPeer.FromElement(Part<UIElement>("head"));
            if (news && peer != null) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
        }

        private void Fill(Panel p, List<Line> lines)
        {
            p.Children.Clear();
            foreach (Line l in lines)
            {
                Line line = l; DockPanel d = new DockPanel(); FrameworkElement left;
                if (l.Icon != null) { System.Windows.Shapes.Path i = new System.Windows.Shapes.Path(); i.Data = Geometry.Parse(Icons[l.Icon]); i.StrokeThickness = 1.6; i.StrokeLineJoin = PenLineJoin.Round; i.SetResourceReference(Shape.StrokeProperty, "Ink"); i.Width = 34; i.Height = 20; i.VerticalAlignment = VerticalAlignment.Top; i.Margin = new Thickness(0, 1, 0, 0); left = i; }
                else { TextBlock t = new TextBlock(); t.Text = l.Time; t.Width = 46; t.SetResourceReference(TextBlock.ForegroundProperty, "Sub"); left = t; }
                DockPanel.SetDock(left, Dock.Left); d.Children.Add(left);
                StackPanel two = new StackPanel(); TextBlock a = new TextBlock(), b = new TextBlock();
                a.Text = l.Title; a.FontWeight = FontWeights.SemiBold; a.TextWrapping = TextWrapping.Wrap; b.Text = l.Text; b.FontSize = 13; b.TextWrapping = TextWrapping.Wrap; b.SetResourceReference(TextBlock.ForegroundProperty, "Sub");
                two.Children.Add(a); if (!string.IsNullOrEmpty(l.Text)) two.Children.Add(b); d.Children.Add(two);
                if (l.Go == null) { d.Margin = new Thickness(8, 10, 8, 10); p.Children.Add(d); continue; }
                Button r = new Button(); r.Content = d; r.Style = (Style)view.Resources["row"]; r.Click += delegate { line.Go(); };
                System.Windows.Automation.AutomationProperties.SetName(r, l.Title + ". " + l.Text); p.Children.Add(r);
            }
        }

        public void Dispose() { cat.Stop(); Host.Dispose(); }
    }

    // The content of a window with a question: the cat, what happened, the answers.
    public static class Sheet
    {
        private const int Width = 660;

        // Returns what changes the small line under the answers.
        public static Action<string> Fill(Forms.Form f, Scene s)
        {
            f.FormBorderStyle = Forms.FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ShowInTaskbar = !s.Dialog || s.Bar; f.TopMost = !s.Dialog; f.StartPosition = Forms.FormStartPosition.CenterScreen;
            if (!Look.Broken)
                try { return Drawn(f, s); }
                catch (Exception) { Look.Broken = true; Clear(f); }          // whatever it is, the question must be asked
            return Plain(f, s);
        }

        // For a window whose content changes, like the steps of the welcome.
        public static void Clear(Forms.Form f) { foreach (Forms.Control c in f.Controls.Cast<Forms.Control>().ToArray()) c.Dispose(); f.Controls.Clear(); }

        private static Action<string> Drawn(Forms.Form f, Scene s)
        {
            Grid view = Look.View("question.xaml"); new CatView(Part<Viewbox>(view, "cat")).Set(s, false);
            Part<Border>(view, "scene").Background = new SolidColorBrush(Look.Of(s.Mood)); Part<TextBlock>(view, "head").Text = s.Head; Part<TextBlock>(view, "text").Text = s.Text;
            TextBox code = Part<TextBox>(view, "code"); if (s.Code == null) code.Visibility = Visibility.Collapsed; else code.Text = s.Code;
            if (s.Edit) { code.IsReadOnly = false; code.IsTabStop = true; code.AcceptsReturn = true; code.MaxHeight = 230; code.TextChanged += delegate { s.Code = code.Text; }; }
            if (s.Ticks.Count == 0) Part<UIElement>(view, "tickBox").Visibility = Visibility.Collapsed;
            foreach (Tick t in s.Ticks)
            {
                Tick tick = t; CheckBox c = new CheckBox(); StackPanel two = new StackPanel(); TextBlock a = new TextBlock(), b = new TextBlock(); a.Text = t.Title; a.FontWeight = FontWeights.SemiBold; b.Text = t.Text; b.FontSize = 13; b.TextWrapping = TextWrapping.Wrap; two.Children.Add(a); two.Children.Add(b);
                c.Content = two; c.Style = (Style)view.Resources["switch"]; c.Margin = new Thickness(0, 4, 8, 8); c.IsEnabled = !t.Locked; if (t.Locked) c.Opacity = 0.6; System.Windows.Automation.AutomationProperties.SetName(c, t.Title + ". " + t.Text);
                c.Click += delegate { tick.On = c.IsChecked == true; }; Part<Panel>(view, "ticks").Children.Add(c);
            }
            Button first = null; TextBlock note = Part<TextBlock>(view, "note");
            foreach (Choice c in s.Choices) { Button b = Look.Button(view, c); if (c.First) first = b; Part<Panel>(view, "choices").Children.Add(b); }
            double scale; using (System.Drawing.Graphics g = f.CreateGraphics()) scale = g.DpiX / 96;
            ElementHost h = Look.Host(view); h.Dock = Forms.DockStyle.Fill; f.Controls.Add(h);
            if (s.Later) note.Text = " "; else note.Visibility = Visibility.Collapsed;
            view.Measure(new Size(Width, double.PositiveInfinity));
            int high = Math.Min((int)Math.Ceiling(view.DesiredSize.Height * scale), Forms.Screen.PrimaryScreen.WorkingArea.Height - 60); bool open = f.Visible;
            f.ClientSize = new System.Drawing.Size((int)(Width * scale), open ? Math.Max(high, f.ClientSize.Height) : high);       // an open window does not shrink from step to step
            // Without this the first button would get the keyboard by itself.
            view.Focusable = true; view.FocusVisualStyle = null;
            Action focus = delegate { h.Select(); if (first != null) first.Focus(); else view.Focus(); }; if (open) focus(); else f.Shown += delegate { if (!h.IsDisposed) focus(); };
            return delegate(string t) { note.Text = t; };
        }

        private static Action<string> Plain(Forms.Form f, Scene s)
        {
            Forms.Label l = new Forms.Label(); Forms.FlowLayoutPanel bar = new Forms.FlowLayoutPanel(); string text = s.Head + "\r\n\r\n" + s.Text;
            l.Dock = Forms.DockStyle.Fill; l.Padding = new Forms.Padding(16); l.Text = text; f.Controls.Add(l);
            Forms.TextBox box = new Forms.TextBox(); box.Multiline = true; box.ReadOnly = true; box.ScrollBars = Forms.ScrollBars.Vertical; box.Dock = Forms.DockStyle.Bottom; box.Height = s.Code == null ? 0 : 96; box.TabStop = false; box.Text = (s.Code ?? "").Replace("\r\n", "\n").Replace("\n", "\r\n"); if (s.Edit) { box.ReadOnly = false; box.Height = 200; box.TextChanged += delegate { s.Code = box.Text; }; }
            if (s.Code != null) f.Controls.Add(box);
            Forms.CheckedListBox ticks = new Forms.CheckedListBox(); ticks.Dock = Forms.DockStyle.Bottom; ticks.Height = s.Ticks.Count == 0 ? 0 : 160; ticks.CheckOnClick = true;
            foreach (Tick t in s.Ticks) ticks.Items.Add(t.Title + "   " + t.Text);
            ticks.ItemCheck += delegate(object o, Forms.ItemCheckEventArgs e) { if (s.Ticks[e.Index].Locked) e.NewValue = Forms.CheckState.Unchecked; s.Ticks[e.Index].On = e.NewValue == Forms.CheckState.Checked; };
            if (s.Ticks.Count > 0) f.Controls.Add(ticks);
            bar.Dock = Forms.DockStyle.Bottom; bar.AutoSize = true; bar.Padding = new Forms.Padding(4); f.Controls.Add(bar);
            foreach (Choice c in s.Choices)
            {
                Choice choice = c; Forms.Button b = new Forms.Button(); b.Text = c.Text; b.AutoSize = true; b.Padding = new Forms.Padding(8, 3, 8, 3); b.Click += delegate { choice.Do(); };
                bar.Controls.Add(b); if (c.First) f.ActiveControl = b;
            }
            System.Drawing.Size wide = new System.Drawing.Size(Width, 0);
            f.ClientSize = new System.Drawing.Size(Width, l.GetPreferredSize(wide).Height + (s.Code == null ? 0 : box.Height) + ticks.Height + bar.GetPreferredSize(wide).Height + 40);
            return delegate(string t) { l.Text = text + "\r\n\r\n" + t; };
        }

        private static T Part<T>(FrameworkElement view, string name) where T : class { return view.FindName(name) as T; }

        // For tests: presses a button the way a user does.
        internal static bool Press(Forms.Control f, string text)
        {
            ButtonBase b = Find(f, text);
            if (b != null) { b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); return true; }
            Forms.Button old = f as Forms.Button;
            if (old != null && old.Text == text) { old.PerformClick(); return true; }
            return f.Controls.Cast<Forms.Control>().ToArray().Any(c => Press(c, text));
        }

        internal static ButtonBase Find(Forms.Control f, string text)
        {
            return f.Controls.OfType<ElementHost>().SelectMany(h => Below(h.Child)).OfType<ButtonBase>().FirstOrDefault(x => x.Content as string == text);
        }

        internal static IEnumerable<object> Below(DependencyObject d)
        {
            foreach (object o in LogicalTreeHelper.GetChildren(d)) { yield return o; DependencyObject x = o as DependencyObject; if (x != null) foreach (object y in Below(x)) yield return y; }
        }

        // For pictures of windows: a WPF part does not draw itself into a bitmap of a Windows Forms window.
        internal static void Paint(Forms.Control f, System.Drawing.Graphics g, System.Drawing.Point origin)
        {
            foreach (Forms.Control c in f.Controls)
            {
                ElementHost h = c as ElementHost; if (h == null || !h.Visible || h.Width == 0 || h.Height == 0) continue;
                double dpi = g.DpiX; System.Drawing.Point at = h.PointToScreen(System.Drawing.Point.Empty);
                h.Child.UpdateLayout();
                System.Windows.Media.Imaging.RenderTargetBitmap r = new System.Windows.Media.Imaging.RenderTargetBitmap(h.Width, h.Height, dpi, dpi, PixelFormats.Pbgra32); r.Render(h.Child);
                System.Windows.Media.Imaging.PngBitmapEncoder p = new System.Windows.Media.Imaging.PngBitmapEncoder(); p.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r));
                using (MemoryStream m = new MemoryStream()) { p.Save(m); m.Position = 0; using (System.Drawing.Image i = System.Drawing.Image.FromStream(m)) g.DrawImageUnscaled(i, at.X - origin.X, at.Y - origin.Y); }
            }
        }
    }
}
