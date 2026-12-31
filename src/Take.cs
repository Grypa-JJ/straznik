using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace Straznik
{
    // Something Straznik took away from a program, with everything needed to give it back.
    public sealed class Taken { public string Id, Kind, Program, Where, Name, Value; public int Form; public DateTime When; }

    // Takes away what Windows lets a program do by itself: starting with Windows and accepting connections. Everything can be given back.
    // The record lives in HKLM, where only an administrator can write, so another program cannot have its own entry "given back".
    public static class TakeAway
    {
        public const string Startup = "startup entry", Folder = "startup folder", Listening = "firewall";

        public sealed class Place { public RegistryKey Hive; public string Path; public Place(RegistryKey h, string p) { Hive = h; Path = p; } }

        // Replaced in tests.
        public static Place Record = new Place(Registry.LocalMachine, @"SOFTWARE\Straznik\Taken");
        public static Place[] Runs = new RegistryKey[] { Registry.CurrentUser, Registry.LocalMachine }.SelectMany(h => new string[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\Microsoft\Windows\CurrentVersion\RunOnce",
            @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Run", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\RunOnce" }.Select(p => new Place(h, p))).ToArray();
        public static string StartupFolder = Environment.GetFolderPath(Environment.SpecialFolder.Startup);
        private static string Shelf { get { return Path.Combine(Store.Dir, "taken"); } }

        public static bool Can(Access a) { return a != null && a.Taken == null && !a.Package && (a.State == Startup || a.State == Folder && InStartup(a.Path) || a.What == AccessList.Listens); }

        private static bool InStartup(string file) { return StartupFolder.Length > 0 && file.StartsWith(StartupFolder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }

        // Returns how many entries were taken away.
        public static int Take(Access a)
        {
            if (!Can(a)) return 0;
            int n = 0;
            if (a.State == Startup)
                foreach (Place p in Runs)
                    using (RegistryKey k = p.Hive.OpenSubKey(p.Path, true))
                    {
                        if (k == null) continue;
                        foreach (string name in k.GetValueNames())
                        {
                            string v = k.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
                            if (v == null || !a.Path.Equals(AccessList.ProgramOf(v), StringComparison.OrdinalIgnoreCase)) continue;
                            Save(Startup, a.Path, (p.Hive == Registry.LocalMachine ? "HKLM\\" : "HKCU\\") + p.Path, name, v, (int)k.GetValueKind(name));      // written down first: nothing may get lost
                            k.DeleteValue(name, false); n++;
                        }
                    }
            else if (a.State == Folder)
            {
                Directory.CreateDirectory(Shelf);
                string shelf = Path.Combine(Shelf, Guid.NewGuid().ToString("N"));
                Save(Folder, a.Path, a.Path, Path.GetFileName(a.Path), shelf, 0);
                File.Move(a.Path, shelf); n++;
            }
            else
                foreach (string rule in Firewall.Hear(a.Path, false, null)) { Save(Listening, a.Path, "", rule, "", 0); n++; }
            return n;
        }

        private static void Save(string kind, string program, string where, string name, string value, int form)
        {
            using (RegistryKey k = Record.Hive.CreateSubKey(Record.Path + "\\" + Guid.NewGuid().ToString("N")))
            {
                k.SetValue("Kind", kind); k.SetValue("Program", program); k.SetValue("Where", where); k.SetValue("Name", name); k.SetValue("Value", value, RegistryValueKind.String); k.SetValue("Form", form);
                k.SetValue("When", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            }
        }

        public static List<Taken> All()
        {
            List<Taken> r = new List<Taken>();
            using (RegistryKey all = Record.Hive.OpenSubKey(Record.Path))
                if (all != null)
                    foreach (string id in all.GetSubKeyNames())
                        using (RegistryKey k = all.OpenSubKey(id))
                        {
                            Taken t = new Taken(); t.Id = id; t.Kind = k.GetValue("Kind") as string; t.Program = k.GetValue("Program") as string; t.Where = k.GetValue("Where") as string; t.Name = k.GetValue("Name") as string; t.Value = k.GetValue("Value") as string;
                            object f = k.GetValue("Form"); t.Form = f is int ? (int)f : 0;
                            DateTime.TryParseExact(k.GetValue("When") as string, "yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t.When);
                            if (t.Kind != null && t.Program != null && t.Where != null && t.Name != null && t.Value != null) r.Add(t);
                        }
            return r;
        }

        // Puts it back exactly as it was. An entry made in the meantime under the same name is not overwritten.
        public static bool GiveBack(Taken t)
        {
            if (t.Kind == Startup)
            {
                Place p = Runs.FirstOrDefault(x => ((x.Hive == Registry.LocalMachine ? "HKLM\\" : "HKCU\\") + x.Path).Equals(t.Where, StringComparison.OrdinalIgnoreCase));
                if (p == null) return false;
                using (RegistryKey k = p.Hive.CreateSubKey(p.Path)) { if (k.GetValue(t.Name) == null) k.SetValue(t.Name, t.Value, t.Form == (int)RegistryValueKind.ExpandString ? RegistryValueKind.ExpandString : RegistryValueKind.String); }
            }
            else if (t.Kind == Folder)
            {
                if (!File.Exists(t.Value) || File.Exists(t.Where)) return false;
                File.Move(t.Value, t.Where);
            }
            else if (t.Kind == Listening) Firewall.Hear(t.Program, true, t.Name);
            else return false;
            using (RegistryKey all = Record.Hive.OpenSubKey(Record.Path, true)) all.DeleteSubKeyTree(t.Id, false);
            using (RegistryKey keep = Record.Hive.CreateSubKey(Record.Path + "Never")) keep.SetValue(t.Program.ToLowerInvariant(), 1);
            return true;
        }

        // You gave it back once, so it is never taken away automatically again.
        public static bool Wanted(string program) { using (RegistryKey k = Record.Hive.OpenSubKey(Record.Path + "Never")) return k != null && k.GetValue(program.ToLowerInvariant()) != null; }

        // The automatic mode, off unless you turn it on: new programs of unknown origin may not add themselves to autostart.
        public static List<Access> TakeNew(IEnumerable<string> added, Func<ProgramFacts, bool> trusted)
        {
            List<Access> l = new List<Access>(), r = new List<Access>();
            AccessList.FromAutostart(l, added);
            foreach (Access a in l)
            {
                a.Program = AccessList.Known(a.Path); a.Doubt = AccessList.Doubt(a, DateTime.Now);
                if (a.Program == null || a.Doubt == null || Wanted(a.Path) || trusted(a.Program)) continue;
                try { if (Take(a) > 0) r.Add(a); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return r;
        }
    }
}
