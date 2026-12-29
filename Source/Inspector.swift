import SwiftUI
import AppKit

struct Inspector: View {
    @ObservedObject var model: Library
    let e: Entry
    var session: SessionInfo? { model.index.sessions[e.root] }
    var title: String { model.index.title(e) }
    var star: Bool { model.filter.favorites.contains(e.id) }
    var body: some View {
        ScrollView {
            VStack(alignment:.leading,spacing:15) {
                HStack(alignment:.center,spacing:5) {
                    Text(e.isRoot ? "会话详情" : e.directory ? "文件夹详情" : "文件详情").font(.system(size:12,weight:.medium)).foregroundStyle(.secondary)
                    Spacer()
                    ToolButton(image:star ? "star.fill" : "star",hint:star ? "取消收藏" : "加入收藏",active:star) { model.favorite(e) }
                    Menu { ActionMenu(model:model,entry:e) } label: { Image(systemName:"ellipsis.circle").font(.system(size:15)).frame(width:20,height:27) }.menuStyle(.borderlessButton).menuIndicator(.hidden).fixedSize().help("更多操作")
                }
                if e.isRoot && session?.linkOnly == true {
                    Text("此会话没有独立工作目录，仅显示按会话 ID 关联的文件。").font(.system(size:12)).foregroundStyle(.secondary)
                } else if e.missing && e.isRoot && session?.deleted == true {
                    EmptyView()
                } else if e.missing {
                    Label("原路径已失效或暂时无法访问",systemImage:"exclamationmark.triangle").font(.system(size:12)).foregroundStyle(.orange)
                } else if !e.directory {
                    FilePreview(e:e).frame(height:195).clipShape(RoundedRectangle(cornerRadius:9))
                        .overlay(RoundedRectangle(cornerRadius:9).stroke(Color.divider,lineWidth:1))
                        .overlay(alignment:.topTrailing) {
                            if !e.alias {
                                ToolButton(image:"arrow.up.left.and.arrow.down.right",hint:"放大预览（空格）") { model.preview = e }
                                    .background(.regularMaterial,in:RoundedRectangle(cornerRadius:6)).padding(6)
                            }
                        }
                }
                HStack(alignment:.top,spacing:10) {
                    if e.directory { EntryBadge(e:e,size:35) }
                    VStack(alignment:.leading,spacing:5) {
                        Text(title).font(.system(size:e.isRoot ? 17 : 15,weight:.semibold)).lineSpacing(2)
                            .textSelection(.enabled).fixedSize(horizontal:false,vertical:true)
                        Text(caption).font(.system(size:11.5)).foregroundStyle(.secondary).lineLimit(2)
                    }
                }
                if session?.deleted == true { deletionNotice }
                if e.isRoot, let session, session.canOpen {
                    Button { model.beginManagement(e) } label: {
                        Label(session.state == .archived ? "恢复或删除会话…" : "归档或删除会话…",
                              systemImage:session.state == .archived ? "arrow.uturn.backward" : "archivebox")
                            .font(.system(size:12.5,weight:.medium)).foregroundStyle(Color.action)
                    }.buttonStyle(.plain).disabled(model.moving)
                }
                if !e.missing { buttons }
                if e.isRoot { storage }
                if e.directory && (!e.missing || e.isRoot) && !e.unreadable { children }
                Divider()
                if let session {
                    VStack(alignment:.leading,spacing:8) {
                        if !e.isRoot {
                            small("来源会话")
                            Button { if let root = model.index.entries[e.root] { model.reveal(root,expand:true) } } label: {
                                Label(session.name,systemImage:"bubble.left").font(.system(size:12,weight:.medium)).lineLimit(2).foregroundStyle(Color.action).multilineTextAlignment(.leading)
                            }.buttonStyle(.plain).help("在文件树中展开会话")
                        }
                        if e.isRoot { value("会话日期",session.day) }
                        if !e.missing { value(e.isRoot ? "最近活动" : "最后修改",DateText.detail.string(from:e.date)) }
                        if let origin = e.origin { value("关联来源",origin.rawValue) }
                        if session.canOpen {
                            Button { model.openSession(e) } label: {
                                HStack { Text("回到 Codex 会话"); Image(systemName:"arrow.up.right").font(.system(size:10)) }
                                    .font(.system(size:12)).foregroundStyle(Color.action)
                            }.buttonStyle(.plain).padding(.top,2)
                        }
                    }
                }
                pathSection
                Divider()
                VStack(alignment:.leading,spacing:12) {
                    Button { model.choose(e) } label: {
                        Label("关联外部文件或文件夹…",systemImage:"link.badge.plus").font(.system(size:12.5,weight:.medium)).foregroundStyle(Color.action)
                    }.buttonStyle(.plain).help("把其他位置的文件关联到此会话，保留原件")
                    if e.isLinked {
                        Button { model.removeLink(e) } label: { Label("取消关联，保留原件",systemImage:"link.badge.minus").font(.system(size:12)).foregroundStyle(.secondary) }.buttonStyle(.plain)
                    }
                }
            }.padding(.horizontal,19).padding(.top,10).padding(.bottom,24).frame(maxWidth:.infinity,alignment:.leading)
        }.frame(width:294).background(Color.panel.opacity(0.46))
    }
    var storage: some View {
        VStack(alignment:.leading,spacing:9) {
            HStack(spacing:6) {
                Image(systemName:"internaldrive").foregroundStyle(Color.action)
                Text("磁盘占用").font(.system(size:12,weight:.semibold))
                Spacer()
                if let report = model.usage[e.root] {
                    Text(StorageText.total(report)).monospacedDigit().font(.system(size:15,weight:.semibold))
                        .help("\(report.allocated.formatted()) 字节")
                } else { small("统计中…") }
            }
            if let report = model.usage[e.root] {
                Text("\(report.files.formatted()) 个文件 · 文件大小合计 "+StorageText.bytes(report.logical))
                    .font(.system(size:11.5)).foregroundStyle(.secondary)
                if report.partial {
                    Text("部分内容无法读取，仅显示已统计的占用和文件。")
                        .font(.system(size:11.5)).foregroundStyle(.orange).fixedSize(horizontal:false,vertical:true)
                }
                if !report.largest.isEmpty {
                    Divider()
                    small("最大文件 · 前 \(report.largest.count) 项")
                    ForEach(Array(report.largest.enumerated()),id:\.element.path) { rank,file in
                        Button { model.locate(file) } label: {
                            HStack(spacing:6) {
                                Text("\(rank+1)").font(.system(size:10.5,weight:.medium)).foregroundStyle(Color.action)
                                    .frame(width:15,height:16).background(Color.action.opacity(0.085),in:RoundedRectangle(cornerRadius:4))
                                Text(file.name).font(.system(size:12)).lineLimit(1).truncationMode(.middle)
                                Spacer(minLength:2)
                                Text(StorageText.bytes(file.bytes)).font(.system(size:11.5)).foregroundStyle(.secondary)
                                    .monospacedDigit().fixedSize()
                            }.frame(height:20).contentShape(Rectangle())
                        }.buttonStyle(.plain).help("在 Finder 中定位 · \(file.bytes.formatted()) 字节\n"+file.path)
                         .accessibilityHint("在 Finder 中定位文件")
                    }
                }
            }
            Text("含隐藏文件和依赖，不含外部关联文件")
                .font(.system(size:10.5)).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
        }.padding(11).frame(maxWidth:.infinity,alignment:.leading)
            .background(Color.primary.opacity(0.035),in:RoundedRectangle(cornerRadius:9))
    }
    @ViewBuilder var deletionNotice: some View {
        VStack(alignment:.leading,spacing:8) {
            Label("会话已删除",systemImage:"bubble.left.and.exclamationmark.bubble.right")
                .font(.system(size:13,weight:.semibold)).foregroundStyle(.orange)
            if e.isRoot {
                Text(e.missing ? "原工作目录已不在，其他位置仍有文件。" : "本机索引中已找不到此会话。原文件仍在，清理前可以展开查看。")
                    .font(.system(size:12)).lineSpacing(2).fixedSize(horizontal:false,vertical:true)
                if model.index.cleanup[e.root] != nil {
                    Button { model.beginCleanup(e) } label: {
                        Label("清理会话文件…",systemImage:"trash")
                            .font(.system(size:12.5,weight:.medium)).foregroundStyle(Color.red)
                            .frame(maxWidth:.infinity).frame(height:30)
                            .background(Color.red.opacity(0.085),in:RoundedRectangle(cornerRadius:6))
                    }.buttonStyle(.plain).help("选择目录并确认移到废纸篓")
                } else {
                    Text("没有可安全清理的专属目录。外部文件、项目和当前应用所在目录均保留。")
                        .font(.system(size:11.5)).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                }
            } else if let root = model.index.entries[e.root] {
                Button("查看该会话的残留文件") { model.reveal(root,expand:true) }.buttonStyle(.link)
            }
        }.padding(11).frame(maxWidth:.infinity,alignment:.leading)
            .background(Color.orange.opacity(0.075),in:RoundedRectangle(cornerRadius:8))
    }
    var caption: String {
        if e.isRoot { return (session?.automation == true ? "定时任务" : "非项目会话")+" · 已载入 "+e.count.formatted()+" 个文件" }
        if e.directory { return e.lazyFolder ? "文件夹 · 展开后加载" : "文件夹 · \(e.count.formatted()) 个文件" }
        if e.missing { return "外部文件 · 未找到" }
        return e.description+(e.byteLabel == "—" ? "" : " · "+e.byteLabel)
    }
    var buttons: some View {
        HStack(spacing:8) {
            Button { model.locate(e) } label: {
                Label("在 Finder 中显示",systemImage:"folder").font(.system(size:12.5,weight:.medium)).frame(maxWidth:.infinity).frame(height:31).foregroundStyle(.white)
                    .background(Color.action,in:RoundedRectangle(cornerRadius:7))
            }.buttonStyle(.plain).help("在 Finder 中选中原件（⌘↩）")
            if e.openLabel != "在 Finder 中查看" {
                Button { model.open(e) } label: {
                    Text(e.kind == .code && !e.directory ? "文本打开" : "打开").font(.system(size:12.5,weight:.medium))
                        .frame(width:73,height:31).background(Color.primary.opacity(0.065),in:RoundedRectangle(cornerRadius:7))
                }.buttonStyle(.plain).help(e.openLabel)
            }
        }
    }
    @ViewBuilder var children: some View {
        let items = (model.index.children[e.id] ?? []).compactMap { model.index.entries[$0] }
        let visible = items.filter { model.filter.showEmpty || !$0.directory || $0.count > 0 || $0.lazyFolder || $0.isLinked || !(model.index.children[$0.id] ?? []).isEmpty }
        if !visible.isEmpty {
            VStack(alignment:.leading,spacing:4) {
                small(e.isRoot ? "会话内容" : "目录内容").padding(.bottom,3)
                ForEach(visible.prefix(5)) { child in
                    Button { model.reveal(child,expand:child.directory) } label: {
                        HStack(spacing:6) {
                            EntryBadge(e:child,size:22)
                            Text(child.display).font(.system(size:12)).lineLimit(1).truncationMode(.middle)
                            Spacer(minLength:4)
                            if child.missing { Text("未找到").foregroundStyle(.orange) }
                            else if child.directory && !child.lazyFolder { Text(child.count.formatted()).foregroundStyle(.secondary) }
                            Image(systemName:"chevron.right").foregroundStyle(.secondary).font(.system(size:9))
                        }.font(.system(size:11)).frame(height:25).contentShape(Rectangle())
                    }.buttonStyle(.plain).help(child.path)
                }
                if visible.count > 5 {
                    Button("在文件树中查看全部 \(visible.count) 项") { model.reveal(e,expand:true) }.buttonStyle(.plain).font(.caption).foregroundStyle(Color.action)
                }
            }
        } else if e.lazyFolder {
            Button("加载这个文件夹") { model.reveal(e,expand:true) }.buttonStyle(.link)
        }
    }
    var pathSection: some View {
        VStack(alignment:.leading,spacing:6) {
            HStack {
                small(e.isRoot && session?.linkOnly == true ? "会话链接" : "原始路径")
                Spacer()
                Button { model.copy(e.path) } label: {
                    Label(e.isRoot && session?.linkOnly == true ? "复制链接" : "复制路径",systemImage:"doc.on.doc").font(.system(size:11)).foregroundStyle(Color.action)
                }.buttonStyle(.plain).help("复制绝对路径（⌘⇧C）")
            }
            Text((e.path as NSString).abbreviatingWithTildeInPath)
                .font(.system(size:11.5,design:.monospaced)).lineSpacing(2.5)
                .foregroundStyle(.secondary).textSelection(.enabled).fixedSize(horizontal:false,vertical:true).help(e.path)
        }
    }
    func value(_ k:String,_ v:String) -> some View {
        HStack(alignment:.top) { small(k); Spacer(); Text(v).font(.system(size:12)).monospacedDigit().textSelection(.enabled) }
    }
    func small(_ name:String) -> some View { Text(name).font(.system(size:11.5,weight:.medium)).foregroundStyle(.secondary) }
}
