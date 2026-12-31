using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace Straznik
{
    public enum AskState { Asking, Allowed, Denied, Ended }

    public sealed class SensorUse
    {
        public bool Camera; public string App; public long Start;
        public string Key { get { return (Camera ? "c|" : "m|") + App; } }
    }

    // One use of the camera or the microphone, from the question to the end.
    public sealed class SensorAsk
    {
        public SensorUse Use; public AskState State; public bool Frozen, Stuck, Quiet, NotFreezable;
        public DateTime Asked, Decided, Stopped; public List<int> Pids; public int ReactionMs;
        public string Name { get { return Use.App.IndexOf('\\') >= 0 ? Path.GetFileName(Use.App) : Use.App.Split('_')[0]; } }
    }

    // What the gate can do to the system. The tests use a fake one.
    public interface ISensorHands
    {
        List<SensorUse> Active();
        List<int> Pids(string app);
        bool Freeze(int pid);
        void Resume(int pid);
        void CoverMicrophone(bool on);
        bool CutCamera();                 // disconnects the camera from every program
        void ReleaseCamera();
    }

    // Keeps a hand over the camera and the microphone: every use has to be allowed, every time.
    // Windows reports the moment a program starts using a device. The program is frozen at that moment, before the camera
    // has warmed up, and the microphone is muted until you agree.
    public sealed class SensorGate
    {
        public const int AskSeconds = 60, GraceSeconds = 10, QuietSeconds = 60;
        private readonly ISensorHands hands;
        private readonly Action<SensorAsk> changed;
        private readonly List<SensorAsk> live = new List<SensorAsk>();
        private readonly Dictionary<string, long> stale = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DateTime> refused = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<KeyValuePair<SensorAsk, bool>> answers = new ConcurrentQueue<KeyValuePair<SensorAsk, bool>>();
        private DateTime cutAt = DateTime.MinValue;

        public SensorGate(ISensorHands hands, Action<SensorAsk> changed) { this.hands = hands; this.changed = changed; }

        public void Answer(SensorAsk a, bool allow) { answers.Enqueue(new KeyValuePair<SensorAsk, bool>(a, allow)); }

        public void Poll(DateTime now)
        {
            List<SensorUse> act = hands.Active();
            KeyValuePair<SensorAsk, bool> ans;
            while (answers.TryDequeue(out ans)) if (live.Contains(ans.Key)) Decide(ans.Key, ans.Value, now);

            foreach (SensorAsk a in live.ToArray())
            {
                SensorUse u = act.FirstOrDefault(x => x.Key.Equals(a.Use.Key, StringComparison.OrdinalIgnoreCase));
                if (u != null && (u.Start == a.Use.Start || a.State == AskState.Allowed)) { a.Use = u; a.Stopped = DateTime.MinValue; }   // apps restart the stream while setting up a call
                else if (u == null && a.State == AskState.Asking && hands.Pids(a.Use.App).Count > 0) { }                                    // frozen, so it cannot report anything
                else if (a.State == AskState.Allowed && a.Stopped == DateTime.MinValue) a.Stopped = now;
                else if (a.State != AskState.Allowed || (now - a.Stopped).TotalSeconds >= GraceSeconds) End(a);
                if (a.State == AskState.Asking && (now - a.Asked).TotalSeconds >= AskSeconds) Decide(a, false, now);
            }

            foreach (SensorUse u in act)
            {
                long old;
                if (live.Any(a => a.Use.Key.Equals(u.Key, StringComparison.OrdinalIgnoreCase)) || (stale.TryGetValue(u.Key, out old) && old == u.Start)) continue;
                SensorAsk a2 = new SensorAsk(); a2.Use = u; a2.Asked = now; a2.Pids = hands.Pids(u.App);
                if (a2.Pids.Count == 0) { stale[u.Key] = u.Start; continue; }          // left over from a crash: the program is not running
                Freeze(a2);
                a2.ReactionMs = (int)Math.Max(0, Math.Min(int.MaxValue, (now.ToFileTimeUtc() - u.Start) / 10000));
                live.Add(a2);
                DateTime no;
                if (refused.TryGetValue(u.Key, out no) && (now - no).TotalSeconds < QuietSeconds) { a2.Quiet = true; Decide(a2, false, now); }
                else changed(a2);
            }

            bool micOpen = live.Any(a => !a.Use.Camera && a.State == AskState.Allowed);
            // A refused program hears silence. It may not listen in while the microphone is open for another one.
            foreach (SensorAsk a in live) if (!a.Use.Camera && a.State == AskState.Denied) { if (micOpen && !a.Frozen) Freeze(a); else if (!micOpen && a.Frozen) Thaw(a); }
            hands.CoverMicrophone(!micOpen);
            if (cutAt != DateTime.MinValue && (now - cutAt).TotalMilliseconds >= 1500) { cutAt = DateTime.MinValue; hands.ReleaseCamera(); }
        }

        private void Decide(SensorAsk a, bool allow, DateTime now)
        {
            a.Decided = now; a.Stuck = false;
            a.State = allow ? AskState.Allowed : AskState.Denied;
            if (allow)
            {
                refused.Remove(a.Use.Key);
                if (!a.Use.Camera) hands.CoverMicrophone(false);
                Thaw(a);
            }
            else
            {
                refused[a.Use.Key] = now;
                if (a.Use.Camera)
                {
                    // Pull the camera away while the program is frozen, then let the program continue without it.
                    bool shared = live.Any(x => x != a && x.Use.Camera && x.State == AskState.Allowed);
                    if (!shared && hands.CutCamera()) { cutAt = now; Thaw(a); } else a.Stuck = true;
                }
                else if (!live.Any(x => x != a && !x.Use.Camera && x.State == AskState.Allowed)) Thaw(a);
            }
            changed(a);
        }

        private void Freeze(SensorAsk a)
        {
            int n = 0; foreach (int p in a.Pids) if (hands.Freeze(p)) n++;
            a.Frozen = n > 0; a.NotFreezable = n == 0;
        }

        private void Thaw(SensorAsk a) { if (a.Frozen) foreach (int p in a.Pids) hands.Resume(p); a.Frozen = false; }

        private void End(SensorAsk a) { Thaw(a); live.Remove(a); a.State = AskState.Ended; changed(a); }

        // Turning the gate off must leave nothing frozen, muted or disconnected.
        public void Stop()
        {
            foreach (SensorAsk a in live.ToArray()) End(a);
            hands.CoverMicrophone(false);
            hands.ReleaseCamera();
        }
    }

    // Windows keeps a record of every use of the camera and the microphone (Settings > Privacy shows it as "last used").
    public static class Consent
    {
        public const string Store = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

        public static List<RegistryKey> Hives()
        {
            List<RegistryKey> l = new List<RegistryKey>(); l.Add(Registry.LocalMachine);
            foreach (string sid in Registry.Users.GetSubKeyNames())
                if (!sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase) && sid != ".DEFAULT")
                    try { RegistryKey k = Registry.Users.OpenSubKey(sid); if (k != null) l.Add(k); } catch (System.Security.SecurityException) { }
            return l;
        }

        public static List<SensorUse> Active(IEnumerable<RegistryKey> hives, string store)
        {
            List<SensorUse> r = new List<SensorUse>();
            foreach (RegistryKey hive in hives)
                foreach (string sensor in new string[] { "webcam", "microphone" })
                    using (RegistryKey k = hive.OpenSubKey(store + "\\" + sensor))
                    {
                        if (k == null) continue;
                        foreach (string n in k.GetSubKeyNames())
                            if (n != "NonPackaged") Add(r, k, n, n, sensor);
                        using (RegistryKey np = k.OpenSubKey("NonPackaged"))
                            if (np != null) foreach (string n in np.GetSubKeyNames()) Add(r, np, n, n.Replace('#', '\\'), sensor);
                    }
            return r;
        }

        private static void Add(List<SensorUse> r, RegistryKey parent, string name, string app, string sensor)
        {
            using (RegistryKey k = parent.OpenSubKey(name))
            {
                if (k == null) return;
                object s = k.GetValue("LastUsedTimeStart"), e = k.GetValue("LastUsedTimeStop");
                if (!(s is long) || (long)s <= 0 || (e is long && (long)e >= (long)s)) return;
                SensorUse u = new SensorUse(); u.Camera = sensor == "webcam"; u.App = app; u.Start = (long)s;
                r.Add(u);
            }
        }

        // Processes of an app given by path or by package family name (Name_publisherid).
        public static List<int> Pids(string app)
        {
            string a = null, b = null;
            if (app.IndexOf('\\') < 0) { int u = app.LastIndexOf('_'); if (u <= 0) return new List<int>(); a = app.Substring(0, u) + "_"; b = app.Substring(u + 1); }
            List<int> r = new List<int>(); string store = PackageFolder(app);
            foreach (System.Diagnostics.Process p in System.Diagnostics.Process.GetProcesses())
            {
                int pid = p.Id; p.Dispose();
                string path = Sys.PathOf(pid);
                if (path == null) continue;
                if (a != null ? InPackage(path, a, b) : store != null ? path.StartsWith(store, StringComparison.OrdinalIgnoreCase) : path.Equals(app, StringComparison.OrdinalIgnoreCase)) r.Add(pid);
            }
            return r;
        }

        // C:\Program Files\WindowsApps\Name_1.0_x64__id\app.exe -> the folder of the package. The helpers of a Store app belong to it. Otherwise null.
        private static string PackageFolder(string path)
        {
            int i = path.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase), j = i < 0 ? -1 : path.IndexOf('\\', i + 13);
            return j < 0 ? null : path.Substring(0, j + 1);
        }

        private static bool InPackage(string path, string name, string publisher)
        {
            foreach (string part in path.Split('\\'))
                if (part.StartsWith(name, StringComparison.OrdinalIgnoreCase) && part.EndsWith("_" + publisher, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }

    // Who uses the camera and the microphone right now, asked from Windows itself. Windows reports the camera before the first picture
    // is ready. The record in the registry is only a second opinion: newer versions of Windows 11 no longer keep it there, parts of
    // Windows were never in it, and any program could change it.
    public sealed class LiveUses : IDisposable
    {
        [ComImport, Guid("683F7A5E-4A19-43CD-B1A9-DBF4AB3F7777"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IReports { [PreserveSig] int GetCount(out uint n); [PreserveSig] int GetReport(uint i, out ICameraReport r); }
        [ComImport, Guid("3E8C4BE1-A8C2-4528-90DE-2851BDE5FEAD"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICameraReport
        {
            [PreserveSig] int GetFriendlyName(IntPtr s, uint n, out uint written); [PreserveSig] int GetSymbolicLink(IntPtr s, uint n, out uint written);
            [PreserveSig] int GetProcessCount(out uint n); [PreserveSig] int GetProcess(uint i, out IProcessReport p);
        }
        [ComImport, Guid("39DC7F4A-B141-4719-813C-A7F46162A2B8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IProcessReport { [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int GetStreamingState(out int on); }
        [ComImport, Guid("DE5072EE-DBE3-46DC-8A87-B6F631194751"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IReportCallback { [PreserveSig] int OnActivitiesReport(IReports r); }
        [ComImport, Guid("D0CEF145-B3F4-4340-A2E5-7A5080CA05CB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IActivityMonitor { [PreserveSig] int Start(); [PreserveSig] int Stop(); }
        [DllImport("mfplat.dll")]
        private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfsensorgroup.dll")]
        private static extern int MFCreateSensorActivityMonitor(IReportCallback c, out IActivityMonitor m);

        private sealed class Callback : IReportCallback
        {
            private readonly LiveUses to; public Callback(LiveUses to) { this.to = to; }
            public int OnActivitiesReport(IReports r) { try { to.OnReport(r); } catch (Exception) { } return 0; }       // an exception must not escape into Windows code
        }

        public readonly AutoResetEvent Changed = new AutoResetEvent(false);
        public bool Camera, Microphone;                      // Windows answers
        public volatile bool MicrophoneOpen;                 // somebody may listen now, so newcomers have to be found at once. Otherwise they hear silence anyway
        public DateTime Since;
        private readonly Dictionary<int, long> eyes = new Dictionary<int, long>(), ears = new Dictionary<int, long>();      // process -> since when
        private readonly Dictionary<string, DateTime> alone = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
        private IActivityMonitor monitor; private Callback callback; private readonly MicCover.Ears hearing = new MicCover.Ears(); private int heard;

        public void Open()
        {
            Since = DateTime.UtcNow;
            try { if (MFStartup(0x20070, 1) == 0 && MFCreateSensorActivityMonitor(callback = new Callback(this), out monitor) == 0) Camera = monitor.Start() == 0; }
            catch (DllNotFoundException) { } catch (EntryPointNotFoundException) { }                                        // Windows without its media features
            try { Microphone = hearing.Now() != null; } catch (COMException) { }
        }

        public void Dispose() { if (monitor != null) monitor.Stop(); monitor = null; }

        private void OnReport(IReports r)
        {
            HashSet<int> now = new HashSet<int>(); uint n, m, pid; int on;
            if (r.GetCount(out n) != 0) return;
            for (uint i = 0; i < n; i++)
            {
                ICameraReport c; if (r.GetReport(i, out c) != 0 || c.GetProcessCount(out m) != 0) continue;
                for (uint k = 0; k < m; k++) { IProcessReport p; if (c.GetProcess(k, out p) == 0 && p.GetProcessId(out pid) == 0 && p.GetStreamingState(out on) == 0 && on != 0) now.Add((int)pid); }
            }
            lock (eyes) Keep(eyes, now);
            Changed.Set();
        }

        private static void Keep(Dictionary<int, long> d, ICollection<int> now)
        {
            foreach (int gone in d.Keys.Where(x => !now.Contains(x)).ToArray()) d.Remove(gone);
            foreach (int p in now) if (!d.ContainsKey(p)) d[p] = DateTime.UtcNow.ToFileTimeUtc();
        }

        public List<SensorUse> Now(List<SensorUse> record)
        {
            List<SensorUse> r = new List<SensorUse>();
            if (Microphone && (MicrophoneOpen || Environment.TickCount - heard > 250 || Environment.TickCount < heard))
                try { heard = Environment.TickCount; Keep(ears, hearing.Now() ?? new HashSet<int>()); } catch (COMException) { }        // a device was unplugged
            lock (eyes) foreach (KeyValuePair<int, long> e in eyes) Add(r, true, Sys.PathOf(e.Key), e.Value);
            foreach (KeyValuePair<int, long> e in ears) Add(r, false, Sys.PathOf(e.Key), e.Value);
            return Merge(r, record, alone, Camera, Microphone, Since, DateTime.UtcNow, PathOf);
        }

        private static void Add(List<SensorUse> r, bool camera, string app, long start)
        {
            if (app == null) return;
            SensorUse u = r.FirstOrDefault(x => x.Camera == camera && x.App.Equals(app, StringComparison.OrdinalIgnoreCase));
            if (u == null) { u = new SensorUse(); u.Camera = camera; u.App = app; u.Start = start; r.Add(u); } else u.Start = Math.Min(u.Start, start);     // several processes of one program
        }

        private static string PathOf(string app) { return app.IndexOf('\\') >= 0 ? app : Consent.Pids(app).Select(p => Sys.PathOf(p)).FirstOrDefault(p => p != null); }

        // The record counts at once where Windows does not answer directly. Otherwise only when it keeps saying for two seconds what the live list does not know.
        public static List<SensorUse> Merge(List<SensorUse> live, List<SensorUse> record, Dictionary<string, DateTime> alone, bool camera, bool microphone, DateTime since, DateTime now, Func<string, string> pathOf)
        {
            List<SensorUse> r = new List<SensorUse>(live); HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (SensorUse u in record)
            {
                if (!(u.Camera ? camera : microphone)) { r.Add(u); continue; }
                if (u.Start < since.ToFileTimeUtc()) continue;                   // left over from an earlier crash
                string path = pathOf(u.App); DateTime first;
                if (path == null || live.Any(x => x.Camera == u.Camera && x.App.Equals(path, StringComparison.OrdinalIgnoreCase))) continue;
                seen.Add(u.Key);
                if (!alone.TryGetValue(u.Key, out first)) alone[u.Key] = first = now;
                if ((now - first).TotalSeconds >= 2) r.Add(u);
            }
            foreach (string k in alone.Keys.Where(x => !seen.Contains(x)).ToArray()) alone.Remove(k);
            return r;
        }
    }

    // Mutes every microphone in Windows and remembers which ones it muted, also after a crash.
    public sealed class MicCover
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class Enumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int mask, out ICollection c); void Unused(); [PreserveSig] int GetDevice([MarshalAs(UnmanagedType.LPWStr)] string id, out IDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ICollection { [PreserveSig] int GetCount(out uint n); [PreserveSig] int Item(uint i, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDevice
        {
            [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o);
            [PreserveSig] int OpenPropertyStore(int access, out IntPtr store);
            [PreserveSig] int GetId([MarshalAs(UnmanagedType.LPWStr)] out string id);
            [PreserveSig] int GetState(out int state);
        }
        // What the sound settings of Windows use to turn a microphone off. Switching off its device, as Device Manager does, changes nothing: programs go on listening.
        [ComImport, Guid("870AF99C-171D-4F9E-AF0D-E63DF40C2BC9")]
        private class Policy { }
        [ComImport, Guid("F8679F50-850A-41CF-9C72-430F290290C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPolicy
        {
            void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10(); void Unused11();
            [PreserveSig] int SetEndpointVisibility([MarshalAs(UnmanagedType.LPWStr)] string id, int visible);
        }

        public static bool Switch(string id, bool on) { try { return ((IPolicy)new Policy()).SetEndpointVisibility(id, on ? 1 : 0) == 0 && IsOff(id) != on; } catch (COMException) { return false; } catch (InvalidCastException) { return false; } }
        public static bool IsHere(string id) { IDevice d; int state; try { return ((IEnumerator)new Enumerator()).GetDevice(id, out d) == 0 && d.GetState(out state) == 0 && state != 4; } catch (COMException) { return false; } }      // 4: not connected now
        public static bool IsOff(string id) { IDevice d; int state; try { return ((IEnumerator)new Enumerator()).GetDevice(id, out d) == 0 && d.GetState(out state) == 0 && state == 2; } catch (COMException) { return false; } }

        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p); [PreserveSig] int UnregisterControlChangeNotify(IntPtr p); [PreserveSig] int GetChannelCount(out uint n);
            [PreserveSig] int SetMasterVolumeLevel(float v, ref Guid c); [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid c);
            [PreserveSig] int GetMasterVolumeLevel(out float v); [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(uint ch, float v, ref Guid c); [PreserveSig] int SetChannelVolumeLevelScalar(uint ch, float v, ref Guid c);
            [PreserveSig] int GetChannelVolumeLevel(uint ch, out float v); [PreserveSig] int GetChannelVolumeLevelScalar(uint ch, out float v);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool mute, ref Guid c); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool mute);
        }

        private static readonly string Note = "muted-microphones.txt";
        private static string NoteFile { get { return Path.Combine(Straznik.Store.Dir, Note); } }
        private readonly HashSet<string> ours = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private bool covered; private int last;
        public Action Tampered;         // someone switched the microphone on while it was covered

        // Calls f(id, muted) for every active microphone; f returns the new state or null to leave it alone.
        private static int Each(Func<string, bool, bool?> f)
        {
            ICollection c; uint n; int done = 0; Guid none = Guid.Empty, iid = typeof(IVolume).GUID;
            IEnumerator e = (IEnumerator)new Enumerator();
            if (e.EnumAudioEndpoints(1, 1, out c) != 0 || c.GetCount(out n) != 0) return 0;
            for (uint i = 0; i < n; i++)
            {
                IDevice d; string id; object o; bool muted;
                if (c.Item(i, out d) != 0 || d.GetId(out id) != 0 || d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0) continue;
                IVolume v = (IVolume)o;
                if (v.GetMute(out muted) != 0) continue;
                done++;
                bool? want = f(id, muted);
                if (want.HasValue && want.Value != muted) v.SetMute(want.Value, ref none);
            }
            return done;
        }

        public static int Count() { return Each(delegate { return null; }); }

        // Which microphones are on, to compare before and after.
        public static string States() { SortedSet<string> l = new SortedSet<string>(StringComparer.Ordinal); Each(delegate(string id, bool muted) { l.Add(id + (muted ? " off" : " on")); return null; }); return string.Join("\n", l.ToArray()); }

        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessionManager { [PreserveSig] int Unused1(IntPtr a, uint f, out IntPtr c); [PreserveSig] int Unused2(IntPtr a, uint f, out IntPtr c); [PreserveSig] int GetSessionEnumerator(out ISessions s); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISessions { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, out ISession s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ISession
        {
            [PreserveSig] int GetState(out int state);
            void Unused1(); void Unused2(); void Unused3(); void Unused4(); void Unused5(); void Unused6(); void Unused7(); void Unused8(); void Unused9(); void Unused10();
            [PreserveSig] int GetProcessId(out uint pid);
        }

        // Processes that are recording from any microphone now. null: Windows does not answer.
        public static HashSet<int> Listeners() { return new Ears().Now(); }

        // Asked several times a second, so the list of microphones is kept for three seconds.
        public sealed class Ears
        {
            private readonly List<object> microphones = new List<object>(); private int made; private bool any;
            private readonly int me = System.Diagnostics.Process.GetCurrentProcess().Id;

            public HashSet<int> Now()
            {
                if (!any || Environment.TickCount - made > 3000 || Environment.TickCount < made) { any = Find(); made = Environment.TickCount; }
                if (!any) return null;
                HashSet<int> r = new HashSet<int>();
                foreach (object o in microphones)
                {
                    ISessions all; int k;
                    if (((ISessionManager)o).GetSessionEnumerator(out all) != 0) continue;
                    if (all.GetCount(out k) == 0)
                        for (int j = 0; j < k; j++) { ISession s; int state; uint pid; if (all.GetSession(j, out s) != 0) continue; if (s.GetState(out state) == 0 && state == 1 && s.GetProcessId(out pid) >= 0 && pid != 0 && pid != me) r.Add((int)pid); Marshal.ReleaseComObject(s); }
                    Marshal.ReleaseComObject(all);
                }
                return r;
            }

            private bool Find()
            {
                foreach (object o in microphones) Marshal.ReleaseComObject(o);
                microphones.Clear(); ICollection c; uint n; Guid iid = typeof(ISessionManager).GUID; IEnumerator e = (IEnumerator)new Enumerator();
                if (e.EnumAudioEndpoints(1, 1, out c) != 0 || c.GetCount(out n) != 0) return false;
                for (uint i = 0; i < n; i++) { IDevice d; object o; if (c.Item(i, out d) == 0 && d.Activate(ref iid, 23, IntPtr.Zero, out o) == 0) microphones.Add(o); }
                return true;
            }
        }

        public void Set(bool on)
        {
            if (on && covered && Environment.TickCount - last < 400) return;      // the state is checked again a few times a second
            if (!on && !covered) return;
            last = Environment.TickCount;
            bool added = false, tampered = false;
            Each(delegate(string id, bool muted)
            {
                if (!on) return ours.Contains(id) ? (bool?)false : null;
                if (muted) return null;
                if (!ours.Add(id)) tampered = true; else added = true;
                return true;
            });
            covered = on;
            if (!on) { ours.Clear(); File.Delete(NoteFile); }
            else if (added) { Directory.CreateDirectory(Straznik.Store.Dir); File.WriteAllLines(NoteFile, ours.ToArray()); }
            if (tampered && Tampered != null) Tampered();
        }

        // Straznik was killed while the microphone was covered: switch it back on.
        public static void Recover()
        {
            if (!File.Exists(NoteFile)) return;
            HashSet<string> ids = new HashSet<string>(File.ReadAllLines(NoteFile), StringComparer.OrdinalIgnoreCase);
            Each(delegate(string id, bool muted) { return ids.Contains(id) ? (bool?)false : null; });
            File.Delete(NoteFile);
        }
    }

    // Keeps every microphone muted without asking anybody: those that could not be turned off and those plugged in later.
    public sealed class MicLock : IDisposable
    {
        private readonly MicCover mic = new MicCover(); private readonly ManualResetEvent stop = new ManualResetEvent(false); private readonly Thread thread;

        public MicLock(Action tampered)
        {
            mic.Tampered = tampered;
            thread = new Thread(delegate() { do { try { mic.Set(true); } catch (COMException) { } } while (!stop.WaitOne(1000)); try { mic.Set(false); } catch (COMException) { } });
            thread.IsBackground = true; thread.Start();
        }

        public void Dispose() { stop.Set(); thread.Join(3000); }
    }

    // Switches cameras off and on like Device Manager does, and microphones like the sound settings do. A restart of Windows brings a camera back,
    // but not a microphone, so what was switched off is written down.
    public static class Devices
    {
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_List_SizeW(out int len, string filter, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Get_Device_ID_ListW(string filter, char[] buf, int len, uint flags);
        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
        private static extern int CM_Locate_DevNodeW(out uint dev, string id, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Disable_DevNode(uint dev, uint flags);
        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Enable_DevNode(uint dev, uint flags);

        private const string CameraClass = "{ca3e7ab9-b4c3-4ae6-8251-579ef933890f}", AudioClass = "{c166523c-fe0c-4a94-a586-f1a80cfbbf3e}";

        private static List<string> List(string cls)
        {
            int len; const uint flags = 0x300;      // by class, only devices that are present
            if (CM_Get_Device_ID_List_SizeW(out len, cls, flags) != 0 || len < 2) return new List<string>();
            char[] b = new char[len];
            if (CM_Get_Device_ID_ListW(cls, b, len, flags) != 0) return new List<string>();
            return new string(b).Split('\0').Where(s => s.Length > 0).ToList();
        }

        public static List<string> Cameras() { return List(CameraClass); }
        public static List<string> Microphones() { return List(AudioClass).Where(s => s.IndexOf("{0.0.1.", StringComparison.Ordinal) >= 0).ToList(); }

        // SWD\MMDEVAPI\{0.0.1.00000000}.{id} -> the name the sound system uses. null: not a microphone.
        private static string Ear(string id) { int i = id.IndexOf("{0.0.1.", StringComparison.Ordinal); return i < 0 ? null : id.Substring(i).ToLowerInvariant(); }

        [DllImport("cfgmgr32.dll")]
        private static extern int CM_Get_DevNode_Status(out uint status, out uint problem, uint dev, uint flags);

        // Replaced by the tests, so that they never touch real devices.
        public static Func<string, bool> IsOff = delegate(string id) { string m = Ear(id); if (m != null) return MicCover.IsOff(m); uint d, st, pr; return CM_Locate_DevNodeW(out d, id, 0) == 0 && CM_Get_DevNode_Status(out st, out pr, d, 0) == 0 && pr == 22; };
        public static Func<string, bool> IsHere = delegate(string id) { string m = Ear(id); if (m != null) return MicCover.IsHere(m); uint d; return CM_Locate_DevNodeW(out d, id, 0) == 0; };
        public static Func<string, bool> TurnOff = delegate(string id) { string m = Ear(id); if (m != null) return MicCover.Switch(m, false); uint d; return CM_Locate_DevNodeW(out d, id, 0) == 0 && CM_Disable_DevNode(d, 5) == 0; };
        public static Func<string, bool> TurnOn = delegate(string id) { string m = Ear(id); if (m != null) return MicCover.Switch(m, true); uint d; return CM_Locate_DevNodeW(out d, id, 0) == 0 && CM_Enable_DevNode(d, 0) == 0; };

        private static string NoteFile { get { return Path.Combine(Store.Dir, "disabled-devices.txt"); } }
        private static readonly object gate = new object();

        // The devices Straznik switched off itself, also before a crash. A camera you disabled on your own is never on this list.
        private static HashSet<string> Ours() { return new HashSet<string>(File.Exists(NoteFile) ? File.ReadAllLines(NoteFile) : new string[0], StringComparer.OrdinalIgnoreCase); }

        private static void Remember(HashSet<string> ours)
        {
            if (ours.Count == 0) { File.Delete(NoteFile); return; }
            Directory.CreateDirectory(Store.Dir); File.WriteAllLines(NoteFile, ours.ToArray());
        }

        // Returns how many of the devices are off now.
        public static int Disable(IEnumerable<string> ids)
        {
            lock (gate)
            {
                HashSet<string> ours = Ours(); int off = 0;
                foreach (string id in ids)
                {
                    if (IsOff(id)) { off++; continue; }
                    bool known = !ours.Add(id);
                    Remember(ours);                  // before the change, so that a crash cannot leave a device off for good
                    if (TurnOff(id)) off++; else if (!known) { ours.Remove(id); Remember(ours); }
                }
                return off;
            }
        }

        // Switches on only what Straznik switched off. What is not connected now stays on the list, or it would be off for good: it is switched on the next time.
        public static void GiveBack(IEnumerable<string> ids)
        {
            lock (gate)
            {
                HashSet<string> ours = Ours();
                foreach (string id in ids.Where(ours.Contains).ToArray()) { bool on = TurnOn(id) || !IsOff(id); if (on && IsHere(id)) ours.Remove(id); }
                Remember(ours);
            }
        }

        public static void Recover() { lock (gate) if (File.Exists(NoteFile)) GiveBack(Ours()); }
    }

    public sealed class RealHands : ISensorHands
    {
        private readonly MicCover mic = new MicCover();
        private readonly List<string> cut = new List<string>();
        private readonly List<RegistryKey> hives; private readonly string store; private readonly LiveUses live;
        public RealHands(List<RegistryKey> hives, string store, LiveUses live, Action tampered) { this.hives = hives; this.store = store; this.live = live; mic.Tampered = tampered; }

        private List<SensorUse> record; private int read;
        public List<SensorUse> Active()
        {
            // Reading the record takes time, and next to the live list it is only a second opinion.
            if (record == null || live == null || !live.Camera || !live.Microphone || Environment.TickCount - read > 700 || Environment.TickCount < read) { record = Consent.Active(hives, store); read = Environment.TickCount; }
            return live == null ? record : live.Now(record);
        }
        public List<int> Pids(string app) { return Consent.Pids(app); }

        public bool Freeze(int pid)
        {
            string path = Sys.PathOf(pid);
            if (path == null) return false;
            ProgramFacts p = Facts.OfFile(path, 1000);
            // Freezing parts of Windows could hang the computer. Services are left alone too: any program can write a false record
            // of use, and it must not be able to make Straznik freeze, for example, an antivirus.
            return !p.Windows && !Sys.IsService(pid) && Blocker.Freeze(pid, path);
        }

        public void Resume(int pid) { string path = Sys.PathOf(pid); if (path != null) Blocker.Resume(pid, path); }
        public void CoverMicrophone(bool on) { if (live != null) live.MicrophoneOpen = !on; mic.Set(on); }

        public bool CutCamera()
        {
            foreach (string id in Devices.Cameras()) if (!cut.Contains(id)) cut.Add(id);
            return cut.Count > 0 && Devices.Disable(cut) == cut.Count;
        }

        public void ReleaseCamera() { if (cut.Count > 0) { Devices.GiveBack(cut); cut.Clear(); } }
    }

    // Wakes the gate as soon as Windows reports a new use.
    public sealed class SensorWatch : IDisposable
    {
        [DllImport("advapi32.dll")]
        private static extern int RegNotifyChangeKeyValue(Microsoft.Win32.SafeHandles.SafeRegistryHandle key, bool subtree, uint filter, Microsoft.Win32.SafeHandles.SafeWaitHandle ev, bool async);

        private readonly List<RegistryKey> hives; private readonly string store;
        private readonly SensorGate gate; private readonly LiveUses live;
        public Action<LiveUses> Ready;            // Windows was asked whether it reports the use of devices
        private readonly ManualResetEvent stop = new ManualResetEvent(false);
        private Thread thread;

        public SensorWatch(List<RegistryKey> hives, string store, LiveUses live, ISensorHands hands, Action<SensorAsk> changed) { this.hives = hives; this.store = store; this.live = live; gate = new SensorGate(hands, changed); }

        public void Answer(SensorAsk a, bool allow) { gate.Answer(a, allow); }
        public void Start() { thread = new Thread(Work); thread.IsBackground = true; thread.Priority = ThreadPriority.Highest; thread.Start(); }
        public void Dispose() { stop.Set(); if (thread != null) thread.Join(5000); }

        private void Work()
        {
            List<RegistryKey> keys = new List<RegistryKey>();
            foreach (RegistryKey h in hives) foreach (string s in new string[] { "webcam", "microphone" }) { RegistryKey k = h.OpenSubKey(store + "\\" + s); if (k != null && keys.Count < 60) keys.Add(k); }
            AutoResetEvent[] ev = keys.Select(k => new AutoResetEvent(false)).ToArray();
            for (int i = 0; i < keys.Count; i++) RegNotifyChangeKeyValue(keys[i].Handle, true, 5, ev[i].SafeWaitHandle, true);
            if (live != null) { live.Open(); if (Ready != null) Ready(live); }
            WaitHandle[] wait = new WaitHandle[] { stop }.Concat(ev).Concat(live == null ? new WaitHandle[0] : new WaitHandle[] { live.Changed }).ToArray();
            while (true)
            {
                int i = WaitHandle.WaitAny(wait, 100);
                if (i == 0) break;
                if (i != WaitHandle.WaitTimeout && i <= keys.Count) RegNotifyChangeKeyValue(keys[i - 1].Handle, true, 5, ev[i - 1].SafeWaitHandle, true);
                try { gate.Poll(DateTime.Now); } catch (Exception) { }          // an app may be removed while it is being read
            }
            gate.Stop();
            if (live != null) live.Dispose();
            foreach (RegistryKey k in keys) k.Dispose();
        }
    }
}
