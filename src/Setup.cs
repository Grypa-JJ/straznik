using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace Straznik
{
    // Straznik never connects to the internet, so it cannot know about a newer version. It knows how old it is and reminds you to look.
    public static class Release
    {
        public const string Page = "https://github.com/Grypa-JJ/straznik/releases";
        public const int OldDays = 90, RemindDays = 30;
        private static string Reminded { get { return Path.Combine(Store.Dir, "version-reminder.txt"); } }

        // The compiler writes the moment of building into the file.
        public static DateTime BuiltOn(byte[] head)
        {
            if (head.Length < 0x40) return DateTime.MinValue;
            int pe = BitConverter.ToInt32(head, 0x3C);
            if (pe < 0 || pe > head.Length - 12 || BitConverter.ToInt32(head, pe) != 0x4550) return DateTime.MinValue;
            return new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(BitConverter.ToUInt32(head, pe + 8));
        }

        public static DateTime Built()
        {
            byte[] b = new byte[4096];
            try { using (FileStream f = new FileStream(Process.GetCurrentProcess().MainModule.FileName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)) f.Read(b, 0, b.Length); }
            catch (IOException) { return DateTime.MinValue; } catch (UnauthorizedAccessException) { return DateTime.MinValue; }
            return BuiltOn(b);
        }

        // A date from the future or from long ago is not a real date of building.
        public static bool Old(DateTime built, DateTime now) { double d = (now - built).TotalDays; return built.Year >= 2026 && d > OldDays; }

        // True at most once in 30 days.
        public static bool Remind(DateTime built, DateTime now)
        {
            if (!Old(built, now)) return false;
            try
            {
                if (File.Exists(Reminded) && Math.Abs((now - File.GetLastWriteTimeUtc(Reminded)).TotalDays) < RemindDays) return false;
                Directory.CreateDirectory(Store.Dir); File.WriteAllText(Reminded, "1"); File.SetLastWriteTimeUtc(Reminded, now);
                return true;
            }
            catch (IOException) { return false; } catch (UnauthorizedAccessException) { return false; }
        }
    }

    // Installs into Program Files, where ordinary programs cannot replace the file, and starts protection at logon
    // through Task Scheduler, so Windows does not ask for administrator rights every time.
    public static class Setup
    {
        private const string Task = "Straznik", Uninstall = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Straznik";
        public static readonly string Folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Straznik");
        public static readonly string Exe = Path.Combine(Folder, "Straznik.exe");
        private static string Shortcut { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms), "Straznik.lnk"); } }
        private static string Self { get { return Process.GetCurrentProcess().MainModule.FileName; } }

        public static bool Installed { get { return File.Exists(Exe); } }
        public static bool RunningInstalled { get { return Self.Equals(Exe, StringComparison.OrdinalIgnoreCase); } }

        public static void Install()
        {
            StopOthers();
            Directory.CreateDirectory(Folder);
            for (int i = 0; ; i++)
                try { File.Copy(Self, Exe, true); break; } catch (IOException) { if (i == 10) throw; Thread.Sleep(300); }
            string to = Path.Combine(Folder, "data");
            bool first = !Directory.Exists(to); Directory.CreateDirectory(to); OnlyFor(to, WindowsIdentity.GetCurrent().User);
            if (first && Directory.Exists(Store.Dir)) CopyData(Store.Dir, to);

            Register(Task, Exe, "--tray", Folder, true);

            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell", true));
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = Exe; link.WorkingDirectory = Folder; link.Description = "Straznik"; link.Save();

            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Uninstall))
            {
                k.SetValue("DisplayName", "Straznik"); k.SetValue("DisplayVersion", typeof(Setup).Assembly.GetName().Version.ToString(3)); k.SetValue("Publisher", "Grypa-JJ");
                k.SetValue("DisplayIcon", Exe); k.SetValue("InstallLocation", Folder); k.SetValue("URLInfoAbout", "https://github.com/Grypa-JJ/straznik");
                k.SetValue("UninstallString", "\"" + Exe + "\" --uninstall"); k.SetValue("NoModify", 1, RegistryValueKind.DWord); k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        // What your programs did is nobody else's business, and Program Files can be read by every user of the computer.
        public static void OnlyFor(string dir, SecurityIdentifier user)
        {
            DirectorySecurity s = new DirectorySecurity(); s.SetAccessRuleProtection(true, false);
            InheritanceFlags all = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            foreach (WellKnownSidType w in new WellKnownSidType[] { WellKnownSidType.BuiltinAdministratorsSid, WellKnownSidType.LocalSystemSid })
                s.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(w, null), FileSystemRights.FullControl, all, PropagationFlags.None, AccessControlType.Allow));
            s.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.ReadAndExecute, all, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(dir, s);
        }

        // Runs with administrator rights on a folder that any of your programs can change: a link could point to files you have no right to read.
        public static void CopyData(string from, string to)
        {
            if ((File.GetAttributes(from) & FileAttributes.ReparsePoint) != 0) return;
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from).Where(x => x.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase) || x.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))) if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }

        // Windows gives a task the user's own environment variables, which any program of that user can set. With some of them
        // (COR_PROFILER) .NET loads a foreign DLL into the program it starts, and here that program has administrator rights.
        // So the task goes through cmd.exe, which is not a .NET program and can clear them first. /d skips the user's AutoRun command.
        private static readonly string[] Unsafe = { "COR_ENABLE_PROFILING", "COR_PROFILER", "COR_PROFILER_PATH", "COR_PROFILER_PATH_32", "COR_PROFILER_PATH_64",
            "APPDOMAIN_MANAGER_ASM", "APPDOMAIN_MANAGER_TYPE", "COMPLUS_Version", "COMPLUS_InstallRoot", "COMPLUS_ApplicationMigrationRuntimeActivationConfigPath", "DEVPATH" };

        // One of these variables set for the user's account, or null. Windows gives them also to programs started with administrator rights.
        public static string Planted(RegistryKey variables) { return variables == null ? null : variables.GetValueNames().FirstOrDefault(n => Unsafe.Contains(n, StringComparer.OrdinalIgnoreCase)); }

        // Why Straznik should not be started with administrator rights now, or null. A .config file next to a program can do the same as the variables.
        public static string Danger(string exe, params RegistryKey[] variables)
        {
            string bad = variables.Select(k => Planted(k)).FirstOrDefault(n => n != null);
            if (bad != null) return L.F("The variable {0} is set for your Windows account. It could make Windows load a foreign file into Straznik with administrator rights, so nothing was started. If you did not set it yourself, check the computer with your antivirus.", bad);
            return File.Exists(exe + ".config") ? L.F("The file {0} lies next to Straznik, but it does not belong to it. It could make Windows load a foreign file into Straznik with administrator rights, so nothing was started. Move Straznik to an empty folder and try again.", exe + ".config") : null;
        }

        // Ask before every request for administrator rights.
        public static bool SafeToElevate()
        {
            string why;
            using (RegistryKey a = Registry.CurrentUser.OpenSubKey("Environment"), b = Registry.CurrentUser.OpenSubKey("Volatile Environment")) why = Danger(Self, a, b);
            if (why != null) System.Windows.Forms.MessageBox.Show(why, "Straznik", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
            return why == null;
        }

        public static string Me { get { return WindowsIdentity.GetCurrent().User.Value; } }

        public static string CleanStart(string exe, string args)
        {
            string sys = Environment.SystemDirectory;
            return "/d /c " + string.Join(" & ", Unsafe.Select(v => "set \"" + v + "=\"").ToArray()) + " & set \"PATH=" + sys + ";" + Sys.WindowsDir + "\" & start \"\" \"" + exe + "\" " + args;
        }

        // clean = false is used only by the test that shows why this is needed.
        public static void Register(string task, string exe, string args, string folder, bool clean)
        {
            dynamic svc = Service(), t = svc.NewTask(0);
            WindowsIdentity me = WindowsIdentity.GetCurrent();
            t.RegistrationInfo.Description = "Starts Straznik protection when you sign in.";
            t.Principal.UserId = me.Name; t.Principal.LogonType = 3; t.Principal.RunLevel = 1;
            dynamic trigger = t.Triggers.Create(9); trigger.UserId = me.Name;
            dynamic action = t.Actions.Create(0);
            action.Path = clean ? Path.Combine(Environment.SystemDirectory, "cmd.exe") : exe; action.Arguments = clean ? CleanStart(exe, args) : args; action.WorkingDirectory = folder;
            t.Settings.ExecutionTimeLimit = "PT0S"; t.Settings.DisallowStartIfOnBatteries = false; t.Settings.StopIfGoingOnBatteries = false;
            t.Settings.MultipleInstances = 2; t.Settings.Priority = 5; t.Settings.AllowDemandStart = true;
            // The user may read and start the task. Only administrators may change it.
            svc.GetFolder("\\").RegisterTaskDefinition(task, t, 6, null, null, 3, "D:P(A;;FA;;;BA)(A;;FA;;;SY)(A;;GRGX;;;" + me.User.Value + ")");
        }

        public static string Rights(string task) { return Service().GetFolder("\\").GetTask(task).GetSecurityDescriptor(4); }
        public static void Run(string task) { Service().GetFolder("\\").GetTask(task).Run(null); }
        public static void Delete(string task) { Service().GetFolder("\\").DeleteTask(task, 0); }

        private static dynamic Service()
        {
            dynamic s = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true));
            s.Connect();
            return s;
        }

        public static bool HasTask()
        {
            try { object t = Service().GetFolder("\\").GetTask(Task); return t != null; } catch (IOException) { return false; } catch (COMException) { return false; } catch (UnauthorizedAccessException) { return true; }
        }

        // Starts the installed copy with administrator rights without a prompt.
        public static bool StartTask()
        {
            try { Service().GetFolder("\\").GetTask(Task).Run(null); return true; } catch (Exception) { return false; }
        }

        private static void StopOthers()
        {
            int me = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName("Straznik"))
            {
                if (p.Id != me && Exe.Equals(Sys.PathOf(p.Id), StringComparison.OrdinalIgnoreCase)) try { p.Kill(); p.WaitForExit(5000); } catch (System.ComponentModel.Win32Exception) { } catch (InvalidOperationException) { }
                p.Dispose();
            }
        }

        // Removes everything Straznik created and gives back the microphone, the camera and the network.
        public static void Remove()
        {
            StopOthers();
            string old = Store.Dir;
            foreach (string d in new string[] { old, Path.Combine(Folder, "data") }) { Store.Dir = d; Devices.Recover(); try { MicCover.Recover(); } catch (COMException) { } }
            Store.Dir = old;
            Decoys.Remove();
            foreach (string exe in Firewall.Blocked()) Firewall.UnblockExe(exe);
            try { Service().GetFolder("\\").DeleteTask(Task, 0); } catch (IOException) { } catch (COMException) { }
            File.Delete(Shortcut);
            Registry.LocalMachine.DeleteSubKeyTree(Uninstall, false);
            Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Straznik", false);
            if (!Directory.Exists(Folder)) return;
            if (!RunningInstalled) { Directory.Delete(Folder, true); return; }
            // A running program cannot delete itself: the command line does it a moment later.
            ProcessStartInfo si = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), "/c ping -n 4 127.0.0.1 >nul & rmdir /s /q \"" + Folder + "\"");
            si.UseShellExecute = false; si.CreateNoWindow = true; si.WorkingDirectory = Environment.SystemDirectory;
            Process.Start(si).Dispose();
        }
    }

    // Only one Straznik window at a time. A second start brings the first one to the front.
    public static class Single
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern uint RegisterWindowMessageW(string s);
        [DllImport("user32.dll")]
        private static extern bool PostMessageW(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")]
        private static extern bool ChangeWindowMessageFilterEx(IntPtr h, uint msg, uint action, IntPtr info);

        public static readonly uint ShowMessage = RegisterWindowMessageW("StraznikShowWindow");
        public const string Name = "Global\\StraznikIsRunning";
        private static Mutex mutex;

        public static bool Exists()
        {
            try { Mutex m; if (!Mutex.TryOpenExisting(Name, out m)) return false; m.Dispose(); }
            catch (UnauthorizedAccessException) { }       // started by the administrator
            // Any program can create something with this name to keep Straznik from starting, so there must also be a real copy.
            // For a copy with administrator rights only another one with administrator rights counts.
            int me = Process.GetCurrentProcess().Id; bool admin = Sys.IsAdmin(), found = false; string self = Process.GetCurrentProcess().MainModule.FileName;
            foreach (Process p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(self)).Concat(Process.GetProcessesByName("Straznik")))
            {
                int pid = p.Id; p.Dispose();
                if (found || pid == me) continue;
                string path = Sys.PathOf(pid);
                found = path != null && (path.Equals(self, StringComparison.OrdinalIgnoreCase) || path.Equals(Setup.Exe, StringComparison.OrdinalIgnoreCase)) && (!admin || Sys.IsElevated(pid));
            }
            return found;
        }

        public static bool Take(int waitMs)
        {
            for (int t = 0; ; t += 200)
            {
                if (!Exists())
                {
                    bool created = true;
                    try { mutex = new Mutex(false, Name, out created); } catch (UnauthorizedAccessException) { mutex = null; return true; }
                    if (created || !Exists()) return true;
                    mutex.Dispose(); mutex = null;
                }
                if (t >= waitMs) return false;
                Thread.Sleep(200);
            }
        }

        public static void Release() { if (mutex != null) { mutex.Dispose(); mutex = null; } }
        public static void ShowOther() { PostMessageW(new IntPtr(0xFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero); }
        public static void AllowShow(IntPtr h) { ChangeWindowMessageFilterEx(h, ShowMessage, 1, IntPtr.Zero); }
    }
}
