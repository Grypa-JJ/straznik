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
        private readonly ListView apps = new ListView(), live = new ListView(), blocked = new ListView();
        private readonly TextBox details = new TextBox();
        private readonly Label status = new Label(), liveInfo = new Label();
        private readonly Button btnScan = new Button(), btnScanAll = new Button(), btnBlock = new Button(), btnRefresh = new Button(), btnLive = new Button(), btnUnblock = new Button();
        private readonly NotifyIcon tray = new NotifyIcon();
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly HashSet<string> watched = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> reports = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Queue<AppEntry> queue = new Queue<AppEntry>();
        private readonly CancellationTokenSource stop = new CancellationTokenSource();
        private readonly bool startLive;
        private List<AppEntry> list = new List<AppEntry>();
        private LiveSession session;
        private LiveTracker tracker;
        private bool scanning, filling, refreshing;

        // Lista wczytana i nic się nie skanuje.
        public bool Ready { get { return list.Count > 0 && !scanning && !refreshing; } }

        private static string WatchFile { get { return Path.Combine(Store.Dir, "obserwowane.txt"); } }

        public MainForm(bool startLive)
        {
            this.startLive = startLive;
            Text = "Strażnik" + (Sys.IsAdmin() ? " (administrator)" : "");
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            AutoScaleDimensions = new SizeF(96f, 96f);
            ClientSize = new Size(980, 660);
            MinimumSize = new Size(760, 480);
            StartPosition = FormStartPosition.CenterScreen;
            Icon = SystemIcons.Shield;

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;
            tabs.TabPages.Add(AppsPage());
            tabs.TabPages.Add(LivePage());
            tabs.TabPages.Add(BlockedPage());
            status.Dock = DockStyle.Bottom; status.AutoSize = false; status.Height = 28;
            status.TextAlign = ContentAlignment.MiddleLeft; status.Padding = new Padding(8, 0, 0, 0);
            Controls.Add(tabs);
            Controls.Add(status);

            tray.Icon = SystemIcons.Shield; tray.Text = "Strażnik"; tray.Visible = true;
            tray.DoubleClick += delegate { ShowAgain(); };
            tray.BalloonTipClicked += delegate { ShowAgain(); };
            tray.ContextMenuStrip = new ContextMenuStrip();
            tray.ContextMenuStrip.Items.Add("Pokaż okno", null, delegate { ShowAgain(); });
            tray.ContextMenuStrip.Items.Add("Zamknij Strażnika", null, delegate { Close(); });
            Resize += delegate { if (WindowState == FormWindowState.Minimized) Hide(); };

            timer.Interval = 5 * 60 * 1000;
            timer.Tick += delegate { RefreshApps(true); };
            LoadWatched();
            Load += delegate { RefreshApps(true); timer.Start(); if (this.startLive) StartLive(); };
            FormClosed += delegate { stop.Cancel(); if (session != null) session.Dispose(); tray.Dispose(); };
        }

        private void ShowAgain() { Show(); WindowState = FormWindowState.Normal; Activate(); }

        private static Button Setup(Button b, string text, EventHandler click)
        {
            b.Text = text; b.AutoSize = true; b.Padding = new Padding(8, 3, 8, 3); b.Margin = new Padding(4); b.Click += click;
            return b;
        }

        private static void SetupList(ListView v, params object[] cols)
        {
            v.View = View.Details; v.FullRowSelect = true; v.HideSelection = false; v.Dock = DockStyle.Fill; v.ShowItemToolTips = true;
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
            l.Text = text; l.Dock = DockStyle.Top; l.AutoSize = false; l.Height = 44; l.Padding = new Padding(8, 6, 8, 0); l.ForeColor = SystemColors.GrayText;
            return l;
        }

        private TabPage AppsPage()
        {
            TabPage p = new TabPage("Aplikacje");
            SetupList(apps, "Aplikacja (zaznacz, by obserwować)", 380, "Stan", 100, "Połączenia", 90, "Ocena", 110, "Ostatni skan", 150);
            apps.CheckBoxes = true; apps.MultiSelect = false;
            apps.SelectedIndexChanged += delegate { ShowDetails(); };
            apps.ItemChecked += delegate(object s, ItemCheckedEventArgs e)
            {
                AppEntry a = e.Item.Tag as AppEntry;
                if (filling || a == null) return;
                if (e.Item.Checked) watched.Add(a.Key); else watched.Remove(a.Key);
                SaveWatched();
            };
            details.Multiline = true; details.ReadOnly = true; details.ScrollBars = ScrollBars.Vertical; details.Dock = DockStyle.Fill;
            details.BackColor = SystemColors.Window; details.Font = new Font("Segoe UI", 9.5f);
            SplitContainer sc = new SplitContainer();
            sc.Dock = DockStyle.Fill; sc.Orientation = Orientation.Horizontal; sc.Size = new Size(900, 540); sc.SplitterDistance = 280;
            sc.Panel1.Controls.Add(apps); sc.Panel2.Controls.Add(details);
            p.Controls.Add(sc);
            p.Controls.Add(Bar(
                Setup(btnScan, "Skanuj wybraną", delegate { AppEntry a = Selected(); if (a != null) Enqueue(a); }),
                Setup(btnScanAll, "Skanuj obserwowane", delegate { foreach (AppEntry a in list.Where(x => watched.Contains(x.Key))) Enqueue(a); }),
                Setup(btnBlock, "Odetnij od internetu", delegate { BlockSelected(); }),
                Setup(btnRefresh, "Odśwież listę", delegate { RefreshApps(false); })));
            p.Controls.Add(Note("Obserwowane aplikacje są skanowane ponownie po każdej aktualizacji, dopóki Strażnik działa. Dostaniesz powiadomienie, gdy przybędzie coś podejrzanego."));
            details.Text = "Wybierz aplikację z listy i naciśnij „Skanuj wybraną”.";
            return p;
        }

        private TabPage LivePage()
        {
            TabPage p = new TabPage("Na żywo");
            SetupList(live, "Czas", 80, "Program", 260, "Co odczytał", 250, "Rodzaj danych", 300);
            liveInfo.AutoSize = true; liveInfo.Margin = new Padding(8, 12, 0, 0); liveInfo.Text = "Podgląd wyłączony.";
            p.Controls.Add(live);
            p.Controls.Add(Bar(Setup(btnLive, "Włącz podgląd", delegate { if (session == null) StartLive(); else StopLive(); }), liveInfo));
            p.Controls.Add(Note("Pokazuje, które programy czytają numery identyfikacyjne komputera z rejestru i przez WMI. Pojedynczy odczyt jest normalny; czerwony wiersz to kilka różnych odczytów naraz. Nie widać bezpośrednich wywołań funkcji Windows ani TPM."));
            return p;
        }

        private TabPage BlockedPage()
        {
            TabPage p = new TabPage("Odcięte od internetu");
            SetupList(blocked, "Program", 850);
            p.Controls.Add(blocked);
            p.Controls.Add(Bar(Setup(btnUnblock, "Przywróć internet", delegate { UnblockSelected(); })));
            p.Controls.Add(Note("Blokady to zwykłe reguły Zapory Windows. Dotyczą konkretnych plików, więc po aktualizacji aplikacji do nowego folderu trzeba je założyć ponownie."));
            return p;
        }

        // ---- lista aplikacji ----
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
                i.SubItems.Add(a.Pids.Count > 0 ? "działa" : "");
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
                ListViewItem i = new ListViewItem(b + (File.Exists(b) ? "" : "   (pliku już nie ma: aplikacja została zaktualizowana lub usunięta)"));
                i.Tag = b; blocked.Items.Add(i);
            }
            if (!scanning) status.Text = "Aplikacji na liście: " + l.Count + ", działa: " + l.Count(a => a.Pids.Count > 0) + ", obserwowanych: " + l.Count(a => watched.Contains(a.Key)) + ".";
        }

        private static void SetResult(ListViewItem i, ScanResult s)
        {
            i.SubItems[3].Text = s.Level == Level.Czerwony ? "czerwony" : s.Level == Level.Zolty ? "żółty" : "zielony";
            i.SubItems[3].ForeColor = s.Level == Level.Czerwony ? Color.Firebrick : s.Level == Level.Zolty ? Color.DarkGoldenrod : Color.ForestGreen;
            i.SubItems[4].Text = s.When.ToString("dd.MM.yyyy HH:mm");
        }

        private void ShowDetails()
        {
            AppEntry a = Selected();
            if (a == null) return;
            string t;
            if (!reports.TryGetValue(a.Key, out t))
            {
                ScanResult s = Store.Load(a.Key);
                if (s == null) t = a.Name + "\r\n\r\nJeszcze nieskanowana.\r\nFolder: " + a.Root;
                else { Scanner.Evaluate(s, null); t = Scanner.Report(s); }
            }
            details.Text = t;
        }

        // ---- skanowanie (jedna aplikacja naraz) ----
        private void Enqueue(AppEntry a)
        {
            if (queue.Any(x => x.Root == a.Root)) return;
            queue.Enqueue(a);
            if (!scanning) Next();
        }

        private void Next()
        {
            if (queue.Count == 0) { scanning = false; status.Text = "Skanowanie zakończone."; return; }
            scanning = true;
            AppEntry a = queue.Dequeue();
            status.Text = "Skanuję: " + a.Name + "…";
            Run(delegate
            {
                ScanResult prev = Store.Load(a.Key);
                ScanResult r = Scanner.Scan(a.Key, a.Name, a.Root, delegate(int d, int n)
                {
                    Ui(delegate { status.Text = "Skanuję: " + a.Name + " (" + d + " z " + n + " plików)…"; });
                }, stop.Token);
                Scanner.Evaluate(r, prev);
                Store.Save(r);
                string text = Scanner.Report(r) + "Podpis głównego programu: " + Sys.Signature(a.MainExe) + "\r\n";
                Ui(delegate
                {
                    reports[a.Key] = text;
                    foreach (ListViewItem i in apps.Items) if (((AppEntry)i.Tag).Root == a.Root) SetResult(i, r);
                    AppEntry sel = Selected();
                    if (sel != null && sel.Root == a.Root) details.Text = text;
                    if (r.Changes.Count > 0) Alert(a.Name + ": po aktualizacji przybyło coś podejrzanego", r.Changes[0]);
                    else if (r.Level == Level.Czerwony && (prev == null || prev.Level != Level.Czerwony)) Alert(a.Name + ": ocena czerwona", r.Reasons[0]);
                    Next();
                });
            }, delegate { Next(); });
        }

        private void Alert(string title, string text)
        {
            tray.ShowBalloonTip(10000, title, text.Length > 240 ? text.Substring(0, 240) + "…" : text, ToolTipIcon.Warning);
        }

        // ---- podgląd na żywo ----
        private void StartLive()
        {
            if (!Sys.IsAdmin())
            {
                if (MessageBox.Show(this, "Podgląd na żywo wymaga uprawnień administratora. Uruchomić Strażnika ponownie jako administrator?", "Strażnik",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes && Elevate("--live", false) == 0) Close();
                return;
            }
            try
            {
                tracker = new LiveTracker(Sys.PathOf, Sys.ParentOf, Sys.WindowsDir);
                LiveSession s = new LiveSession(OnHit);
                s.Start();
                session = s;
                btnLive.Text = "Wyłącz podgląd"; liveInfo.Text = "Podgląd działa od " + DateTime.Now.ToString("HH:mm") + ".";
            }
            catch (Win32Exception ex) { liveInfo.Text = "Nie udało się włączyć podglądu: " + ex.Message; }
        }

        private void StopLive()
        {
            session.Dispose(); session = null;
            btnLive.Text = "Włącz podgląd"; liveInfo.Text = "Podgląd wyłączony.";
        }

        private void OnHit(LiveHit h)     // wywoływane z wątku ETW, po kolei
        {
            LiveRow r = tracker.Add(h);
            if (r == null) return;
            Ui(delegate
            {
                ListViewItem i = new ListViewItem(new string[] { r.When.ToString("HH:mm:ss"), r.App, r.Signal, Rules.Nazwa(r.Cat) });
                i.ToolTipText = r.Path;
                if (r.Alarm) { i.ForeColor = Color.Firebrick; Alert("Zbieranie danych o komputerze", r.AlarmText); }
                live.Items.Insert(0, i);
                while (live.Items.Count > 2000) live.Items.RemoveAt(live.Items.Count - 1);
            });
        }

        // ---- blokada sieci ----
        private void BlockSelected()
        {
            AppEntry a = Selected();
            if (a == null) { status.Text = "Najpierw wybierz aplikację z listy."; return; }
            int n = Firewall.ExesIn(a.Root).Count;
            if (MessageBox.Show(this, "Odciąć od internetu aplikację " + a.Name + "?\r\n\r\nZapora Windows zablokuje ruch wychodzący " + n + " plików .exe z folderu:\r\n" + a.Root
                + "\r\n\r\nAplikacja, która potrzebuje sieci, przestanie działać. Możesz to cofnąć w zakładce „Odcięte od internetu”.", "Strażnik",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
            RunFirewall("--fw-block", a.Root);
        }

        private void UnblockSelected()
        {
            if (blocked.SelectedItems.Count == 0) { status.Text = "Najpierw wybierz program z listy."; return; }
            RunFirewall("--fw-unblock", Path.GetDirectoryName((string)blocked.SelectedItems[0].Tag));
        }

        private void RunFirewall(string mode, string root)
        {
            Run(delegate
            {
                int rc = Elevate(mode + " \"" + root.TrimEnd('\\') + "\"", true);
                Ui(delegate
                {
                    status.Text = rc == 0 ? "Zmieniono reguły zapory." : rc == -1 ? "Anulowano, nic nie zmieniono." : "Nie udało się zmienić reguł zapory.";
                    RefreshApps(false);
                });
            }, null);
        }

        // Zwraca kod wyjścia, -1 gdy użytkownik odmówił uprawnień.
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

        // ---- pomocnicze ----
        private void Ui(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed) BeginInvoke(a); }
            catch (InvalidOperationException) { }     // okno właśnie się zamyka
        }

        private void Run(Action work, Action failed)
        {
            Task.Factory.StartNew(delegate
            {
                try { work(); }
                catch (OperationCanceledException) { }
                catch (Exception ex)
                {
                    Ui(delegate { if (failed != null) failed(); status.Text = "Błąd: " + ex.Message; });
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
