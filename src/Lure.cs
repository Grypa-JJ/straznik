using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace Straznik
{
    // Fake CAPTCHA and "how to fix it" pages (ClickFix). The page puts a command on the clipboard and tells you to press Windows+R and paste it.
    // Nothing is exploited: people run the command themselves, so an antivirus often sees nothing wrong.
    public static class Lure
    {
        public sealed class Verdict
        {
            public int Level;                                         // 0: nothing special, 1: gets a program from the internet and runs it, 2: also hides that or pretends to be a check
            public List<string> Why = new List<string>();             // texts from the language file
        }

        private const RegexOptions Fast = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;
        private static readonly TimeSpan Soon = TimeSpan.FromMilliseconds(200);         // the text comes from a stranger, who could write one that takes forever
        private static Regex Rx(string s) { return new Regex(s, Fast, Soon); }

        // Programs that come with Windows and run what they are given.
        private const string Runs = @"powershell|pwsh|mshta|cmd|wscript|cscript|msiexec|rundll32|regsvr32|msbuild|installutil|conhost|forfiles|pcalua|wmic|schtasks|bash|sh|python|node", Gets = @"curl|wget|certutil|bitsadmin|finger|nslookup|ssh|ftp|tftp|net|pushd";
        private static readonly Regex
            First = Rx(@"^[""'&(\s]*(?:[a-z]:\\[^""<>|]*\\|%[a-z]+%\\(?:[^""<>|]*\\)?)?(" + Runs + "|" + Gets + @")(?:\.exe)?(?=$|[\s""'/;|&,])"),
            Runner = Rx(@"(?:^|[\s""'\\|&;(,])(?:" + Runs + @")(?:\.exe)?(?=$|[\s""'/;|&,)])"),
            Web = Rx(@"https?:|ftp:|\\\\[a-z0-9]|\bwww\.|\b[a-z0-9-]+\.[a-z]{2,12}/|\b\d{1,3}(?:\.\d{1,3}){3}\b"),
            Fetch = Rx(@"\b(?:iwr|irm|curl|wget|invoke-webrequest|invoke-restmethod|start-bitstransfer|downloadstring|downloadfile|downloaddata|webclient|httpclient|xmlhttp|msxml2)\b"),
            Eval = Rx(@"\b(?:iex|invoke-expression)\b|\[scriptblock\]::create|\.invoke\("),
            Encoded = Rx(@"\s[-/]e[a-z]*\s+[""']?[a-z0-9+/=]{20,}|frombase64string|frombase64charArray"),
            HiddenWindow = Rx(@"\s[-/]w[a-z]*[\s:]+[""']?(?:h[a-z]*|1)\b|--headless|\bwindowstyle\s*=?\s*hidden|\bstart\s+/min\b"),
            // Behind the command, in the same line: "I am not a robot", or the name of a document that you are supposed to see instead of the command.
            Comment = Rx(@"[\s""';&)](?:#|rem\s|::|<#)[^\r\n]{0,300}?(?:robot|captcha|cloudflare|\bhuman\b|verification (?:id|code|hash|uid)|verify you|ray id|security check|weryfik|cz.owiek|[a-z]:\\[^\r\n]{1,200}\.(?:docx?|pdf|xlsx?|pptx?|txt|zip)\b)"),
            Remote = Rx(@"@ssl\b|@\d{2,5}\\|\\davwwwroot\\"),
            RemoteProgram = Rx(@"^[""'\s]*\\\\[^\s""]+\.(?:exe|hta|lnk|js|vbs|bat|cmd|msi|ps1|scr|url)\b"),
            Quoted = Rx(@"""[^""]*""|'[^']*'"), Then = Rx(@"[|&;]"),
            Joined = Rx(@"[""']\s*\+\s*[""']"), Broken = Rx(@"\^(?=[a-z])|`(?=[cdg-mo-qswxyz])"), Padding = Rx(@"(?<=\S)[ \t\u00a0]{30,}"), Address = Rx(@"https?://(\d{1,3})\.(\d{1,3})\.\d{1,3}\.\d{1,3}");

        public static Verdict Judge(string text)
        {
            Verdict v = new Verdict();
            if (string.IsNullOrWhiteSpace(text)) return v;
            if (text.Length > 20000) text = text.Substring(0, 10000) + " " + text.Substring(text.Length - 10000);
            try { Look(text, v); }
            catch (RegexMatchTimeoutException) { if (v.Level < 2 && Command(text)) { v.Level = 1; Worse(v, L.N("What it does is encoded or broken up, so that nobody can read it.")); } }       // made so that it cannot be judged
            return v;
        }

        private static bool Command(string text) { try { return First.IsMatch(text.Substring(0, Math.Min(text.Length, 300))); } catch (RegexMatchTimeoutException) { return true; } }

        private static bool Behind(string raw)
        {
            for (Match m = Comment.Match(raw); m.Success; m = m.NextMatch())
            {
                int line = raw.LastIndexOfAny(new char[] { '\r', '\n' }, m.Index) + 1;
                if (raw.Substring(line, m.Index + 1 - line).Trim().Length > 0) return true;               // a line that is only a comment is an explanation, not a disguise
            }
            return false;
        }

        private static void Look(string raw, Verdict v)
        {
            // Without the characters that only serve to break up words: p^ower^shell, 'ht'+'tp'
            string s = Joined.Replace(Regex.Replace(raw, @"[\^`](?=\S)", "", RegexOptions.None, Soon), "");
            s = Regex.Replace(s, @"\s+", " ", RegexOptions.None, Soon).Trim();
            Match m = First.Match(s); string name = m.Success ? m.Groups[1].Value.ToLowerInvariant() : "";
            bool web = Web.IsMatch(s), encoded = Encoded.IsMatch(s), comment = Behind(raw), runs = false;

            if (name == "powershell" || name == "pwsh") runs = encoded || Eval.IsMatch(s) || (web && (Fetch.IsMatch(s) || Runner.IsMatch(s.Substring(m.Length))));
            else if (name == "mshta") runs = web || s.IndexOf("script:", StringComparison.OrdinalIgnoreCase) >= 0;
            else if (name.Length > 0 && Regex.IsMatch(name, "^(?:" + Gets + ")$")) runs = Then.IsMatch(Quoted.Replace(s, "")) && (Runner.IsMatch(s.Substring(m.Length)) || Eval.IsMatch(s) || Regex.IsMatch(Quoted.Replace(s, ""), @"[&;]\s*\S+\.(?:exe|bat|cmd|vbs|js|msi)\b|&\s*start\b", Fast, Soon));
            else if (name == "cmd" || name == "conhost" || name == "forfiles" || name == "pcalua" || name == "wmic" || name == "schtasks") runs = (web || encoded || comment) && (Fetch.IsMatch(s) || Regex.IsMatch(s.Substring(m.Length), @"(?:^|[\s""'\\|&;(,])(?:" + Runs + "|" + Gets + @"|start)(?:\.exe)?(?=$|[\s""'/;|&,)])", Fast, Soon));
            else if (name.Length > 0) runs = web && name != "bash" && name != "sh" && name != "python" && name != "node" || (name == "python" || name == "node" || name == "bash" || name == "sh") && web && Regex.IsMatch(s, @"\s-(?:c|e)\s", Fast, Soon);
            else runs = web && Fetch.IsMatch(s) && Eval.IsMatch(s) || RemoteProgram.IsMatch(s);
            if (!runs && !(comment && name.Length > 0)) return;

            v.Level = 1;
            if (runs) v.Why.Add(web ? L.N("It gets a program from the internet and runs it at once.") : L.N("It turns a text into a program and runs it."));
            if (comment) Worse(v, L.N("It pretends to be a check or a repair."));
            if (HiddenWindow.IsMatch(s)) Worse(v, L.N("It hides its window."));
            if (encoded || Broken.Matches(raw).Count >= 4) Worse(v, L.N("What it does is encoded or broken up, so that nobody can read it."));
            if (name == "mshta") Worse(v, L.N("It uses an old part of Windows that websites and installers no longer need."));
            if (Padding.IsMatch(raw)) Worse(v, L.N("Part of it is pushed out of sight with spaces."));
            Match a = Address.Match(s);
            if (Remote.IsMatch(s) || a.Success && !Private(int.Parse(a.Groups[1].Value), int.Parse(a.Groups[2].Value))) Worse(v, L.N("It connects to a bare address instead of a website with a name."));
        }

        private static void Worse(Verdict v, string why) { v.Level = 2; v.Why.Add(why); }
        private static bool Private(int a, int b) { return a == 127 || a == 10 || a == 192 && b == 168 || a == 172 && b >= 16 && b <= 31; }

        // Is this running program the command from the clipboard? Windows replaces the name of the program with its full path and %variables% with their values,
        // and the Run window cuts long text off.
        public static bool Same(string cmdLine, string text)
        {
            string a = Tail(cmdLine), b = Tail(Environment.ExpandEnvironmentVariables(text ?? "")), c = Tail(text);
            return a.Length >= 6 && (Starts(a, b) || Starts(a, c));
        }

        private static bool Starts(string a, string b) { return a == b || a.Length >= 40 && b.StartsWith(a, StringComparison.Ordinal) || b.Length >= 12 && a.StartsWith(b, StringComparison.Ordinal); }

        // Everything after the name of the program, without spaces.
        private static string Tail(string s)
        {
            s = (s ?? "").Trim(); int i = s.Length > 0 && s[0] == '"' ? s.IndexOf('"', 1) + 1 : s.IndexOfAny(new char[] { ' ', '\t', '\r', '\n' });
            return i <= 0 ? "" : new string(s.Substring(i).Where(ch => !char.IsWhiteSpace(ch)).ToArray()).ToLowerInvariant();
        }

        // Programs that show other people's pages, messages and documents.
        private static readonly HashSet<string> Strangers = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "chrome.exe", "msedge.exe", "firefox.exe", "opera.exe", "brave.exe", "vivaldi.exe", "arc.exe", "zen.exe", "librewolf.exe", "waterfox.exe", "chromium.exe", "iexplore.exe", "duckduckgo.exe", "msedgewebview2.exe",
              "discord.exe", "slack.exe", "teams.exe", "ms-teams.exe", "telegram.exe", "whatsapp.exe", "whatsapp.root.exe", "signal.exe", "zoom.exe", "outlook.exe", "olk.exe", "thunderbird.exe",
              "acrobat.exe", "acrord32.exe", "foxitpdfreader.exe", "sumatrapdf.exe", "winword.exe", "excel.exe", "powerpnt.exe" };
        public static bool Stranger(string path) { return path != null && Strangers.Contains(Path.GetFileName(path)); }

        private static readonly HashSet<string> Consoles = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "windowsterminal.exe", "openconsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe", "powershell_ise.exe" };

        public static bool IsConsole(string path) { return path != null && Consoles.Contains(Path.GetFileName(path)); }
        public static bool Tool(string path) { return path != null && (IsConsole(path) || Path.GetFileName(path).Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)); }

        public enum Place { Other, Run, Folder, Console }

        // Where the text is about to be pasted, judged by the window in front.
        public static Place Of(string path, string windowClass)
        {
            string f = path == null ? "" : Path.GetFileName(path);
            if (f.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase)) return windowClass == "#32770" ? Place.Run : windowClass == "CabinetWClass" ? Place.Folder : Place.Other;
            if (IsConsole(path)) return Place.Console;
            return windowClass == "#32770" && Stranger(path) ? Place.Folder : Place.Other;            // the window for choosing a file has an address bar that runs commands too
        }

        // 2: take the command off the clipboard and ask, 1: only tell, 0: nothing. Instructions of honest programs look like level 1 and are meant for a console.
        public static int React(int level, Place p) { return level == 0 || p == Place.Other ? 0 : p == Place.Run || level == 2 ? 2 : p == Place.Console ? 1 : 0; }
    }
}
