import Foundation

enum Area: String, Hashable, Sendable {
    case outside = "外部文件", session = "会话", outputs = "成品", work = "工作文件", image = "生成图片", visualization = "可视化", other = "其他"
}
enum FileType: String, CaseIterable, Hashable, Sendable {
    case code = "脚本与代码", document = "文档", image = "图片", data = "表格与数据", media = "音视频", archive = "压缩包", other = "其他"
    init(name: String) {
        switch (name as NSString).pathExtension.lowercased() {
        case "py","pyw","ipynb","sh","command","js","cjs","mjs","ts","jsx","tsx","zsh","bash","r","rb","swift","lua","go","sql","c","m","rs","h","cpp","hpp","kt","java","cs","php","html","css","vue","svelte","pl","ps1","bat","dart","fish","scala","jl","applescript": self = .code
        case "doc","docx","pages","txt","pdf","md","markdown","tex","pptx","ppt","key","rtf","epub","odt": self = .document
        case "svg","webp","heic","gif","png","tiff","tif","avif","bmp","jpg","jpeg","ico","icns","psd": self = .image
        case "csv","tsv","xls","xlsx","numbers","sqlite","db","json","jsonl","yml","yaml","toml","xml","parquet","plist": self = .data
        case "mp4","webm","m4a","mp3","mkv","mov","avi","wav","flac","ogg","aac": self = .media
        case "zip","gz","tar","7z","rar","xz","bz2","tgz": self = .archive
        default: self = .other
        }
    }
}
struct Entry: Hashable, Sendable, Identifiable {
    let path: String
    let name: String
    var root: String
    var parent: String?
    let area: Area
    let directory: Bool
    var alias = false
    var date: Date
    var size: Int64 = 0
    var lazyFolder = false
    var unreadable = false
    var count = 0
    var origin: Origin?
    var missing = false
    var linkRoot: String?
    var id: String { area == .outside ? (linkRoot ?? root)+"\u{1f}"+path : path }
    var isLinked: Bool { area == .outside && parent == (linkRoot ?? root) }
    var url: URL { URL(fileURLWithPath:path, isDirectory: directory) }
    var kind: FileType { FileType(name:name) }
    var isRoot: Bool { area == .session && parent == nil }
    var ext: String { (name as NSString).pathExtension.lowercased() }
    var display: String {
        if parent == root {
            switch area {
            case .session: return "其他工作目录 · " + name
            case .image, .visualization: return area.rawValue
            default: break
            }
        }
        return name
    }
}
struct Index: Sendable {
    var roots: [String] = []
    var bases: [String] = []
    var sessions: [String:SessionInfo] = [:]
    var entries: [String:Entry] = [:]
    var children: [String:[String]] = [:]
    var observed = [String:SessionInfo]()
    var cleanup = [String:CleanupPlan]()
    var statusReliable = false
    var hasDB = false
    var hasHistory = false
    var error: String?
    var inaccessible = 0
    var fileCount = 0
    var truncated = false
    var scanned = Date()
    func otherWorkspaces(_ root:String) -> [String] {
        (children[root] ?? []).filter { entries[$0]?.area == .session }
    }
    func ancestors(of path: String) -> [String] {
        var list = [String]()
        var k = entries[path]?.parent
        while let p = k { list.append(p); k = entries[p]?.parent }
        return list.reversed()
    }
    func relative(_ e: Entry) -> String {
        if e.area == .outside { return (e.path as NSString).abbreviatingWithTildeInPath }
        if e.path.hasPrefix(e.root + "/") { return String(e.path.dropFirst(e.root.count+1)) }
        if e.isRoot { return sessions[e.root]?.folder ?? "" }
        var names = ancestors(of:e.path).dropFirst().compactMap{ entries[$0]?.display }
        names.append(e.display)
        return names.joined(separator:"/")
    }
    func title(_ entry: Entry) -> String { entry.isRoot ? (sessions[entry.root]?.name ?? entry.name) : entry.display }
}
struct ScanOptions: Equatable, Sendable {
    var findExternal = true
    var manual: [String:[String]] = [:]
    var ignored: [String:[String]] = [:]
    var includeHidden = false
    var includeAll = false
    var opened: Set<String> = []
}
final class Scanner {
    private let fm = FileManager.default
    private var loc: Locations
    private let options: ScanOptions
    private let remembered:[String:SessionInfo]
    private var result = Index()
    private var external = [String:[String:Origin]]()
    private let history: HistoryCache?
    private let keys: Set<URLResourceKey> = [.isSymbolicLinkKey,.isDirectoryKey,.isRegularFileKey,.contentModificationDateKey,.fileSizeKey]
    private static let deferred: Set<String> = [
        "node_modules","__pycache__","venv",".venv",".git",".cache",".build","deriveddata","target","cargo-home","rust-target","git-sources","registry-vendor","registry-archives","vcpkg","vcpkg-downloads","vcpkg-cache","build-cache","build-src","build-tools","build-tools-bottles","pip-cache","build","dist","vendor","vendor-sciter","cache","pods","site-packages","official-app-extract","official-mount"
    ]
    private static let bundles: Set<String> = ["app","bundle","framework","dsym","xcodeproj","pkg","pages","key","numbers","rtfd","photoslibrary","playground"]
    init(_ loc: Locations = Locations(), options: ScanOptions = ScanOptions(), history: HistoryCache? = nil,remembered:[String:SessionInfo] = [:]) {
        self.loc = loc; self.options = options; self.history = history; self.remembered = remembered
    }
    private func children(_ url: URL) throws -> [URL] {
        try fm.contentsOfDirectory(at:url,includingPropertiesForKeys:Array(keys),options:options.includeHidden ? [] : .skipsHiddenFiles)
            .filter { $0.lastPathComponent != ".DS_Store" && !$0.lastPathComponent.hasPrefix("._") }
    }
    private func isDirectory(_ url: URL) -> Bool {
        guard let r = try? url.resourceValues(forKeys:[.isDirectoryKey,.isSymbolicLinkKey]) else { return false }
        return r.isDirectory == true && r.isSymbolicLink != true
    }
    func scan() -> Index {
        for session in remembered.values {
            if let id = session.threadID, UUID(uuidString:id) != nil { loc.discover(session.workspace) }
        }
        let meta = SessionReader.read(loc)
        loc.extraBases = meta.extraBases
        result.bases = loc.bases.map(\.path)
        result.hasDB = meta.available
        result.statusReliable = meta.reliable
        var previous = [String:String]()
        let known = meta.resolved(loc,remembered:remembered,previous:&previous)
        result.observed = meta.sessions.filter { !$0.value.linkOnly }
        if options.findExternal {
            let found = (history ?? HistoryCache()).read(loc,meta.sessions)
            external = found.paths
            result.hasHistory = found.available
        }
        for (root,ignored) in options.ignored { for p in ignored { external[root]?[p] = nil } }
        for (root,items) in options.manual { for p in items { external[root,default:[:]][p] = .manual } }
        var readable = false
        for base in loc.bases where isDirectory(base) {
            guard let days = try? children(base) else { result.inaccessible += 1; continue }
            readable = true
            for day in days where day.lastPathComponent.range(of:#"^\d{4}-\d{2}-\d{2}$"#,options:.regularExpression) != nil && isDirectory(day) {
                guard let folders = try? children(day) else { result.inaccessible += 1; continue }
                for url in folders where isDirectory(url) {
                    let path = url.path
                    guard loc.isWorkspace(path), result.sessions[path] == nil else { continue }
                    let date = (try? url.resourceValues(forKeys:[.contentModificationDateKey]).contentModificationDate) ?? .distantPast
                    let info = known[path] ?? SessionInfo(workspace:path,threadID:nil,name:url.lastPathComponent,updated:date,state:.unknown)
                    guard visit(url,session:info,parent:nil,area:.session,depth:0) != nil else { continue }
                    result.sessions[path] = info
                    result.roots.append(path)
                }
            }
        }
        if !readable { result.error = "无法访问会话目录\n"+result.bases.joined(separator:"\n") }
        // Codex may remove the workspace while generated images still exist.
        for (path,session) in known where result.sessions[path] == nil {
            var list = attachments(session)
            list.append(contentsOf:linkedFiles(session))
            guard !list.isEmpty || session.canOpen else { continue }
            result.sessions[path] = session
            result.roots.append(path)
            var root = Entry(path:path,name:session.folder,root:path,parent:nil,area:.session,directory:true,date:session.updated)
            root.missing = true
            for child in list where !child.missing {
                root.count += child.directory ? child.count : 1
                root.date = max(root.date,child.date)
            }
            result.entries[path] = root
            result.children[path] = list.map(\.id)
        }
        // Reparent after scanning so linked files and favorites keep their
        // original keys, regardless of directory enumeration order.
        var folded = Set<String>()
        for path in previous.keys.sorted() {
            guard let owner = previous[path], result.sessions[owner]?.canOpen == true,
                  var root = result.entries[owner], var folder = result.entries[path],
                  root.isRoot, folder.isRoot else { continue }
            folder.parent = owner
            result.entries[path] = folder
            setOwner(owner,for:path)
            result.children[owner,default:[]].append(path)
            root.count += folder.count
            root.date = max(root.date,folder.date)
            result.entries[owner] = root
            result.sessions[path] = nil
            folded.insert(path)
        }
        result.roots.removeAll { folded.contains($0) }
        for session in result.sessions.values where session.deleted {
            if let plan = CleanupPlan.prepare(session,loc:loc,catalog:meta) {
                result.cleanup[session.workspace] = plan
            }
        }
        let entries = result.entries
        result.roots.sort { a,b in
            let d1 = entries[a]?.date ?? .distantPast
            let d2 = entries[b]?.date ?? .distantPast
            return d1 == d2 ? a > b : d1 > d2
        }
        result.scanned = Date()
        return result
    }
    private func setOwner(_ owner:String,for key:String) {
        guard var entry = result.entries[key] else { return }
        if entry.area == .outside { entry.linkRoot = entry.root }
        entry.root = owner
        result.entries[key] = entry
        for child in result.children[key] ?? [] { setOwner(owner,for:child) }
    }
    private func attachments(_ session:SessionInfo) -> [Entry] {
        var list = [Entry]()
        for (root,type) in loc.attachments(session) where isDirectory(root) {
            if let node = visit(root,session:session,parent:session.workspace,area:type,depth:1) {
                if result.children[node.path]?.isEmpty == true {
                    result.entries[node.path] = nil; result.children[node.path] = nil
                } else { list.append(node) }
            }
        }
        return list
    }
    private func linkedFiles(_ info: SessionInfo) -> [Entry] {
        var links = [Entry]()
        for (path,origin) in external[info.workspace] ?? [:] {
            let url = URL(fileURLWithPath:path)
            if !options.includeHidden && origin != .manual && url.pathComponents.contains(where: { $0.hasPrefix(".") }) { continue }
            if var item = visit(url,session:info,parent:info.workspace,area:.outside,depth:1) {
                item.origin = origin; result.entries[item.id] = item; links.append(item)
            } else {
                var stub = Entry(path:path,name:url.lastPathComponent,root:info.workspace,parent:info.workspace,area:.outside,directory:false,date:info.updated)
                stub.origin = origin; stub.missing = true
                if result.entries[stub.id] == nil { result.entries[stub.id] = stub; links.append(stub) }
            }
        }
        return links.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
    }
    private func visit(_ url: URL, session: SessionInfo, parent: String?, area: Area, depth: Int, shallow: Bool = false) -> Entry? {
        let path = url.path
        let key = area == .outside ? session.workspace+"\u{1f}"+path : path
        guard result.entries[key] == nil, let v = try? url.resourceValues(forKeys: keys) else { return nil }
        let alias = v.isSymbolicLink == true
        let directory = v.isDirectory == true && !alias && ((depth < 2 && area != .outside) || !Self.bundles.contains(url.pathExtension.lowercased()))
        guard directory || alias || v.isRegularFile == true || v.isDirectory == true else { return nil }
        let name = url.lastPathComponent
        var e = Entry(path:path,name:name,root:session.workspace,parent:parent,area:area,directory:directory,alias:alias,date:v.contentModificationDate ?? .distantPast,size:Int64(v.fileSize ?? 0))
        if !directory {
            result.fileCount += 1
            result.entries[key] = e
            return e
        }
        let deferred = area == .outside || depth >= 2 && !options.includeAll && (shallow || Self.deferred.contains(name.lowercased()) || name.hasSuffix("-cache") || name.range(of:#"^rust-\d+[.]"#,options:.regularExpression) != nil)
        if depth > 72 || (deferred && !options.opened.contains(key)) {
            e.lazyFolder = true
            result.entries[key] = e
            return e
        }
        var list = [Entry]()
        do {
            let items = try children(url)
            let big = !options.includeAll && depth >= 2 && items.count > 350
            if big && !options.opened.contains(key) {
                e.lazyFolder = true
                result.entries[key] = e
                return e
            }
            for item in items {
                if result.entries.count >= 180_000 && depth >= 2 { result.truncated = true; break }
                var a = area
                if depth == 0 { a = item.lastPathComponent == "outputs" ? .outputs : item.lastPathComponent == "work" ? .work : .other }
                if let node = visit(item,session:session,parent:key,area:a,depth:depth+1,shallow:deferred || big) { list.append(node) }
            }
        } catch { result.inaccessible += 1; e.unreadable = true }
        if depth == 0 {
            list.append(contentsOf:attachments(session))
            list.append(contentsOf:linkedFiles(session))
        }
        func priority(_ e: Entry) -> Int {
            if depth == 0 { return [.outputs:0,.work:1,.image:2,.visualization:3][e.area] ?? 4 }
            if e.lazyFolder { return 3 }
            return e.directory ? 0 : 1
        }
        list.sort { a,b in
            let x = priority(a), y = priority(b)
            return x == y ? a.name.localizedStandardCompare(b.name) == .orderedAscending : x < y
        }
        if e.isRoot { e.date = session.updated }
        for n in list where !n.missing {
            e.count += n.directory ? n.count : 1
            e.date = max(e.date,n.date)
        }
        result.children[key] = list.map(\.id)
        result.entries[key] = e
        return e
    }
}
