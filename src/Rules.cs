using System;
using System.Collections.Generic;
using System.Text;

namespace Straznik
{
    // Rodzaje danych, po które sięgają moduły "sprawdzające urządzenie".
    public enum Cat { Komputer, Tpm, Ochrona, Maszyna, Siec, Wejscie, Praca, Modul, Skrypt }

    public sealed class Rule
    {
        public readonly string Text;
        public readonly Cat Cat;
        // Slaby = występuje w zwykłych programach (np. w każdym Electronie), więc nie liczy się do oceny.
        public readonly bool Slaby;
        public Rule(string text, Cat cat, bool slaby) { Text = text; Cat = cat; Slaby = slaby; }
    }

    public static class Rules
    {
        public static readonly Rule[] Strings = new Rule[]
        {
            new Rule("MachineGuid", Cat.Komputer, false),
            new Rule("DigitalProductId", Cat.Komputer, false),
            new Rule("HwProfileGuid", Cat.Komputer, false),
            new Rule("Win32_ComputerSystemProduct", Cat.Komputer, false),
            new Rule("Win32_BaseBoard", Cat.Komputer, false),
            new Rule("Win32_BIOS", Cat.Komputer, false),
            new Rule("Win32_PhysicalMedia", Cat.Komputer, false),
            new Rule("Win32_DiskDrive", Cat.Komputer, false),
            new Rule("GetSystemFirmwareTable", Cat.Komputer, true),

            new Rule("Tbsi_Context_Create", Cat.Tpm, false),
            new Rule("Tbsip_Submit_Command", Cat.Tpm, false),
            new Rule("PCP_EKPUB", Cat.Tpm, false),
            new Rule("PCP_RSA_EKPUB", Cat.Tpm, false),
            new Rule("Win32_Tpm", Cat.Tpm, false),
            new Rule("Microsoft Platform Crypto Provider", Cat.Tpm, true),

            new Rule("SecurityCenter2", Cat.Ochrona, false),
            new Rule("AntiVirusProduct", Cat.Ochrona, false),
            new Rule("MSFT_MpComputerStatus", Cat.Ochrona, false),
            new Rule("Win32_EncryptableVolume", Cat.Ochrona, false),
            new Rule("UEFISecureBootEnabled", Cat.Ochrona, false),

            new Rule("SbieDll.dll", Cat.Maszyna, false),
            new Rule("frida-agent", Cat.Maszyna, false),
            new Rule("frida-server", Cat.Maszyna, false),
            new Rule("frida-gadget", Cat.Maszyna, false),
            new Rule("VBoxGuest", Cat.Maszyna, false),
            new Rule("VBoxService", Cat.Maszyna, false),
            new Rule("vmtoolsd", Cat.Maszyna, false),
            new Rule("qemu-ga", Cat.Maszyna, false),
            new Rule("x64dbg", Cat.Maszyna, false),

            new Rule("GetExtendedTcpTable", Cat.Siec, false),
            new Rule("GetAdaptersAddresses", Cat.Siec, true),

            new Rule("GetAsyncKeyState", Cat.Wejscie, true),
            new Rule("RegisterRawInputDevices", Cat.Wejscie, true),
            new Rule("SetWindowsHookEx", Cat.Wejscie, true),
            new Rule("GetLastInputInfo", Cat.Wejscie, true),

            new Rule("NetGetAadJoinInformation", Cat.Praca, false),
            new Rule("IsDeviceRegisteredWithManagement", Cat.Praca, false),

            new Rule("umber-finch", Cat.Modul, false),
            new Rule("umber_finch", Cat.Modul, false),
            new Rule("umberFinch", Cat.Modul, false),
            new Rule("device_check_token", Cat.Modul, false),

            // Usługi antyfraudowe, które rozpoznają urządzenie po cechach przeglądarki.
            new Rule("siftBeaconKey", Cat.Skrypt, false),
            new Rule("hexagon-analytics.com", Cat.Skrypt, false),
            new Rule("cdn.sift.com", Cat.Skrypt, false),
            new Rule("fpnpmcdn.net", Cat.Skrypt, false),
            new Rule("online-metrix.net", Cat.Skrypt, false),
            new Rule("captcha-delivery.com", Cat.Skrypt, false),
            new Rule("px-cloud.net", Cat.Skrypt, false),
        };

        // Wartości rejestru, których odczyt widać w podglądzie na żywo.
        public static readonly Dictionary<string, Cat> LiveValues = new Dictionary<string, Cat>(StringComparer.OrdinalIgnoreCase)
        {
            { "MachineGuid", Cat.Komputer },
            { "DigitalProductId", Cat.Komputer },
            { "DigitalProductId4", Cat.Komputer },
            { "HwProfileGuid", Cat.Komputer },
            { "ComputerHardwareId", Cat.Komputer },
            { "BaseBoardProduct", Cat.Komputer },
            { "BaseBoardManufacturer", Cat.Komputer },
            { "SystemProductName", Cat.Komputer },
            { "SystemManufacturer", Cat.Komputer },
            { "SystemBiosVersion", Cat.Komputer },
            { "BIOSVersion", Cat.Komputer },
            { "UEFISecureBootEnabled", Cat.Ochrona },
        };

        // Klasy WMI, o które pytają moduły sprawdzające urządzenie.
        public static readonly KeyValuePair<string, Cat>[] LiveWmi = new KeyValuePair<string, Cat>[]
        {
            new KeyValuePair<string, Cat>("Win32_ComputerSystemProduct", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_BaseBoard", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_BIOS", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_PhysicalMedia", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_DiskDrive", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_Processor", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_VideoController", Cat.Komputer),
            new KeyValuePair<string, Cat>("Win32_Tpm", Cat.Tpm),
            new KeyValuePair<string, Cat>("AntiVirusProduct", Cat.Ochrona),
            new KeyValuePair<string, Cat>("MSFT_MpComputerStatus", Cat.Ochrona),
            new KeyValuePair<string, Cat>("Win32_EncryptableVolume", Cat.Ochrona),
            new KeyValuePair<string, Cat>("Win32_NetworkAdapterConfiguration", Cat.Siec),
        };

        public static string Nazwa(Cat c)
        {
            switch (c)
            {
                case Cat.Komputer: return "identyfikatory komputera i sprzętu";
                case Cat.Tpm: return "klucze układu TPM";
                case Cat.Ochrona: return "stan antywirusa i szyfrowania";
                case Cat.Maszyna: return "wykrywanie maszyn wirtualnych i narzędzi analizy";
                case Cat.Siec: return "lista połączeń i portów";
                case Cat.Wejscie: return "aktywność klawiatury i myszy";
                case Cat.Skrypt: return "usługa antyfraudowa rozpoznająca przeglądarkę";
                case Cat.Praca: return "czy komputer należy do firmy lub szkoły";
                default: return "znany moduł sprawdzania urządzenia";
            }
        }
    }

    // Szuka wielu napisów naraz (Aho-Corasick), bez rozróżniania wielkości liter, w ASCII i UTF-16.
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

        // Zwraca stan, z którym należy podać następny kawałek pliku.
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
