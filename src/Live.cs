using System;
using System.Collections.Generic;
using System.IO;

namespace Straznik
{
    public sealed class LiveHit
    {
        public DateTime When;
        public int Pid;
        public string Signal;
        public Cat Cat;
    }

    // The live view uses ETW, the event log built into Windows. Requires administrator rights.
    // It sees reads of selected registry values and WMI queries, with the process ID.
    // It does not see direct system calls (such as GetSystemFirmwareTable) or TPM traffic.
    public sealed unsafe class LiveSession : IDisposable
    {
        public static readonly Guid RegistryProvider = new Guid("70eb4f03-c1de-4f73-a051-33d13d5413bd");
        public static readonly Guid WmiProvider = new Guid("1418ef04-b0b4-4623-bf7e-d74ab47bbdaa");
        private readonly EtwSession etw;

        public LiveSession(Action<LiveHit> sink)
        {
            etw = new EtwSession("StraznikLive", new EtwProvider[] { new EtwProvider(RegistryProvider, 0x400), new EtwProvider(WmiProvider, ulong.MaxValue) },
                delegate(Guid g, int id, int version, int pid, byte* data, int len)
                {
                    LiveHit h = Parse(g, id, version, pid, data, len);
                    if (h != null) sink(h);
                });
        }

        public void Start() { etw.Start(); }
        public void Dispose() { etw.Dispose(); }

        public static LiveHit Parse(Guid provider, int id, int version, int pid, byte* data, int len)
        {
            if (version != 0 || data == null) return null;
            byte* end = data + len;
            if (provider == RegistryProvider && id == 7)
            {
                byte* q = SkipString(data + 20, end);     // KeyObject 8, Status 4, InfoClass 4, DataSize 4, KeyName
                if (q == null) return null;
                string v = ReadString(q, end, 32);
                Cat c;
                if (v == null || !Rules.LiveValues.TryGetValue(v, out c)) return null;
                return Hit(pid, "registry: " + v, c);
            }
            if (provider == WmiProvider && id == 11)
            {
                byte* q = SkipString(data, end);          // CorrelationId
                if (q == null || q + 8 > end) return null;
                q += 8;                                   // GroupOperationId, OperationId
                string op = ReadString(q, end, 2000);
                if (op == null) return null;
                for (int i = 0; i < 4; i++) { q = SkipString(q, end); if (q == null) return null; }  // Operation, ClientMachine, FQDN, User
                if (q + 4 > end) return null;
                int client = *(int*)q;
                foreach (KeyValuePair<string, Cat> kv in Rules.LiveWmi)
                    if (op.IndexOf(kv.Key, StringComparison.OrdinalIgnoreCase) >= 0) return Hit(client, "WMI: " + kv.Key, kv.Value);
            }
            return null;
        }

        private static LiveHit Hit(int pid, string signal, Cat c)
        {
            LiveHit h = new LiveHit();
            h.When = DateTime.Now; h.Pid = pid; h.Signal = signal; h.Cat = c;
            return h;
        }

        private static byte* SkipString(byte* p, byte* end)
        {
            for (; p + 2 <= end; p += 2) if (*(char*)p == '\0') return p + 2;
            return null;
        }

        // null when the string is longer than max (no point in copying it) or has no end.
        private static string ReadString(byte* p, byte* end, int max)
        {
            int n = 0;
            for (byte* q = p; q + 2 <= end; q += 2, n++)
            {
                if (*(char*)q == '\0') return new string((char*)p, 0, n);
                if (n >= max) return null;
            }
            return null;
        }
    }

    public sealed class LiveRow
    {
        public DateTime When;
        public string App, Path, Signal;
        public Cat Cat;
        public bool Alarm;
        public string AlarmText;
    }

    // A single MachineGuid read is normal. An alarm is raised only
    // when one program collects several different facts about the computer in a short time.
    public sealed class LiveTracker
    {
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(2), Quiet = TimeSpan.FromMinutes(10);
        private static readonly HashSet<string> Tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "reg.exe", "wmic.exe", "powershell.exe", "pwsh.exe", "cmd.exe", "conhost.exe" };

        private sealed class Seen
        {
            public Dictionary<string, DateTime> Signals = new Dictionary<string, DateTime>();
            public Dictionary<string, Cat> Cats = new Dictionary<string, Cat>();
            public DateTime LastAlarm = DateTime.MinValue;
        }

        private readonly Dictionary<string, Seen> apps = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
        private readonly Func<int, string> pathOf;
        private readonly Func<int, int> parentOf;
        private readonly string windows;

        public LiveTracker(Func<int, string> pathOf, Func<int, int> parentOf, string windowsDir)
        {
            this.pathOf = pathOf; this.parentOf = parentOf; windows = windowsDir.TrimEnd('\\') + "\\";
        }

        public LiveRow Add(LiveHit h)
        {
            string path = pathOf(h.Pid), via = "";
            if (path == null) return null;     // the process has already exited or is protected
            if (Tools.Contains(Path.GetFileName(path)))
            {
                string tool = Path.GetFileName(path);
                int pid = h.Pid;
                for (int i = 0; i < 4; i++)
                {
                    pid = parentOf(pid);
                    string pp = pid > 0 ? pathOf(pid) : null;
                    if (pp == null) break;
                    path = pp;
                    if (!Tools.Contains(Path.GetFileName(pp))) break;
                }
                if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) path = pathOf(h.Pid) ?? path;
                else via = " (via " + tool + ")";
            }
            else if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return null;   // Windows itself

            Seen s;
            if (!apps.TryGetValue(path, out s)) { s = new Seen(); apps[path] = s; }
            DateTime last;
            bool repeat = s.Signals.TryGetValue(h.Signal, out last) && h.When - last < Window;
            s.Signals[h.Signal] = h.When; s.Cats[h.Signal] = h.Cat;

            int n = 0; HashSet<Cat> cats = new HashSet<Cat>();
            foreach (KeyValuePair<string, DateTime> kv in s.Signals)
                if (h.When - kv.Value < Window) { n++; cats.Add(s.Cats[kv.Key]); }
            bool alarm = (n >= 4 || (n >= 2 && cats.Count >= 2)) && h.When - s.LastAlarm > Quiet;
            if (repeat && !alarm) return null;
            if (alarm) s.LastAlarm = h.When;

            LiveRow r = new LiveRow();
            r.When = h.When; r.App = Path.GetFileName(path) + via; r.Path = path; r.Signal = h.Signal; r.Cat = h.Cat; r.Alarm = alarm;
            if (alarm) r.AlarmText = r.App + " is collecting data about this computer: " + n + " different reads within 2 minutes.";
            return r;
        }
    }
}
