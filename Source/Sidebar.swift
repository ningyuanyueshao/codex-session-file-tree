import SwiftUI

struct Sidebar: View {
    @ObservedObject var model: Library
    @State private var hovered: Scope?
    @State private var info = false
    private var activeBase: URL {
        if let current = model.current, let root = Locations.baseOf(current.root),
           FileManager.default.fileExists(atPath:root) { return URL(fileURLWithPath:root,isDirectory:true) }
        if let path = model.index.bases.first(where:{ FileManager.default.fileExists(atPath:$0) }) {
            return URL(fileURLWithPath:path,isDirectory:true)
        }
        return model.loc.base
    }
    var body: some View {
        VStack(alignment:.leading,spacing:0) {
            HStack(spacing:10) {
                AppMark()
                VStack(alignment:.leading,spacing:2) {
                    Text("会话文件树").font(.system(size:17,weight:.semibold))
                    Text("Codex 本地文件").font(.system(size:11)).foregroundStyle(.secondary)
                }
            }.padding(.horizontal,18).padding(.top,45).padding(.bottom,18)
            ScrollView(.vertical,showsIndicators:false) {
                VStack(alignment:.leading,spacing:2) {
                    section("浏览")
                    ForEach([Scope.tree,.recent,.outputs,.outside,.starred,.deleted],id:\.self) { item($0) }
                    section("文件类型").padding(.top,17)
                    ForEach(Scope.allCases.filter{$0.filter != nil},id:\.self) { s in
                        if [.code,.docs,.pictures,.tables].contains(s) || model.badges[s,default:0] != 0 {
                            item(s)
                        }
                    }
                }.padding(.horizontal,11).padding(.bottom,15)
            }
            VStack(spacing:10) {
                Divider()
                Button { NSWorkspace.shared.open(activeBase) } label: {
                    HStack(spacing:9) {
                        Image(systemName:"folder").frame(width:15)
                        Text("打开 Codex 目录")
                        Spacer()
                        Image(systemName:"arrow.up.right").font(.system(size:10))
                    }.frame(height:22).contentShape(Rectangle())
                }.buttonStyle(.plain).help(activeBase.path)
                HStack(spacing:7) {
                    if model.loading { ProgressView().controlSize(.mini).frame(width:10) }
                    else { Circle().fill(warning ? Color.orange : .tealInk).frame(width:7,height:7) }
                    Text(status).lineLimit(1).font(.system(size:11)).foregroundStyle(.secondary)
                    Spacer()
                    Button { info.toggle() } label: { Image(systemName:"info.circle").foregroundStyle(.secondary).font(.system(size:13)) }
                        .buttonStyle(.plain).help("了解收录范围").popover(isPresented:$info,arrowEdge:.trailing) { about }
                }
            }.font(.system(size:12)).padding(.horizontal,19).padding(.bottom,17)
        }.frame(width:202).frame(maxHeight:.infinity)
            .background(Color.panel.overlay(Color.action.opacity(0.022)))
    }
    var warning: Bool { !model.index.statusReliable || model.index.inaccessible > 0 || model.index.truncated || model.index.error != nil }
    var status: String {
        if model.loading { return model.options.includeAll ? "正在扫描全部目录…" : "正在刷新…" }
        if model.index.error != nil { return "目录不可用" }
        if model.index.truncated { return "已达索引上限" }
        if model.index.inaccessible > 0 { return "\(model.index.inaccessible) 个目录不可读" }
        if !model.index.hasDB { return "使用文件夹名" }
        if !model.index.statusReliable { return "暂停判断删除状态" }
        return model.options.includeAll ? "深度扫描 · 手动刷新" : "本地自动刷新"
    }
    var about: some View {
        VStack(alignment:.leading,spacing:12) {
            Text("文件来自哪里？").font(.headline)
            Text("合并“文稿 / Codex”和本机索引中其他已核实的会话目录，以及按会话 ID 匹配的生成图片和可视化文件。通过本机 Codex 索引读取标题。可从成功的文件变更和写入命令中识别外部路径，不解析聊天正文。")
            Text("“已删除会话”依据本机索引与历史路径判断。归档会话保留。仅在你确认后移动勾选的专属目录。")
            Text("文件保留在原处。收藏只记住路径，原文件被移动或删除后，收藏无法替代备份。")
            Text("默认隐藏空目录、隐藏文件，依赖与大目录按需加载。点开目录或开启“扫描全部依赖”即可查看更多。搜索和数量只覆盖已加载的文件。")
            if model.options.findExternal && !model.index.hasHistory { Text("工具记录不可用，外部文件可手动关联。").foregroundStyle(.orange) }
            if !model.index.hasDB { Text("未能读取 Codex 标题索引，已使用目录名。").foregroundStyle(.orange) }
            if model.index.truncated { Text("当前已加载约 18 万项，剩余文件可在 Finder 中查看。").foregroundStyle(.orange) }
            Text("⌘F 搜索    ⌘R 刷新    空格预览\n⌘⇧C 复制路径    ⌘↩ 在 Finder 中显示").font(.caption).foregroundStyle(.secondary)
        }.font(.system(size:13)).lineSpacing(3).fixedSize(horizontal:false,vertical:true).frame(width:300,alignment:.leading).padding(19)
    }
    func section(_ name: String) -> some View {
        Text(name).font(.system(size:11,weight:.medium)).foregroundStyle(.secondary).padding(.leading,9).padding(.bottom,5)
    }
    func item(_ s: Scope) -> some View {
        let active = model.scope == s
        return Button {
            model.wantSearch = false; model.go(s)
        } label: {
            HStack(spacing:9) {
                Image(systemName:s.icon).font(.system(size:14,weight:active ? .medium : .regular))
                    .frame(width:19).foregroundStyle(active ? Color.action : s == .starred || (s == .deleted && model.badges[s,default:0] > 0) ? Color.orange : Color.secondaryInk)
                Text(s.rawValue).font(.system(size:13,weight:active ? .semibold : .regular))
                Spacer(minLength:4)
                Text(model.badges[s,default:0].formatted()).monospacedDigit().font(.system(size:11,weight:.medium))
                    .foregroundStyle(active ? Color.action : Color.secondaryInk)
            }.padding(.horizontal,10).frame(height:33).foregroundStyle(active ? Color.action : Color.ink)
                .background(active ? Color.action.opacity(0.115) : hovered == s ? Color.primary.opacity(0.045) : Color.clear,in:RoundedRectangle(cornerRadius:7)).contentShape(Rectangle())
        }.buttonStyle(.plain).onHover { flag in if flag { hovered = s } else if hovered == s { hovered = nil } }
    }
}
