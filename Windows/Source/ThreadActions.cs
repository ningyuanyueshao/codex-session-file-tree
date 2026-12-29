using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using JsonObject = System.Collections.Generic.Dictionary<string, object>;

namespace SessionTree
{
    enum ThreadAction { Archive, Unarchive, Delete }

    sealed class ThreadPlan
    {
        public readonly Session Thread;
        public readonly List<Target> Folders;
        const string Changed = "会话、索引或目录已变化，无法核实归属。请刷新后重新选择。";

        public ThreadPlan(Session session, Locations loc)
        {
            var meta = Catalog.Read(loc);
            Session current;
            if (!meta.Reliable || !session.CanOpen || !Paths.IsId(session.Id) || session.WorkingDirectory == null ||
                !meta.Live.TryGetValue(session.Root, out current) || current.Id != session.Id ||
                current.Name != session.Name || current.State != session.State || current.Updated != session.Updated ||
                current.Source != session.Source || current.Identity != session.Identity ||
                !Paths.Compare.Equals(current.WorkingDirectory, session.WorkingDirectory)) throw new IOException(Changed);
            Thread = session;
            Folders = Cleanup.Candidates(loc, meta, session);
        }

        void Validate(Locations loc, ThreadAction action, IList<Target> selected)
        {
            var current = new ThreadPlan(Thread, loc);
            if (!Enum.IsDefined(typeof(ThreadAction), action) ||
                (action != ThreadAction.Delete && (selected.Count > 0 || (action == ThreadAction.Unarchive) != (Thread.State == "archived"))) ||
                selected.Select(t => t.Path).Distinct(Paths.Compare).Count() != selected.Count ||
                !selected.All(t => Folders.Contains(t) && current.Folders.Any(c =>
                    c.Path == t.Path && c.Area == t.Area && c.Identity == t.Identity)))
                throw new IOException(Changed);
        }

        // Only the UI thread moves files, after both the RPC and a fresh
        // read-only catalog have confirmed deletion of the selected ID.
        public Session Apply(Locations loc, ThreadAction action, IList<Target> selected, Action<Action> send)
        {
            Validate(loc, action, selected);
            send(() => Validate(loc, action, selected));
            for (int attempt = 0; attempt < 5; attempt++)
            {
                if (attempt > 0) System.Threading.Thread.Sleep(180);
                var after = Catalog.Read(loc);
                if (!after.Valid || !after.Available) continue;
                if (action == ThreadAction.Delete)
                {
                    if (after.ContainsId(Thread.Id)) continue;
                    var deleted = Thread.Copy();
                    deleted.State = "deleted";
                    deleted.DeletionConfirmed = true;
                    return deleted;
                }
                Session updated;
                if (after.Live.TryGetValue(Thread.Root, out updated) && updated.Id == Thread.Id &&
                    updated.State == (action == ThreadAction.Archive ? "archived" : "active")) return updated;
            }
            throw new IOException("Codex 已响应，但本机索引尚未确认结果。请先在 Codex 核对会话。");
        }
    }

    static class CodexCLI
    {
        const string Unsupported = "无法核对 Codex 返回的会话信息。请确认所选程序与当前账号、版本和数据目录一致。";
        const string TimeoutMessage = "Codex 连接中断或超时。请先核对结果，应用不会自动重试。";

        static IEnumerable<string> RunningBinaries()
        {
            foreach (var process in Process.GetProcessesByName("codex"))
            using (process)
            {
                string path;
                try { path = process.MainModule.FileName; }
                catch (System.ComponentModel.Win32Exception) { continue; }
                catch (InvalidOperationException) { continue; }
                yield return path;
            }
        }

        // Desktop updates put the CLI in bin\<build hash>. A process name
        // alone is never a source of executable paths, only a tie-breaker.
        internal static IEnumerable<string> DesktopBinaries(string bin, IEnumerable<string> running)
        {
            if (!Paths.PlainChain(bin)) return new string[0];
            try
            {
                var candidates = new DirectoryInfo(bin).GetDirectories()
                    .Where(d => d.Name.Length >= 16 && d.Name.Length <= 64 && d.Name.All(Uri.IsHexDigit) &&
                        Paths.PlainDirectory(d.FullName))
                    .Select(d => new FileInfo(Path.Combine(d.FullName, "codex.exe")))
                    .Where(f => f.Exists && (f.Attributes & FileAttributes.ReparsePoint) == 0).ToArray();
                if (candidates.Length < 2) return candidates.Select(f => f.FullName);
                var active = new HashSet<string>(running, Paths.Compare);
                return candidates.OrderByDescending(f => active.Contains(f.FullName))
                    .ThenByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName, Paths.Compare)
                    .Select(f => f.FullName).ToArray();
            }
            catch (IOException) { return new string[0]; }
            catch (UnauthorizedAccessException) { return new string[0]; }
        }

        static IEnumerable<string> Candidates()
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var apps = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            var npm = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var bin = Path.Combine(local, @"OpenAI\Codex\bin");
            foreach (var path in DesktopBinaries(bin, RunningBinaries())) yield return path;
            yield return Path.Combine(bin, "codex.exe");
            yield return Path.Combine(local, @"Microsoft\WindowsApps\codex.exe");
            yield return Path.Combine(local, @"Programs\Codex\resources\codex.exe");
            yield return Path.Combine(apps, @"Codex\resources\codex.exe");
            yield return Path.Combine(home, @".local\bin\codex.exe");
            yield return Path.Combine(home, @"scoop\apps\codex\current\codex.exe");
            string arch = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") == "ARM64" ? "arm64" : "x64";
            var relative = @"vendor\" + (arch == "arm64" ? "aarch64" : "x86_64") + @"-pc-windows-msvc\codex\codex.exe";
            var package = Path.Combine(npm, @"npm\node_modules\@openai\codex");
            yield return Path.Combine(package, @"node_modules\@openai\codex-win32-" + arch, relative);
            yield return Path.Combine(package, relative);
        }

        public static string Executable(string custom)
        {
            IEnumerable<string> paths = custom == null ? Candidates() : new[] { custom };
            return paths.FirstOrDefault(path => Paths.Normalize(path) == path &&
                Paths.Compare.Equals(Path.GetFileName(path), "codex.exe") && File.Exists(path));
        }

        static object Field(JsonObject obj, string key)
        {
            object value;
            return obj != null && obj.TryGetValue(key, out value) ? value : null;
        }

        sealed class Rpc
        {
            readonly Process process;
            readonly System.Web.Script.Serialization.JavaScriptSerializer json = Preferences.Json();
            public Rpc(Process child) { process = child; }

            public void Send(object payload)
            {
                var bytes = Encoding.UTF8.GetBytes(json.Serialize(payload) + "\n");
                process.StandardInput.BaseStream.Write(bytes, 0, bytes.Length);
                process.StandardInput.BaseStream.Flush();
            }

            public JsonObject Call(int id, string method, object args)
            {
                Send(new { id = id, method = method, @params = args });
                var watch = Stopwatch.StartNew();
                while (watch.ElapsedMilliseconds < 25000)
                {
                    var read = process.StandardOutput.ReadLineAsync();
                    if (!read.Wait(Math.Max(1, 25000 - (int)watch.ElapsedMilliseconds)) || read.Result == null)
                        break;
                    if (read.Result.Length > 8 * 1024 * 1024) throw new IOException(Unsupported);
                    var response = json.Deserialize<JsonObject>(read.Result);
                    if (Field(response, "method") != null || !Object.Equals(Field(response, "id"), id)) continue;
                    if (Field(response, "error") != null)
                    {
                        var error = Field(response, "error") as JsonObject;
                        var detail = Field(error, "message") as string ?? "接口不可用，请检查 Codex 版本。";
                        throw new IOException("Codex 未完成请求。\n" + detail.Substring(0, Math.Min(detail.Length, 280)));
                    }
                    var result = Field(response, "result") as JsonObject;
                    if (result == null) throw new IOException(Unsupported);
                    return result;
                }
                throw new IOException(TimeoutMessage);
            }
        }

        public static void Run(ThreadAction action, ThreadPlan plan, Locations loc, string executable, Action beforeWrite)
        {
            var id = plan.Thread.Id;
            if (!Paths.IsId(id)) throw new IOException(Unsupported);
            var start = new ProcessStartInfo(executable, "app-server --listen stdio:// -c analytics.enabled=false") {
                WorkingDirectory = loc.Home, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardInput = true, RedirectStandardError = true, RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            start.EnvironmentVariables["CODEX_HOME"] = loc.Codex;
            start.EnvironmentVariables.Remove("CODEX_THREAD_ID");
            using (var process = new Process { StartInfo = start })
            {
                if (!process.Start()) throw new IOException("无法启动 Codex 命令行程序。");
                try
                {
                    process.BeginErrorReadLine();
                    var rpc = new Rpc(process);
                    var version = typeof(CodexCLI).Assembly.GetName().Version.ToString(3);
                    var hello = rpc.Call(1, "initialize", new { clientInfo = new { name = "session_tree", version = version } });
                    if (!Paths.Compare.Equals(Paths.Normalize(Field(hello, "codexHome") as string), loc.Codex))
                        throw new IOException(Unsupported);
                    rpc.Send(new { method = "initialized", @params = new JsonObject() });
                    var result = rpc.Call(2, "thread/read", new { threadId = id, includeTurns = false });
                    var thread = Field(result, "thread") as JsonObject;
                    if (!Paths.Compare.Equals(Field(thread, "id") as string, id) || !Object.Equals(Field(thread, "ephemeral"), false) ||
                        Field(thread, "projectId") != null || !Paths.Compare.Equals(Paths.Normalize(Field(thread, "cwd") as string), plan.Thread.WorkingDirectory))
                        throw new IOException(Unsupported);
                    var status = Field(Field(thread, "status") as JsonObject, "type") as string;
                    if (status != "idle" && status != "notLoaded") throw new IOException("会话仍在运行或状态不明，请先回到 Codex 核对。");
                    beforeWrite();
                    rpc.Call(3, "thread/" + action.ToString().ToLowerInvariant(), new { threadId = id });
                }
                finally
                {
                    try { process.StandardInput.Close(); } catch (IOException) { }
                    if (!process.WaitForExit(750)) { try { process.Kill(); } catch (InvalidOperationException) { } }
                }
            }
        }
    }
}
