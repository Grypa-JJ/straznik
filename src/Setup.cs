using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace Straznik
{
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
            if (!Directory.Exists(to) && Directory.Exists(Store.Dir)) CopyData(Store.Dir, to);

            dynamic svc = Service(), t = svc.NewTask(0);
            string user = WindowsIdentity.GetCurrent().Name;
            t.RegistrationInfo.Description = "Starts Straznik protection when you sign in.";
            t.Principal.UserId = user; t.Principal.LogonType = 3; t.Principal.RunLevel = 1;
            dynamic trigger = t.Triggers.Create(9); trigger.UserId = user;
            dynamic action = t.Actions.Create(0); action.Path = Exe; action.Arguments = "--tray"; action.WorkingDirectory = Folder;
            t.Settings.ExecutionTimeLimit = "PT0S"; t.Settings.DisallowStartIfOnBatteries = false; t.Settings.StopIfGoingOnBatteries = false;
            t.Settings.MultipleInstances = 2; t.Settings.Priority = 5; t.Settings.AllowDemandStart = true;
            svc.GetFolder("\\").RegisterTaskDefinition(Task, t, 6, null, null, 3);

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

        private static void CopyData(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string f in Directory.GetFiles(from)) if ((File.GetAttributes(f) & FileAttributes.ReparsePoint) == 0) File.Copy(f, Path.Combine(to, Path.GetFileName(f)), true);
        }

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
            foreach (string d in new string[] { old, Path.Combine(Folder, "data") }) { Store.Dir = d; try { MicCover.Recover(); } catch (COMException) { } }
            Store.Dir = old;
            Devices.Enable(Devices.Cameras()); Devices.Enable(Devices.Microphones());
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
        private const string Name = "Global\\StraznikIsRunning";
        private static Mutex mutex;

        public static bool Exists()
        {
            try { Mutex m; if (!Mutex.TryOpenExisting(Name, out m)) return false; m.Dispose(); return true; }
            catch (UnauthorizedAccessException) { return true; }       // started by the administrator
        }

        public static bool Take(int waitMs)
        {
            for (int t = 0; ; t += 200)
            {
                if (!Exists()) { bool created; mutex = new Mutex(false, Name, out created); if (created) return true; mutex.Dispose(); }
                if (t >= waitMs) return false;
                Thread.Sleep(200);
            }
        }

        public static void Release() { if (mutex != null) { mutex.Dispose(); mutex = null; } }
        public static void ShowOther() { PostMessageW(new IntPtr(0xFFFF), ShowMessage, IntPtr.Zero, IntPtr.Zero); }
        public static void AllowShow(IntPtr h) { ChangeWindowMessageFilterEx(h, ShowMessage, 1, IntPtr.Zero); }
    }
}
