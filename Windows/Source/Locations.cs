using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace SessionTree
{
    static class Paths
    {
        public static readonly StringComparer Compare = StringComparer.OrdinalIgnoreCase;
        public static readonly Regex Day = new Regex(@"^\d{4}-\d{2}-\d{2}$");
        static readonly Regex Local = new Regex(@"^[a-zA-Z]:\\");
        static readonly Regex Device = new Regex(@"^(con|prn|aux|nul|com[0-9]|lpt[0-9])(\.|$)", RegexOptions.IgnoreCase);
        public const char Separator = '\u001f';

        // SQLite may store drive paths with the extended DOS prefix or '/' separators.
        // Never turn a relative path, UNC share, stream or device name into a local target.
        public static string Normalize(string raw)
        {
            if (String.IsNullOrWhiteSpace(raw)) return null;
            var path = raw.Replace('/', '\\');
            if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) path = path.Substring(4);
            if (!Local.IsMatch(path)) return null;
            foreach (var part in path.Substring(3).Split('\\'))
            {
                if (part == "." || part == "..") continue;
                if (part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || Device.IsMatch(part)
                    || part.EndsWith(" ") || part.EndsWith(".")) return null;
            }
            try
            {
                path = Path.GetFullPath(path);
                return path.Length > 3 ? path.TrimEnd('\\') : path;
            }
            catch (Exception) { return null; }
        }

        public static bool Within(string path, string parent)
        {
            return !String.IsNullOrEmpty(parent) && path != null &&
                (Compare.Equals(path, parent) || path.StartsWith(parent.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));
        }
        public static bool Overlap(string a, string b) { return Within(a, b) || Within(b, a); }
        public static bool IsId(string s)
        {
            Guid g;
            return Guid.TryParseExact(s, "D", out g) && s.Length == 36;
        }
        public static bool PlainDirectory(string path)
        {
            try
            {
                var flags = File.GetAttributes(path);
                return (flags & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == FileAttributes.Directory;
            }
            catch (Exception) { return false; }
        }
        public static bool PlainChain(string path)
        {
            if (Normalize(path) != path) return false;
            for (var dir = new DirectoryInfo(path); dir != null; dir = dir.Parent)
                if (!PlainDirectory(dir.FullName)) return false;
            return true;
        }

        public static IEnumerable<string> Databases(string dir, string prefix)
        {
            var pattern = new Regex("^" + prefix + @"_(\d+)\.sqlite$");
            return Directory.GetFiles(dir, prefix + "_*.sqlite")
                .Where(p => pattern.IsMatch(Path.GetFileName(p)))
                .OrderByDescending(p => Int64.Parse(pattern.Match(Path.GetFileName(p)).Groups[1].Value));
        }
    }

    sealed class Locations
    {
        public readonly string Home, Base, Codex;
        public readonly HashSet<string> Bases = new HashSet<string>(Paths.Compare);
        public Locations(string home, string root, string codex)
        {
            Home = home;
            Base = root;
            Codex = codex;
            Bases.Add(root);
        }

        public static Locations Current(string chosen)
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var codex = Paths.Normalize(Environment.GetEnvironmentVariable("CODEX_HOME")) ?? Path.Combine(home, ".codex");
            var root = Paths.Normalize(chosen) ?? Paths.Normalize(Environment.GetEnvironmentVariable("CODEX_SESSION_ROOT"));
            string docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            var fallback = Path.Combine(home, "Documents", "Codex");
            var standard = String.IsNullOrEmpty(docs) ? fallback : Path.Combine(docs, "Codex");
            var loc = new Locations(home, root ?? (Directory.Exists(standard) ? standard : fallback), codex);
            if (Directory.Exists(standard)) loc.Bases.Add(standard);
            if (Directory.Exists(fallback)) loc.Bases.Add(fallback);
            return loc;
        }

        // Each scan discovers a fresh set of roots. Never make it depend on the
        // order of threads (including background guardian reviews).
        public Locations Snapshot()
        {
            var copy = new Locations(Home, Base, Codex);
            copy.Bases.UnionWith(Bases);
            return copy;
        }

        internal static string BaseOf(string path)
        {
            if (path == null || path.Length <= 3 || Paths.Normalize(path) != path || Path.GetFileName(path).StartsWith(".")) return null;
            var day = Path.GetDirectoryName(path);
            if (!Paths.Day.IsMatch(Path.GetFileName(day))) return null;
            var root = Path.GetDirectoryName(day);
            return root != null && root.Length > 3 ? root : null;
        }
        public bool Discover(string path, bool confirmed = false)
        {
            string root = BaseOf(path);
            if (root == null) return false;
            if (Bases.Contains(root)) return true;
            if (!confirmed && !Paths.Compare.Equals(Path.GetFileName(root), "Codex")) return false;
            if (Paths.Overlap(root, Codex) || Paths.Within(Home, root)) return false;
            Bases.Add(root);
            return true;
        }
        public bool Workspace(string path) { return Bases.Contains(BaseOf(path)); }
        public IEnumerable<KeyValuePair<string, string>> Attachments(Session s)
        {
            if (!Paths.IsId(s.Id) || (!s.LinkOnly && !Workspace(s.Root))) yield break;
            yield return new KeyValuePair<string, string>(Path.Combine(Codex, "generated_images", s.Id), "image");
            if (Paths.Day.IsMatch(s.Day))
                yield return new KeyValuePair<string, string>(Path.Combine(Codex, "visualizations", s.Day.Replace('-', '\\'), s.Id), "visualization");
        }
        public IEnumerable<KeyValuePair<string, string>> Managed(Session s)
        {
            if (!Workspace(s.Root) || !Paths.IsId(s.Id)) yield break;
            yield return new KeyValuePair<string, string>(s.Root, "session");
            foreach (var item in Attachments(s)) yield return item;
        }
    }

    sealed class Session
    {
        public string Root, Id, Name, Identity, Source, CreatedDay;
        public bool Automation, DeletionConfirmed;
        [ScriptIgnore] public string WorkingDirectory { get; set; }
        public string State = "active";
        public long Updated;
        [ScriptIgnore] public bool LinkOnly { get { return Root == "codex://threads/" + Id; } }
        [ScriptIgnore] public string Day { get { return LinkOnly ? CreatedDay ?? "" : Path.GetFileName(Path.GetDirectoryName(Root)); } }
        [ScriptIgnore] public string Folder { get { return LinkOnly ? Id : Path.GetFileName(Root); } }
        [ScriptIgnore] public bool Deleted { get { return State == "deleted"; } }
        [ScriptIgnore] public bool CanOpen { get { return Id != null && (State == "active" || State == "archived"); } }
        public Session Copy() { return (Session)MemberwiseClone(); }
    }

    sealed class Preferences
    {
        public string SelectedRoot, CodexExecutable;
        public bool ShowEmpty, SkipAutomation, Hidden, NoExternal, HideDetails;
        public List<string> Stars = new List<string>(), Links = new List<string>(), Ignored = new List<string>();
        public List<Session> Known = new List<Session>();
        [ScriptIgnore] public bool Deep { get; set; }
        [ScriptIgnore] public HashSet<string> Opened { get; private set; }

        public Preferences() { Opened = new HashSet<string>(Paths.Compare); }
        public Preferences Snapshot()
        {
            var p = (Preferences)MemberwiseClone();
            p.Opened = new HashSet<string>(Opened, Paths.Compare);
            p.Links = Links.ToList();
            p.Ignored = Ignored.ToList();
            p.Stars = Stars.ToList();
            p.Known = Known.ToList();
            return p;
        }
        public bool Remember(Catalog catalog)
        {
            if (!catalog.Reliable) return false;
            var records = Known.ToDictionary(s => s.Source + Paths.Separator + s.Root, Paths.Compare);
            bool changed = false;
            foreach (var s in catalog.Live.Values)
            {
                if (s.LinkOnly) continue; // Never persist a virtual row as a cleanup candidate.
                var key = s.Source + Paths.Separator + s.Root;
                Session old;
                if (records.TryGetValue(key, out old) && old.Id == s.Id && old.Name == s.Name &&
                    old.Identity == s.Identity && old.Updated == s.Updated && old.Automation == s.Automation && old.State == s.State &&
                    old.DeletionConfirmed == s.DeletionConfirmed)
                    continue;
                records[key] = s;
                changed = true;
            }
            if (changed) Known = records.Values.ToList();
            return changed;
        }

        public static JavaScriptSerializer Json()
        {
            return new JavaScriptSerializer { MaxJsonLength = 32 * 1024 * 1024, RecursionLimit = 64 };
        }
        public static Preferences Load(string file)
        {
            if (!File.Exists(file)) return new Preferences();
            var prefs = Json().Deserialize<Preferences>(File.ReadAllText(file));
            if (prefs == null || prefs.Known == null || prefs.Stars == null || prefs.Links == null || prefs.Ignored == null)
                throw new InvalidDataException("本机偏好设置不完整。");
            foreach (string id in prefs.Stars)
            {
                var halves = id.Split(Paths.Separator);
                var prefix = halves.Length > 1 ? halves[0] + Paths.Separator : "";
                string path = Paths.Normalize(halves.Last());
                while (path != null && path.Length > 3)
                {
                    prefs.Opened.Add(prefix + path);
                    path = Path.GetDirectoryName(path);
                }
            }
            return prefs;
        }
        public void Save(string file)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            var tmp = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            File.WriteAllText(tmp, Json().Serialize(this));
            if (File.Exists(file)) File.Replace(tmp, file, null);
            else File.Move(tmp, file);
        }
    }
}
