import SwiftUI

struct CleanupReview: View {
    @ObservedObject var model: Library
    let plan: CleanupPlan
    @State private var selected: Set<String>
    init(model:Library,plan:CleanupPlan) {
        self.model = model
        self.plan = plan
        _selected = State(initialValue:Set(plan.folders.map(\.path)))
    }
    var body: some View {
        VStack(alignment:.leading,spacing:16) {
            HStack(alignment:.top,spacing:13) {
                Image(systemName:"trash").font(.system(size:23,weight:.medium)).foregroundStyle(.red)
                    .frame(width:45,height:45).background(Color.red.opacity(0.095),in:RoundedRectangle(cornerRadius:12))
                VStack(alignment:.leading,spacing:5) {
                    Text("将所选文件夹移到废纸篓？").font(.system(size:18,weight:.semibold))
                    Text(plan.session.name+" · "+plan.session.day).font(.system(size:13)).foregroundStyle(.secondary)
                        .lineLimit(3).fixedSize(horizontal:false,vertical:true)
                }
            }
            Text("根据本机索引判断，会话已删除。请核对下方路径。整个文件夹都会移动，包括隐藏文件和未展开的内容。")
                .font(.system(size:13)).lineSpacing(3).fixedSize(horizontal:false,vertical:true)
            ScrollView {
                VStack(alignment:.leading,spacing:0) {
                    ForEach(plan.folders) { folder in
                        if folder.id != plan.folders.first?.id { Divider() }
                        HStack(alignment:.top,spacing:10) {
                            Toggle("",isOn:Binding(get:{ selected.contains(folder.path) },set:{ enabled in
                                if enabled { selected.insert(folder.path) } else { selected.remove(folder.path) }
                            })).toggleStyle(.checkbox).labelsHidden().accessibilityLabel(folder.label)
                            VStack(alignment:.leading,spacing:5) {
                                Text(folder.label).font(.system(size:13,weight:.medium))
                                Text(folder.path).font(.system(size:11.5,design:.monospaced)).foregroundStyle(.secondary)
                                    .lineSpacing(2).textSelection(.enabled).fixedSize(horizontal:false,vertical:true)
                            }.frame(maxWidth:.infinity,alignment:.leading)
                            Button { NSWorkspace.shared.activateFileViewerSelecting([folder.url]) } label: {
                                Image(systemName:"folder.badge.magnifyingglass").font(.system(size:15))
                            }.buttonStyle(.plain).help("在 Finder 中核对目录")
                        }.padding(.vertical,12).padding(.horizontal,13)
                    }
                }
            }.frame(height:min(268,CGFloat(plan.folders.count)*90))
                .background(Color.page,in:RoundedRectangle(cornerRadius:8))
                .overlay(RoundedRectangle(cornerRadius:8).stroke(Color.divider,lineWidth:1))
                .disabled(model.moving)
            Label("保留目录以外的关联文件。清空废纸篓前，可在 Finder 中恢复。",systemImage:"info.circle")
                .font(.system(size:12)).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
            HStack(spacing:10) {
                if model.moving || model.loading { ProgressView().controlSize(.small) }
                Text(model.moving ? "正在移动…" : "已选 \(selected.count) 个文件夹").font(.system(size:12)).foregroundStyle(.secondary)
                Spacer()
                Button("取消") { model.cancelCleanup() }.keyboardShortcut(.cancelAction).disabled(model.moving)
                Button("移到废纸篓",role:.destructive) { model.confirmCleanup(plan,selected:selected) }
                    .buttonStyle(.borderedProminent).tint(Color.red)
                    .disabled(selected.isEmpty || model.moving || model.loading)
            }.controlSize(.large)
        }.padding(24).frame(width:550).background(Color.panel).interactiveDismissDisabled(model.moving)
    }
}

struct ThreadReview: View {
    @ObservedObject var model: Library
    let plan: ThreadPlan
    @State private var action: ThreadAction
    @State private var clean = false
    @State private var selected: Set<String>
    var reversible: ThreadAction { plan.session.state == .archived ? .unarchive : .archive }
    var deleting: Bool { action == .delete }
    var report: DiskUsage? { model.usage[plan.id] }

    init(model:Library, plan:ThreadPlan) {
        self.model = model
        self.plan = plan
        _action = State(initialValue:plan.session.state == .archived ? .unarchive : .archive)
        _selected = State(initialValue:Set(plan.folders.map(\.path)))
    }

    var body: some View {
        VStack(alignment:.leading,spacing:14) {
            HStack(spacing:12) {
                Image(systemName:deleting ? "trash" : "archivebox").font(.system(size:21))
                    .foregroundStyle(deleting ? .red : Color.action).frame(width:43,height:43)
                    .background((deleting ? Color.red : Color.action).opacity(0.08),in:RoundedRectangle(cornerRadius:10))
                VStack(alignment:.leading,spacing:5) {
                    Text("管理会话").font(.system(size:18,weight:.semibold))
                    Text(plan.session.name).font(.system(size:13)).lineLimit(2).help(plan.session.name)
                }
                Spacer()
                VStack(alignment:.trailing,spacing:4) {
                    Text(report.map(StorageText.total) ?? "统计中…").font(.system(size:14,weight:.medium))
                    Text(plan.session.day).font(.caption).foregroundStyle(.secondary)
                }
            }
            Text(plan.session.linkOnly ? plan.id : (plan.id as NSString).abbreviatingWithTildeInPath)
                .font(.system(size:11,design:.monospaced)).lineLimit(2).truncationMode(.middle)
                .foregroundStyle(.secondary).help(plan.id).textSelection(.enabled)
            Divider()
            VStack(alignment:.leading,spacing:10) {
                Picker("操作",selection:$action) {
                    Text(reversible == .archive ? "归档会话（可恢复）" : "恢复已归档的会话").tag(reversible)
                    Text("永久删除会话").tag(ThreadAction.delete)
                }.labelsHidden().pickerStyle(.radioGroup).onChange(of:action) { _, _ in clean = false }
                if deleting {
                    Label("将永久删除此会话和它派生的所有子会话，无法恢复。",systemImage:"exclamationmark.triangle.fill")
                        .foregroundStyle(Color.red).font(.system(size:12.5,weight:.medium))
                    if !model.index.otherWorkspaces(plan.id).isEmpty {
                        Text("“其他工作目录”中的文件会保留，不参与本次清理。").font(.callout).foregroundStyle(.secondary)
                    }
                    if plan.folders.isEmpty {
                        Text("没有可安全清理的专属目录。仅删除会话，保留本地文件。")
                            .font(.callout).foregroundStyle(.secondary)
                    } else {
                        Toggle("同时清理会话文件",isOn:$clean).toggleStyle(.checkbox)
                        if clean {
                            folders
                            Text("勾选的整个目录将移到废纸篓，包括隐藏文件和未展开的内容。外部关联文件保留。")
                                .font(.caption).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                        } else { Text("保留本地文件，之后可在“已删除会话”中单独清理。").font(.callout).foregroundStyle(.secondary) }
                    }
                } else {
                    Text(reversible == .archive ? "Codex 也会尝试归档派生的子会话。保留所有文件，之后可在这里恢复此会话。" : "仅恢复所选会话，已有文件保持原位。")
                        .font(.callout).foregroundStyle(.secondary).fixedSize(horizontal:false,vertical:true)
                }
            }.disabled(model.moving)
            if model.cliURL == nil {
                Text("未找到 Codex 命令行程序。请取消后在右上角设置中选择命令行程序。").foregroundStyle(.orange).font(.callout)
            }
            Divider()
            HStack(spacing:10) {
                if model.moving { ProgressView().controlSize(.small); Text("正在等待 Codex…").font(.callout) }
                else if deleting && clean { Text("已选 \(selected.count) 个目录").font(.callout).foregroundStyle(.secondary) }
                Spacer()
                Button("取消") { model.management = nil }.keyboardShortcut(.cancelAction).disabled(model.moving)
                Button(deleting && clean ? "永久删除并清理" : action.label) {
                    model.confirmManagement(plan,action:action,selected:deleting && clean ? selected : [])
                }.buttonStyle(.borderedProminent).tint(deleting ? .red : Color.action)
                 .disabled(model.moving || model.loading || model.cliURL == nil || (deleting && clean && selected.isEmpty))
            }.controlSize(.large)
        }.padding(22).frame(width:555).fixedSize(horizontal:false,vertical:true)
            .background(Color.panel).interactiveDismissDisabled(model.moving)
    }

    var folders: some View {
        ScrollView {
            VStack(alignment:.leading,spacing:0) {
                ForEach(plan.folders) { folder in
                    if folder.id != plan.folders.first?.id { Divider() }
                    HStack(alignment:.top,spacing:8) {
                        Toggle("",isOn:Binding(get:{ selected.contains(folder.path) },set:{ on in
                            if on { selected.insert(folder.path) } else { selected.remove(folder.path) }
                        })).toggleStyle(.checkbox).labelsHidden().accessibilityLabel(folder.label)
                        VStack(alignment:.leading,spacing:5) {
                            HStack {
                                Text(folder.label).font(.system(size:12.5,weight:.medium))
                                Spacer()
                                if let size = report?.folderBytes[folder.path] {
                                    Text((report?.partial == true ? "≥ " : "")+StorageText.bytes(size)).monospacedDigit().font(.callout)
                                }
                            }
                            Text(folder.path).font(.system(size:11,design:.monospaced)).foregroundStyle(.secondary)
                                .fixedSize(horizontal:false,vertical:true).textSelection(.enabled)
                        }
                        Button { NSWorkspace.shared.activateFileViewerSelecting([folder.url]) } label: {
                            Image(systemName:"folder.badge.magnifyingglass")
                        }.buttonStyle(.plain).help("在 Finder 中核对目录")
                    }.padding(10)
                }
            }
        }.frame(height:min(190,CGFloat(plan.folders.count)*84))
            .background(Color.page,in:RoundedRectangle(cornerRadius:8))
    }
}
