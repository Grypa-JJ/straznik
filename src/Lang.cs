using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Straznik
{
    // Texts are written in English in the code. lang/pl.txt holds the optional Polish translation.
    public static class L
    {
        private static Dictionary<string, string> map = new Dictionary<string, string>();
        public static string Current = "en";

        private static string FileName { get { return Path.Combine(Store.Dir, "language.txt"); } }

        // Until you choose one in Settings: the language of Windows if there is a translation, otherwise English.
        public static void LoadSaved()
        {
            try { Load(File.Exists(FileName) ? File.ReadAllText(FileName).Trim() : CultureInfo.CurrentUICulture.TwoLetterISOLanguageName); } catch (IOException) { }
        }

        public static void Save(string lang) { Directory.CreateDirectory(Store.Dir); File.WriteAllText(FileName, lang); }

        public static void Load(string lang)
        {
            Dictionary<string, string> m = new Dictionary<string, string>();
            if (lang == "pl")
                using (Stream s = typeof(L).Assembly.GetManifestResourceStream("pl.txt"))
                using (StreamReader r = new StreamReader(s, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        int i = line.IndexOf(" => ", StringComparison.Ordinal);
                        if (i > 0 && line[0] != '#') m[line.Substring(0, i).Replace("\\n", "\n")] = line.Substring(i + 4).Replace("\\n", "\n");
                    }
                }
            map = m; Current = lang == "pl" ? "pl" : "en";
        }

        public static Dictionary<string, string> All { get { return map; } }

        // Marks a text that is translated later, where it is shown. tools/check_lang.py looks for it.
        public static string N(string text) { return text; }

        public static string T(string s)
        {
            string r;
            return (map.TryGetValue(s, out r) ? r : s).Replace("\n", "\r\n");
        }

        public static string F(string format, params object[] a) { return string.Format(CultureInfo.InvariantCulture, T(format), a); }
    }
}
