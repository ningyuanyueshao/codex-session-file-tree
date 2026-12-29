using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionTree
{
    sealed class Filter
    {
        public string Scope = "tree", Search = "";
        public HashSet<string> Expanded = new HashSet<string>(Paths.Compare);
        public HashSet<string> Collapsed = new HashSet<string>(Paths.Compare);
        public bool Tree { get { return Scope == "tree" || Scope == "automation" || Scope == "deleted"; } }
        public bool Accepts(Session session, Preferences prefs)
        {
            if (Scope == "automation") return session.Automation;
            if (Scope == "deleted") return session.Deleted;
            return !prefs.SkipAutomation || !session.Automation;
        }
        public bool Searching { get { return !String.IsNullOrWhiteSpace(Search); } }
        public Filter Snapshot()
        {
            return new Filter { Scope = Scope, Search = Search, Expanded = new HashSet<string>(Expanded, Paths.Compare),
                Collapsed = new HashSet<string>(Collapsed, Paths.Compare) };
        }
    }

    sealed class Results
    {
        public readonly List<Row> Rows = new List<Row>();
        public readonly Dictionary<string, int> Counts = Rules.Order.ToDictionary(k => k, k => 0);
        public int Count;

        public Results(Index index, Preferences prefs, Filter view)
        {
            var stars = new HashSet<string>(prefs.Stars, Paths.Compare);
            var hits = new HashSet<string>(Paths.Compare);
            var words = view.Search.Replace('/', '\\').Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            var selected = new List<Entry>();
            foreach (var e in index.Items.Values)
            {
                bool starred = stars.Contains(e.Id);
                if (e.Root && e.Session.Automation && e.Visible(prefs.ShowEmpty)) Counts["automation"]++;
                if (e.Root && e.Session.Deleted) Counts["deleted"]++;
                bool file = !e.Folder && !e.Missing;
                if (!prefs.SkipAutomation || !e.Session.Automation)
                {
                    if (starred) Counts["starred"]++;
                    if (e.Linked) Counts["outside"]++;
                    if (e.Root && e.Visible(prefs.ShowEmpty)) Counts["tree"]++;
                    if (file)
                    {
                        Counts["recent"]++;
                        if (e.Output) Counts["outputs"]++;
                        foreach (var pair in Rules.Types) if (pair.Value == e.Kind) Counts[pair.Key]++;
                    }
                }
                if (view.Tree && !view.Searching) continue;
                if (!view.Accepts(e.Session, prefs)) continue;
                if (!view.Tree)
                {
                    bool keep;
                    switch (view.Scope)
                    {
                        case "recent": keep = file; break;
                        case "outputs": keep = file && e.Output; break;
                        case "starred": keep = starred; break;
                        case "outside": keep = e.Linked; break;
                        default: keep = file && e.Kind == Rules.Types[view.Scope]; break;
                    }
                    if (!keep) continue;
                }
                if (words.Length > 0)
                {
                    var text = String.Join(" ", e.Session.Name, e.Session.Day, e.Session.Folder, e.Relative,
                        Rules.Areas[e.Area], e.Session.Deleted ? "会话已删除" : "");
                    if (!words.All(w => text.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0)) continue;
                }
                if (view.Tree)
                {
                    for (var cursor = e; cursor != null && hits.Add(cursor.Id); cursor = cursor.Parent) { }
                }
                else selected.Add(e);
            }
            if (view.Tree)
            {
                foreach (var root in index.Roots)
                {
                    if (!view.Accepts(root.Session, prefs)) continue;
                    Append(root, 0, prefs, view, hits, stars);
                }
            }
            else
            {
                foreach (var e in selected.OrderByDescending(e => e.Modified).ThenBy(e => e.Path, Paths.Compare))
                    Rows.Add(new Row(e, -1, false, false, stars.Contains(e.Id)));
                Count = Rows.Count;
            }
        }

        void Append(Entry e, int level, Preferences prefs, Filter view, HashSet<string> hits, HashSet<string> stars)
        {
            if (view.Searching ? !hits.Contains(e.Id) : !e.Visible(prefs.ShowEmpty)) return;
            bool expandable = e.Folder && (e.Lazy || (view.Searching ? e.Children.Any(c => hits.Contains(c.Id)) : e.Children.Any(c => c.Visible(prefs.ShowEmpty))));
            bool open = expandable && (view.Searching ? !view.Collapsed.Contains(e.Id) : view.Expanded.Contains(e.Id));
            Rows.Add(new Row(e, level, open, expandable, stars.Contains(e.Id)));
            if (e.Root) Count++;
            if (open) foreach (var child in e.Children) Append(child, level + 1, prefs, view, hits, stars);
        }
    }

    sealed partial class Row
    {
        public readonly Entry Item;
        public readonly int Level;
        public readonly bool Open, Expandable, Starred;
        public Row(Entry e, int level, bool open, bool expandable, bool starred)
        {
            Item = e; Level = level; Open = open; Expandable = expandable; Starred = starred;
        }
    }
}
