using System;
using System.Collections.Generic;
using System.Linq;

namespace SessionTree
{
    sealed class History
    {
        const string Sql = @"
            SELECT item_type,json_extract(item_json,'$.command'),json_extract(item_json,'$.cwd'),
                   json_extract(item_json,'$.savedPath'),
                   CASE WHEN item_type='fileChange' THEN (
                      SELECT json_group_array(coalesce(json_extract(value,'$.kind.move_path'),
                        json_extract(value,'$.kind.movePath'),json_extract(value,'$.path')))
                      FROM json_each(item_json,'$.changes')
                      WHERE coalesce(json_extract(value,'$.kind.type'),'') != 'delete'
                   ) END
            FROM thread_items WHERE thread_id=?1 AND item_type IN ('commandExecution','fileChange','imageGeneration')
              AND json_valid(item_json) AND json_extract(item_json,'$.status')='completed'
              AND coalesce(json_extract(item_json,'$.exitCode'),0)=0";
        string stamp;
        DateTime expires;
        Dictionary<string, string> cached;

        public Dictionary<string, string> Read(Locations loc, Catalog meta, bool force)
        {
            var key = loc.Codex + "|" + String.Join("|", loc.Bases.OrderBy(p => p, Paths.Compare)) + "|" +
                String.Join("|", meta.Live.Values.Select(s => s.Id + s.Root + s.Updated + s.Name));
            if (!force && stamp == key && expires > DateTime.UtcNow) return cached;
            var parser = new Writes(loc);
            var json = Preferences.Json();
            if (!meta.Available) return null;
            foreach (var file in Paths.Databases(loc.Codex, "thread_history"))
            {
                try
                {
                    var found = new Dictionary<string, string>(Paths.Compare);
                    using (var db = new Database(file))
                    foreach (var s in meta.Live.Values)
                    foreach (var row in db.Read(Sql, s.Id))
                    {
                        // One malformed command or JSON payload must not hide every
                        // other thread's valid associations from this database.
                        try
                        {
                            if (row[0] == "commandExecution")
                            {
                                foreach (string path in parser.Destinations(row[1], Paths.Normalize(row[2]) ?? s.Root))
                                {
                                    var id = s.Root + Paths.Separator + path;
                                    if (!found.ContainsKey(id)) found[id] = "写入命令推断";
                                }
                            }
                            else
                            {
                                var paths = row[0] == "fileChange" ? json.Deserialize<string[]>(row[4]) : new[] { row[3] };
                                foreach (string raw in paths)
                                {
                                    string path = parser.Outside(raw, s.Root);
                                    if (path != null) found[s.Root + Paths.Separator + path] = "文件变更记录";
                                }
                            }
                        }
                        catch (ArgumentException) { continue; }
                        catch (InvalidOperationException) { continue; }
                        catch (System.Text.RegularExpressions.RegexMatchTimeoutException) { continue; }
                        catch (System.IO.PathTooLongException) { continue; }
                    }
                    stamp = key;
                    expires = DateTime.UtcNow.AddMinutes(1);
                    return cached = found;
                }
                catch (Exception) { /* Some Windows builds lack JSON1 or the history schema. */ }
            }
            return null;
        }
    }
}
