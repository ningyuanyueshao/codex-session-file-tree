import Foundation
import Darwin

enum ThreadAction: String, Sendable {
    case archive, unarchive, delete
    var label: String {
        switch self {
        case .archive: return "归档会话"
        case .unarchive: return "恢复会话"
        case .delete: return "永久删除"
        }
    }
}

struct ThreadProblem: LocalizedError {
    let errorDescription: String?
    init(_ text: String) { errorDescription = text }
    static let changed = ThreadProblem("会话、索引或目录已变化，无法核实归属。请刷新后重新选择。")
    static let unsupported = ThreadProblem("无法核对 Codex 返回的会话信息。请确认所选 Codex 程序与当前账号、版本和数据目录一致。")
}

struct ThreadPlan: Identifiable, Sendable, Equatable {
    let session: SessionInfo
    let cwd: String
    let folders: [CleanupFolder]
    var id: String { session.workspace }

    static func prepare(_ session: SessionInfo, loc: Locations) throws -> ThreadPlan {
        let catalog = SessionReader.read(loc)
        guard catalog.reliable, session.canOpen, let id = session.threadID, UUID(uuidString:id) != nil,
              catalog.sessions[session.workspace] == session,
              let cwd = catalog.workingDirectories[id.lowercased()] else { throw ThreadProblem.changed }
        return ThreadPlan(session:session, cwd:cwd, folders:CleanupPlan.candidates(session,loc:loc,catalog:catalog))
    }

    func validate(_ action: ThreadAction, selected: Set<String>, loc: Locations) throws {
        let fresh = try Self.prepare(session,loc:loc)
        let targets = folders.filter { selected.contains($0.path) }
        guard fresh.cwd == cwd, targets.count == selected.count, targets.allSatisfy(fresh.folders.contains),
              action == .delete || (selected.isEmpty && (action == .unarchive) == (session.state == .archived))
        else { throw ThreadProblem.changed }
    }

    // A transport failure is never retried. Re-read the index after an explicit
    // success, then pass only the originally reviewed identities to Cleanup.
    func apply(_ action: ThreadAction, selected: Set<String>, loc: Locations,
               send: (() throws -> Void) throws -> Void,
               move: (URL) throws -> Void = { try FileManager.default.trashItem(at:$0,resultingItemURL:nil) }) throws -> (SessionInfo,CleanupResult) {
        try validate(action,selected:selected,loc:loc)
        try send { try validate(action,selected:selected,loc:loc) }
        guard let id = session.threadID else { throw ThreadProblem.changed }
        for attempt in 0..<5 {
            if attempt > 0 { Thread.sleep(forTimeInterval:0.18) }
            let after = SessionReader.read(loc)
            guard after.available, after.valid else { continue }
            if action == .delete {
                guard !after.ids.contains(id.lowercased()) else { continue }
                var deleted = session
                deleted.state = .deleted
                deleted.deletionConfirmed = true
                if selected.isEmpty { return (deleted,CleanupResult()) }
                let plan = CleanupPlan(session:deleted,folders:folders)
                return (deleted,Cleanup.execute(plan,selected:selected,loc:loc,move:move))
            }
            if let updated = after.sessions[session.workspace], updated.threadID == id,
               updated.state == (action == .archive ? .archived : .active) { return (updated,CleanupResult()) }
        }
        throw ThreadProblem("Codex 已响应，但本机索引尚未确认结果。未清理文件，请先在 Codex 核对会话。")
    }
}

// A short-lived, local stdio connection. No shell, sockets or direct writes to
// the Codex database. Only a fixed method name and a validated UUID are sent.
enum CodexCLI {
    static func executable(custom: String?) -> URL? {
        let relative = ["ChatGPT.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex",
                        "Codex.app/Contents/Resources/codex", "Codex.app/Contents/Resources/codex-cli/CodexCLI.app/Contents/MacOS/codex"]
        let apps = ["/Applications",FileManager.default.homeDirectoryForCurrentUser.path+"/Applications"]
        let paths = custom.map { [$0] } ?? (apps.flatMap { dir in relative.map { dir+"/"+$0 } } +
            ["/opt/homebrew/bin/codex","/usr/local/bin/codex",FileManager.default.homeDirectoryForCurrentUser.path+"/.local/bin/codex"])
        return paths.first { $0.hasPrefix("/") && ($0 as NSString).lastPathComponent == "codex" &&
            FileManager.default.isExecutableFile(atPath:$0) }.map { URL(fileURLWithPath:$0) }
    }

    static func run(_ action: ThreadAction, plan: ThreadPlan, loc: Locations, executable: URL,
                    beforeWrite: () throws -> Void) throws {
        guard let id = plan.session.threadID, UUID(uuidString:id) != nil else { throw ThreadProblem.changed }
        let process = Process(), input = Pipe(), output = Pipe()
        process.executableURL = executable
        process.arguments = ["app-server","--listen","stdio://","-c","analytics.enabled=false"]
        process.currentDirectoryURL = loc.home
        process.environment = ["HOME":loc.home.path,"CODEX_HOME":loc.codex.path,"LANG":"en_US.UTF-8",
                               "PATH":"/usr/bin:/bin:/usr/sbin:/sbin:/opt/homebrew/bin:/usr/local/bin",
                               "TMPDIR":FileManager.default.temporaryDirectory.path]
        process.standardInput = input
        process.standardOutput = output
        process.standardError = FileHandle.nullDevice
        do { try process.run() }
        catch { throw ThreadProblem("无法启动 Codex。请在设置中选择可执行的 codex 命令行程序。") }
        let stdin = input.fileHandleForWriting, stdout = output.fileHandleForReading
        _ = fcntl(stdin.fileDescriptor, F_SETNOSIGPIPE, 1)
        defer {
            try? stdin.close()
            try? stdout.close()
            for _ in 0..<10 where process.isRunning { Thread.sleep(forTimeInterval:0.04) }
            if process.isRunning { process.terminate() }
        }

        typealias Object = [String:Any]
        var buffer = Data()
        func send(_ method: String, _ number: Int?, _ params:Object) throws {
            var request: Object = ["method":method,"params":params]
            if let n = number { request["id"] = n }
            var bytes = try JSONSerialization.data(withJSONObject:request)
            bytes.append(10)
            try stdin.write(contentsOf:bytes)
        }
        func call(_ name: String, _ n: Int, _ params:Object) throws -> Object {
            try send(name,n,params)
            let end = ProcessInfo.processInfo.systemUptime + 25
            while ProcessInfo.processInfo.systemUptime < end {
                if let newline = buffer.firstIndex(of:10) {
                    let line = buffer.prefix(upTo:newline)
                    buffer.removeSubrange(...newline)
                    guard let response = try JSONSerialization.jsonObject(with:line) as? Object else { throw ThreadProblem.unsupported }
                    if response["method"] != nil || response["id"] as? Int != n { continue }
                    if let error = response["error"] as? Object {
                        let message = (error["message"] as? String) ?? "接口不可用，请检查 Codex 版本。"
                        throw ThreadProblem("Codex 未完成请求。\n"+String(message.prefix(280)))
                    }
                    guard let result = response["result"] as? Object else { throw ThreadProblem.unsupported }
                    return result
                }
                var wait = pollfd(fd:stdout.fileDescriptor, events:Int16(POLLIN), revents:0)
                let ready = poll(&wait,1,300)
                if ready == 0 || (ready < 0 && errno == EINTR) { continue }
                guard ready > 0 else { break }
                var chunk = [UInt8](repeating:0,count:8192)
                let count = Darwin.read(stdout.fileDescriptor,&chunk,chunk.count)
                guard count > 0 else { break }
                buffer.append(contentsOf:chunk.prefix(count))
                guard buffer.count <= 8*1024*1024 else { throw ThreadProblem.unsupported }
            }
            throw ThreadProblem("Codex 连接中断或超时。请在 Codex 中核对结果，应用不会自动重试。")
        }

        let version = Bundle.main.object(forInfoDictionaryKey:"CFBundleShortVersionString") as? String ?? "dev"
        let hello = try call("initialize",1,["clientInfo":["name":"session_tree","version":version]])
        guard let base = hello["codexHome"] as? String, base.hasPrefix("/"),
              URL(fileURLWithPath:base).standardizedFileURL.path == loc.codex.standardizedFileURL.path else { throw ThreadProblem.unsupported }
        try send("initialized",nil,[:])
        let result = try call("thread/read",2,["threadId":id,"includeTurns":false])
        guard let thread = result["thread"] as? Object, (thread["id"] as? String)?.lowercased() == id.lowercased(),
              thread["ephemeral"] as? Bool == false, thread["projectId"] is NSNull || thread["projectId"] == nil,
              let cwd = thread["cwd"] as? String, cwd.hasPrefix("/"),
              URL(fileURLWithPath:cwd).standardizedFileURL.path == plan.cwd else { throw ThreadProblem.unsupported }
        guard let status = (thread["status"] as? Object)?["type"] as? String, ["notLoaded","idle"].contains(status)
        else { throw ThreadProblem("会话仍在运行或状态不明，请先回到 Codex 核对。") }
        try beforeWrite()
        _ = try call("thread/"+action.rawValue,3,["threadId":id])
    }
}
