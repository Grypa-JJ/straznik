using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Straznik
{
    public sealed class AppEntry
    {
        public string Key, Name, Root, MainExe;
        public string Host;                     // the interpreter an AI agent runs in
        public List<int> Pids = new List<int>();
        public int Conns;
    }

    public static class Sys
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool QueryFullProcessImageNameW(IntPtr h, int flags, StringBuilder name, ref int size);
        [DllImport("ntdll.dll")]
        private static extern int NtQueryInformationProcess(IntPtr h, int cls, IntPtr[] info, int len, out int ret);
        [DllImport("iphlpapi.dll")]
        private static extern int GetExtendedTcpTable(IntPtr table, ref int size, bool order, int family, int cls, int reserved);

        public static readonly string WindowsDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        public static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int QueryDosDeviceW(string name, StringBuilder target, int max);
        private static Dictionary<string, string> drives;
        private static DateTime drivesAt;

        // Device name (\Device\HarddiskVolume3) -> drive letter (C:).
        public static Dictionary<string, string> Drives()
        {
            Dictionary<string, string> d = drives;
            if (d != null && DateTime.Now - drivesAt < TimeSpan.FromMinutes(1)) return d;
            d = new Dictionary<string, string>();
            for (char c = 'A'; c <= 'Z'; c++)
            {
                StringBuilder b = new StringBuilder(1024);
                if (QueryDosDeviceW(c + ":", b, b.Capacity) != 0) d[b.ToString()] = c + ":";
            }
            drivesAt = DateTime.Now; drives = d;
            return d;
        }

        [DllImport("advapi32.dll")]
        private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
        [DllImport("advapi32.dll")]
        private static extern bool GetTokenInformation(IntPtr token, int cls, out int value, int len, out int ret);

        [DllImport("advapi32.dll", EntryPoint = "GetTokenInformation")]
        private static extern bool GetTokenData(IntPtr token, int cls, IntPtr data, int len, out int ret);

        // Runs on one of the accounts Windows uses for services. A process that cannot even be asked is treated the same way.
        public static bool IsService(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid), t;
            if (h == IntPtr.Zero) return true;
            try
            {
                if (!OpenProcessToken(h, 8, out t)) return true;
                IntPtr b = Marshal.AllocHGlobal(256);
                try
                {
                    int n;
                    if (!GetTokenData(t, 1, b, 256, out n)) return true;
                    SecurityIdentifier who = new SecurityIdentifier(Marshal.ReadIntPtr(b));
                    return who.IsWellKnown(WellKnownSidType.LocalSystemSid) || who.IsWellKnown(WellKnownSidType.LocalServiceSid) || who.IsWellKnown(WellKnownSidType.NetworkServiceSid);
                }
                finally { Marshal.FreeHGlobal(b); CloseHandle(t); }
            }
            finally { CloseHandle(h); }
        }

        // C:\folder\file, nothing relative and nothing on the network.
        public static bool IsFullPath(string p) { return p != null && p.Length > 3 && p[1] == ':' && p[2] == '\\' && char.IsLetter(p[0]) && p.IndexOfAny(Path.GetInvalidPathChars()) < 0; }

        public static bool IsElevated(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid), t;
            if (h == IntPtr.Zero) return false;
            try
            {
                int v, n;
                if (!OpenProcessToken(h, 8, out t)) return false;
                try { return GetTokenInformation(t, 20, out v, 4, out n) && v != 0; } finally { CloseHandle(t); }
            }
            finally { CloseHandle(h); }
        }

        // Opens a file or an address with the user's normal rights. The full path matters: a program started by the bare name
        // could be replaced by a file planted in the current folder.
        public static void OpenAsUser(string what) { Process.Start(Path.Combine(WindowsDir, "explorer.exe"), "\"" + what + "\"").Dispose(); }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int GetLongPathNameW(string shortPath, StringBuilder longPath, int max);

        // Most programs, and Windows itself without a special setting, stop at 260 characters. With this prefix a file further down can be opened too.
        public static string Far(string p) { return p != null && p.Length >= 240 && p[1] == ':' ? @"\\?\" + p : p; }

        public static string LongPath(string p)
        {
            if (p.IndexOf('~') < 0) return p;
            StringBuilder b = new StringBuilder(2048);
            int n = GetLongPathNameW(p, b, b.Capacity);
            return n > 0 && n < b.Capacity ? b.ToString() : p;
        }

        public static string PathOf(int pid)
        {
            if (pid <= 4) return null;
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                StringBuilder b = new StringBuilder(1024); int n = b.Capacity;
                return QueryFullProcessImageNameW(h, 0, b, ref n) && b.Length > 0 ? LongPath(b.ToString()) : null;
            }
            finally { CloseHandle(h); }
        }

        public static int ParentOf(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return 0;
            try
            {
                IntPtr[] info = new IntPtr[6]; int ret;     // PROCESS_BASIC_INFORMATION
                if (NtQueryInformationProcess(h, 0, info, IntPtr.Size * 6, out ret) != 0) return 0;
                int parent = (int)info[5].ToInt64();
                // Windows reuses process IDs: a "parent" younger than its child is a different program.
                return StartTime(parent) > StartTime(pid) ? 0 : parent;
            }
            finally { CloseHandle(h); }
        }

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);

        public static long StartTime(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return 0;
            try { long c, e, k, u; return GetProcessTimes(h, out c, out e, out k, out u) ? c : 0; } finally { CloseHandle(h); }
        }

        [DllImport("ntdll.dll", EntryPoint = "NtQueryInformationProcess")]
        private static extern int QueryProcessBuffer(IntPtr h, int cls, IntPtr buf, int len, out int ret);

        public static string CommandLine(int pid)
        {
            IntPtr h = OpenProcess(0x1000, false, pid);
            if (h == IntPtr.Zero) return null;
            IntPtr b = Marshal.AllocHGlobal(70000);
            try
            {
                int ret;                                    // ProcessCommandLineInformation: UNICODE_STRING followed by the text
                if (QueryProcessBuffer(h, 60, b, 70000, out ret) != 0) return null;
                return Marshal.PtrToStringUni(Marshal.ReadIntPtr(b, 8), (ushort)Marshal.ReadInt16(b, 0) / 2);
            }
            finally { Marshal.FreeHGlobal(b); CloseHandle(h); }
        }

        // Active internet connections per process (without connections inside the computer).
        public static Dictionary<int, int> Connections()
        {
            Dictionary<int, int> res = new Dictionary<int, int>();
            foreach (int family in new int[] { 2, 23 })
            {
                int size = 0;
                GetExtendedTcpTable(IntPtr.Zero, ref size, false, family, 5, 0);
                IntPtr p = Marshal.AllocHGlobal(size + 4096); size += 4096;
                try
                {
                    if (GetExtendedTcpTable(p, ref size, false, family, 5, 0) != 0) continue;
                    int n = Marshal.ReadInt32(p), row = family == 2 ? 24 : 56;
                    for (int i = 0; i < n; i++)
                    {
                        int o = 4 + i * row;
                        int state = Marshal.ReadInt32(p, o + (family == 2 ? 0 : 48));
                        int pid = Marshal.ReadInt32(p, o + (family == 2 ? 20 : 52));
                        if (state != 5) continue;
                        byte[] a = new byte[family == 2 ? 4 : 16];
                        Marshal.Copy(new IntPtr(p.ToInt64() + o + (family == 2 ? 12 : 24)), a, 0, a.Length);
                        IPAddress ip = new IPAddress(a);
                        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
                        if (IPAddress.IsLoopback(ip)) continue;
                        int c; res.TryGetValue(pid, out c); res[pid] = c + 1;
                    }
                }
                finally { Marshal.FreeHGlobal(p); }
            }
            return res;
        }

        private static readonly Regex VersionPart = new Regex(@"^(app-)?v?\d+(\.\d+)+.*$|^[0-9a-f]{8,}$", RegexOptions.IgnoreCase);

        // A key without the version number, so the same app can be compared after an update.
        // Many apps put every version in a folder of its own: ...\app-1.2.3 -> ...\_, so that the same app is recognised after an update.
        public static string WithoutVersions(string path)
        {
            string[] parts = path.Split('\\');
            for (int i = 0; i < parts.Length; i++)
                if (VersionPart.IsMatch(parts[i]) && (i < parts.Length - 1 || !parts[i].EndsWith(".exe", StringComparison.OrdinalIgnoreCase))) parts[i] = "_";
                else if (i > 0 && parts[i - 1].Equals("WindowsApps", StringComparison.OrdinalIgnoreCase) && parts[i].IndexOf('_') > 0) parts[i] = parts[i].Substring(0, parts[i].IndexOf('_'));
            return string.Join("\\", parts);
        }

        public static string KeyFor(string root, string exe)
        {
            string pkg = PackageName(root);
            if (pkg != null) return "package:" + pkg.ToLowerInvariant();
            return (WithoutVersions(root.TrimEnd('\\')) + "\\" + (exe == null ? "" : Path.GetFileName(exe))).ToLowerInvariant();
        }

        private static string PackageName(string root)
        {
            int i = root.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            string s = root.Substring(i + 13);
            int u = s.IndexOf('_');
            return u > 0 ? s.Substring(0, u) : null;
        }

        private static string RootOf(string exe)
        {
            int i = exe.IndexOf("\\WindowsApps\\", StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                int j = exe.IndexOf('\\', i + 13);
                if (j > 0 && exe.Substring(i + 13, j - i - 13).IndexOf('_') > 0) return exe.Substring(0, j);
            }
            return Path.GetDirectoryName(exe);
        }

        // Folders such as Desktop or Downloads are not scanned as "apps".
        private static bool Unsuitable(string root)
        {
            if (string.IsNullOrEmpty(root) || root.Length <= 3) return true;
            string r = root.TrimEnd('\\');
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] bad = { home, Path.Combine(home, "Desktop"), Path.Combine(home, "Downloads"), Path.Combine(home, "Documents"),
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) };
            foreach (string b in bad) if (r.Equals(b, StringComparison.OrdinalIgnoreCase)) return true;
            if ((r + "\\").StartsWith(WindowsDir + "\\", StringComparison.OrdinalIgnoreCase)) return true;
            return r.Equals(AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        public static List<AppEntry> Apps()
        {
            Dictionary<string, AppEntry> d = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);
            Dictionary<int, int> conns = Connections();
            foreach (Process p in Process.GetProcesses())
            {
                int pid = p.Id; p.Dispose();
                string exe = PathOf(pid);
                if (exe == null) continue;
                Ai.Agent agent = Ai.Hosts(exe) ? Ai.In(exe, CommandLine(pid), Directory.Exists) : null;
                string root = agent != null ? agent.Root : RootOf(exe);
                if (Unsuitable(root)) continue;
                AppEntry a = agent != null ? Get(d, root, null, agent.Name) : Get(d, root, exe, null);
                if (agent != null) a.Host = exe;
                a.Pids.Add(pid);
                int c; if (conns.TryGetValue(pid, out c)) a.Conns += c;
            }
            foreach (RegistryKey hive in new RegistryKey[] { Registry.LocalMachine, Registry.CurrentUser })
                foreach (string sub in new string[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
                    using (RegistryKey k = hive.OpenSubKey(sub))
                    {
                        if (k == null) continue;
                        foreach (string n in k.GetSubKeyNames())
                            using (RegistryKey e = k.OpenSubKey(n))
                            {
                                string loc = e == null ? null : e.GetValue("InstallLocation") as string;
                                string name = e == null ? null : e.GetValue("DisplayName") as string;
                                if (string.IsNullOrEmpty(loc) || string.IsNullOrEmpty(name)) continue;
                                loc = loc.Trim('"', ' ').TrimEnd('\\');
                                if (loc.Length < 4 || !Path.IsPathRooted(loc) || !Directory.Exists(loc) || Unsuitable(loc)) continue;
                                if (d.Values.Any(x => (x.Root + "\\").StartsWith(loc + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                                Get(d, loc, null, name);
                            }
                    }
            // Agents installed with npm stay on the list when they are not running, so that you can see what they did.
            string npm = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"npm\node_modules");
            for (int i = 0; i < Ai.Packages.GetLength(0); i++)
            {
                string loc = Path.Combine(npm, Ai.Packages[i, 0]);
                if (!Directory.Exists(loc) || d.Values.Any(x => (x.Root + "\\").StartsWith(loc + "\\", StringComparison.OrdinalIgnoreCase))) continue;
                AppEntry a = Get(d, loc, null, Ai.Packages[i, 1]); a.Host = "node.exe";
            }
            return d.Values.OrderByDescending(a => a.Pids.Count > 0).ThenBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        private static AppEntry Get(Dictionary<string, AppEntry> d, string root, string exe, string name)
        {
            AppEntry a;
            if (d.TryGetValue(root, out a)) return a;
            a = new AppEntry();
            a.Root = root; a.MainExe = exe; a.Key = KeyFor(root, exe); a.Name = name ?? NameOf(root, exe);
            d[root] = a;
            return a;
        }

        private static string NameOf(string root, string exe)
        {
            string pkg = PackageName(root), n = null;
            try { n = FileVersionInfo.GetVersionInfo(exe).ProductName; } catch (IOException) { }
            string file = Path.GetFileNameWithoutExtension(exe);
            if (string.IsNullOrEmpty(n) || n.Trim().Length == 0) n = pkg ?? file;
            n = n.Trim();
            return n.IndexOf(file, StringComparison.OrdinalIgnoreCase) >= 0 ? n : n + " (" + file + ")";
        }

        // ---- digital signature ----
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct FileInfoW { public uint cb; public string path; public IntPtr h; public IntPtr subject; }
        [StructLayout(LayoutKind.Sequential)]
        private struct TrustData
        {
            public uint cb; public IntPtr policy, sip; public uint ui, revocation, choice; public IntPtr file;
            public uint state; public IntPtr stateData, url; public uint flags, context; public IntPtr sig;
        }
        [DllImport("wintrust.dll")]
        private static extern int WinVerifyTrust(IntPtr hwnd, ref Guid action, ref TrustData data);

        // Whether the file has a place for a signature at all. Reads only the beginning, so it is quick for a file of any size. Says nothing about whether the signature is good.
        public static bool CarriesSignature(string exe)
        {
            exe = Far(exe);
            byte[] b = new byte[4096]; int n = 0, r;
            using (FileStream fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) while (n < b.Length && (r = fs.Read(b, n, b.Length - n)) > 0) n += r;
            return CarriesSignature(b, n);
        }

        public static bool CarriesSignature(byte[] b, int n)
        {
            if (n < 0x40 || b[0] != 'M' || b[1] != 'Z') return false;
            int pe = BitConverter.ToInt32(b, 0x3C);
            if (pe < 0 || pe > n - 200) return false;
            int entry = pe + 24 + (BitConverter.ToUInt16(b, pe + 24) == 0x20B ? 112 : 96) + 4 * 8;      // the fifth entry of the data directory: certificates
            return BitConverter.ToInt32(b, pe) == 0x4550 && BitConverter.ToInt32(b, entry) != 0 && BitConverter.ToInt32(b, entry + 4) > 0;
        }

        public static string Signature(string exe)
        {
            exe = Far(exe);
            if (exe == null || !File.Exists(exe)) return "unknown";
            FileInfoW f = new FileInfoW();
            f.cb = (uint)Marshal.SizeOf(typeof(FileInfoW)); f.path = exe;
            IntPtr pf = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(FileInfoW)));
            try
            {
                Marshal.StructureToPtr(f, pf, false);
                TrustData t = new TrustData();
                t.cb = (uint)Marshal.SizeOf(typeof(TrustData)); t.ui = 2; t.choice = 1; t.file = pf; t.flags = 0x1000;
                Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                int rc = WinVerifyTrust(new IntPtr(-1), ref action, ref t);
                if (rc == unchecked((int)0x800B0100)) return CatalogSignature(exe);
                if (rc != 0) return "INVALID (0x" + rc.ToString("X8") + ")";
                using (X509Certificate2 c = new X509Certificate2(X509Certificate.CreateFromSignedFile(exe)))
                    return "valid: " + c.GetNameInfo(X509NameType.SimpleName, false);
            }
            catch (CryptographicException) { return "unknown"; }
            finally { Marshal.DestroyStructure(pf, typeof(FileInfoW)); Marshal.FreeHGlobal(pf); }
        }

        // Files that belong to Windows carry no signature themselves: their hashes are listed in signed catalogs.
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct CatalogInfo { public uint cb; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string file; }
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct TrustCatalog
        {
            public uint cb, version; [MarshalAs(UnmanagedType.LPWStr)] public string catalog, tag, member;
            public IntPtr file, hash; public uint hashSize; public IntPtr context, admin;
        }
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptCATAdminAcquireContext2(out IntPtr admin, IntPtr subsystem, string alg, IntPtr policy, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        private static extern bool CryptCATAdminCalcHashFromFileHandle2(IntPtr admin, IntPtr file, ref uint size, byte[] hash, uint flags);
        [DllImport("wintrust.dll", SetLastError = true)]
        private static extern IntPtr CryptCATAdminEnumCatalogFromHash(IntPtr admin, byte[] hash, uint size, uint flags, IntPtr prev);
        [DllImport("wintrust.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CryptCATCatalogInfoFromContext(IntPtr cat, ref CatalogInfo info, uint flags);
        [DllImport("wintrust.dll")]
        private static extern bool CryptCATAdminReleaseCatalogContext(IntPtr admin, IntPtr cat, uint flags);
        [DllImport("wintrust.dll")]
        private static extern bool CryptCATAdminReleaseContext(IntPtr admin, uint flags);

        private static string CatalogSignature(string exe)
        {
            foreach (string alg in new string[] { "SHA256", "SHA1" })
            {
                IntPtr admin, cat = IntPtr.Zero, pc = IntPtr.Zero;
                if (!CryptCATAdminAcquireContext2(out admin, IntPtr.Zero, alg, IntPtr.Zero, 0)) continue;
                try
                {
                    using (FileStream fs = new FileStream(exe, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                    {
                        uint n = 64; byte[] hash = new byte[64];
                        IntPtr h = fs.SafeFileHandle.DangerousGetHandle();
                        if (!CryptCATAdminCalcHashFromFileHandle2(admin, h, ref n, hash, 0)) continue;
                        cat = CryptCATAdminEnumCatalogFromHash(admin, hash, n, 0, IntPtr.Zero);
                        if (cat == IntPtr.Zero) continue;
                        CatalogInfo ci = new CatalogInfo(); ci.cb = (uint)Marshal.SizeOf(typeof(CatalogInfo));
                        if (!CryptCATCatalogInfoFromContext(cat, ref ci, 0)) continue;
                        GCHandle gh = GCHandle.Alloc(hash, GCHandleType.Pinned);
                        try
                        {
                            TrustCatalog tc = new TrustCatalog();
                            tc.cb = (uint)Marshal.SizeOf(typeof(TrustCatalog)); tc.catalog = ci.file; tc.member = exe; tc.file = h;
                            tc.tag = BitConverter.ToString(hash, 0, (int)n).Replace("-", ""); tc.hash = gh.AddrOfPinnedObject(); tc.hashSize = n; tc.admin = admin;
                            pc = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(TrustCatalog)));
                            Marshal.StructureToPtr(tc, pc, false);
                            TrustData t = new TrustData();
                            t.cb = (uint)Marshal.SizeOf(typeof(TrustData)); t.ui = 2; t.choice = 2; t.file = pc; t.flags = 0x1000;
                            Guid action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
                            if (WinVerifyTrust(new IntPtr(-1), ref action, ref t) != 0) continue;
                        }
                        finally { gh.Free(); }
                        using (X509Certificate2 c = new X509Certificate2(X509Certificate.CreateFromSignedFile(ci.file)))
                            return "valid: " + c.GetNameInfo(X509NameType.SimpleName, false);
                    }
                }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                finally
                {
                    if (pc != IntPtr.Zero) { Marshal.DestroyStructure(pc, typeof(TrustCatalog)); Marshal.FreeHGlobal(pc); }
                    if (cat != IntPtr.Zero) CryptCATAdminReleaseCatalogContext(admin, cat, 0);
                    CryptCATAdminReleaseContext(admin, 0);
                }
            }
            return "no signature";
        }
    }

    // Blocks outgoing traffic with the built-in Windows Firewall. Adding and removing rules requires administrator rights.
    public static class Firewall
    {
        public const string Prefix = "Straznik: ";
        private const int MaxExe = 60;

        private static dynamic Policy() { return Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)); }

        // Paths of the programs cut off by Straznik.
        public static List<string> Blocked()
        {
            List<string> res = new List<string>();
            foreach (dynamic r in Policy().Rules)
            {
                string n = r.Name as string;
                if (n != null && n.StartsWith(Prefix, StringComparison.Ordinal) && (bool)r.Enabled) res.Add((string)r.ApplicationName);
            }
            return res;
        }

        // Programs that Windows Firewall lets accept connections from other computers.
        public static List<string> Listening()
        {
            List<string> res = new List<string>();
            foreach (dynamic r in Policy().Rules)
                if ((bool)r.Enabled && (int)r.Direction == 1 && (int)r.Action == 1)
                {
                    string f = r.ApplicationName as string;
                    if (!string.IsNullOrEmpty(f) && !f.Equals("System", StringComparison.OrdinalIgnoreCase)) res.Add(Environment.ExpandEnvironmentVariables(f));
                }
            return res;
        }

        // Turns rules that let a program accept connections on or off. Returns the names of the rules it changed. only: just the rule with this name.
        public static List<string> Hear(string exe, bool on, string only)
        {
            List<string> res = new List<string>();
            foreach (dynamic r in Policy().Rules)
            {
                if ((int)r.Direction != 1 || (int)r.Action != 1 || (bool)r.Enabled == on) continue;
                string f = r.ApplicationName as string, n = r.Name as string;
                if (string.IsNullOrEmpty(f) || !exe.Equals(Environment.ExpandEnvironmentVariables(f), StringComparison.OrdinalIgnoreCase) || only != null && only != n) continue;
                r.Enabled = on; res.Add(n ?? "");
            }
            return res;
        }

        public static List<string> ExesIn(string root)
        {
            List<string> l = new List<string>();
            Stack<string> st = new Stack<string>(); st.Push(root);
            while (st.Count > 0)
            {
                string d = st.Pop();
                try { l.AddRange(Directory.GetFiles(d, "*.exe")); foreach (string s in Directory.GetDirectories(d)) st.Push(s); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return l;
        }

        public static int Block(string root)
        {
            List<string> exes = ExesIn(root);
            if (exes.Count == 0) throw new InvalidOperationException("There is no program in this folder.");
            if (exes.Count > MaxExe) throw new InvalidOperationException("This folder contains " + exes.Count + " programs. That is too many for one block.");
            Unblock(root);
            dynamic rules = Policy().Rules;
            foreach (string exe in exes) AddRule(rules, exe);
            return exes.Count;
        }

        public static void BlockExe(string exe)
        {
            if (!Blocked().Contains(exe, StringComparer.OrdinalIgnoreCase)) AddRule(Policy().Rules, exe);
        }

        public static void UnblockExe(string exe)
        {
            if (Blocked().Contains(exe, StringComparer.OrdinalIgnoreCase)) Policy().Rules.Remove(Prefix + exe);
        }

        private static void AddRule(dynamic rules, string exe)
        {
            dynamic r = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true));
            r.Name = Prefix + exe;
            r.Description = "Added by Straznik. Removing this rule restores network access.";
            r.ApplicationName = exe;
            r.Direction = 2; r.Action = 0; r.Profiles = 0x7FFFFFFF; r.Enabled = true;
            rules.Add(r);
        }

        public static int Unblock(string root)
        {
            string p = root.TrimEnd('\\') + "\\"; int n = 0;
            dynamic rules = Policy().Rules;
            foreach (string exe in Blocked())
                if (exe.StartsWith(p, StringComparison.OrdinalIgnoreCase)) { rules.Remove(Prefix + exe); n++; }
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(KeepKey, true))
                if (k != null)
                    foreach (string name in k.GetValueNames())
                        if (((k.GetValue(name) as string ?? "") + "\\").StartsWith(p, StringComparison.OrdinalIgnoreCase)) k.DeleteValue(name, false);
            return n;
        }

        // Rules apply to exact files. The app is remembered, so the block can be renewed after an update moves it.
        private const string KeepKey = @"SOFTWARE\Straznik\Blocked";

        public static void Keep(string appKey, string root)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(KeepKey)) k.SetValue(appKey, root.TrimEnd('\\'));
        }

        // Returns the names of the apps whose block had to be renewed.
        public static List<string> Renew(List<AppEntry> apps)
        {
            List<string> res = new List<string>();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(KeepKey))
            {
                if (k == null || k.ValueCount == 0) return res;
                List<string> now = Blocked();
                foreach (AppEntry a in apps)
                {
                    if (k.GetValue(a.Key) == null || ExesIn(a.Root).All(e => now.Contains(e, StringComparer.OrdinalIgnoreCase))) continue;
                    Block(a.Root); Keep(a.Key, a.Root);
                    res.Add(a.Name);
                }
            }
            return res;
        }
    }
}
