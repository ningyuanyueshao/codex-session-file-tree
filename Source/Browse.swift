import Foundation

enum Scope: String, CaseIterable, Hashable {
    case tree = "全部会话", automation = "定时任务", recent = "最近修改", outputs = "交付文件", outside = "外部文件", starred = "我的收藏", deleted = "已删除会话"
    case code = "脚本与代码", docs = "文档", pictures = "图片", tables = "表格与数据", media = "音视频", archives = "压缩包", others = "其他文件"
    var filter: FileType? {
        switch self {
        case .code: return .code
        case .docs: return .document
        case .pictures: return .image
        case .tables: return .data
        case .media: return .media
        case .archives: return .archive
        case .others: return .other
        default: return nil
        }
    }
    var icon: String {
        switch self {
        case .tree: return "folder"
        case .automation: return "clock.arrow.2.circlepath"
        case .recent: return "clock"
        case .outside: return "arrow.up.right.square"
        case .outputs: return "tray.full"
        case .starred: return "star"
        case .deleted: return "trash"
        case .code: return "chevron.left.forwardslash.chevron.right"
        case .docs: return "doc.text"
        case .pictures: return "photo"
        case .tables: return "tablecells"
        case .media: return "play.rectangle"
        case .archives: return "doc.zipper"
        case .others: return "square.grid.2x2"
        }
    }
}
struct BrowseLine: Identifiable, Hashable {
    let entry: Entry
    let level: Int
    var open = false
    var canExpand = false
    var id: String { entry.id }
}
struct Filter {
    var scope: Scope = .tree
    var text = ""
    var showEmpty = false
    var showAutomation = true
    var favorites = Set<String>()
    var expanded = Set<String>()
    var collapsedHits = Set<String>()
    var words: [String] { text.lowercased().split(whereSeparator: { $0.isWhitespace }).map(String.init) }
    var filtering: Bool { !words.isEmpty }
    var showTree: Bool { scope == .tree || scope == .automation || scope == .deleted }
    func label(_ item: Scope) -> String {
        item == .tree && !showAutomation ? "普通会话" : item.rawValue
    }
    // A matched conversation is a first-class row, even before its first file.
    private func visible(_ e:Entry,_ index:Index) -> Bool {
        if showEmpty || !e.directory || e.isLinked || e.lazyFolder || e.unreadable || e.count > 0 { return true }
        if e.isRoot, let s = index.sessions[e.id], s.deleted || s.canOpen { return true }
        return (index.children[e.id] ?? []).contains { id in
            guard let child = index.entries[id] else { return false }
            return !child.directory || child.lazyFolder || child.unreadable || child.isLinked || !(index.children[id] ?? []).isEmpty
        }
    }
    func browse(_ index: Index) -> ([BrowseLine],Int) {
        var lines = [BrowseLine]()
        let terms = words
        let roots = index.roots.filter { path in
            let session = index.sessions[path]
            switch scope {
            case .automation: return session?.automation == true
            case .deleted: return session?.deleted == true
            default: return showAutomation || session?.automation != true
            }
        }
        func matches(_ e: Entry) -> Bool {
            if terms.isEmpty { return true }
            guard let s = index.sessions[e.root] else { return false }
            let src = [s.name,s.day,s.folder,index.relative(e),e.area.rawValue, s.deleted ? "会话已删除" : ""].joined(separator:" ").lowercased()
            return terms.allSatisfy(src.contains)
        }
        if showTree {
            var hits = Set<String>()
            if !terms.isEmpty {
                for e in index.entries.values where matches(e) {
                    hits.insert(e.id)
                    hits.formUnion(index.ancestors(of:e.id))
                }
            }
            var count = 0
            func append(_ path: String, level: Int) {
                guard let e = index.entries[path] else { return }
                guard terms.isEmpty ? visible(e,index) : hits.contains(path) else { return }
                let list = index.children[path] ?? []
                let hasChildren = list.contains { id in
                    if !terms.isEmpty { return hits.contains(id) }
                    return index.entries[id].map { visible($0,index) } ?? false
                }
                let canExpand = e.directory && (e.lazyFolder || hasChildren)
                let open = canExpand && (terms.isEmpty ? expanded.contains(path) : !collapsedHits.contains(path))
                lines.append(BrowseLine(entry:e,level:level,open:open,canExpand:canExpand))
                if e.isRoot { count += 1 }
                if open { for k in list { append(k, level:level+1) } }
            }
            for root in roots { append(root,level:0) }
            return (lines,count)
        }
        let allowed = Set(roots)
        var chosen = index.entries.values.filter { e in
            if !allowed.contains(e.root) { return false }
            if e.missing && scope != .outside && scope != .starred { return false }
            switch scope {
            case .starred: guard favorites.contains(e.id) else { return false }
            case .outside: guard e.isLinked else { return false }
            case .recent: guard !e.directory else { return false }
            case .outputs: guard !e.directory && [.outputs,.image,.visualization].contains(e.area) else { return false }
            default: guard !e.directory && e.kind == scope.filter else { return false }
            }
            return matches(e)
        }
        chosen.sort { $0.date == $1.date ? $0.path < $1.path : $0.date > $1.date }
        lines = chosen.map { BrowseLine(entry:$0,level:0) }
        return (lines,lines.count)
    }

    func totals(_ index: Index) -> [Scope:Int] {
        let typeScopes = Dictionary(uniqueKeysWithValues: Scope.allCases.compactMap { item in item.filter.map{ ($0,item) } })
        var all = [Scope:Int]()
        for e in index.entries.values {
            let scheduled = index.sessions[e.root]?.automation == true
            if e.isRoot && scheduled && visible(e,index) { all[.automation,default:0] += 1 }
            if e.isRoot && index.sessions[e.id]?.deleted == true { all[.deleted,default:0] += 1 }
            if !showAutomation && scheduled { continue }
            if favorites.contains(e.id) { all[.starred,default:0] += 1 }
            if e.isLinked { all[.outside,default:0] += 1 }
            if e.isRoot && visible(e,index) { all[.tree,default:0] += 1 }
            guard !e.directory && !e.missing else { continue }
            all[.recent,default:0] += 1
            if [.outputs,.image,.visualization].contains(e.area) { all[.outputs,default:0] += 1 }
            if let scope = typeScopes[e.kind] { all[scope,default:0] += 1 }
        }
        return all
    }
}
