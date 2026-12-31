using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace Straznik
{
    // Measures instead of protecting: writes down what Straznik would have reported and how much it costs to run. Never blocks anything.
    // Used by tools/apps.ps1, which starts ordinary apps to count false alarms.
    internal static class Recorder
    {
        public static int Run(string outFile, string stopFile, int seconds)
        {
            if (outFile == null || !Sys.IsAdmin()) return 1;
            object gate = new object();
            using (StreamWriter w = new StreamWriter(outFile, false, new UTF8Encoding(false)))
            using (StreamWriter load = new StreamWriter(outFile + ".load", false, new UTF8Encoding(false)))
            using (GuardSession g = new GuardSession("StraznikRecord", delegate { return false; }, delegate(Incident i)
            {
                lock (gate)
                {
                    w.WriteLine(string.Join("\t", new string[] { i.When.ToString("HH:mm:ss"), Reaction.Freezes(i, Reaction.Observe) ? "FREEZE-FIRST-WEEK" : i.Risk == Risk.Block ? "FREEZE" : "warning", i.Score.ToString(), i.Program.Path, i.Program.Signature,
                        i.Sent.ToString(), string.Join(" | ", i.Reasons.Select(r => r.Points + " " + r.Text).ToArray()), string.Join(" | ", i.Files.Take(3).ToArray()) }).Replace("\r", " ").Replace("\n", " "));
                    w.Flush();
                }
            }))
            {
                g.Start();
                Process me = Process.GetCurrentProcess(); Stopwatch s = Stopwatch.StartNew(); double before = me.TotalProcessorTime.TotalMilliseconds, at = 0;
                load.WriteLine("time\tcpu percent of one core\tmemory MB\tevents\tlost");
                while (s.Elapsed.TotalSeconds < seconds && (stopFile == null || !File.Exists(stopFile)))
                {
                    Thread.Sleep(1000); me.Refresh();
                    double cpu = me.TotalProcessorTime.TotalMilliseconds, now = s.Elapsed.TotalMilliseconds;
                    load.WriteLine(DateTime.Now.ToString("HH:mm:ss") + "\t" + ((cpu - before) * 100 / (now - at)).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "\t" + me.WorkingSet64 / 1048576 + "\t" + g.Events + "\t" + g.Lost);
                    load.Flush(); before = cpu; at = now;
                }
                lock (gate) w.WriteLine("# " + g.Diagnostics + ", events: " + g.Events + ", lost: " + g.Lost);
            }
            return 0;
        }
    }
}
