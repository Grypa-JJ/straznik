using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Straznik
{
    // An event in words that need no technical knowledge: what happened, what it may mean and the one thing to do now.
    public static class Plain
    {
        private static bool Has(Incident i, Kind k) { return i.Kinds.Contains(k); }
        private static bool Sent(Incident i) { return i.Sent >= 1024; }
        private static bool ManyChanged(Incident i) { return i.Changed.Count >= GuardEngine.MassFiles; }

        // signature: what Sys.Signature returned.
        public static string Signed(string signature) { return signature != null && signature.StartsWith("valid: ") ? L.F("Signed by {0}.", signature.Substring(7)) : L.T("Without a valid signature."); }

        public static string What(Incident i)
        {
            string p = i.Program.File, size = GuardEngine.Size(i.Sent);
            if (i.Broken > 0) return L.F("{0} is turning your documents into unreadable data.", p);
            if (Has(i, Kind.Decoy)) return L.F("{0} opened a decoy file that no program has a reason to touch.", p);
            if (i.Remote) return L.F("{0} took remote control of your browser.", p);
            if (Has(i, Kind.Browser)) return Sent(i) ? L.F("{0} read the passwords or logins saved in your browser and then sent {1} to the internet.", p, size) : L.F("{0} read the passwords or logins saved in your browser.", p);
            if (Has(i, Kind.Wallet)) return Sent(i) ? L.F("{0} read your cryptocurrency wallet and then sent {1} to the internet.", p, size) : L.F("{0} read your cryptocurrency wallet.", p);
            if (Has(i, Kind.Messenger)) return Sent(i) ? L.F("{0} read the login of your messenger and then sent {1} to the internet.", p, size) : L.F("{0} read the login of your messenger.", p);
            if (Has(i, Kind.Keys)) return Sent(i) ? L.F("{0} read your keys or access tokens and then sent {1} to the internet.", p, size) : L.F("{0} read your keys or access tokens.", p);
            if (i.Package) return Sent(i) ? L.F("{0} picked up a package that another program made of your documents and then sent {1} to the internet.", p, size) : L.F("{0} picked up a package that another program made of your documents.", p);
            if (Sent(i)) return L.F("{0} read your documents and then sent {1} to the internet.", p, size);
            return ManyChanged(i) ? L.F("{0} changed many of your documents or photos in a short time.", p) : L.F("{0} read many of your documents in a short time.", p);
        }

        public static string Means(Incident i)
        {
            if (i.Broken > 0) return L.T("This is how ransomware works: it encrypts files and demands money for them.");
            if (Has(i, Kind.Decoy)) return L.T("Programs that look through everything on the disk, searching for something to steal, get caught this way.");
            if (Has(i, Kind.Browser)) return L.T("Whoever has this data can sign in to your accounts, often without a password.");
            if (Has(i, Kind.Wallet)) return L.T("Whoever has this data may be able to take the funds.");
            if (Has(i, Kind.Messenger)) return L.T("Whoever has this data can read your messages and write as you.");
            if (Has(i, Kind.Keys)) return L.T("Whoever has this data can sign in to servers and services as you.");
            if (Sent(i)) return L.T("A backup or sync program does the same thing. So does a program that steals files.");
            return ManyChanged(i) ? L.T("Converting photos or documents looks like this. So does the beginning of a ransomware attack.") : L.T("Nothing was sent so far.");
        }

        public static string Step(Incident i)
        {
            if (i.Broken > 0) return L.T("Unplug external drives now and end this program.");
            if (i.Kinds.Any(k => k != Kind.Document))
                return Sent(i) && (Has(i, Kind.Browser) || Has(i, Kind.Messenger)) ? L.T("End this program and change your passwords on another device, starting with email.") : L.T("End this program, unless you know why it needed this.");
            if (Sent(i)) return L.T("If you do not use this program for backup or sync, end it.");
            return ManyChanged(i) ? L.T("If you did not start this, end the program.") : L.T("If you do not know this program, end it.");
        }
    }

    public static class Reports
    {
        public static string Dir { get { return Path.Combine(Store.Dir, "reports"); } }
        // The second copy of a report, without file names and without the name of the user.
        public static string WithoutNames(string report) { return report == null ? null : Path.ChangeExtension(report, ".no-names.html"); }

        private static string E(string s) { return WebUtility.HtmlEncode(s ?? ""); }

        public static void Save(Incident i)
        {
            Directory.CreateDirectory(Dir);
            StringBuilder name = new StringBuilder();
            foreach (char c in Path.GetFileNameWithoutExtension(i.Program.File)) name.Append(char.IsLetterOrDigit(c) || c == '-' ? c : '_');
            i.ReportPath = Path.Combine(Dir, i.When.ToString("yyyy-MM-dd_HH-mm-ss") + "_" + name + "_" + i.Pid + ".html");
            File.WriteAllText(i.ReportPath, Html(i, false), new UTF8Encoding(true));
            File.WriteAllText(WithoutNames(i.ReportPath), Html(i, true), new UTF8Encoding(true));
        }

        // Replaces the names of people and of the computer. Folders under C:\Users are named after people.
        public sealed class Mask
        {
            private const string Hidden = "***";
            private static readonly Regex Home = new Regex(@"(?<=\\Users\\)(?!Public\\)[^\\""|<>]+", RegexOptions.IgnoreCase);
            private readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            private readonly bool on;

            public Mask(bool on, IEnumerable<string> texts)
            {
                this.on = on;
                foreach (string s in texts) if (s != null) foreach (Match m in Home.Matches(s)) names.Add(m.Value);
                names.Add(Environment.UserName); names.Add(Environment.MachineName);
                names.RemoveWhere(x => x.Length < 3);
            }

            public string Text(string s)
            {
                if (!on || s == null) return s;
                s = Home.Replace(s, Hidden);
                foreach (string n in names.OrderByDescending(x => x.Length)) s = Regex.Replace(s, Regex.Escape(n), Hidden, RegexOptions.IgnoreCase);
                return s;
            }

            // Only the type of a file is left: ***.docx.
            public List<string> Files(IEnumerable<string> l)
            {
                if (!on) return l.ToList();
                return l.Select(x => Hidden + (Path.GetExtension(x).Length <= 6 ? Path.GetExtension(x).ToLowerInvariant() : "")).GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Count() > 1 ? g.Key + " \u00d7 " + g.Count() : g.Key).ToList();
            }
        }

        public static string Html(Incident i, bool hide)
        {
            List<string> read = i.Files.Select(f => GuardSession.DosPath(f)).ToList(), changed = i.Changed.Select(f => GuardSession.DosPath(f)).ToList();
            Mask m = new Mask(hide, read.Concat(changed).Concat(new string[] { i.Program.Path, i.StartedBy }));
            StringBuilder b = new StringBuilder();
            b.Append("<!DOCTYPE html><html lang=\"").Append(L.Current).Append("\"><head><meta charset=\"utf-8\"><title>").Append(E(m.Text(L.F("Report: {0}", i.Program.File)))).Append("</title><style>")
             .Append("body{font:16px/1.55 'Segoe UI',sans-serif;max-width:820px;margin:32px auto;padding:0 20px;color:#1c1c1c;background:#fff}")
             .Append("h1{font-size:26px;margin:0 0 4px}h2{font-size:18px;margin:28px 0 8px}.w{padding:12px 16px;border-radius:6px;margin:16px 0 8px;color:#fff;background:").Append(i.Risk == Risk.Block ? "#a32020" : "#8a6100").Append("}.w b{font-size:18px}")
             .Append(".n{padding:12px 16px;border-radius:6px;background:#eef3f8}table{border-collapse:collapse;width:100%}td{padding:7px 10px;border-bottom:1px solid #ddd;vertical-align:top;overflow-wrap:anywhere}td.p{text-align:right;white-space:nowrap;font-weight:600}td.k{white-space:nowrap;font-weight:600}li{overflow-wrap:anywhere}.g{color:#5a5a5a}</style></head><body>");
            b.Append("<h1>").Append(E(m.Text(i.Program.File))).Append("</h1><div class=\"g\">").Append(i.When.ToString("yyyy-MM-dd HH:mm:ss")).Append("</div>");
            b.Append("<div class=\"w\"><b>").Append(E(m.Text(Plain.What(i)))).Append("</b><br>").Append(E(Plain.Means(i))).Append("</div>");
            b.Append("<div class=\"n\"><b>").Append(E(L.T("What to do now"))).Append("</b><br>").Append(E(Plain.Step(i))).Append("</div>");

            // The chain of events. A fact was seen by Straznik or comes from Windows, a conclusion is what Straznik thinks about it.
            string fact = L.T("fact"), guess = L.T("conclusion");
            b.Append("<h2>").Append(E(L.T("Step by step"))).Append("</h2><table>");
            Chain(b, L.T("Program"), m.Text(i.StartedBy == null ? L.F("{0} was running.", i.Program.File) : L.F("{0} was running, started by {1}.", i.Program.File, Path.GetFileName(i.StartedBy))), fact);
            if (read.Count > 0) Chain(b, L.T("Files"), L.F("It opened {0} files that Straznik watches over.", read.Count), fact);
            if (changed.Count > 0) Chain(b, L.T("Files"), L.F("It changed or deleted {0} documents or photos.", changed.Count), fact);
            if (i.Broken > 0) Chain(b, L.T("Damage"), L.F("{0} of them look encrypted.", i.Broken), guess);
            Chain(b, L.T("Connection"), i.Sent == 0 ? L.T("The program had sent nothing by the time this report was saved.") : L.F("After reading the files, the program sent {0}.", GuardEngine.Size(i.Sent)) + (i.Addresses.Count > 0 ? " " + L.F("Addresses: {0}.", string.Join(", ", i.Addresses.Take(3).ToArray()) + (i.Addresses.Count > 3 ? "..." : "")) : ""), fact);
            if (i.Sent >= 1024 && read.Count > 0) Chain(b, L.T("Contents"), L.T("What it sent may contain data from these files."), guess);
            Chain(b, L.T("Rating"), L.F("{0} points: {1}", i.Score, i.Risk == Risk.Block ? L.T("High risk: this program behaves like a data stealer.") : L.T("Warning: this program behaves unusually.")), guess);
            if (i.Antivirus != null) Chain(b, L.T("Antivirus"), i.Antivirus, fact);
            Chain(b, L.T("Reaction"), m.Text(string.Join(" ", i.Actions.ToArray())), fact);
            b.Append("</table>");

            b.Append("<h2>").Append(E(L.T("Where the points come from"))).Append("</h2><table>");
            foreach (Reason r in i.Reasons) b.Append("<tr><td>").Append(E(m.Text(r.Text))).Append("</td><td class=\"p\">").Append(r.Points > 0 ? "+" : "").Append(r.Points).Append("</td></tr>");
            b.Append("<tr><td><b>").Append(E(L.F("Total (warning from {0}, block from {1})", GuardEngine.WarnAt, GuardEngine.BlockAt))).Append("</b></td><td class=\"p\">").Append(i.Score).Append("</td></tr></table>");

            b.Append("<h2>").Append(E(L.T("What you can do"))).Append("</h2><ul>");
            foreach (string a in Advice(i)) b.Append("<li>").Append(E(a)).Append("</li>");
            b.Append("</ul>");

            b.Append("<h2>").Append(E(L.T("Program"))).Append("</h2><table>");
            Row(b, L.T("File"), m.Text(i.Program.Path)); Row(b, L.T("Signature"), m.Text(i.Program.Signature)); Row(b, L.T("Started by"), m.Text(i.StartedBy) ?? L.T("unknown")); Row(b, L.T("Process ID"), i.Pid.ToString());
            b.Append("</table>");

            List(b, L.T("Files it read"), m.Files(read), 60);
            List(b, L.T("Files it changed"), m.Files(changed), 60);
            // "path: what was found" - without names only the second part is left
            List(b, L.T("What the samples contain (the data itself is not stored)"), hide ? i.Samples.Select(s => s.Substring(s.LastIndexOf(": ", StringComparison.Ordinal) + 2)).GroupBy(s => s).Select(g => g.Key + " \u00d7 " + g.Count()).ToList() : i.Samples.Select(f => GuardSession.DosPath(f)).ToList(), 20);
            List(b, L.T("Addresses it sent to"), i.Addresses, 30);

            b.Append("<h2>").Append(E(L.T("What this report cannot know"))).Append("</h2><p class=\"g\">").Append(E(L.T("Network traffic is encrypted, so the exact contents cannot be seen. Straznik infers from which files the program read and how much it sent afterwards. A legitimate program, such as a backup tool, can look similar.")));
            if (hide) b.Append("</p><p class=\"g\">").Append(E(L.T("This copy has no file names and no user name. Internet addresses and the name of the program are still here.")));
            b.Append("</p></body></html>");
            return b.ToString();
        }

        private static void Chain(StringBuilder b, string step, string text, string sure) { b.Append("<tr><td class=\"k\">").Append(E(step)).Append("</td><td>").Append(E(text)).Append("</td><td class=\"g\">").Append(E(sure)).Append("</td></tr>"); }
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
