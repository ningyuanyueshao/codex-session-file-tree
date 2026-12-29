using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace SessionTree
{
    // Only literal destinations. Never run commands, expand arbitrary variables or
    // search chat text, tool output or patches for filenames.
    sealed class Writes
    {
        readonly Locations loc;
        readonly string temp;
        public Writes(Locations loc)
        {
            this.loc = loc;
            temp = Paths.Normalize(Path.GetTempPath());
        }
        string Resolve(string value, string cwd)
        {
            if (String.IsNullOrWhiteSpace(value) || value.Length >= 4096 || value.StartsWith("-")) return null;
            var name = value.Replace('/', '\\');
            if (name.StartsWith(@"\\?\", StringComparison.Ordinal)) name = name.Substring(4);
            foreach (string alias in new[] { "~", "$HOME", "${HOME}", "$env:USERPROFILE", "%USERPROFILE%" })
                if (name.StartsWith(alias + "\\", StringComparison.OrdinalIgnoreCase)) name = loc.Home + name.Substring(alias.Length);
            foreach (string alias in new[] { "$env:TEMP", "%TEMP%", "$env:TMP", "%TMP%" })
                if (name.StartsWith(alias + "\\", StringComparison.OrdinalIgnoreCase)) name = temp + name.Substring(alias.Length);
            if (name.IndexOfAny("$*?%\r\n\0{}<>\u0060".ToCharArray()) >= 0 || name.StartsWith("\\")) return null;
            if (name.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return null;
            if (name.Length > 1 && name[1] == ':' && (name.Length < 3 || name[2] != '\\')) return null;
            if (Path.IsPathRooted(name)) return Paths.Normalize(name);
            if (Paths.Normalize(cwd) == null) return null;
            return Paths.Normalize(Path.Combine(cwd, name));
        }
        public string Outside(string value, string cwd)
        {
            var path = Resolve(value, cwd);
            if (path == null || path.Length < 4 || loc.Bases.Any(root => Paths.Overlap(path, root)) || Paths.Overlap(path, loc.Codex)
                || Paths.Compare.Equals(path, loc.Home) || Paths.Compare.Equals(path, temp)) return null;
            foreach (string dir in new[] { ".ssh", ".aws", ".azure", ".gnupg", ".kube", ".codex" })
                if (Paths.Within(path, Path.Combine(loc.Home, dir))) return null;
            if (Paths.Within(path, temp)) return path;
            return Paths.Within(path, loc.Home) && !Paths.Within(path, Path.Combine(loc.Home, "AppData")) ? path : null;
        }

        static IEnumerable<string> Tokens(string source)
        {
            char quote = '\0';
            var word = new StringBuilder();
            foreach (var c in source)
            {
                if (quote != '\0')
                {
                    if (quote == c) quote = '\0';
                    else word.Append(c);
                }
                else if (c == '"' || c == '\'') quote = c;
                else if (";|&\n>".Contains(c) || Char.IsWhiteSpace(c))
                {
                    if (word.Length > 0) { yield return word.ToString(); word.Clear(); }
                    if (c == '>') yield return "\u0001>";
                    else if (";|&\n".Contains(c)) yield return "\u0001;";
                }
                else word.Append(c);
            }
            if (quote == '\0' && word.Length > 0) yield return word.ToString();
        }

        static readonly Regex Script = new Regex(
            @"(?:\b(?:pathlib\.)?Path\(\s*r?['""]([^'""\r\n]+)['""]\s*\)\.(?:write_text|write_bytes|touch|mkdir)\(" +
            @"|\bopen\(\s*r?['""]([^'""\r\n]+)['""]\s*,\s*['""][wax]" +
            @"|\b(?:writeFileSync|writeFile|save|savefig|to_csv|to_excel|imwrite)\(\s*r?['""]([^'""\r\n]+)['""])",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

        public HashSet<string> Destinations(string command, string cwd)
        {
            var found = new HashSet<string>(Paths.Compare);
            if (command.Length > 1500000) return found;
            var wrapper = Tokens(command).Take(12).ToArray();
            if (wrapper.Length >= 3 && Regex.IsMatch(wrapper[0],
                @"(?:^|[\\/])(powershell|pwsh|zsh|bash|sh|cmd)(?:\.exe)?$", RegexOptions.IgnoreCase))
            {
                int i = Array.FindIndex(wrapper, w => new[] { "-lc", "-c", "-command", "/c" }.Contains(w.ToLowerInvariant()));
                if (i == wrapper.Length - 2) command = wrapper[i + 1];
            }
            // Skip comment lines and shell here-doc bodies. A quoted example of
            // a redirect inside a script is not evidence of a second write.
            var literal = new StringBuilder();
            string end = null;
            foreach (string line in command.Split('\n'))
            {
                if (end != null) { if (line.Trim() == end) end = null; continue; }
                if (line.TrimStart().StartsWith("#")) continue;
                var marker = Regex.Match(line, @"<<-?\s*['""]?([a-zA-Z_]\w*)['""]?");
                if (marker.Success) end = marker.Groups[1].Value;
                literal.AppendLine(line);
            }

            Action<string> add = raw => { var path = Outside(raw, cwd); if (path != null) found.Add(path); };
            var args = new List<string>();
            bool redirect = false;
            foreach (var word in Tokens(literal.ToString()).Concat(new[] { "\u0001;" }))
            {
                if (word == "\u0001>") { redirect = true; continue; }
                if (word != "\u0001;")
                {
                    if (!redirect) args.Add(word);
                    else if (word != "1" && word != "2") add(word);
                    redirect = false;
                    continue;
                }
                redirect = false;
                if (args.Count < 2) { args.Clear(); continue; }
                var list = args.ToArray();
                args.Clear();
                string tool = list[0].Replace('/', '\\').Split('\\').Last().ToLowerInvariant();
                if (tool.EndsWith(".exe")) tool = tool.Substring(0, tool.Length - 4);
                var values = list.Skip(1).Where(v => !v.StartsWith("-")).ToArray();
                if (values.Length == 0) continue;
                if (tool == "cd" || tool == "set-location") { cwd = Resolve(values.Last(), cwd) ?? cwd; continue; }
                var flags = list.Select(v => v.ToLowerInvariant()).ToArray();
                if (new[] { "out-file", "set-content", "add-content", "new-item", "export-csv", "tee-object", "export-clixml" }.Contains(tool))
                {
                    int i = Array.FindIndex(flags, f => f == "-path" || f == "-literalpath" || f == "-filepath");
                    if (i >= 0 && i + 1 < list.Length) add(list[i + 1]);
                    else if (!list[1].StartsWith("-")) add(list[1]);
                }
                if (new[] { "touch", "mkdir", "tee", "md" }.Contains(tool)) foreach (string arg in values) add(arg);
                if (new[] { "cp", "copy", "copy-item", "mv", "move", "move-item" }.Contains(tool) && values.Length >= 2)
                {
                    int i = Array.IndexOf(flags, "-destination");
                    string target = Outside(i >= 0 && i + 1 < list.Length ? list[i + 1] : values.Last(), cwd);
                    if (target != null)
                    {
                        if (!Directory.Exists(target)) add(target);
                        else if (values[0].IndexOfAny(Path.GetInvalidPathChars()) < 0)
                            add(Path.Combine(target, Path.GetFileName(values[0])));
                    }
                }
                if (new[] { "python", "python3", "py", "node", "pwsh", "powershell", "curl", "wget", "pandoc", "ffmpeg",
                            "magick", "gcc", "clang", "rustc", "go", "invoke-webrequest", "compress-archive", "expand-archive" }.Contains(tool))
                {
                    for (int i = 1; i < list.Length; i++)
                    {
                        if (flags[i].StartsWith("--output=")) add(list[i].Substring(9));
                        if (i + 1 < list.Length && new[] { "-o", "--out", "--output", "--output-file", "--output-dir", "-outfile", "-destinationpath" }.Contains(flags[i]))
                            add(list[i + 1]);
                    }
                    if (tool == "ffmpeg" || tool == "magick") add(values.Last());
                }
                if (new[] { "python", "python3", "py", "node" }.Contains(tool) && flags.Any(f => f == "-c" || f == "-e"))
                    foreach (Match m in Script.Matches(String.Join(" ", list)))
                        add(m.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value.Replace(@"\\", @"\"));
            }
            return found;
        }
    }
}
