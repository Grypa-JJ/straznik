using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Straznik
{
    // What a script interpreter was told to run. Whoever starts it writes the command line, so it is used only to count the runs
    // of one script together and to name AI agents. Nothing is ever trusted because of it.
    public static class Scripts
    {
        private static readonly string[] Files = { ".py", ".pyw", ".js", ".mjs", ".cjs", ".ts", ".ps1", ".vbs", ".vbe", ".jse", ".wsf", ".hta", ".bat", ".cmd", ".jar", ".rb", ".pl", ".php", ".lua", ".ahk", ".exe" };
        private static readonly string[] Inline = { "-c", "-e", "--eval", "-p", "--print", "-command", "-encodedcommand", "-enc", "-ec" };

        // The command line cut into words the way Windows programs do it.
        public static List<string> Words(string cmd)
        {
            List<string> l = new List<string>(); StringBuilder b = new StringBuilder(); bool quoted = false, any = false; int slashes = 0;
            foreach (char ch in cmd ?? "")
            {
                if (ch == '\\') { slashes++; any = true; continue; }
                b.Append('\\', ch == '"' ? slashes / 2 : slashes);
                bool plain = ch == '"' && slashes % 2 == 1; slashes = 0;
                if (ch == '"' && !plain) { quoted = !quoted; any = true; }
                else if (!quoted && char.IsWhiteSpace(ch)) { if (any) l.Add(b.ToString()); b.Clear(); any = false; }
                else { b.Append(ch); any = true; }
            }
            b.Append('\\', slashes);
            if (any) l.Add(b.ToString());
            return l;
        }

        // The script file, "-m module", "" for code written straight into the command line, or null if it cannot be told.
        public static string Of(string cmd)
        {
            List<string> w = Words(cmd); string first = null;
            for (int i = 1; i < w.Count; i++)
            {
                string x = w[i];
                if (x.Length == 0) continue;
                if (x[0] == '-' || x[0] == '/')
                {
                    if (x == "-m" && i + 1 < w.Count) return "-m " + Short(w[i + 1]);
                    if (Inline.Contains(x, StringComparer.OrdinalIgnoreCase)) return "";
                    continue;
                }
                if (i == 1 || Files.Any(f => x.EndsWith(f, StringComparison.OrdinalIgnoreCase))) return Short(x);
                if (first == null) first = x;
            }
            return first == null ? null : Short(first);
        }

        private static string Short(string s) { s = s.Replace('/', '\\'); return s.Length > 300 ? s.Substring(0, 300) : s; }
    }

    // Recognises AI apps by the name of their program, and agents that run inside Node.js or Python by the folder of their package.
    // Used for the list and the cards only, never for the rating: any program can take such a name.
    public static class Ai
    {
        public sealed class Agent { public string Name, Root; }

        private static readonly HashSet<string> Names = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            { "claude.exe", "chatgpt.exe", "codex.exe", "copilot.exe", "m365copilot.exe", "cursor.exe", "windsurf.exe", "trae.exe", "kiro.exe", "antigravity.exe", "perplexity.exe", "goose.exe", "opencode.exe", "amp.exe",
              "ollama.exe", "ollama app.exe", "lm studio.exe", "jan.exe", "gpt4all.exe", "anythingllm.exe", "msty.exe", "koboldcpp.exe", "llama-server.exe" };
        private static readonly string[] Interpreters = { "node.exe", "bun.exe", "deno.exe", "python.exe", "pythonw.exe" };
        public static readonly string[,] Packages =
        {
            { @"@anthropic-ai\claude-code", "Claude Code" }, { @"@openai\codex", "Codex CLI" }, { @"@google\gemini-cli", "Gemini CLI" }, { @"@qwen-code\qwen-code", "Qwen Code" }, { @"@github\copilot", "GitHub Copilot CLI" },
            { @"@augmentcode\auggie", "Auggie" }, { @"@continuedev\cli", "Continue CLI" }, { @"@charmland\crush", "Crush" }, { @"@kilocode\cli", "Kilo Code CLI" }, { "opencode-ai", "OpenCode" }, { "cline", "Cline CLI" }, { "openclaw", "OpenClaw" }
        };
        private static readonly string[,] Modules = { { "aider", "Aider" }, { "interpreter", "Open Interpreter" }, { "gptme", "gptme" } };

        public static bool Is(string exe) { return exe != null && Names.Contains(Path.GetFileName(exe)); }
        public static bool Hosts(string exe) { return exe != null && Interpreters.Contains(Path.GetFileName(exe), StringComparer.OrdinalIgnoreCase); }

        // The agent that runs inside this interpreter, or null.
        public static Agent In(string exe, string cmd, Func<string, bool> folder)
        {
            // Anyone can write anything into a command line, also paths that cannot exist.
            try { return Find(exe, cmd, folder); }
            catch (ArgumentException) { return null; } catch (NotSupportedException) { return null; } catch (IOException) { return null; }
        }

        private static Agent Find(string exe, string cmd, Func<string, bool> folder)
        {
            string s = Hosts(exe) ? Scripts.Of(cmd) : null;
            if (string.IsNullOrEmpty(s) || s.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            for (int i = 0; i < Packages.GetLength(0); i++)
            {
                string part = @"\node_modules\" + Packages[i, 0]; int at = (s + "\\").LastIndexOf(part + "\\", StringComparison.OrdinalIgnoreCase);
                if (at > 0 && Rooted(s)) return Make(Packages[i, 1], s.Substring(0, at + part.Length));
            }
            bool module = s.StartsWith("-m ", StringComparison.Ordinal); string name = module ? s.Substring(3) : Path.GetFileNameWithoutExtension(s), first = Scripts.Words(cmd)[0];
            for (int i = 0; i < Modules.GetLength(0); i++)
            {
                if (!name.Equals(Modules[i, 0], StringComparison.OrdinalIgnoreCase)) continue;
                // The program sits in <Python> or <Python>\Scripts, the package in <Python>\Lib\site-packages.
                foreach (string near in new string[] { module ? null : s, first, exe })
                {
                    if (near == null || near.IndexOfAny(Path.GetInvalidPathChars()) >= 0 || !Rooted(near)) continue;
                    string d = Path.GetDirectoryName(near);
                    for (int up = 0; up < 2 && d != null; up++, d = Path.GetDirectoryName(d)) { string root = Path.Combine(d, @"Lib\site-packages\" + Modules[i, 0]); if (folder(root)) return Make(Modules[i, 1], root); }
                }
            }
            return null;
        }

        private static bool Rooted(string p) { return p.Length > 3 && p[1] == ':' && p[2] == '\\'; }
        private static Agent Make(string name, string root) { Agent a = new Agent(); a.Name = name; a.Root = root; return a; }
    }
}
