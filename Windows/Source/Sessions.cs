using System;
using System.Collections.Generic;
using System.IO;
using System.Globalization;
using System.Linq;

namespace SessionTree
{
    sealed class Catalog
    {
        public bool Available, Valid;
        bool hasRows;
        public bool Reliable { get { return Valid && hasRows; } }
        public bool ContainsId(string id) { return ids.Contains(id); }
        public readonly Dictionary<string, Session> Live = new Dictionary<string, Session>(Paths.Compare);
        readonly Dictionary<string, Session> evidence = new Dictionary<string, Session>(Paths.Compare);
        readonly HashSet<string> ids = new HashSet<string>(Paths.Compare);
        readonly Dictionary<string, HashSet<string>> occupied = new Dictionary<string, HashSet<string>>(Paths.Compare);
        readonly HashSet<string> projects = new HashSet<string>(Paths.Compare);
        readonly HashSet<string> uncertain = new HashSet<string>(Paths.Compare);

        public static Catalog Read(Locations loc)
        {
            var result = new Catalog();
            var hints = SessionHints.Read(loc);
            foreach (var id in hints.Outputs.Keys)
                loc.Discover(hints.Paired(id), true);
            try
            {
                // Do not fall back to stale state if the newest database is locked or invalid.
                using (var db = new Database(Paths.Databases(loc.Codex, "state").First()))
                    result.Query(db, loc, hints);
                result.Valid &= hints.Reliable;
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
                        if (name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) name = Path.GetFileNameWithoutExtension(name);
                        if (name.Length >= 36 && Paths.IsId(name.Substring(name.Length - 36)))
                            result.ids.Add(name.Substring(name.Length - 36));
                    }
                if (names.Contains("session_index.jsonl"))
                    result.ApplyTitles(Path.Combine(loc.Codex, "session_index.jsonl"));
                result.AddHints(loc, hints);
            }
            catch (Exception) { result.Valid = false; }
            return result;
        }

        readonly HashSet<string> named = new HashSet<string>(Paths.Compare);

        // A rename can reach session_index.jsonl before the threads row. Resolve
        // only the label by ID. Never derive a path from the new title.
        void ApplyTitles(string file)
        {
            var json = Preferences.Json();
            var byId = Live.Values.ToLookup(s => s.Id, Paths.Compare);
            var applied = new Dictionary<string, DateTimeOffset>(Paths.Compare);
            foreach (string line in File.ReadLines(file))
            {
                if (String.IsNullOrWhiteSpace(line)) continue;
                var record = json.Deserialize<Dictionary<string, object>>(line);
                object raw;
                var id = record.TryGetValue("id", out raw) ? raw as string : null;
                if (!Paths.IsId(id)) { Valid = false; continue; }
                ids.Add(id);
                var label = record.TryGetValue("thread_name", out raw) ? raw as string : null;
                if (String.IsNullOrWhiteSpace(label)) continue;
                DateTimeOffset timestamp, previous;
                DateTimeOffset.TryParse(record.TryGetValue("updated_at", out raw) ? raw as string : null,
                    CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out timestamp);
                if (applied.TryGetValue(id, out previous) && previous > timestamp) continue;
                applied[id] = timestamp;
                foreach (var s in byId[id])
                    if (!named.Contains(id) || timestamp.ToUnixTimeSeconds() >= s.Updated)
                        s.Name = label.Trim().Split('\r','\n')[0];
            }
        }

        void Query(Database db, Locations loc, SessionHints hints)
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
            var hasName = cols.Contains("name") ? "length(trim(coalesce(name,'')))>0" : "0";
            var created = cols.Contains("created_at") ? "created_at" : "updated_at";
            var project = cols.Contains("project_id") ? "length(coalesce(project_id,''))>0" : "0";
            var sql = "SELECT cwd,id,substr(" + title + ",1,96),updated_at," + kind + "," + archived +
                ",(" + user + ")," + hasName + "," + created + "," + project + " FROM threads ORDER BY updated_at DESC,id";
            foreach (var row in db.Read(sql))
            {
                var id = row[1];
                ids.Add(id);
                if (row[6] == "0") continue;
                var path = Paths.Normalize(row[0]);
                var cwd = path;
                if (path != null) Record(occupied, path, id);
                if (!Paths.IsId(id) || row[9] != "0" ||
                    (row[4] != "user" && row[4] != "automation" && row[4] != "")) continue;

                string paired = hints.Paired(id);
                bool workspace = loc.Discover(path);
                if (paired != null && loc.Workspace(paired) && (!workspace || !Directory.Exists(path) && Paths.PlainDirectory(paired)))
                {
                    path = paired;
                    workspace = true;
                }
                if (!workspace && !hints.Projectless.Contains(id)) continue;
                // A legacy projectless thread can reference an arbitrary shared
                // cwd. Expose only its UUID-linked artifacts, never enumerate cwd.
                if (!workspace) path = "codex://threads/" + id;
                if (Live.ContainsKey(path)) continue;
                string label = row[2].Split('\r', '\n')[0].Trim();
                if (row[7] == "1") named.Add(id);
                long timestamp, birth;
                Int64.TryParse(row[3], out timestamp);
                Int64.TryParse(row[8], out birth);
                if (timestamp > 253402300799L) timestamp /= 1000;
                if (birth > 253402300799L) birth /= 1000;
                Live.Add(path, new Session {
                    Root = path, Id = id, Name = label.Length > 0 ? label : workspace ? Path.GetFileName(path) : id,
                    Updated = timestamp, Automation = row[4] == "automation", Source = loc.Codex, WorkingDirectory = cwd,
                    CreatedDay = !workspace && birth > 0 && birth <= 253402300799L
                        ? DateTimeOffset.FromUnixTimeSeconds(birth).LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null,
                    State = row[5] == "0" ? "active" : "archived",
                    Identity = workspace ? FolderIdentity.Read(path) ?? "" : null
                });
            }
            Valid = cols.Contains("archived");
            hasRows = ids.Any(Paths.IsId);
            if (db.Read("SELECT 1 FROM sqlite_master WHERE name='project_roots'").Any())
                foreach (var row in db.Read("SELECT path FROM project_roots"))
                {
                    string path = Paths.Normalize(row[0]);
                    if (path != null) projects.Add(path);
                    else if (row[0].Length > 0 && !row[0].StartsWith("/")) Valid = false;
                }
        }

        static void Record(Dictionary<string, HashSet<string>> map, string path, string id)
        {
            if (!map.ContainsKey(path)) map[path] = new HashSet<string>(Paths.Compare);
            map[path].Add(id);
        }
        void AddHints(Locations loc, SessionHints hints)
        {
            var owners = new Dictionary<string, HashSet<string>>(Paths.Compare);
            foreach (var pair in hints.Roots.Concat(hints.Outputs))
            foreach (string path in pair.Value.Where(loc.Workspace))
                Record(owners, path, pair.Key);
            foreach (var pair in owners)
            {
                string path = pair.Key, id = pair.Value.First();
                if (pair.Value.Count != 1 || !Paths.Compare.Equals(hints.Paired(id), path))
                {
                    uncertain.Add(path);
                    continue;
                }
                if (ids.Contains(id)) Record(occupied, path, id);
                // The output location can stay put when a later turn changes cwd.
                evidence[path] = new Session { Root = path, Id = id, Name = Path.GetFileName(path), Source = loc.Codex };
            }
        }

        public bool Protected(string path, string excludeId = null)
        {
            return uncertain.Contains(path) || projects.Any(p => Paths.Overlap(p, path)) ||
                occupied.Any(pair => Paths.Within(pair.Key, path) && pair.Value.Any(id => !Paths.Compare.Equals(id, excludeId)));
        }
        public bool Deleted(Locations loc, Session s)
        {
            if (!Available || !Valid || (!hasRows && !s.DeletionConfirmed) || s.State == "archived" || !loc.Workspace(s.Root) || !Paths.IsId(s.Id) || !Paths.Compare.Equals(loc.Codex, s.Source)
                || ids.Contains(s.Id) || uncertain.Contains(s.Root) || Protected(s.Root) || Live.ContainsKey(s.Root)) return false;
            Session hint;
            if (evidence.TryGetValue(s.Root, out hint) && !Paths.Compare.Equals(hint.Id, s.Id)) return false;
            if (s.Identity == null) return hint != null;
            return FolderIdentity.SameOrGone(s.Root, s.Identity);
        }

        public Dictionary<string, Session> Resolve(Locations loc, Preferences prefs, IDictionary<string, string> previous)
        {
            var known = new Dictionary<string, Session>(Live, Paths.Compare);
            var byId = Live.Values.Where(s => !s.LinkOnly).ToLookup(s => s.Id, Paths.Compare);
            foreach (var old in prefs.Known.Concat(evidence.Values))
            {
                if (!loc.Workspace(old.Root) || !Paths.IsId(old.Id) || known.ContainsKey(old.Root) || previous.ContainsKey(old.Root)
                    || !Paths.Compare.Equals(old.Source, loc.Codex)) continue;
                // Only group for browsing. Keep the actual cwd and cleanup roots
                // independent of remembered paths, even when their UUID agrees.
                Session hint;
                evidence.TryGetValue(old.Root, out hint);
                if (Reliable && !old.DeletionConfirmed && byId[old.Id].Count() == 1 &&
                    !Protected(old.Root, old.Id) && (hint == null || Paths.Compare.Equals(hint.Id, old.Id)))
                {
                    var current = byId[old.Id].First();
                    var identity = FolderIdentity.Read(old.Root);
                    if (identity != null && (identity == old.Identity || old == hint)
                        && !Paths.Overlap(current.Root, old.Root))
                    {
                        previous.Add(old.Root, current.Root);
                        continue;
                    }
                }
                var s = old.Copy();
                if (Deleted(loc, s)) s.State = "deleted";
                else { s.State = "unknown"; s.Id = null; }
                known[s.Root] = s;
            }
            return known;
        }
    }
}
