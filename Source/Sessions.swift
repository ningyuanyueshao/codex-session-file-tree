import Foundation
import SQLite3

struct Locations: Sendable {
    var home = FileManager.default.homeDirectoryForCurrentUser
    var base: URL { home.appendingPathComponent("Documents/Codex", isDirectory: true) }
    var codex: URL { home.appendingPathComponent(".codex", isDirectory: true) }
    var images: URL { codex.appendingPathComponent("generated_images", isDirectory: true) }
    var visualizations: URL { codex.appendingPathComponent("visualizations", isDirectory: true) }
    func isWorkspace(_ path:String) -> Bool {
        let parts = path.dropFirst(base.path.count+1).split(separator:"/",omittingEmptySubsequences:false)
        return path.hasPrefix(base.path+"/") && parts.count == 2 &&
            String(parts[0]).range(of:#"^[0-9]{4}-[0-9]{2}-[0-9]{2}$"#,options:.regularExpression) != nil &&
            !parts[1].isEmpty && !parts[1].hasPrefix(".") && !path.contains("\0") &&
            URL(fileURLWithPath:path,isDirectory:true).standardizedFileURL.path == path
    }
    func managedFolders(_ s:SessionInfo) -> [(URL,Area)] {
        guard let id = s.threadID, UUID(uuidString:id) != nil, isWorkspace(s.workspace) else { return [] }
        let datePath = s.day.replacingOccurrences(of:"-",with:"/")
        return [(URL(fileURLWithPath:s.workspace,isDirectory:true),.session),
                (images.appendingPathComponent(id,isDirectory:true),.image),
                (visualizations.appendingPathComponent(datePath+"/"+id,isDirectory:true),.visualization)]
    }
}

enum SessionState: String, Codable, Sendable { case active, archived, deleted, unknown }
struct SessionInfo: Hashable, Sendable, Codable {
    let workspace: String
    var threadID: String?
    var name: String
    var updated: Date
    var automation = false
    var state: SessionState = .active
    var folderIdentity: String?
    var stillOwnsDirectory: Bool {
        guard let previous = folderIdentity else { return true }
        guard let folder = CleanupFolder.inspect(URL(fileURLWithPath:workspace,isDirectory:true),area:.session) else {
            return !FileManager.default.fileExists(atPath:workspace)
        }
        return previous == folder.fingerprint
    }
    var day: String { URL(fileURLWithPath:workspace,isDirectory:true).deletingLastPathComponent().lastPathComponent }
    var folder: String { (workspace as NSString).lastPathComponent }
    var id: String { workspace }
    var deleted: Bool { state == .deleted }
    var canOpen: Bool { threadID != nil && (state == .active || state == .archived) }
}

struct SessionCatalog: Sendable {
    var sessions = [String:SessionInfo]()
    var available = false
    var reliable = false
    var ids = Set<String>()
    var occupied = Set<String>()
    var projects = Set<String>()
    var evidence = [String:SessionInfo]()
    var uncertain = Set<String>()

    func protected(_ path:String) -> Bool {
        let key = path.lowercased()
        if projects.contains(where:{ $0 == key || $0.hasPrefix(key+"/") || key.hasPrefix($0+"/") }) { return true }
        return occupied.contains(where:{ $0 == key || $0.hasPrefix(key+"/") })
    }
    func isDeleted(_ s:SessionInfo) -> Bool {
        guard available, reliable, let id = s.threadID?.lowercased(), !uncertain.contains(s.workspace),
              !ids.contains(id), sessions[s.workspace] == nil, !protected(s.workspace) else { return false }
        if let old = evidence[s.workspace], old.threadID?.lowercased() != id { return false }
        return true
    }

    // An unmatched folder by itself is never evidence of deletion. Use a
    // previous observed mapping or Codex's paired path and output hints.
    func resolved(_ loc:Locations, remembered:[String:SessionInfo]) -> [String:SessionInfo] {
        var result = sessions
        let past = evidence.merging(remembered) { _, previous in previous }
        for (p,var s) in past where result[p] == nil {
            guard s.workspace == p, loc.isWorkspace(p), let id = s.threadID, UUID(uuidString:id) != nil else { continue }
            if isDeleted(s) && s.stillOwnsDirectory {
                s.state = .deleted
            } else {
                s.state = .unknown
                s.threadID = nil
            }
            result[p] = s
        }
        return result
    }
}

enum SessionReader {
    static func read(_ loc: Locations) -> SessionCatalog {
        guard let files = try? FileManager.default.contentsOfDirectory(at:loc.codex,includingPropertiesForKeys:nil),
              let current = files.filter({ $0.lastPathComponent.range(of:#"^state_[0-9]+\.sqlite$"#, options:.regularExpression) != nil })
                .max(by:{ $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }),
              var catalog = query(current,loc:loc) else { return SessionCatalog() }
        let archive = loc.codex.appendingPathComponent("archived_sessions")
        if files.contains(where:{ $0.lastPathComponent == "archived_sessions" }) {
            if let list = try? FileManager.default.contentsOfDirectory(atPath:archive.path) {
                for file in list {
                    let id = String((file as NSString).deletingPathExtension.suffix(36))
                    if UUID(uuidString:id) != nil { catalog.ids.insert(id.lowercased()) }
                }
            } else { catalog.reliable = false }
        }
        if files.contains(where:{ $0.lastPathComponent == "session_index.jsonl" }) {
            let url = loc.codex.appendingPathComponent("session_index.jsonl")
            if let data = try? Data(contentsOf:url) {
                struct Item:Decodable { let id:String }
                let decoder = JSONDecoder()
                for line in data.split(separator:10) {
                    if let item = try? decoder.decode(Item.self,from:line) { catalog.ids.insert(item.id.lowercased()) }
                    else { catalog.reliable = false }
                }
            } else { catalog.reliable = false }
        }
        addHints(loc,to:&catalog)
        return catalog
    }

    private static func addHints(_ loc:Locations,to catalog:inout SessionCatalog) {
        let url = loc.codex.appendingPathComponent(".codex-global-state.json")
        guard let raw = try? Data(contentsOf:url),
              let state = try? JSONSerialization.jsonObject(with:raw) as? [String:Any] else { return }
        var roots = [String:Set<String>](), baseIDs = Set<String>(), outputs = [String:Set<String>]()
        for (key,value) in state {
            let isRoot = key == "thread-workspace-root-hints" || key.hasPrefix("electron-owner-value:thread-workspace-root-hints:")
            let isOutput = key == "thread-projectless-output-directories" || key.hasPrefix("electron-owner-value:thread-projectless-output-directories:")
            guard isRoot || isOutput, let dict = value as? [String:Any] else { continue }
            for (id,x) in dict {
                guard UUID(uuidString:id) != nil, let p = x as? String else { continue }
                if isRoot && p == loc.base.path { baseIDs.insert(id) }
                if isRoot && loc.isWorkspace(p) { roots[p,default:[]].insert(id) }
                if isOutput && p.hasSuffix("/outputs") { outputs[String(p.dropLast(8)),default:[]].insert(id) }
            }
        }
        for (p,ids) in outputs where loc.isWorkspace(p) {
            roots[p,default:[]].formUnion(ids.intersection(baseIDs))
        }
        for (p,ids) in roots {
            guard ids.count == 1, let id = ids.first, outputs[p] == ids else { catalog.uncertain.insert(p); continue }
            if catalog.ids.contains(id.lowercased()) { catalog.occupied.insert(p.lowercased()); continue }
            let fallback = SessionInfo(workspace:p,threadID:id,name:(p as NSString).lastPathComponent,updated:.distantPast)
            catalog.evidence[p] = fallback
        }
    }
    private static func query(_ url: URL,loc: Locations) -> SessionCatalog? {
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        guard sqlite3_open_v2(url.path, &db, SQLITE_OPEN_READONLY | SQLITE_OPEN_NOMUTEX, nil) == SQLITE_OK else { return nil }
        sqlite3_busy_timeout(db,350)
        guard sqlite3_exec(db,"PRAGMA query_only=ON; BEGIN",nil,nil,nil) == SQLITE_OK else { return nil }
        defer { sqlite3_exec(db,"ROLLBACK",nil,nil,nil) }
        var info: OpaquePointer?
        guard sqlite3_prepare_v2(db,"PRAGMA table_info(threads)",-1,&info,nil) == SQLITE_OK else { return nil }
        var columns = Set<String>()
        while sqlite3_step(info) == SQLITE_ROW {
            if let key = sqlite3_column_text(info,1) { columns.insert(String(cString:key)) }
        }
        sqlite3_finalize(info)
        guard ["id","cwd","updated_at"].allSatisfy(columns.contains) else { return nil }
        let label = ["name","title"].filter(columns.contains).map { "nullif(trim(\($0)), '')" } + ["''"]
        let labelExpr = label.count > 1 ? "coalesce(" + label.joined(separator:", ") + ")" : "''"
        let kindExpr = columns.contains("thread_source") ? "coalesce(thread_source,'user')" : "'user'"
        let archived = columns.contains("archived") ? "coalesce(archived,0)" : "0"
        var clauses = ["\(kindExpr) NOT IN ('guardian_review','subagent')"]
        if columns.contains("source") { clauses.append("coalesce(source,'') NOT LIKE '%subagent%'") }
        if columns.contains("agent_path") { clauses.append("coalesce(agent_path,'')=''") }
        let sql = """
        SELECT cwd,id,CASE WHEN instr(cwd,?1)=1 THEN substr(\(labelExpr),1,96) ELSE '' END,
          updated_at,\(kindExpr),\(archived),(\(clauses.joined(separator:" AND ")))
        FROM threads ORDER BY updated_at DESC
        """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db,sql,-1,&stmt,nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(stmt) }
        let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
        sqlite3_bind_text(stmt,1,loc.base.path+"/",-1,transient)
        var result = SessionCatalog()
        func field(_ i: Int32) -> String { sqlite3_column_text(stmt,i).map { String(cString:$0) } ?? "" }
        while true {
            let status = sqlite3_step(stmt)
            if status == SQLITE_DONE { break }
            guard status == SQLITE_ROW else { return nil }
            let id = field(1)
            result.ids.insert(id.lowercased())
            guard sqlite3_column_int(stmt,6) != 0 else { continue }
            let raw = field(0)
            guard raw.hasPrefix("/") else { continue }
            let path = URL(fileURLWithPath:raw,isDirectory:true).standardizedFileURL.path
            result.occupied.insert(path.lowercased())
            guard loc.isWorkspace(path), UUID(uuidString:id) != nil, result.sessions[path] == nil, ["user","automation",""].contains(field(4)) else { continue }
            let name = field(2).split(whereSeparator: { $0.isNewline }).first.map(String.init) ?? ""
            let updated = Date(timeIntervalSince1970:sqlite3_column_double(stmt,3))
            result.sessions[path] = SessionInfo(workspace:path, threadID:id, name:name.isEmpty ? (path as NSString).lastPathComponent : name,
                updated:updated, automation:field(4) == "automation", state:sqlite3_column_int(stmt,5) != 0 ? .archived : .active,
                folderIdentity:CleanupFolder.inspect(URL(fileURLWithPath:path,isDirectory:true),area:.session)?.fingerprint ?? "")
        }
        result.available = true
        result.reliable = columns.contains("archived") && !result.ids.isEmpty
        var projects: OpaquePointer?
        if sqlite3_prepare_v2(db,"SELECT path FROM project_roots",-1,&projects,nil) == SQLITE_OK {
            defer { sqlite3_finalize(projects) }
            while true {
                let status = sqlite3_step(projects)
                if status == SQLITE_DONE { break }
                guard status == SQLITE_ROW else { result.reliable = false; break }
                if let raw = sqlite3_column_text(projects,0) {
                    result.projects.insert(URL(fileURLWithPath:String(cString:raw),isDirectory:true).standardizedFileURL.path.lowercased())
                }
            }
        } else if sqlite3_errcode(db) != SQLITE_ERROR { result.reliable = false }
        return result
    }
}
