using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace Straznik
{
    // A command from a web page that was about to be run, or was just started.
    public sealed class Caught
    {
        public DateTime When = DateTime.Now;
        public string Text, From, Site;                       // From: the program that put it on the clipboard, null if unknown. Site: the page, if the browser told
        public Lure.Verdict What;
        public bool Taken;                                    // it is no longer on the clipboard
        public int Pid; public string Path; public bool Frozen;                                 // it runs
        public Dictionary<int, string> Children = new Dictionary<int, string>();
    }

    // Looks at the clipboard and at the window in front. When a command from a web page is about to be pasted where it would run, takes it off the clipboard and asks.
    // If it is started anyway, freezes the program before it does anything. Needs no administrator rights. Nothing from the clipboard is written to the disk.
    public sealed class LureGuard : IDisposable
    {
        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent f, int pid, int thread, uint flags);
        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr h);
        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern int GetWindowThreadProcessId(IntPtr h, out int pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassNameW(IntPtr h, StringBuilder s, int n);
        [DllImport("kernel32.dll", EntryPoint = "K32EnumProcesses")]
        private static extern bool EnumProcesses([Out] int[] pids, int bytes, out int got);
        private delegate void WinEvent(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint thread, uint time);

        private sealed class Listener : NativeWindow
        {
            public Action Changed;
            protected override void WndProc(ref Message m) { if (m.Msg == 0x031D) Changed(); base.WndProc(ref m); }
        }

        public const int Minutes = 10;            // how long a command that was once on the clipboard is remembered
        public Action<Caught> Ask;                // the command was taken away or its program is frozen
        public Action<Caught> Tell;               // looks like the instructions of an ordinary installer, about to be pasted into a console
        private readonly Thread thread; private readonly ManualResetEvent ready = new ManualResetEvent(false);
        private readonly int self = System.Diagnostics.Process.GetCurrentProcess().Id;
        private WindowsFormsSynchronizationContext here;
        private WinEvent keep;                    // Windows calls it, so it must not be collected
        private System.Windows.Forms.Timer look;
        private Caught armed; private DateTime until; private bool onClipboard; private string told;
        private readonly HashSet<string> allowed = new HashSet<string>(StringComparer.Ordinal);
        private HashSet<int> known = new HashSet<int>(); private readonly Dictionary<int, int> young = new Dictionary<int, int>();       // young: the command line could not be read yet -> how often it was tried
        private int[] pids = new int[2048];

        public LureGuard() { thread = new Thread(Run); thread.IsBackground = true; thread.SetApartmentState(ApartmentState.STA); thread.Priority = ThreadPriority.AboveNormal; }
        public void Start() { thread.Start(); ready.WaitOne(3000); }

        public void Dispose()
        {
            if (here != null) here.Post(delegate { Application.ExitThread(); }, null);
            if (thread.IsAlive) thread.Join(2000);
        }

        private void Run()
        {
            here = new WindowsFormsSynchronizationContext(); SynchronizationContext.SetSynchronizationContext(here);
            Listener l = new Listener(); l.Changed = delegate { Safe(OnClipboard); };
            CreateParams p = new CreateParams(); p.Parent = new IntPtr(-3); l.CreateHandle(p);                  // a window only for messages
            ClipGuard.AddClipboardFormatListener(l.Handle);
            keep = delegate(IntPtr hook, uint ev, IntPtr window, int obj, int child, uint t, uint time) { Safe(delegate { OnFront(window); }); };
            IntPtr h = SetWinEventHook(3, 3, IntPtr.Zero, keep, 0, 0, 0);                                       // another window came to the front
            look = new System.Windows.Forms.Timer(); look.Interval = 15; look.Tick += delegate { Safe(OnTick); };
            ready.Set();
            Application.Run();
            UnhookWinEvent(h); look.Dispose(); l.DestroyHandle();
        }

        // The clipboard belongs to everybody, and programs come and go: one failure must not end the watch.
        private static void Safe(Action a)
        {
            try { a(); }
            catch (ExternalException) { } catch (ArgumentException) { } catch (InvalidOperationException) { } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        private void OnClipboard()
        {
            int owner = ClipGuard.OwnerPid();
            if (owner == self) { onClipboard = false; return; }
            string text = Clipboard.ContainsText() ? Clipboard.GetText() : null; Lure.Verdict v = Lure.Judge(text);
            onClipboard = false;
            if (v.Level == 0 || allowed.Contains(text)) return;
            string from = owner == 0 ? null : Sys.PathOf(owner);
            // People who write commands copy them all the time between their own tools.
            if (!Lure.Stranger(from) && (v.Level < 2 || Lure.Tool(from))) return;
            Caught c = new Caught(); c.Text = text; c.What = v; c.From = from; c.Site = Site();
            armed = c; until = DateTime.Now.AddMinutes(Minutes); onClipboard = true;
            known = Running(); young.Clear(); look.Start();
            OnFront(GetForegroundWindow());
        }

        // Browsers note the address of the page next to the text.
        private static string Site()
        {
            IDataObject d = Clipboard.GetDataObject(); MemoryStream m = d == null ? null : d.GetData("Chromium internal source URL") as MemoryStream; Uri u;
            string s = m == null ? null : Encoding.UTF8.GetString(m.ToArray()).TrimEnd('\0');
            if (s == null && (m = d == null ? null : d.GetData("text/x-moz-url-priv") as MemoryStream) != null) s = Encoding.Unicode.GetString(m.ToArray()).Split('\n')[0].TrimEnd('\0');        // Firefox
            return s != null && Uri.TryCreate(s, UriKind.Absolute, out u) && u.Host.Length > 0 ? u.Host : null;
        }

        private void OnFront(IntPtr window)
        {
            if (armed == null || !onClipboard || window == IntPtr.Zero) return;
            int pid; GetWindowThreadProcessId(window, out pid); if (pid == self) return;
            StringBuilder s = new StringBuilder(100); GetClassNameW(window, s, s.Capacity);
            int react = Lure.React(armed.What.Level, Lure.Of(Sys.PathOf(pid), s.ToString()));
            if (react == 1 && told != armed.Text) { told = armed.Text; if (Tell != null) Tell(armed); }          // once, although a browser may write the clipboard several times
            if (react != 2) return;
            Clipboard.Clear(); onClipboard = false; armed.Taken = true;
            if (Ask != null) Ask(armed);
        }

        private HashSet<int> Running()
        {
            int got; HashSet<int> r = new HashSet<int>();
            while (EnumProcesses(pids, pids.Length * 4, out got) && got == pids.Length * 4) pids = new int[pids.Length * 2];
            for (int i = 0; i < got / 4; i++) r.Add(pids[i]);
            return r;
        }

        private void OnTick()
        {
            if (armed == null || DateTime.Now > until) { armed = null; look.Stop(); return; }
            HashSet<int> now = Running();
            foreach (int pid in now) if (!known.Contains(pid)) young[pid] = 0;
            known = now;
            foreach (int pid in young.Keys.ToArray())
            {
                string cmd = Sys.CommandLine(pid);
                if (string.IsNullOrEmpty(cmd) && now.Contains(pid) && ++young[pid] < 20) continue;
                young.Remove(pid);
                if (Lure.Same(cmd, armed.Text)) Stop(pid);
            }
        }

        private void Stop(int pid)
        {
            string path = Sys.PathOf(pid); if (path == null || pid == self) return;
            if (armed.What.Level < 2 && Lure.IsConsole(Sys.PathOf(Sys.ParentOf(pid)))) return;                 // typed into a console, where such instructions belong
            Caught c = new Caught(); c.Text = armed.Text; c.What = armed.What; c.From = armed.From; c.Site = armed.Site; c.Taken = armed.Taken; c.Pid = pid; c.Path = path;
            c.Frozen = Blocker.Freeze(pid, path);
            foreach (int k in Running()) if (Sys.ParentOf(k) == pid) { string p = Sys.PathOf(k); if (p != null && Blocker.Freeze(k, p)) c.Children[k] = p; }
            if (onClipboard) Safe(delegate { Clipboard.Clear(); onClipboard = false; });                        // one question about one command
            if (Ask != null) Ask(c);
        }

        // ---- the answer ----
        public void Allow(Caught c)
        {
            if (here == null) return;
            here.Post(delegate
            {
                Safe(delegate
                {
                    allowed.Add(c.Text); if (armed != null && armed.Text == c.Text) armed = null;
                    if (c.Pid != 0) { foreach (KeyValuePair<int, string> k in c.Children) Blocker.Resume(k.Key, k.Value); if (c.Frozen) Blocker.Resume(c.Pid, c.Path); }
                    else if (c.Taken) Clipboard.SetText(c.Text);
                });
            }, null);
        }

        // Safe to call twice.
        public static void Deny(Caught c)
        {
            if (c.Pid == 0) return;
            Blocker.Kill(c.Pid, c.Path); foreach (KeyValuePair<int, string> k in c.Children) Blocker.Kill(k.Key, k.Value);
        }
    }
}
