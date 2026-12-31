using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Straznik
{
    // What the main window shows in the new look. The lists of the plain window (MainForm.cs) hold the data in both looks.
    public sealed partial class MainForm
    {
        // ---- drawing ----
        private void Draw()
        {
            if (duty != null || Look.Broken) return;
            try
            {
                Duty d = new Duty(new Duty.Place[] { new Duty.Place(L.T("Apps"), 0, 2, 6), new Duty.Place(L.T("Events"), 1, 4, 5), new Duty.Place(L.T("Settings"), 7, 3) }, delegate(int i) { return tabs.TabPages[i].Text; }, Go, start == "--shot");
                Controls.Add(d.Host); duty = d;
            }
            catch (Exception) { Look.Broken = true; return; }           // the older window has everything
            tabs.Visible = false; duty.Host.Dock = DockStyle.Fill; duty.Host.BringToFront(); if (!SystemInformation.HighContrast) { status.BackColor = Color.White; status.ForeColor = Color.FromArgb(0x51, 0x60, 0x6E); }
        }

        private void Redraw()
        {
            if (duty == null) return;
            int at = duty.Tab; Controls.Remove(duty.Host); duty.Dispose(); duty = null; Draw(); if (at >= 0) Go(at); ShowDuty();
        }

        // tab: one of the pages, -1: the screen "On duty".
        private void Go(int tab)
        {
            if (tab >= 0) tabs.SelectedIndex = tab;
            if (duty != null) { duty.Open(tab); ShowDuty(); }
        }

        internal Duty Drawn { get { return duty; } }

        private void ShowDuty() { if (duty == null || !Visible && start != "--shot") return; if (duty.Tab < 0) duty.Show(Now()); else duty.Show(duty.Tab, PageOf(duty.Tab)); }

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
            picked.Clear();             pretend = what != "off"; status.Hide(); events.Items.Clear(); sensors.Items.Clear(); totals.Text = ""; DateTime now = DateTime.Now;
            Incident i = new Incident(); i.When = now.Hour < 10 ? now.Date : now.Date.AddHours(9); i.Program = new ProgramFacts(); i.Program.File = "Notes"; i.Program.Path = "";       // always today and always in the past
            ListViewItem v = new ListViewItem(new string[] { "09:00:00", "Notes", L.T("information"), L.F("New in autostart ({0}): {1}", L.T("startup entry"), @"C:\x\notes.exe"), "" }); v.Tag = i; events.Items.Add(v);
            if (what == "camera" || what == "uses")
            {
                SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = @"C:\x\Meeting.exe"; a.Use.Camera = true; a.Frozen = true; a.Asked = now; a.State = what == "uses" ? AskState.Allowed : AskState.Asking; a.Pids = new List<int>();
                v = new ListViewItem(new string[] { now.ToString("HH:mm:ss"), a.Name, L.T("camera"), Decision(a), "", "" }); v.Tag = a; sensors.Items.Add(v);
            }
            if (what == "frozen") { i = Thief(); v = new ListViewItem(new string[] { now.ToString("HH:mm:ss"), i.Program.File, L.T("high") + " (100)", Plain.What(i), L.T("frozen") }); v.Tag = i; events.Items.Insert(0, v); }
            int page = Array.IndexOf(PageNames, what); if (page >= 0) MadeUp(now);
            Go(page);
        }

        // Pages with made-up apps, in the order of the tabs.
        internal static readonly string[] PageNames = { "apps", "events", "permissions", "windows", "sensors", "live", "blocked", "settings" };
        private readonly Activity madeUp = new Activity();

        private void MadeUp(DateTime now)
        {
            List<AppEntry> l = new List<AppEntry>(); Dictionary<string, ScanResult> r = new Dictionary<string, ScanResult>(); int n = 0;
            foreach (string name in new string[] { "Assistant", "Meeting", "Notes", "Backup Helper", "Music Box", "Photo Studio", "Tax Forms", "Weather" })
            {
                AppEntry a = new AppEntry(); a.Key = a.Name = name; a.Root = @"C:\Apps\" + name; a.MainExe = a.Root + "\\" + name + ".exe"; if (n < 4) a.Pids.Add(1); a.Conns = n == 0 ? 6 : n == 1 ? 2 : 0; l.Add(a);
                ScanResult s = new ScanResult(); s.Key = s.Name = name; s.Root = a.Root; s.When = now.Date.AddHours(8); s.Level = n == 0 ? Level.Yellow : n == 3 ? Level.Red : Level.Green; r[a.Key] = n > 5 ? null : s; n++;
            }
            watched.Clear(); watched.Add("Assistant"); cutOff = new List<string> { @"C:\Apps\Weather\Weather.exe", @"C:\Apps\Weather\Update.exe" }; Fill(l, r, cutOff);
            Sensitive b = new Sensitive(Kind.Browser, "passwords saved in the browser"); string exe = l[0].MainExe;
            madeUp.Version(exe, "1.4", now.AddDays(-9)); madeUp.Version(exe, "1.5", now.AddDays(-2)); madeUp.Read(exe, b, now.AddDays(-1)); madeUp.Sent(exe, "api.example.com", 48200, now.AddHours(-3)); madeUp.Via(exe, "git.exe", null, 9100, now.AddHours(-5));
            Func<string, string, string, string, bool, Access> has = delegate(string app, string what, string state, string doubt, bool ok) { Access a = new Access(); a.App = app; a.Path = @"C:\Apps\" + app + "\\" + app + ".exe"; a.What = what; a.State = state; a.Doubt = doubt; a.Allowed = ok; a.Settings = "ms-settings:privacy-webcam"; return a; };
            rights = new List<Access> { has("Assistant", "microphone", "allowed, like all ordinary programs", "Allowed, but never used.", true), has("Backup Helper", "starts with Windows", "allowed", "The author of the program is unknown: it has no valid signature.", true), has("Meeting", "camera", "allowed", null, true), has("Meeting", "microphone", "allowed", null, true), has("Weather", "location", "denied", null, false) };
            rights[0].Records = rights[2].Records = true; rights[2].Last = now.AddHours(-4); ShowAccess(); Pick(access, KeyOf(rights[0])); Pick(apps, l[0].Root);
            Incident i = Thief(); i.When = now; i.Reasons.Add(new Reason("x", 60)); i.StartedBy = @"C:\Windows\explorer.exe"; i.Pid = 1; i.Frozen = true; ListViewItem v = new ListViewItem(new string[] { "", i.Program.File, L.T("high") + " (100)", Plain.What(i), L.T("frozen") }); v.Tag = i; events.Items.Insert(0, v); Pick(events, i);
            Incident old = new Incident(); old.When = now.AddDays(-3); old.Risk = Risk.Warning; old.Program = new ProgramFacts(); old.Program.File = "sync.exe"; old.Program.Path = @"C:\Apps\Sync\sync.exe"; old.Kinds.Add(Kind.Browser); v = new ListViewItem(new string[] { "", "sync.exe", L.T("warning") + " (45)", Plain.What(old), L.T("not blocked") + " (" + L.T("earlier") + ")" }); v.Tag = old; events.Items.Add(v);
            guardInfo.Text = L.F("Protection is on. Events checked: {0}, lost: {1}, restarts: {2}.", 18240, 0, 0); totals.Text = L.F("Last 30 days: protection on for {0} h, warnings {1}, frozen {2}, would have been frozen {3}. You undid {4} and ended {5}. These numbers never leave this computer.", 212, 3, 1, 0, 0, 1);
            string[] who = { "Meeting", "Notes", "Assistant" }; AskState[] said = { AskState.Asking, AskState.Ended, AskState.Denied };
            for (n = 0; n < 3; n++) { SensorAsk a = new SensorAsk(); a.Use = new SensorUse(); a.Use.App = @"C:\Apps\" + who[n] + ".exe"; a.Use.Camera = n != 1; a.Frozen = true; a.Asked = now.AddMinutes(-n * 50 - 1); a.State = said[n]; a.Pids = new List<int>(); v = new ListViewItem(new string[] { "", a.Name, "", n == 1 ? L.T("allowed") : Decision(a), "", n == 1 ? now.ToString("HH:mm:ss") : "" }); v.Tag = a; sensors.Items.Add(v); }
            sensorInfo.Text = L.T("The microphone is muted. Straznik is watching both devices.");
            live.Items.Clear(); v = new ListViewItem(new string[] { now.ToString("HH:mm:ss"), "Backup Helper", "MachineGuid", Rules.Describe(Cat.Machine) }); v.ForeColor = Color.Firebrick; live.Items.Add(v); live.Items.Add(new ListViewItem(new string[] { now.AddSeconds(-5).ToString("HH:mm:ss"), "Meeting", "BIOSSerialNumber", Rules.Describe(Cat.Machine) }));
            trusted.Items.Clear(); v = new ListViewItem(@"C:\Apps\Sync\sync.exe"); v.Tag = "x"; trusted.Items.Add(v);
            shields.Items.Clear(); foreach (Defender.Item d in Defender.Items(new Dictionary<string, object> { { "AntivirusEnabled", true }, { "RealTimeProtectionEnabled", true }, { "AntivirusSignatureAge", 0 }, { "QuickScanAge", 2 }, { "FullScanAge", 40 }, { "MAPSReporting", 2 }, { "EnableControlledFolderAccess", 0 }, { "IsTamperProtected", true }, { "PUAProtection", 0 }, { "EnableNetworkProtection", 0 } }, true)) { v = new ListViewItem(new string[] { L.T(d.Name), d.State, L.T(d.About) }); v.Tag = d; shields.Items.Add(v); }
        }

        // For tests: a long list, and a list that was read again.
        internal void Many(List<AppEntry> l) { Fill(l, l.ToDictionary(a => a.Key, a => (ScanResult)null), cutOff); ShowDuty(); }
        internal void Connect(string app, int n) { foreach (AppEntry a in list) if (a.Name == app) a.Conns = n; Fill(list, ratings, cutOff); ShowDuty(); }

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
            l.Go = delegate { Pick(from, KeyOf(item.Tag)); Go(tab); };
            return l;
        }

        // ---- the chosen lines ----
        private readonly Dictionary<ListView, object> picked = new Dictionary<ListView, object>(); private bool showScan;

        // The same thing keeps its key when the list is read again.
        private static object KeyOf(object tag)
        {
            AppEntry a = tag as AppEntry; Access x = tag as Access; Defender.Item d = tag as Defender.Item;
            return a != null ? a.Root : x != null ? x.App + "|" + x.What + "|" + x.Path + "|" + x.Name : d != null ? d.Name : tag;
        }

        private ListViewItem Picked(ListView v)
        {
            if (duty == null) return v.SelectedItems.Count == 0 ? null : v.SelectedItems[0];
            object k; return picked.TryGetValue(v, out k) ? v.Items.Cast<ListViewItem>().FirstOrDefault(i => k.Equals(KeyOf(i.Tag))) : null;
        }

        private void Pick(ListView v, object key)
        {
            picked[v] = key;
            if (duty == null) foreach (ListViewItem i in v.Items) i.Selected = key.Equals(KeyOf(i.Tag)); else ShowDuty();
        }

        private void PickFirst(ListView v) { if (v.Items.Count > 0) Pick(v, KeyOf(v.Items[0].Tag)); }

        // ---- the pages ----
        internal Page PageOf(int tab)
        {
            Page p = new Page();
            if (tab == 0) AppsNow(p); else if (tab == 1) EventsNow(p); else if (tab == 2) AccessNow(p); else if (tab == 3) WindowsNow(p); else if (tab == 4) SensorsNow(p); else if (tab == 5) LiveNow(p); else if (tab == 6) BlockedNow(p); else SettingsNow(p);
            return p;
        }

        private static Tone Of(Level l) { return l == Level.Red ? Tone.Bad : l == Level.Yellow ? Tone.Doubt : Tone.Good; }

        private void AppsNow(Page p)
        {
            p.Split = true; p.Text = L.T("Watched apps are scanned again after every update while Straznik is running. You get a notification when something suspicious is added.");
            p.Actions.Add(new Choice(L.T("Scan watched"), delegate { foreach (AppEntry a in list.Where(x => watched.Contains(x.Key))) Enqueue(a); })); p.Actions.Add(new Choice(L.T("Refresh list"), delegate { RefreshApps(false); }));
            for (int n = 0; n < cmbApps.Items.Count; n++) { int which = n; p.Filters.Add(new Option((string)cmbApps.Items[n], "", cmbApps.SelectedIndex == n, delegate { cmbApps.SelectedIndex = which; ShowDuty(); })); }
            bool? group = null;
            foreach (ListViewItem v in apps.Items.Cast<ListViewItem>().OrderByDescending(x => ((AppEntry)x.Tag).Pids.Count > 0))
            {
                AppEntry a = (AppEntry)v.Tag; bool runs = a.Pids.Count > 0; ScanResult r; ratings.TryGetValue(a.Key, out r); string side = r == null ? "" : L.T(r.Level == Level.Red ? "Suspicious" : r.Level == Level.Yellow ? "Worth a look" : "Nothing odd");
                Item i = new Item(a.Root, a.Name, string.Join(", ", new string[] { watched.Contains(a.Key) ? L.T("watched") : null, a.Conns > 0 ? L.F("connections: {0}", a.Conns) : null }.Where(x => x != null).ToArray()));
                if (group != runs) { group = runs; i.Header = L.T(runs ? "Running now" : "Not running"); }
                i.Side = side; i.Tone = r == null ? Tone.Quiet : Of(r.Level); p.Items.Add(i);
            }
            p.Empty = L.T(refreshing || list.Count == 0 ? "Checking..." : "There is nothing here."); p.Pick = delegate(object k) { showScan = false; Pick(apps, k); };
            AppEntry s = Selected(); if (s == null) { p.Detail = new Detail(); p.Detail.Title = L.T("Choose an app"); p.Detail.Text = L.T("You will see here what it may do and what it did."); return; }
            p.Picked = s.Root; Detail d = p.Detail = new Detail(); d.Title = s.Name; d.Sub = s.Root; string root = s.Root.TrimEnd('\\') + "\\", key = s.Key;
            d.Choices.Add(new Choice(L.T("Scan now"), delegate { AppEntry a = Selected(); if (a != null) { showScan = true; Enqueue(a); ShowDuty(); } }, true, false));
            if (cutOff.Any(x => x.StartsWith(root, StringComparison.OrdinalIgnoreCase))) d.Choices.Add(new Choice(L.T("Restore internet"), delegate { RunFirewall("--fw-unblock", s.Root, ""); }));
            else d.Choices.Add(new Choice(L.T("Block from internet"), delegate { BlockSelected(); }));
            d.Choices.Add(new Choice(L.T(showScan ? "Hide the scan result" : "Show the scan result"), delegate { showScan = !showScan; ShowDuty(); }));
            d.Switch = new Option(L.T("Watch this app"), "", watched.Contains(key), delegate { if (!watched.Remove(key)) watched.Add(key); SaveWatched(); foreach (ListViewItem v in apps.Items) { filling = true; v.Checked = watched.Contains(((AppEntry)v.Tag).Key); filling = false; } ShowDuty(); });
            if (showScan) d.Long = ScanText(s); else d.Facts = CardOf(s);
        }

        private void AccessNow(Page p)
        {
            p.Split = true; p.Foot = L.T("Ordinary programs can read all your files without any permission, and Windows has only one common camera, microphone and location switch for them. Apps from the Store have a switch of their own. Straznik can take away autostart and incoming connections, and give them back.");
            p.Switches.Add(new Option(L.T("Do not let new programs of unknown origin start with Windows"), "", chkTake.Checked, delegate { if (NeedAdmin("--permissions", "Changing permissions")) return; chkTake.Checked = !chkTake.Checked; ShowDuty(); }));
            for (int n = 0; n < Filters.Length; n++) { int which = n; string f = L.T(Filters[n]); p.Filters.Add(new Option(char.ToUpper(f[0]) + f.Substring(1), "", cmbAccess.SelectedIndex == n, delegate { cmbAccess.SelectedIndex = which; ShowDuty(); })); }
            bool? group = null; int doubts = access.Items.Cast<ListViewItem>().Count(v => ((Access)v.Tag).Doubt != null);
            foreach (ListViewItem v in access.Items.Cast<ListViewItem>().OrderByDescending(x => ((Access)x.Tag).Doubt != null))
            {
                Access a = (Access)v.Tag; bool odd = a.Doubt != null; Item i = new Item(KeyOf(a), a.App, L.T(a.What)); i.Side = L.T(a.State); i.Tone = odd ? Tone.Doubt : a.Allowed ? Tone.None : Tone.Quiet;
                if (group != odd) { group = odd; i.Header = odd ? L.F("Worth checking: {0}", doubts) : doubts > 0 ? L.T("Everything else") : null; }
                p.Items.Add(i);
            }
            p.Empty = L.T(reading ? "Checking..." : "There is nothing here."); p.Pick = delegate(object k) { Pick(access, k); };
            Access s = SelectedAccess(); Detail d = p.Detail = new Detail(); if (s == null) { d.Title = L.T("Choose a permission"); d.Text = L.T("You will see here who has it, when it was used and what can be done about it."); return; }
            p.Picked = KeyOf(s); d.Title = s.App; d.Sub = s.Path; d.Text = s.Doubt == null ? "" : L.T(s.Doubt);
            if (TakeAway.Can(s)) d.Choices.Add(new Choice(L.T("Take away"), delegate { Take(true); }, true, false));
            if (s.Taken != null) d.Choices.Add(new Choice(L.T("Give back"), delegate { Take(false); }, true, false));
            if (s.Settings != null) d.Choices.Add(new Choice(L.T("Open in Windows Settings"), delegate { OpenSettings(); }));
            d.Facts.Add(new Fact(L.T("What Windows says"), L.T(s.What), StateOf(s), "", s.Doubt != null ? Tone.Doubt : Tone.None));
            if (s.Records) d.Facts.Add(new Fact(L.T("What Windows says"), L.T("Last used"), s.Last == DateTime.MinValue ? L.T("never") : When(s.Last), "", Tone.None));
        }

        private void BlockedNow(Page p)
        {
            p.Text = L.T("Blocks are ordinary Windows Firewall rules. When a blocked app is updated, Straznik running as administrator blocks its new files too."); p.Empty = L.T("No program is cut off from the internet. You can do it on the card of an app.");
            foreach (IGrouping<string, string> g in blocked.Items.Cast<ListViewItem>().Select(v => (string)v.Tag).GroupBy(x => Path.GetDirectoryName(x), StringComparer.OrdinalIgnoreCase))
            {
                string first = g.First(); string[] gone = g.Where(x => !File.Exists(x)).ToArray(); Item i = new Item(g.Key, string.Join(", ", g.Select(x => Path.GetFileName(x)).ToArray()), g.Key + (gone.Length == g.Count() ? "   " + L.T("(file no longer exists: the app was updated or removed)") : ""));
                i.Choices.Add(new Choice(L.T("Restore internet"), delegate { Pick(blocked, first); UnblockSelected(); })); p.Items.Add(i);
            }
        }

        private void EventsNow(Page p)
        {
            p.Split = true; bool on = guard != null || pretend; p.Head = L.T(on ? "File protection is on" : "File protection is off"); p.Text = on ? guardInfo.Text : L.T("Watches which programs read saved passwords, keys, wallets and your documents, how much they send afterwards, and whether they encrypt your files. A frozen program can be restored without losing data.");
            p.Actions.Add(new Choice(L.T(on ? "Turn off protection" : "Turn on protection"), delegate { if (guard == null) StartGuard(); else StopGuard(); ShowDuty(); }, !on, false));
            Action<int> choose = delegate(int m) { if (NeedAdmin("--guard", "File protection")) return; SetMode(m); ShowDuty(); };
            p.Cards.Add(new Option(L.T("Observe first"), L.T("For a week I only note what I would stop, then I ask you."), mode == Reaction.Observe, delegate { choose(Reaction.Observe); }));
            p.Cards.Add(new Option(L.T("Stop at once"), L.T("A program that is a high risk is paused and you decide."), mode == Reaction.Freeze, delegate { choose(Reaction.Freeze); }));
            p.Cards.Add(new Option(L.T("Only warn"), L.T("You get a notification. Nothing is stopped."), mode == Reaction.WarnOnly, delegate { choose(Reaction.WarnOnly); }));
            p.Switches.Add(new Option(L.T("Decoy files in Documents"), "", chkDecoys.Checked, delegate { if (NeedAdmin("--guard", "File protection")) return; chkDecoys.Checked = !chkDecoys.Checked; ShowDuty(); }));
            DateTime day = DateTime.Now.Date; bool? group = null;
            foreach (ListViewItem v in events.Items.Cast<ListViewItem>().OrderByDescending(x => ((Incident)x.Tag).When))
            {
                Incident e = (Incident)v.Tag; bool today = e.When.Date == day; Item i = new Item(e, e.Program.File, v.SubItems[3].Text); i.Side = Short(e.When); i.Tone = e.Risk == Risk.Block ? Tone.Bad : e.Risk == Risk.Warning ? Tone.Doubt : Tone.Quiet;
                if (group != today) { group = today; i.Header = L.T(today ? "Today" : "Earlier"); }
                p.Items.Add(i);
            }
            p.Empty = L.T("Nothing happened so far."); p.Foot = totals.Text; p.Pick = delegate(object k) { Pick(events, k); };
            ListViewItem c = Picked(events); if (c == null) { p.Split = p.Items.Count > 0; if (p.Split) { p.Detail = new Detail(); p.Detail.Title = L.T("Choose an event"); p.Detail.Text = L.T("You will see here what it means and what to do."); } return; }
            Incident s = (Incident)c.Tag; Detail d = p.Detail = new Detail(); p.Picked = s; d.Title = s.Program.File; d.Sub = s.Program.Path; d.Text = c.SubItems[3].Text; bool here = s.Program.Path.Length > 0, fresh = s.Reasons.Count > 0;
            if (fresh) d.Text += "\r\n\r\n" + Plain.Means(s) + "\r\n\r\n" + L.F("What to do now: {0}", Plain.Step(s));
            if (here && fresh && s.Pid > 0) d.Choices.Add(new Choice(L.T("End program"), delegate { if (!TooSoon) End(s); }, s.Frozen, false));
            if (here && s.Risk != Risk.None) d.Choices.Add(new Choice(!s.Frozen ? L.T("Trust this program") : Trust.CanTrust(s.Program) ? L.T("Restore and trust") : L.T("Restore once"), delegate { if (!TooSoon) Restore(s); }));
            if (s.ReportPath != null) { d.Choices.Add(new Choice(L.T("Open report"), delegate { Open(s); })); d.Choices.Add(new Choice(L.T("Save a copy without names"), delegate { Share(s); })); }
            if (here) d.Choices.Add(new Choice(L.T("Look up on VirusTotal"), delegate { LookUp(s); }));
            string about = L.T("About this event"); d.Facts.Add(new Fact(about, L.T("Time"), s.When.ToString("yyyy-MM-dd HH:mm:ss"), "", Tone.None));
            if (s.Risk != Risk.None) d.Facts.Add(new Fact(about, L.T("Risk"), c.SubItems[2].Text, "", s.Risk == Risk.Block ? Tone.Bad : Tone.Doubt));
            if (c.SubItems[4].Text.Length > 0) d.Facts.Add(new Fact(about, L.T("Status"), c.SubItems[4].Text, "", Tone.None));
            if (!string.IsNullOrEmpty(s.StartedBy)) d.Facts.Add(new Fact(about, L.T("Started by"), s.StartedBy, "", Tone.None));
            if (!string.IsNullOrEmpty(s.Antivirus)) d.Facts.Add(new Fact(about, L.T("Antivirus"), s.Antivirus, "", Tone.None));
        }

        private static string Short(DateTime t) { return t.ToString(t.Date == DateTime.Now.Date ? "HH:mm" : "d MMM, HH:mm", CultureInfo.GetCultureInfo(L.Current)); }

        private void ChooseSensors(int m)
        {
            if (m != 0 && NeedAdmin("--sensors", "Guarding the camera and microphone")) { cmbSensors.SelectedIndex = 0; return; }
            if (admin) SetSensors(m);
            ShowDuty();
        }

        private void SensorsNow(Page p)
        {
            int now = pretend ? 1 : admin ? Trust.Get("Sensors", 0) : 0; p.Foot = sensorInfo.Text;
            p.Text = L.T("Every time a program starts using the camera or microphone, Straznik freezes it and asks you. The microphone stays muted until you agree. No answer within a minute means no.");
            p.Cards.Add(new Option(L.T("Ask me every time"), L.T("I hold my paw on both until you agree."), now == 1, delegate { ChooseSensors(1); }));
            p.Cards.Add(new Option(L.T("Completely off"), L.T("No program can use them, and nobody is asked."), now == 2, delegate { ChooseSensors(2); }));
            p.Cards.Add(new Option(L.T("Windows decides"), L.T("I do not guard them."), now == 0, delegate { ChooseSensors(0); }));
            foreach (ListViewItem v in sensors.Items)
            {
                SensorAsk a = (SensorAsk)v.Tag; Item i = new Item(a, L.F(a.Use.Camera ? "{0} wanted to use the camera" : "{0} wanted to use the microphone", a.Name), v.SubItems[3].Text); i.Side = Short(a.Asked) + (v.SubItems[5].Text.Length > 4 ? " \u2013 " + v.SubItems[5].Text.Substring(0, 5) : "");
                i.Tone = a.State == AskState.Asking ? Tone.Doubt : v.SubItems[3].Text == L.T("allowed") ? Tone.Good : Tone.Quiet;
                if (a.State == AskState.Asking || a.State == AskState.Denied) i.Choices.Add(new Choice(L.T("Allow this time"), delegate { if (!TooSoon) Answer(a, true); }));
                if (a.State == AskState.Asking) i.Choices.Add(new Choice(L.T("Deny"), delegate { if (!TooSoon) Answer(a, false); }));
                if (a.State == AskState.Allowed) i.Choices.Add(new Choice(L.T(a.Use.Camera ? "Take the camera away" : "Take the microphone away"), delegate { if (!TooSoon) Answer(a, false); }));
                p.Items.Add(i);
            }
            if (p.Items.Count > 0) p.Items[0].Header = L.T("Since the start of Straznik");
            p.Empty = L.T("No program asked for them since Straznik was started.");
        }

        private void LiveNow(Page p)
        {
            p.Head = liveInfo.Text; p.Text = L.T("Shows which programs read computer identifiers from the registry and WMI. A single read is normal; a red row means several different reads at once. Direct Windows and TPM calls are not visible.");
            p.Actions.Add(new Choice(btnLive.Text, delegate { if (session == null) StartLive(); else StopLive(); ShowDuty(); }, session == null, false));
            int n = 0; foreach (ListViewItem v in live.Items.Cast<ListViewItem>().Take(300)) { Item i = new Item(n++, v.SubItems[1].Text, v.SubItems[3].Text + ": " + v.SubItems[2].Text); i.Side = v.SubItems[0].Text; i.Tone = v.ForeColor == Color.Firebrick ? Tone.Bad : Tone.Quiet; p.Items.Add(i); }
            p.Empty = L.T(session == null ? "" : "Nobody has read them yet.");
        }

        private void SettingsNow(Page p)
        {
            Item i = new Item("install", L.T("Start with Windows"), installInfo.Text + " " + L.T("Installing copies Straznik to Program Files, where other programs cannot replace it, and starts it with Windows without asking for administrator rights each time."));
            if (btnInstall.Enabled) i.Choices.Add(new Choice(L.T(Straznik.Setup.Installed ? "Update the installed copy" : "Install"), InstallNow)); if (btnRemove.Enabled) i.Choices.Add(new Choice(L.T("Uninstall"), UninstallNow)); p.Items.Add(i);
            DateTime built = Release.Built();
            i = new Item("new", L.T("New version"), L.F("Version {0}, built on {1}. Straznik does not connect to the internet, so it cannot tell you about a new version. The button opens the page in your browser.", Application.ProductVersion, built == DateTime.MinValue ? "?" : built.ToLocalTime().ToString("yyyy-MM-dd")));
            i.Choices.Add(new Choice(L.T("Open the page"), delegate { Sys.OpenAsUser(Release.Page); })); p.Items.Add(i);
            i = new Item("language", L.T("Language"), L.T("The language changes after Straznik is restarted.")); string other = L.Current == "pl" ? "en" : "pl";
            i.Choices.Add(new Choice(other == "pl" ? "Polski" : "English", delegate { cmbLang.SelectedIndex = other == "pl" ? 1 : 0; ChooseLanguage(); })); p.Items.Add(i);
            i = new Item("cat", L.T("The cat"), L.T("Without it a simple sign shows the same.")); i.Choices.Add(new Choice(L.T(Look.Cat ? "Hide" : "Show"), delegate { chkCat.Checked = !Look.Cat; })); p.Items.Add(i);
            i = new Item("forget", L.T("What was recorded about apps"), L.T("Which kinds of files they read and where they sent data. It never leaves this computer.")); i.Choices.Add(new Choice(L.T("Delete"), delegate { activity.Forget(); status.Text = L.T("Deleted."); })); p.Items.Add(i);
            i = new Item("problem", L.T("Something does not work"), L.T("Prepares a description without names. Straznik sends nothing itself.")); i.Choices.Add(new Choice(L.T("Report a problem"), delegate { ShowProblem(); })); p.Items.Add(i);
            bool first = true;
            foreach (ListViewItem v in trusted.Items) { string id = (string)v.Tag; i = new Item(id, v.Text, ""); if (first) i.Header = L.T("Trusted programs"); first = false; i.Choices.Add(new Choice(L.T("Stop trusting"), delegate { Trust.Remove(id); ShowTrusted(); ShowDuty(); })); p.Items.Add(i); }
        }

        private void WindowsNow(Page p)
        {
            p.Text = L.T("What the antivirus built into Windows does and what is turned off. Straznik works next to it: when it reports a program, it also asks Microsoft Defender about the file. Undo works only for what was turned on here.");
            p.Actions.Add(new Choice(L.T("Open Windows Security"), delegate { Sys.OpenAsUser("ms-settings:windowsdefender"); })); p.Actions.Add(new Choice(L.T("Refresh list"), delegate { RefreshShields(); })); p.Empty = L.T("Checking...");
            foreach (ListViewItem v in shields.Items)
            {
                Defender.Item s = (Defender.Item)v.Tag; Item i = new Item(s.Name, L.T(s.Name), L.T(s.About)); i.Side = s.State; i.Tone = s.Good == true ? Tone.Good : s.Good == false ? Tone.Doubt : Tone.Quiet;
                if (s.CanTurnOn) i.Choices.Add(new Choice(L.T("Turn on"), delegate { Pick(shields, s.Name); Shield(true); }));
                if (s.Setting != null && Trust.Get(Mine(s.Setting), -1) >= 0) i.Choices.Add(new Choice(L.T("Undo"), delegate { Pick(shields, s.Name); Shield(false); }));
                p.Items.Add(i);
            }
        }

        // ---- questions about something you have just clicked ----
        // The first paragraph is the question. The last answer is the harmless one; risky: it is also the one an Enter chooses. Returns the number of the answer, the last one when the window is closed.
        internal int Choose(Mood mood, string program, string text, bool risky, params string[] answers)
        {
            int said = answers.Length - 1, opened = Environment.TickCount; Form over = Form.ActiveForm ?? (Visible ? this : null); bool sudden = over == null || mood == Mood.Alarm;
            using (Form f = new Form())
            {
                f.Text = "Straznik"; f.Icon = Icon; f.Font = Font; Scene s = new Scene(); s.Dialog = over != null && !Application.OpenForms.Cast<Form>().Any(x => x.Visible && x.TopMost); s.Mood = mood; s.Held = program == null ? Held.Paper : Held.Program; s.Name = program ?? "";
                int cut = text.IndexOf("\n\n", StringComparison.Ordinal), main = risky ? answers.Length - 1 : 0; s.Head = cut < 0 ? text : text.Substring(0, cut); s.Text = cut < 0 ? "" : text.Substring(cut + 2);
                for (int n = 0; n < answers.Length; n++) { int which = n; s.Choices.Add(new Choice(answers[n], delegate { if (sudden && unchecked((uint)(Environment.TickCount - opened)) < 700) return; said = which; f.Close(); }, n == main, n == main)); }
                Sheet.Fill(f, s); if (over != null) f.ShowDialog(over); else f.ShowDialog();
            }
            return said;
        }

        private bool Sure(string program, string text, bool risky, string yes) { return Choose(Mood.Ask, program, text, risky, yes, L.T("Cancel")) == 0; }
    }
}
