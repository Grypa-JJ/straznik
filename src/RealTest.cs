using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace Straznik
{
    // What a spy would do, for the test on real devices: opens the camera or the microphone and counts what it gets.
    // Pictures and sound are thrown away at once. Only the numbers are written down.
    internal static unsafe class Spy
    {
        [DllImport("mfplat.dll")] private static extern int MFStartup(uint version, uint flags);
        [DllImport("mfplat.dll")] private static extern int MFCreateAttributes(out IntPtr a, uint size);
        [DllImport("mf.dll")] private static extern int MFEnumDeviceSources(IntPtr attributes, out IntPtr list, out uint count);
        [DllImport("mfreadwrite.dll")] private static extern int MFCreateSourceReaderFromMediaSource(IntPtr source, IntPtr attributes, out IntPtr reader);

        private delegate int SetGuidCall(IntPtr me, ref Guid key, ref Guid value);
        private delegate int ActivateCall(IntPtr me, ref Guid iid, out IntPtr o);
        private delegate int ReadCall(IntPtr me, uint stream, uint control, out uint actual, out uint flags, out long time, out IntPtr sample);

        // The method at the given place of a COM object.
        private static T Method<T>(IntPtr o, int place) { return (T)(object)Marshal.GetDelegateForFunctionPointer((*(IntPtr**)o)[place], typeof(T)); }

        // Returns when the camera is taken away. beat: how many pictures came so far.
        public static int Watch(string beat, int seconds)
        {
            Guid type = new Guid("c60ac5fe-252a-478f-a0ef-bc8fa5f7cad3"), video = new Guid("8ac3587a-4ae7-42d8-99e0-0a6013eef90f"), iid = new Guid("279a808d-aec7-40c8-9c6b-a6b492c78a66");
            IntPtr a, list, source, reader, sample; uint n, actual, flags; long time; int pictures = 0;
            File.WriteAllText(beat, "0");
            if (MFStartup(0x20070, 0) != 0 || MFCreateAttributes(out a, 1) != 0 || Method<SetGuidCall>(a, 24)(a, ref type, ref video) != 0) return 10;
            if (MFEnumDeviceSources(a, out list, out n) != 0 || n == 0) return 11;
            IntPtr first = Marshal.ReadIntPtr(list);
            if (Method<ActivateCall>(first, 33)(first, ref iid, out source) != 0) return 12;
            if (MFCreateSourceReaderFromMediaSource(source, IntPtr.Zero, out reader) != 0) return 13;
            ReadCall read = Method<ReadCall>(reader, 9);
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            while (DateTime.UtcNow < end)
            {
                if (read(reader, 0xFFFFFFFC, 0, out actual, out flags, out time, out sample) != 0 || (flags & 3) != 0) return 14;        // an error or the end of the stream
                if (sample == IntPtr.Zero) continue;
                Marshal.Release(sample); File.WriteAllText(beat, (++pictures).ToString());
            }
            Method<ActivateCallNone>(source, 12)(source);                       // Shutdown
            return 0;
        }

        private delegate int ActivateCallNone(IntPtr me);

        [StructLayout(LayoutKind.Sequential)]
        private struct Header { public IntPtr Data; public uint Length, Recorded; public IntPtr User; public uint Flags, Loops; public IntPtr Next, Reserved; }
        [DllImport("winmm.dll")] private static extern uint waveInGetNumDevs();
        [DllImport("winmm.dll")] private static extern int waveInOpen(out IntPtr h, uint device, byte[] format, IntPtr callback, IntPtr instance, uint flags);
        [DllImport("winmm.dll")] private static extern int waveInPrepareHeader(IntPtr h, Header* p, int size);
        [DllImport("winmm.dll")] private static extern int waveInAddBuffer(IntPtr h, Header* p, int size);
        [DllImport("winmm.dll")] private static extern int waveInStart(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInReset(IntPtr h);
        [DllImport("winmm.dll")] private static extern int waveInClose(IntPtr h);

        // beat: how many samples were not silence. Windows adds a noise of 1 to silence, so that does not count. beat.all: how many came at all.
        // device: -1 is the one Windows prefers.
        public static int Listen(string beat, int seconds, int device)
        {
            const int rate = 16000, size = rate / 50 * 2; IntPtr h; long loud = 0, all = 0; int heads = sizeof(Header);
            byte[] f = new byte[18]; f[0] = 1; f[2] = 1; BitConverter.GetBytes(rate).CopyTo(f, 4); BitConverter.GetBytes(rate * 2).CopyTo(f, 8); f[12] = 2; f[14] = 16;
            File.WriteAllText(beat, "0");
            if (waveInGetNumDevs() == 0) return 11;
            if (waveInOpen(out h, (uint)device, f, IntPtr.Zero, IntPtr.Zero, 0) != 0) return 12;
            Header*[] b = new Header*[8];
            for (int i = 0; i < b.Length; i++)
            {
                b[i] = (Header*)Marshal.AllocHGlobal(heads); *b[i] = new Header(); b[i]->Data = Marshal.AllocHGlobal(size); b[i]->Length = size;
                waveInPrepareHeader(h, b[i], heads); waveInAddBuffer(h, b[i], heads);
            }
            waveInStart(h);
            DateTime end = DateTime.UtcNow.AddSeconds(seconds);
            for (int i = 0; DateTime.UtcNow < end; )
            {
                if ((Thread.VolatileRead(ref b[i]->Flags) & 1) == 0) { Thread.Sleep(5); continue; }
                short* s = (short*)b[i]->Data; for (uint k = 0; k < b[i]->Recorded / 2; k++) if (s[k] > 2 || s[k] < -2) loud++;
                all += b[i]->Recorded / 2; File.WriteAllText(beat, loud.ToString()); File.WriteAllText(beat + ".all", all.ToString());
                b[i]->Flags &= ~1u; waveInAddBuffer(h, b[i], heads); i = (i + 1) % b.Length;
            }
            waveInReset(h); waveInClose(h);
            return 0;
        }
    }

    // The camera and microphone lock on real devices, through the real window: Straznik.exe --admintest --part devices --out result.txt
    // Run by hand on a computer with a camera and a microphone. For about three minutes the microphone is muted and questions appear and
    // are answered by themselves. At the end everything goes back to how it was.
    internal static class RealDevices
    {
        private static Checks t; private static string dir; private static MainForm form; private static bool sound, clicking, person;        // person: somebody else answered a question. sound: the microphone really hears something

        public static void Run(Checks checks, string folder, bool onlyOff)
        {
            t = checks; dir = folder;
            if (Devices.Cameras().Count == 0 || MicCover.Count() == 0) { t.Check("devices: a camera and a microphone are connected", false); return; }
            if (new LiveUses().Now(Consent.Active(Consent.Hives(), Consent.Store)).Count + MicCover.Listeners().Count > 0) t.Info("another program is using a device now");
            string mics = MicCover.States(); bool had; using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Straznik")) had = k != null;
            int was = Trust.Get("Sensors", 0);
            try
            {
                string beat;
                using (Process p = Start("before-camera", "eye", out beat)) { t.Check("without the lock a program gets pictures", Until(delegate { return Decoy.Beat(beat) > 0; }, 12000)); Stop(p); }
                using (Process p = Start("before-microphone", "ear-1", out beat))
                {
                    sound = Until(delegate { return Decoy.Beat(beat) > 0; }, 4000); t.Check("without the lock a program may listen", Decoy.Beat(beat + ".all") > 0); Stop(p);
                    if (!sound) t.Info("this microphone gives only silence, even without the lock (a switch on the headset?), so only its state and the questions are tested");
                }
                // Above: without the lock the same program must get something. Otherwise the rest would prove nothing.
                Application.EnableVisualStyles(); L.Load("en");
                form = new MainForm("--sensors"); form.Answered = delegate { if (!clicking) person = true; }; Exception bad = null;
                Thread d = new Thread(delegate()
                {
                    try { if (onlyOff) Off(); else Steps(); } catch (Exception ex) { bad = ex; }
                    finally { form.Invoke((Action)delegate { form.SetSensors(0); form.Close(); }); }
                });
                form.Shown += delegate { d.Start(); };
                Application.Run(form); d.Join(10000);
                if (bad != null) t.Check("devices: exception " + bad, false);
            }
            finally
            {
                Devices.Recover(); MicCover.Recover();
                if (had) Trust.Set("Sensors", was); else Registry.LocalMachine.DeleteSubKeyTree(@"SOFTWARE\Straznik", false);
            }
            t.Check("end: the camera is on and every microphone is as before", !Devices.Cameras().Any(x => Devices.IsOff(x)) && MicCover.States() == mics);
        }

        private static void Steps()
        {
            string beat, beat2; Thread.Sleep(2500);
            t.Check("lock on: every microphone is muted", MicCover.States().Split('\n').All(x => x.EndsWith(" off")));

            using (Process p = Start("camera-yes", "eye", out beat))
            {
                Form q = Asked("camera-yes.exe", 15000); t.Check("camera: Straznik asks", q != null);
                Thread.Sleep(1500); int early = Decoy.Beat(beat);
                t.Check("camera: not a single picture before consent (" + early + "), the program is frozen", early == 0 && Frozen(p.Id));
                Click(q, "Allow this time");
                t.Check("camera: pictures after consent", Until(delegate { return Decoy.Beat(beat) > 5; }, 15000)); t.Info(Row("camera-yes.exe"));
                Stop(p); t.Check("camera: the end is noticed", Until(delegate { return Row("camera-yes.exe").Split('|')[5].Length > 0; }, 20000));
            }
            using (Process p = Start("camera-no", "eye", out beat))
            {
                Form q = Asked("camera-no.exe", 15000); Click(q, "Deny"); Thread.Sleep(3000);
                t.Check("camera: nothing after a refusal (" + Decoy.Beat(beat) + "), the program is no longer frozen", q != null && Decoy.Beat(beat) == 0 && !Frozen(p.Id)); t.Info(Row("camera-no.exe"));
                t.Check("camera: it is on again for others", Until(delegate { return !Devices.Cameras().Any(x => Devices.IsOff(x)); }, 8000)); Stop(p);
            }
            Thread.Sleep(1500);
            using (Process p = Start("camera-no", "eye", out beat))
            {
                Form q = Asked("camera-no.exe", 5000); Thread.Sleep(1500);
                t.Check("camera: a second try within a minute is refused without a question", q == null && Decoy.Beat(beat) == 0 && Row("camera-no.exe").Contains("denied")); Stop(p);
            }
            Until(delegate { return !Devices.Cameras().Any(x => Devices.IsOff(x)); }, 8000); Thread.Sleep(1500);

            Process silent = Start("camera-silence", "eye", out beat2); Form wait = Asked("camera-silence.exe", 15000); DateTime since = DateTime.Now;
            using (Process p = Start("microphone-yes", "ear-1", out beat))
            {
                Form q = Asked("microphone-yes.exe", 15000); t.Check("microphone: Straznik asks", q != null);
                Thread.Sleep(1000); int early = Decoy.Beat(beat), all = Decoy.Beat(beat + ".all"); Thread.Sleep(700);
                t.Check("microphone: only silence before consent, the program is frozen", early == 0 && Frozen(p.Id) && all == Decoy.Beat(beat + ".all")); t.Info("samples of silence before it was frozen: " + all);
                Click(q, "Allow this time");
                t.Check("microphone: " + (sound ? "sound" : "on and heard") + " after consent", Until(delegate { Others("microphone-yes.exe"); return MicCover.States().Contains(" on") && (sound ? Decoy.Beat(beat) > 0 : Decoy.Beat(beat + ".all") > all + 8000); }, 15000)); t.Info(Row("microphone-yes.exe"));
                Stop(p); t.Check("microphone: muted again after the program ends", Until(delegate { return MicCover.States().Split('\n').All(x => x.EndsWith(" off")); }, 25000));
            }
            using (Process p = Start("microphone-no", "ear-1", out beat))
            {
                Form q = Asked("microphone-no.exe", 15000); Click(q, "Deny"); Thread.Sleep(3000);
                t.Check("microphone: only silence after a refusal, the program goes on", q != null && Decoy.Beat(beat) == 0 && !Frozen(p.Id) && MicCover.States().Split('\n').All(x => x.EndsWith(" off"))); t.Info(Row("microphone-no.exe")); Stop(p);
            }
            bool denied = wait != null && Until(delegate { return Row("camera-silence.exe").Contains("denied"); }, 65000); int after = (int)(DateTime.Now - since).TotalSeconds;
            t.Check("no answer: refused by itself after a minute, no picture (" + after + " s" + (person ? ", but somebody at the computer answered a question: run the test again" : "") + ")", denied && !person && after >= 55 && Decoy.Beat(beat2) == 0);
            Stop(silent); silent.Dispose();
            Until(delegate { return !Devices.Cameras().Any(x => Devices.IsOff(x)); }, 8000); Thread.Sleep(1500);

            App();

            Off();
        }

        private static void Off()
        {
            string beat;
            form.Invoke((Action)delegate { form.SetSensors(2); }); Thread.Sleep(1500);
            t.Check("devices off: no camera and no microphone is left", Devices.Cameras().All(x => Devices.IsOff(x)) && MicCover.Count() == 0);
            using (Process p = Start("camera-off", "eye", out beat)) { Thread.Sleep(4000); t.Check("devices off: a program gets nothing", Decoy.Beat(beat) == 0); Stop(p); }
            using (Process p = Start("microphone-off", "ear-1", out beat)) { Thread.Sleep(2500); t.Check("devices off: a program cannot listen", Decoy.Beat(beat + ".all") == 0); Stop(p); }
            form.Invoke((Action)delegate { form.SetSensors(0); }); Thread.Sleep(2500);
            using (Process p = Start("camera-after", "eye", out beat)) { t.Check("lock off: the camera works for everybody again", Until(delegate { return Decoy.Beat(beat) > 0; }, 15000)); Stop(p); }
        }

        // The Camera app from the Store, if it is not open already.
        private static void App()
        {
            if (Process.GetProcessesByName("WindowsCamera").Length > 0) { t.Info("the Camera app is open, so it was not tested"); return; }
            Process.Start(Path.Combine(Sys.WindowsDir, "explorer.exe"), @"shell:AppsFolder\Microsoft.WindowsCamera_8wekyb3d8bbwe!App").Dispose();
            Form q = Asked("WindowsCamera.exe", 25000);
            if (q == null) { t.Check("Camera app: Straznik asks", false); }
            else
            {
                Thread.Sleep(1000); t.Check("Camera app: Straznik asks and freezes it", Process.GetProcessesByName("WindowsCamera").All(p => Frozen(p.Id)));
                Click(q, "Allow this time"); Thread.Sleep(3000); Others("");
                t.Check("Camera app: works after consent", Row("WindowsCamera.exe").Contains("allowed") && !Process.GetProcessesByName("WindowsCamera").Any(p => Frozen(p.Id))); t.Info(Row("WindowsCamera.exe"));
            }
            foreach (Process p in Process.GetProcessesByName("WindowsCamera")) { try { p.Kill(); } catch (InvalidOperationException) { } p.Dispose(); }
            Thread.Sleep(1500);
        }

        // ---- helpers ----
        private static Process Start(string name, string mode, out string beat)
        {
            string exe = Path.Combine(dir, name + ".exe"); beat = Path.Combine(dir, name + "-" + Guid.NewGuid().ToString("N").Substring(0, 6) + ".txt");
            if (!File.Exists(exe)) File.Copy(Process.GetCurrentProcess().MainModule.FileName, exe);
            return Decoy.Start(exe, "-", beat, mode);
        }

        private static void Stop(Process p) { try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (InvalidOperationException) { } }

        private static bool Until(Func<bool> f, int ms) { Stopwatch w = Stopwatch.StartNew(); while (w.ElapsedMilliseconds < ms) { if (f()) return true; Thread.Sleep(50); } return f(); }

        private static bool Frozen(int pid)
        {
            try { using (Process p = Process.GetProcessById(pid)) return p.Threads.Cast<ProcessThread>().All(x => x.ThreadState == System.Diagnostics.ThreadState.Wait && x.WaitReason == ThreadWaitReason.Suspended); }
            catch (ArgumentException) { return false; } catch (InvalidOperationException) { return false; }
        }

        private static List<Form> Questions() { return Application.OpenForms.Cast<Form>().Where(f => f.Text.EndsWith("allow?", StringComparison.Ordinal) && f.Visible).ToList(); }

        private static Form Asked(string program, int ms)
        {
            Form got = null; Until(delegate { form.Invoke((Action)delegate { got = Questions().FirstOrDefault(f => f.Controls.OfType<Label>().Any(l => l.Text.StartsWith(program, StringComparison.OrdinalIgnoreCase))); }); return got != null; }, ms);
            return got;
        }

        private static void Click(Form q, string button)
        {
            if (q == null) return;
            Thread.Sleep(800);                              // a question takes no answer right after it appears
            form.Invoke((Action)delegate { clicking = true; try { Press(q, button); } finally { clicking = false; } });
        }

        private static void Press(Form q, string button)
        {
            foreach (Button b in q.Controls.OfType<Panel>().SelectMany(p => p.Controls.OfType<Button>())) if (b.Text == button) { b.PerformClick(); return; }
        }

        // Some computers pass the sound through a program of their maker. It needs consent too.
        private static void Others(string except)
        {
            List<Form> open = null; form.Invoke((Action)delegate { open = Questions(); });
            foreach (Form q in open)
            {
                string who = ""; form.Invoke((Action)delegate { who = q.Controls.OfType<Label>().Select(l => l.Text).DefaultIfEmpty("").First().Split(' ')[0]; });
                if (who.Length == 0 || who.StartsWith("camera-", StringComparison.Ordinal) || who == except) continue;
                t.Info("also asked about: " + who); Click(q, "Allow this time");
            }
        }

        // The newest line about this program: time | program | device | decision | reaction | end
        private static string Row(string program)
        {
            string s = "|||||"; form.Invoke((Action)delegate { ListViewItem v = form.SensorList.Items.Cast<ListViewItem>().FirstOrDefault(x => x.SubItems[1].Text.Equals(program, StringComparison.OrdinalIgnoreCase)); if (v != null) s = string.Join("|", v.SubItems.Cast<ListViewItem.ListViewSubItem>().Select(x => x.Text).ToArray()); });
            return s;
        }
    }
}
