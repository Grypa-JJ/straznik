using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Straznik
{
    public enum Level { Green, Yellow, Red }

    public sealed class FileInfoHit
    {
        public string Rel;
        public long Size;
        public string Sha = "";
        public List<string> Hits = new List<string>();      // matched rule strings
        public List<string> Opaque = new List<string>();    // unreadable (encrypted) files: this one or inside app.asar
    }

    public sealed class ScanResult
    {
        public string Key, Name, Root;
        public DateTime When;
        public Level Level;
        public List<FileInfoHit> Files = new List<FileInfoHit>();
        public List<string> Reasons = new List<string>();
        public List<string> Changes = new List<string>();
        public int Unreadable;
        public bool Truncated;
        public bool HadPrevious;
    }

    public static class Scanner
    {
        private const int MaxFiles = 20000;
        private const long MaxFileSize = 1024L * 1024 * 1024;
        private const int MinOpaque = 16 * 1024;

        private static readonly Matcher M = new Matcher(Rules.Strings.Select(r => r.Text).ToList());
        private static readonly Dictionary<string, Rule> ByText =
            Rules.Strings.ToDictionary(r => r.Text, r => r, StringComparer.Ordinal);

        private static readonly HashSet<string> CodeExt = Set(
            ".exe .dll .node .bin .wasm .asar .js .mjs .cjs .jsc .dat .sys .ocx .cpl .ps1 .bat .cmd .vbs .py .pyc .jar .so");
        // Files that are compressed or plain text by nature; their "randomness" means nothing.
        private static readonly HashSet<string> SkipEntropyExt = Set(
            ".exe .dll .node .sys .asar .js .mjs .cjs .json .css .html .htm .map .svg .txt .md .xml .png .jpg .jpeg .gif .webp .avif .ico " +
            ".mp3 .mp4 .m4a .ogg .opus .wav .webm .mkv .woff .woff2 .ttf .otf .zip .7z .rar .gz .br .zst .xz .cab .msi .msix .appx .nupkg " +
            ".pak .pdf .p7x .p7s .cat .onnx .gguf .safetensors .tflite .traineddata .jar .apk .crx .pyc .pyd .lnk .db .sqlite");

        private static HashSet<string> Set(string s)
        {
            return new HashSet<string>(s.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.OrdinalIgnoreCase);
        }

        public static ScanResult Scan(string key, string name, string root, Action<int, int> progress, CancellationToken ct)
        {
            ScanResult r = new ScanResult();
            r.Key = key; r.Name = name; r.Root = root; r.When = DateTime.Now;
            List<string> files = List(root, r);
            int done = 0;
            object gate = new object();
            ParallelOptions po = new ParallelOptions();
            // Half the cores, at most 4: a scan must not slow the computer down.
            po.MaxDegreeOfParallelism = Math.Max(1, Math.Min(4, Environment.ProcessorCount / 2));
            po.CancellationToken = ct;
            Parallel.ForEach(files, po, delegate(string f)
            {
                FileInfoHit h = null;
                try { h = ScanFile(f, f.Substring(root.TrimEnd('\\').Length + 1)); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                lock (gate)
                {
                    if (h == null) r.Unreadable++; else r.Files.Add(h);
                    done++;
                    if (progress != null && (done % 20 == 0 || done == files.Count)) progress(done, files.Count);
                }
            });
            r.Files.Sort(delegate(FileInfoHit a, FileInfoHit b) { return string.CompareOrdinal(a.Rel, b.Rel); });
            return r;
        }

        private static List<string> List(string root, ScanResult r)
        {
            List<string> res = new List<string>();
            Stack<string> st = new Stack<string>();
            st.Push(root);
            while (st.Count > 0)
            {
                string d = st.Pop();
                try
                {
                    foreach (string f in Directory.GetFiles(d))
                    {
                        if (res.Count >= MaxFiles) { r.Truncated = true; return res; }
                        res.Add(f);
                    }
                    foreach (string s in Directory.GetDirectories(d))
                        if ((File.GetAttributes(s) & FileAttributes.ReparsePoint) == 0) st.Push(s);
                }
                catch (IOException) { r.Unreadable++; }
                catch (UnauthorizedAccessException) { r.Unreadable++; }
            }
            return res;
        }

        private static FileInfoHit ScanFile(string path, string rel)
        {
            FileInfoHit h = new FileInfoHit();
            h.Rel = rel;
            string ext = Path.GetExtension(path);
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                h.Size = fs.Length;
                if (fs.Length > MaxFileSize) { h.Hits.Add("(file too large, skipped)"); return h; }
                bool code = ext.Length == 0 || CodeExt.Contains(ext);
                bool entropy = !SkipEntropyExt.Contains(ext) && fs.Length >= MinOpaque;
                bool[] hits = new bool[Rules.Strings.Length];
                long[] hist = new long[256];
                byte[] head = null;
                byte[] buf = new byte[1 << 20];
                int state = 0, n;
                using (SHA256 sha = new SHA256Cng())
                {
                    while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                    {
                        if (head == null) { head = new byte[Math.Min(16, n)]; Array.Copy(buf, head, head.Length); }
                        sha.TransformBlock(buf, 0, n, null, 0);
                        if (code) state = M.Feed(state, buf, n, hits);
                        if (entropy) for (int i = 0; i < n; i++) hist[buf[i]]++;
                    }
                    sha.TransformFinalBlock(new byte[0], 0, 0);
                    h.Sha = BitConverter.ToString(sha.Hash).Replace("-", "");
                }
                for (int i = 0; i < hits.Length; i++) if (hits[i]) h.Hits.Add(Rules.Strings[i].Text);
                if (entropy && LooksEncrypted(hist, h.Size, head)) h.Opaque.Add(rel);
                if (rel.IndexOf("umber-finch", StringComparison.OrdinalIgnoreCase) >= 0 && !h.Hits.Contains("umber-finch")) h.Hits.Add("umber-finch");
                if (ext.Equals(".asar", StringComparison.OrdinalIgnoreCase)) ScanAsar(fs, rel, h, buf);
            }
            return h;
        }

        // Encrypted data looks random: every byte value is equally common.
        // A chi-squared test tells it apart from merely compressed data, whose distribution is uneven.
        public static bool LooksEncrypted(long[] hist, long total, byte[] head)
        {
            if (total < MinOpaque || KnownFormat(head)) return false;
            double exp = total / 256.0, chi = 0;
            for (int i = 0; i < 256; i++) { double d = hist[i] - exp; chi += d * d / exp; }
            return chi < 400;   // about 255 for random data, standard deviation about 23
        }

        private static bool KnownFormat(byte[] h)
        {
            if (h == null || h.Length < 8) return false;
            string a = Encoding.GetEncoding(28591).GetString(h);
            string[] magic = { "PK\x03\x04", "7z\xBC\xAF", "Rar!", "\x1F\x8B", "\x28\xB5\x2F\xFD", "\xFD" + "7zXZ", "BZh", "\x89PNG", "\xFF\xD8\xFF",
                "GIF8", "RIFF", "OggS", "ID3", "wOF2", "wOFF", "%PDF", "MSCF", "MZ", "fLaC", "\x1A\x45\xDF\xA3", "\x04\x22\x4D\x18", "SQLite" };
            foreach (string m in magic) if (a.StartsWith(m, StringComparison.Ordinal)) return true;
            return a.Substring(4).StartsWith("ftyp", StringComparison.Ordinal);
        }

        // Electron apps pack their code into app.asar; an encrypted file could hide inside.
        private static void ScanAsar(FileStream fs, string rel, FileInfoHit h, byte[] buf)
        {
            fs.Position = 0;
            BinaryReader br = new BinaryReader(fs);
            if (fs.Length < 16 || br.ReadUInt32() != 4) return;
            long headerSize = br.ReadUInt32();
            br.ReadUInt32();
            int jsonLen = br.ReadInt32();
            if (jsonLen <= 0 || jsonLen > headerSize || 16L + jsonLen > fs.Length) return;
            string json = Encoding.UTF8.GetString(br.ReadBytes(jsonLen));
            JavaScriptSerializer js = new JavaScriptSerializer();
            js.MaxJsonLength = int.MaxValue; js.RecursionLimit = 500;
            Dictionary<string, object> rootNode;
            try { rootNode = js.DeserializeObject(json) as Dictionary<string, object>; }
            catch (ArgumentException) { return; }
            catch (InvalidOperationException) { return; }
            if (rootNode != null) WalkAsar(rootNode, "", 8 + headerSize, fs, rel, h, buf);
        }

        private static void WalkAsar(Dictionary<string, object> node, string prefix, long dataStart, FileStream fs, string rel, FileInfoHit h, byte[] buf)
        {
            object fo;
            if (!node.TryGetValue("files", out fo)) return;
            Dictionary<string, object> files = fo as Dictionary<string, object>;
            if (files == null) return;
            foreach (KeyValuePair<string, object> kv in files)
            {
                Dictionary<string, object> e = kv.Value as Dictionary<string, object>;
                if (e == null) continue;
                string name = prefix + kv.Key;
                if (e.ContainsKey("files")) { WalkAsar(e, name + "/", dataStart, fs, rel, h, buf); continue; }
                if (name.IndexOf("umber-finch", StringComparison.OrdinalIgnoreCase) >= 0 && !h.Hits.Contains("umber-finch")) h.Hits.Add("umber-finch");
                object so, oo;
                if (!e.TryGetValue("size", out so) || !e.TryGetValue("offset", out oo)) continue;
                long size = Convert.ToInt64(so, CultureInfo.InvariantCulture), off;
                if (!long.TryParse(Convert.ToString(oo, CultureInfo.InvariantCulture), out off)) continue;
                if (size < MinOpaque || SkipEntropyExt.Contains(Path.GetExtension(kv.Key.Replace(':', '_')))) continue;
                if (dataStart + off + size > fs.Length) continue;
                fs.Position = dataStart + off;
                long[] hist = new long[256]; byte[] head = null; long left = size; int n;
                while (left > 0 && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0)
                {
                    if (head == null) { head = new byte[Math.Min(16, n)]; Array.Copy(buf, head, head.Length); }
                    for (int i = 0; i < n; i++) hist[buf[i]]++;
                    left -= n;
                }
                if (LooksEncrypted(hist, size, head)) h.Opaque.Add(rel + " > " + name);
            }
        }

        public static HashSet<Cat> StrongCats(FileInfoHit f)
        {
            HashSet<Cat> s = new HashSet<Cat>();
            foreach (string t in f.Hits) { Rule r; if (ByText.TryGetValue(t, out r) && !r.Weak) s.Add(r.Cat); }
            return s;
        }

        public static void Evaluate(ScanResult r, ScanResult prev)
        {
            r.Reasons.Clear(); r.Changes.Clear();
            List<string> opaque = new List<string>();
            List<FileInfoHit> wide = new List<FileInfoHit>();
            List<FileInfoHit> known = new List<FileInfoHit>();
            List<string> fraud = new List<string>();
            foreach (FileInfoHit f in r.Files)
            {
                HashSet<Cat> c = StrongCats(f);
                if (c.Contains(Cat.KnownModule)) known.Add(f);
                c.Remove(Cat.KnownModule);
                if (c.Remove(Cat.AntiFraud))
                    fraud.Add(f.Rel + " (" + string.Join(", ", f.Hits.Where(t => ByText.ContainsKey(t) && ByText[t].Cat == Cat.AntiFraud).ToArray()) + ")");
                opaque.AddRange(f.Opaque);
                if (c.Count >= 3) wide.Add(f);
            }
            if (known.Count > 0)
                r.Reasons.Add(L.F("Found traces of a known device inspection module: {0}.", Join(known.Select(f => f.Rel))));
            if (opaque.Count > 0)
                r.Reasons.Add(L.F("Encrypted files whose contents cannot be checked: {0}.", Join(opaque)));
            if (fraud.Count > 0)
                r.Reasons.Add(L.F("Contains settings or addresses of an anti-fraud service that recognises a device by its browser traits: {0}. The scan cannot tell whether it is turned on or what it sends.", Join(fraud)));
            foreach (FileInfoHit f in wide)
                r.Reasons.Add(L.F("The file {0} is able to read many kinds of data about the computer: {1}.", f.Rel,
                    string.Join(", ", StrongCats(f).Where(c => c != Cat.KnownModule && c != Cat.AntiFraud).Select(c => Rules.Describe(c)).ToArray())));

            if (known.Count > 0 || (opaque.Count > 0 && wide.Count > 0)) r.Level = Level.Red;
            else if (opaque.Count > 0 || wide.Count > 0 || fraud.Count > 0) r.Level = Level.Yellow;
            else r.Level = Level.Green;

            if (prev == null) return;
            r.HadPrevious = true;
            Dictionary<string, FileInfoHit> old = new Dictionary<string, FileInfoHit>(StringComparer.OrdinalIgnoreCase);
            foreach (FileInfoHit f in prev.Files) old[f.Rel] = f;
            foreach (FileInfoHit f in r.Files)
            {
                FileInfoHit o; old.TryGetValue(f.Rel, out o);
                if (o != null && o.Sha == f.Sha) continue;
                foreach (string p in f.Opaque) if (o == null || !o.Opaque.Contains(p)) r.Changes.Add(L.F("New encrypted file: {0}", p));
                HashSet<Cat> now = StrongCats(f);
                if (o != null) now.ExceptWith(StrongCats(o));
                if (now.Count > 0)
                    r.Changes.Add(L.F(o == null ? "New file {0} reaches for: {1}" : "Changed file {0} reaches for: {1}", f.Rel, string.Join(", ", now.Select(c => Rules.Describe(c)).ToArray())));
            }
        }

        private static string Join(IEnumerable<string> items)
        {
            List<string> l = items.Distinct().ToList();
            string s = string.Join(", ", l.Take(6).ToArray());
            return l.Count > 6 ? s + " " + L.F("and {0} more", l.Count - 6) : s;
        }

        public static string Report(ScanResult r)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine(r.Name);
            b.AppendLine(LevelText(r.Level));
            b.AppendLine();
            if (r.Reasons.Count == 0) b.AppendLine(L.T("No encrypted modules or files that collect many kinds of computer data were found."));
            foreach (string s in r.Reasons) b.AppendLine("• " + s);
            if (r.Level == Level.Yellow)
                b.AppendLine(L.T("Yellow does not mean danger. Browsers (Chrome, Edge) and enterprise software contain such code for normal reasons."));
            if (r.HadPrevious)
            {
                b.AppendLine();
                b.AppendLine(r.Changes.Count == 0 ? L.T("Nothing suspicious was added since the previous scan.") : L.T("Changes since the previous scan:"));
                foreach (string s in r.Changes.Take(30)) b.AppendLine("• " + s);
            }
            b.AppendLine();
            b.AppendLine(L.T("Details (a name being present does not mean the program uses it):"));
            foreach (FileInfoHit f in r.Files.Where(x => x.Hits.Count > 0).OrderByDescending(x => StrongCats(x).Count).Take(40))
                b.AppendLine("  " + f.Rel + ": " + string.Join(", ", f.Hits.ToArray()));
            b.AppendLine();
            b.AppendLine(L.F("Folder: {0}", r.Root));
            b.AppendLine(L.F("Files checked: {0}, no access: {1}.", r.Files.Count, r.Unreadable) + (r.Truncated ? " " + L.F("The folder is very large, only the first {0} files were checked.", MaxFiles) : ""));
            b.AppendLine(L.F("Scanned: {0}", r.When.ToString("yyyy-MM-dd HH:mm")));
            return b.ToString();
        }

        public static string LevelText(Level l)
        {
            return l == Level.Red ? L.T("RED: looks like a device inspection module")
                 : l == Level.Yellow ? L.T("YELLOW: worth a look") : L.T("GREEN: nothing suspicious");
        }
    }

    // The last scan result on disk, so that after an app update we can show what was added.
    public static class Store
    {
        public static string Dir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "data");

        private static string PathFor(string key)
        {
            StringBuilder b = new StringBuilder();
            foreach (char c in key) b.Append(char.IsLetterOrDigit(c) || c == '-' || c == '.' ? c : '_');
            string s = b.ToString();
            using (SHA256 sha = new SHA256Cng())
            {
                string id = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(key)), 0, 4).Replace("-", "");
                return Path.Combine(Dir, (s.Length > 60 ? s.Substring(s.Length - 60) : s) + "_" + id + ".tsv");
            }
        }

        public static void Save(ScanResult r)
        {
            Directory.CreateDirectory(Dir);
            StringBuilder b = new StringBuilder();
            b.Append(r.Key).Append('\t').Append(r.Name).Append('\t').Append(r.Root).Append('\t')
             .Append(r.When.ToString("o", CultureInfo.InvariantCulture)).Append('\t').Append((int)r.Level).Append('\n');
            foreach (FileInfoHit f in r.Files)
                b.Append(f.Rel).Append('\t').Append(f.Size).Append('\t').Append(f.Sha).Append('\t')
                 .Append(string.Join("|", f.Hits.ToArray())).Append('\t').Append(string.Join("|", f.Opaque.ToArray())).Append('\n');
            string p = PathFor(r.Key), tmp = p + ".tmp";
            File.WriteAllText(tmp, b.ToString(), new UTF8Encoding(false));
            if (File.Exists(p)) File.Replace(tmp, p, null); else File.Move(tmp, p);
        }

        public static ScanResult Load(string key)
        {
            string p = PathFor(key);
            if (!File.Exists(p)) return null;
            string[] lines = File.ReadAllText(p, Encoding.UTF8).Split('\n');
            string[] h = lines[0].Split('\t');
            if (h.Length < 5) return null;
            ScanResult r = new ScanResult();
            r.Key = h[0]; r.Name = h[1]; r.Root = h[2];
            int level;                                          // a damaged file is the same as none: the next scan writes a new one
            if (!DateTime.TryParse(h[3], CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out r.When) || !int.TryParse(h[4], out level) || !Enum.IsDefined(typeof(Level), level)) return null;
            r.Level = (Level)level;
            char[] bar = { '|' };
            for (int i = 1; i < lines.Length; i++)
            {
                string[] c = lines[i].Split('\t');
                if (c.Length < 5) continue;
                FileInfoHit f = new FileInfoHit();
                f.Rel = c[0]; f.Sha = c[2];
                if (!long.TryParse(c[1], out f.Size)) return null;
                f.Hits.AddRange(c[3].Split(bar, StringSplitOptions.RemoveEmptyEntries));
                f.Opaque.AddRange(c[4].Split(bar, StringSplitOptions.RemoveEmptyEntries));
                r.Files.Add(f);
            }
            return r;
        }
    }
}
