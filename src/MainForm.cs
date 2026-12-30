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
        private readonly TabControl tabs = new TabControl();
        private readonly ListView apps = new ListView(), live = new ListView(), blocked = new ListView(), events = new ListView();
        private readonly TextBox details = new TextBox();
        private readonly Label status = new Label(), liveInfo = new Label(), guardInfo = new Label();
        private readonly Button btnScan = new Button(), btnScanAll = new Button(), btnBlock = new Button(), btnRefresh = new Button(), btnLive = new Button(), btnUnblock = new Button(),
            btnGuard = new Button(), btnReport = new Button(), btnTrust = new Button(), btnKill = new Button();
        private readonly CheckBox chkAuto = new CheckBox();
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
        private volatile bool autoBlock = true;
        private bool scanning, filling, refreshing;

        // The list is loaded and nothing is being scanned.
        public bool Ready { get { return list.Count > 0 && !scanning && !refreshing; } }

        private static string WatchFile { get { return Path.Combine(Store.Dir, "watched.txt"); } }

        public MainForm(string start)
        {
            this.start = start;
            Text = "Straznik" + (Sys.IsAdmin() ? " (administrator)" : "");
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(1000, 660);
            MinimumSize = new Size(780, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = SystemIcons.Shield;

            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(AppsPage());
            tabs.TabPages.Add(GuardPage());
            tabs.TabPages.Add(LivePage());
            tabs.TabPages.Add(BlockedPage());
            status.Dock = DockStyle.Bottom; status.AutoSize = false; status.Height = 28;
            status.TextAlign = ContentAlignment.MiddleLeft; status.Padding = new Padding(8, 0, 0, 0);
            Controls.Add(tabs);
            Controls.Add(status);

            tray.Icon = SystemIcons.Shield; tray.Text = "Straznik"; tray.Visible = true;
            tray.DoubleClick += delegate { ShowAgain(); };
            tray.BalloonTipClicked += delegate { ShowAgain(); };
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("Show window", null, delegate { ShowAgain(); });
            tray.ContextMenuStrip.Items.Add("Quit Straznik", null, delegate { Close(); });
            Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };

            timer.Interval = 5 * 60 * 1000;
            timer.Tick += delegate { RefreshApps(true); };
            LoadWatched();
            Load += delegate
            {
                RefreshApps(true); timer.Start();
                if (start == "--live") { tabs.SelectedIndex = 2; StartLive(); }
                if (start == "--guard") { tabs.SelectedIndex = 1; StartGuard(); }
            };
            FormClosing += OnClosingWindow;
            FormClosed += delegate
            {
                stop.Cancel();
                if (session != null) session.Dispose();
                if (guard != null) guard.Dispose();
                tray.Dispose();
            };
        }

        public void SelectTab(int i) { tabs.SelectedIndex = i; }
        private void ShowAgain() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        private static Button Setup(Button b, string text, EventHandler click)
        {
            b.Text = text; b.AutoSize = true; b.Padding = new Padding(8, 3, 8, 3); b.Margin = new Padding(4); b.Click += click;
            return b;
        }

        private static void SetupList(ListView v, params object[] cols)
        {
            v.View = View.Details; v.FullRowSelect = true; v.HideSelection = false; v.Dock = DockStyle.Fill; v.ShowItemToolTips = true; v.MultiSelect = false;
            for (int i = 0; i < cols.Length; i += 2) v.Columns.Add((string)cols[i], (int)cols[i + 1]);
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
            TabPage p = new TabPage("Apps");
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
            sc.Panel1.Controls.Add(apps); sc.Panel2.Controls.Add(details);
            p.Controls.Add(sc);
            p.Controls.Add(Bar(
                Setup(btnScan, "Scan selected", delegate { AppEntry a = Selected(); if (a != null) Enqueue(a); }),
                Setup(btnScanAll, "Scan watched", delegate { foreach (AppEntry a in list.Where(x => watched.Contains(x.Key))) Enqueue(a); }),
                Setup(btnBlock, "Block from internet", delegate { BlockSelected(); }),
                Setup(btnRefresh, "Refresh list", delegate { RefreshApps(false); })));
            p.Controls.Add(Note("Watched apps are scanned again after every update while Straznik is running. You get a notification when something suspicious is added."));
            details.Text = "Select an app and choose \"Scan selected\".";
            return p;
        }

        private TabPage GuardPage()
        {
            TabPage p = new TabPage("File protection");
            SetupList(events, "Time", 80, "Program", 190, "Risk", 110, "Main reason", 380, "Status", 190);
            events.DoubleClick += delegate { OpenReport(); };
            guardInfo.AutoSize = true; guardInfo.Margin = new Padding(8, 12, 0, 0); guardInfo.Text = "Protection is off.";
            chkAuto.Text = "Freeze high-risk programs automatically"; chkAuto.AutoSize = true; chkAuto.Margin = new Padding(12, 11, 0, 0);
            try { autoBlock = Trust.AutoBlock; } catch (System.Security.SecurityException) { }
            chkAuto.Checked = autoBlock;
            chkAuto.CheckedChanged += delegate { autoBlock = chkAuto.Checked; if (Sys.IsAdmin()) Trust.AutoBlock = autoBlock; };
            p.Controls.Add(events);
            p.Controls.Add(Bar(
                Setup(btnReport, "Open report", delegate { OpenReport(); }),
                Setup(btnTrust, "Restore and trust", delegate { Incident i = SelectedIncident(); if (i != null) Restore(i); }),
                Setup(btnKill, "End program", delegate { Incident i = SelectedIncident(); if (i != null) End(i); })));
            p.Controls.Add(Bar(Setup(btnGuard, "Turn on protection", delegate { if (guard == null) StartGuard(); else StopGuard(); }), chkAuto, guardInfo));
            p.Controls.Add(Note("Watches which programs read saved passwords, keys, wallets and your documents, and how much they send afterwards. A frozen program can be restored without losing data."));
            return p;
        }

        private TabPage LivePage()
        {
            TabPage p = new TabPage("Live view");
            SetupList(live, "Time", 80, "Program", 260, "What it read", 260, "Kind of data", 320);
            liveInfo.AutoSize = true; liveInfo.Margin = new Padding(8, 12, 0, 0); liveInfo.Text = "Live view is off.";
            p.Controls.Add(live);
            p.Controls.Add(Bar(Setup(btnLive, "Turn on live view", delegate { if (session == null) StartLive(); else StopLive(); }), liveInfo));
            p.Controls.Add(Note("Shows which programs read computer identifiers from the registry and WMI. A single read is normal; a red row means several different reads at once. Direct Windows and TPM calls are not visible."));
            return p;
        }

        private TabPage BlockedPage()
        {
            TabPage p = new TabPage("Blocked from internet");
            SetupList(blocked, "Program", 900);
            p.Controls.Add(blocked);
            p.Controls.Add(Bar(Setup(btnUnblock, "Restore internet", delegate { UnblockSelected(); })));
            p.Controls.Add(Note("Blocks are ordinary Windows Firewall rules. They apply to specific files, so when an app updates into a new folder it has to be blocked again."));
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
                    Fill(l, snaps, bl);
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
            foreach (AppEntry a in l)
            {
                ListViewItem i = new ListViewItem(a.Name);
                i.Tag = a; i.ToolTipText = a.Root; i.UseItemStyleForSubItems = false;
                i.SubItems.Add(a.Pids.Count > 0 ? "running" : "");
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
                ListViewItem i = new ListViewItem(b + (File.Exists(b) ? "" : "   (file no longer exists: the app was updated or removed)"));
                i.Tag = b; blocked.Items.Add(i);
            }
            if (!scanning) status.Text = "Apps listed: " + l.Count + ", running: " + l.Count(a => a.Pids.Count > 0) + ", watched: " + l.Count(a => watched.Contains(a.Key)) + ".";
        }

        private static void SetResult(ListViewItem i, ScanResult s)
        {
            i.SubItems[3].Text = s.Level.ToString().ToLowerInvariant();
            i.SubItems[3].ForeColor = s.Level == Level.Red ? Color.Firebrick : s.Level == Level.Yellow ? Color.DarkGoldenrod : Color.ForestGreen;
            i.SubItems[4].Text = s.When.ToString("yyyy-MM-dd HH:mm");
        }

        private void ShowDetails()
        {
            AppEntry a = Selected();
            if (a == null) return;
            string t;
            if (!reports.TryGetValue(a.Key, out t))
            {
                ScanResult s = Store.Load(a.Key);
                if (s == null) t = a.Name + "\r\n\r\nNot scanned yet.\r\nFolder: " + a.Root;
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
            if (queue.Count == 0) { scanning = false; status.Text = "Scanning finished."; return; }
            scanning = true;
            AppEntry a = queue.Dequeue();
            status.Text = "Scanning: " + a.Name + "...";
            Run(delegate
            {
                ScanResult prev = Store.Load(a.Key);
                ScanResult r = Scanner.Scan(a.Key, a.Name, a.Root, delegate(int d, int n)
                {
                    Ui(delegate { status.Text = "Scanning: " + a.Name + " (" + d + " of " + n + " files)..."; });
                }, stop.Token);
                Scanner.Evaluate(r, prev);
                Store.Save(r);
                string text = Scanner.Report(r) + "Signature of the main program: " + Sys.Signature(a.MainExe) + "\r\n";
                Ui(delegate
                {
                    reports[a.Key] = text;
                    foreach (ListViewItem i in apps.Items) if (((AppEntry)i.Tag).Root == a.Root) SetResult(i, r);
                    AppEntry sel = Selected();
                    if (sel != null && sel.Root == a.Root) details.Text = text;
                    if (r.Changes.Count > 0) Alert(a.Name + ": something suspicious was added", r.Changes[0]);
                    else if (r.Level == Level.Red && (prev == null || prev.Level != Level.Red)) Alert(a.Name + ": rated red", r.Reasons[0]);
                    Next();
                });
            }, delegate { Next(); });
        }

        private void Alert(string title, string text)
        {
            tray.ShowBalloonTip(10000, title, text.Length > 240 ? text.Substring(0, 240) + "..." : text, ToolTipIcon.Warning);
        }

        // ---- administrator rights ----
        private bool NeedAdmin(string arg, string what)
        {
            if (Sys.IsAdmin()) return false;
            if (MessageBox.Show(this, what + " needs administrator rights. Restart Straznik as administrator?", "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && Elevate(arg, false) == 0) Close();
            return true;
        }

        // ---- file protection ----
        private void StartGuard()
        {
            if (NeedAdmin("--guard", "File protection")) return;
            try
            {
                GuardSession g = new GuardSession("StraznikGuard", Trust.IsTrusted, OnIncident);
                g.Start();
                guard = g;
                btnGuard.Text = "Turn off protection"; guardInfo.Text = "Protection is on since " + DateTime.Now.ToString("HH:mm") + ".";
            }
            catch (Win32Exception ex) { guardInfo.Text = "Protection could not be turned on: " + ex.Message; }
        }

        private void StopGuard()
        {
            guard.Dispose(); guard = null;
            btnGuard.Text = "Turn on protection"; guardInfo.Text = "Protection is off.";
        }

        private void OnIncident(Incident i)      // called from the guard thread: react first, inform later
        {
            if (i.Risk == Risk.Block && autoBlock) Blocker.Block(i);
            else i.Actions.Add(i.Risk == Risk.Block ? "Automatic freezing is off, so nothing was blocked." : "Nothing was blocked: the score is below the blocking threshold.");
            i.StartedBy = Sys.PathOf(Sys.ParentOf(i.Pid));
            try { Reports.Save(i); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            Ui(delegate
            {
                string main = i.Reasons.OrderByDescending(r => r.Points).First().Text;
                ListViewItem v = new ListViewItem(new string[] { i.When.ToString("HH:mm:ss"), i.Program.File, (i.Risk == Risk.Block ? "high" : "warning") + " (" + i.Score + ")", main, i.Frozen ? "frozen" : i.Risk == Risk.Block && autoBlock ? "not frozen, see report" : "not blocked" });
                v.Tag = i; v.ToolTipText = i.Program.Path;
                v.ForeColor = i.Risk == Risk.Block ? Color.Firebrick : Color.DarkGoldenrod;
                events.Items.Insert(0, v);
                Alert((i.Frozen ? "Frozen: " : i.Risk == Risk.Block ? "High risk: " : "Warning: ") + i.Program.File, main);
                if (i.Frozen) Ask(i);
            });
        }

        private void Ask(Incident i)
        {
            Form f = new Form();
            f.Text = "Straznik froze a program"; f.Icon = Icon; f.Font = Font; f.TopMost = true; f.StartPosition = FormStartPosition.CenterScreen;
            f.FormBorderStyle = FormBorderStyle.FixedDialog; f.MaximizeBox = false; f.MinimizeBox = false; f.ClientSize = new Size(620, 330);
            Label l = new Label();
            l.Dock = DockStyle.Fill; l.Padding = new Padding(16);
            l.Text = i.Program.File + "\r\n" + i.Program.Path + "\r\n\r\n" + string.Join("\r\n", i.Reasons.Where(r => r.Points > 0).Select(r => "\u2022 " + r.Text).ToArray())
                + "\r\n\r\nThe program is paused. If you do not know it, end it.";
            FlowLayoutPanel bar = Bar(
                Setup(new Button(), "End program", delegate { End(i); f.Close(); }),
                Setup(new Button(), "Keep frozen", delegate { f.Close(); }),
                Setup(new Button(), "Restore and trust", delegate { if (Restore(i)) f.Close(); }),
                Setup(new Button(), "Open report", delegate { Open(i); }));
            bar.Dock = DockStyle.Bottom;
            f.Controls.Add(l); f.Controls.Add(bar);
            f.Show();
        }

        private Incident SelectedIncident()
        {
            if (events.SelectedItems.Count == 0) { status.Text = "Select an event first."; return null; }
            return (Incident)events.SelectedItems[0].Tag;
        }

        private void SetStatus(Incident i, string text)
        {
            foreach (ListViewItem v in events.Items) if (v.Tag == i) v.SubItems[4].Text = text;
        }

        private bool Restore(Incident i)
        {
            if (MessageBox.Show(this, "Restore " + i.Program.File + " and stop checking it?\r\n\r\n" + i.Program.Path
                + "\r\n\r\nStraznik will no longer warn about this program or block it. Do this only if you know it.", "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            try
            {
                Trust.Add(i.Program);
                Firewall.UnblockExe(i.Program.Path);
                if (i.Frozen) { Blocker.Resume(i.Pid, i.Program.Path); i.Frozen = false; }
                SetStatus(i, "restored, trusted");
                return true;
            }
            catch (Exception ex) { status.Text = "Error: " + ex.Message; return false; }
        }

        private void End(Incident i)
        {
            bool ok = Blocker.Kill(i.Pid, i.Program.Path);
            i.Frozen = false;
            SetStatus(i, ok ? "ended" : "already gone");
        }

        private void OpenReport() { Incident i = SelectedIncident(); if (i != null) Open(i); }

        private void Open(Incident i)
        {
            if (i.ReportPath == null || !File.Exists(i.ReportPath)) { status.Text = "The report file does not exist."; return; }
            // Explorer opens the browser with normal rights, not as administrator.
            Process.Start("explorer.exe", "\"" + i.ReportPath + "\"").Dispose();
        }

        private void OnClosingWindow(object sender, FormClosingEventArgs e)
        {
            List<Incident> frozen = events.Items.Cast<ListViewItem>().Select(v => (Incident)v.Tag).Where(i => i.Frozen).ToList();
            if (frozen.Count == 0 || e.CloseReason == CloseReason.WindowsShutDown) return;
            DialogResult r = MessageBox.Show(this, "Frozen programs: " + string.Join(", ", frozen.Select(i => i.Program.File).Distinct().ToArray())
                + ".\r\n\r\nYes: end them.\r\nNo: let them continue without protection.\r\nCancel: keep Straznik open.", "Straznik", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Warning);
            if (r == DialogResult.Cancel) { e.Cancel = true; return; }
            foreach (Incident i in frozen) if (r == DialogResult.Yes) End(i); else { Blocker.Resume(i.Pid, i.Program.Path); i.Frozen = false; }
        }

        // ---- live view ----
        private void StartLive()
        {
            if (NeedAdmin("--live", "The live view")) return;
            try
            {
                tracker = new LiveTracker(Sys.PathOf, Sys.ParentOf, Sys.WindowsDir);
                LiveSession s = new LiveSession(OnHit);
                s.Start();
                session = s;
                btnLive.Text = "Turn off live view"; liveInfo.Text = "Live view is on since " + DateTime.Now.ToString("HH:mm") + ".";
            }
            catch (Win32Exception ex) { liveInfo.Text = "The live view could not be turned on: " + ex.Message; }
        }

        private void StopLive()
        {
            session.Dispose(); session = null;
            btnLive.Text = "Turn on live view"; liveInfo.Text = "Live view is off.";
        }

        private void OnHit(LiveHit h)     // called from the ETW thread, one at a time
        {
            LiveRow r = tracker.Add(h);
            if (r == null) return;
            Ui(delegate
            {
                ListViewItem i = new ListViewItem(new string[] { r.When.ToString("HH:mm:ss"), r.App, r.Signal, Rules.Describe(r.Cat) });
                i.ToolTipText = r.Path;
                if (r.Alarm) { i.ForeColor = Color.Firebrick; Alert("Computer data is being collected", r.AlarmText); }
                live.Items.Insert(0, i);
                while (live.Items.Count > 2000) live.Items.RemoveAt(live.Items.Count - 1);
            });
        }

        // ---- network blocking ----
        private void BlockSelected()
        {
            AppEntry a = Selected();
            if (a == null) { status.Text = "Select an app first."; return; }
            int n = Firewall.ExesIn(a.Root).Count;
            if (MessageBox.Show(this, "Block " + a.Name + " from the internet?\r\n\r\nWindows Firewall will block outgoing traffic of " + n + " .exe files in:\r\n" + a.Root
                + "\r\n\r\nAn app that needs the network will stop working. You can undo this in the \"Blocked from internet\" tab.", "Straznik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunFirewall("--fw-block", a.Root);
        }

        private void UnblockSelected()
        {
            if (blocked.SelectedItems.Count == 0) { status.Text = "Select a program first."; return; }
            RunFirewall("--fw-unblock", Path.GetDirectoryName((string)blocked.SelectedItems[0].Tag));
        }

        private void RunFirewall(string mode, string root)
        {
            Run(delegate
            {
                int rc = Elevate(mode + " \"" + root.TrimEnd('\\') + "\"", true);
                Ui(delegate
                {
                    status.Text = rc == 0 ? "Firewall rules changed." : rc == -1 ? "Cancelled, nothing was changed." : "The firewall rules could not be changed.";
                    RefreshApps(false);
                });
            }, null);
        }

        // Returns the exit code, or -1 when the user declined administrator rights.
        private static int Elevate(string args, bool wait)
        {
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
                    Ui(delegate { if (failed != null) failed(); status.Text = "Error: " + ex.Message; });
                }
            });
        }

        private void LoadWatched()
        {
            if (File.Exists(WatchFile)) foreach (string s in File.ReadAllLines(WatchFile, Encoding.UTF8)) if (s.Length > 0) watched.Add(s);
        }

        private void SaveWatched()
        {
            Directory.CreateDirectory(Store.Dir);
            File.WriteAllLines(WatchFile, watched.ToArray(), Encoding.UTF8);
        }
    }
}
