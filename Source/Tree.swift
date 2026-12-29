import SwiftUI

struct FileLine: View {
    let line: BrowseLine
    let model: Library
    let tree: Bool
    let isSelected: Bool
    let star: Bool
    let text: String
    let subtitle: String?
    let usage: DiskUsage?
    @State var hovering = false
    var e: Entry { line.entry }
    private var inner: some View {
        HStack(spacing:0) {
            if tree {
                Color.clear.frame(width:CGFloat(min(line.level,7))*16,height:1)
                Button { model.wantSearch = false; model.toggle(line) } label: {
                    Image(systemName:"chevron.right").font(.system(size:10,weight:.bold)).rotationEffect(.degrees(line.open ? 90 : 0))
                        .foregroundStyle(Color.secondaryInk).opacity(line.canExpand ? 1 : 0)
                        .frame(width:20,height:30).contentShape(Rectangle())
                }.buttonStyle(.plain).disabled(!line.canExpand)
            }
            EntryBadge(e:e,size:e.isRoot ? 29 : 25).padding(.trailing,9)
            labels
            Spacer(minLength:6)
            if hovering && !e.missing {
                Button { model.locate(e) } label: {
                    Image(systemName:"folder.badge.magnifyingglass").font(.system(size:14)).foregroundStyle(Color.action).frame(width:24,height:26).contentShape(Rectangle())
                }.buttonStyle(.plain).help("在 Finder 中显示")
            }
            VStack(alignment:.trailing,spacing:2) {
                if e.isRoot {
                    Text(usage.map(StorageText.total) ?? "统计中…")
                        .font(.system(size:11.5,weight:.medium)).foregroundStyle(usage?.partial == true ? Color.orange : Color.ink)
                }
                Text(sizeLabel).font(.system(size:e.isRoot ? 10.5 : 11)).foregroundStyle(.secondary)
            }.monospacedDigit().lineLimit(1).frame(width:86,alignment:.trailing)
            Text(e.isRoot ? (model.index.sessions[e.root]?.day ?? "") : DateText.relative(e.date))
                .font(.system(size:11)).monospacedDigit().foregroundStyle(.secondary).frame(width:96,alignment:.trailing)
        }
    }
    private var labels: some View {
            VStack(alignment:.leading,spacing:3) {
                HStack(spacing:5) {
                    Text(text).font(.system(size: e.isRoot ? 13.5 : 13,weight:e.isRoot ? .semibold : .regular))
                        .lineLimit(1).truncationMode(e.isRoot ? .tail : .middle)
                    if e.isRoot, let state = model.index.sessions[e.root]?.state, state != .active {
                        Text(state == .deleted ? "会话已删除" : state == .archived ? "已归档" : "未匹配")
                            .font(.system(size:10.5,weight:.medium)).foregroundStyle(state == .deleted ? Color.orange : Color.secondaryInk)
                            .padding(.horizontal,6).padding(.vertical,2)
                            .background((state == .deleted ? Color.orange : Color.secondaryInk).opacity(0.12),in:RoundedRectangle(cornerRadius:4))
                            .fixedSize()
                    }
                    if star { Image(systemName:"star.fill").font(.system(size:10)).foregroundStyle(.orange) }
                    if tree && !e.isRoot && e.parent == e.root && [.work,.outputs].contains(e.area) {
                        Text(e.area.rawValue).font(.system(size:10.5)).foregroundStyle(.secondary).lineLimit(1)
                    }
                }
                if let subtitle {
                    Text(subtitle).font(.system(size:11)).foregroundStyle(.secondary).lineLimit(1).truncationMode(.middle)
                }
            }.layoutPriority(1)
    }
    private var fill: Color {
        if isSelected { return Color.action.opacity(0.105) }
        return hovering ? Color.primary.opacity(0.04) : Color.clear
    }
    var body: some View {
        inner
        .padding(.leading,tree ? 5 : 11).padding(.trailing,13)
        .frame(height:subtitle != nil ? 52 : e.isRoot ? 45 : 35)
        .background(fill,in:RoundedRectangle(cornerRadius:7))
        .overlay(RoundedRectangle(cornerRadius:7).stroke(isSelected ? Color.action.opacity(0.23) : .clear,lineWidth:1))
        .contentShape(Rectangle())
        .onHover { hovering = $0 }
        .onTapGesture {
            model.wantSearch = false
            model.selected = line.id
            if tree && e.directory {
                if NSApp.currentEvent?.clickCount != 2 { model.toggle(line) }
            } else if NSApp.currentEvent?.clickCount == 2 {
                if e.directory { model.reveal(e,expand:true) }
                else { model.open(e) }
            }
        }
        .contextMenu { ActionMenu(model:model,entry:e) }
        .help(text+"\n"+e.path)
        .accessibilityLabel([text,usage.map(StorageText.total) ?? "",sizeLabel].joined(separator:" "))
    }
    var sizeLabel: String {
        if e.isRoot, let usage { return usage.files.formatted()+" 个文件" }
        if e.missing && !e.isRoot { return "未找到" }
        if e.unreadable { return "不可读取" }
        if e.lazyFolder { return "按需载入" }
        if e.directory { return e.count.formatted()+" 个文件" }
        return e.byteLabel
    }
}

struct FileTree: View {
    @ObservedObject var model: Library
    var tree: Bool { model.filter.showTree }
    var body: some View {
        VStack(spacing:0) {
            HStack(spacing:5) {
                Text(tree ? "会话 / 文件名" : "文件名 / 来源会话")
                Spacer()
                Text(tree ? "占用 / 大小" : "大小").frame(width:86,alignment:.trailing)
                    .help("会话显示专属目录的磁盘占用与文件数，单个文件显示文件大小")
                Text(tree ? "日期" : "最后修改").frame(width:91,alignment:.trailing)
            }.font(.system(size:11,weight:.medium)).foregroundStyle(.secondary).frame(height:35).padding(.horizontal,24)
            Divider().padding(.horizontal,13)
            if model.lines.isEmpty { empty }
            else {
                ScrollViewReader { reader in
                    ScrollView {
                        LazyVStack(alignment:.leading,spacing:2) {
                            ForEach(model.lines) { line in
                                let e = line.entry
                                FileLine(line:line,model:model,tree:tree,isSelected:model.selected == e.id,star:model.filter.favorites.contains(e.id),text:model.index.title(e),subtitle:secondary(e),usage:e.isRoot ? model.usage[e.root] : nil).id(e.id)
                            }
                        }.padding(.horizontal,11).padding(.vertical,9)
                    }.onChange(of:model.scrollTarget) { _, target in
                        if let target { reader.scrollTo(target) }
                    }
                }
            }
            Divider()
            HStack(spacing:6) {
                if tree {
                    Button { model.collapse() } label: { Label("全部收起",systemImage:"arrow.up.right.and.arrow.down.left") }.buttonStyle(.plain)
                    Divider().frame(height:11)
                    Button("展开会话") { model.expandRoots() }.buttonStyle(.plain)
                } else if let entry = model.current {
                    Button { model.reveal(entry,expand:entry.directory) } label: { Label("在文件树中显示",systemImage:"list.bullet.indent") }.buttonStyle(.plain)
                }
                Spacer()
                if model.filter.filtering { Text("匹配 \(model.count) "+(tree ? "个会话" : "项")) }
                else if model.scope == .deleted { Text("\(model.count) 个已删除会话") }
                else if model.scope == .automation { Text("\(model.count) 个定时任务会话") }
                else if tree { Text("\(model.count) 个会话 · \(model.badges[.recent,default:0].formatted()) 个文件") }
                else { Text("\(model.count.formatted()) 项") }
            }.font(.system(size:11.5)).foregroundStyle(.secondary).padding(.horizontal,20).frame(height:37)
        }.frame(minWidth:440,maxWidth:.infinity,maxHeight:.infinity).background(Color.page)
    }
    func secondary(_ e: Entry) -> String? {
        guard let s = model.index.sessions[e.root] else { return nil }
        if tree {
            if e.isLinked { return "外部 · "+model.index.relative(e) }
            if s.deleted && e.isRoot { return e.missing ? "原会话目录已不在 · 仍有其他文件" : s.folder }
            if s.automation && e.isRoot { return "定时任务 · "+s.folder }
            return nil
        }
        return e.isRoot ? s.day : s.name+"  /  "+model.index.relative(e)
    }
    var empty: some View {
        VStack(spacing:12) {
            if model.loading || !model.loaded { ProgressView(); Text("正在读取本地目录…") }
            else {
                Image(systemName:model.canClear ? "magnifyingglass" : model.scope == .starred ? "star" : "folder").font(.system(size:36,weight:.light)).foregroundStyle(.secondary)
                Text(emptyTitle).font(.system(size:16,weight:.medium))
                Text(emptyText).font(.system(size:13)).lineSpacing(3).foregroundStyle(.secondary).frame(maxWidth:340).multilineTextAlignment(.center)
                if model.canClear { Button("清除搜索") { model.search = "" } }
                else if model.scope != .tree { Button("查看"+model.filter.label(.tree)) { model.go(.tree) } }
                else if model.index.error == nil && !model.filter.showEmpty { Button("显示未匹配的空目录") { model.changeEmpty() } }
                else { Button("重新扫描") { model.refresh(manual:true) } }
            }
        }.frame(maxWidth:.infinity,maxHeight:.infinity).padding()
    }
    var emptyTitle: String {
        if model.index.error != nil { return "无法读取会话目录" }
        if model.canClear { return "没有匹配项" }
        if model.scope == .automation { return "暂无定时任务会话" }
        if model.scope == .deleted { return model.index.statusReliable ? "没有待清理的会话" : "暂时无法核对会话状态" }
        if model.scope == .starred { return "还没有收藏" }
        return "这里暂时没有文件"
    }
    var emptyText: String {
        if let message = model.index.error { return message }
        if model.canClear { return "试试会话标题、日期或文件名。搜索依赖目录时，可以在右上角打开“扫描全部依赖”。" }
        if model.scope == .automation { return "Codex 标记为自动任务的非项目会话会出现在这里。" }
        if model.scope == .deleted {
            return model.index.statusReliable ? "当已记录的会话从 Codex 中删除后，仍保留在本机的文件会出现在这里。归档会话不会列入。" : "Codex 索引不可用或无法验证。为保护你的文件，已暂停清理。"
        }
        if model.scope == .starred { return "选中文件、文件夹或会话，点右上方的星标，就可以在这里快速找到它。" }
        if model.scope == .outside {
            if !model.options.findExternal { return "自动识别已关闭。可以在右上角菜单启用“识别外部写入”，或手动关联。" }
            if !model.index.hasHistory { return "无法读取工具记录。请从会话详情中手动关联文件或文件夹。" }
            return "暂未找到明确写到会话目录之外的文件。选择会话，再点“关联外部文件”即可手动添加。"
        }
        return "会话中写入的新文件会自动出现。"
    }
}
