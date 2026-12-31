using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32;

namespace Straznik
{
    // What is known about a program: signature, location on disk, whether it is a script interpreter.
    public static class Facts
    {
        // Fine in themselves, but they run other people's code.
        private static readonly HashSet<string> Scripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "powershell.exe", "pwsh.exe", "cmd.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe", "python.exe", "pythonw.exe", "node.exe", "java.exe", "javaw.exe",
              "curl.exe", "ftp.exe", "bitsadmin.exe", "certutil.exe", "msbuild.exe", "installutil.exe" };
        // Windows tools that copy or read files on behalf of the program that started them.
        private static readonly HashSet<string> Tools = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "esentutl.exe", "robocopy.exe", "xcopy.exe", "replace.exe", "makecab.exe", "expand.exe", "extrac32.exe", "tar.exe", "findstr.exe", "find.exe", "sort.exe", "more.com", "print.exe",
              "forfiles.exe", "diskshadow.exe", "wbadmin.exe" };

        private static readonly Dictionary<string, ProgramFacts> cache = new Dictionary<string, ProgramFacts>(StringComparer.OrdinalIgnoreCase);

        // Programs that do what a script or another program tells them.
        public static bool Runs(string file) { return Scripts.Contains(file) || Tools.Contains(file); }

        public static ProgramFacts Of(int pid)
        {
            string path = Sys.PathOf(pid);
            return path == null ? null : OfFile(path);
        }

        private static string KeyOf(string path)
        {
            try { FileInfo fi = new FileInfo(Sys.Far(path)); return path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch (IOException) { return path; }
        }

        // The size and the date can be forged, so what is known about a file that ordinary programs can replace is checked again.
        private static ProgramFacts Known(string key, bool old)
        {
            ProgramFacts f;
            lock (cache) return cache.TryGetValue(key, out f) && (old || f.SafePlace || (DateTime.UtcNow - f.CheckedAt).TotalMinutes < 5) ? f : null;
        }

        public static ProgramFacts OfFile(string path)
        {
            string key = KeyOf(path);
            ProgramFacts f = Known(key, false);
            if (f != null) return f;
            f = Describe(path, Sys.Signature(path));
            lock (cache) { if (cache.Count > 5000) cache.Clear(); cache[key] = f; }
            return f;
        }

        // The same, but never waits long: a program can hold its own file so that checking it takes forever. Then it counts as unsigned.
        public static ProgramFacts OfFile(string path, int maxMs) { return Patience.Try(delegate { return OfFile(path); }, null, maxMs) ?? Describe(path, "unknown"); }

        // A check that has begun. Claims: 0 the file has not been opened yet, 1 it carries a signature, -1 it does not.
        private sealed class Check { public readonly System.Diagnostics.Stopwatch Age = System.Diagnostics.Stopwatch.StartNew(); public readonly System.Threading.ManualResetEvent Done = new System.Threading.ManualResetEvent(false), Opened = new System.Threading.ManualResetEvent(false); public volatile int Claims; }
        private static readonly Dictionary<string, Check> running = new Dictionary<string, Check>(StringComparer.OrdinalIgnoreCase);

        // For protection, which cannot wait. Checking the signature of a big program takes seconds on a busy computer. Until it is known, the program is
        // "pending", but only for a while: otherwise a huge file or one that is held open would never be rated.
        public static ProgramFacts Soon(string path)
        {
            string key = KeyOf(path);
            ProgramFacts f = Known(key, false);
            if (f != null) return f;
            Check c; bool mine = false;
            lock (running) if (!running.TryGetValue(path, out c)) { if (running.Count >= 30) return Describe(path, "unknown"); running[path] = c = new Check(); mine = true; }
            if (mine)
            {
                Check now = c;
                System.Threading.Tasks.Task.Factory.StartNew(delegate
                {
                    try { now.Claims = Sys.CarriesSignature(path) ? 1 : -1; now.Opened.Set(); OfFile(path); }
                    catch (IOException) { now.Claims = -1; } catch (UnauthorizedAccessException) { now.Claims = -1; }       // it does not let itself be read: no time for that
                    finally { lock (running) running.Remove(path); now.Opened.Set(); now.Done.Set(); }
                }, System.Threading.Tasks.TaskCreationOptions.LongRunning);
            }
            // Only an administrator can write there, and files that belong to Windows carry no signature themselves: theirs is in a catalog, so they get time.
            bool system = Under(path, Sys.WindowsDir) || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            c.Opened.WaitOne(Left(c, 300));
            if (c.Claims == -1 && !system) return Known(key, false) ?? Describe(path, "no signature");
            c.Done.WaitOne(Left(c, c.Claims == -1 ? 3000 : 300));
            f = Known(key, false);
            if (f != null) return f;
            if (c.Age.ElapsedMilliseconds < 60000 && (f = Known(key, true)) != null) return f;           // known, only due for another check
            f = Describe(path, "unknown"); f.Pending = Waiting(c.Claims, c.Age.ElapsedMilliseconds);
            return f;
        }

        private static int Left(Check c, int ms) { return (int)Math.Max(0, ms - c.Age.ElapsedMilliseconds); }

        public static bool Waiting(int claims, long ms) { return claims == 1 ? ms < 15000 : claims == 0 && ms < 3000; }

        // A helper that came with a browser, such as its updater, may read what the browser reads. Being in the same folder is not enough: both must be signed by the same company.
        // Not for Microsoft: PowerShell has the same signature as Edge.
        public static bool Family(ProgramFacts p, IEnumerable<string> owners, Func<string, ProgramFacts> known)
        {
            if (!p.Signed || p.Microsoft || p.Script || p.Tool || p.Signature == "valid: app package") return false;
            string dir = Path.GetDirectoryName(p.Path);
            for (int i = 0; i < 3 && !string.IsNullOrEmpty(dir); i++, dir = Path.GetDirectoryName(dir))
                foreach (string o in owners) { ProgramFacts f = known(Path.Combine(dir, o)); if (f != null && f.Signed && f.Signature == p.Signature) return true; }
            return false;
        }

        private static ProgramFacts Describe(string path, string signature)
        {
            ProgramFacts f = new ProgramFacts();
            f.CheckedAt = DateTime.UtcNow;
            f.Path = path; f.File = Path.GetFileName(path);
            f.Script = Scripts.Contains(f.File);
            // Files of a Store app carry no signature of their own: Windows checked the whole package, and only Windows can write to that folder.
            f.Signature = !signature.StartsWith("valid", StringComparison.Ordinal) && Under(path, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WindowsApps")) ? "valid: app package" : signature;
            f.Signed = f.Signature.StartsWith("valid", StringComparison.Ordinal);
            f.Microsoft = f.Signature.StartsWith("valid: Microsoft ", StringComparison.Ordinal);
            bool inWindows = Under(path, Sys.WindowsDir);
            // The folder alone proves nothing: ordinary programs can write to some folders inside Windows.
            f.Windows = inWindows && f.Microsoft;
            f.Tool = f.Windows && Tools.Contains(f.File);
            f.SafePlace = f.Windows || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            f.RiskyPlace = Under(path, Path.GetTempPath()) || path.IndexOf("\\AppData\\Local\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0 || (inWindows && !f.Signed)
                || path.IndexOf("\\Downloads\\", StringComparison.OrdinalIgnoreCase) >= 0 || Under(path, Path.Combine(home, "Downloads")) || path.IndexOf("\\Users\\Public\\", StringComparison.OrdinalIgnoreCase) >= 0;
            return f;
        }

        private static bool Under(string path, string dir)
        {
            return !string.IsNullOrEmpty(dir) && path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }

    // Runs a check that a hostile program could make last forever. Gives up after a while, so that protection keeps working.
    public static class Patience
    {
        private static int stuck;
        public static int Stuck { get { return stuck; } }

        public static T Try<T>(Func<T> f, T otherwise, int ms)
        {
            if (stuck >= 30) return otherwise;
            System.Threading.Tasks.Task<T> t = System.Threading.Tasks.Task.Factory.StartNew(f);
            try { if (t.Wait(ms)) return t.Result; } catch (AggregateException) { return otherwise; }
            System.Threading.Interlocked.Increment(ref stuck);
            t.ContinueWith(delegate(System.Threading.Tasks.Task<T> x) { Exception ignored = x.Exception; System.Threading.Interlocked.Decrement(ref stuck); });
            return otherwise;
        }
    }

    // Protection settings live in HKLM: only an administrator can change them, so ordinary malware cannot add itself to the trusted list.
    public static class Trust
    {
        private const string Key = @"SOFTWARE\Straznik";

        private static string Id(ProgramFacts p)
        {
            // A signed program is recognised by publisher and name (survives updates), an unsigned one by its contents.
            if (p.Signed) return "signed|" + p.Signature + "|" + p.File.ToLowerInvariant();
            using (SHA256 sha = new SHA256Cng())
            using (FileStream fs = new FileStream(Sys.Far(p.Path), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return "sha256|" + BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }

        // Trusting an interpreter or a copying tool would trust every script and every program that uses it.
        public static bool CanTrust(ProgramFacts p) { return !p.Script && !p.Tool; }

        public static bool IsTrusted(ProgramFacts p)
        {
            if (!CanTrust(p)) return false;
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key + @"\Trusted"))
            {
                if (k == null || k.ValueCount == 0) return false;
                try { return k.GetValue(Id(p)) != null; } catch (IOException) { return false; }
            }
        }

        public static void Add(ProgramFacts p)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Key + @"\Trusted")) k.SetValue(Id(p), p.Path);
        }

        // Identifier -> path of the program at the time it was trusted.
        public static Dictionary<string, string> All()
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key + @"\Trusted"))
                if (k != null) foreach (string n in k.GetValueNames()) d[n] = k.GetValue(n) as string ?? n;
            return d;
        }

        public static void Remove(string id)
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key + @"\Trusted", true)) if (k != null) k.DeleteValue(id, false);
        }

        public static int Get(string name, int standard)
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key)) { object v = k == null ? null : k.GetValue(name); return v is int ? (int)v : standard; }
        }

        public static void Set(string name, int value)
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Key)) k.SetValue(name, value, RegistryValueKind.DWord);
        }

        // Reaction.WarnOnly, Freeze or Observe. The name is from version 0.2, where it was yes or no.
        public static int Mode { get { return Get("AutoBlock", Reaction.Observe); } set { Set("AutoBlock", value); if (value == Reaction.Observe) Set("ObserveSince", Reaction.Today); } }
        public static int ObserveSince { get { return Get("ObserveSince", 0); } }
    }

    // What to do about a high-risk program. A new user starts with a week of observation: Straznik freezes only what can hardly be
    // a mistake, notes what else it would have frozen, and then asks.
    public static class Reaction
    {
        public const int WarnOnly = 0, Freeze = 1, Observe = 2, Days = 7;
        public static int Today { get { return (int)(DateTime.Now.Date - new DateTime(2020, 1, 1)).TotalDays; } }
        public static bool Over(int since, int today) { return since > 0 && (today - since >= Days || since > today); }        // the second part: the clock was moved back

        public static bool Freezes(Incident i, int mode)
        {
            if (i.Risk != Risk.Block || mode == WarnOnly) return false;
            return mode == Freeze || Certain(i);
        }

        // Encrypting documents, opening a decoy, an unknown program from Temp or Downloads that takes secrets,
        // or a Windows script that takes browser passwords or a wallet.
        public static bool Certain(Incident i)
        {
            bool secrets = i.Kinds.Any(k => k != Kind.Document), money = i.Kinds.Contains(Kind.Browser) || i.Kinds.Contains(Kind.Wallet);
            return i.Broken > 0 || i.Kinds.Contains(Kind.Decoy) || secrets && !i.Program.Signed && i.Program.RiskyPlace || money && i.Program.Script && i.Program.Windows;
        }
    }

    // Freezing is reversible: the program stops where it is and can continue without losing data.
    public static class Blocker
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool TerminateProcess(IntPtr h, uint code);
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool IsProcessCritical(IntPtr h, out bool critical);
        [DllImport("ntdll.dll")]
        private static extern int NtSuspendProcess(IntPtr h);
        [DllImport("ntdll.dll")]
        private static extern int NtResumeProcess(IntPtr h);

        private static bool With(int pid, string path, uint access, Func<IntPtr, bool> f)
        {
            // The process ID may have been reused by another program, so check the path.
            string now = Sys.PathOf(pid);
            if (now == null || !now.Equals(Sys.LongPath(path), StringComparison.OrdinalIgnoreCase)) return false;
            IntPtr h = OpenProcess(access | 0x1000, false, pid);
            if (h == IntPtr.Zero) return false;
            try { return f(h); } finally { CloseHandle(h); }
        }

        // Translates everything a freeze needs, without freezing anything.
        public static void Rehearse()
        {
            foreach (System.Reflection.MethodInfo m in typeof(Blocker).GetMethods(System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.DeclaredOnly))
                if ((m.Attributes & System.Reflection.MethodAttributes.PinvokeImpl) != 0) Marshal.Prelink(m); else System.Runtime.CompilerServices.RuntimeHelpers.PrepareMethod(m.MethodHandle);
            With(0, "", 0x1000, delegate { return false; });
        }

        public static bool Freeze(int pid, string path)
        {
            if (pid == Process.GetCurrentProcess().Id) return false;
            return With(pid, path, 0x0800, delegate(IntPtr h)
            {
                bool critical;
                if (!IsProcessCritical(h, out critical) || critical) return false;    // freezing such a process would hang Windows
                return NtSuspendProcess(h) == 0;
            });
        }

        public static bool Resume(int pid, string path) { return With(pid, path, 0x0800, delegate(IntPtr h) { return NtResumeProcess(h) == 0; }); }
        public static bool Kill(int pid, string path) { return With(pid, path, 0x0001, delegate(IntPtr h) { return TerminateProcess(h, 1); }); }

        // Freezing a program does not stop the processes that send data for it, for example a browser without a window.
        public static void FreezeHelper(Incident i, int pid)
        {
            string path = Sys.PathOf(pid);
            if (path == null || pid == i.Pid) return;
            if (path.StartsWith(Sys.WindowsDir + "\\", StringComparison.OrdinalIgnoreCase)) { ProgramFacts p = Facts.OfFile(path, 1000); if (p.Windows && !p.Script && !p.Tool) return; }
            lock (i.AlsoFrozen)
            {
                if (i.AlsoFrozen.ContainsKey(pid) || !Freeze(pid, path)) return;
                i.AlsoFrozen[pid] = path; i.Frozen = true;
            }
            string s = L.F("Also froze {0}, which was sending data for it.", Path.GetFileName(path));
            if (!i.Actions.Contains(s)) i.Actions.Add(s);
        }

        public static bool ResumeAll(Incident i) { return All(i, Resume); }
        public static bool KillAll(Incident i) { return All(i, Kill); }

        private static bool All(Incident i, Func<int, string, bool> f)
        {
            bool ok = f(i.Pid, i.Program.Path);
            lock (i.AlsoFrozen) { foreach (KeyValuePair<int, string> h in i.AlsoFrozen) ok |= f(h.Key, h.Value); i.AlsoFrozen.Clear(); }
            return ok;
        }

        public static void Block(Incident i)
        {
            bool main = i.Frozen = Freeze(i.Pid, i.Program.Path);
            foreach (int pid in i.Helpers.Distinct().ToArray()) FreezeHelper(i, pid);
            i.Actions.Add(main ? L.T("The program was frozen. It does nothing until you decide what happens next.")
                                   : L.T("The program could not be frozen (it has already exited or Windows protects it)."));
            if (i.Program.Windows || i.Program.Script || i.Program.Tool)
                i.Actions.Add(L.F("The network was not cut off, because other programs also use {0}.", i.Program.File));
            else
                try { Firewall.BlockExe(i.Program.Path); i.Actions.Add(L.T("Windows Firewall now blocks it from sending data.")); }
                catch (Exception ex) { i.Actions.Add(L.F("The firewall rule could not be added: {0}", ex.Message)); }
        }
    }
}
