import SwiftUI
import AppKit

enum StorageText {
    static func bytes(_ size:Int64) -> String {
        if size < 1000 { return "\(size) B" }
        return ByteCountFormatter.string(fromByteCount:size, countStyle:.decimal)
    }
    static func total(_ usage:DiskUsage) -> String {
        (usage.partial ? "≥ " : "") + bytes(usage.allocated)
    }
}

extension Color {
    static let ink = Color(nsColor:.labelColor)
    static let secondaryInk = Color(nsColor:.secondaryLabelColor)
    static let page = Color(nsColor:.textBackgroundColor)
    static let divider = Color(nsColor:.separatorColor).opacity(0.68)
    static let panel = Color(nsColor:.windowBackgroundColor)
    static let action = Color(red:0.11,green:0.44,blue:0.88)
    static let tealInk = Color(red:0.05,green:0.60,blue:0.52)
}
extension Entry {
    var symbol: String {
        if missing { return "questionmark.folder" }
        if alias { return "arrow.turn.up.right" }
        if unreadable { return "folder.badge.questionmark" }
        if isRoot { return "bubble.left.fill" }
        if parent == root {
            if area == .outputs { return "tray.full.fill" }
            if area == .image { return "photo.on.rectangle.angled" }
            if area == .work { return "folder.fill" }
            if area == .visualization { return "chart.bar.xaxis" }
        }
        if directory { return lazyFolder ? "folder.badge.gearshape" : "folder.fill" }
        if ext == "app" { return "macwindow" }
        if ext == "pdf" { return "doc.richtext.fill" }
        switch kind {
        case .code: return "chevron.left.forwardslash.chevron.right"
        case .image: return "photo.fill"
        case .document: return "doc.text.fill"
        case .data: return "tablecells.fill"
        case .media: return "play.rectangle.fill"
        case .archive: return "doc.zipper"
        case .other: return "doc.fill"
        }
    }
    var tint: Color {
        if unreadable || missing { return .orange }
        if isRoot { return .action }
        if parent == root && area == .outputs { return .tealInk }
        if parent == root && area == .image { return .purple }
        if directory { return lazyFolder ? .secondary : .cyan }
        if ext == "pdf" { return .red }
        switch kind {
        case .code: return .indigo
        case .image: return .purple
        case .document: return .blue
        case .data: return .tealInk
        case .media: return .pink
        case .archive: return .orange
        case .other: return .secondary
        }
    }
    var description: String {
        if missing { return "未找到原件" }
        if unreadable { return "无法读取" }
        if alias { return "符号链接" }
        if isRoot { return "会话" }
        if directory { return lazyFolder ? "按需载入" : "文件夹" }
        if ext == "app" { return "应用程序" }
        return ext.isEmpty ? kind.rawValue : String(ext.uppercased().prefix(16))+" 文件"
    }
    var byteLabel: String {
        if directory || alias || ext == "app" { return "—" }
        return ByteCountFormatter.string(fromByteCount:size,countStyle:.file)
    }
    var openLabel: String {
        if directory { return "打开文件夹" }
        if !alias && kind == .code { return "以文本打开" }
        if alias || kind == .archive || ["app","pkg","dmg","xip","jar","exe","msi","iso","mobileconfig"].contains(ext) { return "在 Finder 中查看" }
        return "打开文件"
    }
}
enum DateText {
    private static func formatter(_ template: String) -> DateFormatter {
        let f = DateFormatter(); f.locale = Locale(identifier:"zh_CN"); f.dateFormat = template; return f
    }
    static let detail = formatter("yyyy-MM-dd HH:mm")
    static let full = formatter("yyyy-MM-dd")
    static let time = formatter("HH:mm")
    static let short = formatter("MM-dd HH:mm")
    static func relative(_ d: Date) -> String {
        if Calendar.current.isDateInToday(d) { return "今天 "+time.string(from:d) }
        if Calendar.current.isDateInYesterday(d) { return "昨天 "+time.string(from:d) }
        if Calendar.current.isDate(d,equalTo:Date(),toGranularity:.year) { return short.string(from:d) }
        return full.string(from:d)
    }
}
struct ToolButton: View {
    let image: String
    let hint: String
    var active = false
    var run: () -> Void
    @State private var hover = false
    var body: some View {
        Button(action:run) {
            Image(systemName:image).font(.system(size:14,weight:.medium))
                .foregroundStyle(active ? Color.action : hover ? Color.ink : Color.secondaryInk)
                .frame(width:29,height:29)
                .background(hover ? Color.primary.opacity(0.065) : Color.clear,in:RoundedRectangle(cornerRadius:6))
                .contentShape(Rectangle())
        }.buttonStyle(.plain).help(hint).accessibilityLabel(hint).onHover { hover = $0 }
    }
}
struct AppMark: View {
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius:10).fill(LinearGradient(colors:[Color(red:0.24,green:0.64,blue:1),.action,Color.indigo],startPoint:.topLeading,endPoint:.bottomTrailing))
            Image(systemName:"folder.fill").font(.system(size:22,weight:.semibold)).foregroundStyle(.white)
            Image(systemName:"chevron.left.forwardslash.chevron.right").font(.system(size:10,weight:.bold)).foregroundStyle(Color.action).offset(y:2)
        }.frame(width:36,height:36)
    }
}
struct EntryBadge: View {
    let e: Entry
    var size: CGFloat = 27
    var body: some View {
        ZStack {
            RoundedRectangle(cornerRadius:size*0.25).fill(e.tint.opacity(e.isRoot ? 0.115 : 0))
            Image(systemName:e.symbol).font(.system(size:size*(e.isRoot ? 0.48 : 0.58),weight:e.kind == .code ? .semibold : .regular)).foregroundStyle(e.tint)
        }.frame(width:size,height:size)
    }
}
struct ActionMenu: View {
    @ObservedObject var model: Library
    let entry: Entry
    var body: some View {
        if !entry.missing {
        Button(entry.openLabel) { model.open(entry) }
        if !entry.directory && !entry.alias { Button("快速查看") { model.preview = entry } }
        Button("在 Finder 中显示") { model.locate(entry) }
        }
        Button("复制完整路径") { model.copy(entry.path) }
        Button("复制名称") { model.copy(entry.name,message:"已复制名称") }
        Divider()
        Button(model.filter.favorites.contains(entry.id) ? "取消收藏" : "加入收藏") { model.favorite(entry) }
        Button("关联外部文件或文件夹…") { model.choose(entry) }
        if entry.isLinked { Button("取消关联（保留原件）") { model.removeLink(entry) } }
        Button("在文件树中显示") { model.reveal(entry,expand:entry.directory) }
        if let s = model.index.sessions[entry.root], s.threadID != nil {
            Divider()
            if s.canOpen { Button("回到 Codex 会话") { model.openSession(entry) } }
            Button("复制会话标题") { model.copy(s.name,message:"已复制会话标题") }
            if entry.isRoot && s.canOpen {
                Divider()
                Button(s.state == .archived ? "恢复或删除会话…" : "归档或删除会话…") { model.beginManagement(entry) }
            }
            if entry.isRoot && model.index.cleanup[entry.root] != nil {
                Divider()
                Button("清理会话文件…",role:.destructive) { model.beginCleanup(entry) }
            }
        }
    }
}
