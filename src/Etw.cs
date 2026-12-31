using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;

namespace Straznik
{
    public unsafe delegate void RecordHandler(Guid provider, int id, int version, int pid, byte* data, int len);

    public sealed class EtwProvider
    {
        public readonly Guid Id; public readonly ulong Keywords;
        public EtwProvider(Guid id, ulong keywords) { Id = id; Keywords = keywords; }
    }

    // A real-time ETW session: the event log built into Windows. Requires administrator rights.
    public sealed unsafe class EtwSession : IDisposable
    {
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

        private readonly string name;
        private readonly EtwProvider[] providers;
        private readonly RecordHandler handler;
        private EventCallback callback;   // a field, so the garbage collector does not remove a function Windows is using
        private ulong session, trace;
        private IntPtr logfile = IntPtr.Zero, namePtr = IntPtr.Zero;
        private Thread thread;
        private volatile bool closing;
        public Action Ended;              // called when the session ends without Dispose

        public EtwSession(string name, EtwProvider[] providers, RecordHandler handler)
        {
            this.name = name; this.providers = providers; this.handler = handler;
        }

        private IntPtr NewProps(bool fast)
        {
            int size = 120 + 2 * (name.Length + 1) + 16;    // EVENT_TRACE_PROPERTIES (x64) + name
            IntPtr p = Marshal.AllocHGlobal(size);
            for (int i = 0; i < size; i++) Marshal.WriteByte(p, i, 0);
            Marshal.WriteInt32(p, 0, size);          // Wnode.BufferSize
            Marshal.WriteInt32(p, 40, 1);            // QPC clock
            Marshal.WriteInt32(p, 44, 0x00020000);   // WNODE_FLAG_TRACED_GUID
            Marshal.WriteInt32(p, 48, 256);          // buffer size in KB
            Marshal.WriteInt32(p, 52, 16);
            Marshal.WriteInt32(p, 56, 64);
            Marshal.WriteInt32(p, 64, fast ? 0x110 : 0x100);   // real time, flush timer in milliseconds
            Marshal.WriteInt32(p, 68, fast ? 200 : 1);
            Marshal.WriteInt32(p, 116, 120);         // LoggerNameOffset
            return p;
        }

        private int Create(bool fast)
        {
            IntPtr p = NewProps(fast);
            try { return StartTraceW(out session, name, p); } finally { Marshal.FreeHGlobal(p); }
        }

        private void StopByName()
        {
            IntPtr p = NewProps(false);
            try { ControlTraceW(0, name, p, 1); } finally { Marshal.FreeHGlobal(p); }
        }

        // Events Windows threw away because nobody read them in time.
        public long Lost()
        {
            IntPtr p = NewProps(false);
            try { return ControlTraceW(0, name, p, 0) == 0 ? (uint)Marshal.ReadInt32(p, 88) : 0; } finally { Marshal.FreeHGlobal(p); }
        }

        public void Start()
        {
            if (IntPtr.Size != 8) throw new PlatformNotSupportedException("Live monitoring only works on 64-bit Windows.");
            StopByName();   // a session may be left over after a crash
            int rc = Create(true);
            if (rc == 87) rc = Create(false);
            if (rc != 0) { session = 0; throw new Win32Exception(rc); }
            try
            {
                foreach (EtwProvider p in providers)
                {
                    Guid g = p.Id;
                    rc = EnableTraceEx2(session, ref g, 1, 5, p.Keywords, 0, 0, IntPtr.Zero);
                    if (rc != 0) throw new Win32Exception(rc);
                }
                callback = OnEvent;
                namePtr = Marshal.StringToHGlobalUni(name);
                logfile = Marshal.AllocHGlobal(448);     // EVENT_TRACE_LOGFILEW (x64)
                for (int i = 0; i < 448; i++) Marshal.WriteByte(logfile, i, 0);
                Marshal.WriteIntPtr(logfile, 8, namePtr);
                Marshal.WriteInt32(logfile, 28, 0x10000100);   // real time + EVENT_RECORD
                Marshal.WriteIntPtr(logfile, 424, Marshal.GetFunctionPointerForDelegate(callback));
                trace = OpenTraceW(logfile);
                if (trace == ulong.MaxValue) throw new Win32Exception(Marshal.GetLastWin32Error());
                thread = new Thread(delegate()
                {
                    ProcessTrace(new ulong[] { trace }, 1, IntPtr.Zero, IntPtr.Zero);
                    Action e = Ended;
                    if (!closing && e != null) e();
                });
                thread.IsBackground = true;
                thread.Start();
            }
            catch { Dispose(); throw; }
        }

        public void Dispose()
        {
            closing = true;
            if (session != 0) { StopByName(); session = 0; }
            if (trace != 0 && trace != ulong.MaxValue) { CloseTrace(trace); trace = 0; }
            // Free the memory only once the thread has definitely stopped using it.
            if (thread == null || thread.Join(3000))
            {
                if (logfile != IntPtr.Zero) { Marshal.FreeHGlobal(logfile); logfile = IntPtr.Zero; }
                if (namePtr != IntPtr.Zero) { Marshal.FreeHGlobal(namePtr); namePtr = IntPtr.Zero; }
            }
            thread = null;
        }

        private void OnEvent(byte* rec)
        {
            // An exception must not escape into Windows code, it would close the program.
            try { handler(*(Guid*)(rec + 24), *(ushort*)(rec + 40), rec[42], *(int*)(rec + 12), *(byte**)(rec + 96), *(ushort*)(rec + 86)); }
            catch (Exception) { }
        }
    }
}
