using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Reflection;

namespace SessionTree
{
    static partial class Checks
    {
        internal static void Check(bool ok, string what)
        {
            if (!ok) throw new Exception("FAILED: " + what);
        }

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "app-server") return MockCodex();
            try { Test(args[0], args[1], args[2]); Console.WriteLine("PASS " + args[1]); return 0; }
            catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
        }

        static partial void Interface(Locations loc, Preferences prefs, Index index, string screens, string phase);

        static void Shared(Index index)
        {
            using (var input = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream("browse.json")))
            {
                var tests = Preferences.Json().Deserialize<Dictionary<string, object>[]>(input.ReadToEnd());
                var coverage = new HashSet<string>();
                foreach (var test in tests)
                {
                    var view = new Filter { Scope = (string)test["scope"],
                        Search = test.ContainsKey("search") ? (string)test["search"] : "" };
                    coverage.Add(view.Scope);
                    var prefs = new Preferences {
                        SkipAutomation = test.ContainsKey("hideAutomation") && (bool)test["hideAutomation"],
                        ShowEmpty = test.ContainsKey("showEmpty") && (bool)test["showEmpty"]
                    };
                    var results = new Results(index, prefs, view);
                    var label = "shared " + view.Scope + " " + view.Search + " actual=" + results.Count;
                    Check(results.Count == (int)test["count"], label);
                    if (test.ContainsKey("files"))
                        Check(results.Rows.Count(r => !r.Item.Folder) == (int)test["files"], label);
                    if (!view.Searching) Check(results.Counts[view.Scope] == results.Count, label);
                }
                Check(coverage.SetEquals(Rules.Order), "all scopes covered");
                Console.WriteLine("PASS " + tests.Length + " shared browsing scenarios");
            }
        }

        static void CheckRoots(Index index, Preferences prefs, string home, string phase, string file)
        {
            var all = new Results(index, prefs, new Filter());
            var moved = Path.Combine(home, @"Documents\Codex\2026-06-25\moved");
            if (index.Items.ContainsKey(moved))
            {
                var old = index.Items[Path.Combine(home, @"Archive\Codex\2026-06-25\same")];
                var current = index.Items[moved];
                var oldKey = Path.Combine(old.Path, @"outputs\kept.txt");
                var blocked = phase == "multi-protected" || phase == "multi-reused";
                Check(index.Meta.Reliable && !index.Plans.Any() && all.Count == (blocked ? 6 : 5), "workspace change totals");
                Check(!new ThreadPlan(current.Session, index.Locations).Folders.Any(t => Paths.Compare.Equals(t.Path, old.Path)),
                    "previous location excluded from cleanup");
                if (blocked)
                {
                    Check(old.Root && old.Session.Id == null && !current.OtherWorkspaces.Any(), "shared or replaced directory stays separate");
                    return;
                }
                Check(!old.Root && old.Parent == current && index.Items[oldKey].Session == current.Session &&
                    current.Session.Name == "再次改名" && current.Count == 2, "one session across workspaces");
                Check(DiskUsage.Measure(index.Locations, current.Session, current.OtherWorkspaces).Logical == 9, "combined disk usage");
                var results = new Results(index, prefs, new Filter { Search = "再次改名 kept.txt" });
                Check(results.Count == 1 && results.Rows.Last().Item.Id == oldKey, "old file searchable by current title");
                if (phase == "multi-moved") Check(results.Rows.Last().Starred, "favorites survive cwd changes");
                return;
            }
            Check(index.Meta.Available && index.Meta.Reliable && index.Meta.Live.Count == 5 && all.Count == 5 &&
                all.Counts["tree"] == 5 && index.Locations.Bases.Count == 3 && !index.Plans.Any(), "multiple roots");
            var first = index.Items[Path.Combine(home, @"Documents\Codex\2026-06-25\same")];
            var second = index.Items[Path.Combine(home, @"Archive\Codex\2026-06-25\same")];
            var key = Path.Combine(second.Path, @"outputs\kept.txt");
            string title = phase == "multi-initial" ? "同名" : phase == "multi-renamed" ? "首次改名" : "再次改名";
            Check(second.Title == title && first.Title == "同名" && first.Session.Id != second.Session.Id, "names by UUID");
            Check(index.Items[key].Session.Id == second.Session.Id && index.Items[key].Session.Name == title, "same file after rename");
            var usage = DiskUsage.Measure(index.Locations, first.Session);
            Check(!usage.Partial && usage.Files == 7 && usage.Logical == 30035 && usage.Allocated > 0, "disk total and hard links");
            Check(usage.Largest.Select(f => f.Bytes).SequenceEqual(new long[] {12000,6000,5000,4000,3000}), "five largest files");
            Check(DiskUsage.Measure(index.Locations, second.Session).Logical == 6, "other root");
            Check(DiskUsage.Measure(index.Locations, index.Roots.Single(r => r.Session.LinkOnly).Session).Logical == 6, "attachment only");
            var empty = DiskUsage.Measure(index.Locations, index.Roots.Single(r => r.Title == "空会话").Session);
            Check(empty.Allocated == 0 && !empty.Partial && empty.Largest.Count == 0, "empty session usage");
            var matches = new Results(index, prefs, new Filter { Search = title + " kept.txt" });
            Check(matches.Count == 1 && matches.Rows.Last().Item.Id == key, "search new title and file");
            Check(all.Rows.Single(r => r.Title == "空会话").Item.Count == 0, "empty on first launch");
            Check(index.Items.Values.Single(e => e.Name == "proof.png").Session.LinkOnly &&
                index.Items.Values.Any(e => e.Name == "paired.md") &&
                !index.Items.Values.Any(e => e.Name == "excluded.txt"), "only safe projectless attachments");
            if (phase == "multi-initial") prefs.Stars.Add(key);
            else Check(prefs.Stars.Contains(key, Paths.Compare) && prefs.Known.Any(s => s.Id == second.Session.Id), "persisted identity");
            prefs.Remember(index.Meta);
            prefs.Save(file);
        }

        static void Test(string home, string phase, string screens)
        {
            Check(home == Path.GetFullPath(@"Build\fixture") &&
                Paths.Within(home, AppDomain.CurrentDomain.BaseDirectory), "fixture boundary");
            var loc = new Locations(home, Path.Combine(home, @"Documents\Codex"), Path.Combine(home, ".codex"));
            var root = Path.Combine(loc.Base, @"2026-12-28\chat-0");
            var work = Path.Combine(root, "work");
            var file = Path.Combine(home, "preferences.json");
            var prefs = phase == "multi-hint" ? new Preferences() : Preferences.Load(file);
            var index = new Scanner(loc, prefs).Scan(new History());
            if (phase == "manage") { CheckManagement(loc, index); return; }
            if (phase.StartsWith("multi-")) { CheckRoots(index, prefs, home, phase, file); return; }
            if (phase == "remember") { Check(prefs.Remember(index.Meta), "initial history"); prefs.Save(file); return; }
            if (phase == "sample") { Interface(loc, prefs, index, screens, phase); return; }
            if (phase == "offline") { Check(!index.Meta.Available && !index.Plans.Any(), "locked or damaged"); return; }
            Check(index.Meta.Available, "read-only database");
            if (phase == "protected")
            {
                Check(!index.Plans.Any() && !index.Roots.Any(e => e.Session.Deleted), "protected");
                return;
            }
            if (phase == "hints")
            {
                var boot = new Scanner(loc, new Preferences()).Scan(new History());
                Check(boot.Plans.Count == 1 && boot.Plans.First().Value.Single().Area == "image" &&
                    boot.Items[boot.Plans.First().Key].Missing, "paired hints with no workspace");
                return;
            }
            var session = index.Items[root].Session;
            if (phase == "archive") { Check(session.State == "archived" && !index.Plans.Any(), "archive"); return; }
            if (phase == "deleted")
            {
                Check(session.Deleted && index.Plans.Count == 1 && index.Plans[root].Count == 3, "three targets");
                Check(new Results(index, prefs, new Filter { Scope = "deleted" }).Count == 1, "deleted filter");
                var targets = index.Plans[root];
                Check(targets.All(t => !t.Path.Contains("Desktop")), "external files excluded");
                Interface(loc, prefs, index, screens, phase);
                bool reached = false;
                var fake = new Target { Path = home, Area = "session", Identity = FolderIdentity.Read(home) };
                try { Cleanup.Execute(loc, session, new[] { targets[0], fake }, p => reached = true); }
                catch (IOException) { }
                Check(!reached, "entire selection verified first");
                Check(new RecycleSink().PreDeleteItem(0, IntPtr.Zero) < 0, "refuse permanent deletion");
                var pic = targets.Single(t => t.Area == "image");
                var trash = Path.Combine(home, "mock-trash");
                Cleanup.Execute(loc, session, new[] { pic }, p => Directory.Move(p, trash));
                Check(Directory.Exists(root) && Directory.Exists(trash) && !Directory.Exists(pic.Path), "selective move");
                Directory.Move(trash, pic.Path);
                int attempts = 0;
                try
                {
                    Cleanup.Execute(loc, session, targets, p => {
                        if (++attempts == 2) throw new IOException("test");
                        Directory.Move(p, trash);
                    });
                }
                catch (IOException) { }
                Check(attempts == 2 && Directory.Exists(trash) && Directory.Exists(pic.Path), "partial failure");
                Directory.Move(trash, root);
                Check(File.Exists(Path.Combine(home, @"Desktop\只读文件.txt")), "external untouched");
                return;
            }

            Check(index.Roots.Count == 13 && index.Meta.Reliable && index.HasHistory, "13 sessions, history");
            Shared(index);
            Check(index.SameContent(new Scanner(loc, prefs).Scan(new History())), "stable refresh");
            Check(index.Locations.Bases.SetEquals(new[] {loc.Base}), "deduplicated root");
            Check(session.Name == "整理访谈记录与自动化脚本" && !String.IsNullOrEmpty(session.Identity), "title + identity");
            Check(!index.Items.ContainsKey(work + @"\.hidden.py") && index.Items[work + @"\cache"].Lazy, "hidden and lazy");
            Check(index.Items[work + @"\alias"].Alias && !index.Items[work + @"\alias"].Folder, "junction");
            var report = DiskUsage.Measure(index.Locations, session);
            Check(!report.Partial && report.Files == 7 && report.Largest.Count == 5 &&
                report.Largest.All(f => Paths.Within(f.Path, root)), "exclude junctions and external files");
            Check(index.Items.Values.Any(e => e.Area == "image" && !e.Folder), "generated images");
            var links = index.Items.Values.Where(e => e.Linked).ToArray();
            Check(links.Length == 2 && links.Any(e => e.Missing && e.Origin == "文件变更记录")
                && links.Any(e => !e.Missing && e.Origin == "写入命令推断"), "only successful writes");
            var filter = new Filter();
            Check(new Results(index, prefs, filter).Count == 13, "known sessions remain visible when empty");
            prefs.SkipAutomation = true;
            Check(new Results(index, prefs, filter).Count == 12, "automation hidden");
            prefs.ShowEmpty = true;
            Check(new Results(index, prefs, filter).Count == 12, "empty visible");
            filter.Search = "整理 访谈纪要.md";
            Check(new Results(index, prefs, filter).Rows.Count(r => r.Item.Name == "访谈纪要.md") == 2, "multi-term search");
            filter.Search = "关键词.py";
            Check(new Results(index, prefs, filter).Rows.Count == 2, "external path");
            var parser = new Writes(loc);
            Check(parser.Destinations("pwsh.exe -NoProfile -Command \"Set-Content -LiteralPath '$HOME/Desktop/out.txt' -Value 1\"", root)
                .SetEquals(new[] { home + @"\Desktop\out.txt" }), "wrapped PowerShell");
            Check(!parser.Destinations("# echo 1 > $HOME/Desktop/c.txt\ncat <<'EOF'\necho 1 > $HOME/Desktop/in.txt\nEOF", root).Any(),
                "ignore comments and here-doc bodies");
            Check(parser.Destinations(@"Get-Content $HOME\Desktop\in.txt; Set-Content -Path '$HOME\Desktop\new file.txt' -Value 1; copy a $HOME\Desktop\b; echo 1 > outputs\a; echo 1 > $HOME\.ssh\x", root)
                .SetEquals(new[] { home + @"\Desktop\new file.txt", home + @"\Desktop\b" }), "PowerShell destinations");
            Check(Paths.Normalize(@"\\server\share") == null && Paths.Normalize(@"C:\temp\foo:bar") == null &&
                Paths.Normalize(@"C:\tmp\NUL.txt") == null && !loc.Workspace(root + @"\..\bad"), "unsafe paths");
            var options = new Preferences { Hidden = true };
            options.Opened.Add(work + @"\cache");
            options.Ignored.Add(links.Single(e => e.Missing).Id);
            var linked = root + Paths.Separator + home + @"\Desktop\自选文件夹";
            options.Links.Add(linked);
            options.Opened.Add(linked);
            var updated = new Scanner(loc, options).Scan(new History());
            Check(updated.Items.ContainsKey(work + @"\.hidden.py") && updated.Items.ContainsKey(work + @"\cache\slow.py")
                && updated.Items.ContainsKey(linked + @"\笔记.md") && !updated.Items.Values.Any(e => e.Missing), "manual links and deep folders");
            prefs = new Preferences();
            prefs.Links.Add(root + Paths.Separator + home + @"\Desktop\只读文件.txt");
            Check(prefs.Remember(index.Meta), "record sessions");
            prefs.Save(file);
            Check(Preferences.Load(file).Known.Count == 12, "remember after restart");
            Interface(loc, prefs, index, screens, phase);
        }
    }
}
