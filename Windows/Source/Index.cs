using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace SessionTree
{
    sealed class Entry
    {
        public string Path, Id, Name, Area, Origin, Kind, Ext;
        public Session Session;
        public DiskUsage Usage;
        public Entry Parent;
        public readonly List<Entry> Children = new List<Entry>();
        public bool Folder, Alias, Lazy, Unreadable, Missing;
        public int Count;
        public long Size;
        public DateTime Modified;
        public bool Root { get { return Parent == null; } }
        public IEnumerable<string> OtherWorkspaces { get { return Children.Where(e => e.Area == "session").Select(e => e.Path); } }
        public bool Linked { get { return Origin != null; } }
        public bool Output { get { return Area == "outputs" || Area == "image" || Area == "visualization"; } }
        public string Title
        {
            get
            {
                if (Root) return Session.Name;
                if (Area == "session") return "其他工作目录 · " + Name;
                return Parent.Root && (Area == "image" || Area == "visualization") ? Rules.Areas[Area] : Name;
            }
        }
        public string Relative
        {
            get
            {
                if (Area == "outside") return Path;
                if (Root) return Session.Folder;
                if (Paths.Within(Path, Session.Root)) return Path.Substring(Session.Root.Length + 1);
                return Parent.Root ? Title : Parent.Relative + "\\" + Title;
            }
        }
        public bool Visible(bool empty)
        {
            return empty || !Folder || Count > 0 || Linked || Lazy || Unreadable || (Root && (Session.CanOpen || Session.Deleted))
                || Children.Any(e => e.Lazy || e.Unreadable || e.Linked || e.Children.Count > 0);
        }
        public void Add(Entry child)
        {
            if (child == null) return;
            Children.Add(child);
            if (child.Missing) return;
            Count += child.Folder ? child.Count : 1;
            if (child.Modified > Modified) Modified = child.Modified;
        }

        public void SetSession(Session owner)
        {
            Session = owner;
            foreach (var child in Children) child.SetSession(owner);
        }
    }

    sealed class Index
    {
        public Catalog Meta = new Catalog();
        public Locations Locations;
        public readonly Dictionary<string, Entry> Items = new Dictionary<string, Entry>(Paths.Compare);
        public readonly List<Entry> Roots = new List<Entry>();
        public readonly Dictionary<string, List<Target>> Plans = new Dictionary<string, List<Target>>(Paths.Compare);
        public bool Truncated, HasHistory;
        public int Unreadable;
        public string Error;

        // Keep WPF's virtualized containers, focus and preview intact on an idle refresh.
        public bool SameContent(Index old)
        {
            if (!Locations.Bases.SetEquals(old.Locations.Bases) || Items.Count != old.Items.Count || Roots.Count != old.Roots.Count || Error != old.Error ||
                Meta.Reliable != old.Meta.Reliable || Meta.Available != old.Meta.Available ||
                HasHistory != old.HasHistory || Unreadable != old.Unreadable || Truncated != old.Truncated ||
                Plans.Count != old.Plans.Count) return false;
            foreach (var plan in Plans)
            {
                List<Target> targets;
                if (!old.Plans.TryGetValue(plan.Key, out targets) || plan.Value.Count != targets.Count ||
                    plan.Value.Any(p => !targets.Any(t => p.Path == t.Path && p.Identity == t.Identity))) return false;
            }
            foreach (var e in Items.Values)
            {
                Entry before;
                if (!old.Items.TryGetValue(e.Id, out before) || before.Path != e.Path || before.Modified != e.Modified ||
                    before.Count != e.Count || before.Folder != e.Folder || before.Alias != e.Alias || before.Lazy != e.Lazy ||
                    before.Unreadable != e.Unreadable || before.Size != e.Size || before.Missing != e.Missing ||
                    before.Origin != e.Origin || before.Area != e.Area || before.Root != e.Root ||
                    before.Session.Root != e.Session.Root) return false;
                if (!e.Root) continue;
                var a = e.Session;
                var b = before.Session;
                if (a.Id != b.Id || a.Name != b.Name || a.Automation != b.Automation || a.State != b.State ||
                    a.Updated != b.Updated || a.Identity != b.Identity || a.WorkingDirectory != b.WorkingDirectory) return false;
            }
            return true;
        }
    }

    sealed class Scanner
    {
        readonly Locations loc;
        readonly Preferences prefs;
        readonly Index index = new Index();
        readonly Dictionary<string, List<KeyValuePair<string, string>>> links =
            new Dictionary<string, List<KeyValuePair<string, string>>>(Paths.Compare);
        static readonly Regex Rust = new Regex(@"^rust-\d+\.");
        [DllImport("shlwapi.dll", CharSet=CharSet.Unicode)]
        static extern int StrCmpLogicalW(string a, string b);

        public Scanner(Locations loc, Preferences prefs)
        {
            this.loc = loc.Snapshot();
            index.Locations = this.loc;
            foreach (var s in prefs.Known)
                if (Paths.Compare.Equals(s.Source, loc.Codex) && Paths.IsId(s.Id)) this.loc.Discover(s.Root);
            this.prefs = prefs;
        }

        void ReadLinks(History history, bool force)
        {
            Dictionary<string, string> auto = null;
            try { if (!prefs.NoExternal) auto = history.Read(loc, index.Meta, force); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            index.HasHistory = auto != null;
            var paths = auto == null ? new Dictionary<string, string>(Paths.Compare) : new Dictionary<string, string>(auto, Paths.Compare);
            foreach (var id in prefs.Ignored) paths.Remove(id);
            foreach (var id in prefs.Links) paths[id] = "手动关联";
            foreach (var pair in paths)
            {
                var parts = pair.Key.Split(Paths.Separator);
                if (parts.Length != 2 || !(loc.Workspace(parts[0]) || index.Meta.Live.ContainsKey(parts[0]))) continue;
                var path = Paths.Normalize(parts[1]);
                if (path == null || path.Length <= 3 || Paths.Overlap(path, parts[0])) continue;
                if (!prefs.Hidden && pair.Value != "手动关联" && path.Split('\\').Any(n => n.StartsWith("."))) continue;
                if (!links.ContainsKey(parts[0])) links.Add(parts[0], new List<KeyValuePair<string, string>>());
                links[parts[0]].Add(new KeyValuePair<string, string>(path, pair.Value));
            }
        }

        public Index Scan(History history, bool force = false)
        {
            index.Meta = Catalog.Read(loc);
            var previous = new Dictionary<string, string>(Paths.Compare);
            var known = index.Meta.Resolve(loc, prefs, previous);
            ReadLinks(history, force);
            bool readable = false;
            foreach (string directory in loc.Bases.OrderBy(p => p, Paths.Compare))
            {
                if (!Paths.PlainDirectory(directory)) continue;
                try
                {
                    foreach (var day in new DirectoryInfo(directory).EnumerateDirectories())
                    {
                        if (!Paths.Day.IsMatch(day.Name) || !Paths.PlainDirectory(day.FullName)) continue;
                        try
                        {
                            foreach (var dir in day.EnumerateDirectories())
                            {
                                if (index.Items.ContainsKey(dir.FullName) || !loc.Workspace(dir.FullName) || !Paths.PlainDirectory(dir.FullName) || Hidden(dir)) continue;
                                Session s;
                                if (!known.TryGetValue(dir.FullName, out s))
                                    s = new Session { Root = dir.FullName, Name = dir.Name, State = "unknown" };
                                var root = Full ? new Entry { Path = dir.FullName, Id = dir.FullName, Name = dir.Name,
                                    Area = "session", Folder = true, Session = s, Modified = DateOf(s), Lazy = true }
                                    : Visit(dir, s, null, "session", 0, false);
                                if (root != null) index.Items[root.Id] = root;
                                if (root != null) index.Roots.Add(root);
                            }
                        }
                        catch (IOException) { index.Unreadable++; }
                        catch (UnauthorizedAccessException) { index.Unreadable++; }
                    }
                    readable = true;
                }
                catch (IOException) { index.Unreadable++; }
                catch (UnauthorizedAccessException) { index.Unreadable++; }
            }
            if (!readable) index.Error = "请在设置中选择包含日期子目录的本地 Codex 文件夹。";

            // Generated images, visualizations and external links can outlive the workspace.
            foreach (var s in known.Values)
            {
                if (index.Items.ContainsKey(s.Root)) continue;
                var root = new Entry { Path = s.Root, Id = s.Root, Name = s.Folder, Session = s, Folder = true,
                    Area = "session", Missing = true, Modified = DateOf(s) };
                Attach(root);
                if (root.Children.Count == 0 && !s.CanOpen) continue;
                index.Items[s.Root] = root;
                index.Roots.Add(root);
            }
            // Fold only after scanning so favorites, file IDs and manual links
            // keep their original keys regardless of directory enumeration order.
            foreach (var pair in previous.OrderBy(p => p.Key, Paths.Compare))
            {
                Entry folder, owner;
                if (!index.Items.TryGetValue(pair.Key, out folder) || !index.Items.TryGetValue(pair.Value, out owner)
                    || !owner.Root || !folder.Root || !owner.Session.CanOpen) continue;
                folder.Parent = owner;
                folder.SetSession(owner.Session);
                owner.Add(folder);
            }
            index.Roots.RemoveAll(e => !e.Root);
            foreach (var root in index.Roots.Where(e => e.Session.Deleted))
            {
                var plan = Cleanup.Prepare(loc, index.Meta, root.Session);
                if (plan.Count > 0) index.Plans[root.Id] = plan;
            }
            index.Roots.Sort((a,b) => a.Modified == b.Modified ? Paths.Compare.Compare(b.Path, a.Path) : b.Modified.CompareTo(a.Modified));
            return index;
        }

        static DateTime DateOf(Session s)
        {
            if (s.Updated <= 0 || s.Updated > 253402300799L) return DateTime.MinValue;
            return DateTimeOffset.FromUnixTimeSeconds(s.Updated).LocalDateTime;
        }
        bool Full
        {
            get
            {
                if (index.Items.Count < Rules.Limit) return false;
                index.Truncated = true;
                return true;
            }
        }
        bool Hidden(FileSystemInfo f)
        {
            return f.Name == ".DS_Store" || f.Name.StartsWith("._") ||
                (!prefs.Hidden && (f.Name.StartsWith(".") || (f.Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0));
        }

        void Attach(Entry root)
        {
            var s = root.Session;
            foreach (var pair in loc.Attachments(s))
            {
                if (Full || !Paths.PlainChain(pair.Key)) continue;
                var child = Visit(new DirectoryInfo(pair.Key), s, root, pair.Value, 1, false);
                if (child != null && child.Children.Count == 0 && !child.Unreadable) index.Items.Remove(child.Id);
                else root.Add(child);
            }
            if (!links.ContainsKey(s.Root)) return;
            foreach (var pair in links[s.Root])
            {
                if (Full) break;
                var id = s.Root + Paths.Separator + pair.Key;
                Entry child = null;
                if (Paths.PlainChain(Path.GetDirectoryName(pair.Key)))
                {
                    FileSystemInfo info = Directory.Exists(pair.Key) ? (FileSystemInfo)new DirectoryInfo(pair.Key) : new FileInfo(pair.Key);
                    if (info.Exists) child = Visit(info, s, root, "outside", 1, false);
                }
                if (child == null)
                {
                    if (index.Items.ContainsKey(id)) continue;
                    child = new Entry { Path = pair.Key, Id = id, Area = "outside", Parent = root, Session = s, Missing = true,
                        Name = Path.GetFileName(pair.Key), Modified = DateOf(s), Kind = "other", Ext = "" };
                    index.Items[id] = child;
                }
                child.Origin = pair.Value;
                root.Add(child);
            }
        }

        Entry Visit(FileSystemInfo info, Session s, Entry parent, string area, int depth, bool shallow)
        {
            var path = info.FullName;
            string id = area == "outside" ? s.Root + Paths.Separator + path : path;
            if (Full || index.Items.ContainsKey(id)) return null;
            var e = new Entry { Path = path, Id = id, Name = info.Name, Area = area, Parent = parent, Session = s };
            try
            {
                e.Alias = (info.Attributes & FileAttributes.ReparsePoint) != 0;
                e.Folder = info is DirectoryInfo && !e.Alias;
                e.Modified = e.Root && s.Updated > 0 ? DateOf(s) : info.LastWriteTime;
                e.Ext = info.Extension.TrimStart('.').ToLowerInvariant();
                if (!Rules.Extensions.TryGetValue(e.Ext, out e.Kind)) e.Kind = "other";
                if (!e.Folder && !e.Alias) e.Size = ((FileInfo)info).Length;
                index.Items.Add(id, e);
                if (!e.Folder) return e;
                var name = e.Name.ToLowerInvariant();
                bool deferred = area == "outside" || (!prefs.Deep && depth >= 2 &&
                    (shallow || Rules.Deferred.Contains(name) || name.EndsWith("-cache") || Rust.IsMatch(name)));
                if (depth > Rules.Depth || (deferred && !prefs.Opened.Contains(id)))
                {
                    e.Lazy = true;
                    return e;
                }
                var files = ((DirectoryInfo)info).EnumerateFileSystemInfos().Where(f => !Hidden(f));
                bool big = false;
                if (!prefs.Deep && depth >= 2)
                {
                    var head = files.Take(Rules.Large + 1).ToList();
                    big = head.Count > Rules.Large;
                    if (big && !prefs.Opened.Contains(id)) { e.Lazy = true; return e; }
                    if (!big) files = head;
                }
                foreach (var child in files)
                {
                    if (Full) break;
                    string type = area;
                    if (depth == 0)
                    {
                        type = child.Name.ToLowerInvariant();
                        if (type != "outputs" && type != "work") type = "other";
                    }
                    e.Add(Visit(child, s, e, type, depth + 1, deferred || big));
                }
            }
            catch (IOException) { e.Unreadable = true; }
            catch (UnauthorizedAccessException) { e.Unreadable = true; }
            if (e.Unreadable) { index.Unreadable++; index.Items[id] = e; }
            if (depth == 0) Attach(e);
            e.Children.Sort((a,b) => Priority(a) == Priority(b) ? StrCmpLogicalW(a.Name, b.Name) : Priority(a).CompareTo(Priority(b)));
            return e;
        }
        static int Priority(Entry e)
        {
            if (e.Parent.Root)
                switch (e.Area)
                {
                    case "outputs": return 0;
                    case "work": return 1;
                    case "image": return 2;
                    case "visualization": return 3;
                    default: return 4;
                }
            return e.Lazy ? 3 : e.Folder ? 0 : 1;
        }
    }
}
