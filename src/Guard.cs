using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace Straznik
{
    // Decoy: a bait file nobody needs. Remote: a real browser started under remote control. Archive: a file another program made from many documents.
    public enum Kind { Browser, Wallet, Messenger, Keys, Document, Decoy, Remote, Archive }
    public enum Risk { None, Warning, Block }

    public sealed class Sensitive
    {
        public readonly Kind Kind; public readonly string Label; public readonly string[] Owners;
        public Sensitive(Kind kind, string label, params string[] owners) { Kind = kind; Label = label; Owners = owners; }
    }

    // Which files are sensitive and which programs are allowed to read them.
    public static class FileRules
    {
        // Kept only in the cloud: opening it would download it again.
        public static bool InCloud(string path) { return ((int)File.GetAttributes(path) & 0x441000) != 0; }      // recall on data access, recall on open, offline

        public static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "msedgewebview2.exe", "brave.exe", "opera.exe", "vivaldi.exe", "firefox.exe" };
        private static readonly string[] KeyTools = { "ssh.exe", "ssh-agent.exe", "ssh-add.exe", "ssh-keygen.exe", "scp.exe", "sftp.exe", "git.exe", "gh.exe", "putty.exe", "pageant.exe",
            "plink.exe", "puttygen.exe", "winscp.exe", "filezilla.exe", "keepass.exe", "keepassxc.exe", "aws.exe", "docker.exe", "docker desktop.exe", "com.docker.backend.exe", "gpg.exe", "gpg-agent.exe" };
        private static readonly string[] BrowserDirs = { "\\google\\chrome\\", "\\microsoft\\edge\\", "\\bravesoftware\\", "\\opera software\\", "\\vivaldi\\", "\\chromium\\" };
        private static readonly HashSet<string> DocExt = new HashSet<string>(StringComparer.Ordinal)
            { ".doc", ".docx", ".odt", ".rtf", ".pdf", ".xls", ".xlsx", ".ods", ".csv", ".ppt", ".pptx", ".txt", ".jpg", ".jpeg", ".png", ".heic" };

        public static readonly string[] DecoyNames = { "!accounts-and-passwords.txt", "zz-wallet-recovery-phrase.txt" };

        public static bool LooksLikeDocument(string path) { int dot = path.LastIndexOf('.'); return dot >= 0 && DocExt.Contains(path.Substring(dot).ToLowerInvariant()); }

        public static Sensitive Classify(string path)
        {
            string p = path.ToLowerInvariant();
            int cut = p.LastIndexOf('\\');
            string name = cut >= 0 ? p.Substring(cut + 1) : p;

            if (DecoyNames.Contains(name)) return new Sensitive(Kind.Decoy, "decoy");
            if (BrowserDirs.Any(d => p.Contains(d)))
            {
                if (name.StartsWith("login data", StringComparison.Ordinal)) return new Sensitive(Kind.Browser, "passwords saved in the browser", Browsers);
                if (name == "cookies") return new Sensitive(Kind.Browser, "browser login cookies", Browsers);
                if (name == "web data") return new Sensitive(Kind.Browser, "cards and form data saved in the browser", Browsers);
                if (name == "local state" && p.Contains("\\user data\\")) return new Sensitive(Kind.Browser, "the key that encrypts browser passwords", Browsers);
                if (p.Contains("\\local extension settings\\nkbihfbeogaeaoehlefnkodbefgpgknn\\")) return new Sensitive(Kind.Wallet, "MetaMask wallet", Browsers);
            }
            if (p.Contains("\\mozilla\\firefox\\profiles\\") && (name == "logins.json" || name == "key4.db" || name == "cookies.sqlite"))
                return new Sensitive(Kind.Browser, "Firefox passwords or cookies", Browsers);

            if (name == "wallet.dat" || p.Contains("\\electrum\\wallets\\") || p.Contains("\\ethereum\\keystore\\") || p.Contains("\\exodus\\exodus.wallet\\"))
                return new Sensitive(Kind.Wallet, "cryptocurrency wallet", "bitcoin-qt.exe", "electrum.exe", "exodus.exe", "geth.exe");

            if (p.Contains("\\discord\\local storage\\leveldb\\")) return new Sensitive(Kind.Messenger, "Discord session", "discord.exe");
            if (p.Contains("\\telegram desktop\\tdata\\")) return new Sensitive(Kind.Messenger, "Telegram session", "telegram.exe", "updater.exe");
            if (p.Contains("\\signal\\") && name == "config.json") return new Sensitive(Kind.Messenger, "Signal key", "signal.exe");

            if (p.Contains("\\.ssh\\") && name != "known_hosts" && name != "known_hosts.old" && name != "config" && name != "authorized_keys" && !name.EndsWith(".pub", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "SSH key", KeyTools);
            if (p.EndsWith("\\.aws\\credentials", StringComparison.Ordinal) || name == ".git-credentials" || p.Contains("\\.gnupg\\private-keys")
                || p.EndsWith("\\github cli\\hosts.yml", StringComparison.Ordinal) || p.EndsWith("\\.docker\\config.json", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "saved tool credentials", KeyTools);
            if (name.EndsWith(".kdbx", StringComparison.Ordinal) || name.EndsWith(".ppk", StringComparison.Ordinal))
                return new Sensitive(Kind.Keys, "password database or private key", KeyTools);

            int u = p.IndexOf("\\users\\", StringComparison.Ordinal);
            if (u >= 0 && (p.IndexOf("\\documents\\", u, StringComparison.Ordinal) > 0 || p.IndexOf("\\desktop\\", u, StringComparison.Ordinal) > 0
                || p.IndexOf("\\pictures\\", u, StringComparison.Ordinal) > 0 || p.IndexOf("\\downloads\\", u, StringComparison.Ordinal) > 0))
            {
                int dot = name.LastIndexOf('.');
                if (dot >= 0 && DocExt.Contains(name.Substring(dot))) return new Sensitive(Kind.Document, "document or photo");
            }
            return null;
        }
    }

    // Looks at a sample of a file and says WHAT is in it, but never stores the data itself.
    public static class Sampler
    {
        private const int Limit = 512 * 1024;
        private static readonly Regex Pesel = new Regex(@"(?<!\d)\d{11}(?!\d)"),
            Card = new Regex(@"(?<!\d)(?:\d[ -]?){12,18}\d(?!\d)"),
            Iban = new Regex(@"(?<!\d)\d{2}(?: ?\d{4}){6}(?!\d)"),
            PrivKey = new Regex(@"-----BEGIN (?:[A-Z]+ )?PRIVATE KEY"),
            Api = new Regex(@"\b(?:AKIA[0-9A-Z]{16}|gh[pousr]_[A-Za-z0-9]{30,}|sk-[A-Za-z0-9_-]{24,}|AIza[0-9A-Za-z_-]{35})"),
            Pass = new Regex(@"\b(?:has(?:\u0142|l)o|password|passwd)\s*[:=]\s*\S{4,}", RegexOptions.IgnoreCase);

        public static List<string> CheckFile(string path)
        {
            try
            {
                path = Sys.Far(path); string ext = Path.GetExtension(path).ToLowerInvariant();
                if (FileRules.InCloud(path)) return new List<string>();
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                {
                    if (ext == ".docx" || ext == ".xlsx" || ext == ".pptx" || ext == ".odt" || ext == ".ods")
                    {
                        StringBuilder b = new StringBuilder();
                        using (ZipArchive z = new ZipArchive(fs, ZipArchiveMode.Read))
                            foreach (ZipArchiveEntry e in z.Entries)
                                if (b.Length < Limit && (e.FullName.EndsWith("document.xml") || e.FullName.EndsWith("sharedStrings.xml") || e.FullName == "content.xml" || e.FullName.StartsWith("ppt/slides/slide")))
                                    using (Stream s = e.Open()) b.Append(Regex.Replace(Read(s), "<[^>]+>", " "));
                        return CheckText(b.ToString());
                    }
                    if (ext == ".txt" || ext == ".csv" || ext == ".rtf") return CheckText(Read(fs));
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidDataException) { }
            catch (NotSupportedException) { }
            catch (ArgumentException) { }
            return new List<string>();
        }

        private static string Read(Stream s)
        {
            byte[] buf = new byte[Limit]; int n = 0, r;
            while (n < buf.Length && (r = s.Read(buf, n, buf.Length - n)) > 0) n += r;
            if (n >= 2 && buf[0] == 0xFF && buf[1] == 0xFE) return Encoding.Unicode.GetString(buf, 2, n - 2);
            return Encoding.UTF8.GetString(buf, 0, n);
        }

        public static List<string> CheckText(string t)
        {
            List<string> r = new List<string>();
            Add(r, "Polish national ID numbers (PESEL)", Pesel.Matches(t).Cast<Match>().Count(m => IsPesel(m.Value)));
            Add(r, "bank account numbers", Iban.Matches(t).Cast<Match>().Count(m => IsIban(m.Value.Replace(" ", ""))));
            Add(r, "payment card numbers", Card.Matches(t).Cast<Match>().Count(m => IsCard(m.Value.Replace(" ", "").Replace("-", ""))));
            Add(r, "private keys", PrivKey.Matches(t).Count);
            Add(r, "API keys", Api.Matches(t).Count);
            Add(r, "written-down passwords", Pass.Matches(t).Count);
            return r;
        }

        private static void Add(List<string> r, string what, int n) { if (n > 0) r.Add(L.T(what) + ": " + n); }

        public static bool IsPesel(string s)
        {
            int[] w = { 1, 3, 7, 9, 1, 3, 7, 9, 1, 3 }; int sum = 0;
            for (int i = 0; i < 10; i++) sum += (s[i] - '0') * w[i];
            int m = int.Parse(s.Substring(2, 2)) % 20, d = int.Parse(s.Substring(4, 2));
            return m >= 1 && m <= 12 && d >= 1 && d <= 31 && (10 - sum % 10) % 10 == s[10] - '0';
        }

        public static bool IsIban(string s)      // the 26 digits of a Polish bank account number
        {
            string x = s.Substring(2) + "2521" + s.Substring(0, 2); int m = 0;
            foreach (char c in x) m = (m * 10 + (c - '0')) % 97;
            return m == 1 && s.Substring(2).Any(c => c != '0');
        }

        public static bool IsCard(string s)
        {
            if (s.Length < 13 || s.Length > 19 || "23456".IndexOf(s[0]) < 0 || s.Distinct().Count() < 4) return false;
            int sum = 0;
            for (int i = 0; i < s.Length; i++)
            {
                int d = s[s.Length - 1 - i] - '0';
                if (i % 2 == 1) { d *= 2; if (d > 9) d -= 9; }
                sum += d;
            }
            return sum % 10 == 0;
        }
    }

    public sealed class ProgramFacts
    {
        public DateTime CheckedAt;
        public string Path, File, Signature;
        public bool Signed, SafePlace, RiskyPlace, Script, Tool, Windows, Microsoft;
        public bool Pending;                // carries a signature that is still being checked: neither signed nor unsigned yet
    }

    // Known programs whose job is to read and send documents. The list is in rules/profiles.txt.
    public static class Profiles
    {
        private static readonly List<string[]> list = Load();

        private static List<string[]> Load()
        {
            using (Stream s = typeof(Profiles).Assembly.GetManifestResourceStream("profiles.txt"))
            using (StreamReader r = new StreamReader(s, System.Text.Encoding.UTF8)) return Parse(r.ReadToEnd());
        }

        public static List<string[]> Parse(string text)
        {
            return text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Select(l => l.Split('|').Select(x => x.Trim()).ToArray()).Where(l => l.Length == 4 && l.All(x => x.Length > 0)).ToList();
        }

        public static List<string[]> All { get { return list; } }

        // By name only: decides what is worth following, never what is allowed.
        public static bool Named(string file) { return list.Any(l => l[0].Equals(file, StringComparison.OrdinalIgnoreCase)); }

        // Reads and sends documents by design. The name alone proves nothing, so the signature must be from the right company.
        public static bool Sends(ProgramFacts p) { return Sends(p, list); }

        public static bool Sends(ProgramFacts p, List<string[]> l)
        {
            if (!p.Signed || p.Signature == null) return false;
            string by = p.Signature.StartsWith("valid: ", StringComparison.Ordinal) ? p.Signature.Substring(7) : "";
            return l.Any(x => x[0].Equals(p.File, StringComparison.OrdinalIgnoreCase) && (x[1].StartsWith("package ", StringComparison.Ordinal) ? by == "app package" && p.Path.IndexOf("\\WindowsApps\\" + x[1].Substring(8) + "_", StringComparison.OrdinalIgnoreCase) >= 0 : x[1] == by));
        }
    }

    public sealed class Reason
    {
        public readonly string Text; public readonly int Points;
        public Reason(string t, int p) { Text = t; Points = p; }
    }

    public sealed class Incident
    {
        public DateTime When;
        public int Pid;
        public ProgramFacts Program;
        public string StartedBy;
        public Risk Risk;
        public int Score;
        public List<Reason> Reasons = new List<Reason>();
        public List<string> Files = new List<string>(), Samples = new List<string>(), Addresses = new List<string>();
        public HashSet<Kind> Kinds = new HashSet<Kind>();
        public bool Remote, Package;                              // took control of a browser; picked up a package of documents another program made
        public long Sent;
        public int Broken;                                        // documents turned into unreadable data
        public List<string> Changed = new List<string>();
        public List<string> Actions = new List<string>();
        public string ReportPath, Antivirus;                      // Antivirus: what Microsoft Defender said about the program file
        public bool Frozen;
        public List<int> Helpers = new List<int>();                                       // processes that sent data for the program
        public Dictionary<int, string> AlsoFrozen = new Dictionary<int, string>();
    }
}
