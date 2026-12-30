using System;
using System.Collections.Generic;
using System.Text;

namespace Straznik
{
    // Kinds of data that "device inspection" modules reach for.
    public enum Cat { Machine, Tpm, Security, Analysis, Network, Input, Managed, KnownModule, AntiFraud }

    public sealed class Rule
    {
        public readonly string Text;
        public readonly Cat Cat;
        // Weak = also found in ordinary programs (every Electron app, for example), so it does not affect the rating.
        public readonly bool Weak;
        public Rule(string text, Cat cat, bool weak) { Text = text; Cat = cat; Weak = weak; }
    }

    public static class Rules
    {
        public static readonly Rule[] Strings = new Rule[]
        {
            new Rule("MachineGuid", Cat.Machine, false),
            new Rule("DigitalProductId", Cat.Machine, false),
            new Rule("HwProfileGuid", Cat.Machine, false),
            new Rule("Win32_ComputerSystemProduct", Cat.Machine, false),
            new Rule("Win32_BaseBoard", Cat.Machine, false),
            new Rule("Win32_BIOS", Cat.Machine, false),
            new Rule("Win32_PhysicalMedia", Cat.Machine, false),
            new Rule("Win32_DiskDrive", Cat.Machine, false),
            new Rule("GetSystemFirmwareTable", Cat.Machine, true),

            new Rule("Tbsi_Context_Create", Cat.Tpm, false),
            new Rule("Tbsip_Submit_Command", Cat.Tpm, false),
            new Rule("PCP_EKPUB", Cat.Tpm, false),
            new Rule("PCP_RSA_EKPUB", Cat.Tpm, false),
            new Rule("Win32_Tpm", Cat.Tpm, false),
            new Rule("Microsoft Platform Crypto Provider", Cat.Tpm, true),

            new Rule("SecurityCenter2", Cat.Security, false),
            new Rule("AntiVirusProduct", Cat.Security, false),
            new Rule("MSFT_MpComputerStatus", Cat.Security, false),
            new Rule("Win32_EncryptableVolume", Cat.Security, false),
            new Rule("UEFISecureBootEnabled", Cat.Security, false),

            new Rule("SbieDll.dll", Cat.Analysis, false),
            new Rule("frida-agent", Cat.Analysis, false),
            new Rule("frida-server", Cat.Analysis, false),
            new Rule("frida-gadget", Cat.Analysis, false),
            new Rule("VBoxGuest", Cat.Analysis, false),
            new Rule("VBoxService", Cat.Analysis, false),
            new Rule("vmtoolsd", Cat.Analysis, false),
            new Rule("qemu-ga", Cat.Analysis, false),
            new Rule("x64dbg", Cat.Analysis, false),

            new Rule("GetExtendedTcpTable", Cat.Network, false),
            new Rule("GetAdaptersAddresses", Cat.Network, true),

            new Rule("GetAsyncKeyState", Cat.Input, true),
            new Rule("RegisterRawInputDevices", Cat.Input, true),
            new Rule("SetWindowsHookEx", Cat.Input, true),
            new Rule("GetLastInputInfo", Cat.Input, true),

            new Rule("NetGetAadJoinInformation", Cat.Managed, false),
            new Rule("IsDeviceRegisteredWithManagement", Cat.Managed, false),

            new Rule("umber-finch", Cat.KnownModule, false),
            new Rule("umber_finch", Cat.KnownModule, false),
            new Rule("umberFinch", Cat.KnownModule, false),
            new Rule("device_check_token", Cat.KnownModule, false),

            // Anti-fraud services that recognise a device by its browser traits.
            new Rule("siftBeaconKey", Cat.AntiFraud, false),
            new Rule("hexagon-analytics.com", Cat.AntiFraud, false),
            new Rule("cdn.sift.com", Cat.AntiFraud, false),
            new Rule("fpnpmcdn.net", Cat.AntiFraud, false),
            new Rule("online-metrix.net", Cat.AntiFraud, false),
            new Rule("captcha-delivery.com", Cat.AntiFraud, false),
            new Rule("px-cloud.net", Cat.AntiFraud, false),
        };

        // Registry values whose reads show up in the live view.
        public static readonly Dictionary<string, Cat> LiveValues = new Dictionary<string, Cat>(StringComparer.OrdinalIgnoreCase)
        {
            { "MachineGuid", Cat.Machine },
            { "DigitalProductId", Cat.Machine },
            { "DigitalProductId4", Cat.Machine },
            { "HwProfileGuid", Cat.Machine },
            { "ComputerHardwareId", Cat.Machine },
            { "BaseBoardProduct", Cat.Machine },
            { "BaseBoardManufacturer", Cat.Machine },
            { "SystemProductName", Cat.Machine },
            { "SystemManufacturer", Cat.Machine },
            { "SystemBiosVersion", Cat.Machine },
            { "BIOSVersion", Cat.Machine },
            { "UEFISecureBootEnabled", Cat.Security },
        };

        // WMI classes that device inspection modules ask about.
        public static readonly KeyValuePair<string, Cat>[] LiveWmi = new KeyValuePair<string, Cat>[]
        {
            new KeyValuePair<string, Cat>("Win32_ComputerSystemProduct", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_BaseBoard", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_BIOS", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_PhysicalMedia", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_DiskDrive", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_Processor", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_VideoController", Cat.Machine),
            new KeyValuePair<string, Cat>("Win32_Tpm", Cat.Tpm),
            new KeyValuePair<string, Cat>("AntiVirusProduct", Cat.Security),
            new KeyValuePair<string, Cat>("MSFT_MpComputerStatus", Cat.Security),
            new KeyValuePair<string, Cat>("Win32_EncryptableVolume", Cat.Security),
            new KeyValuePair<string, Cat>("Win32_NetworkAdapterConfiguration", Cat.Network),
        };

        public static string Describe(Cat c)
        {
            switch (c)
            {
                case Cat.Machine: return L.T("machine and hardware identifiers");
                case Cat.Tpm: return L.T("TPM chip keys");
                case Cat.Security: return L.T("antivirus and encryption status");
                case Cat.Analysis: return L.T("detection of virtual machines and analysis tools");
                case Cat.Network: return L.T("list of connections and ports");
                case Cat.Input: return L.T("keyboard and mouse activity");
                case Cat.AntiFraud: return L.T("anti-fraud service that recognises the browser");
                case Cat.Managed: return L.T("whether the computer belongs to a company or school");
                default: return L.T("known device inspection module");
            }
        }
    }

    // Searches for many strings at once (Aho-Corasick), case-insensitive, in ASCII and UTF-16.
    public sealed class Matcher
    {
        private readonly int[] next;
        private readonly int[][] outs;
        private static readonly byte[] Low = MakeLow();

        private static byte[] MakeLow()
        {
            byte[] t = new byte[256];
            for (int i = 0; i < 256; i++) t[i] = (byte)((i >= 'A' && i <= 'Z') ? i + 32 : i);
            return t;
        }

        public Matcher(IList<string> patterns)
        {
            List<int[]> trie = new List<int[]>();
            List<List<int>> o = new List<List<int>>();
            trie.Add(NewNode()); o.Add(new List<int>());
            for (int i = 0; i < patterns.Count; i++)
            {
                string p = patterns[i].ToLowerInvariant();
                Insert(trie, o, Encoding.ASCII.GetBytes(p), i);
                Insert(trie, o, Encoding.Unicode.GetBytes(p), i);
            }
            int[] fail = new int[trie.Count];
            Queue<int> q = new Queue<int>();
            for (int c = 0; c < 256; c++)
            {
                int s = trie[0][c];
                if (s < 0) trie[0][c] = 0; else { fail[s] = 0; q.Enqueue(s); }
            }
            while (q.Count > 0)
            {
                int s = q.Dequeue();
                o[s].AddRange(o[fail[s]]);
                for (int c = 0; c < 256; c++)
                {
                    int t = trie[s][c];
                    if (t < 0) trie[s][c] = trie[fail[s]][c];
                    else { fail[t] = trie[fail[s]][c]; q.Enqueue(t); }
                }
            }
            next = new int[trie.Count * 256];
            outs = new int[trie.Count][];
            for (int s = 0; s < trie.Count; s++)
            {
                Array.Copy(trie[s], 0, next, s * 256, 256);
                outs[s] = o[s].Count == 0 ? null : o[s].ToArray();
            }
        }

        private static int[] NewNode()
        {
            int[] n = new int[256];
            for (int i = 0; i < 256; i++) n[i] = -1;
            return n;
        }

        private static void Insert(List<int[]> trie, List<List<int>> o, byte[] p, int id)
        {
            int s = 0;
            foreach (byte b in p)
            {
                if (trie[s][b] < 0) { trie[s][b] = trie.Count; trie.Add(NewNode()); o.Add(new List<int>()); }
                s = trie[s][b];
            }
            o[s].Add(id);
        }

        // Returns the state to pass in with the next chunk of the file.
        public int Feed(int state, byte[] buf, int count, bool[] hits)
        {
            int[] nx = next; byte[] low = Low; int[][] ou = outs;
            for (int i = 0; i < count; i++)
            {
                state = nx[(state << 8) + low[buf[i]]];
                int[] m = ou[state];
                if (m != null) for (int k = 0; k < m.Length; k++) hits[m[k]] = true;
            }
            return state;
        }
    }
}
