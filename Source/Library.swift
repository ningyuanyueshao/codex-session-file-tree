import SwiftUI
import AppKit
import UniformTypeIdentifiers

@MainActor
final class Library: ObservableObject {
    @Published private(set) var index = Index()
    @Published private(set) var usage = [String:DiskUsage]()
    private var sources = [String:StorageSource]()
    private var waitingForUsage = Set<String>()
    private var measuring = false
    @Published private(set) var lines = [BrowseLine]()
    @Published private(set) var badges = [Scope:Int]()
    @Published private(set) var count = 0
    @Published var selected: String?
    @Published private(set) var loading = false
    @Published private(set) var loaded = false
    @Published var search = "" { didSet { if search != oldValue { scheduleSearch() } } }
    @Published private(set) var scope: Scope = .tree
    @Published var inspector = true
    @Published private(set) var options = ScanOptions()
    @Published private(set) var filter = Filter()
    @Published var scrollTarget: String?
    @Published var toast = ""
    @Published var wantSearch = false
    @Published var preview: Entry?
    @Published var problem: String?
    @Published var review: CleanupPlan?
    @Published var management: ThreadPlan?
    @Published private(set) var moving = false
    private(set) var remembered = [String:SessionInfo]()
    private let memoryKey = "known-sessions.v1"
    private var toastTask: Task<Void,Never>?
    private var searchTask: Task<Void,Never>?
    private let cache = HistoryCache()
    private var scheduled = false
    private var scheduledManual = false
    var pendingSelect: String?
    private var viewGeneration = 0
    private let defaults: UserDefaults
    let loc: Locations
    var current: Entry? { selected.flatMap { index.entries[$0] } }
    var canClear: Bool { filter.filtering || !search.isEmpty }
    init(_ location: Locations = Locations(), storage: UserDefaults = .standard) {
        defaults = storage
        loc = location
        if let raw = storage.data(forKey:memoryKey), let previous = try? JSONDecoder().decode([String:SessionInfo].self,from:raw) {
            remembered = previous
        }
        filter.showEmpty = storage.bool(forKey:"empty")
        filter.showAutomation = !storage.bool(forKey:"skipAutomation")
        filter.favorites = Set(storage.stringArray(forKey:"stars") ?? [])
        options.manual = storage.dictionary(forKey:"links") as? [String:[String]] ?? [:]
        options.ignored = storage.dictionary(forKey:"ignored") as? [String:[String]] ?? [:]
        options.findExternal = !storage.bool(forKey:"noExternal")
        options.includeHidden = storage.bool(forKey:"hidden")
        for path in filter.favorites where path.hasPrefix("/") && !path.contains("\u{1f}") {
            var parent = path as NSString
            while parent.length > 1 {
                parent = parent.deletingLastPathComponent as NSString
                options.opened.insert(parent as String)
            }
        }
    }

    func refresh(manual: Bool = false, queue: Bool = false) {
        guard !moving && review == nil && management == nil else { return }
        if loading {
            scheduled = scheduled || queue || manual
            scheduledManual = scheduledManual || manual
            return
        }
        loading = true
        let config = options
        let location = loc, history = cache, known = remembered
        Task {
            let newIndex = await Task.detached(priority:.userInitiated) {
                if manual { history.reset() }
                return Scanner(location, options:config,history:history,remembered:known).scan()
            }.value
            if config == self.options { accept(newIndex,manual:manual) }
            loading = false
            if scheduled || config != self.options {
                let force = scheduledManual
                scheduled = false; scheduledManual = false
                refresh(manual:force)
            }
        }
    }
    func accept(_ newIndex: Index, manual: Bool = false) {
        let first = !loaded
        loaded = true
        if newIndex.statusReliable {
            var past = remembered
            for (path,info) in newIndex.observed { past[path] = info }
            if past != remembered {
                remembered = past
                if let raw = try? JSONEncoder().encode(past) { defaults.set(raw,forKey:memoryKey) }
            }
        }
        let added = Set(newIndex.cleanup.keys).subtracting(index.cleanup.keys).count
        if added > 0 { notify("有 \(added) 个已删除会话仍有文件，可在左侧查看") }
        else if manual { notify("已刷新 · \(newIndex.fileCount.formatted()) 个文件") }
        scheduleUsage(newIndex, force:manual)
        if !first && pendingSelect == nil && index.bases == newIndex.bases && index.cleanup == newIndex.cleanup && index.statusReliable == newIndex.statusReliable && index.hasHistory == newIndex.hasHistory && index.sessions == newIndex.sessions && index.entries == newIndex.entries && index.error == newIndex.error && index.hasDB == newIndex.hasDB && index.truncated == newIndex.truncated && index.inaccessible == newIndex.inaccessible { return }
        index = newIndex
        if first, let path = index.roots.first(where:{ index.entries[$0]?.count ?? 0 > 0 && (filter.showAutomation || index.sessions[$0]?.automation != true) }) {
            filter.expanded.insert(path)
            if let outputs = index.children[path]?.first(where:{ index.entries[$0]?.area == .outputs && (index.entries[$0]?.count ?? 0) > 0 }) {
                filter.expanded.insert(outputs)
            }
        }
        if let key = pendingSelect, let e = index.entries[key] {
            pendingSelect = nil; reveal(e); return
        }
        pendingSelect = nil
        rebuild(totals:true)
    }
    // Scanning caches and dependencies is much more expensive than refreshing
    // the tree. Queue only changed roots, with a periodic check for hidden edits.
    private func scheduleUsage(_ next: Index, force: Bool) {
        var location = loc
        location.extraBases.formUnion(next.bases.dropFirst())
        var inputs = [String:StorageSource]()
        for (key, session) in next.sessions {
            let source = StorageSource(session,location,previous:next.otherWorkspaces(key))
            inputs[key] = source
            if force || sources[key] != source || next.entries[key] != index.entries[key] ||
                (usage[key]?.measured.timeIntervalSinceNow ?? 0) < -300 {
                waitingForUsage.insert(key)
            }
        }
        if inputs != sources {
            usage = usage.filter { inputs[$0.key] == $0.value.source }
            waitingForUsage.formIntersection(inputs.keys)
            sources = inputs
        }
        guard !measuring, !waitingForUsage.isEmpty else { return }
        measuring = true
        Task {
            while !waitingForUsage.isEmpty {
                let root = current?.root
                let key = root.flatMap { waitingForUsage.contains($0) ? $0 : nil } ?? waitingForUsage.first!
                waitingForUsage.remove(key)
                guard let source = sources[key] else { continue }
                let result = await Task.detached(priority:.utility) { DiskUsage.measure(source) }.value
                if sources[key] == source { usage[key] = result }
            }
            measuring = false
        }
    }
    func locate(_ file: LargeFile) {
        guard FileManager.default.fileExists(atPath:file.path) else { missing(); return }
        NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath:file.path)])
    }
    private func scheduleSearch() {
        searchTask?.cancel()
        searchTask = Task {
            if !search.isEmpty { try? await Task.sleep(nanoseconds:135_000_000) }
            if Task.isCancelled { return }
            filter.text = search.trimmingCharacters(in:.whitespacesAndNewlines)
            filter.collapsedHits = []
            rebuild(goTop:true)
        }
    }
    func rebuild(totals: Bool = false, goTop: Bool = false, reveal: String? = nil) {
        viewGeneration += 1
        let seq = viewGeneration, f = filter, catalog = index
        let refreshBadges = totals || catalog.entries.count > 10_000
        let calculate = { @Sendable () -> ([BrowseLine],Int,[Scope:Int]?) in
            let (items,hits) = f.browse(catalog)
            return (items,hits, refreshBadges ? f.totals(catalog) : nil)
        }
        func install(_ data: ([BrowseLine],Int,[Scope:Int]?)) {
            guard viewGeneration == seq else { return }
            lines = data.0; count = data.1
            if let counts = data.2 { badges = counts }
            if let path = reveal { selected = path }
            else if goTop || selected == nil || !lines.contains(where: { $0.id == selected }) {
                selected = lines.first?.id
            }
            if goTop || reveal != nil { scroll(to:selected) }
        }
        if catalog.entries.count > 10_000 {
            Task { let data = await Task.detached(priority:.userInitiated,operation:calculate).value; install(data) }
        } else { install(calculate()) }
    }
    func scroll(to path: String?) {
        scrollTarget = nil
        DispatchQueue.main.async { [weak self] in self?.scrollTarget = path }
    }
    func go(_ newScope: Scope) {
        scope = newScope
        filter.scope = newScope
        filter.collapsedHits = []
        rebuild(goTop:true)
    }
    func toggle(_ line: BrowseLine) {
        let k = line.id
        selected = k
        if !line.canExpand { return }
        if line.entry.lazyFolder && !line.open {
            options.opened.insert(k)
            refresh(queue:true)
        }
        if filter.filtering {
            if line.open { filter.collapsedHits.insert(k) } else { filter.collapsedHits.remove(k) }
        } else {
            if line.open { filter.expanded.remove(k) } else { filter.expanded.insert(k) }
        }
        rebuild()
    }
    func reveal(_ item: Entry, expand: Bool = false) {
        search = ""
        searchTask?.cancel()
        let session = index.sessions[item.root]
        if scope != .deleted || session?.deleted != true {
            scope = session?.automation == true && (scope == .automation || !filter.showAutomation) ? .automation : .tree
        }
        filter.scope = scope; filter.text = ""; filter.collapsedHits = []
        filter.expanded.formUnion(index.ancestors(of:item.id))
        if expand && item.directory {
            filter.expanded.insert(item.id)
            if item.lazyFolder { options.opened.insert(item.id); refresh(queue:true) }
        }
        if item.directory && item.count == 0 && !item.lazyFolder && index.sessions[item.id]?.deleted != true { filter.showEmpty = true }
        rebuild(totals:true,reveal:item.id)
    }
    func collapse() {
        if filter.filtering { filter.collapsedHits = Set(index.roots) }
        else { filter.expanded.removeAll() }
        rebuild()
    }
    func expandRoots() {
        if filter.filtering { filter.collapsedHits = [] }
        else { filter.expanded.formUnion(index.roots) }
        rebuild()
    }
    func changeEmpty() {
        filter.showEmpty.toggle(); defaults.set(filter.showEmpty,forKey:"empty"); rebuild(totals:true)
    }
    func changeAuto() {
        filter.showAutomation.toggle(); defaults.set(!filter.showAutomation,forKey:"skipAutomation"); rebuild(totals:true)
    }
    func changeHidden() {
        options.includeHidden.toggle(); defaults.set(options.includeHidden,forKey:"hidden"); refresh(queue:true)
    }
    func changeExternal() {
        options.findExternal.toggle()
        defaults.set(!options.findExternal,forKey:"noExternal")
        refresh(queue:true)
    }
    func choose(_ entry: Entry) {
        let picker = NSOpenPanel()
        picker.title = "关联到“"+(index.sessions[entry.root]?.name ?? entry.name)+"”"
        picker.message = "选择文件或文件夹。仅保存路径，不会移动或复制原件。"
        picker.prompt = "关联"
        picker.canChooseFiles = true; picker.canChooseDirectories = true
        picker.allowsMultipleSelection = true
        picker.directoryURL = loc.home
        if picker.runModal() == .OK { link(picker.urls,to:entry.root) }
    }
    func link(_ urls: [URL],to root: String) {
        var stored = Set(options.manual[root] ?? [])
        var ignored = Set(options.ignored[root] ?? [])
        var chosen = [String]()
        for url in urls where url.isFileURL {
            let path = url.standardizedFileURL.path
            if path == root || path.hasPrefix(root+"/") || root.hasPrefix(path+"/") || path == "/" { continue }
            stored.insert(path); ignored.remove(path); chosen.append(path)
            if pendingSelect == nil { pendingSelect = root+"\u{1f}"+path }
        }
        guard !chosen.isEmpty else { notify("请选择当前会话目录以外的文件或子目录"); return }
        options.manual[root] = Array(stored)
        options.ignored[root] = Array(ignored)
        saveLinks()
        filter.expanded.insert(root)
        notify("已关联 \(chosen.count) 项，原件留在原处")
        refresh(queue:true)
    }
    func removeLink(_ entry: Entry) {
        guard entry.isLinked else { return }
        let root = entry.linkRoot ?? entry.root
        options.manual[root]?.removeAll { $0 == entry.path }
        options.ignored[root,default:[]].append(entry.path)
        saveLinks()
        filter.favorites.remove(entry.id)
        defaults.set(Array(filter.favorites),forKey:"stars")
        notify("已取消关联，原文件未改动")
        refresh(queue:true)
    }
    func restoreIgnored() {
        options.ignored = [:]; saveLinks(); refresh(queue:true)
    }
    private func saveLinks() {
        defaults.set(options.manual,forKey:"links")
        defaults.set(options.ignored,forKey:"ignored")
    }
    func changeDeep() {
        options.includeAll.toggle(); refresh(queue:true)
    }
    func favorite(_ e: Entry) {
        if filter.favorites.contains(e.id) { filter.favorites.remove(e.id); notify("已取消收藏") }
        else { filter.favorites.insert(e.id); notify("已加入收藏") }
        defaults.set(Array(filter.favorites).sorted(),forKey:"stars")
        rebuild(totals:true)
    }
    func move(_ direction: Int) {
        guard !lines.isEmpty else { return }
        let pos = lines.firstIndex(where: { $0.id == selected }) ?? 0
        selected = lines[min(max(0,pos+direction),lines.count-1)].id
        scroll(to:selected)
    }
    func arrow(right: Bool) {
        guard let line = lines.first(where: { $0.id == selected }) else { return }
        if !filter.showTree { if right { reveal(line.entry,expand:true) }; return }
        if line.canExpand && line.open != right { toggle(line) }
        else if !right, let parent = line.entry.parent { selected = parent; scroll(to:parent) }
        else if right && line.open { move(1) }
    }
    func notify(_ message: String) {
        toastTask?.cancel()
        toast = message
        toastTask = Task {
            try? await Task.sleep(nanoseconds:1_850_000_000)
            if !Task.isCancelled { toast = "" }
        }
    }
    func copy(_ path: String, message: String = "已复制完整路径") {
        NSPasteboard.general.clearContents()
        NSPasteboard.general.setString(path, forType:.string)
        notify(message)
    }
    func locate(_ e: Entry) {
        if e.isRoot && index.sessions[e.root]?.linkOnly == true { openSession(e); return }
        guard FileManager.default.fileExists(atPath:e.path) || e.alias else { missing(); return }
        NSWorkspace.shared.activateFileViewerSelecting([e.url])
    }
    func missing() {
        problem = "原文件可能已被移动或删除。已重新扫描目录。"
        refresh(queue:true)
    }
    func open(_ e: Entry) {
        guard FileManager.default.fileExists(atPath:e.path) else { missing(); return }
        if e.alias { locate(e); return }
        if !e.directory && (e.kind == .code || ["command","bat","sh","webloc","url","desktop","scpt","workflow"].contains(e.ext)) {
            let editor = URL(fileURLWithPath:"/System/Applications/TextEdit.app",isDirectory:true)
            NSWorkspace.shared.open([e.url],withApplicationAt:editor,configuration:.init()) { _, error in
                if let error { Task { @MainActor in self.problem = error.localizedDescription } }
            }
            return
        }
        if !e.directory && (["app","pkg","dmg","xip","jar","exe","msi","iso","mobileconfig"].contains(e.ext) || FileManager.default.isExecutableFile(atPath:e.path) || e.kind == .archive) {
            locate(e); return
        }
        if !NSWorkspace.shared.open(e.url) { locate(e) }
    }
    private var scopedLocations: Locations {
        var result = loc
        result.extraBases.formUnion(index.bases.filter { $0 != loc.base.path })
        return result
    }
    var cliURL: URL? { CodexCLI.executable(custom:defaults.string(forKey:"codexCLI")) }
    func chooseCLI() {
        let picker = NSOpenPanel()
        picker.title = "选择 Codex 命令行程序"
        picker.message = "请选择你信任的 codex 可执行文件。它会在你确认操作后管理本机会话。"
        picker.showsHiddenFiles = true
        picker.treatsFilePackagesAsDirectories = true
        picker.directoryURL = cliURL?.deletingLastPathComponent() ?? loc.home
        guard picker.runModal() == .OK, let url = picker.url else { return }
        guard CodexCLI.executable(custom:url.path) != nil else { notify("请选择名为 codex 的可执行文件"); return }
        defaults.set(url.path,forKey:"codexCLI")
        notify("已选择 Codex 命令行程序")
    }
    func resetCLI() { defaults.removeObject(forKey:"codexCLI"); notify("已恢复自动查找 Codex") }
    func beginManagement(_ entry: Entry) {
        guard !moving && management == nil && review == nil && entry.isRoot,
              let s = index.sessions[entry.root], s.canOpen else { return }
        guard !loading else { notify("正在刷新，请稍后再试"); return }
        let location = scopedLocations
        moving = true
        Task {
            defer { moving = false }
            do {
                management = try await Task.detached(priority:.userInitiated) {
                    try ThreadPlan.prepare(s,loc:location)
                }.value
            } catch { problem = error.localizedDescription }
        }
    }
    func confirmManagement(_ plan:ThreadPlan, action:ThreadAction, selected:Set<String>) {
        guard !loading, !moving, plan == management, let executable = cliURL else { return }
        let location = scopedLocations
        moving = true
        Task {
            var failure: String?
            var message = ""
            do {
                let (changed,cleanup) = try await Task.detached(priority:.userInitiated) {
                    try plan.apply(action,selected:selected,loc:location,send:{ check in
                        try CodexCLI.run(action,plan:plan,loc:location,executable:executable,beforeWrite:check)
                    })
                }.value
                if !changed.linkOnly {
                    remembered[plan.id] = changed
                    if let data = try? JSONEncoder().encode(remembered) { defaults.set(data,forKey:memoryKey) }
                }
                switch action {
                case .archive: message = "会话已归档，文件已保留"
                case .unarchive: message = "已恢复会话"
                case .delete:
                    message = selected.isEmpty ? "会话已删除，文件已保留" : "会话已删除，\(cleanup.moved.count) 个目录已移到废纸篓"
                    if let error = cleanup.error {
                        failure = "会话已永久删除。已移动 \(cleanup.moved.count) 个目录，其他文件请重新核对。\n"+error
                    }
                }
            } catch { failure = error.localizedDescription+"\n未执行文件清理。" }
            management = nil
            moving = false
            refresh(queue:true)
            if let failure { problem = failure }
            else { notify(message) }
        }
    }
    func beginCleanup(_ entry:Entry) {
        guard review == nil && management == nil && !moving, entry.isRoot, index.sessions[entry.root]?.deleted == true,
              let plan = index.cleanup[entry.root] else { return }
        review = plan
    }
    func cancelCleanup() { if !moving { review = nil } }
    func confirmCleanup(_ plan:CleanupPlan, selected:Set<String>) {
        guard review == plan && !moving && !loading && !selected.isEmpty else { return }
        guard index.cleanup[plan.id] == plan else {
            review = nil
            problem = "文件列表有变化，请重新查看后再确认。"
            return
        }
        moving = true
        let location = scopedLocations
        Task {
            let result = await Task.detached(priority:.userInitiated) {
                Cleanup.execute(plan,selected:selected,loc:location)
            }.value
            review = nil
            moving = false
            if let message = result.error {
                let prefix = result.moved.isEmpty ? "" : "已移动 \(result.moved.count) 个文件夹。其余项目已停止处理。\n"
                problem = prefix+message
            } else {
                notify("已将 \(result.moved.count) 个文件夹移到废纸篓")
            }
            refresh(queue:true)
        }
    }
    func openSession(_ e: Entry) {
        guard index.sessions[e.root]?.canOpen == true,let id = index.sessions[e.root]?.threadID, let url = URL(string:"codex://threads/"+id) else { return }
        if !NSWorkspace.shared.open(url) { problem = "未找到支持 Codex 会话链接的应用。可复制会话标题，在 Codex 中搜索。" }
    }
}
