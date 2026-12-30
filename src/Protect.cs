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
            { "powershell.exe", "pwsh.exe", "cmd.exe", "wscript.exe", "cscript.exe", "mshta.exe", "rundll32.exe", "regsvr32.exe", "python.exe", "pythonw.exe", "node.exe", "java.exe", "javaw.exe" };

        private static readonly Dictionary<string, ProgramFacts> cache = new Dictionary<string, ProgramFacts>(StringComparer.OrdinalIgnoreCase);

        public static ProgramFacts Of(int pid)
        {
            string path = Sys.PathOf(pid);
            return path == null ? null : OfFile(path);
        }

        public static ProgramFacts OfFile(string path)
        {
            string key;
            try { FileInfo fi = new FileInfo(path); key = path + "|" + fi.Length + "|" + fi.LastWriteTimeUtc.Ticks; } catch (IOException) { key = path; }
            lock (cache)
            {
                ProgramFacts f;
                if (cache.TryGetValue(key, out f)) return f;
                f = new ProgramFacts();
                f.Path = path; f.File = Path.GetFileName(path);
                f.Script = Scripts.Contains(f.File);
                f.Windows = Under(path, Sys.WindowsDir);
                f.SafePlace = f.Windows || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)) || Under(path, Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
                string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                f.RiskyPlace = Under(path, Path.GetTempPath()) || path.IndexOf("\\AppData\\Local\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0
                    || path.IndexOf("\\Downloads\\", StringComparison.OrdinalIgnoreCase) >= 0 || Under(path, Path.Combine(home, "Downloads")) || path.IndexOf("\\Users\\Public\\", StringComparison.OrdinalIgnoreCase) >= 0;
                // Windows files are signed through a separate catalog, and only an administrator can write there.
                f.Signature = f.Windows ? "Windows component" : Sys.Signature(path);
                f.Signed = f.Windows || f.Signature.StartsWith("valid", StringComparison.Ordinal);
                cache[key] = f;
                return f;
            }
        }

        private static bool Under(string path, string dir)
        {
            return !string.IsNullOrEmpty(dir) && path.StartsWith(dir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
        }
    }

    // Protection settings live in HKLM: only an administrator can change them, so ordinary malware cannot add itself to the trusted list.
    public static class Trust
    {
        private const string Key = @"SOFTWARE\Straznik";

        private static string Id(ProgramFacts p)
        {
            // A signed program is recognised by publisher and name (survives updates), an unsigned one by its contents.
            if (p.Signed) return "podpis|" + p.Signature + "|" + p.File.ToLowerInvariant();
            using (SHA256 sha = new SHA256Cng())
            using (FileStream fs = new FileStream(p.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return "sha256|" + BitConverter.ToString(sha.ComputeHash(fs)).Replace("-", "");
        }

        public static bool IsTrusted(ProgramFacts p)
        {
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

        public static void Remove(ProgramFacts p)
        {
            using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key + @"\Trusted", true)) if (k != null) k.DeleteValue(Id(p), false);
        }

        public static bool AutoBlock
        {
            get { using (RegistryKey k = Registry.LocalMachine.OpenSubKey(Key)) return k == null || !(k.GetValue("AutoBlock") is int) || (int)k.GetValue("AutoBlock") != 0; }
            set { using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Key)) k.SetValue("AutoBlock", value ? 1 : 0, RegistryValueKind.DWord); }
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
            if (now == null || !now.Equals(path, StringComparison.OrdinalIgnoreCase)) return false;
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

        public static void Block(Incident i)
        {
            i.Frozen = Freeze(i.Pid, i.Program.Path);
            i.Actions.Add(i.Frozen ? "The program was frozen. It does nothing until you decide what happens next."
                                   : "The program could not be frozen (it has already exited or Windows protects it).");
            if (i.Program.Windows || i.Program.Script)
                i.Actions.Add("The network was not cut off, because other programs also use " + i.Program.File + ".");
            else
                try { Firewall.BlockExe(i.Program.Path); i.Actions.Add("Windows Firewall now blocks it from sending data."); }
                catch (Exception ex) { i.Actions.Add("The firewall rule could not be added: " + ex.Message); }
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
            b.Append("<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\"><title>Report: ").Append(E(i.Program.File)).Append("</title><style>")
             .Append("body{font:16px/1.55 'Segoe UI',sans-serif;max-width:820px;margin:32px auto;padding:0 20px;color:#1c1c1c;background:#fff}")
             .Append("h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:28px 0 8px}.w{padding:12px 16px;border-radius:6px;margin:16px 0;color:#fff;background:").Append(block ? "#a32020" : "#8a6100").Append("}")
             .Append("table{border-collapse:collapse;width:100%}td{padding:7px 10px;border-bottom:1px solid #ddd;vertical-align:top;overflow-wrap:anywhere}td.p{text-align:right;white-space:nowrap;font-weight:600}li{overflow-wrap:anywhere}.g{color:#5a5a5a}</style></head><body>");
            b.Append("<h1>").Append(E(i.Program.File)).Append("</h1><div class=\"g\">").Append(i.When.ToString("yyyy-MM-dd HH:mm:ss")).Append("</div>");
            b.Append("<div class=\"w\">").Append(block ? "High risk: this program behaves like a data stealer." : "Warning: this program behaves unusually.").Append("</div>");

            b.Append("<h2>Why</h2><table>");
            foreach (Reason r in i.Reasons) b.Append("<tr><td>").Append(E(r.Text)).Append("</td><td class=\"p\">").Append(r.Points > 0 ? "+" : "").Append(r.Points).Append("</td></tr>");
            b.Append("<tr><td><b>Total</b> (warning from ").Append(GuardEngine.WarnAt).Append(", block from ").Append(GuardEngine.BlockAt).Append(")</td><td class=\"p\">").Append(i.Score).Append("</td></tr></table>");

            b.Append("<h2>What Straznik did</h2><ul>");
            foreach (string a in i.Actions) b.Append("<li>").Append(E(a)).Append("</li>");
            b.Append("</ul><h2>What you can do</h2><ul>");
            foreach (string a in Advice(i)) b.Append("<li>").Append(E(a)).Append("</li>");
            b.Append("</ul>");

            b.Append("<h2>Program</h2><table><tr><td>File</td><td>").Append(E(i.Program.Path)).Append("</td></tr><tr><td>Signature</td><td>").Append(E(i.Program.Signature))
             .Append("</td></tr><tr><td>Started by</td><td>").Append(E(i.StartedBy ?? "unknown")).Append("</td></tr><tr><td>Process ID</td><td>").Append(i.Pid).Append("</td></tr></table>");

            List(b, "Files it read", i.Files.Select(f => GuardSession.DosPath(f)).ToList(), 60);
            List(b, "What the samples contain (the data itself is not stored)", i.Samples.Select(f => GuardSession.DosPath(f)).ToList(), 20);
            b.Append("<h2>Data sent</h2><p>").Append(i.Sent == 0 ? "The program had sent nothing by the time this report was saved." : "After reading the files, the program sent " + GuardEngine.Size(i.Sent) + ".").Append("</p>");
            List(b, "Addresses it sent to", i.Addresses, 30);

            b.Append("<h2>What this report cannot know</h2><p class=\"g\">Network traffic is encrypted, so the exact contents cannot be seen. Straznik infers from which files the program read and how much it sent afterwards. A legitimate program, such as a backup tool, can look similar.</p></body></html>");
            return b.ToString();
        }

        private static void List(StringBuilder b, string title, List<string> items, int max)
        {
            if (items.Count == 0) return;
            b.Append("<h2>").Append(E(title)).Append("</h2><ul>");
            foreach (string s in items.Take(max)) b.Append("<li>").Append(E(s)).Append("</li>");
            if (items.Count > max) b.Append("<li>and ").Append(items.Count - max).Append(" more</li>");
            b.Append("</ul>");
        }

        private static List<string> Advice(Incident i)
        {
            List<string> r = new List<string>();
            r.Add("If you do not know this program, end it in Straznik and scan the computer with an antivirus.");
            r.Add("If you know it and this is normal, choose \"Restore and trust\".");
            if (i.Sent >= 1024)
            {
                if (i.Kinds.Contains(Kind.Browser)) r.Add("Browser passwords may have leaked. Change them on another device, starting with email and banking, and sign out of all sessions.");
                if (i.Kinds.Contains(Kind.Wallet)) r.Add("Move the funds to a new wallet with a different key.");
                if (i.Kinds.Contains(Kind.Messenger)) r.Add("Sign out all devices in the messenger settings.");
                if (i.Kinds.Contains(Kind.Keys)) r.Add("Revoke the keys and tokens from the file list and create new ones.");
                if (i.Samples.Any(s => s.Contains("PESEL"))) r.Add("The files contained a Polish national ID number. Consider blocking it (PESEL) in the mObywatel app.");
            }
            return r;
        }
    }
}
