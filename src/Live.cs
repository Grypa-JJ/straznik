using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace Straznik
{
    public sealed class LiveHit
    {
        public DateTime When;
        public int Pid;
        public string Signal;
        public Cat Cat;
    }

    // Podgląd na żywo korzysta z ETW, czyli dziennika zdarzeń wbudowanego w Windows. Wymaga administratora.
    // Widzi: odczyty wybranych wartości rejestru i zapytania WMI, razem z numerem procesu.
    // Nie widzi: bezpośrednich wywołań funkcji systemowych (np. GetSystemFirmwareTable) ani rozmów z TPM.
    public sealed unsafe class LiveSession : IDisposable
    {
        private const string SessionName = "StraznikPodglad";
        public static readonly Guid RegistryProvider = new Guid("70eb4f03-c1de-4f73-a051-33d13d5413bd");
        public static readonly Guid WmiProvider = new Guid("1418ef04-b0b4-4623-bf7e-d74ab47bbdaa");
        private const ulong KeywordQueryValue = 0x400;

        [UnmanagedFunctionPointer(CallingConvention.StdCall)]
        private delegate void EventCallback(byte* record);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int StartTraceW(out ulong handle, string name, IntPtr props);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
        private static extern int ControlTraceW(ulong handle, string name, IntPtr props, uint code);
        [DllImport("advapi32.dll")]
        private static extern int EnableTraceEx2(ulong handle, ref Guid provider, uint control, byte level, ulong any, ulong all, uint timeout, IntPtr p);
        [DllImport("advapi32.dll", SetLastError = true)]
        private static extern ulong OpenTraceW(IntPtr logfile);
        [DllImport("advapi32.dll")]
        private static extern int ProcessTrace(ulong[] handles, uint count, IntPtr start, IntPtr end);
        [DllImport("advapi32.dll")]
        private static extern int CloseTrace(ulong handle);

        private readonly Action<LiveHit> sink;
        private EventCallback callback;   // pole, żeby odśmiecanie nie usunęło funkcji używanej przez Windows
        private ulong session, trace;
        private IntPtr logfile = IntPtr.Zero, namePtr = IntPtr.Zero;
        private Thread thread;

        public LiveSession(Action<LiveHit> sink) { this.sink = sink; }

        private static IntPtr NewProps()
        {
            int size = 120 + 2 * (SessionName.Length + 1) + 16;    // EVENT_TRACE_PROPERTIES (x64) + nazwa
            IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, size);          // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);            // zegar QPC
            Marshal.WriteInt32(p, 44, 0x00020000);   // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 256);          // bufor w KB
            Marshal.WriteInt32(p, 52, 16);
            Marshal.WriteInt32(p, 56, 64);
            Marshal.WriteInt32(p, 64, 0x00000100);   // EVENT_TRACE_REAL_TIME_MODE
            Marshal.WriteInt32(p, 68, 1);            // opróżnianie co sekundę
            Marshal.WriteInt32(p, 116, 120);         // LoggerNameOffset
            return p;
        }

        private static void StopByName()
        {
            IntPtr p = NewProps();
            try { ControlTraceW(0, SessionName, p, 1); } finally { Marshal.FreeHGlobal(p); }
        }

        public void Start()
        {
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException("Podgląd działa tylko w 64-bitowym Windows.");
            StopByName();   // sesja mogła zostać po nagłym zamknięciu programu
            IntPtr p = NewProps();
            try
            {
                int rc = StartTraceW(out session, SessionName, p);
                if (rc != 0) throw new Win32Exception(rc);
            }
            finally { Marshal.FreeHGlobal(p); }
            try
            {
                Enable(RegistryProvider, KeywordQueryValue);
                Enable(WmiProvider, ulong.MaxValue);
                callback = OnEvent;
                namePtr = Marshal.StringToHGlobalUni(SessionName);
                logfile = Marshal.AllocHGlobal(448);     // EVENT_TRACE_LOGFILEW (x64)
                for (int i = 0; i < 448; i++) Marshal.WriteByte(logfile, i, 0);
                Marshal.WriteIntPtr(logfile, 8, namePtr);
                Marshal.WriteInt32(logfile, 28, 0x10000100);   // czas rzeczywisty + EVENT_RECORD
                Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(callback));
                trace = OpenTraceW(logfile);
                if (trace == ulong.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                thread = new Thread(delegate() { ProcessTrace(new ulong[] { trace }, 1, IntPtr.Zero, IntPtr.Zero); });
                thread.IsBackground = true;
                thread.Start();
            }
            catch { Dispose(); throw; }
        }

        private void Enable(Guid provider, ulong keywords)
        {
            int rc = EnableTraceEx2(session, ref provider, 1, 5, keywords, 0, 0, IntPtr.Zero);
            if (rc != 0) throw new Win32Exception(rc);
        }

        public void Dispose()
        {
            if (session != 0) { StopByName(); session = 0; }
            if (trace != 0 && trace != ulong.MaxValue) { CloseTrace(trace); trace = 0; }
            // Pamięć zwalniamy dopiero, gdy wątek na pewno przestał jej używać.
            if (thread == null || thread.Join(3000))
            {
                if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
                if (namePtr != IntPtr.Zero) { Marshal.FreeHGlobal(namePtr); namePtr = IntPtr.Zero; }
            }
            thread = null;
        }

        private void OnEvent(byte* rec)
        {
            // Wyjątek nie może wyjść do kodu Windows, bo zamknąłby program.
            try
            {
                LiveHit h = Parse(*(Guid*)(rec + 24), *(ushort*)(rec + 40), rec[42], *(int*)(rec + 12), *(byte**)(rec + 96), *(ushort*)(rec + 86));
                if (h != null) sink(h);
            }
            catch (Exception) { }
        }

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
                return Hit(pid, "rejestr: " + v, c);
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

        // null, gdy napis jest dłuższy niż max (nie ma sensu go kopiować) lub nie ma końca.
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

    // Pojedynczy odczyt MachineGuid jest normalny. Alarm jest dopiero wtedy,
    // gdy jeden program w krótkim czasie zbiera kilka różnych danych o komputerze.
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
            if (path == null) return null;     // proces już się zakończył albo jest chroniony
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
                else via = " (przez " + tool + ")";
            }
            else if (path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)) return null;   // sam Windows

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
            if (alarm) r.AlarmText = r.App + " zbiera dane o komputerze: " + n + " różnych odczytów w ciągu 2 minut.";
            return r;
        }
    }
}
