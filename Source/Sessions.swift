import Foundation
import SQLite3

struct Locations: Sendable {
    var home = FileManager.default.homeDirectoryForCurrentUser
    var base: URL { home.appendingPathComponent("Documents/Codex", isDirectory: true) }
    var codex: URL { home.appendingPathComponent(".codex", isDirectory: true) }
    var images: URL { codex.appendingPathComponent("generated_images", isDirectory: true) }
    var visualizations: URL { codex.appendingPathComponent("visualizations", isDirectory: true) }
    var extraBases = Set<String>()
    var bases: [URL] { [base] + extraBases.sorted().map { URL(fileURLWithPath:$0,isDirectory:true) } }
    static func baseOf(_ path:String) -> String? {
        guard path.hasPrefix("/"), !path.contains("\0") else { return nil }
        let url = URL(fileURLWithPath:path,isDirectory:true)
        let day = url.deletingLastPathComponent()
        let parent = day.deletingLastPathComponent().path
        guard parent != "/", !url.lastPathComponent.hasPrefix("."),
              day.lastPathComponent.range(of:#"^[0-9]{4}-[0-9]{2}-[0-9]{2}$"#,options:.regularExpression) != nil,
              url.standardizedFileURL.path == path else { return nil }
        return parent
    }
    func isWorkspace(_ path:String) -> Bool {
        guard let root = Self.baseOf(path) else { return false }
        return root == base.path || extraBases.contains(root)
    }
    @discardableResult mutating func discover(_ path:String, confirmed:Bool = false) -> Bool {
        guard let root = Self.baseOf(path) else { return false }
        if root == base.path || extraBases.contains(root) { return true }
        guard confirmed || (root as NSString).lastPathComponent.lowercased() == "codex",
              root != home.path, !home.path.hasPrefix(root+"/"),
              root != codex.path, !root.hasPrefix(codex.path+"/"), !codex.path.hasPrefix(root+"/") else { return false }
        extraBases.insert(root)
        return true
    }
    func attachments(_ s:SessionInfo) -> [(URL,Area)] {
        guard let id = s.threadID, UUID(uuidString:id) != nil, s.linkOnly || isWorkspace(s.workspace) else { return [] }
        var result: [(URL,Area)] = [(images.appendingPathComponent(id,isDirectory:true),.image)]
        if s.day.range(of:#"^\d{4}-\d{2}-\d{2}$"#,options:.regularExpression) != nil {
            let datePath = s.day.replacingOccurrences(of:"-",with:"/")
            result.append((visualizations.appendingPathComponent(datePath+"/"+id,isDirectory:true),.visualization))
        }
        return result
    }
    func managedFolders(_ s:SessionInfo) -> [(URL,Area)] {
        guard let id = s.threadID, UUID(uuidString:id) != nil, isWorkspace(s.workspace) else { return [] }
        return [(URL(fileURLWithPath:s.workspace,isDirectory:true),Area.session)] + attachments(s)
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
    var createdDay: String?
    var deletionConfirmed: Bool?
    var linkOnly: Bool { workspace.hasPrefix("codex://threads/") }
    var stillOwnsDirectory: Bool {
        guard let previous = folderIdentity else { return true }
        guard let folder = CleanupFolder.inspect(URL(fileURLWithPath:workspace,isDirectory:true),area:.session) else {
            return !FileManager.default.fileExists(atPath:workspace)
        }
        return previous == folder.fingerprint
    }
    var day: String { linkOnly ? (createdDay ?? "") : URL(fileURLWithPath:workspace,isDirectory:true).deletingLastPathComponent().lastPathComponent }
    var folder: String { linkOnly ? (threadID ?? "") : (workspace as NSString).lastPathComponent }
    var id: String { workspace }
    var deleted: Bool { state == .deleted }
    var canOpen: Bool { threadID != nil && (state == .active || state == .archived) }
}

struct SessionCatalog: Sendable {
    var extraBases = Set<String>()
    var sessions = [String:SessionInfo]()
    var available = false
    var valid = false
    var reliable: Bool { valid && hasRows }
    var hasRows = false
    var ids = Set<String>()
    var named = Set<String>()
    var occupied = [String:Set<String>]()
    var workingDirectories = [String:String]()
    var projects = Set<String>()
    var evidence = [String:SessionInfo]()
    var uncertain = Set<String>()

    func protected(_ path:String, excluding owner:String? = nil) -> Bool {
        let key = path.lowercased()
        if projects.contains(where:{ $0 == key || $0.hasPrefix(key+"/") || key.hasPrefix($0+"/") }) { return true }
        return occupied.contains { path, ids in
            (path == key || path.hasPrefix(key+"/")) && ids.contains { $0 != owner?.lowercased() }
        }
    }
    func isDeleted(_ s:SessionInfo) -> Bool {
        guard available, valid, (hasRows || s.deletionConfirmed == true), s.state != .archived, !s.linkOnly, let id = s.threadID?.lowercased(), !uncertain.contains(s.workspace),
              !ids.contains(id), sessions[s.workspace] == nil, !protected(s.workspace) else { return false }
        if let old = evidence[s.workspace], old.threadID?.lowercased() != id { return false }
        return true
    }

    // An unmatched folder by itself is never evidence of deletion. Use a
    // previous observed mapping or Codex's paired path and output hints.
    func resolved(_ loc:Locations, remembered:[String:SessionInfo], previous:inout [String:String]) -> [String:SessionInfo] {
        var result = sessions
        let byID = Dictionary(grouping:sessions.values.filter { !$0.linkOnly && $0.canOpen }) { $0.threadID?.lowercased() ?? "" }
        let past = evidence.merging(remembered) { _, previous in previous }
        for (p,var s) in past where result[p] == nil {
            guard s.workspace == p, loc.isWorkspace(p), let id = s.threadID, UUID(uuidString:id) != nil else { continue }
            // A later turn may have a different cwd. Only group for browsing,
            // never add an earlier workspace to a live session's cleanup plan.
            if reliable, s.deletionConfirmed != true, let matches = byID[id.lowercased()], matches.count == 1,
               let current = matches.first, !uncertain.contains(p), !protected(p,excluding:id),
               evidence[p] == nil || evidence[p]?.threadID?.lowercased() == id.lowercased(),
               let folder = CleanupFolder.inspect(URL(fileURLWithPath:p,isDirectory:true),area:.session),
               remembered[p] == nil || folder.fingerprint == s.folderIdentity {
                let a = p.lowercased(), b = current.workspace.lowercased()
                if a != b && !a.hasPrefix(b+"/") && !b.hasPrefix(a+"/") {
                    previous[p] = current.workspace
                    continue
                }
            }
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

// The current desktop client stores settings in SQLite. Older versions use JSON.
// A root hint can be shared by many threads. Pair it with the output path by ID.
private struct SessionHints {
    var projectless = Set<String>()
    var roots = [String:Set<String>]()
    var outputs = [String:Set<String>]()
    var reliable = true

    func paired(_ id:String) -> String? {
        guard let paths = outputs[id], paths.count == 1, let path = paths.first,
              let parent = Locations.baseOf(path), let bases = roots[id], bases.count == 1,
              bases.contains(path) || bases.contains(parent) else { return nil }
        return path
    }
    mutating func add(_ key:String,_ value:Any) {
        func matches(_ name:String) -> Bool {
            key == name || key.hasPrefix("electron-owner-value:"+name+":")
        }
        if matches("projectless-thread-ids"), let list = value as? [String] {
            for id in list where UUID(uuidString:id) != nil { projectless.insert(id.lowercased()) }
            return
        }
        let root = matches("thread-workspace-root-hints")
        guard root || matches("thread-projectless-output-directories"), let items = value as? [String:Any] else { return }
        for (raw,x) in items {
            guard UUID(uuidString:raw) != nil, let p = x as? String, p.hasPrefix("/"), !p.contains("\0") else { continue }
            let id = raw.lowercased()
            if root { roots[id,default:[]].insert(p) }
            else if p.hasSuffix("/outputs") {
                let path = String(p.dropLast(8))
                if Locations.baseOf(path) != nil { outputs[id,default:[]].insert(path) }
            }
        }
    }

    static func read(_ loc:Locations) -> SessionHints {
        var result = SessionHints()
        let sqlFile = loc.codex.appendingPathComponent(".codex-global-state.sqlite")
        let json = loc.codex.appendingPathComponent(".codex-global-state.json")
        var found = false
        if FileManager.default.fileExists(atPath:sqlFile.path) {
            var db: OpaquePointer?
            defer { sqlite3_close(db) }
            guard sqlite3_open_v2(sqlFile.path,&db,SQLITE_OPEN_READONLY | SQLITE_OPEN_NOMUTEX,nil) == SQLITE_OK else {
                result.reliable = false; return result
            }
            sqlite3_busy_timeout(db,350)
            let sql = """
                SELECT key,value FROM settings WHERE
                  key IN ('thread-workspace-root-hints','thread-projectless-output-directories','projectless-thread-ids')
                  OR key LIKE 'electron-owner-value:thread-workspace-root-hints:%'
                  OR key LIKE 'electron-owner-value:thread-projectless-output-directories:%'
                  OR key LIKE 'electron-owner-value:projectless-thread-ids:%'
                """
            var stmt: OpaquePointer?
            guard sqlite3_prepare_v2(db,sql,-1,&stmt,nil) == SQLITE_OK else { result.reliable = false; return result }
            defer { sqlite3_finalize(stmt) }
            while true {
                let status = sqlite3_step(stmt)
                if status == SQLITE_DONE { break }
                guard status == SQLITE_ROW, let key = sqlite3_column_text(stmt,0),
                      let raw = sqlite3_column_text(stmt,1),
                      let value = try? JSONSerialization.jsonObject(with:Data(bytes:raw,count:Int(sqlite3_column_bytes(stmt,1)))) else {
                    result.reliable = false; return result
                }
                result.add(String(cString:key),value)
                found = true
            }
        }
        if !found && FileManager.default.fileExists(atPath:json.path) {
            guard let data = try? Data(contentsOf:json),
                  let state = try? JSONSerialization.jsonObject(with:data) as? [String:Any] else {
                result.reliable = false; return result
            }
            for (key,value) in state { result.add(key,value) }
        }
        return result
    }
}

enum SessionReader {
    static func read(_ original:Locations) -> SessionCatalog {
        var loc = original
        let hints = SessionHints.read(loc)
        for id in hints.outputs.keys {
            if let p = hints.paired(id) { loc.discover(p,confirmed:true) }
        }
        guard let files = try? FileManager.default.contentsOfDirectory(at:loc.codex,includingPropertiesForKeys:nil),
              let current = files.filter({ $0.lastPathComponent.range(of:#"^state_[0-9]+\.sqlite$"#, options:.regularExpression) != nil })
                .max(by:{ $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedAscending }),
              var catalog = query(current,loc:&loc,hints:hints) else { return SessionCatalog(extraBases:loc.extraBases) }
        catalog.extraBases = loc.extraBases
        catalog.valid = catalog.valid && hints.reliable
        let archive = loc.codex.appendingPathComponent("archived_sessions")
        if files.contains(where:{ $0.lastPathComponent == "archived_sessions" }) {
            if let list = try? FileManager.default.contentsOfDirectory(atPath:archive.path) {
                for file in list {
                    let name = file.hasSuffix(".jsonl.zst") ? String(file.dropLast(4)) : file
                    let id = String((name as NSString).deletingPathExtension.suffix(36))
                    if UUID(uuidString:id) != nil { catalog.ids.insert(id.lowercased()) }
                }
            } else { catalog.valid = false }
        }
        if files.contains(where:{ $0.lastPathComponent == "session_index.jsonl" }) {
            applyTitles(loc.codex.appendingPathComponent("session_index.jsonl"),to:&catalog)
        }
        addHints(loc,hints:hints,to:&catalog)
        return catalog
    }

    private static func applyTitles(_ url:URL,to catalog:inout SessionCatalog) {
        struct Item:Decodable { let id:String; var thread_name:String?; var updated_at:String? }
        guard let data = try? Data(contentsOf:url) else { catalog.valid = false; return }
        let decoder = JSONDecoder()
        let iso = ISO8601DateFormatter(), fractional = ISO8601DateFormatter()
        fractional.formatOptions = [.withInternetDateTime,.withFractionalSeconds]
        var names = [String:(String,Date)]()
        for line in data.split(separator:10) {
            guard let item = try? decoder.decode(Item.self,from:line), UUID(uuidString:item.id) != nil else {
                catalog.valid = false; continue
            }
            let id = item.id.lowercased()
            catalog.ids.insert(id)
            guard let name = item.thread_name?.trimmingCharacters(in:.whitespacesAndNewlines), !name.isEmpty else { continue }
            let stamp = item.updated_at ?? ""
            let date = fractional.date(from:stamp) ?? iso.date(from:stamp) ?? .distantPast
            if let old = names[id], old.1 > date { continue }
            names[id] = (String(name.prefix(while:{ !$0.isNewline })),date)
        }
        for (path,s) in catalog.sessions {
            guard let id = s.threadID?.lowercased(), let (name,date) = names[id],
                  !catalog.named.contains(id) || date >= s.updated else { continue }
            catalog.sessions[path]?.name = name
        }
    }

    private static func addHints(_ loc:Locations,hints:SessionHints,to catalog:inout SessionCatalog) {
        var owners = [String:Set<String>]()
        for map in [hints.roots,hints.outputs] {
            for (id,paths) in map {
                for path in paths where loc.isWorkspace(path) { owners[path,default:[]].insert(id) }
            }
        }
        for (p,ids) in owners {
            guard ids.count == 1, let id = ids.first, hints.paired(id) == p else { catalog.uncertain.insert(p); continue }
            if catalog.ids.contains(id) { catalog.occupied[p.lowercased(),default:[]].insert(id) }
            catalog.evidence[p] = SessionInfo(workspace:p,threadID:id,name:(p as NSString).lastPathComponent,updated:.distantPast)
        }
    }
    private static func query(_ url:URL,loc:inout Locations,hints:SessionHints) -> SessionCatalog? {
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
        let hasName = columns.contains("name") ? "length(trim(coalesce(name,'')))>0" : "0"
        let created = columns.contains("created_at") ? "created_at" : "updated_at"
        let project = columns.contains("project_id") ? "length(coalesce(project_id,''))>0" : "0"
        let sql = """
        SELECT cwd,id,substr(\(labelExpr),1,96),updated_at,\(kindExpr),\(archived),
          (\(clauses.joined(separator:" AND "))),\(hasName),\(created),\(project)
        FROM threads ORDER BY updated_at DESC,id
        """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db,sql,-1,&stmt,nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(stmt) }
        var result = SessionCatalog()
        let calendar = DateFormatter()
        calendar.locale = Locale(identifier:"en_US_POSIX")
        calendar.dateFormat = "yyyy-MM-dd"
        func time(_ i:Int32) -> Date {
            let t = sqlite3_column_double(stmt,i)
            return Date(timeIntervalSince1970:t > 253402300799 ? t/1000 : t)
        }
        func field(_ i: Int32) -> String { sqlite3_column_text(stmt,i).map { String(cString:$0) } ?? "" }
        while true {
            let status = sqlite3_step(stmt)
            if status == SQLITE_DONE { break }
            guard status == SQLITE_ROW else { return nil }
            let id = field(1)
            result.ids.insert(id.lowercased())
            guard sqlite3_column_int(stmt,6) != 0 else { continue }
            let raw = field(0)
            var path = raw.hasPrefix("/") ? URL(fileURLWithPath:raw,isDirectory:true).standardizedFileURL.path : ""
            if !path.isEmpty {
                result.occupied[path.lowercased(),default:[]].insert(id.lowercased())
                result.workingDirectories[id.lowercased()] = path
            }
            guard UUID(uuidString:id) != nil, sqlite3_column_int(stmt,9) == 0,
                  ["user","automation",""].contains(field(4)) else { continue }
            var workspace = loc.discover(path)
            if let paired = hints.paired(id.lowercased()), loc.isWorkspace(paired),
               !workspace || (!FileManager.default.fileExists(atPath:path) && FileManager.default.fileExists(atPath:paired)) {
                path = paired
                workspace = true
            }
            if !workspace {
                guard hints.projectless.contains(id.lowercased()) else { continue }
                path = "codex://threads/"+id
            }
            guard result.sessions[path] == nil else { continue }
            if sqlite3_column_int(stmt,7) != 0 { result.named.insert(id.lowercased()) }
            let name = field(2).split(whereSeparator: { $0.isNewline }).first.map(String.init) ?? ""
            let fallback = workspace ? (path as NSString).lastPathComponent : id
            let identity = workspace ? (CleanupFolder.inspect(URL(fileURLWithPath:path,isDirectory:true),area:.session)?.fingerprint ?? "") : nil
            result.sessions[path] = SessionInfo(workspace:path,threadID:id,name:name.isEmpty ? fallback : name,
                updated:time(3),automation:field(4) == "automation",state:sqlite3_column_int(stmt,5) != 0 ? .archived : .active,
                folderIdentity:identity,createdDay:workspace ? nil : calendar.string(from:time(8)))
        }
        result.available = true
        result.valid = columns.contains("archived")
        result.hasRows = !result.ids.isEmpty
        var projects: OpaquePointer?
        if sqlite3_prepare_v2(db,"SELECT path FROM project_roots",-1,&projects,nil) == SQLITE_OK {
            defer { sqlite3_finalize(projects) }
            while true {
                let status = sqlite3_step(projects)
                if status == SQLITE_DONE { break }
                guard status == SQLITE_ROW else { result.valid = false; break }
                if let raw = sqlite3_column_text(projects,0) {
                    result.projects.insert(URL(fileURLWithPath:String(cString:raw),isDirectory:true).standardizedFileURL.path.lowercased())
                }
            }
        } else if sqlite3_errcode(db) != SQLITE_ERROR { result.valid = false }
        return result
    }
}
