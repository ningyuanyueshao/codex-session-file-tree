import Foundation
import SQLite3

enum Origin: String, Sendable, Hashable {
    case changed = "文件变更记录", inferred = "写入命令推断", manual = "手动关联"
}

// Only inspect explicit destinations. Never run a recorded command, resolve
// shell substitutions, or mine arbitrary input paths and command output.
struct WriteParser {
    let loc: Locations
    func path(_ raw: String, cwd: String) -> String? {
        guard !raw.isEmpty, raw.utf8.count < 4096, !raw.hasPrefix("-"), !raw.hasPrefix("~"), !raw.contains("://") else {
            if raw.hasPrefix("~/") { return path(loc.home.path+String(raw.dropFirst()),cwd:cwd) }
            return nil
        }
        let name = raw.replacingOccurrences(of:"${HOME}",with:loc.home.path).replacingOccurrences(of:"$HOME/",with:loc.home.path+"/")
        guard !name.contains(where:{ "$*?`\n\r\0{}<>".contains($0) }) else { return nil }
        let joined = name.hasPrefix("/") ? name : cwd+"/"+name
        return URL(fileURLWithPath:joined,isDirectory:false).standardizedFileURL.path
    }
    func outside(_ name: String) -> Bool {
        guard name.hasPrefix("/"), name != loc.home.path, name != loc.codex.path,
              !loc.bases.contains(where:{ name == $0.path || name.hasPrefix($0.path+"/") }), !name.hasPrefix(loc.codex.path+"/"),
              !name.hasPrefix(loc.home.path+"/.ssh/"),!name.hasPrefix(loc.home.path+"/.aws/"),
              !name.hasPrefix(loc.home.path+"/Library/Keychains/") else { return false }
        return [loc.home.path+"/","/tmp/","/private/tmp/","/var/folders/","/private/var/folders/","/Volumes/","/Users/Shared/","/opt/","/Applications/"].contains(where:name.hasPrefix)
    }
    private func words(_ input: String) -> [String] {
        var result = [String](), word = "", quote: Character?, escaping = false
        func push() { if !word.isEmpty { result.append(word); word.removeAll(keepingCapacity:true) } }
        for ch in input {
            if escaping {
                if quote == "\"" && !"\\$`\"\n".contains(ch) { word.append("\\") }
                if ch != "\n" { word.append(ch) }
                escaping = false
            } else if ch == "\\" && quote != "'" { escaping = true }
            else if let q = quote {
                if ch == q { quote = nil } else { word.append(ch) }
            } else if ch == "'" || ch == "\"" { quote = ch }
            else if ";|&\n".contains(ch) { push(); result.append("\u{01};") }
            else if ch == ">" { push(); result.append("\u{01}>") }
            else if ch.isWhitespace { push() }
            else { word.append(ch) }
        }
        push()
        return result
    }
    func destinations(_ raw: String, cwd: String) -> Set<String> {
        if raw.utf8.count > 1_500_000 { return [] }
        var input = raw
        if raw.hasPrefix("/bin/") || raw.hasPrefix("zsh ") || raw.hasPrefix("bash ") {
            let outer = words(raw)
            if outer.count == 3, ["bash","zsh","sh"].contains((outer[0] as NSString).lastPathComponent), ["-lc","-c","-lic"].contains(outer[1]) { input = outer[2] }
        }
        var current = cwd, found = Set<String>()
        func add(_ value: String) {
            if let p = path(value,cwd:current), outside(p) { found.insert(p) }
        }
        func handle(_ source: String) {
            let tokens = words(source)
            for section in tokens.split(separator:"\u{01};") {
                var list = Array(section)
                if list.isEmpty || list[0].hasPrefix("#") { continue }
                var cleaned = [String]()
                var redirect = false
                for t in list {
                    if t == "\u{01}>" { redirect = true }
                    else if redirect { if t != "1" && t != "2" { add(t) }; redirect = false }
                    else { cleaned.append(t) }
                }
                list = cleaned
                while let first = list.first, ["sudo","env","command","then","do"].contains(first) || (first.contains("=") && !first.hasPrefix("/")) { list.removeFirst() }
                guard list.count >= 2 else { continue }
                let tool = (list[0] as NSString).lastPathComponent
                let args = list.dropFirst().filter { !$0.hasPrefix("-") }
                if tool == "cd",let p = args.last,let next = path(p,cwd:current) { current = next; continue }
                if ["touch","mkdir","tee"].contains(tool) { for a in args { add(a) } }
                if ["cp","mv","ditto","install"].contains(tool),args.count >= 2,let last = args.last,let dest = path(last,cwd:current),outside(dest) {
                    var folder: ObjCBool = false
                    if tool != "ditto", FileManager.default.fileExists(atPath:dest,isDirectory:&folder),folder.boolValue {
                        for source in args.dropLast() { add(dest+"/"+(source as NSString).lastPathComponent) }
                    } else { add(last) }
                }
                if ["sips","curl","wget","swiftc","clang","clang++","gcc","cc","g++","pandoc","quarto","xcrun","node","python","python3","deno","uv","zip","unzip","tar","rsync","go","rustc","magick","convert","ffmpeg"].contains(tool) {
                    var flags: Set<String> = ["--out","--output","--output-file","--output-dir","--out-dir","--outdir"]
                    if tool == "unzip" { flags.insert("-d") }
                    if tool == "wget" { flags.insert("-O") }
                    if !["wget","unzip","tar"].contains(tool) { flags.insert("-o") }
                    if tool == "tar" && list.contains(where:{ $0.hasPrefix("-c") && $0.hasSuffix("f") }) { flags.formUnion(list.filter{ $0.hasPrefix("-c") && $0.hasSuffix("f") }) }
                    for (i,t) in list.enumerated() where i+1 < list.count && flags.contains(t) { add(list[i+1]) }
                    for t in list where t.hasPrefix("--output=") { add(String(t.dropFirst(9))) }
                    if ["ffmpeg","magick","convert","rsync"].contains(tool), let a = args.last { add(a) }
                    if tool == "zip", let a = args.first { add(a) }
                }
                if ["python","python3","node","deno","ruby","swift"].contains(tool), let i = list.firstIndex(where:{ ["-c","-e","--eval"].contains($0) }),i+1 < list.count { script(list[i+1]) }
            }
        }
        func script(_ body: String) {
            let range = NSRange(body.startIndex...,in:body)
            for expression in Self.scriptExpressions {
                for m in expression.matches(in:body,range:range) {
                    if let r = Range(m.range(at:1),in:body) { add(String(body[r])) }
                }
            }
        }
        var marker: String?, interpreter = false, body = "", shell = ""
        for line in input.components(separatedBy:"\n") {
            if let end = marker {
                if line.trimmingCharacters(in:.whitespaces) == end {
                    if interpreter { script(body) }
                    body = ""; marker = nil
                } else if interpreter { body.append(line+"\n") }
                continue
            }
            if let match = Self.heredoc.firstMatch(in:line,range:NSRange(line.startIndex...,in:line)),
               let r = Range(match.range(at:1),in:line),let full = Range(match.range(at:0),in:line) {
                marker = String(line[r])
                let head = String(line[..<full.lowerBound])
                interpreter = head.range(of:#"(?:^|\s|/)(?:python[\d.]*|node|ruby|swift|deno)(?:\s|$)"#,options:.regularExpression) != nil
                shell.append(head+String(line[full.upperBound...])+"\n")
                handle(shell); shell = ""
            } else if !line.trimmingCharacters(in:.whitespaces).hasPrefix("#") { shell.append(line+"\n") }
        }
        if !shell.isEmpty { handle(shell) }
        return found
    }
    private static let heredoc = try! NSRegularExpression(pattern:#"<<-?\s*['"]?([a-zA-Z_]\w*)['"]?"#)
    private static let scriptExpressions = [
        #"\b(?:Path|pathlib\.Path)\(\s*['"]([^'"\r\n]+)['"]\s*\)\.(?:write_text|write_bytes|touch|mkdir)\s*\("#,
        #"\b(?:open|io\.open)\(\s*['"]([^'"\r\n]+)['"]\s*,\s*(?:mode\s*=\s*)?['"][wax]"#,
        #"\b(?:writeFileSync|writeFile|appendFile|appendFileSync|save|savefig|to_csv|to_excel|to_parquet|to_json|imwrite|mkdirSync|makedirs)\(\s*['"]([^'"\r\n]+)['"]"#,
        #"\b(?:shutil\.copy2?|shutil\.move|copyFileSync|copyFile)\([^,\n]+,\s*['"]([^'"\r\n]+)['"]"#
    ].map { try! NSRegularExpression(pattern:$0) }
}

struct ExternalHistory {
    let loc: Locations
    func collect(_ sessions: [String:SessionInfo]) -> (paths: [String:[String:Origin]],available: Bool) {
        let options = (try? FileManager.default.contentsOfDirectory(at:loc.codex,includingPropertiesForKeys:nil)) ?? []
        let dbs = options.filter{ $0.lastPathComponent.range(of:#"^thread_history_[0-9]+\.sqlite$"#,options:.regularExpression) != nil }
            .sorted { $0.lastPathComponent.localizedStandardCompare($1.lastPathComponent) == .orderedDescending }
        for file in dbs {
            if let result = query(file,sessions:sessions) { return (result,true) }
        }
        return ([:],false)
    }
    private func query(_ url: URL,sessions:[String:SessionInfo]) -> [String:[String:Origin]]? {
        var db: OpaquePointer?
        defer { sqlite3_close(db) }
        guard sqlite3_open_v2(url.path,&db,SQLITE_OPEN_READONLY | SQLITE_OPEN_NOMUTEX,nil) == SQLITE_OK else { return nil }
        sqlite3_busy_timeout(db,300)
        sqlite3_exec(db,"PRAGMA query_only=ON",nil,nil,nil)
        // Extract just paths, command and working directory. Do not select
        // stdout, patches, chat text or image payloads.
        let sql = """
        SELECT item_type, json_extract(item_json,'$.command'),json_extract(item_json,'$.cwd'),
            json_extract(item_json,'$.savedPath'),
            CASE WHEN item_type='fileChange' THEN (
                SELECT json_group_array(coalesce(json_extract(value,'$.kind.move_path'),json_extract(value,'$.kind.movePath'),json_extract(value,'$.path')))
                FROM json_each(item_json,'$.changes') WHERE coalesce(json_extract(value,'$.kind.type'),'') != 'delete'
            ) END
        FROM thread_items WHERE thread_id=?1 AND item_type IN ('commandExecution','fileChange','imageGeneration')
          AND json_valid(item_json) AND json_extract(item_json,'$.status')='completed'
          AND coalesce(json_extract(item_json,'$.exitCode'),0)=0
        """
        var stmt: OpaquePointer?
        guard sqlite3_prepare_v2(db,sql,-1,&stmt,nil) == SQLITE_OK else { return nil }
        defer { sqlite3_finalize(stmt) }
        let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)
        let parser = WriteParser(loc:loc)
        var result = [String:[String:Origin]]()
        func field(_ i: Int32) -> String { sqlite3_column_text(stmt,i).map { String(cString:$0) } ?? "" }
        for (root,session) in sessions {
            guard let id = session.threadID else { continue }
            sqlite3_reset(stmt)
            sqlite3_bind_text(stmt,1,id,-1,transient)
            var files = [String:Origin]()
            while true {
                let status = sqlite3_step(stmt)
                if status == SQLITE_DONE { break }
                guard status == SQLITE_ROW else { return nil }
                switch field(0) {
                case "fileChange","imageGeneration":
                    let values = field(0) == "fileChange" ? (try? JSONDecoder().decode([String].self,from:Data(field(4).utf8))) ?? [] : [field(3)]
                    for v in values {
                        if let p = parser.path(v,cwd:root),parser.outside(p) { files[p] = .changed }
                    }
                default:
                    let dir = field(2)
                    for p in parser.destinations(field(1),cwd:dir.hasPrefix("/") ? dir : root) where files[p] == nil { files[p] = .inferred }
                }
            }
            if !files.isEmpty { result[root] = files }
        }
        return result
    }
}

// In-memory cache for a single library. Invalidate on title/time changes,
// explicit refresh, or once a minute for an ongoing conversation.
final class HistoryCache: @unchecked Sendable {
    private let lock = NSLock()
    private var stamp = Date.distantPast
    private var snapshot = [String:SessionInfo]()
    private var value: (paths:[String:[String:Origin]],available:Bool) = ([:],false)
    func reset() { lock.lock(); stamp = .distantPast; lock.unlock() }
    func read(_ loc:Locations,_ sessions:[String:SessionInfo]) -> (paths:[String:[String:Origin]],available:Bool) {
        lock.lock(); defer { lock.unlock() }
        if stamp.timeIntervalSinceNow > -60 && snapshot == sessions { return value }
        value = ExternalHistory(loc:loc).collect(sessions)
        stamp = Date()
        snapshot = sessions
        return value
    }
}
