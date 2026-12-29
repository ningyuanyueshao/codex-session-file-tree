using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;

namespace SessionTree
{
    static partial class Checks
    {
        const string FixtureId = "aaaa0000-1111-4444-8888-000000000000";

        // The test executable impersonates a local stdio server, using only
        // pre-generated snapshots under the temporary test home.
        static int MockCodex()
        {
            // The runner starts this child with CreateNoWindow. Use the two
            // redirected pipes directly, without setting a console code page.
            var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8);
            var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var json = Preferences.Json();
            int pending = 1;
            try { return Serve(input, output, ref pending); }
            catch (Exception ex)
            {
                output.WriteLine(json.Serialize(new { id = pending, error = new { message = "Mock failed: " + ex.Message } }));
                return 2;
            }
        }

        static int Serve(TextReader input, TextWriter output, ref int pending)
        {
            string home = Directory.GetCurrentDirectory();
            string db = Path.Combine(home, ".codex");
            if (!Paths.Within(home, AppDomain.CurrentDomain.BaseDirectory) ||
                !home.EndsWith(@"\Build\fixture") || !Paths.Compare.Equals(db, Environment.GetEnvironmentVariable("CODEX_HOME")) ||
                !File.Exists(Path.Combine(db, "archive.mock"))) throw new InvalidOperationException("mock fixture boundary");
            var json = Preferences.Json();
            string line;
            while ((line = input.ReadLine()) != null)
            {
                var request = json.Deserialize<Dictionary<string, object>>(line);
                string method = (string)request["method"];
                if (method == "initialized") continue;
                pending = (int)request["id"];
                object result;
                if (method == "initialize") result = new { codexHome = db };
                else
                {
                    var args = (Dictionary<string, object>)request["params"];
                    Check((string)args["threadId"] == FixtureId, "expected id");
                    if (method == "thread/read")
                    {
                        Check(!(bool)args["includeTurns"], "no messages");
                        result = new { thread = new { id = FixtureId, ephemeral = false,
                            cwd = Path.Combine(home, @"Documents\Codex\2026-12-28\chat-0"),
                            status = new { type = File.Exists(Path.Combine(db, "busy")) ? "active" : "notLoaded" } } };
                    }
                    else
                    {
                        Check(new[] {"thread/archive", "thread/unarchive", "thread/delete"}.Contains(method), "allowed request");
                        File.Copy(Path.Combine(db, method.Substring(7) + ".mock"), Path.Combine(db, "state_5.sqlite"), true);
                        result = new Dictionary<string, object>();
                    }
                }
                output.WriteLine(json.Serialize(new { id = pending, result = result }));
            }
            return 0;
        }

        static void CheckDesktopCLI(string home)
        {
            var bin = Path.Combine(home, @"OpenAI\Codex\bin");
            Check(!CodexCLI.DesktopBinaries(bin, new string[0]).Any(), "missing CLI directory");
            var files = new[] { "0000000000000000", "deadbeef12345678", "unrelated-folder" }
                .Select(d => Path.Combine(Directory.CreateDirectory(Path.Combine(bin, d)).FullName, "codex.exe")).ToArray();
            foreach (var file in files) File.WriteAllText(file, "fixture");
            File.SetLastWriteTimeUtc(files[0], DateTime.UtcNow.AddDays(-1));
            var running = new[] { files[2], files[0].ToUpperInvariant() };
            Check(CodexCLI.DesktopBinaries(bin, running).SequenceEqual(new[] { files[0], files[1] }), "prefer running desktop CLI");
            Check(CodexCLI.DesktopBinaries(bin, new string[0]).First() == files[1], "newest installed desktop CLI");
            Check(CodexCLI.Executable(files[0]) == files[0] && CodexCLI.Executable(Path.Combine(home, "codex.exe")) == null,
                  "respect explicit CLI selection");
            Console.WriteLine("PASS versioned CLI discovery");
        }

        static void CheckManagement(Locations loc, Index index)
        {
            CheckDesktopCLI(loc.Home);
            var session = index.Roots.Single().Session;
            var exe = Assembly.GetExecutingAssembly().Location;
            var plan = new ThreadPlan(session, loc);
            Check(plan.Folders.Count == 2, "two reviewed roots");
            bool blocked = false;
            try { plan.Apply(loc, ThreadAction.Archive, plan.Folders, check => { throw new Exception("unexpected mutation"); }); }
            catch (IOException) { blocked = true; }
            Check(blocked, "cannot combine archive and cleanup");
            var busy = Path.Combine(loc.Codex, "busy");
            File.WriteAllText(busy, "active");
            blocked = false;
            try { plan.Apply(loc, ThreadAction.Delete, plan.Folders, check => CodexCLI.Run(ThreadAction.Delete, plan, loc, exe, check)); }
            catch (IOException ex) { if (!ex.Message.Contains("仍在运行")) throw; blocked = true; }
            Check(blocked && Catalog.Read(loc).Live.Count == 1, "busy thread");
            File.Delete(busy);
            // A successful reply alone is insufficient if the ID is still live.
            blocked = false;
            try { plan.Apply(loc, ThreadAction.Delete, plan.Folders, check => check()); }
            catch (IOException ex) { if (!ex.Message.Contains("索引尚未确认")) throw; blocked = true; }
            Check(blocked && plan.Folders.All(t => Directory.Exists(t.Path)), "stale index blocks cleanup");
            foreach (var action in new[] { ThreadAction.Archive, ThreadAction.Unarchive, ThreadAction.Archive, ThreadAction.Delete })
            {
                plan = new ThreadPlan(session, loc);
                var chosen = plan.Folders.Where(t => action == ThreadAction.Delete && t.Area == "image").ToList();
                session = plan.Apply(loc, action, chosen, check => CodexCLI.Run(action, plan, loc, exe, check));
                Check(session.State == (action == ThreadAction.Archive ? "archived" :
                    action == ThreadAction.Delete ? "deleted" : "active"), "confirmed index");
                if (action != ThreadAction.Delete) continue;
                Check(session.DeletionConfirmed && chosen.Count == 1, "last thread explicitly deleted");
                Cleanup.Execute(loc, session, chosen, path => Directory.Move(path, Path.Combine(loc.Home, "fake-trash")));
                Check(File.Exists(Path.Combine(loc.Home, @"fake-trash\mock.png")) &&
                    File.Exists(Path.Combine(session.Root, "keep.txt")), "only selected image directory moved");
            }
        }
    }
}
