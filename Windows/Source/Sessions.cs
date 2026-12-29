using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace SessionTree
{
    sealed class Catalog
    {
        public bool Available, Reliable;
        public readonly Dictionary<string, Session> Live = new Dictionary<string, Session>(Paths.Compare);
        readonly Dictionary<string, Session> evidence = new Dictionary<string, Session>(Paths.Compare);
        readonly HashSet<string> ids = new HashSet<string>(Paths.Compare);
        readonly HashSet<string> occupied = new HashSet<string>(Paths.Compare);
        readonly HashSet<string> projects = new HashSet<string>(Paths.Compare);
        readonly HashSet<string> uncertain = new HashSet<string>(Paths.Compare);

        public static Catalog Read(Locations loc)
        {
            var result = new Catalog();
            try
            {
                // Do not fall back to stale state if the newest database is locked or invalid.
                using (var db = new Database(Paths.Databases(loc.Codex, "state").First()))
                    result.Query(db, loc);
                result.Available = true;
            }
            catch (Exception) { return new Catalog(); }

            try
            {
                var names = new HashSet<string>(Directory.GetFileSystemEntries(loc.Codex).Select(Path.GetFileName), Paths.Compare);
                if (names.Contains("archived_sessions"))
                    foreach (string file in Directory.GetFileSystemEntries(Path.Combine(loc.Codex, "archived_sessions")))
                    {
                        string name = Path.GetFileNameWithoutExtension(file);
                        if (name.Length >= 36 && Paths.IsId(name.Substring(name.Length - 36)))
                            result.ids.Add(name.Substring(name.Length - 36));
                    }
                var json = Preferences.Json();
                if (names.Contains("session_index.jsonl"))
                    foreach (string line in File.ReadLines(Path.Combine(loc.Codex, "session_index.jsonl")))
                    {
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        var record = json.Deserialize<Dictionary<string, object>>(line);
                        string id = record["id"] as string;
                        if (!Paths.IsId(id)) result.Reliable = false;
                        else result.ids.Add(id);
                    }
                if (names.Contains(".codex-global-state.json"))
                {
                    var state = json.Deserialize<Dictionary<string, object>>(
                        File.ReadAllText(Path.Combine(loc.Codex, ".codex-global-state.json")));
                    result.AddHints(loc, state);
                }
            }
            catch (Exception) { result.Reliable = false; }
            return result;
        }

        void Query(Database db, Locations loc)
        {
            var cols = new HashSet<string>(db.Read("PRAGMA table_info(threads)").Select(r => r[1]));
            if (!new[] { "id", "cwd", "updated_at" }.All(cols.Contains)) throw new InvalidDataException();
            var fields = new[] { "name", "title" }.Where(cols.Contains).Select(c => "nullif(trim(" + c + "), '')").ToArray();
            var title = fields.Length == 0 ? "''" : "coalesce(" + String.Join(",", fields) + ",'')";
            string kind = cols.Contains("thread_source") ? "coalesce(thread_source,'user')" : "'user'";
            string archived = cols.Contains("archived") ? "coalesce(archived,0)" : "0";
            string user = kind + " NOT IN ('guardian_review','subagent')";
            if (cols.Contains("source")) user += " AND coalesce(source,'') NOT LIKE '%subagent%'";
            if (cols.Contains("agent_path")) user += " AND coalesce(agent_path,'')=''";
            var sql = @"SELECT cwd,id,CASE WHEN instr(lower(replace(cwd,'/','\')),lower(?1))>0 THEN substr(" +
                title + ",1,96) ELSE '' END,updated_at," + kind + "," + archived + ",(" + user + ") FROM threads ORDER BY updated_at DESC";
            foreach (var row in db.Read(sql, loc.Base.TrimEnd('\\') + "\\"))
            {
                ids.Add(row[1]);
                if (row[6] == "0") continue;
                var path = Paths.Normalize(row[0]);
                if (path == null) continue;
                occupied.Add(path);
                if (!loc.Workspace(path) || !Paths.IsId(row[1]) || Live.ContainsKey(path)
                    || (row[4] != "user" && row[4] != "automation" && row[4] != "")) continue;
                string label = row[2].Split('\r', '\n')[0].Trim();
                long timestamp;
                Int64.TryParse(row[3], out timestamp);
                if (timestamp > 253402300799L) timestamp /= 1000;
                Live.Add(path, new Session {
                    Root = path, Id = row[1], Name = label.Length > 0 ? label : Path.GetFileName(path),
                    Updated = timestamp, Automation = row[4] == "automation", Source = loc.Codex,
                    State = row[5] == "0" ? "active" : "archived", Identity = FolderIdentity.Read(path) ?? ""
                });
            }
            Reliable = cols.Contains("archived") && ids.Any(Paths.IsId);
            if (db.Read("SELECT 1 FROM sqlite_master WHERE name='project_roots'").Any())
                foreach (var row in db.Read("SELECT path FROM project_roots"))
                {
                    string path = Paths.Normalize(row[0]);
                    if (path != null) projects.Add(path);
                    else if (row[0].Length > 0 && !row[0].StartsWith("/")) Reliable = false;
                }
        }

        static void Record(Dictionary<string, HashSet<string>> map, string path, string id)
        {
            if (!map.ContainsKey(path)) map[path] = new HashSet<string>(Paths.Compare);
            map[path].Add(id);
        }
        static bool HintKey(string key, string name)
        {
            return key == name || key.StartsWith("electron-owner-value:" + name + ":", StringComparison.Ordinal);
        }

        void AddHints(Locations loc, Dictionary<string, object> state)
        {
            var roots = new Dictionary<string, HashSet<string>>(Paths.Compare);
            var outputs = new Dictionary<string, HashSet<string>>(Paths.Compare);
            var baseIds = new HashSet<string>(Paths.Compare);
            foreach (var pair in state)
            {
                bool root = HintKey(pair.Key, "thread-workspace-root-hints");
                if (!root && !HintKey(pair.Key, "thread-projectless-output-directories")) continue;
                var records = pair.Value as Dictionary<string, object>;
                if (records == null) continue;
                foreach (var item in records)
                {
                    if (!Paths.IsId(item.Key)) continue;
                    string path = Paths.Normalize(item.Value as string);
                    if (path == null) continue;
                    if (root && Paths.Compare.Equals(path, loc.Base)) baseIds.Add(item.Key);
                    if (root && loc.Workspace(path)) Record(roots, path, item.Key);
                    if (!root && Paths.Compare.Equals(Path.GetFileName(path), "outputs") && loc.Workspace(Path.GetDirectoryName(path)))
                        Record(outputs, Path.GetDirectoryName(path), item.Key);
                }
            }
            foreach (var pair in outputs)
                foreach (string id in pair.Value.Where(baseIds.Contains)) Record(roots, pair.Key, id);
            foreach (var pair in roots)
            {
                var path = pair.Key;
                if (pair.Value.Count != 1 || !outputs.ContainsKey(path) || !outputs[path].SetEquals(pair.Value))
                {
                    uncertain.Add(path);
                    continue;
                }
                var id = pair.Value.First();
                if (ids.Contains(id)) occupied.Add(path);
                else evidence[path] = new Session { Root = path, Id = id, Name = Path.GetFileName(path), Source = loc.Codex };
            }
        }

        public bool Protected(string path)
        {
            return projects.Any(p => Paths.Overlap(p, path)) || occupied.Any(p => Paths.Within(p, path));
        }
        public bool Deleted(Locations loc, Session s)
        {
            if (!Available || !Reliable || s.State == "archived" || !loc.Workspace(s.Root) || !Paths.IsId(s.Id) || !Paths.Compare.Equals(loc.Codex, s.Source)
                || ids.Contains(s.Id) || uncertain.Contains(s.Root) || Protected(s.Root) || Live.ContainsKey(s.Root)) return false;
            Session hint;
            if (evidence.TryGetValue(s.Root, out hint) && !Paths.Compare.Equals(hint.Id, s.Id)) return false;
            if (s.Identity == null) return hint != null;
            return FolderIdentity.SameOrGone(s.Root, s.Identity);
        }

        public Dictionary<string, Session> Resolve(Locations loc, Preferences prefs)
        {
            var known = new Dictionary<string, Session>(Live, Paths.Compare);
            foreach (var old in prefs.Known.Concat(evidence.Values))
            {
                if (!loc.Workspace(old.Root) || !Paths.IsId(old.Id) || known.ContainsKey(old.Root)
                    || !Paths.Compare.Equals(old.Source, loc.Codex)) continue;
                var s = old.Copy();
                if (Deleted(loc, s)) s.State = "deleted";
                else { s.State = "unknown"; s.Id = null; }
                known[s.Root] = s;
            }
            return known;
        }
    }
}
