using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace SessionTree
{
    // Newer desktop builds store hints in settings, older builds in JSON.
    // Keep them keyed by UUID. A root hint is not a session directory on its own.
    sealed class SessionHints
    {
        public readonly HashSet<string> Projectless = new HashSet<string>(Paths.Compare);
        public readonly Dictionary<string, HashSet<string>> Roots = new Dictionary<string, HashSet<string>>(Paths.Compare);
        public readonly Dictionary<string, HashSet<string>> Outputs = new Dictionary<string, HashSet<string>>(Paths.Compare);
        public bool Reliable = true;

        static bool Is(string key, string name)
        {
            return key == name || key.StartsWith("electron-owner-value:" + name + ":", StringComparison.Ordinal);
        }

        void Add(string key, object value)
        {
            if (Is(key, "projectless-thread-ids"))
            {
                var list = value as IEnumerable;
                if (list != null)
                    foreach (object id in list) if (Paths.IsId(id as string)) Projectless.Add((string)id);
                return;
            }
            bool root = Is(key, "thread-workspace-root-hints");
            if (!root && !Is(key, "thread-projectless-output-directories")) return;
            var records = value as Dictionary<string, object>;
            if (records == null) return;
            foreach (var entry in records)
            {
                if (!Paths.IsId(entry.Key)) continue;
                string p = Paths.Normalize(entry.Value as string);
                if (p == null) continue;
                if (!root)
                {
                    if (!Paths.Compare.Equals(Path.GetFileName(p), "outputs")) continue;
                    p = Path.GetDirectoryName(p);
                    if (Locations.BaseOf(p) == null) continue;
                }
                var map = root ? Roots : Outputs;
                if (!map.ContainsKey(entry.Key)) map[entry.Key] = new HashSet<string>(Paths.Compare);
                map[entry.Key].Add(p);
            }
        }

        public string Paired(string id)
        {
            HashSet<string> dirs, roots;
            if (!Outputs.TryGetValue(id, out dirs) || dirs.Count != 1 ||
                !Roots.TryGetValue(id, out roots) || roots.Count != 1) return null;
            string path = dirs.First();
            return roots.Contains(path) || roots.Contains(Locations.BaseOf(path)) ? path : null;
        }

        public static SessionHints Read(Locations loc)
        {
            var hints = new SessionHints();
            var json = Preferences.Json();
            string sqlite = Path.Combine(loc.Codex, ".codex-global-state.sqlite");
            string legacy = Path.Combine(loc.Codex, ".codex-global-state.json");
            bool found = false;
            try
            {
                if (File.Exists(sqlite))
                using (var db = new Database(sqlite))
                foreach (var row in db.Read(@"SELECT key,value FROM settings WHERE
                    key IN ('thread-workspace-root-hints','thread-projectless-output-directories','projectless-thread-ids')
                    OR key LIKE 'electron-owner-value:thread-workspace-root-hints:%'
                    OR key LIKE 'electron-owner-value:thread-projectless-output-directories:%'
                    OR key LIKE 'electron-owner-value:projectless-thread-ids:%'"))
                {
                    hints.Add(row[0], json.DeserializeObject(row[1]));
                    found = true;
                }
                if (!found && File.Exists(legacy))
                    foreach (var pair in json.Deserialize<Dictionary<string, object>>(File.ReadAllText(legacy)))
                        hints.Add(pair.Key, pair.Value);
            }
            catch (Exception) { hints.Reliable = false; }
            return hints;
        }
    }
}
