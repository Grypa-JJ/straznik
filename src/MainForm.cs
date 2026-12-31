using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Straznik
{
    public sealed class MainForm : Form
    {
        private readonly Pages tabs = new Pages();
        private readonly ListView apps = new ListView(), live = new ListView(), blocked = new ListView(), events = new ListView();
        private readonly TextBox details = new TextBox();
        private readonly Label status = new Label(), liveInfo = new Label(), guardInfo = new Label();
        private readonly Button btnScan = new Button(), btnScanAll = new Button(), btnBlock = new Button(), btnRefresh = new Button(), btnLive = new Button(), btnUnblock = new Button(),
            btnGuard = new Button(), btnReport = new Button(), btnTrust = new Button(), btnKill = new Button(), btnHash = new Button(),
            btnAllow = new Button(), btnDeny = new Button(), btnInstall = new Button(), btnRemove = new Button(), btnUntrust = new Button();
        private readonly CheckBox chkDecoys = new CheckBox(), chkTake = new CheckBox();
        private readonly ComboBox cmbMode = new ComboBox();
        private readonly Label totals = new Label(), accessInfo = new Label();
        private readonly ListView access = new ListView(), card = new ListView(), shields = new ListView();
        private readonly TabControl about = new TabControl();
        private readonly ComboBox cmbAccess = new ComboBox(), cmbApps = new ComboBox();
        private Dictionary<string, ScanResult> ratings = new Dictionary<string, ScanResult>();
        private readonly Button btnSettings = new Button(), btnAccess = new Button(), btnForget = new Button(), btnShare = new Button(), btnShield = new Button(), btnUnshield = new Button(), btnShields = new Button(), btnSecurity = new Button(), btnTake = new Button(), btnGive = new Button(), btnProblem = new Button(), btnNew = new Button();
        private readonly Activity activity = new Activity();
        private List<Access> rights = new List<Access>();
        private List<string> cutOff = new List<string>();
        private readonly ComboBox cmbSensors = new ComboBox(), cmbLang = new ComboBox();
        private readonly ListView sensors = new ListView(), trusted = new ListView();
        private readonly Label sensorInfo = new Label(), installInfo = new Label();
        private readonly System.Windows.Forms.Timer health = new System.Windows.Forms.Timer();
        private readonly ClipGuard clip = new ClipGuard();
        private readonly Dictionary<SensorAsk, Form> questions = new Dictionary<SensorAsk, Form>();
        private SensorWatch watch; private MicLock micLock; private LureGuard lure;
        private bool begun, startHidden, admin = Sys.IsAdmin();
        private DateTime tamperTold = DateTime.MinValue;
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly HashSet<string> watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<AppEntry> queue = new Queue<AppEntry>();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly string start;
        private List<AppEntry> list = new List<AppEntry>();
        private LiveSession session;
        private LiveTracker tracker;
        private GuardSession guard;
        private volatile int mode = Reaction.Observe;
        private Form review;
        private DateTime counted = DateTime.Now;
        private bool scanning, filling, refreshing, reading;
        private Duty duty;            // the new look, null where it does not work
        private readonly CheckBox chkCat = new CheckBox();

        // The list is loaded and nothing is being scanned.
        public bool Ready { get { return list.Count > 0 && !scanning && !refreshing && !reading; } }

        private static string WatchFile { get { return Path.Combine(Store.Dir, "watched.txt"); } }

        public MainForm(string start)
        {
            this.start = start; startHidden = start == "--tray";
            Text = "Straznik" + (admin ? " (" + L.T("administrator") + ")" : "");
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(1000, 660);
            MinimumSize = new Size(780, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = Look.Icon(SystemInformation.IconSize);

            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(AppsPage());
            tabs.TabPages.Add(GuardPage());
            tabs.TabPages.Add(AccessPage());
            tabs.TabPages.Add(WindowsPage());
            tabs.TabPages.Add(SensorPage());
            tabs.TabPages.Add(LivePage());
            tabs.TabPages.Add(BlockedPage());
            tabs.TabPages.Add(SettingsPage());
            status.Dock = DockStyle.Bottom; status.AutoSize = false; status.Height = 28;
            status.TextAlign = ContentAlignment.MiddleLeft; status.Padding = new Padding(8, 0, 0, 0);
            Controls.Add(tabs);
            Controls.Add(status);

            tray.Icon = Look.Icon(SystemInformation.SmallIconSize); tray.Text = "Straznik"; tray.Visible = true;
            tray.DoubleClick += delegate { ShowAgain(); };
            tray.BalloonTipClicked += delegate { ShowAgain(); };
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add(L.T("Show window"), null, delegate { ShowAgain(); });
            tray.ContextMenuStrip.Items.Add(L.T("Quit Straznik"), null, delegate { Close(); });
            Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); else PlaceDuty(); };
            tabs.SelectedIndexChanged += delegate { if (duty != null && duty.Tab >= 0 && duty.Tab != tabs.SelectedIndex) Go(tabs.SelectedIndex); };
            if (!startHidden) Draw();

            timer.Interval = 5 * 60 * 1000;
            timer.Tick += delegate { RefreshApps(true); };
            LoadWatched();
            health.Interval = 2000;
            health.Tick += delegate
            {
                if (guard != null && !guardInfo.Text.StartsWith("!")) guardInfo.Text = L.F("Protection is on. Events checked: {0}, lost: {1}, restarts: {2}.", guard.Events, guard.Lost, guard.Restarts);
                int m = (int)(DateTime.Now - counted).TotalMinutes;
                if (guard != null && m >= 10) { counted = DateTime.Now; History.Ran(Math.Min(m, 15)); ShowTotals(); }      // longer means the computer was asleep
                if (guard != null) Review();
                ShowDuty();
            };
            Load += delegate { Begin(); };
            FormClosing += OnClosingWindow;
            FormClosed += delegate
            {
                stop.Cancel();
                if (session != null) session.Dispose();
                if (guard != null) guard.Dispose();
                activity.Save();
                StopSensors();
                foreach (Action no in lures.Values.ToArray()) no();          // a program waiting for an answer must not stay behind
                if (lure != null) lure.Dispose();
                if (duty != null) duty.Dispose();
                tray.Dispose();
            };
        }

        private void Begin()
        {
            if (begun) return;
            begun = true;
            foreach (string[] h in History.Last(200)) AddOld(h);
            activity.Load();
            RefreshApps(true); RefreshShields(); timer.Start(); health.Start(); ShowTotals();
            if (admin) ShowTrusted();
            if (start.Length == 0 && !File.Exists(WelcomeFile) && Visible) WelcomeWindow().Show(this);
            bool auto = start == "--tray" || (Straznik.Setup.RunningInstalled && admin);
            if (auto || start == "--guard") StartGuard();
            if (start == "--guard") Go(1);
            if (start == "--permissions") Go(2);
            if (start == "--windows") Go(3);
            if (start == "--sensors") { Go(4); Trust.Set("Sensors", 1); }
            if (start == "--live") { Go(5); StartLive(); }
            if (start != "--shot" && Release.Remind(Release.Built(), DateTime.UtcNow)) { string old = L.T("This version is more than three months old. Settings > Check for a new version opens the page with the newest one."); status.Text = old; Alert("Straznik", old); }
            if (admin && start != "--shot") SetSensors(Trust.Get("Sensors", 0));
            if (start != "--shot") StartLure();
            ShowDuty();
        }

        // Started by Windows at logon: stay in the notification area.
        protected override void SetVisibleCore(bool value)
        {
            if (startHidden) { startHidden = false; if (!IsHandleCreated) CreateHandle(); base.SetVisibleCore(false); Begin(); return; }
            base.SetVisibleCore(value);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Single.AllowShow(Handle);
            ClipGuard.AddClipboardFormatListener(Handle);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == (int)Single.ShowMessage) ShowAgain();
            else if (m.Msg == 0x031D) OnClipboard();
            base.WndProc(ref m);
        }

        private void OnClipboard()
        {
            try
            {
                int pid = ClipGuard.OwnerPid();
                if (!clip.Swapped(Clipboard.ContainsText() ? Clipboard.GetText() : null, pid, DateTime.Now)) return;
                string who = Sys.PathOf(pid);
                MessageBox.Show(this, L.F("The address or account number you copied was replaced by a different one a moment later.\n\nReplaced by: {0}\n\nDo not send money until you compare the number with the original. If you do not know this program, scan the computer with an antivirus.", who ?? L.T("unknown")),
                    L.T("Straznik: the clipboard was changed"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (System.Runtime.InteropServices.ExternalException) { }        // another program is using the clipboard
        }

        public void SelectTab(int i) { Go(i); if (i == 0 && apps.Items.Count > 0) apps.Items[0].Selected = true; }
        private void ShowAgain() { Draw(); ShowDuty(); Show(); WindowState = FormWindowState.Normal; Activate(); }

        // ---- the new look: a header and the screen "On duty" over the older pages ----
        // The tabs are hidden, because the header has them.
        private sealed class Pages : TabControl
        {
            public bool Bare;
            protected override void WndProc(ref Message m) { if (Bare && m.Msg == 0x1328) m.Result = (IntPtr)1; else base.WndProc(ref m); }       // TCM_ADJUSTRECT: the page takes the whole area
        }

        private void Draw()
        {
            if (duty != null || Look.Broken) return;
            try
            {
                Duty d = new Duty(new Duty.Place[] { new Duty.Place(L.T("Apps"), 0, 2, 6), new Duty.Place(L.T("Events"), 1, 4, 5), new Duty.Place(L.T("Settings"), 7, 3) }, delegate(int i) { return tabs.TabPages[i].Text; }, Go, start == "--shot");
                Controls.Add(d.Host); duty = d;
            }
            catch (Exception) { Look.Broken = true; return; }           // the older window has everything
            tabs.Bare = true; Look.Dress(tabs); if (!SystemInformation.HighContrast) status.BackColor = Color.White; PlaceDuty();
        }

        private void Redraw()
        {
            if (duty == null) return;
            int at = duty.Tab; Controls.Remove(duty.Host); duty.Dispose(); duty = null; Draw(); if (at >= 0) Go(at); ShowDuty();
        }

        // tab: one of the older pages, -1: the screen "On duty".
        private void Go(int tab)
        {
            if (duty != null) duty.Open(tab);
            if (tab >= 0) tabs.SelectedIndex = tab;
            PlaceDuty(); ShowDuty();
        }

        private void PlaceDuty()
        {
            if (duty == null) return;
            bool home = duty.Tab < 0; Control h = duty.Host;
            tabs.Visible = !home;
            if (home) { h.Dock = DockStyle.Fill; h.BringToFront(); return; }
            double scale; using (Graphics g = CreateGraphics()) scale = g.DpiX / 96;
            h.Dock = DockStyle.Top; h.Height = duty.Height(ClientSize.Width, scale); h.SendToBack();
        }

        internal Duty Drawn { get { return duty; } }

        private void ShowDuty() { if (duty != null && (Visible || start == "--shot")) duty.Show(Now()); }

        // What the screen "On duty" says. The most important thing first.
        internal DutyScene Now()
        {
            DutyScene s = new DutyScene(); bool on = guard != null || pretend; int sensorMode = pretend ? 1 : admin ? Trust.Get("Sensors", 0) : 0;
            Incident held = events.Items.Cast<ListViewItem>().Select(v => (Incident)v.Tag).FirstOrDefault(i => i.Frozen);
            List<SensorAsk> uses = sensors.Items.Cast<ListViewItem>().Select(v => (SensorAsk)v.Tag).ToList();
            SensorAsk asks = uses.FirstOrDefault(a => a.State == AskState.Asking), used = uses.FirstOrDefault(a => a.State == AskState.Allowed);
            if (held != null)
            {
                s.Mood = Mood.Alarm; s.Held = Held.Program; s.Name = held.Program.File; s.Head = L.F("I am holding {0}", held.Program.File); s.Text = Plain.What(held) + " " + L.T("It is paused, so there is no hurry.");
                s.Choices.Add(new Choice(L.T("End program"), delegate { if (!TooSoon) End(held); }, true, false)); s.Choices.Add(new Choice(L.T("Open report"), delegate { Open(held); }));
                s.Choices.Add(new Choice(Trust.CanTrust(held.Program) ? L.T("Restore and trust") : L.T("Restore once"), delegate { if (!TooSoon) Restore(held); }));
            }
            else if (lures.Count > 0)
            {
                s.Mood = Mood.Alarm; s.Held = Held.Paper; s.Head = L.T("A command is waiting for your decision"); s.Text = L.T("Somebody wants you to run it on this computer. The question is in a separate window.");
                s.Choices.Add(new Choice(L.T("Show the question"), delegate { Form f = lures.Keys.FirstOrDefault(); if (f != null) f.Activate(); }, true, false));
            }
            else if (asks != null)
            {
                s.Mood = Mood.Ask; s.Held = asks.Use.Camera ? Held.Camera : Held.Microphone; s.Head = L.F(asks.Use.Camera ? "{0} wants to use the camera" : "{0} wants to use the microphone", asks.Name);
                s.Text = L.T(asks.Frozen ? "The program is paused until you decide." : "This is a part of Windows or a protected program, so it was not paused.");
                s.Choices.Add(new Choice(L.T("Allow this time"), delegate { if (!TooSoon) Answer(asks, true); })); s.Choices.Add(new Choice(L.T("Deny"), delegate { if (!TooSoon) Answer(asks, false); }, true, false));
            }
            else if (used != null)
            {
                s.Mood = Mood.Calm; s.Held = used.Use.Camera ? Held.Camera : Held.Microphone; s.Open = true; s.Head = L.F(used.Use.Camera ? "{0} can see you now" : "{0} can hear you now", used.Name);
                s.Text = L.T("You agreed to this. When it ends, the next use needs your consent again."); s.Choices.Add(new Choice(L.T(used.Use.Camera ? "Take the camera away" : "Take the microphone away"), delegate { if (!TooSoon) Answer(used, false); }));
            }
            else if (!on)
            {
                s.Held = sensorMode == 0 ? Held.Nothing : Held.Camera; s.Head = L.T("File protection is off");
                s.Text = L.T(sensorMode == 0 ? "Nobody watches which programs read your passwords and documents. I still look after the clipboard." : "Nobody watches which programs read your passwords and documents. I still look after the clipboard, the camera and the microphone.");
                s.Choices.Add(new Choice(L.T("Turn on protection"), delegate { StartGuard(); ShowDuty(); }, true, false));
            }
            else if (guardInfo.Text.StartsWith("!")) { s.Mood = Mood.Ask; s.Held = sensorMode == 0 ? Held.Nothing : Held.Camera; s.Head = L.T("Protection has a problem"); s.Text = guardInfo.Text.Substring(2); }
            else
            {
                s.Mood = Mood.Calm; s.Held = sensorMode == 0 ? Held.Nothing : Held.Camera; s.Head = L.T("All quiet");
                s.Text = L.T("Nothing is waiting for your decision.") + " " + L.T(mode == Reaction.Freeze ? "A program that is a high risk will be stopped at once." : mode == Reaction.Observe ? "This is the week of observation: I only note what I would stop." : "I only warn, because that is what you chose.");
            }

            DateTime day = DateTime.Now.Date; int odd = events.Items.Cast<ListViewItem>().Count(v => ((Incident)v.Tag).When.Date == day && ((Incident)v.Tag).Risk != Risk.None && ((Incident)v.Tag).Program.Path.Length > 0);
            string free = L.T("Not guarded. Windows decides."), off = L.T("Turned off completely.");
            SensorAsk seen = uses.FirstOrDefault(a => a.State == AskState.Allowed && a.Use.Camera), heard = uses.FirstOrDefault(a => a.State == AskState.Allowed && !a.Use.Camera);
            s.Guarded.Add(Entry("camera", L.T("Camera"), sensorMode == 0 ? free : sensorMode == 2 ? off : seen != null ? L.F("{0} uses it with your consent.", seen.Name) : L.T("Guarded. Every program has to ask."), 4));
            s.Guarded.Add(Entry("microphone", L.T("Microphone"), sensorMode == 0 ? free : sensorMode == 2 ? off : heard != null ? L.F("{0} uses it with your consent.", heard.Name) : L.T("Muted. Every program has to ask."), 4));
            s.Guarded.Add(Entry("files", L.T("Passwords and documents"), !on ? L.T("Not guarded. Protection is off.") : odd == 0 ? L.T("Nobody reached for them in a suspicious way today.") : L.F("Suspicious events today: {0}.", odd), 1));
            s.Guarded.Add(Entry("clipboard", L.T("Clipboard"), L.T("I look for commands from fake CAPTCHA pages and swapped account numbers."), 1));

            List<KeyValuePair<DateTime, Line>> today = new List<KeyValuePair<DateTime, Line>>();
            foreach (ListViewItem v in events.Items) { Incident i = (Incident)v.Tag; if (i.When.Date == day) today.Add(new KeyValuePair<DateTime, Line>(i.When, Happened(i.When, v.SubItems[3].Text, v.SubItems[4].Text.Length == 0 ? i.Program.File : v.SubItems[3].Text.StartsWith(i.Program.File) ? v.SubItems[4].Text : i.Program.File + ", " + v.SubItems[4].Text, events, v, 1))); }
            foreach (ListViewItem v in sensors.Items) { SensorAsk a = (SensorAsk)v.Tag; if (a.Asked.Date == day) today.Add(new KeyValuePair<DateTime, Line>(a.Asked, Happened(a.Asked, L.F(a.Use.Camera ? "{0} wanted to use the camera" : "{0} wanted to use the microphone", a.Name), v.SubItems[3].Text, sensors, v, 4))); }
            s.Today.AddRange(today.OrderByDescending(x => x.Key).Take(5).Select(x => x.Value));
            if (today.Count > 5) s.Today.Add(Entry(null, L.F("And {0} more", today.Count - 5), "", 1));
            if (today.Count == 0) { Line none = new Line(); none.Title = L.T("Nothing happened"); none.Text = L.T("Everything I notice will be here."); s.Today.Add(none); }
            s.Totals = totals.Text;
            return s;
        }

        // For pictures and tests: protection that seems to be on and events with made-up names, so that no picture shows what is on this computer.
        private bool pretend;
        internal void Pretend(string what)
        {
            pretend = what != "off"; status.Hide(); events.Items.Clear(); sensors.Items.Clear(); totals.Text = ""; DateTime now = DateTime.Now;
            Incident i = new Incident(); i.When = now.Date.AddHours(9); i.Program = new ProgramFacts(); i.Program.File = "Notes"; i.Program.Path = "";
            ListViewItem v = new ListViewItem(new string[] { "09:00:00", "Notes", L.T("information"), L.F("New in autostart ({0}): {1}", L.T("startup entry"), @"C:\x\notes.exe"), "" }); v.Tag = i; events.Items.Add(v);
            if (what == "camera" || what == "uses")
            {
                SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = @"C:\x\Meeting.exe"; a.Use.Camera = true; a.Frozen = true; a.Asked = now; a.State = what == "uses" ? AskState.Allowed : AskState.Asking; a.Pids = new List<int>();
                v = new ListViewItem(new string[] { now.ToString("HH:mm:ss"), a.Name, L.T("camera"), Decision(a), "", "" }); v.Tag = a; sensors.Items.Add(v);
            }
            if (what == "frozen") { i = Thief(); v = new ListViewItem(new string[] { now.ToString("HH:mm:ss"), i.Program.File, L.T("high") + " (100)", Plain.What(i), L.T("frozen") }); v.Tag = i; events.Items.Insert(0, v); }
            Go(-1);
        }

        internal static Incident Thief()
        {
            Incident i = new Incident(); i.When = DateTime.Now; i.Risk = Risk.Block; i.Score = 100; i.Frozen = true; i.Sent = 4096; i.Kinds.Add(Kind.Browser);
            i.Program = new ProgramFacts(); i.Program.File = "backup.exe"; i.Program.Path = @"C:\Users\x\Downloads\backup.exe"; i.Program.Signature = "";
            return i;
        }

        private Line Entry(string icon, string title, string text, int tab) { Line l = new Line(); l.Icon = icon; l.Title = title; l.Text = text; l.Go = delegate { Go(tab); }; return l; }

        private Line Happened(DateTime when, string title, string text, ListView from, ListViewItem item, int tab)
        {
            Line l = new Line(); l.Time = when.ToString("HH:mm"); l.Title = title; l.Text = text;
            l.Go = delegate { Go(tab); if (item.ListView == null) return; from.SelectedItems.Clear(); item.Selected = true; item.EnsureVisible(); from.Focus(); };
            return l;
        }

        private static Button Setup(Button b, string text, EventHandler click)
        {
            b.Text = text; b.AutoSize = true; b.Padding = new Padding(8, 3, 8, 3); b.Margin = new Padding(4); b.Click += click;
            return b;
        }

        private static void SetupList(ListView v, params object[] cols)
        {
            v.View = View.Details; v.FullRowSelect = true; v.HideSelection = false; v.Dock = DockStyle.Fill; v.ShowItemToolTips = true; v.MultiSelect = false;
            for (int i = 0; i < cols.Length; i += 2) v.Columns.Add(L.T((string)cols[i]), (int)cols[i + 1]);
        }

        private static FlowLayoutPanel Bar(params Control[] c)
        {
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.Dock = DockStyle.Top; p.AutoSize = true; p.Padding = new Padding(4);
            p.Controls.AddRange(c);
            return p;
        }

        private static Label Note(string text)
        {
            Label l = new Label();
            l.Text = text; l.Dock = DockStyle.Top; l.AutoSize = false; l.Height = 48; l.Padding = new Padding(8, 6, 8, 0); l.ForeColor = SystemColors.GrayText;
            return l;
        }

        private TabPage AppsPage()
        {
            TabPage p = new TabPage(L.T("Apps"));
            SetupList(apps, "App (tick to watch)", 390, "State", 90, "Connections", 100, "Rating", 100, "Last scan", 150);
            apps.CheckBoxes = true;
            apps.SelectedIndexChanged += delegate { ShowDetails(); };
            apps.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                AppEntry a = e.Item.Tag as AppEntry;
                if (filling || a == null) return;
                if (e.Item.Checked) watched.Add(a.Key); else watched.Remove(a.Key);
                SaveWatched();
            };
            details.Multiline = true; details.ReadOnly = true; details.ScrollBars = ScrollBars.Vertical; details.Dock = DockStyle.Fill;
            details.BackColor = SystemColors.Window;
            SplitContainer sc = new SplitContainer();
            sc.Dock = DockStyle.Fill; sc.Orientation = Orientation.Horizontal; sc.Size = new Size(900, 540); sc.SplitterDistance = 280;
            SetupList(card, "What", 330, "State", 330, "Last time", 130, "How we know", 170);
            foreach (string g in new string[] { L.N("Worth checking"), L.N("What it can do"), L.N("What it did while protection was on"), L.N("What the programs it started did") }) card.Groups.Add(g, L.T(g));
            about.Dock = DockStyle.Fill;
            TabPage one = new TabPage(L.T("App card")), two = new TabPage(L.T("Scan result")); one.Controls.Add(card); two.Controls.Add(details); about.TabPages.Add(one); about.TabPages.Add(two);
            sc.Panel1.Controls.Add(apps); sc.Panel2.Controls.Add(about);
            p.Controls.Add(sc);
            cmbApps.DropDownStyle = ComboBoxStyle.DropDownList; cmbApps.Width = 150; cmbApps.Margin = new Padding(8, 8, 8, 0);
            cmbApps.Items.AddRange(new object[] { L.T("All apps"), L.T("AI apps"), L.T("Running"), L.T("Watched") }); cmbApps.SelectedIndex = 0;
            cmbApps.SelectedIndexChanged += delegate { Fill(list, ratings, cutOff); if (apps.Items.Count > 0) apps.Items[0].Selected = true; };
            p.Controls.Add(Bar(cmbApps,
                Setup(btnScan, L.T("Scan selected"), delegate { AppEntry a = Selected(); if (a != null) Enqueue(a); }),
                Setup(btnScanAll, L.T("Scan watched"), delegate { foreach (AppEntry a in list.Where(x => watched.Contains(x.Key))) Enqueue(a); }),
                Setup(btnBlock, L.T("Block from internet"), delegate { BlockSelected(); }),
                Setup(btnRefresh, L.T("Refresh list"), delegate { RefreshApps(false); })));
            p.Controls.Add(Note(L.T("Watched apps are scanned again after every update while Straznik is running. You get a notification when something suspicious is added.")));
            details.Text = L.T("Select an app and choose \"Scan selected\".");
            return p;
        }

        // ---- what programs are allowed to do ----
        private static readonly string[] Filters = { L.N("Everything"), L.N("Worth checking"), L.N("camera"), L.N("microphone"), L.N("location"), L.N("screen capture"), L.N("starts with Windows"), L.N("works in the background as a service"),
            L.N("administrator rights"), AccessList.Listens, L.N("taken away by Straznik") };

        private TabPage AccessPage()
        {
            TabPage p = new TabPage(L.T("Permissions"));
            SetupList(access, "App", 170, "Permission", 185, "State", 180, "Last used", 115, "Why it may be worth checking", 330);
            cmbAccess.DropDownStyle = ComboBoxStyle.DropDownList; cmbAccess.Width = 270; cmbAccess.Margin = new Padding(8, 8, 8, 0);
            cmbAccess.Items.AddRange(Filters.Select(f => (object)L.T(f)).ToArray()); cmbAccess.SelectedIndex = 0;
            cmbAccess.SelectedIndexChanged += delegate { ShowAccess(); };
            accessInfo.AutoSize = true; accessInfo.Margin = new Padding(8, 12, 0, 0);
            p.Controls.Add(access);
            chkTake.Text = L.T("Do not let new programs of unknown origin start with Windows"); chkTake.AutoSize = true; chkTake.Margin = new Padding(8, 8, 0, 4); chkTake.Checked = Trust.Get("AutoTake", 0) != 0; chkTake.Enabled = admin;
            chkTake.CheckedChanged += delegate { Trust.Set("AutoTake", chkTake.Checked ? 1 : 0); };
            btnTake.Enabled = btnGive.Enabled = false;
            access.SelectedIndexChanged += delegate { Access a = SelectedAccess(); btnTake.Enabled = TakeAway.Can(a); btnGive.Enabled = a != null && a.Taken != null; };
            p.Controls.Add(Bar(chkTake));
            p.Controls.Add(Bar(cmbAccess, Setup(btnTake, L.T("Take away"), delegate { Take(true); }), Setup(btnGive, L.T("Give back"), delegate { Take(false); }), Setup(btnSettings, L.T("Open in Windows Settings"), delegate { OpenSettings(); }), Setup(btnAccess, L.T("Refresh list"), delegate { RefreshAccess(); }), accessInfo));
            p.Controls.Add(Note(L.T("Ordinary programs can read all your files without any permission, and Windows has only one common camera, microphone and location switch for them. Apps from the Store have a switch of their own. Straznik can take away autostart and incoming connections, and give them back.")));
            access.DoubleClick += delegate { OpenSettings(); };
            return p;
        }

        // ---- protection built into Windows ----
        private TabPage WindowsPage()
        {
            TabPage p = new TabPage(L.T("Windows protection"));
            SetupList(shields, "Protection", 250, "State", 190, "What it does", 900);
            p.Controls.Add(shields);
            p.Controls.Add(Bar(Setup(btnShield, L.T("Turn on"), delegate { Shield(true); }), Setup(btnUnshield, L.T("Undo"), delegate { Shield(false); }),
                Setup(btnSecurity, L.T("Open Windows Security"), delegate { Sys.OpenAsUser("ms-settings:windowsdefender"); }), Setup(btnShields, L.T("Refresh list"), delegate { RefreshShields(); })));
            p.Controls.Add(Note(L.T("What the antivirus built into Windows does and what is turned off. Straznik works next to it: when it reports a program, it also asks Microsoft Defender about the file. Undo works only for what was turned on here.")));
            shields.SelectedIndexChanged += delegate { ShieldButtons(); };
            btnShield.Enabled = btnUnshield.Enabled = false;
            return p;
        }

        private void RefreshShields()
        {
            Run(delegate
            {
                Dictionary<string, object> d = Defender.Read(); bool home = (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "") as string ?? "").StartsWith("Core", StringComparison.Ordinal);
                List<Defender.Item> l = Defender.Items(d, home);
                Ui(delegate
                {
                    shields.BeginUpdate(); shields.Items.Clear();
                    foreach (Defender.Item i in l)
                    {
                        ListViewItem v = new ListViewItem(new string[] { L.T(i.Name), i.State, L.T(i.About) }); v.Tag = i; v.ToolTipText = L.T(i.About); v.UseItemStyleForSubItems = false;
                        v.SubItems[1].ForeColor = i.Good == true ? Color.ForestGreen : i.Good == false ? Color.DarkGoldenrod : SystemColors.WindowText;
                        shields.Items.Add(v);
                    }
                    shields.EndUpdate(); ShieldButtons();
                });
            }, null);
        }

        private Defender.Item SelectedShield() { return shields.SelectedItems.Count == 0 ? null : (Defender.Item)shields.SelectedItems[0].Tag; }
        private static string Mine(string setting) { return "TurnedOn" + setting; }      // remembers what was turned on here and what it was before

        private void ShieldButtons()
        {
            Defender.Item i = SelectedShield();
            btnShield.Enabled = i != null && i.CanTurnOn; btnUnshield.Enabled = i != null && i.Setting != null && Trust.Get(Mine(i.Setting), -1) >= 0;
        }

        private void Shield(bool on)
        {
            Defender.Item i = SelectedShield();
            if (i == null || i.Setting == null || NeedAdmin("--windows", "Changing Windows protection")) return;
            if (on && MessageBox.Show(this, L.F("Turn on: {0}?\n\n{1}\n\nYou can undo it here at any time.", L.T(i.Name), L.T(i.About)), "Straznik", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            btnShield.Enabled = btnUnshield.Enabled = false;
            Run(delegate
            {
                int before = Trust.Get(Mine(i.Setting), 0); object now;
                if (on && Defender.Read().TryGetValue(i.Setting, out now)) before = Convert.ToInt32(now);
                bool ok = Defender.Set(i.Setting, on ? 1 : before);
                if (ok) Trust.Set(Mine(i.Setting), on ? before : -1);
                Ui(delegate { status.Text = ok ? L.F(on ? "Turned on: {0}." : "Undone: {0}.", L.T(i.Name)) : L.T("Windows did not accept the change. Try it in Windows Security."); RefreshShields(); });
            }, delegate { RefreshShields(); });
        }

        // Asks the antivirus about a reported program and adds the answer to the report.
        private void AskDefender(Incident i)
        {
            if (!admin || i.Program.Windows) return;
            Defender.Verdict v = Defender.Scan(i.Program.Path, false, 120000);
            i.Antivirus = Defender.Text(v);
            try { Reports.Save(i); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            if (v.Answer != Defender.Answer.Found) return;
            Ui(delegate
            {
                Alert(L.F("High risk: {0}", i.Program.File), i.Antivirus);
                if (MessageBox.Show(this, i.Antivirus + "\n\n" + L.F("End {0} and let Microsoft Defender remove the file?\n\n{1}\n\nYou can restore it from quarantine in Windows Security.", i.Program.File, i.Program.Path), "Straznik", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
                End(i);
                Run(delegate { int n; string said; bool gone = Defender.Remove(i.Program.Path, 120000, out n, out said); Ui(delegate { status.Text = L.T(gone ? "Microsoft Defender removed the file." : "The file is still there. Open Windows Security to see why."); }); }, null);
            });
        }

        private void RefreshAccess()
        {
            if (reading) return;
            reading = true; accessInfo.Text = L.T("Checking...");
            Run(delegate { List<Access> l = AccessList.Collect(admin); Ui(delegate { reading = false; rights = l; ShowAccess(); ShowDetails(); }); }, delegate { reading = false; });
        }

        private void ShowAccess()
        {
            string f = Filters[Math.Max(0, cmbAccess.SelectedIndex)];
            List<Access> l = rights.Where(a => f == Filters[0] || f == Filters[1] && a.Doubt != null || a.State == f || a.What.StartsWith(f, StringComparison.Ordinal)).ToList();
            access.BeginUpdate(); access.Items.Clear();
            foreach (Access a in l)
            {
                ListViewItem v = new ListViewItem(new string[] { a.App, L.T(a.What), StateOf(a), When(a.Last), a.Doubt == null ? "" : L.T(a.Doubt) });
                v.Tag = a; v.ToolTipText = a.Path; if (a.Doubt != null) v.ForeColor = Color.DarkGoldenrod; else if (!a.Allowed) v.ForeColor = SystemColors.GrayText;
                access.Items.Add(v);
            }
            access.EndUpdate();
            accessInfo.Text = L.F("Shown: {0}, worth checking: {1}.", l.Count, l.Count(a => a.Doubt != null));
        }

        private static string StateOf(Access a) { return L.T(a.State) + (string.IsNullOrEmpty(a.Name) ? "" : ": " + a.Name); }
        private static string When(DateTime d) { return d == DateTime.MinValue ? "" : d.ToString("yyyy-MM-dd HH:mm"); }

        private Access SelectedAccess() { return access.SelectedItems.Count > 0 ? (Access)access.SelectedItems[0].Tag : null; }

        private void Take(bool away)
        {
            Access a = SelectedAccess();
            if (a == null || NeedAdmin("--permissions", "Changing permissions")) return;
            if (away && MessageBox.Show(this, L.F("Take this away from {0}: {1}?\n\n{2}\n\nThe program itself stays and works. You can give it back here.", a.App, L.T(a.What), a.Path), "Straznik", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            Run(delegate
            {
                bool ok = away ? TakeAway.Take(a) > 0 : TakeAway.GiveBack(a.Taken);
                Ui(delegate { status.Text = !ok ? L.T("Nothing was changed. Try it in Windows Settings.") : L.F(away ? "Taken away from {0}." : "Given back to {0}.", a.App); RefreshAccess(); });
            }, delegate { RefreshAccess(); });
        }

        private void OpenSettings()
        {
            Access a = SelectedAccess();
            if (a == null) { status.Text = L.T("Select a program first."); return; }
            if (a.Settings == null) { status.Text = L.T("Windows Settings has no page for this."); return; }
            Sys.OpenAsUser(a.Settings);
        }

        private void ShowCard(AppEntry a)
        {
            card.BeginUpdate(); card.Items.Clear();
            string family = a.Key.StartsWith("package:", StringComparison.Ordinal) ? a.Key.Substring(8) + "_" : null;
            List<Access> mine = rights.Where(x => x.Package ? family != null && x.Path.StartsWith(family, StringComparison.OrdinalIgnoreCase) : x.Path.StartsWith(a.Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)).ToList();
            foreach (Access x in mine.Where(x => x.Doubt != null)) Row(0, L.T(x.What), L.T(x.Doubt), x.Last, L.T("a guess"));
            if (family == null || AccessList.SeesAllFiles(a.Root)) Row(1, L.T("all your files"), L.T("can read them, like every ordinary program"), DateTime.MinValue, L.T("fact: how Windows works"));
            Row(1, L.T("internet"), cutOff.Any(x => x.StartsWith(a.Root.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) ? L.T("blocked by Straznik") : L.F("allowed, connections now: {0}", a.Conns), DateTime.MinValue, L.T("fact: Windows Firewall"));
            foreach (Access x in mine) Row(1, L.T(x.What), StateOf(x), x.Last, L.T("fact: Windows settings"));
            List<Activity.Row> did = activity.In(a.Root); int hosts = 0;
            Activity.Row update = Activity.Update(did); string seen = L.T("fact: seen by Straznik");
            if (update != null) Row(2, L.F("updated to version {0}", update.What.Substring(2)), "", update.First, seen);
            foreach (Activity.Row r in did.Where(r => r.What[0] != 'u'))
            {
                string w = r.What.Substring(2), more = update != null && r.First >= update.First ? L.T(", new since the last update") : "";
                if (r.What[0] == 'c') Row(2, L.T("change found by the scan"), w, r.Last, L.T("fact: scan of the app"));
                else if (r.What[0] == 'v')
                {
                    string[] v = w.Split('|'); if (v.Length != 2) continue;
                    Row(3, v[0] + ": " + (v[1][0] == 'r' ? L.F("read: {0}", L.T(v[1].Substring(2))) : L.T("sent to the internet, in total")), v[1][0] == 'r' ? L.F("files opened: {0}", r.Count) : GuardEngine.Size(r.Count), r.Last, seen);
                }
                else if (r.What[0] == 'r') Row(2, L.F("read: {0}", L.T(w)), L.F("files opened: {0}", r.Count) + more, r.Last, seen);
                else if (w.Length == 0) Row(2, L.T("sent to the internet, in total"), GuardEngine.Size(r.Count), r.Last, seen);
                else if (hosts++ < 20) Row(2, L.F("sent to {0}", L.T(w)), GuardEngine.Size(r.Count) + more, r.Last, seen);
            }
            if (did.Count == 0) Row(2, L.T("nothing recorded yet"), guard == null ? L.T("Turn on file protection to record it.") : "", DateTime.MinValue, "");
            card.EndUpdate();
        }

        private void Row(int group, string what, string state, DateTime last, string how)
        {
            ListViewItem v = new ListViewItem(new string[] { what, state, When(last), how }, card.Groups[group]);
            if (group == 0) v.ForeColor = Color.DarkGoldenrod;
            card.Items.Add(v);
        }

        private TabPage GuardPage()
        {
            TabPage p = new TabPage(L.T("File protection"));
            SetupList(events, "Time", 80, "Program", 190, "Risk", 110, "What happened", 380, "Status", 190);
            events.DoubleClick += delegate { OpenReport(); };
            events.SelectedIndexChanged += delegate
            {
                if (events.SelectedItems.Count > 0) btnTrust.Text = Trust.CanTrust(((Incident)events.SelectedItems[0].Tag).Program) ? L.T("Restore and trust") : L.T("Restore once");
            };
            chkDecoys.Text = L.T("Decoy files in Documents"); chkDecoys.AutoSize = true; chkDecoys.Margin = new Padding(12, 11, 0, 0); chkDecoys.Checked = Trust.Get("Decoys", 1) != 0; chkDecoys.Enabled = admin;
            chkDecoys.CheckedChanged += delegate { Trust.Set("Decoys", chkDecoys.Checked ? 1 : 0); if (!chkDecoys.Checked) Decoys.Remove(); else if (guard != null) Decoys.Place(); };
            guardInfo.AutoSize = true; guardInfo.Margin = new Padding(8, 12, 0, 0); guardInfo.Text = L.T("Protection is off.");
            // In the order of Reaction.WarnOnly, Freeze, Observe.
            cmbMode.DropDownStyle = ComboBoxStyle.DropDownList; cmbMode.Width = 300; cmbMode.Margin = new Padding(12, 8, 0, 0);
            cmbMode.Items.AddRange(new object[] { L.T("High risk: only warn"), L.T("High risk: freeze the program"), L.T("High risk: observe for a week, then ask") });
            mode = Trust.Mode; cmbMode.SelectedIndex = Math.Max(0, Math.Min(2, mode)); cmbMode.Enabled = admin;
            cmbMode.SelectionChangeCommitted += delegate { SetMode(cmbMode.SelectedIndex); };
            totals.Dock = DockStyle.Bottom; totals.AutoSize = false; totals.Height = 46; totals.Padding = new Padding(8, 6, 8, 0); totals.ForeColor = SystemColors.GrayText;
            p.Controls.Add(totals);
            p.Controls.Add(events);
            p.Controls.Add(Bar(
                Setup(btnReport, L.T("Open report"), delegate { OpenReport(); }),
                Setup(btnTrust, L.T("Restore and trust"), delegate { Incident i = SelectedIncident(); if (i != null) Restore(i); }),
                Setup(btnKill, L.T("End program"), delegate { Incident i = SelectedIncident(); if (i != null) End(i); }),
                Setup(btnShare, L.T("Save a copy without names"), delegate { Incident i = SelectedIncident(); if (i != null) Share(i); }),
                Setup(btnHash, L.T("Look up on VirusTotal"), delegate { Incident i = SelectedIncident(); if (i != null) LookUp(i); })));
            p.Controls.Add(Bar(Setup(btnGuard, L.T("Turn on protection"), delegate { if (guard == null) StartGuard(); else StopGuard(); }), cmbMode, chkDecoys));
            FlowLayoutPanel state = Bar(guardInfo); p.Controls.Add(state); state.BringToFront(); events.BringToFront();
            p.Controls.Add(Note(L.T("Watches which programs read saved passwords, keys, wallets and your documents, how much they send afterwards, and whether they encrypt your files. A frozen program can be restored without losing data.")));
            return p;
        }

        private TabPage SensorPage()
        {
            TabPage p = new TabPage(L.T("Camera and microphone"));
            SetupList(sensors, "Time", 80, "Program", 260, "Device", 110, "Decision", 200, "Reaction", 100, "Ended", 100);
            cmbSensors.DropDownStyle = ComboBoxStyle.DropDownList; cmbSensors.Width = 330; cmbSensors.Margin = new Padding(8, 8, 8, 0);
            cmbSensors.Items.AddRange(new object[] { L.T("Off: Windows decides"), L.T("Ask me every time"), L.T("Devices completely off") });
            cmbSensors.SelectedIndex = admin ? Trust.Get("Sensors", 0) : 0;
            cmbSensors.SelectionChangeCommitted += delegate { int m = cmbSensors.SelectedIndex; if (m != 0 && NeedAdmin("--sensors", "Guarding the camera and microphone")) { cmbSensors.SelectedIndex = 0; return; } if (admin) SetSensors(m); };
            sensorInfo.AutoSize = true; sensorInfo.Margin = new Padding(8, 12, 0, 0);
            p.Controls.Add(sensors);
            p.Controls.Add(Bar(cmbSensors, Setup(btnAllow, L.T("Allow this time"), delegate { SensorAsk a = SelectedAsk(); if (a != null) watch.Answer(a, true); }),
                Setup(btnDeny, L.T("Deny"), delegate { SensorAsk a = SelectedAsk(); if (a != null) watch.Answer(a, false); }), sensorInfo));
            p.Controls.Add(Note(L.T("Every time a program starts using the camera or microphone, Straznik freezes it and asks you. The microphone stays muted until you agree. No answer within a minute means no.")));
            return p;
        }

        // ---- the first start ----
        private static string WelcomeFile { get { return Path.Combine(Store.Dir, "welcome.txt"); } }

        public Form WelcomeWindow()
        {
            string[] titles = { L.T("What Straznik does"), L.T("What it does not do"), L.T("The first week") };
            string[] texts = {
                L.T("It shows which programs reach for your saved passwords, keys and documents, how much they send to the internet afterwards and whether they encrypt your files.\n\nIt can stop such a program. A stopped program loses nothing and can be let go again.\n\nThe Apps tab has a card for every app: what it may do and what it did. The camera and microphone can ask you every time."),
                L.T("It is not an antivirus. Keep yours on: Straznik works next to it.\n\nIt does not see what exactly was sent, because the connection is encrypted. It tells facts and guesses apart.\n\nIt reacts, it does not prevent: a fast program may send a little before it is stopped. It can also be wrong.\n\nNothing about you leaves this computer. There is no account and no statistics."),
                L.T("At first Straznik only watches. It stops at once only what can hardly be a mistake, such as a program encrypting your documents.\n\nAfter seven days it shows what it would have stopped, and you decide.\n\nFile protection needs administrator rights. You can turn it on in the File protection tab, or install Straznik in Settings so that it starts with Windows.") };
            Form f = new Form(); int at = 0;
            f.Text = "Straznik"; f.Icon = Icon; f.Font = Font; f.StartPosition = FormStartPosition.CenterScreen; f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ClientSize = new Size(600, 380);
            Label title = new Label(), text = new Label(); Button back = new Button(), next = new Button();
            title.Dock = DockStyle.Top; title.Height = 56; title.Padding = new Padding(20, 18, 20, 0); title.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
            text.Dock = DockStyle.Fill; text.Padding = new Padding(20, 8, 20, 0);
            Action show = delegate { title.Text = titles[at]; text.Text = texts[at]; back.Enabled = at > 0; next.Text = at < 2 ? L.T("Next") : L.T("Start"); };
            FlowLayoutPanel bar = Bar(Setup(back, L.T("Back"), delegate { at--; show(); }), Setup(next, L.T("Next"), delegate { if (at < 2) { at++; show(); } else f.Close(); }));
            bar.Dock = DockStyle.Bottom; f.AcceptButton = next;
            f.Controls.Add(text); f.Controls.Add(title); f.Controls.Add(bar); show();
            f.FormClosed += delegate { try { Directory.CreateDirectory(Store.Dir); File.WriteAllText(WelcomeFile, "seen"); } catch (IOException) { } catch (UnauthorizedAccessException) { } };
            return f;
        }

        // ---- telling the author about a problem ----
        // Written here and shown in full. Straznik sends nothing: you copy it if you want to.
        public string ProblemText()
        {
            Totals t = History.Count(DateTime.Now.AddDays(-30)); GuardSession g = guard;
            StringBuilder b = new StringBuilder();
            b.AppendLine("Straznik " + Application.ProductVersion + (Straznik.Setup.RunningInstalled ? ", installed" : ", portable") + (admin ? ", administrator" : ", ordinary user") + ", language " + L.Current);
            b.AppendLine("Windows " + Environment.OSVersion.Version + " " + (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows NT\CurrentVersion", "EditionID", "") as string) + ", .NET " + Environment.Version + ", processors " + Environment.ProcessorCount);
            b.AppendLine("Protection: " + (g == null ? "off" : "on, events " + g.Events + ", lost " + g.Lost + ", restarts " + g.Restarts + ", " + g.Diagnostics) + ", mode " + mode + ", camera and microphone " + (admin ? Trust.Get("Sensors", 0).ToString() : "?"));
            b.AppendLine("Last 30 days: hours " + t.Hours + ", warnings " + t.Warnings + ", frozen " + t.Frozen + ", would freeze " + t.Would + ", undone " + t.Undone + ", ended " + t.Ended);
            b.AppendLine("Checks that did not finish: " + Patience.Stuck + ", trusted programs: " + trusted.Items.Count);
            return new Reports.Mask(true, new string[0]).Text(b.ToString());
        }

        private void ShowProblem()
        {
            Form f = new Form(); f.Text = L.T("Report a problem"); f.Icon = Icon; f.Font = Font; f.StartPosition = FormStartPosition.CenterParent; f.ClientSize = new Size(720, 400); f.MinimizeBox = false;
            TextBox box = new TextBox(); box.Multiline = true; box.ScrollBars = ScrollBars.Vertical; box.Dock = DockStyle.Fill;
            box.Text = L.T("What happened:") + "\r\n\r\n\r\n" + L.T("What should have happened:") + "\r\n\r\n\r\n---\r\n" + ProblemText();
            FlowLayoutPanel bar = Bar(Setup(new Button(), L.T("Copy"), delegate { Clipboard.SetText(box.Text); status.Text = L.T("Copied."); }), Setup(new Button(), L.T("Open the project page"), delegate { Sys.OpenAsUser("https://github.com/Grypa-JJ/straznik/issues"); }));
            bar.Dock = DockStyle.Bottom;
            f.Controls.Add(box); f.Controls.Add(Note(L.T("Straznik sends nothing. This is all it would tell: no names of programs, files or people. Add your description, copy the text and paste it where you want. Everyone can read what you post on the project page."))); f.Controls.Add(bar);
            f.Show(this);
        }

        private TabPage SettingsPage()
        {
            TabPage p = new TabPage(L.T("Settings"));
            SetupList(trusted, "Trusted programs", 900);
            installInfo.AutoSize = true; installInfo.Margin = new Padding(8, 12, 0, 0);
            installInfo.Text = L.T(Straznik.Setup.RunningInstalled ? "Installed. Protection starts when you sign in." : Straznik.Setup.Installed ? "This is a portable copy. Another copy is installed." : "Not installed. Protection works only while this window is open.");
            cmbLang.DropDownStyle = ComboBoxStyle.DropDownList; cmbLang.Width = 130; cmbLang.Margin = new Padding(8, 8, 8, 0);
            cmbLang.Items.AddRange(new object[] { "English", "Polski" }); cmbLang.SelectedIndex = L.Current == "pl" ? 1 : 0;
            cmbLang.SelectionChangeCommitted += delegate { L.Save(cmbLang.SelectedIndex == 1 ? "pl" : "en"); status.Text = L.T("The language changes after Straznik is restarted."); };
            chkCat.Text = L.T("Show the cat"); chkCat.AutoSize = true; chkCat.Margin = new Padding(12, 11, 8, 0); chkCat.Checked = Look.Cat;
            chkCat.CheckedChanged += delegate { try { Look.Cat = chkCat.Checked; } catch (IOException) { } catch (UnauthorizedAccessException) { } Redraw(); };
            p.Controls.Add(trusted);
            p.Controls.Add(Bar(Setup(btnProblem, L.T("Report a problem"), delegate { ShowProblem(); }), Setup(btnForget, L.T("Delete what was recorded about apps"), delegate { activity.Forget(); ShowDetails(); status.Text = L.T("Deleted."); }), Setup(btnUntrust, L.T("Stop trusting"), delegate
            {
                if (trusted.SelectedItems.Count == 0) { status.Text = L.T("Select a program first."); return; }
                Trust.Remove((string)trusted.SelectedItems[0].Tag); ShowTrusted();
            })));
            p.Controls.Add(Bar(Setup(btnInstall, Straznik.Setup.Installed ? L.T("Update the installed copy") : L.T("Install and start with Windows"), delegate { InstallNow(); }),
                Setup(btnRemove, L.T("Uninstall"), delegate { UninstallNow(); }), Setup(btnNew, L.T("Check for a new version"), delegate { Sys.OpenAsUser(Release.Page); }), cmbLang, chkCat, installInfo));
            btnInstall.Enabled = !Straznik.Setup.RunningInstalled; btnRemove.Enabled = Straznik.Setup.Installed; btnUntrust.Enabled = admin;
            DateTime built = Release.Built();
            p.Controls.Add(Note(L.F("Version {0}, built on {1}. Straznik does not connect to the internet, so it cannot tell you about a new version. The button opens the page in your browser.", Application.ProductVersion, built == DateTime.MinValue ? "?" : built.ToLocalTime().ToString("yyyy-MM-dd"))));
            p.Controls.Add(Note(L.T("Installing copies Straznik to Program Files, where other programs cannot replace it, and starts it with Windows without asking for administrator rights each time.")));
            return p;
        }

        private void ShowTrusted()
        {
            trusted.Items.Clear();
            foreach (KeyValuePair<string, string> kv in Trust.All()) { ListViewItem i = new ListViewItem(kv.Value); i.Tag = kv.Key; i.ToolTipText = kv.Key; trusted.Items.Add(i); }
        }

        private void InstallNow()
        {
            if (MessageBox.Show(this, L.F("Install Straznik in {0} and start it with Windows?\n\nIt will run with administrator rights in the notification area and turn file protection on by itself.", Straznik.Setup.Folder), "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
            int rc = admin ? Program.InstallMode(null) : Elevate("--install " + Straznik.Setup.Me, true);
            if (rc != 0) { status.Text = L.T(rc == -1 || rc == 4 ? "Cancelled, nothing was changed." : "The installation failed."); return; }
            Single.Release();
            Straznik.Setup.StartTask();
            Close();
        }

        private void UninstallNow()
        {
            Elevate("--uninstall", false);      // asks first, then closes every running copy
        }

        private TabPage LivePage()
        {
            TabPage p = new TabPage(L.T("Live view"));
            SetupList(live, "Time", 80, "Program", 260, "What it read", 260, "Kind of data", 320);
            liveInfo.AutoSize = true; liveInfo.Margin = new Padding(8, 12, 0, 0); liveInfo.Text = L.T("Live view is off.");
            p.Controls.Add(live);
            p.Controls.Add(Bar(Setup(btnLive, L.T("Turn on live view"), delegate { if (session == null) StartLive(); else StopLive(); }), liveInfo));
            p.Controls.Add(Note(L.T("Shows which programs read computer identifiers from the registry and WMI. A single read is normal; a red row means several different reads at once. Direct Windows and TPM calls are not visible.")));
            return p;
        }

        private TabPage BlockedPage()
        {
            TabPage p = new TabPage(L.T("Blocked from internet"));
            SetupList(blocked, "Program", 900);
            p.Controls.Add(blocked);
            p.Controls.Add(Bar(Setup(btnUnblock, L.T("Restore internet"), delegate { UnblockSelected(); })));
            p.Controls.Add(Note(L.T("Blocks are ordinary Windows Firewall rules. When a blocked app is updated, Straznik running as administrator blocks its new files too.")));
            return p;
        }

        // ---- app list ----
        private AppEntry Selected() { return apps.SelectedItems.Count == 0 ? null : apps.SelectedItems[0].Tag as AppEntry; }

        private void RefreshApps(bool autoScan)
        {
            if (refreshing) return;
            refreshing = true;
            bool first = !File.Exists(WatchFile);
            Run(delegate
            {
                List<AppEntry> l = Sys.Apps();
                Dictionary<string, ScanResult> snaps = new Dictionary<string, ScanResult>();
                foreach (AppEntry a in l) if (!snaps.ContainsKey(a.Key)) snaps[a.Key] = Store.Load(a.Key);
                List<string> renewed = new List<string>(), added = Autostart.Added(Autostart.Snapshot(), admin);
                List<Access> taken = admin && Trust.Get("AutoTake", 0) != 0 ? TakeAway.TakeNew(added, Trust.IsTrusted) : new List<Access>();
                if (admin) try { renewed = Firewall.Renew(l); } catch (InvalidOperationException) { }
                List<string> bl = Firewall.Blocked();
                Ui(delegate
                {
                    refreshing = false;
                    if (first && !File.Exists(WatchFile))
                    {
                        // The app that started this project is watched from the first run.
                        foreach (AppEntry a in l) if (a.Key.IndexOf("claude", StringComparison.OrdinalIgnoreCase) >= 0) watched.Add(a.Key);
                        SaveWatched();
                    }
                    cutOff = bl; Fill(l, snaps, bl); RefreshAccess(); activity.Save();
                    foreach (string n in renewed) Alert(L.F("Block renewed: {0}", n), L.T("The app was updated, so Straznik blocked its new files from the internet too."));
                    if (added.Count > 0) ShowAdded(added);
                    foreach (Access a in taken) Alert(L.F("Autostart taken away: {0}", a.App), L.F("{0} You can give it back in the Permissions tab.", L.T(a.Doubt)));
                    if (autoScan) foreach (AppEntry a in l) if (watched.Contains(a.Key) && NeedsScan(a, snaps[a.Key])) Enqueue(a);
                });
            }, delegate { refreshing = false; });
        }

        private static bool NeedsScan(AppEntry a, ScanResult snap)
        {
            if (snap == null || !snap.Root.Equals(a.Root, StringComparison.OrdinalIgnoreCase)) return true;
            try { return a.MainExe != null && File.GetLastWriteTime(a.MainExe) > snap.When; } catch (IOException) { return false; }
        }

        private void Fill(List<AppEntry> l, Dictionary<string, ScanResult> snaps, List<string> bl)
        {
            AppEntry sel = Selected();
            filling = true;
            apps.BeginUpdate(); apps.Items.Clear();
            ratings = snaps; int show = cmbApps.SelectedIndex;
            foreach (AppEntry a in l.Where(a => show <= 0 || show == 1 && (a.Host != null || Ai.Is(a.MainExe)) || show == 2 && a.Pids.Count > 0 || show == 3 && watched.Contains(a.Key)))
            {
                ListViewItem i = new ListViewItem(a.Name);
                i.Tag = a; i.ToolTipText = a.Root; i.UseItemStyleForSubItems = false;
                i.SubItems.Add(a.Pids.Count > 0 ? L.T("running") : "");
                i.SubItems.Add(a.Conns > 0 ? a.Conns.ToString() : "");
                i.SubItems.Add(""); i.SubItems.Add("");
                ScanResult s = snaps[a.Key];
                if (s != null) SetResult(i, s);
                i.Checked = watched.Contains(a.Key);
                apps.Items.Add(i);
                if (sel != null && sel.Root == a.Root) i.Selected = true;
            }
            apps.EndUpdate();
            filling = false;
            list = l;
            blocked.Items.Clear();
            foreach (string b in bl)
            {
                ListViewItem i = new ListViewItem(b + (File.Exists(b) ? "" : "   " + L.T("(file no longer exists: the app was updated or removed)")));
                i.Tag = b; blocked.Items.Add(i);
            }
            if (!scanning) status.Text = L.F("Apps listed: {0}, running: {1}, watched: {2}.", l.Count, l.Count(a => a.Pids.Count > 0), l.Count(a => watched.Contains(a.Key)));
        }

        private static void SetResult(ListViewItem i, ScanResult s)
        {
            i.SubItems[3].Text = L.T(s.Level.ToString().ToLowerInvariant());
            i.SubItems[3].ForeColor = s.Level == Level.Red ? Color.Firebrick : s.Level == Level.Yellow ? Color.DarkGoldenrod : Color.ForestGreen;
            i.SubItems[4].Text = s.When.ToString("yyyy-MM-dd HH:mm");
        }

        private void ShowDetails()
        {
            AppEntry a = Selected();
            if (a == null) return;
            ShowCard(a);
            string t;
            if (!reports.TryGetValue(a.Key, out t))
            {
                ScanResult s = Store.Load(a.Key);
                if (s == null) t = a.Name + "\r\n\r\n" + L.T("Not scanned yet.") + "\r\n" + L.F("Folder: {0}", a.Root);
                else { Scanner.Evaluate(s, null); t = Scanner.Report(s); }
            }
            details.Text = t;
        }

        // ---- scanning (one app at a time) ----
        private void Enqueue(AppEntry a)
        {
            if (queue.Any(x => x.Root == a.Root)) return;
            queue.Enqueue(a);
            if (!scanning) Next();
        }

        private void Next()
        {
            if (queue.Count == 0) { scanning = false; status.Text = L.T("Scanning finished."); return; }
            scanning = true;
            AppEntry a = queue.Dequeue();
            status.Text = L.F("Scanning: {0}...", a.Name);
            Run(delegate
            {
                ScanResult prev = Store.Load(a.Key);
                ScanResult r = Scanner.Scan(a.Key, a.Name, a.Root, delegate(int d, int n)
                {
                    Ui(delegate { status.Text = L.F("Scanning: {0} ({1} of {2} files)...", a.Name, d, n); });
                }, stop.Token);
                Scanner.Evaluate(r, prev);
                Store.Save(r); foreach (string c in r.Changes) activity.Found(r.Root, c, DateTime.Now);
                string text = Scanner.Report(r) + L.F("Signature of the main program: {0}", Sys.Signature(a.MainExe)) + "\r\n";
                Ui(delegate
                {
                    reports[a.Key] = text;
                    foreach (ListViewItem i in apps.Items) if (((AppEntry)i.Tag).Root == a.Root) SetResult(i, r);
                    AppEntry sel = Selected();
                    if (sel != null && sel.Root == a.Root) details.Text = text;
                    if (r.Changes.Count > 0) Alert(L.F("{0}: something suspicious was added", a.Name), r.Changes[0]);
                    else if (r.Level == Level.Red && (prev == null || prev.Level != Level.Red)) Alert(L.F("{0}: rated red", a.Name), r.Reasons[0]);
                    Next();
                });
            }, delegate { Next(); });
        }

        private void Alert(string title, string text)
        {
            tray.ShowBalloonTip(10000, title, text.Length > 240 ? text.Substring(0, 240) + "..." : text, ToolTipIcon.Warning);
        }

        private void ShowAdded(List<string> added)
        {
            foreach (string a in added)
            {
                string[] c = a.Split('\t');
                ListViewItem v = new ListViewItem(new string[] { DateTime.Now.ToString("HH:mm:ss"), c[1], L.T("information"), L.F("New in autostart ({0}): {1}", L.T(c[0]), c[2]), "" });
                Incident i = new Incident(); i.When = DateTime.Now; i.Program = new ProgramFacts(); i.Program.File = c[1]; i.Program.Path = ""; v.Tag = i; v.ToolTipText = c[2];
                events.Items.Insert(0, v);
            }
            ShowDuty();
            string[] f = added[0].Split('\t');
            Alert(L.F("New in autostart: {0}", added.Count), L.T(f[0]) + ": " + f[1] + " " + f[2]);
        }

        // ---- administrator rights ----
        private bool NeedAdmin(string arg, string what)
        {
            if (admin) return false;
            if (MessageBox.Show(this, L.F("{0} needs administrator rights. Restart Straznik as administrator?", L.T(what)), "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && Elevate(arg, false) == 0) { Single.Release(); Close(); }
            return true;
        }

        // ---- file protection ----
        private void StartGuard()
        {
            if (NeedAdmin("--guard", "File protection")) return;
            try
            {
                GuardSession g = new GuardSession("StraznikGuard", Trust.IsTrusted, OnIncident);
                g.Trouble = delegate(string t) { Ui(delegate { guardInfo.Text = (g.Restarts == 0 ? "! " : "") + t; Alert("Straznik", t); }); };
                g.Log = activity;
                g.Start();
                guard = g; counted = DateTime.Now;
                if (mode == Reaction.Observe && Trust.ObserveSince == 0) SetMode(Reaction.Observe);
                if (chkDecoys.Checked) Decoys.Place();
                btnGuard.Text = L.T("Turn off protection"); guardInfo.Text = L.T("Protection is on."); ShowDuty();
            }
            catch (Win32Exception ex) { guardInfo.Text = L.F("Protection could not be turned on: {0}", ex.Message); }
        }

        private void StopGuard()
        {
            guard.Dispose(); guard = null; activity.Save();
            btnGuard.Text = L.T("Turn on protection"); guardInfo.Text = L.T("Protection is off."); ShowDuty();
        }

        private void OnIncident(Incident i)      // called from the guard thread: react first, inform later
        {
            bool freeze = Reaction.Freezes(i, mode), would = !freeze && i.Risk == Risk.Block && mode == Reaction.Observe;
            if (freeze) Blocker.Block(i);
            else i.Actions.Add(L.T(would ? "Straznik is still observing, so it only noted that it would have frozen this program." : i.Risk == Risk.Block ? "Automatic freezing is off, so nothing was blocked." : "Nothing was blocked: the score is below the blocking threshold."));
            i.StartedBy = Sys.PathOf(Sys.ParentOf(i.Pid));
            try { Reports.Save(i); History.Add(i, i.Frozen ? "frozen" : would ? "would freeze" : "not blocked"); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Ui(delegate
            {
                string main = Plain.What(i);
                ListViewItem v = new ListViewItem(new string[] { i.When.ToString("HH:mm:ss"), i.Program.File, L.T(i.Risk == Risk.Block ? "high" : "warning") + " (" + i.Score + ")", main, L.T(i.Frozen ? "frozen" : freeze ? "not frozen, see report" : would ? "would freeze" : "not blocked") });
                v.Tag = i; v.ToolTipText = i.Program.Path;
                v.ForeColor = i.Risk == Risk.Block ? Color.Firebrick : Color.DarkGoldenrod;
                events.Items.Insert(0, v);
                Alert(L.F(i.Frozen ? "Frozen: {0}" : i.Risk == Risk.Block ? "High risk: {0}" : "Warning: {0}", i.Program.File), main + " " + Plain.Step(i));
                if (i.Frozen) Ask(i);
                ShowTotals(); ShowDuty();
            });
            Run(delegate { AskDefender(i); }, null);
        }

        private void SetMode(int m)
        {
            mode = m; Trust.Mode = m; cmbMode.SelectedIndex = m;
        }

        private void ShowTotals()
        {
            Totals t = History.Count(DateTime.Now.AddDays(-30));
            totals.Text = L.F("Last 30 days: protection on for {0} h, warnings {1}, frozen {2}, would have been frozen {3}. You undid {4} and ended {5}. These numbers never leave this computer.", t.Hours, t.Warnings, t.Frozen, t.Would, t.Undone, t.Ended);
        }

        // After a week of observation: shows what would have been frozen and lets the user decide.
        private void Review()
        {
            if (review != null || mode != Reaction.Observe || !admin || !Reaction.Over(Trust.ObserveSince, Reaction.Today)) return;
            review = ReviewWindow(History.WouldFreeze(DateTime.Now.Date.AddDays(Math.Min(0, Trust.ObserveSince - Reaction.Today))));
            review.FormClosed += delegate { if (mode == Reaction.Observe) SetMode(Reaction.Observe); review = null; };       // closing the window means: keep observing
            review.Show();
        }

        public Form ReviewWindow(Dictionary<string, int> found)
        {
            Form f = new Form();
            f.Text = L.T("Straznik: the week of observation is over"); f.Icon = Icon; f.Font = Font; f.StartPosition = FormStartPosition.CenterScreen; f.ClientSize = new Size(760, 420); f.MinimizeBox = false;
            Label l = new Label(); l.Dock = DockStyle.Top; l.Height = 96; l.Padding = new Padding(16, 12, 16, 0);
            l.Text = found.Count == 0 ? L.T("Straznik would not have frozen any other program. You can safely let it freeze high-risk programs by itself.")
                : L.T("Straznik would have frozen the programs below. Tick the ones you know: it will leave them alone. If you do not know one, scan the computer with an antivirus.\n\nPrograms that run scripts cannot be ticked, because any script could then use that trust.");
            ListView v = new ListView(); SetupList(v, "Program", 180, "Location", 440, "How many times", 110); v.CheckBoxes = true;
            foreach (KeyValuePair<string, int> x in found.OrderByDescending(x => x.Value))
            {
                ListViewItem i = new ListViewItem(new string[] { Path.GetFileName(x.Key), x.Key, x.Value.ToString() }); i.Tag = x.Key;
                v.Items.Add(i);
            }
            v.ItemCheck += delegate(object o, ItemCheckEventArgs e)
            {
                string path = (string)v.Items[e.Index].Tag;
                if (e.NewValue == CheckState.Checked && (!File.Exists(path) || !Trust.CanTrust(Facts.OfFile(path)))) e.NewValue = CheckState.Unchecked;
            };
            FlowLayoutPanel bar = Bar(
                Setup(new Button(), L.T("Freeze from now on"), delegate { foreach (ListViewItem i in v.CheckedItems) Trust.Add(Facts.OfFile((string)i.Tag)); ShowTrusted(); SetMode(Reaction.Freeze); f.Close(); }),
                Setup(new Button(), L.T("Observe for another week"), delegate { SetMode(Reaction.Observe); f.Close(); }),
                Setup(new Button(), L.T("Only warn"), delegate { SetMode(Reaction.WarnOnly); f.Close(); }));
            bar.Dock = DockStyle.Bottom;
            f.Controls.Add(v); f.Controls.Add(l); f.Controls.Add(bar);
            return f;
        }

        private void AddOld(string[] h)
        {
            Incident i = History.Parse(h);
            if (i == null) return;
            ListViewItem v = new ListViewItem(new string[] { h[0].Substring(5, 11), i.Program.File, L.T(i.Risk == Risk.Block ? "high" : "warning") + " (" + h[3] + ")", h[4], L.T(h[5]) + " (" + L.T("earlier") + ")" });
            v.Tag = i; v.ToolTipText = h[1]; v.ForeColor = SystemColors.GrayText;
            events.Items.Insert(0, v);
        }

        internal Form Ask(Incident i)
        {
            Form f = new Form(); f.Text = L.T("Straznik froze a program"); f.Icon = Icon; f.Font = Font;
            Scene s = new Scene(); s.Mood = Mood.Alarm; s.Held = Held.Program; s.Name = i.Program.File; s.Head = Plain.What(i);
            s.Text = Plain.Means(i) + "\r\n\r\n" + L.F("What to do now: {0}", Plain.Step(i)) + "\r\n\r\n" + L.F("The program is paused. File: {0}", i.Program.Path);
            // No button gets the keyboard: an Enter meant for something else does nothing.
            s.Choices.Add(new Choice(L.T("End program"), delegate { if (TooSoon) return; End(i); f.Close(); }, true, false));
            s.Choices.Add(new Choice(L.T("Keep frozen"), delegate { if (TooSoon) return; f.Close(); }));
            s.Choices.Add(new Choice(Trust.CanTrust(i.Program) ? L.T("Restore and trust") : L.T("Restore once"), delegate { if (TooSoon) return; if (Restore(i)) f.Close(); }));
            s.Choices.Add(new Choice(L.T("Open report"), delegate { if (!TooSoon) Open(i); }));
            Sheet.Fill(f, s);
            f.FormClosed += delegate { questionsChanged = Environment.TickCount; };
            questionsChanged = Environment.TickCount; f.Show();
            return f;
        }

        private Incident SelectedIncident()
        {
            if (events.SelectedItems.Count == 0) { status.Text = L.T("Select an event first."); return null; }
            return (Incident)events.SelectedItems[0].Tag;
        }

        private void SetStatus(Incident i, string text)
        {
            foreach (ListViewItem v in events.Items) if (v.Tag == i) v.SubItems[4].Text = text;
            ShowDuty();
        }

        private bool Restore(Incident i)
        {
            if (i.Program.Path.Length == 0 || !File.Exists(i.Program.Path)) { status.Text = L.T("The program no longer exists."); return false; }
            if (i.Program.Signature == null) i.Program = Facts.OfFile(i.Program.Path);        // an event from the history
            bool trust = Trust.CanTrust(i.Program);
            string q = trust ? L.F("Restore {0} and stop checking it?\n\n{1}\n\nStraznik will no longer warn about this program or block it. Do this only if you know it.", i.Program.File, i.Program.Path)
                : L.F("Let {0} continue this one time?\n\n{1}\n\nThis program runs scripts or commands of other programs, so Straznik will keep checking it next time.", i.Program.File, i.Program.Path);
            if (MessageBox.Show(this, q, "Straznik", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            try
            {
                bool was = i.Frozen;
                if (trust) { Trust.Add(i.Program); ShowTrusted(); } else if (guard != null) guard.AllowOnce(i.Pid, i.Program.Path);
                Firewall.UnblockExe(i.Program.Path);
                if (i.Frozen) { i.Frozen = false; Blocker.ResumeAll(i); }
                SetStatus(i, L.T(trust ? "restored, trusted" : "restored once"));
                History.Decide(i, was ? "undone" : "trusted"); ShowTotals();
                return true;
            }
            catch (Exception ex) { status.Text = L.F("Error: {0}", ex.Message); return false; }
        }

        // Only the hash is looked up, and only when you click: the file itself never leaves the computer.
        private void LookUp(Incident i)
        {
            if (!File.Exists(i.Program.Path)) { status.Text = L.T("The program no longer exists."); return; }
            string hash;
            using (System.Security.Cryptography.SHA256 sha = new System.Security.Cryptography.SHA256Cng())
            using (FileStream fs = new FileStream(i.Program.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                hash = BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "").ToLowerInvariant();
            if (MessageBox.Show(this, L.F("Open virustotal.com with the fingerprint of {0}?\n\n{1}\n\nThe site will see this fingerprint and your IP address, but not the file.", i.Program.File, hash), "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes) Sys.OpenAsUser("https://www.virustotal.com/gui/file/" + hash);
        }

        private void End(Incident i)
        {
            bool ok = Blocker.KillAll(i);
            i.Frozen = false;
            if (ok) { History.Decide(i, "ended"); ShowTotals(); }
            SetStatus(i, L.T(ok ? "ended" : "already gone"));
        }

        private void OpenReport() { Incident i = SelectedIncident(); if (i != null) Open(i); }

        private void Open(Incident i)
        {
            // The path comes from a file that other programs may be able to change, so only a report is opened, never a program.
            if (i.ReportPath == null || !i.ReportPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) || !File.Exists(i.ReportPath)) { status.Text = L.T("The report file does not exist."); return; }
            Sys.OpenAsUser(i.ReportPath);
        }

        // For showing the report to someone else: no file names, no user name.
        private void Share(Incident i)
        {
            string from = Reports.WithoutNames(i.ReportPath);
            if (from == null || !File.Exists(from)) { status.Text = L.T("The report file does not exist."); return; }
            using (SaveFileDialog d = new SaveFileDialog())
            {
                d.Filter = "HTML (*.html)|*.html"; d.FileName = "Straznik " + Path.GetFileNameWithoutExtension(i.Program.File) + " " + i.When.ToString("yyyy-MM-dd") + ".html";
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { File.Copy(from, d.FileName, true); status.Text = L.F("Saved: {0}", d.FileName); }
                catch (IOException ex) { status.Text = L.F("Error: {0}", ex.Message); } catch (UnauthorizedAccessException ex) { status.Text = L.F("Error: {0}", ex.Message); }
            }
        }

        private void OnClosingWindow(object sender, FormClosingEventArgs e)
        {
            List<Incident> frozen = events.Items.Cast<ListViewItem>().Select(v => (Incident)v.Tag).Where(i => i.Frozen).ToList();
            if (frozen.Count == 0 || pretend || e.CloseReason == CloseReason.WindowsShutDown) return;
            DialogResult r = MessageBox.Show(this, L.F("Frozen programs: {0}.\n\nYes: end them.\nNo: let them continue without protection.\nCancel: keep Straznik open.", string.Join(", ", frozen.Select(i => i.Program.File).Distinct().ToArray())),
                "Straznik", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            foreach (Incident i in frozen) if (r == DialogResult.Yes) End(i); else { i.Frozen = false; Blocker.ResumeAll(i); }
        }

        // ---- commands from web pages ----
        private void StartLure()
        {
            lure = new LureGuard();
            lure.Ask = delegate(Caught c) { Ui(delegate { LureQuestion(c); }); };
            lure.Tell = delegate(Caught c) { Ui(delegate { Alert(L.T("You are about to run a command from a web page"), L.T("It gets a program from the internet and runs it at once. Many honest programs are installed this way, but paste it only if you trust the page.")); }); };
            lure.Start();
        }

        private readonly Dictionary<Form, Action> lures = new Dictionary<Form, Action>(); private Form taken;          // open questions, and the one about a command that does not run yet

        internal Form LureQuestion(Caught c)
        {
            if (c.Pid == 0 && taken != null) { taken.Activate(); return taken; }           // a page that copies again and again gets one window
            if (taken != null) { Form old = taken; lures[old](); old.Close(); }                       // it runs already, so the older question is answered
            bool runs = c.Pid != 0, answered = false; string from = c.From == null ? L.T("a program") : Path.GetFileName(c.From);
            Form f = new Form(); f.Text = L.T("Stop: somebody wants you to run a command on this computer"); f.Icon = Icon; f.Font = Font;
            Scene s = new Scene(); s.Mood = Mood.Alarm; s.Held = Held.Paper; s.Head = f.Text;
            s.Text = (runs ? L.F(c.Frozen ? "{0} was started with a command copied from {1}. Straznik paused it." : "{0} was started with a command copied from {1}. Straznik could not pause it.", Path.GetFileName(c.Path), from)
                    : L.F(c.Taken ? "The command below was copied from {0} and was about to be pasted where it runs. Straznik took it off the clipboard." : "The command below was copied from {0} and is about to be pasted where it runs.", from))
                + (c.Site == null ? "" : " " + L.F("The page: {0}.", c.Site)) + "\r\n\r\n" + L.T("A real CAPTCHA, browser update or repair page never asks you to press Windows+R or to paste a command. This is a common way of stealing passwords.")
                + "\r\n\r\n" + string.Join("\r\n", c.What.Why.Select(x => "\u2022 " + L.T(x)).ToArray());
            s.Code = System.Text.RegularExpressions.Regex.Replace(c.Text.Length > 3000 ? c.Text.Substring(0, 3000) + "..." : c.Text, @"\s{3,}", "   ");
            Action<bool> say = delegate(bool allow)
            {
                if (answered) return; answered = true;
                if (LureAnswered != null) LureAnswered(c, allow);
                if (!allow) LureGuard.Deny(c); else if (lure != null) lure.Allow(c);
                NoteLure(c, from, allow ? L.N("allowed by you") : runs ? "ended" : L.N("taken off the clipboard"));
            };
            s.Choices.Add(new Choice(L.T(runs ? "End it" : "Keep it away"), delegate { if (TooSoon) return; say(false); f.Close(); }, true, true));
            s.Choices.Add(new Choice(L.T(runs ? "Let it run, I trust it" : "Give it back, I trust it"), delegate { if (TooSoon) return; say(true); f.Close(); }));
            Sheet.Fill(f, s);
            f.FormClosing += delegate(object o, FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing && !answered && TooSoon) e.Cancel = true; };
            f.FormClosed += delegate { lures.Remove(f); if (taken == f) taken = null; questionsChanged = Environment.TickCount; say(false); ShowDuty(); };           // closing the window, or Straznik, means no
            lures[f] = delegate { say(false); }; if (!runs) taken = f;
            questionsChanged = Environment.TickCount; f.Show(); ShowDuty();
            return f;
        }

        internal Action<Caught, bool> LureAnswered;          // for tests

        // The command itself is not kept: it could contain anything.
        private void NoteLure(Caught c, string from, string result)
        {
            Incident i = new Incident(); i.When = c.When; i.Risk = Risk.Block; i.Score = 100; i.Program = new ProgramFacts(); i.Program.File = c.Path == null ? from : Path.GetFileName(c.Path);
            i.Program.Path = "";                              // so that no button of this list trusts, ends or blocks the browser or PowerShell because of one command
            string main = c.Site == null ? L.F("A command copied from {0} was about to run.", from) : L.F("A command copied from {0} ({1}) was about to run.", from, c.Site);
            ListViewItem v = new ListViewItem(new string[] { i.When.ToString("HH:mm:ss"), i.Program.File, L.T("high") + " (100)", main, L.T(result) }); v.Tag = i; v.ToolTipText = c.Path ?? c.From ?? ""; v.ForeColor = Color.Firebrick;
            events.Items.Insert(0, v); ShowDuty();
            if (start == "--shot") return;
            try { History.Add(i, result, main); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        // ---- camera and microphone ----
        internal ListView SensorList { get { return sensors; } }         // for the test on real devices

        internal void SetSensors(int mode)
        {
            StopSensors();
            Trust.Set("Sensors", mode);
            cmbSensors.SelectedIndex = mode;
            if (mode != 2) Devices.Recover();
            if (mode == 0) { MicCover.Recover(); sensorInfo.Text = ""; return; }
            if (mode == 2)
            {
                int cams = Devices.Cameras().Count, mics = Devices.Microphones().Count;
                int c = Devices.Disable(Devices.Cameras()), m = Devices.Disable(Devices.Microphones());
                sensorInfo.Text = L.F("Turned off: cameras {0} of {1}, microphones {2} of {3}.", c, cams, m, mics);
                if (m < mics) sensorInfo.Text += " " + L.T("The others are muted.");
                micLock = new MicLock(delegate { Ui(MicTampered); });
                return;
            }
            List<Microsoft.Win32.RegistryKey> hives = Consent.Hives();
            LiveUses live = new LiveUses();
            watch = new SensorWatch(hives, Consent.Store, live, new RealHands(hives, Consent.Store, live, delegate { Ui(MicTampered); }), delegate(SensorAsk a) { Ui(delegate { OnSensor(a); }); });
            watch.Ready = delegate(LiveUses l) { if (!l.Camera || !l.Microphone) Ui(delegate { sensorInfo.Text = L.T("This Windows does not report every use directly, so a program may be stopped late or not at all. To be sure, turn the devices off."); }); };
            watch.Start();
            sensorInfo.Text = L.T("The microphone is muted. Straznik is watching both devices."); ShowDuty();
        }

        private void StopSensors()
        {
            if (watch != null) { watch.Dispose(); watch = null; }
            if (micLock != null) { micLock.Dispose(); micLock = null; }
            if (admin && Trust.Get("Sensors", 0) == 2) Devices.Recover();
        }

        private void MicTampered()
        {
            if (DateTime.Now - tamperTold < TimeSpan.FromMinutes(5)) return;
            tamperTold = DateTime.Now;
            Alert(L.T("The microphone was switched on"), L.T("Something turned the microphone on without your consent in Straznik. It was muted again. If it was you, change the mode in the Camera and microphone tab."));
        }

        private SensorAsk SelectedAsk()
        {
            SensorAsk a = sensors.SelectedItems.Count == 0 ? null : (SensorAsk)sensors.SelectedItems[0].Tag;
            if (a == null || a.State == AskState.Ended || watch == null) { status.Text = L.T("Select a use that is still going on."); return null; }
            return a;
        }

        private static string Decision(SensorAsk a)
        {
            if (a.Stuck) return L.T("denied, still frozen");
            return a.State == AskState.Asking ? L.T("waiting for you") : a.State == AskState.Allowed ? L.T("allowed") : a.State == AskState.Denied ? L.T("denied") : "";
        }

        private void OnSensor(SensorAsk a)
        {
            ListViewItem v = sensors.Items.Cast<ListViewItem>().FirstOrDefault(x => x.Tag == a);
            if (v == null)
            {
                v = new ListViewItem(new string[] { a.Asked.ToString("HH:mm:ss"), a.Name, L.T(a.Use.Camera ? "camera" : "microphone"), "", a.ReactionMs + " ms", "" });
                v.Tag = a; v.ToolTipText = a.Use.App;
                sensors.Items.Insert(0, v);
            }
            if (a.State == AskState.Ended) v.SubItems[5].Text = DateTime.Now.ToString("HH:mm:ss"); else v.SubItems[3].Text = Decision(a);
            Form f;
            if (a.State == AskState.Asking) questions[a] = Question(a);
            else if (questions.TryGetValue(a, out f)) { questions.Remove(a); f.Close(); }
            ShowDuty();
            if (a.State == AskState.Denied && a.Quiet) Alert(L.F("Denied again: {0}", a.Name), L.T("The program tried again within a minute of your refusal."));
        }

        // A question can appear right under the mouse, or be uncovered when the one above it closes. A click or a key meant for something else must not
        // answer it, so for a moment nothing counts.
        private int questionsChanged;
        private bool TooSoon { get { return unchecked((uint)(Environment.TickCount - questionsChanged)) < 700; } }
        internal Action<SensorAsk, bool> Answered;           // for tests

        internal Form Question(SensorAsk a)
        {
            string path = a.Pids.Select(p => Sys.PathOf(p)).FirstOrDefault(p => p != null);
            Form f = new Form(); f.Text = L.T(a.Use.Camera ? "Camera: allow?" : "Microphone: allow?"); f.Icon = Icon; f.Font = Font;
            Scene s = new Scene(); s.Later = true; s.Mood = Mood.Ask; s.Held = a.Use.Camera ? Held.Camera : Held.Microphone;
            s.Head = L.F(a.Use.Camera ? "{0} wants to use the camera." : "{0} wants to use the microphone.", a.Name);
            s.Text = (path ?? a.Use.App) + "\r\n" + Plain.Signed(Sys.Signature(path)) + "\r\n\r\n" + L.T(a.Frozen ? "The program is paused until you decide." : "This is a part of Windows or a protected program, so it was not paused.");
            s.Choices.Add(new Choice(L.T("Allow this time"), delegate { if (!TooSoon) Answer(a, true); }));
            s.Choices.Add(new Choice(L.T("Deny"), delegate { if (!TooSoon) Answer(a, false); }, true, true));         // an accidental Enter means no
            s.Choices.Add(new Choice(L.T("End program"), delegate { if (TooSoon) return; foreach (int p in a.Pids) { string x = Sys.PathOf(p); if (x != null) Blocker.Kill(p, x); } Answer(a, false); }));
            Action<string> note = Sheet.Fill(f, s);
            System.Windows.Forms.Timer t = new System.Windows.Forms.Timer(); t.Interval = 500;
            Action left = delegate { note(L.F("Without an answer it will be denied in {0} s.", Math.Max(0, SensorGate.AskSeconds - (int)(DateTime.Now - a.Asked).TotalSeconds))); };
            t.Tick += delegate { left(); }; left(); t.Start();
            f.FormClosing += delegate(object o, FormClosingEventArgs e) { if (e.CloseReason == CloseReason.UserClosing && a.State == AskState.Asking && TooSoon) e.Cancel = true; };
            f.FormClosed += delegate { t.Dispose(); questionsChanged = Environment.TickCount; if (a.State == AskState.Asking) Answer(a, false); };
            questionsChanged = Environment.TickCount; f.Show();
            return f;
        }

        private void Answer(SensorAsk a, bool allow) { if (Answered != null) Answered(a, allow); if (watch != null) watch.Answer(a, allow); }

        // ---- live view ----
        private void StartLive()
        {
            if (NeedAdmin("--live", "The live view")) return;
            try
            {
                tracker = new LiveTracker(Sys.PathOf, Sys.ParentOf, delegate(string p) { return Facts.OfFile(p).Windows; });
                LiveSession s = new LiveSession(OnHit);
                s.Start();
                session = s;
                btnLive.Text = L.T("Turn off live view"); liveInfo.Text = L.F("Live view is on since {0}.", DateTime.Now.ToString("HH:mm"));
            }
            catch (Win32Exception ex) { liveInfo.Text = L.F("The live view could not be turned on: {0}", ex.Message); }
        }

        private void StopLive()
        {
            session.Dispose(); session = null;
            btnLive.Text = L.T("Turn on live view"); liveInfo.Text = L.T("Live view is off.");
        }

        private void OnHit(LiveHit h)     // called from the ETW thread, one at a time
        {
            LiveRow r = tracker.Add(h);
            if (r == null) return;
            Ui(delegate
            {
                ListViewItem i = new ListViewItem(new string[] { r.When.ToString("HH:mm:ss"), r.App, r.Signal, Rules.Describe(r.Cat) });
                i.ToolTipText = r.Path;
                if (r.Alarm) { i.ForeColor = Color.Firebrick; Alert(L.T("Computer data is being collected"), r.AlarmText); }
                live.Items.Insert(0, i);
                while (live.Items.Count > 2000) live.Items.RemoveAt(live.Items.Count - 1);
            });
        }

        // ---- network blocking ----
        private void BlockSelected()
        {
            AppEntry a = Selected();
            if (a == null) { status.Text = L.T("Select an app first."); return; }
            if (a.Host != null) { MessageBox.Show(this, L.F("{0} runs inside {1}, which other programs use too, so it cannot be cut off alone. Select {1} on the list to block everything that runs in it.", a.Name, Path.GetFileName(a.Host)), "Straznik", MessageBoxButtons.OK, MessageBoxIcon.Information); return; }
            int n = Firewall.ExesIn(a.Root).Count;
            if (MessageBox.Show(this, L.F("Block {0} from the internet?\n\nWindows Firewall will block outgoing traffic of {1} .exe files in:\n{2}\n\nAn app that needs the network will stop working. You can undo this in the \"Blocked from internet\" tab.", a.Name, n, a.Root), "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunFirewall("--fw-block", a.Root, a.Key);
        }

        private void UnblockSelected()
        {
            if (blocked.SelectedItems.Count == 0) { status.Text = L.T("Select a program first."); return; }
            RunFirewall("--fw-unblock", Path.GetDirectoryName((string)blocked.SelectedItems[0].Tag), "");
        }

        private void RunFirewall(string mode, string root, string key)
        {
            Run(delegate
            {
                int rc = Elevate(mode + " \"" + root.TrimEnd('\\') + "\" \"" + key + "\"", true);
                Ui(delegate
                {
                    status.Text = L.T(rc == 0 ? "Firewall rules changed." : rc == -1 ? "Cancelled, nothing was changed." : "The firewall rules could not be changed.");
                    RefreshApps(false);
                });
            }, null);
        }

        // Returns the exit code, or -1 when the user declined administrator rights.
        private static int Elevate(string args, bool wait)
        {
            if (!Straznik.Setup.SafeToElevate()) return -1;
            ProcessStartInfo si = new ProcessStartInfo(Application.ExecutablePath, args);
            si.UseShellExecute = true; si.Verb = "runas";
            try
            {
                using (Process p = Process.Start(si))
                {
                    if (!wait) return 0;
                    p.WaitForExit();
                    return p.ExitCode;
                }
            }
            catch (Win32Exception ex) { if (ex.NativeErrorCode == 1223) return -1; throw; }
        }

        // ---- helpers ----
        private void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }
            catch (InvalidOperationException) { }     // the window is closing
        }

        private void Run(Action work, Action failed)
        {
            Task.Factory.StartNew(delegate
            {
                try { work(); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Ui(delegate { if (failed != null) failed(); status.Text = L.F("Error: {0}", ex.Message); });
                }
            });
        }

        private void LoadWatched()
        {
            try { if (File.Exists(WatchFile)) foreach (string s in File.ReadAllLines(WatchFile, Encoding.UTF8)) if (s.Length > 0) watched.Add(s); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private void SaveWatched()
        {
            try { Directory.CreateDirectory(Store.Dir); File.WriteAllLines(WatchFile, watched.ToArray(), Encoding.UTF8); }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
