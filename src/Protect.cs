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

        public static ProgramFacts OfFile(string path)
        {
            string key;
            try { FileInfo fi = new FileInfo(path); key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch (IOException) { key = path; }
            ProgramFacts f;
            // The size and the date can be forged, so what is known about a file that ordinary programs can replace is checked again.
            lock (cache) if (cache.TryGetValue(key, out f) && (f.SafePlace || (DateTime.UtcNow - f.CheckedAt).TotalMinutes < 5)) return f;
            f = Describe(path, Sys.Signature(path));
            lock (cache) { if (cache.Count > 5000) cache.Clear(); cache[key] = f; }
            return f;
        }

        // The same, but never waits long: a program can hold its own file so that checking it takes forever. Then it counts as unsigned.
        public static ProgramFacts OfFile(string path, int maxMs) { return Patience.Try(delegate { return OfFile(path); }, null, maxMs) ?? Describe(path, "unknown"); }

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
            using (FileStream fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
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

    public static class Reports
    {
        public static string Dir { get { return Path.Combine(Store.Dir, "reports"); } }

        private static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static void Save(Incident i)
        {
            Directory.CreateDirectory(Dir);
            StringBuilder name = new StringBuilder();
            foreach (char c in Path.GetFileNameWithoutExtension(i.Program.File)) name.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_');
            i.ReportPath = Path.Combine(Dir, i.When.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + name + "_" + i.Pid + ".html");
            File.WriteAllText(i.ReportPath, Html(i), new UTF8Encoding(true));
        }

        public static string Html(Incident i)
        {
            bool block = i.Risk == Risk.Block;
            StringBuilder b = new StringBuilder();
            b.Append("<!DOCTYPE html><html lang=\"").Append(L.Current).Append("\"><head><meta charset=\"utf-8\"><title>").Append(E(L.F("Report: {0}", i.Program.File))).Append("</title><style>")
             .Append("body{font:16px/1.55 'Segoe UI',sans-serif;max-width:820px;margin:32px auto;padding:0 20px;color:#1c1c1c;background:#fff}")
             .Append("h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:28px 0 8px}.w{padding:12px 16px;border-radius:6px;margin:16px 0;color:#fff;background:").Append(block ? "#a32020" : "#8a6100").Append("}")
             .Append("table{border-collapse:collapse;width:100%}td{padding:7px 10px;border-bottom:1px solid #ddd;vertical-align:top;overflow-wrap:anywhere}td.p{text-align:right;white-space:nowrap;font-weight:600}li{overflow-wrap:anywhere}.g{color:#5a5a5a}</style></head><body>");
            b.Append("<h1>").Append(E(i.Program.File)).Append("</h1><div class=\"g\">").Append(i.When.ToString("yyyy-MM-dd HH:mm:ss")).Append("</div>");
            b.Append("<div class=\"w\">").Append(block ? L.T("High risk: this program behaves like a data stealer.") : L.T("Warning: this program behaves unusually.")).Append("</div>");

            b.Append("<h2>" + E(L.T("Why")) + "</h2><table>");
            foreach (Reason r in i.Reasons) b.Append("<tr><td>").Append(E(r.Text)).Append("</td><td class=\"p\">").Append(r.Points > 0 ? "+" : "").Append(r.Points).Append("</td></tr>");
            b.Append("<tr><td><b>").Append(E(L.F("Total (warning from {0}, block from {1})", GuardEngine.WarnAt, GuardEngine.BlockAt))).Append("</b></td><td class=\"p\">").Append(i.Score).Append("</td></tr></table>");

            b.Append("<h2>" + E(L.T("What Straznik did")) + "</h2><ul>");
            foreach (string a in i.Actions) b.Append("<li>").Append(E(a)).Append("</li>");
            b.Append("</ul><h2>" + E(L.T("What you can do")) + "</h2><ul>");
            foreach (string a in Advice(i)) b.Append("<li>").Append(E(a)).Append("</li>");
            b.Append("</ul>");

            b.Append("<h2>").Append(E(L.T("Program"))).Append("</h2><table>");
            Row(b, L.T("File"), i.Program.Path); Row(b, L.T("Signature"), i.Program.Signature); Row(b, L.T("Started by"), i.StartedBy ?? L.T("unknown")); Row(b, L.T("Process ID"), i.Pid.ToString());
            b.Append("</table>");

            List(b, L.T("Files it read"), i.Files.Select(f => GuardSession.DosPath(f)).ToList(), 60);
            List(b, L.T("Files it changed"), i.Changed.Select(f => GuardSession.DosPath(f)).ToList(), 60);
            List(b, L.T("What the samples contain (the data itself is not stored)"), i.Samples.Select(f => GuardSession.DosPath(f)).ToList(), 20);
            b.Append("<h2>" + E(L.T("Data sent")) + "</h2><p>").Append(i.Sent == 0 ? L.T("The program had sent nothing by the time this report was saved.") : L.F("After reading the files, the program sent {0}.", GuardEngine.Size(i.Sent))).Append("</p>");
            List(b, L.T("Addresses it sent to"), i.Addresses, 30);

            b.Append("<h2>").Append(E(L.T("What this report cannot know"))).Append("</h2><p class=\"g\">").Append(E(L.T("Network traffic is encrypted, so the exact contents cannot be seen. Straznik infers from which files the program read and how much it sent afterwards. A legitimate program, such as a backup tool, can look similar."))).Append("</p></body></html>");
            return b.ToString();
        }

        private static void Row(StringBuilder b, string name, string value) { b.Append("<tr><td>").Append(E(name)).Append("</td><td>").Append(E(value)).Append("</td></tr>"); }

        private static void List(StringBuilder b, string title, List<string> items, int max)
        {
            if (items.Count == 0) return;
            b.Append("<h2>").Append(E(title)).Append("</h2><ul>");
            foreach (string s in items.Take(max)) b.Append("<li>").Append(E(s)).Append("</li>");
            if (items.Count > max) b.Append("<li>").Append(E(L.F("and {0} more", items.Count - max))).Append("</li>");
            b.Append("</ul>");
        }

        private static List<string> Advice(Incident i)
        {
            List<string> r = new List<string>();
            r.Add(L.T("If you do not know this program, end it in Straznik and scan the computer with an antivirus."));
            r.Add(Trust.CanTrust(i.Program) ? L.T("If you know it and this is normal, choose \"Restore and trust\".") : L.T("If you started it yourself, choose \"Restore once\". Straznik does not trust interpreters permanently, because any script could then use them."));
            if (i.Broken > 0) r.Add(L.T("Unplug external drives and pause cloud sync now, so that good copies are not overwritten. Restore the damaged files from a backup or from the version history of your cloud drive."));
            if (i.Sent >= 1024)
            {
                if (i.Kinds.Contains(Kind.Browser)) r.Add(L.T("Browser passwords may have leaked. Change them on another device, starting with email and banking, and sign out of all sessions."));
                if (i.Kinds.Contains(Kind.Wallet)) r.Add(L.T("Move the funds to a new wallet with a different key."));
                if (i.Kinds.Contains(Kind.Messenger)) r.Add(L.T("Sign out all devices in the messenger settings."));
                if (i.Kinds.Contains(Kind.Keys)) r.Add(L.T("Revoke the keys and tokens from the file list and create new ones."));
                if (i.Samples.Any(s => s.Contains("PESEL"))) r.Add(L.T("The files contained a Polish national ID number. Consider blocking it (PESEL) in the mObywatel app."));
            }
            return r;
        }
    }
}
