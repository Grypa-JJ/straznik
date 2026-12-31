using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Text;
using System.Text.RegularExpressions;

namespace Straznik
{
    // Works with the antivirus that is already in Windows instead of being another one: asks it about files and shows what is turned off.
    public static class Defender
    {
        private const string Space = @"root\Microsoft\Windows\Defender";

        // One line of the list. Setting: the name Windows uses, when Straznik can turn it on.
        public sealed class Item { public string Name, State, About, Setting; public bool? Good; public bool CanTurnOn; }

        public enum Answer { Unknown, Clean, Found }
        public sealed class Verdict { public Answer Answer; public string Threat, Said; }

        // Everything Windows says about its antivirus: name -> value. Empty when it does not answer, for example because another antivirus replaced it.
        public static Dictionary<string, object> Read()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (string c in new string[] { "MSFT_MpComputerStatus", "MSFT_MpPreference" })
                try
                {
                    using (ManagementObjectSearcher s = new ManagementObjectSearcher(Space, "SELECT * FROM " + c))
                    using (ManagementObjectCollection l = s.Get())
                        foreach (ManagementObject o in l) using (o) foreach (PropertyData p in o.Properties) if (p.Value != null) d[p.Name] = p.Value;
                }
                catch (ManagementException) { } catch (System.Runtime.InteropServices.COMException) { } catch (UnauthorizedAccessException) { }
            return d;
        }

        private static bool? Yes(Dictionary<string, object> d, string name) { object v; return d.TryGetValue(name, out v) && v is bool ? (bool?)v : null; }
        // Windows writes "never" as the largest number.
        private static long Number(Dictionary<string, object> d, string name) { object v; try { return d.TryGetValue(name, out v) ? Convert.ToInt64(v) : -1; } catch (InvalidCastException) { return -1; } catch (FormatException) { return -1; } }

        public static List<Item> Items(Dictionary<string, object> d, bool home)
        {
            List<Item> r = new List<Item>();
            bool? on = Yes(d, "AntivirusEnabled");
            if (d.Count == 0 || on == null) { r.Add(New(L.N("Microsoft Defender Antivirus"), L.T("does not answer"), null, L.N("Another antivirus may be in charge of this computer. Then the rest of this list does not apply."))); return r; }
            r.Add(Switch(L.N("Microsoft Defender Antivirus"), on, L.N("Looks for known malware. Straznik does not replace it.")));
            r.Add(Switch(L.N("Real-time protection"), Yes(d, "RealTimeProtectionEnabled"), L.N("Checks files at the moment they are opened or downloaded.")));
            if (Yes(d, "IsTamperProtected") != null) r.Add(Switch(L.N("Tamper protection"), Yes(d, "IsTamperProtected"), L.N("Stops programs from turning the antivirus off. Only you can change it, in Windows Security.")));
            long days = Number(d, "AntivirusSignatureAge");
            r.Add(New(L.N("Virus definitions"), Age(days, L.T("updated today")), days >= 0 && days <= 3, L.N("Older than a few days means the newest malware is not recognised.")));
            long quick = Number(d, "QuickScanAge"), full = Number(d, "FullScanAge");
            r.Add(New(L.N("Quick scan"), Age(quick, L.T("today")), quick >= 0 && quick <= 14 || full >= 0 && full <= 14, L.N("Checks the places where malware usually settles.")));
            r.Add(New(L.N("Full scan"), Age(full, L.T("today")), null, L.N("Checks the whole disk. Worth doing once and after every suspicion.")));
            long cloud = Number(d, "MAPSReporting");
            if (cloud >= 0) r.Add(Switch(L.N("Cloud protection"), cloud > 0, L.N("Asks Microsoft about unknown files. It sends information about them to Microsoft.")));
            Mode(r, d, L.N("Controlled folder access"), "EnableControlledFolderAccess", true, L.N("Only programs Windows knows may change files in Documents, Pictures and Desktop. Stops most ransomware. Some games and small tools will not be able to save there until you allow them in Windows Security."));
            Mode(r, d, L.N("Blocking of potentially unwanted apps"), "PUAProtection", true, L.N("Stops adware, bundled installers and similar programs that are not quite viruses."));
            Mode(r, d, L.N("Network protection"), "EnableNetworkProtection", !home, home ? L.N("Blocks connections to dangerous addresses in every program. Microsoft lists it for Windows Pro and Enterprise only.") : L.N("Blocks connections to dangerous addresses in every program."));
            return r;
        }

        private static Item New(string name, string state, bool? good, string about) { Item i = new Item(); i.Name = name; i.State = state; i.Good = good; i.About = about; return i; }
        private static Item Switch(string name, bool? on, string about) { return New(name, on == null ? L.T("unknown") : on.Value ? L.T("on") : L.T("off"), on, about); }

        private static void Mode(List<Item> r, Dictionary<string, object> d, string name, string setting, bool offer, string about)
        {
            long v = Number(d, setting);
            if (v < 0) return;
            Item i = New(name, v == 0 ? L.T("off") : v == 1 ? L.T("on") : v == 2 ? L.T("only writes down, does not block") : L.T("partly on"), v == 1 ? true : v == 0 && !offer ? (bool?)null : false, about);
            i.Setting = setting; i.CanTurnOn = offer && v != 1; r.Add(i);
        }

        private static string Age(long days, string today) { return days < 0 || days >= 65535 ? L.T("never") : days == 0 ? today : L.F("days ago: {0}", days); }

        // Only these can be changed from here, and every one of them makes Windows stricter.
        public static readonly string[] Settings = { "EnableControlledFolderAccess", "PUAProtection", "EnableNetworkProtection" };

        // Returns true only if Windows really has the new value afterwards: it may refuse without an error.
        public static bool Set(string setting, int value)
        {
            if (!Settings.Contains(setting)) throw new ArgumentException(setting);
            using (ManagementClass c = new ManagementClass(Space, "MSFT_MpPreference", null))
            using (ManagementBaseObject p = c.GetMethodParameters("Set"))
            {
                p[setting] = (byte)value;
                using (c.InvokeMethod("Set", p, null)) { }
            }
            for (int i = 0; i < 10; i++) { if (Number(Read(), setting) == value) return true; System.Threading.Thread.Sleep(200); }
            return false;
        }

        // The newest version of the scanner. Only administrators can write to both places.
        public static string Exe()
        {
            string platform = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Microsoft\Windows Defender\Platform");
            try
            {
                if (Directory.Exists(platform))
                {
                    string best = Directory.GetDirectories(platform).Where(x => Regex.IsMatch(Path.GetFileName(x), @"^\d+(\.\d+){3}-\d+$")).OrderByDescending(x => new Version(Path.GetFileName(x).Split('-')[0])).Select(x => Path.Combine(x, "MpCmdRun.exe")).FirstOrDefault(File.Exists);
                    if (best != null) return best;
                }
            }
            catch (IOException) { } catch (UnauthorizedAccessException) { }
            string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), @"Windows Defender\MpCmdRun.exe");
            return File.Exists(old) ? old : null;
        }

        // Asks the antivirus about one file. remove: let it deal with the file in its usual way (quarantine). Otherwise it only answers. Needs administrator rights.
        public static Verdict Scan(string file, bool remove, int maxMs)
        {
            Verdict v = new Verdict(); string exe = Exe();
            if (exe == null || file == null || !Sys.IsFullPath(file) || file.IndexOf('"') >= 0 || !File.Exists(file)) return v;
            ProcessStartInfo si = new ProcessStartInfo(exe, "-Scan -ScanType 3 -File \"" + file + "\"" + (remove ? "" : " -DisableRemediation"));
            si.UseShellExecute = false; si.CreateNoWindow = true; si.RedirectStandardOutput = true;
            try
            {
                using (Process p = Process.Start(si))
                {
                    StringBuilder text = new StringBuilder();
                    p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) lock (text) text.AppendLine(e.Data); };
                    p.BeginOutputReadLine();
                    if (!p.WaitForExit(maxMs)) { try { p.Kill(); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } return v; }
                    p.WaitForExit();                    // the rest of the output
                    lock (text) { v = Parse(p.ExitCode, text.ToString()); v.Said = "code " + p.ExitCode + ": " + Regex.Replace(text.ToString(), @"\s+", " ").Trim(); return v; }
                }
            }
            catch (System.ComponentModel.Win32Exception) { return v; }
        }

        // Lets the antivirus remove a file and checks that it is really gone. Quarantine takes a moment, and a change in the settings of Defender,
        // such as a folder that is no longer excluded, does not work at once, so it is asked up to three times.
        public static bool Remove(string file, int maxMs, out int tries, out string said)
        {
            said = null;
            for (tries = 1; ; tries++)
            {
                said = Scan(file, true, maxMs).Said ?? "no answer";
                for (int i = 0; i < 15 && File.Exists(file); i++) System.Threading.Thread.Sleep(200);
                if (!File.Exists(file)) return true;
                if (tries == 3) return false;
            }
        }

        // 0: nothing found, or found and removed. 2: found and still there, or the scan failed. The text tells which one it was.
        public static Verdict Parse(int code, string text)
        {
            Verdict v = new Verdict();
            Match m = Regex.Match(text, @"^\s*Threat\s*:\s*(\S.*?)\s*$", RegexOptions.Multiline);
            if (m.Success) { v.Answer = Answer.Found; v.Threat = m.Groups[1].Value; }
            else if (code == 0) v.Answer = Answer.Clean;
            return v;
        }

        public static string Text(Verdict v)
        {
            return v.Answer == Answer.Found ? L.F("Microsoft Defender knows this file as malware: {0}.", v.Threat) : v.Answer == Answer.Clean ? L.T("Microsoft Defender found nothing in the file of this program. New malware is often not known yet.") : L.T("Microsoft Defender could not check the file.");
        }
    }
}
